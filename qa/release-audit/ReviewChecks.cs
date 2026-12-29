using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using System.Buffers.Binary;

// Runs only in the external audit process against the shipped game and staged release.
// No Unity process, save-slot reads, Harmony installation or writes to the game directory.
internal static class ReviewChecks
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
    internal static void Run(Assembly native, Assembly mod, string dir, string root, Action<bool,string> check, string? preview = null)
    {
        Type N(string name) => native.GetType(name,true)!;
        Type M(string name) => mod.GetType("BraindanceExpansion."+name,true)!;
        object? Call(Type t,string name,params object?[] values) => t.GetMethod(name,F)!.Invoke(null,values);
        void Set(object target,string field,object value) => target.GetType().GetField(field,F)!.SetValue(target,value);
        object Read(object target,string field) => target.GetType().GetField(field,F)!.GetValue(target)!;
        var manifest = XDocument.Load(Path.Combine(root,"manifest.xml")).Root!;
        var files = manifest.Element("Assemblies")!.Elements().Select(x=>x.Value).ToArray();
        var declared = manifest.Element("Capabilities")!.Elements().Select(x=>x.Value).ToArray();
        var managed = Directory.EnumerateFiles(dir,"*.dll",SearchOption.AllDirectories)
            .Select(p=>Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var loader=N("ModLoader");
        loader.GetField("gameAssemblyNames",F)!.SetValue(null,managed);
        object scan = Call(N("ModScanner"),"ScanWithInactiveBuilds",files.Select(p=>Path.Combine(root,p)).ToArray(),
            files.Select(p=>Path.GetFileNameWithoutExtension(p)).ToArray(),root,true,Array.Empty<string>())!;
        string Str(object o) => string.Join(", ", ((IEnumerable)o).Cast<object>());
        string hard=Str(Read(scan,"HardFlags")), pending=Str(Read(scan,"Pending"));
        string undeclared=Str(Call(N("ModCapability"),"Undeclared",Read(scan,"Capabilities"),declared)!);
        check(string.IsNullOrEmpty((string?)Read(scan,"Error")) && hard=="" && pending=="" && undeclared=="",
            $"ModScanner methods={Read(scan,"MethodsScanned")} hard=[{hard}] pending=[{pending}] undeclared=[{undeclared}] error=[{Read(scan,"Error")}]");
        check(declared.Length==0 && Str(Read(scan,"Capabilities"))=="","no additional file or runtime capabilities");

        var gameVersions=manifest.Element("GameVersions")!.Elements().Select(x=>x.Value).ToList();
        var prerequisites=manifest.Element("Prerequisites")!.Elements().Select(x=>x.Value).ToList();
        var packagedDlls=Directory.EnumerateFiles(root,"*.dll",SearchOption.AllDirectories)
            .Select(p=>Path.GetRelativePath(root,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        check(packagedDlls.SetEquals(files),"all packaged DLLs are listed in the manifest");
        check(prerequisites.Count==0 && !(bool)Call(N("ModGameVersion"),"NeedsWarning",gameVersions)!,
            "package has no prerequisites or native game-version warning");

        // Use an in-memory row only: never read or alter a player's approval records.
        var rowManifest=Activator.CreateInstance(N("ModManifest"))!;
        Set(rowManifest,"ID",manifest.Element("ID")!.Value);
        Set(rowManifest,"GameVersions",gameVersions);
        Set(rowManifest,"Prerequisites",prerequisites);
        Set(rowManifest,"Capabilities",declared.ToList());
        var row=Activator.CreateInstance(N("LoadedMod"))!;
        Set(row,"Manifest",rowManifest);
        Set(row,"LastScan",scan);
        Set(row,"TrustRecord",Activator.CreateInstance(N("ModTrustRecord"))!);
        Set(row,"TrustState",Enum.Parse(N("ModTrustState"),"Match"));
        check(Call(N("ModUIManager"),"GetModIssue",row)==null,
            "native mod list shows no warning for the approved release package");


        var patches=mod.GetTypes().SelectMany(t=>t.CustomAttributes.Where(a=>a.AttributeType.Name=="HarmonyPatch")
            .Select(a=>(t,args:a.ConstructorArguments))).ToArray();
        var resolved = new HashSet<MethodInfo>();
        foreach(var (t,args) in patches)
        {
            var owner=(Type)args[0].Value!;
            var name=(string)args[1].Value!;
            var sig=args.Count>2?((IEnumerable<CustomAttributeTypedArgument>)args[2].Value!).Select(p=>(Type)p.Value!).ToArray():null;
            var method=(sig==null? owner.GetMethod(name,F) : owner.GetMethod(name,F,null,sig,null))
                ?? throw new MissingMethodException(owner.Name,name);
            resolved.Add(method);
            foreach(var hook in t.GetMethods(F).Where(x=>x.Name is "Prefix" or "Postfix" or "Finalizer"))
            foreach(var param in hook.GetParameters())
            {
                var id=param.Name!;
                if (id.StartsWith("___") && owner.GetField(id[3..],F)==null) throw new MissingFieldException(owner.Name,id);
                if (!id.StartsWith("__") && !method.GetParameters().Any(q=>q.Name==id)) throw new ArgumentException(t.Name+"."+id);
                if (id.StartsWith("__") && int.TryParse(id[2..],out var ordinal) && ordinal>=method.GetParameters().Length)
                    throw new ArgumentException(t.Name+"."+id);
            }
        }
        check(resolved.Count>0,$"resolved {patches.Length} Harmony targets ({resolved.Count} distinct methods) and injected members");
        check(!resolved.Any(method => method.DeclaringType==N("StoreClientListTierSubstance") ||
            method==N("ShowcaseHelper").GetMethod("GetTypeTotalValue",F) ||
            method==N("StoreClient").GetMethod("SetBudget",F,null,new[]{typeof(int)},null)) &&
            patches.Where(p=>p.t.DeclaringType==M("VisitingBlackBuyers")).Select(p=>p.args[1].Value?.ToString()).ToHashSet().SetEquals(new[]{"HandleShowcaseClient","RefreshUI"}),
            "black tape visitors leave native hedonist factories, stock totals and budget setter intact");

        var harmony=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="0Harmony");
        // PatchAll runs HarmonyPrepare before installing each patch class. Harmony also
        // finds hooks by name, so checking HarmonyPatch attributes alone misses collisions.
        var harmonyType=harmony.GetType("HarmonyLib.Harmony",true)!;
        var audit=Activator.CreateInstance(harmonyType,"braindance_expansion.audit")!;
        var create=harmonyType.GetMethod("CreateClassProcessor",new[]{typeof(Type)})!;
        var prepare=harmony.GetType("HarmonyLib.PatchClassProcessor",true)!.GetMethods(F)
            .Single(m=>m.Name=="RunMethod" && m.GetGenericArguments().Length==2)
            .MakeGenericMethod(harmony.GetType("HarmonyLib.HarmonyPrepare",true)!,typeof(bool));
        var classes=patches.Select(p=>p.t).Distinct().ToArray();
        foreach (var type in classes)
        {
            var instance=create.Invoke(audit,new object[]{type})!;
            if (!(bool)prepare.Invoke(instance,new object?[]{true,false,null,Array.Empty<object>()})!)
                throw new InvalidOperationException($"HarmonyPrepare disabled {type.FullName}");
        }
        check(classes.Length>0,$"Harmony {harmony.GetName().Version} accepted initialization of {classes.Length} patch classes");

        var processor=harmony.GetType("HarmonyLib.PatchProcessor")!;
        var getIL=processor.GetMethods(F).Single(m=>m.Name=="GetOriginalInstructions" && m.GetParameters().Length==2 &&
            m.GetParameters()[1].ParameterType==typeof(System.Reflection.Emit.ILGenerator));
        IList Instructions(MethodBase mi) => (IList)getIL.Invoke(null,new object?[]{mi,null})!;
        string? Method(object i) => (Read(i,"operand") as MethodInfo)?.Name;
        var chipTooltip = M("EditorChipTooltip");
        var nativeItemTooltip = Instructions(N("GameItemElement").GetMethod("GetTooltipBasic",F)!);
        var changedTooltip = ((IEnumerable)Call(chipTooltip,"Transpiler",nativeItemTooltip)!).Cast<object>().ToArray();
        var chipDescriptionCalls = changedTooltip.Select((i,j)=>(i,j))
            .Where(x=>Equals(Read(x.i,"operand"),chipTooltip.GetMethod("AddDescription",F))).ToArray();
        check(chipDescriptionCalls.Length==1 && changedTooltip.Length==nativeItemTooltip.Count+1 &&
            Read(changedTooltip[chipDescriptionCalls[0].j-1],"opcode").Equals(System.Reflection.Emit.OpCodes.Ldarg_0),
            "native tooltip routes precisely its description line to the colored chip renderer");

        (string Text, int? Color)[] ChipSlices(string text, string? sourceLabel, int sourceValue, int effectValue) =>
            ((IEnumerable)Call(chipTooltip,"Slices",text,
                sourceLabel == null ? Array.Empty<(string,int)>() : new[]{(sourceLabel,sourceValue)},effectValue)!)
            .Cast<ValueTuple<string,int?>>().Select(s=>(s.Item1,s.Item2)).ToArray();
        var longTooltip = ChipSlices("将超梦的[真实疼痛]替换为[痛觉削弱]。无法对没有[真实疼痛]的超梦使用。","真实疼痛",225,200);
        check(longTooltip.Where(x=>x.Color.HasValue).Select(x=>(x.Text,x.Color!.Value))
            .SequenceEqual(new[]{("[真实疼痛]",0x8FCC9A),("[痛觉削弱]",0x8FCC9A),("[真实疼痛]",0x8FCC9A)}) &&
            longTooltip.All(x=>!x.Text.Contains('<')&&!x.Text.Contains('>')) &&
            string.Concat(longTooltip.Select(x=>x.Text))=="将超梦的[真实疼痛]替换为[痛觉削弱]。无法对没有[真实疼痛]的超梦使用。",
            "repeated replacement tags preserve the complete approved text and native colors without inline markup");
        check(ChipSlices("[Noise] -> [Denoise]","Noise",-100,100).Select(s=>s.Color)
            .SequenceEqual(new int?[]{0xE7A087,null,0x8FCC9A}) &&
            ChipSlices("[Built-in Advertising]",null,0,-25).Single().Color==0xE7A087 &&
            ChipSlices("[Rental Only]",null,0,0).Single().Color==0x9BAFC1 &&
            ChipSlices("Unmatched [",null,0,100).Single().Color==null,
            "negative/positive and neutral effects use the prior palette and malformed brackets remain plain");
        var repairSlices = ((IEnumerable)Call(chipTooltip,"Slices","[修复] [失真] [撕裂] [失真]",
            new[]{("失真",-100),("撕裂",-75)},150)!).Cast<ValueTuple<string,int?>>();
        check(repairSlices.Where(x=>x.Item2.HasValue).Select(x=>x.Item2).SequenceEqual(
            new int?[]{0x8FCC9A,0xE7A087,0xE7A087,0xE7A087}), "multiple repaired faults use their own colors on repeated labels");
        var serviceCalls=Instructions(N("StoreClientManager").GetMethod("HandleServiceClient",F)!)
            .Cast<object>().Select(i=>Read(i,"operand")).OfType<MethodInfo>().ToArray();
        foreach(var (patch,referralFactory) in new[]{("ReferredThief","CreateCriminalBuyerThief"),("ReferredMercenary","CreateCriminelMerc")})
        {
            var target=patches.Single(p=>p.t==M("BraindanceBuyers+"+patch)).args;
            var method=N("StoreClientList").GetMethod(referralFactory,F)!;
            check((Type)target[0].Value! == method.DeclaringType && (string)target[1].Value! == method.Name &&
                serviceCalls.Contains(method), "Wild referral hook matches the native service call to "+referralFactory);
        }

        var artBindings=((Array)M("BiancaRewards").GetField("Actors",F)!.GetValue(null)!).Cast<object>().ToArray();
        var artIds=artBindings.Select(binding=>(string)Read(binding,"asset")).ToArray();
        check(artIds.SequenceEqual(new[]{"bd-bianca-attendant","bd-bianca-bamboo","bd-bianca-gala","bd-bianca-traveller"}) &&
            artBindings.Select(binding=>(string)Read(binding,"alias")).Distinct().Count()==4 &&
            (string)Read(M("BiancaRewards").GetField("Company",F)!.GetValue(null)!,"asset")=="bd-bianca-betterfeel-a",
            "four unique Bianca portraits, original alias retained, employee separate");
        var story=M("SurplusValueStory");
        var cast=((Array)story.GetField("Art",F)!.GetValue(null)!).Cast<object>().ToArray();
        var portraits=cast.Select(binding=>(string)Read(binding,"asset")).ToArray();
        check(portraits.SequenceEqual(new[]{"bd-surplus-value-mia","bd-surplus-value-mia-socket","bd-upper-actor-6","bd-surplus-value-nail"}) &&
            cast.Select(binding=>(string)Read(binding,"alias")).SequenceEqual(new[]{"mia","socket","sister","nails"}
                .Select(id=>"braindance_expansion.surplus_value."+id)), "Surplus Value cast uses matching portrait and event IDs");
        foreach(string artId in artIds.Concat(portraits).Append("bd-cinema-collector"))
        {
            var png=File.ReadAllBytes(Path.Combine(root,"Textures",artId+".png"));
            check(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16,4))==288 &&
                  BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20,4))==211 && png[24]==8 && png[25]==6,
                  artId+" RGBA portrait 288x211");
        }
        string?[] CallsOf(string klass,string methodName) =>
            Instructions(M(klass).GetMethod(methodName,F)!).Cast<object>().Select(Method).ToArray();
        var makeBianca=CallsOf("BiancaStory","Make");
        check(makeBianca.Count(m=>m=="ActorSprite")==1 && makeBianca.Contains("get_CorpSprite") &&
              CallsOf("BiancaRewards","ActorSprite").Count(m=>m=="GetRandomInt")==1,
              "Bianca portrait chosen once at client creation across all phases");
        string[] LiteralStrings(string type,string method) =>
            Instructions(M(type).GetMethod(method,F)!).Cast<object>().Select(i=>Read(i,"operand")).OfType<string>().ToArray();
        var visitorNames=LiteralStrings("VisitingBlackBuyers","Create");
        check(LiteralStrings("BraindanceBuyers","CreateBlack").Contains("buyer_black_name") &&
              LiteralStrings("BraindanceBuyers","CreateOrdinary").Contains("buyer_regular_name") &&
              visitorNames.Contains("buyer_upper_black_name") && visitorNames.Contains("buyer_tourist_black_name") &&
              !CallsOf("BraindanceBuyers","CreateBlack").Contains("GetLocalizedClientName") &&
              !CallsOf("VisitingBlackBuyers","Create").Contains("GetLocalizedClientName"),
              "mod buyers have separate titles from shadyMerchant, citizenHousehold, upperLevelHedonist and cluelessTouristBuyer");
        var dealerCalls=CallsOf("BraindanceBuyers","CreateDealer");
        check(dealerCalls.Contains("GetRandomShadySpriteName") && dealerCalls.Contains("InitBlackMarket") &&
              dealerCalls.Contains("Accepts") && dealerCalls.Contains("ConfigureBlackTrade") &&
              dealerCalls.Contains("CompleteClientCreation"),
              "mod dealer uses black-market portraits, faction, black-only acceptance and bulk sale");
        var supplierFactory=Instructions(M("BlackBraindanceSupplier").GetMethod("Create",F)!).Cast<object>()
            .Select(i=>Read(i,"operand")).ToArray();
        var factionSetup=supplierFactory.OfType<MethodInfo>().Single(m=>m.DeclaringType==N("StoreClientFactionSetup"));
        var smuggler=Activator.CreateInstance(N("StoreClient"))!;
        factionSetup.Invoke(null,new[]{smuggler});
        var factionField=N("StoreClient").GetField("clientFaction",F)!;
        var purchase=Instructions(N("PlayerStore").GetMethod("OnItemBought",F)!).Cast<object>()
            .Select(i=>Read(i,"operand")).ToArray();
        check(factionSetup.Name=="InitBlackMarket" && (string)Read(smuggler,"clientFaction")=="FACTION_BLACK_MARKET" &&
              !supplierFactory.Contains(factionField) && purchase.SkipWhile(op=>!Equals(op,factionField))
                  .Contains(N("StoreReputation").GetMethod("OnItemTraded",F)),
              "black braindance supplier uses the native black-market faction read by purchase reputation");
        check(CallsOf("VisitingBlackBuyers","Create").Contains("BlackVisitorBudget") &&
              CallsOf("VisitingBlackBuyers","Create").Contains("VisitingBlackBudget"),
              "tourist shares average-base calculation while keeping the highest-black-disc floor");
        var decoder=N("SaveManager").GetMethod("DecodeNodesInternal",F)!;
        object[] Rewrite(IList code) => ((IEnumerable)Call(M("BraindanceStorageLoad"),"Transpiler",code)!).Cast<object>().ToArray();
        var source=Instructions(decoder);
        var changed=Rewrite(source);
        int index=Array.FindIndex(changed,i=>Method(i)=="CreateSavedItem");
        check(changed.Length==source.Count+1 && index>=4 && Method(source[index-1]!)=="Item" &&
            Equals(Read(changed[index-1],"opcode"),Read(source[index-4]!,"opcode")) &&
            Equals(Read(changed[index-1],"operand"),Read(source[index-4]!,"operand")),
            "storage decoder reuses the exact local loaded by the original node field access");
        var bad=Instructions(decoder);
        bad.Add(bad[index-1]);
        check(Rewrite(bad).SequenceEqual(bad.Cast<object>()),"duplicate item factories leave the entire native method unchanged");
        bad=Instructions(decoder);
        bad.RemoveAt(index-3);
        check(Rewrite(bad).SequenceEqual(bad.Cast<object>()),"unexpected node producer fails closed");
        Rewrite(source);
        string[] Calls(string name) => Instructions(N("StoreClientManager").GetMethod(name,F)!).Cast<object>()
            .Select(Method).OfType<string>().ToArray();
        var queue=Calls("GenerateClient");
        var showcaseFlow=Instructions(N("StoreClientManager").GetMethod("HandleNormalClient",F)!).Cast<object>()
            .Select(i=>Method(i) ?? (Read(i,"operand") as FieldInfo)?.Name).ToArray();
        int prediction=Array.IndexOf(showcaseFlow,"GetDisplayCasePrediction");
        int roll=Array.IndexOf(showcaseFlow,"Roll");
        int factory=Array.IndexOf(showcaseFlow,"CreateStoreClient");
        int attracted=Array.IndexOf(showcaseFlow,"attractedItemId");
        check(prediction>=0 && roll>prediction && factory>roll && attracted>factory &&
            Array.IndexOf(showcaseFlow,"AddClient")>attracted &&
            Array.IndexOf(queue,"FireOnGenerateCustomerVeryLate")>Array.IndexOf(queue,"HandleNormalClient"),
            "native sign invitation rolls before AddClient and paid visitors are processed separately");
        var sign=M("BuybackSign");
        var stockSeller=RuntimeHelpers.GetUninitializedObject(N("StoreClient"));
        Call(sign,"EnableWholesale",stockSeller);
        check((bool)Read(stockSeller,"isOfferWholesale") && (int)Read(stockSeller,"wholesaleDiscount")==-25 &&
            (int)Call(N("RNG"),"CalculatePercentageOff",900,-25)! == 675,
            "mod enables native 25 percent wholesale on the displayed offer subtotal");
        var placement=Instructions(sign.GetMethod("PlaceFinishedTape",F)!).Cast<object>()
            .Select(Method).OfType<string>().ToArray();
        check(Array.IndexOf(placement,"AddOfferDiscount")>=0 &&
            Array.IndexOf(placement,"TryAddDirectSellingItemToTable")>Array.IndexOf(placement,"AddOfferDiscount") &&
            N("PlayerStore").GetMethods(F).Where(m=>m.Name=="TryAddDirectSellingItemToTable")
                .Any(m=>Instructions(m).Cast<object>().Any(i=>Method(i)=="PlaceOrHold")),
            "every sign disc is priced then listed through the native counter and overflow pages");
        var editions=(Array)M("CinemaRelease").GetField("Films",F)!.GetValue(null)!;
        foreach(string language in new[]{"zh","en"})
        {
            var titles=File.ReadAllLines(Path.Combine(root,"Localization",language+".csv"))
                .Where(x=>x.StartsWith("cinema_title_")).ToDictionary(x=>x.Split(',')[0],x=>x[(x.IndexOf(',')+1)..]);
            check(titles.Count==23 && titles.Values.Distinct().Count()==23 &&
                titles.ContainsKey("cinema_title_ultimate-romance") && editions.Cast<object>().All(f=>
                titles.ContainsKey((string)M("CinemaRelease").GetProperty("TitleKey",F)!.GetValue(f)!)),
                language+" cinema catalog localized");
        }
        var prefix=sign.GetNestedType("SignSellerPatch",F)!.GetMethod("Prefix",F)!;
        check(prefix.GetParameters()[0].ParameterType==N("StoreClient").MakeByRefType() &&
            !Instructions(sign.GetMethod("CreateSupplier",F)!).Cast<object>().Any(i=>Method(i)=="Offer") &&
            Instructions(prefix).Cast<object>().Any(i=>Method(i)=="Offer"),"sign preview never rolls commissions");
        check(Array.IndexOf(queue,"HandleInspectionClient")>=0 &&
            Array.IndexOf(queue,"HandleInspectionClient")<Array.IndexOf(queue,"FireOnGenerateCustomerEarly") &&
            Array.IndexOf(queue,"FireOnGenerateCustomerEarly")<Array.IndexOf(queue,"HandleNormalClient") &&
            Instructions(M("BetterFeelSupply").GetMethod("QueueIntroduction",F)!).Cast<object>().Any(i=>Method(i)=="AddClient"),
            "intro uses native admission after priority clients, without prepending");
        var modId=manifest.Element("ID")!.Value;
        var man=Activator.CreateInstance(N("ModManifest"))!;
        Set(man,"ID",modId);
        var lm=Activator.CreateInstance(N("LoadedMod"))!;
        Set(lm,"Manifest",man); Set(lm,"FolderPath",root);
        var table=(IList)loader.GetField("mods",F)!.GetValue(null)!;
        table.Add(lm);
        var text=File.ReadAllText(Path.Combine(root,"Config","Balance.cfg"));
        check((string?)Call(N("ModHelper"),"ReadModFileText",modId,"Config/Balance.cfg")==text,
            "registered native mod helper reads the full packaged config");
        var news=(IList)N("StoreEventManager").GetField("normalEventBlueprints",F)!.GetValue(null)!;
        var intel=(IList)N("StoreClientListInformation").GetField("informationEventIds",F)!.GetValue(null)!;
        var before=(news.Count,intel.Count);
        var entry=Activator.CreateInstance(M("ExpansionMod"))!;
        var onAssets=entry.GetType().GetMethod("LoadBalance",F)!;
        onAssets.Invoke(entry,new[]{lm});
        onAssets.Invoke(entry,new[]{lm});
        check(news.Count==before.Item1+3 && intel.Count==before.Item2+3,
            "asset callback registers exactly three news and three tips under repeated invocation");
        check((int)Call(M("Balance"),"Int","collector.set_price",-1,1,1000000,"")! == 50000,
            "packaged collector quote is 50000 credits for the complete case");
        check((int)Call(M("DarkLampVisitCooldown"),"MinimumGap","thief")! == 0,"packaged default preserves native lamp odds");
        Call(M("BraindanceMarketNews"),"Disable");
        check((news.Count,intel.Count)==before,"disabling removes only the registered entries");
        var themeCatalog=M("ConfirmedThemeCatalog");
        check((bool)Call(themeCatalog,"Load",(object?)null)!,"catalog loads from the packaged mod via native file API");
        var company=M("BetterFeelSupply");
        var shipmentRng=new Random(111);
        var seenSizes=new HashSet<int>();
        for(int trial=0;trial<80;trial++)
        {
            var data=(string)Call(company,"PlanOrder",50,(Func<int,int>)shipmentRng.Next)!;
            if (data.Contains("BlankDiscsRemaining")) throw new Exception("new order includes blank stock");
            var shipment=Call(company,"ParseOrder",data) ?? throw new Exception("unreadable shipment");
            var stock=((Array)shipment.GetType().GetProperty("Works",F)!.GetValue(shipment)!).Cast<object>().ToArray();
            string? Edition(object w)=>(string?)w.GetType().GetProperty("FilmId",F)!.GetValue(w);
            var movies=stock.Select(Edition).OfType<string>().ToArray();
            if ((int)shipment.GetType().GetProperty("BlankDiscsRemaining",F)!.GetValue(shipment)! != 0 ||
                !(bool)Call(M("SupplyBalance"),"IsPlayerId",shipment.GetType().GetProperty("PlayerSku",F)!.GetValue(shipment))! ||
                stock.Length!=6 || movies.Length is <1 or >2 || movies.Distinct().Count()!=movies.Length ||
                stock.TakeLast(2).Any(w=>Edition(w)!=null)) throw new Exception("edition slot budget");
            seenSizes.Add(movies.Length);
            if (Call(company,"ParseOrder",data.Replace(movies[0]+"\"","unavailable-film\""))!=null)
                throw new Exception("unknown edition accepted");
        }
        check(seenSizes.SetEquals(new[]{1,2}),"80 BetterFeel orders keep players, one or two releases and low-price slots without blank discs");
        var oldOrder="{\"Due\":50,\"Works\":[{\"Theme\":\"romance\",\"OriginalBase\":150,\"Recording\":\""+
            Guid.NewGuid().ToString("N")+"\"}]}";
        check(Call(company,"ParseOrder",oldOrder)!=null,"legacy BetterFeel order without film ID remains deliverable");
        string ThemeId(object row)=>(string)row.GetType().GetProperty("Id",F)!.GetValue(row)!;
        string[] Ids(string method)=>((IEnumerable)Call(themeCatalog,method)!).Cast<object>().Select(ThemeId).ToArray();
        var activeIds=Ids("Ordinary").Concat(Ids("Black")).ToHashSet();
        var commissions=Ids("Street");
        check(commissions.Length==12 && commissions.Distinct().Count()==commissions.Length &&
            commissions.All(id=>!activeIds.Contains(id) && ThemeId(Call(themeCatalog,"Find",id)!)==id &&
                ((string[])Call(themeCatalog,"StreetExtras",id)!).Length>0),
            "lower district topics are exclusive to commissioned masters");
        var retiredIds=((IDictionary)themeCatalog.GetField("legacy",F)!.GetValue(null)!).Keys.Cast<string>().ToArray();
        check(Ids("Ordinary").Length==22 && Ids("Black").Length==18 && activeIds.Count==40 &&
            activeIds.Contains("drug-use") && retiredIds.Contains("drug-trade") &&
            retiredIds.All(id=>!activeIds.Contains(id) && !commissions.Contains(id) && ThemeId(Call(themeCatalog,"Find",id)!)==id),
            "archived topics stay out of both the general pool and new street offers");
        var upperIds=Ids("UpperExclusive");
        var legalOrdinary=M("PrimaryDefinition").GetProperty("LegalOrdinary",F)!;
        check(upperIds.Length==10 && upperIds.Distinct().Count()==upperIds.Length &&
            upperIds.All(id=>!activeIds.Contains(id) && !retiredIds.Contains(id) && !commissions.Contains(id) &&
                (bool)Call(themeCatalog,"IsUpperExclusive",id)! && Call(themeCatalog,"Find",id) is object row &&
                ThemeId(row)==id && (bool)legalOrdinary.GetValue(row)!),
            "ten legal upper actor topics resolve independently of general, retired and street pools");
        var traits=M("ExpandedTraits");
        string[] Tags(string field)=>(((string,int)[])traits.GetField(field,F)!.GetValue(null)!).Select(x=>x.Item1).ToArray();
        var fresh=Tags("Extras");
        var previous=Tags("LegacyExtras");
        check(fresh.Length==20 && previous.Length==5 && !fresh.Intersect(previous).Any() &&
            previous.Concat(fresh).All(id=>(int)Call(traits,"ExtraValue",id)!>0 && (int)Call(traits,"ExtraComplexity",id)!>0),
            "legacy extra traits remain valued and only current tags roll");
        table.Remove(lm);

        bool Size(string key,int w,int h)
        {
            var bytes=File.ReadAllBytes(Path.Combine(root,"Textures","Items",key+".png"));
            return BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16,4))==w &&
                BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20,4))==h;
        }
        check(Size("bd-storage-case",48,32) && Size("bd-storage-case-4x3",64,48) && Size("player-placeholder",32,32),
            "legacy and new case and legacy player images fit their masks");
        check(Size("bd-buyer-heart-full",11,11) && Size("bd-buyer-heart-partial",11,11),
            "buyer preference hearts fit the 11x11 overlay");
        check(Size("bd-cinema-case",48,48) && Size("bd-cinema-case-complete",48,48) && Size("bd-cinema-gold",32,16),
            "both cinema case covers fit 3x3 and the gold disc fits 2x1");
        var filmKeys=editions.Cast<object>().Select(f=>"bd-cinema-film-"+M("CinemaRelease").GetProperty("Id",F)!.GetValue(f)).ToArray();
        check(filmKeys.Length==22 && filmKeys.All(key=>Size(key,32,16)) &&
            filmKeys.Select(key=>Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root,"Textures","Items",key+".png"))))
                .Distinct().Count()==filmKeys.Length, "each of the 22 cinema releases has a distinct 32x16 disc sprite");
        var originalDisc=(string)M("SpriteKeys").GetField("SurplusValueDisc",F)!.GetRawConstantValue()!;
        check(originalDisc=="bd-surplus-value-torture" && Size(originalDisc,32,16), "Surplus Value original disc sprite");
        var roughSprite=(string)M("SpriteKeys").GetField("RoughCutChipSprite",F)!.GetRawConstantValue()!;
        var chipArt=Directory.GetFiles(Path.Combine(root,"Textures","Items"),"edit-chip-e-*.png");
        check(Size(roughSprite,16,16) && chipArt.Count(f=>Path.GetFileNameWithoutExtension(f)==roughSprite)==1 &&
            chipArt.Select(f=>Convert.ToBase64String(File.ReadAllBytes(f))).Distinct().Count()==chipArt.Length,
            "rough-cut chip has its own 16x16 inventory sprite");
        var handbook=Call(N("ModHelper"),"ParsePaperBook",File.ReadAllText(Path.Combine(root,"Books","editor_handbook.json")))!;
        var bookItem=Read(handbook,"item");
        var pages=(IList)Read(handbook,"pages");
        var chrome=((IEnumerable)Read(handbook,"chrome")).Cast<object>().ToArray();
        check((string)Read(bookItem,"id")==(string)M("EditorServiceRules").GetField("HandbookId",F)!.GetRawConstantValue()! &&
            Size((string)Read(bookItem,"sprite"),32,48) && pages.Count==7 && (bool)Read(bookItem,"important"),
            "native paper parser accepts the seven-page handbook and its gift uses the registered item ID");
        Call(N("ModHelper"),"RegisterPaperBook",modId,handbook);
        var itemDirectory=RuntimeHelpers.GetUninitializedObject(N("ModItemDirectory"));
        var factories=N("ModItemDirectory").BaseType!.BaseType!.GetProperty("factoryDictionary",F)!;
        var items=(IDictionary)Activator.CreateInstance(factories.PropertyType)!;
        factories.SetValue(itemDirectory,items);
        Call(N("PaperBookRegistry"),"OnItemDirectoryInit",itemDirectory);
        string bookId=(string)M("EditorHandbook").GetField("BookId",F)!.GetRawConstantValue()!;
        check(((IList)Call(N("ModHelper"),"GetPaperBookIds",modId)!).Contains(bookId) &&
            items.Contains(Read(bookItem,"id")), "native registry exposes the handbook factory in ModItemDirectory");
        var bookEntry=Call(N("PaperBookRegistry"),"Resolve",modId+":"+bookId)!;
        check(ReferenceEquals(Read(bookEntry,"data"),handbook),
            "gift and merchant paper ID resolves to the registered handbook");
        var nativeItems=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
        bool Missing() => (bool)Call(M("EditorHandbook"),"MissingFrom",nativeItems)!;
        object AddItem(string id)
        {
            var item=RuntimeHelpers.GetUninitializedObject(N("GameItemElement"));
            N("GameItem").GetProperty("identifier",F)!.SetValue(item,id);
            nativeItems.Add(item);
            return item;
        }
        check(Missing(), "an empty hidden stash allows Jackson to replace a missing handbook");
        nativeItems.Add(null);
        check(Missing(), "empty entries in the hidden stash are ignored like the native chemistry check");
        var guide=AddItem("chemistry_guide");
        var otherItem=AddItem("chemistry_guide_adv");
        check(Missing(), "neither chemistry manual suppresses the editing handbook");
        var editorBook=AddItem((string)Read(bookItem,"id"));
        check(!Missing(), "Jackson detects an editing handbook after unrelated items in the parked list");
        // Exercise the real game's sound setters and the production postfix without creating a Unity scene.
        var audioPatch=M("EditorHandbookAudio");
        var registryFactory=N("PaperBookRegistry").GetMethod("CreateItem",F)!;
        bool Invokes(MethodBase method,MethodInfo callee) => Instructions(method).Cast<object>()
            .Any(i=>Equals(Read(i,"operand"),callee));
        foreach (var machineType in new[]{"Duplicator","OvernightEditor"})
            check(Invokes(M(machineType).GetConstructors(F).Single(ctor=>!ctor.IsStatic),
                M("EditorBodyDrop").GetMethod("Bind",F)!), machineType+" binds its disc input for direct drops");
        var initBook=N("BookHelper").GetMethod("InitGuide",F)!;
        var initPaper=N("BookHelper").GetMethod("InitPaperGuide",F)!;
        var factorySteps=Instructions(registryFactory).Cast<object>().Select(Method).ToList();
        check(resolved.Contains(initPaper) && Invokes(registryFactory,initPaper) &&
            factorySteps.IndexOf("ApplyItemSprite")>=0 &&
            factorySteps.IndexOf("ApplyItemSprite")<factorySteps.IndexOf("InitPaperGuide") &&
            Invokes(N("MiscItemDirectory").GetMethod("ChemistryGuide",F)!,initBook) &&
            Invokes(audioPatch.GetMethod("Postfix",F)!,initBook),
            "paper guides receive the sprite before sound setup and the handbook reuses ChemistryGuide handling");
        (string,string) Sounds(object item) =>
            ((string)N("GameItem").GetProperty("soundDragStart",F)!.GetValue(item)!,
             (string)N("GameItem").GetProperty("soundDragEnd",F)!.GetValue(item)!);
        Call(N("BookHelper"),"InitGuide",guide);
        Call(N("BookHelper"),"InitPaperGuide",editorBook);
        var paperSounds=Sounds(editorBook);
        var atlas=N("GameItem").GetProperty("spriteAtlasPath",F)!;
        atlas.SetValue(editorBook,modId);
        Call(audioPatch,"Postfix",editorBook);
        check(Sounds(editorBook)==Sounds(guide) && Sounds(guide)==("book_drag","book_drop") &&
              Sounds(editorBook)!=paperSounds, "editor handbook matches native book pickup and drop sounds");
        Call(N("BookHelper"),"InitPaperGuide",editorBook);
        atlas.SetValue(editorBook,"other_mod");
        Call(audioPatch,"Postfix",editorBook);
        check(Sounds(editorBook)==paperSounds,"a foreign book with a matching item ID retains its paper sounds");
        Call(N("BookHelper"),"InitPaperGuide",otherItem);
        atlas.SetValue(otherItem,modId);
        Call(audioPatch,"Postfix",otherItem);
        check(Sounds(otherItem)==paperSounds,"other paper items using this mod's textures retain their sounds");
        var elements=chrome.Concat(pages.Cast<object>().SelectMany(page=>((IEnumerable)Read(page,"elements")).Cast<object>())).ToArray();
        check(new[]{"close","zoom","flip_left","flip_right","page_indicator"}.All(id=>chrome.Count(el=>(string?)Read(el,"action")==id)==1) &&
            elements.Select(el=>Read(el,"id")).Distinct().Count()==elements.Length,
            "paper navigation has all native actions and distinct element IDs");
        var art=elements.Select(el=>(string?)Read(el,"sprite")).Append((string)Read(handbook,"background"))
            .Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct();
        check(art.All(s=>s=="items_tool/battery100" || (s!.StartsWith(modId+":",StringComparison.Ordinal) &&
            new[]{"Items","Paper"}.Any(folder=>File.Exists(Path.Combine(root,"Textures",folder,s[(modId.Length+1)..]+".png"))))),
            "handbook illustrations and navigation sprites resolve in the release");
        var keys=elements.Where(el=>(string)Read(el,"type")=="text" && (string)Read(el,"id")!="page_indicator")
            .Select(el=>(string)Read(el,"loc")).Append((string)Read(bookItem,"nameLoc")).Append((string)Read(bookItem,"descriptionLoc")).ToArray();
        foreach(string language in new[]{"zh","en","ja","ru"})
        {
            var rows=File.ReadAllLines(Path.Combine(root,"Localization",language+".csv"));
            check(keys.All(key=>rows.Count(s=>s.StartsWith(key+",",StringComparison.Ordinal))==1 &&
                !string.IsNullOrWhiteSpace((string)Call(loader,"ParseCsvValue",
                    rows.Single(s=>s.StartsWith(key+",",StringComparison.Ordinal))[(key.Length+1)..])!)),
                $"all seven handbook pages have unique {language} text keys, including repair labels");
        }
        var repairs=((IEnumerable)M("FaultCatalog").GetField("All",F)!.GetValue(null)!).Cast<object>().ToArray();
        var repairArt=repairs.Select(f=>f.GetType().GetField("Item4")!.GetValue(f)).Distinct()
            .Select(kind=>(string)Call(M("SpriteKeys"),"EditChip",kind,true)!).ToArray();
        var repairPage=((IEnumerable)Read(pages[6]!,"elements")).Cast<object>().ToArray();
        check(repairArt.Length==8 && repairArt.All(key=>Size(key,16,16) &&
            repairPage.Any(el=>(string?)Read(el,"sprite")==modId+":"+key)) &&
            repairArt.Select(key=>Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root,"Textures","Items",key+".png")))).Distinct().Count()==8,
            "repair reference uses all eight distinct 16x16 production chip sprites");
        var manual=M("BraindanceMachineManual");
        Call(manual,"Register",itemDirectory);
        check(new[]{"EditorId","CopierId","CutterId","PrinterId"}.All(key=>items.Contains(manual.GetField(key,F)!.GetRawConstantValue()!)),
            "native registry resolves all three dedicated machine manuals");
        var catalog=((IEnumerable)M("EditorCommerceRules").GetField("RegisteredChips",F)!.GetValue(null)!).Cast<object>().ToArray();
        var editorPanel = M("EditorPanel");
        var closing = Instructions(editorPanel.GetMethod("DisposePanel", F)!).Cast<object>()
            .Select(Method).OfType<string>().ToList();
        int hide = closing.IndexOf("SetActive"), focus = closing.IndexOf("get_currentSelectedGameObject");
        int transform = closing.IndexOf("get_transform");
        check(hide >= 0 && hide < focus && focus < transform &&
            closing.Skip(focus + 1).Take(transform - focus - 1).Contains("op_Inequality"),
            "editor releases its input shield and checks Unity object lifetime before reading the selected transform");
        var editorFilters = (string[])editorPanel.GetField("Filters", F)!.GetValue(null)!;
        bool Visible(int tab, int lane, bool matched, bool only, bool available, string query) =>
            (bool)Call(editorPanel, "Visible", tab, lane, matched, only, available, "Dolby Audio 音频失真", query)!;
        check(Visible(0, 0, true, true, true, "音频") && !Visible(0, 0, false, true, true, "") &&
            Visible(1, 0, false, true, true, "DOLBY") && !Visible(1, 0, true, true, false, "") &&
            Visible(1, 0, true, false, false, "") && !Visible(1, 0, true, false, true, "unrelated") &&
            Enumerable.Range(0, 5).All(lane => Enumerable.Range(2, 5).All(tab =>
                Visible(tab, lane, false, true, true, "") == (tab == lane + 2))),
            "editor matching, all, five categories and inventory filter compose with chip and trait search");
        int HeightFor(int cards) => (int)Call(editorPanel, "ContentHeight", cards)!;
        check(HeightFor(0) == 203 && HeightFor(6) == 203 && HeightFor(7) == 310 && HeightFor(9) == 310,
            "editor fits two three-chip rows and scrolls to the entire next row");
        object Operation(string name) => Enum.Parse(M("EditKind"), name);
        bool Match(bool matched, string edit, string? id) => (bool)Call(editorPanel, "MatchesFault", matched, Operation(edit), id)!;
        check(Match(true,"Dolby","audio-distortion") && !Match(true,"Dolby","noise") && Match(true,"Dolby",null) &&
            !Match(false,"Dolby","audio-distortion") && Match(true,"PremiumEdit","rough-cut") &&
            Match(true,"FootageRepair","screen-tearing") && Match(true,"FootageRepair","low-picture-quality") &&
            !Match(true,"Replay","low-picture-quality"), "fault buttons narrow owned matches to the exact repair");
        var moduleFactory = Instructions(M("AdvancedComputeModule").GetMethod("Create",F)!).Cast<object>().Select(Method).ToArray();
        var moduleLabels = Instructions(M("AdvancedComputeModule").GetMethod("ApplyLabels",F)!).Cast<object>().Select(Method).ToArray();
        check(moduleFactory.Count(name => name == "ApplyLabels") == 2 && moduleFactory.Contains("set_onLoaded") &&
            moduleLabels.Contains("set_name") && moduleLabels.Contains("set_shortDescription"),
            "new and restored compute modules refresh both localized labels");
        var waveAssets = Instructions(M("EditorWaveView").GetMethod("Build",F)!).Cast<object>()
            .Select(i => Read(i,"operand")).OfType<string>().ToArray();
        check(waveAssets.Contains("bd-shell-ui-arrow-right") && Size("bd-shell-ui-arrow-right",16,16),
            "signal comparison uses the packaged arrow independently of the active font");
        object Recording(string faults, string edit = "None") => Call(M("RecordingContent"),"Read","food","real-pain",faults,
            Operation(edit),false,false,600,0,Enum.Parse(M("RentalMode"),"None"),false)!;
        object Simulate(object disc, string edit) => M("RecordingContent").GetMethod("Apply", F)!.Invoke(disc,new[]{Operation(edit)})!;
        var discWithFaults = Recording("audio-distortion,noise,screen-tearing,low-picture-quality");
        var repairedAudio = Simulate(discWithFaults, "Dolby");
        var repeatRepair = Recording("audio-distortion", "Dolby");
        var leased = Simulate(discWithFaults, "Rental");
        var proof=new Dictionary<string,object>();
        foreach(string language in new[]{"zh","en","ja","ru","es","pl"})
        {
            var rows=File.ReadAllLines(Path.Combine(root,"Localization",language+".csv"));
            string Local(string key)=>(string)Call(loader,"ParseCsvValue",rows.Single(s=>
                s.StartsWith(key+",",StringComparison.Ordinal))[(key.Length+1)..])!;
            var notice = Local("update_note_body_1.0.11").Split('\n');
            check(notice.Length == 4 && notice.All(line => line.StartsWith("- ") && line.Length > 2) &&
                notice[3].Contains(Local("shell_unlock_ready")) && !string.IsNullOrWhiteSpace(Local("update_note_body_1.0.10-b")),
                language + " feature note has four entries and preserves the previous note");
            string Delta(object a, object b, int lane) =>
                (string)Call(M("EditorPreviewChanges"), "Text", a, b, lane, (Func<string,string>)Local)!;
            string Removed(string key) => "<color=#F0B56F><s>[" + Local(key) + "]</s></color>";
            string Added(string key) => "<color=#9CDB73>+[" + Local(key) + "]</color>";
            check(Delta(discWithFaults, repairedAudio, 0) == Removed("content_audio-distortion")+" "+Added("edit_effect_Dolby") &&
                Delta(discWithFaults, repairedAudio, 1) == "" && Delta(discWithFaults, discWithFaults, 0) == "" &&
                Delta(repeatRepair, Simulate(repeatRepair,"Dolby"), 0) == Removed("content_audio-distortion") &&
                Delta(discWithFaults, Simulate(discWithFaults,"FootageRepair"), 1) ==
                    Removed("content_low-picture-quality")+" "+Removed("content_screen-tearing")+" "+Added("edit_chip_footage_repair_effect") &&
                Delta(discWithFaults, Simulate(discWithFaults,"PainReduction"), 2) ==
                    Removed("content_real-pain")+" "+Added("edit_chip_pain_reduction_effect") &&
                Delta(discWithFaults, Simulate(discWithFaults,"Replay"), 3) == Added("edit_chip_replay_effect") &&
                Delta(leased, Simulate(leased,"TrackedRental"), 3) == Removed("edit_effect_Rental")+" "+Added("edit_effect_TrackedRental") &&
                Delta(leased, Simulate(leased,"RemoveRental"), 3) == Removed("edit_effect_Rental"),
                language+" actual preview deltas for repairs, existing effects, replacement, replay and rental");
            check(editorFilters.All(key=>!string.IsNullOrWhiteSpace(Local(key))) &&
                string.Format(Local("editor_selected"), 2, 3).Contains("2/3") &&
                string.Format(Local("editor_matched"), 7).Contains("7") &&
                string.Format(Local("editor_plan_modules"), 4).Contains("4") &&
                !string.IsNullOrWhiteSpace(Local("editor_search")) && !string.IsNullOrWhiteSpace(Local("editor_start")),
                language+" graphic editor tabs, matching count, selection and controls");
            var upgrades = Local("bd_machine_editor_manual_upgrades").Replace("\\n","\n").Split('\n');
            check(!Local("advanced_compute_module_desc").Any(char.IsDigit) && upgrades.Length == 4 &&
                upgrades.Select((line, i) => line.StartsWith((i+1).ToString())).All(ok => ok) &&
                upgrades[0].Contains("25") && upgrades[2].Contains('2') && upgrades[3].Contains('3') &&
                new[]{"editor_update_plan","editor_cancel_plan","editor_rent_hint","editor_tracked_hint",
                    "editor_ad_hint","editor_hidden_hint","editor_remove_hint","editor_mask_hint","editor_mosaic_hint"}
                    .All(key => Local(key).Length > 0 && !Local(key).Any(char.IsDigit)),
                language+" editor upgrade tiers in manual, plan controls and short functional hints");
            check(new[]{"shell_styles","shell_favorites","shell_favorite_empty","shell_favorite_undo"}
                .All(key=>!string.IsNullOrWhiteSpace(Local(key))) &&
                string.Format(Local("shell_favorite_count"),19).Contains("19"),
                language+" printer favorites controls, empty state, undo and formatted count");
            var chips=catalog.Select(c=>{
                string Get(string prop)=>c.GetType().GetProperty(prop,F)!.GetValue(c)!.ToString()!;
                return new {label=Get("Label"),name=Local(Get("Label")),edit=Get("Edit"),description=(string)Call(M("ExpansionMod"),
                    "ChipDescription",c,(Func<string,string>)Local)!};
            }).ToArray();
            string Desc(string edit) => chips.Single(x=>x.edit==edit && x.label!="auto_rough_cut_chip").description;
            var repairLines = new (string edit, string[] faults)[] {
                ("Stabilization", new[]{"screen-shake"}), ("Dolby", new[]{"audio-distortion"}),
                ("PremiumEdit", new[]{"rough-cut"}), ("ColorCorrection", new[]{"color-shift"}),
                ("FrameInterpolation", new[]{"motion-stutter"}),
                ("FootageRepair", new[]{"low-picture-quality","screen-tearing"}),
                ("SensoryRemapping", new[]{"poor-quality","sensory-mismatch"})
            };
            check(repairLines.All(pair => Desc(pair.edit).Split('\n') is [_, var detail] &&
                detail == string.Format(Local("edit_chip_repair_desc"),
                    string.Join(Local("tape_list_sep"), pair.faults.Select(id => "[" + Local("content_" + id) + "]")))) &&
                Desc("Denoise").Contains("[" + Local("content_noise") + "]") &&
                !Desc("SlowMotion").Contains('\n') && !Desc("Mosaic").Contains('\n') &&
                Local("betterfeel_supply_ad_hint").Length > 0, language + " chip repair lines and supplier hint");
            if (language is not ("zh" or "en")) continue;
            var strings=rows
                .Where(s=>s.StartsWith("bd_handbook_",StringComparison.Ordinal)).Select(s=>s.Split(',',2))
                .ToDictionary(s=>s[0],s=>(string)Call(loader,"ParseCsvValue",s[1])!);
            check(keys.Where(k=>k.StartsWith("bd_handbook_",StringComparison.Ordinal)).All(k=>strings.TryGetValue(k,out var v)&&!string.IsNullOrWhiteSpace(v)) && strings.Count==keys.Where(k=>k.StartsWith("bd_handbook_",StringComparison.Ordinal)).Distinct().Count(),
                $"native CSV reader resolves every {language} handbook text and item label");
            check(string.Format(Local("sv_disc_blood"),"READER").Contains("READER") &&
                Local("sv_disc_no_edit").Length>0 && Local("sv_disc_no_copy").Length>0,
                $"{language} Surplus Value original disc hint and machine messages");
            check(upperIds.All(id=>!string.IsNullOrWhiteSpace(Local("primary_theme_"+id))),
                $"{language} labels for all ten exclusive upper actor topics via native CSV reader");
            check(new[] {"theme","special","request","trait","auto","confirm","confirm_auto","pay","repick","retheme"}
                .All(key=>!string.IsNullOrWhiteSpace(string.Format(Local("actor_upper_"+key),"A","B",100))),
                $"{language} upper actor choices and confirmation text load through the native CSV reader");
            bool Request(string profile, string suffix="")
            {
                string text=string.Format(Local(profile+"_request_extra"+suffix),"CLASS1","THEME2","EXTRA3");
                return Local(profile+"_greet"+suffix).Length>0 &&
                    new[]{"CLASS1","THEME2","EXTRA3"}.All(text.Contains);
            }
            check(new[]{"","_shift","_repeat","_payday"}.All(key=>Request("buyer_regular",key)) &&
                Request("buyer_showcase_hobbyist") && Request("buyer_showcase_upper"),
                $"{language} all six scripts resolve the classification, primary theme and extra placeholders");

            var names=new[]{"buyer_black_name","buyer_regular_name","buyer_upper_black_name","buyer_tourist_black_name",
                "buyer_black_dealer_name","buyer_showcase_hobbyist_name","buyer_showcase_upper_name",
                "street_recording_name","street_recording_delivery_name"}.Select(Local).ToArray();
            check(names.All(s=>!string.IsNullOrWhiteSpace(s)) && names.Distinct().Count()==names.Length,
                language+" buyer, street recording and handover titles are all distinct");
            bool Paged(string key,int minimum)
            {
                string line=Local(key);
                var pages=(string[])Call(M("DialoguePages"),"Split",line)!;
                return pages.Length>=minimum && pages.All(p=>!string.IsNullOrWhiteSpace(p)) &&
                    string.Concat(pages)==line.Replace("\r","").Replace("\n","") &&
                    (language!="zh" || pages.SequenceEqual(line.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) &&
                        pages.All(p=>p.Length<=41));
            }
            var collectionKeys = new[]{"cinema_title_ultimate-romance","cinema_gold_desc","cinema_gold_locked",
                "cinema_collection_name","cinema_collection_desc","cinema_collection_owned",
                "cinema_collection_missing","collector_name","collector_intro","collector_give","collector_full",
                "collector_return","collector_keep","collector_sold","collector_declined","collector_retry","collector_later"};
            check(collectionKeys.All(key=>!string.IsNullOrWhiteSpace(Local(key))) &&
                string.Format(Local("cinema_gold_name"),"FILM").Contains("FILM") &&
                string.Format(Local("cinema_collection_count"),7,22).Contains("7/22") &&
                new[]{"collector_offer","collector_sell"}.All(key=>string.Format(Local(key),50000).Contains("50000")),
                language+" native CSV resolves case labels, progress and both quoted prices");
            check(Paged("collector_intro",3) && Paged("collector_give",2) && Paged("collector_return",3) &&
                Paged("collector_offer",2) && Paged("collector_sold",3), language+" collector dialogue preserves authored breaks");
            check(!string.IsNullOrWhiteSpace(Local("bianca_reward_full")), language+" Bianca delivery retry notification");
            var officerGreeting=Local("sv_sec_case_greeting");
            string[] officerClues=language=="zh" ? new[]{"垃圾站","加班","准备结案","休个假","抓获凶手","找不到更多线索"} :
                new[]{"waste station","overtime","close the case","time off","catch the killer","out of leads"};
            check(Paged("sv_sec_case_greeting",7) && officerClues.All(clue=>officerGreeting.Contains(clue,StringComparison.Ordinal)) &&
                !officerGreeting.Contains(language=="zh" ? "超梦" : "braindance",StringComparison.OrdinalIgnoreCase),
                language+" Mia officer greeting hints at the case closing without requesting the disc");
            check(Local("buyer_black_dealer_name").Length>0 && Paged("buyer_black_dealer_greet",4) &&
                Paged("bianca_intro",10) && Paged("betterfeel_phone_intro",2),
                language+" dealer, Bianca and phone pages preserve every non-break character via native CSV reader");
            if (language=="zh")
            {
                string[] StoryPages(string type,string key) =>
                    (string[])Call(M("DialoguePages"),"Split",Call(M(type),"Text",key,true))!;
                check(StoryPages("SurplusValueOfficer","sv_sec_alarm").SequenceEqual(new[]{"然后按下柜台下面的报警按钮。"}) &&
                    StoryPages("SurplusValueShopping","sv_shop_7_b").SequenceEqual(new[]{
                        "我找到了一份录制超梦的工作。","一次就能有1200信用点的报酬。"}) &&
                    StoryPages("SurplusValueSeller","sv_nail_remember").SequenceEqual(new[]{
                        "如果他再来，确保他带来的东西还留在柜台上。","然后按下柜台下面的报警按钮。"}),
                    "Surplus Value preserves entire job, pay and alarm instructions in both speech and recall");
            }
            var cutterText=strings["bd_handbook_p1_cutter_text"];
            check(Local("finished_with_theme")=="{0}-({1})" &&
                new[]{"","_home","_used"}.All(k=>Local("buyback_supplier_greet"+k).Length>0 &&
                    Local("buyback_supplier_offer"+k).Length>0) &&
                Local("cinema_name").Contains("{0}") && Local("cinema_locked").Length>0 &&
                Local("reader_master_value").Contains("50%"),language+" disc formats, locked hint and paired greetings");
            var slip=Local("bd_machine_cutter_manual_body");
            check(!Local("bd_machine_cutter_power").Any(char.IsDigit) && Local("rough_cutter_consumption").Contains("{0}") &&
                !rows.Any(line=>line.StartsWith("bd_machine_cutter_range_")) &&
                activeIds.Concat(retiredIds).Concat(commissions).All(id=>Local("primary_theme_"+id).Length>0) &&
                Paged("street_recording_offer",language=="zh"?3:2) &&
                Local("street_recording_quote").Contains("{1}") &&
                fresh.Concat(previous).All(id=>Local("content_"+id).Length>0),
                $"{language} cutter readout, active and archived topic labels");
            var editorSlip=Local("bd_machine_editor_manual_body");
            var apprenticeGift=Local("apprentice_service_cash_desc");
            var gift=Local("editor_service_cash_desc");
            string bookName=language=="zh"?"超梦编辑入门手册":"Braindance Editing Handbook";
            bool CutterGuide(string text) =>
                text.Contains(language=="zh"?"原始母带":"raw master",StringComparison.OrdinalIgnoreCase) &&
                text.Contains(language=="zh"?"增益":"gain",StringComparison.OrdinalIgnoreCase) &&
                !text.Contains(Local("rough_cutter_start"),StringComparison.OrdinalIgnoreCase) &&
                !text.Contains(Local("rough_cutter_finish"),StringComparison.OrdinalIgnoreCase) &&
                !text.Contains("\\n");
            check(CutterGuide(cutterText) && (language=="zh"
                ? slip=="放入超梦母带和粗剪芯片，接入电源。\n选中轨道，点击移动的空白片段将其剪除。\n剪完后通过按钮或旋钮调节该轨增益达到合适位置。\n消耗电量即可完成粗剪，将母带制成超梦。"
                : CutterGuide(slip)) &&
                !editorSlip.Contains(language=="zh"?"粗剪":"rough cut",StringComparison.OrdinalIgnoreCase) &&
                apprenticeGift.Contains(bookName,StringComparison.OrdinalIgnoreCase) &&
                apprenticeGift.Contains(language=="zh"?"超梦霓虹灯牌":"Neon Braindance Sign",StringComparison.OrdinalIgnoreCase) &&
                Size("bd-apprentice",36,36) &&
                gift.Contains(language=="zh"?"高级超梦编辑设备":"Braindance Editor",StringComparison.OrdinalIgnoreCase) &&
                !gift.Contains(language=="zh"?"手册":"handbook",StringComparison.OrdinalIgnoreCase) &&
                !gift.Contains(Local("rough_cut_chip_slot"),StringComparison.OrdinalIgnoreCase),
                $"native {language} rough cutter overview without button prompts and Wild gift summary");
            check(chips.Length==33 && chips.Select(x=>x.name).Distinct().Count()==chips.Length &&
                chips.All(x=>x.name.StartsWith(language=="zh"?"编辑芯片[":"Edit Chip [") && x.name.EndsWith(']') &&
                    !x.description.Contains("[[") && !x.description.Contains('<') && !x.description.Contains('>') &&
                    !System.Text.RegularExpressions.Regex.IsMatch(x.description,@"\{\d+\}")) &&
                !rows.Any(x=>x.StartsWith("edit_chip_base_value,")||x.StartsWith("edit_chip_purchase_price,")),
                $"{language} all 33 chip descriptions are wrap-safe plain text with no duplicate price lines");
            check(chips.Single(x=>x.label=="auto_rough_cut_chip").description==Local("auto_rough_cut_chip_desc") &&
                Size("edit-chip-e-auto-rough-cut",16,16),language+" automatic chip has dedicated copy and native-size art");
            foreach (var (edit, slug, requiredTrait) in new[]{("PainReduction","pain_reduction","real-pain"),
                ("VertigoSuppression","vertigo_suppression","vertigo")})
            {
                var required = "["+Local("content_"+requiredTrait)+"]";
                var added = "["+Local("edit_chip_"+slug+"_effect")+"]";
                check(Desc(edit)==string.Format(Local("edit_chip_replace_desc"),added,required) &&
                    Desc(edit).Split(required,StringSplitOptions.None).Length==3,
                    $"{language} {edit} states both the replacement and its prerequisite");
            }
            int Percent(string type,string property) => (int)M(type).GetProperty(property,F)!.GetValue(null)!;
            var cut = 100-Percent("TapeMarketRules","ExplicitAdPercent");
            var commission = Percent("TapeMarketRules","CommissionPercent");
            var rentalPrice = Percent("RentalRules","SalePercent");
            var dailyRent = Percent("RentalRules","RentPercent");
            check(Desc("RoughCut")==Local("rough_cut_chip_desc") &&
                Desc("Denoise")==Local("edit_chip_function_denoise") &&
                Desc("Mosaic")==Local("edit_chip_function_mosaic") &&
                Desc("ExplicitAdvertising")==string.Format(Local("edit_chip_function_explicit_ad"),cut,commission) &&
                Desc("HiddenAdvertising")==string.Format(Local("edit_chip_function_hidden_ad"),commission) &&
                Desc("Rental")==string.Format(Local("edit_chip_function_rental"),rentalPrice,dailyRent) &&
                Desc("TrackedRental")==string.Format(Local("edit_chip_function_tracked_rental"),rentalPrice,dailyRent) &&
                Desc("RemoveRental")==string.Format(Local("edit_chip_remove_rental_desc"),"["+Local("edit_effect_Rental")+"]"),
                $"{language} function-specific descriptions use the current pricing rules");
            if (preview!=null) proof[language]=chips;
        }
        if(preview!=null) File.WriteAllText(preview,System.Text.Json.JsonSerializer.Serialize(proof));
        var matching=Directory.GetFiles(Path.Combine(root,"Textures","Items"),"chip-b*-horizontal.png");
        check(matching.Length==9 && matching.All(f=>Size(Path.GetFileNameWithoutExtension(f).Replace("-horizontal",""),16,32)) &&
            new[]{"legacy-master","legacy-carrier","legacy-finished-placeholder"}.All(k=>Size(k,16,16)),
            "all nine upright media and three 1x1 variants are available");
        var compat=M("NativeSaveCompatibility");
        var store=RuntimeHelpers.GetUninitializedObject(N("PlayerStore"));
        N("PlayerStore").GetField("instance",F)!.SetValue(null,store);
        // Exercise the actual save hooks with an in-memory store, including the pre-rename test build.
        {
            var recording=Guid.NewGuid();
            var json=System.Text.Json.JsonSerializer.Serialize(new {Scene=20, Due=56, Discs=new[]{recording}, Torture=recording});
            void Save(string key,string value) => Call(N("ModHelper"),"SetModData",modId,key,value);
            string Load(string key) => (string)Call(N("ModHelper"),"GetModData",modId,key,"")!;
            Guid Reload()
            {
                Call(story,"Restore");
                return (Guid)M("Tape").GetProperty("SurplusValueRecordingId",F)!.GetValue(null)!;
            }
            const string oldKey="first_hand_v1", newKey="surplus_value_v1";
            check(Reload()==Guid.Empty && Load(newKey)=="", "older saves without story data remain untouched");
            Save(oldKey,json);
            check(Reload()==recording && Reload()==recording && Load(newKey)=="", "pre-rename story loads without writing or losing the original");
            Call(story,"Write",Call(story,"ReadData"));
            check(Load(newKey).Contains(recording.ToString()) && Load(oldKey)==json && Reload()==recording,
                "next story update uses only the Surplus Value key");
            Save(newKey,"{\"Scene\":0}");
            check(Reload()==Guid.Empty && Load(oldKey)==json, "new progress takes precedence over an older test snapshot");
        }
        var phoneType=N("StorePhoneClient");
        var phoneMapType=typeof(Dictionary<,>).MakeGenericType(typeof(long),phoneType);
        var phones=(IDictionary)Activator.CreateInstance(phoneMapType)!;
        object Contact(bool own,int cooldown)
        {
            object phone=Activator.CreateInstance(phoneType)!;
            Set(phone,"dialogFuncId",own?"braindance_expansion.betterfeel.contact":"unrelated");
            Set(phone,"locID",own?"braindance_expansion_betterfeel_phone_name":"unrelated");
            Set(phone,"phoneState",Enum.Parse(phoneType.GetNestedType("PhoneState")!,cooldown>0?"Cooldown":"Regular"));
            Set(phone,"currentCooldown",cooldown); Set(phone,"cooldownDuration",4);
            return phone;
        }
        object prior=Contact(true,3), foreign=Contact(false,0), duplicate=Contact(true,0);
        Set(duplicate,"dialedBefore",true);
        phones[85331L]=prior; phones[80001L]=foreign; phones[80002L]=duplicate;
        check(Call(compat,"MigrateContact",phones,80001L)==null && phones.Count==3 && ReferenceEquals(phones[80001L],foreign),
            "a foreign number is never overwritten");
        check(ReferenceEquals(Call(compat,"MigrateContact",phones,80002L),prior) && phones.Count==2 &&
            (bool)Read(prior,"dialedBefore") && (int)Read(prior,"currentCooldown")==3,
            "old and duplicated contacts merge without clearing cooldown or dial history");
        Set(store,"PhoneClientDict",phones);
        const string black="BRAINDANCE_EXPANSION_BLACK_TRAFFICKING", regular="CONTRABAND_TRAFFICKING";
        foreach(var kinds in new[]{new[]{black},new[]{black,"FRAUD",regular},new[]{regular,"FRAUD",black}})
        {
            object security=Activator.CreateInstance(N("SecData"))!;
            Set(store,"secData",security);
            var names=kinds.ToList();
            var active=kinds.Select(k=>k==black?1200:k==regular?60:7).ToList();
            var lifetime=active.Select(n=>n+25).ToList();
            Set(security,"crimeTypes",names); Set(security,"crimeAmount",active); Set(security,"crimeAmountTotal",lifetime);
            var parameters=new object?[]{store,null};
            Call(compat,"Prefix",parameters);
            var savedNames=(List<string>)Read(security,"crimeTypes");
            var savedActive=(List<int>)Read(security,"crimeAmount");
            var savedLifetime=(List<int>)Read(security,"crimeAmountTotal");
            check(!savedNames.Contains(black) && savedNames.Count(x=>x==regular)==1 &&
                active.Sum()==savedActive.Sum() && lifetime.Sum()==savedLifetime.Sum() &&
                (bool)N("SecData").GetMethod("IsStringOperation",F)!.Invoke(security,null)!,
                "original unpatched security code sees the full saved amount");
            var savedPhones=(IDictionary)Read(store,"PhoneClientDict");
            check(savedPhones.Count==1 && ReferenceEquals(savedPhones[80001L],foreign),"native save contains no orphan phone entry");
            Call(compat,"Finalizer",parameters);
            check(ReferenceEquals(names,Read(security,"crimeTypes")) && ReferenceEquals(phones,Read(store,"PhoneClientDict")) &&
                ReferenceEquals(active,Read(security,"crimeAmount")) && ReferenceEquals(lifetime,Read(security,"crimeAmountTotal")),
                "save finalizer restores the actual live dictionaries and lists");
            Set(security,"crimeTypes",savedNames); Set(security,"crimeAmount",savedActive); Set(security,"crimeAmountTotal",savedLifetime);
            Call(compat,"RestoreAfterLoad"); Call(compat,"RestoreAfterLoad");
            check(names.SequenceEqual((List<string>)Read(security,"crimeTypes")) &&
                active.SequenceEqual((List<int>)Read(security,"crimeAmount")) &&
                lifetime.SequenceEqual((List<int>)Read(security,"crimeAmountTotal")),
                "active and lifetime crime rows round-trip in order, repeated load is idempotent");
            Call(compat,"Prefix",parameters);
            var frozen=(List<int>)Read(security,"crimeAmount");
            frozen[((List<string>)Read(security,"crimeTypes")).IndexOf(regular)]=0;
            Call(compat,"RestoreAfterLoad");
            check(!((List<string>)Read(security,"crimeTypes")).Contains(black) && frozen.Sum()<1200,
                "no stale evidence replay after a case was reset outside the mod");
            Call(compat,"Finalizer",parameters);
        }
        var restored=Contact(true,0);
        Call(compat,"ReadPhone",restored);
        check((int)Read(restored,"currentCooldown")==3 && (bool)Read(restored,"dialedBefore") &&
            Read(restored,"phoneState").ToString()=="Cooldown","cooldown state survives native save projection");
        phoneType.GetMethod("OnNewDay",F)!.Invoke(restored,null);
        check((int)Read(restored,"currentCooldown")==2,"restored phone continues the native cooldown");
    }
}
