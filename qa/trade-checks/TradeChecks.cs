using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Collections;
using System.Reflection.Emit;

var dir = args[0];
AssemblyLoadContext.Default.Resolving += (c,n) =>
{
    string path = Path.Combine(dir, n.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
};
var native = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "Assembly-CSharp.dll"));
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type Get(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
int count = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    count++;
    Console.WriteLine("PASS " + message);
}
var pick = Get("ShowcaseRanking").GetMethod("PickOrdinaryBuyer", flags)!;
string? Buyer(int value, int day) => (string?)pick.Invoke(null, new object[]{value,day});
Check(Buyer(0, 14) == null && Buyer(1500,13) == "braindance_expansion.ordinary_buyer" &&
      Buyer(399,14) == "braindance_expansion.ordinary_buyer" && Buyer(400,14) == "braindance_expansion.showcase_hobbyist" &&
      Buyer(999,14) == "braindance_expansion.showcase_hobbyist" &&
      Buyer(1000,14) == "braindance_expansion.showcase_upper", "native day 14 gate and inclusive 400–999 middle tier");
var budget = Get("ShowcaseRanking").GetMethod("NewBuyerBudget", flags)!;
int Budget(bool upper, int day, Func<int,int> roll) => (int)budget.Invoke(null,new object[]{upper,day,roll})!;
Check(Budget(false,0,_=>0)==600 && Budget(false,0,n=>n-1)==750 &&
      Budget(true,0,_=>0)==1200 && Budget(true,0,n=>n-1)==1500 &&
      Budget(false,16,_=>0)==604 && Budget(true,16,_=>0)==1216, "approved tier budget endpoints and native-style date growth");
var harmonyAssembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"0Harmony.dll"));
var processor = harmonyAssembly.GetType("HarmonyLib.PatchProcessor",true)!;
var getIL = processor.GetMethods(flags).Single(m=>m.Name=="GetOriginalInstructions" && m.GetParameters().Length==2 && m.GetParameters()[1].ParameterType==typeof(System.Reflection.Emit.ILGenerator));
var ci = harmonyAssembly.GetType("HarmonyLib.CodeInstruction",true)!;
object? Operand(object node) => ci.GetField("operand")!.GetValue(node);
var wholesale = Get("BlackBuyerWholesale");
// The shipped Harmony has this extension, so native-only tests would miss a regression.
using (var pe = new PEReader(File.OpenRead(mod.Location))) {
    var metadata = pe.GetMetadataReader();
    Check(!metadata.MemberReferences.Select(metadata.GetMemberReference).Any(member =>
        metadata.GetString(member.Name) == "LocalIndex" && member.Parent.Kind == HandleKind.TypeReference &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name) == "CodeInstructionExtensions"),
        "release does not require Harmony CodeInstructionExtensions.LocalIndex");
}
var roll = wholesale.GetMethod("Roll",flags)!;
int PickRate(Func<int,int,int> rng) => (int)roll.Invoke(null,new object[]{rng})!;
Check(PickRate((min,max)=>min)==10 && PickRate((min,max)=>max)==20,
    "black BD wholesale roll includes both approved endpoints");
long Bulk(long value,int pct) => (long)wholesale.GetMethod("Discounted",flags)!.Invoke(null,new object[]{value,pct})!;
var nativePercent = native.GetType("RNG",true)!.GetMethod("CalculatePercentageOff",flags)!;
Check(Enumerable.Range(1,273).All(sum=>Enumerable.Range(10,11).All(percent=>Bulk(sum,percent) ==
    (int)nativePercent.Invoke(null,new object[]{sum,-percent})!)),
    "basket percent matches actual native whole-batch rounding");
long[] parts = {103,217,931,1443};
Check(Enumerable.Range(10,11).All(rate => {
    long subtotal=0, paid=0;
    foreach(long value in parts.Reverse()) { paid += Bulk(subtotal+value,rate)-Bulk(subtotal,rate); subtotal+=value; }
    return paid==Bulk(parts.Sum(),rate);
}), "checkout price allocation sums to the displayed one-time batch discount");
var nego = native.GetType("NegociationUIManager",true)!;
List<object> Rewritten(string patchClass,string target)
{
    var src = getIL.Invoke(null,new object?[]{nego.GetMethod(target,flags),null})!;
    return ((System.Collections.IEnumerable)wholesale.GetNestedType(patchClass,BindingFlags.NonPublic)!
        .GetMethod("Transpiler",flags)!.Invoke(null,new[]{src})!).Cast<object>().ToList();
}
bool CallsName(List<object> instructions,string name,Type owner) =>
    instructions.Any(node=>Operand(node) is MethodInfo method && method.Name==name && method.DeclaringType==owner);
var shown = Rewritten("TabletQuote","BuildBuying");
var confirm = Rewritten("ConfirmQuote","GetMultiSellValue");
var settled = Rewritten("NativeBatch","SellMultiple");
Check(CallsName(shown,"BatchTotal",wholesale) && CallsName(shown,"TotalLabel",wholesale) &&
      CallsName(confirm,"BatchTotal",wholesale) && CallsName(settled,"CanSell",wholesale) &&
      CallsName(settled,"Sell",wholesale),
    "actual native negotiation total, budget check and bulk-only checkout all bind to the wholesale hooks");
OpCode Op(object node) => (OpCode)ci.GetField("opcode")!.GetValue(node)!;
bool Calls(object node,string name) => Operand(node) is MethodInfo method && method.Name==name;
IList Source(string target) => (IList)getIL.Invoke(null,new object?[]{nego.GetMethod(target,flags),null})!;
List<object> Run(string patchClass,IList src) => ((IEnumerable)wholesale.GetNestedType(patchClass,BindingFlags.NonPublic)!
        .GetMethod("Transpiler",flags)!.Invoke(null,new[]{src})!).Cast<object>().ToList();
bool Ready() => (bool)wholesale.GetProperty("Ready",flags)!.GetValue(null)!;
wholesale.GetMethod("Enable",flags)!.Invoke(null,new object?[]{null});
Check(Ready(), "all three matching layouts enable wholesale together");
foreach (var quote in new[]{shown,confirm}) {
    int sum=quote.FindIndex(node => Calls(node,"SumNegociatedValue"));
    Check(quote.Count(node=>Calls(node,"SumNegociatedValue"))==1 && sum>0 && Op(quote[sum-1])==OpCodes.Dup &&
        Calls(quote[sum+1],"BatchTotal"),"one original SumNegociatedValue call is retained and receives the original list");
}
int Metadata(IEnumerable<object> nodes,string field)=>nodes.Sum(x=>((IList)ci.GetField(field)!.GetValue(x)!).Count);
foreach(var (target,patch,mutated) in new[]{("BuildBuying","TabletQuote",shown),("GetMultiSellValue","ConfirmQuote",confirm),("SellMultiple","NativeBatch",settled)}) {
    var original=Source(target).Cast<object>().ToList();
    Check(Metadata(mutated,"blocks")==Metadata(original,"blocks") && Metadata(mutated,"labels")==Metadata(original,"labels"),
        target+" label and exception block counts retained");
}
var clientType=native.GetType("StoreClient")!;
object Client(string id) {
    object c=RuntimeHelpers.GetUninitializedObject(clientType);
    clientType.GetField("identifier",flags)!.SetValue(c,id);
    return c;
}
var household = Client("citizenHousehold");
var basic=Client(Buyer(250,14)!);
// Exercise the same StoreClient identities, TagSpec and buying predicate as the tablet.
// With no Unity localization scene, ModHelper returns the requested key verbatim.
void CheckBuyerThemes()
{
    var buyers=Get("BraindanceBuyers");
    var row=buyers.GetNestedType("BuyerThemeRow",flags)!;
    var enabled=buyers.GetField("enabled",flags)!;
    var before=enabled.GetValue(null);
    var requests=buyers.GetField("Requests",flags)!.GetValue(null)!;
    var requestType=buyers.GetNestedType("TabletRequest",flags)!;
    var configure=Get("Balance").GetMethod("Load",flags)!;
    var styles=native.GetType("TabletStyle",true)!;
    var warned=(HashSet<string>)native.GetType("ModHelper",true)!.GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
    string[] topics={"romance","luxury-life","star-date"};
    foreach(var id in topics) warned.Add("braindance_expansion:primary_theme_"+id);
    foreach(var extra in new[]{"clear-audio","heavy-gore"}) warned.Add("braindance_expansion:content_"+extra);
    object Guest(string id)
    {
        var visitor=Client(id);
        var intent=clientType.GetField("clientIntent",flags)!;
        intent.SetValue(visitor,Enum.Parse(intent.FieldType,"BUY"));
        clientType.GetField("attractedType",flags)!.SetValue(visitor,"BRAINDANCE_EXPANSION_MEDIA");
        return visitor;
    }
    void Remember(object visitor,string theme,string extra,bool black=false,string classification="")
    {
        var req=Activator.CreateInstance(requestType,flags,null,new object[]{classification,theme,extra,black},null)!;
        requests.GetType().GetMethod("Add",flags)!.Invoke(requests,new[]{visitor,req});
    }
    (Array? Classification,Array? Themes,Array? Bonus) Tags(object? visitor)
    {
        var tags=(ITuple)row.GetMethod("Tags",flags)!.Invoke(null,new[]{visitor})!;
        return ((Array?)tags[0],(Array?)tags[1],(Array?)tags[2]);
    }
    object Field(object tag,string name)=>tag.GetType().GetField(name,flags)!.GetValue(tag)!;
    try
    {
        enabled.SetValue(null,true);
        Check(CallsName(shown,"BuildInfoBlock",nego) && Source("Rebuild").Cast<object>().Any(node=>Calls(node,"LayoutSection")),
            "native buyer layout still consumes the info block alongside wholesale pricing");
        Check(Tags(null)==default && Tags(household)==default && Tags(Guest("braindance_expansion.black_buyer"))==default,
            "a generic attraction, unrelated customer or absent buyer cannot invent a requested theme");
        warned.Add("braindance_expansion:tape_classification_life");
        foreach(var value in new[]{100,500,1100})
        {
            var visitor=Guest(Buyer(value,14)!);
            var id=topics[value==100?0:value==500?1:2];
            var expected=new[]{"primary_theme_"+id};
            Remember(visitor,id,"clear-audio",classification:"life");
            bool Matches()=>Tags(visitor).Themes!.Cast<object>().Select(t=>(string)Field(t,"text")).SequenceEqual(expected);
            Check(Matches() && Matches() && Tags(Guest(Buyer(value,14)!))==default,
                 $"one theme label survives a redraw and stay local to one visit at display value {value}");
            Check(Tags(visitor).Themes!.Cast<object>().All(t=>
                Field(t,"background").Equals(styles.GetField("TAG_INTEREST_BG",flags)!.GetValue(null)) &&
                Field(t,"textColor").Equals(styles.GetField("TAG_INTEREST_TEXT",flags)!.GetValue(null))),
                "theme chips use both native interest colors");
            var category=Tags(visitor).Classification!.Cast<object>().Single();
            Check((string)Field(category,"text")=="tape_classification_life" &&
                !Field(category,"textColor").Equals(styles.GetField("TAG_INTEREST_TEXT",flags)!.GetValue(null)) &&
                !Field(category,"textColor").Equals(styles.GetField("TAG_VARIETY_TEXT",flags)!.GetValue(null)),
                "classification has an independent display color");
            var bonus=Tags(visitor).Bonus!.Cast<object>().Single();
            Check((string)Field(bonus,"text")=="content_clear-audio" &&
                Field(bonus,"background").Equals(styles.GetField("TAG_VARIETY_BG",flags)!.GetValue(null)) &&
                Field(bonus,"textColor").Equals(styles.GetField("TAG_VARIETY_TEXT",flags)!.GetValue(null)),
                "one requested bonus has its own localized label and native purple colors");
            clientType.GetField("isBusinessComplete",flags)!.SetValue(visitor,true);
            Check(Tags(visitor)==default,"a completed transaction cannot retain either request row");
            clientType.GetField("isBusinessComplete",flags)!.SetValue(visitor,false);
            enabled.SetValue(null,false);
            Check(Tags(visitor)==default,"disabling buyer support leaves the native panel alone");
            enabled.SetValue(null,true);
            requests.GetType().GetMethod("Remove",new[]{clientType})!.Invoke(requests,new[]{visitor});
            Check(Tags(visitor)==default,"withdrawing the visit's preferences removes all tags");
        }
        var blackRequest=Guest("braindance_expansion.black_buyer");
        Remember(blackRequest,"","heavy-gore",true);
        var onlyBonus=Tags(blackRequest);
        Check(onlyBonus.Themes==null && (string)Field(onlyBonus.Bonus!.Cast<object>().Single(),"text")=="content_heavy-gore",
            "a black buyer can request a bonus alone without inventing a primary theme");
        var unnamed=Guest(Buyer(100,14)!);
        Remember(unnamed,"","clear-audio");
        Check(Tags(unnamed)==default,"an ordinary request without a primary cannot earn a bonus");
        var plain=Guest(Buyer(100,14)!);
        Remember(plain,topics[0],"");
        Check(Tags(plain).Themes?.Length==1 && Tags(plain).Bonus==null,"an empty extra never creates an empty label");
        configure.Invoke(null,new object?[]{"buyers.match.finalPricePercent=100\nbuyers.ordinary.themeExtraPricePercent=100",null});
        var noTip=Guest("braindance_expansion.black_buyer");
        Remember(noTip,"","heavy-gore",true);
        Check(Tags(noTip)==default,"a disabled black premium has no row");
        var noExtra=Guest(Buyer(1100,14)!);
        Remember(noExtra,topics[0],"clear-audio");
        Check(Tags(noExtra).Themes?.Length==1 && Tags(noExtra).Bonus==null,
            "equal theme-only and combined prices retain the themes without claiming an extra premium");
    }
    finally { configure.Invoke(null,new object?[]{null,null}); enabled.SetValue(null,before); }
}
CheckBuyerThemes();

var checkGen=native.GetType("StoreClientManager")!.GetNestedTypes(flags).Select(t=>t.GetMethod("<ClientGenCheck>b__0",flags)).Single(m=>m!=null)!;
foreach(var queue in new[]{new[]{household,basic},new[]{basic,household}}) {
    var ctx=RuntimeHelpers.GetUninitializedObject(checkGen.DeclaringType!);
    var ids=new HashSet<string>();
    checkGen.DeclaringType!.GetField("seenIdentifiers",flags)!.SetValue(ctx,ids);
    Check(queue.All(client=>!(bool)checkGen.Invoke(ctx,new[]{client})!) && ids.Count==2,
        "native dedup predicate keeps both showcase categories in this ordering");
}
var storeType=native.GetType("PlayerStore")!;
var store=RuntimeHelpers.GetUninitializedObject(storeType);
var deskType=native.GetType("StoreClientInstance")!;
var desk=RuntimeHelpers.GetUninitializedObject(deskType);
storeType.GetField("instance",flags)!.SetValue(null,store);
storeType.GetField("currentClientInstance",flags)!.SetValue(store,desk);
void SelectClient(object c)=>deskType.GetField("storeClient",flags)!.SetValue(desk,c);
var rateType=wholesale.GetNestedType("VisitRate",flags)!;
var rates=wholesale.GetField("Rates",flags)!.GetValue(null)!;
var black=Client("braindance_expansion.black_buyer");
rates.GetType().GetMethod("Add",flags)!.Invoke(rates,new[] { black,rateType.GetConstructors(flags).Single().Invoke(new object[]{10}) });
var items=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(native.GetType("GameItem")!))!;
int Total(int raw)=>(int)wholesale.GetMethod("BatchTotal",flags)!.Invoke(null,new object[]{items,raw})!;
SelectClient(black);
items.Add(null);
Check(Total(109)==109,"one item at the actual discounted customer preserves the native amount");
items.Add(null);
SelectClient(household);
Check(Total(int.MinValue)==int.MinValue && Total(int.MaxValue)==int.MaxValue && Total(418)==418,
    "unrelated client preserves native or externally patched int32 result without recalculating items");
SelectClient(Client("braindance_expansion.black_buyer"));
Check(Total(418)==418,"same ID without visit registration does not get wholesale");
SelectClient(black);
Check(Total(418)==377,"registered black buyer receives 10 percent basket discount once");
foreach (var (target,patch,anchor) in new[]{("BuildBuying","TabletQuote","ui_nego_total"),("BuildBuying","TabletQuote","GetSellableBackInvItems"),
    ("BuildBuying","TabletQuote","SumNegociatedValue"),("GetMultiSellValue","ConfirmQuote","SumNegociatedValue"),
    ("GetMultiSellValue","ConfirmQuote","GetSellableBackInvItems"),("SellMultiple","NativeBatch","SellItem"),("SellMultiple","NativeBatch","CanSellThisItem")}) {
    foreach(bool duplicate in new[]{true,false}) {
        var src=Source(target);
        object chosen=src.Cast<object>().Single(node=>Equals(Operand(node),anchor)||Calls(node,anchor));
        if(duplicate) src.Add(chosen); else src.Remove(chosen);
        var before=src.Cast<object>().ToList();
        var result=Run(patch,src);
        Check(!Ready() && Total(418)==418 && result.SequenceEqual(before) && !result.Any(node=>Operand(node) is MethodInfo method && method.DeclaringType==wholesale),
            (duplicate?"duplicated ":"missing ")+target+" "+anchor+" leaves IL untouched and all bulk pricing disabled");
        Rewritten(patch,target);
        if(!Ready() || Total(418)!=377) throw new Exception("regeneration failed");
    }
}
var tablet=Source("BuildBuying");
var listLoad=tablet.Cast<object>().ToList().FindIndex(node=>Calls(node,"SumNegociatedValue"))-1;
ci.GetField("opcode")!.SetValue(tablet[listLoad],OpCodes.Ldloc_0);
Check(Run("TabletQuote",tablet).SequenceEqual(tablet.Cast<object>()) && !Ready(),"mismatched sum local rejected");
tablet=Source("BuildBuying");
foreach(var node in tablet.Cast<object>()) {
    if(Op(node)==OpCodes.Ldloc_1 || Op(node)==OpCodes.Stloc_1) {
        ci.GetField("opcode")!.SetValue(node,Op(node)==OpCodes.Ldloc_1?OpCodes.Ldloc_S:OpCodes.Stloc_S);
        ci.GetField("operand")!.SetValue(node,(byte)41);
    }
}
var moved=Run("TabletQuote",tablet);
var customLoad=moved[moved.FindIndex(node=>Calls(node,"TotalLabel"))-1];
Check(Ready() && Op(customLoad)==OpCodes.Ldloc_S && Equals(Operand(customLoad),(byte)41),"valid local renumbering uses the actual selling list argument");
// Reuse the actual BuildBuying shape, varying only the local representation.
void LocalPair(OpCode storeOp, object? dest, OpCode loadOp, object? source, bool accepted, string reason,
    bool extraStore = false, object? extraDest = null)
{
    var code = Source("BuildBuying");
    var nodes = code.Cast<object>().ToList();
    void Change(object node, OpCode op, object? operand) {
        ci.GetField("opcode")!.SetValue(node,op);
        ci.GetField("operand")!.SetValue(node,operand);
    }
    var write = nodes.FindIndex(node => Calls(node,"GetSellableBackInvItems")) + 1;
    Change(nodes[write],storeOp,dest);
    Change(nodes[listLoad],loadOp,source);
    if (extraStore) code.Add(Activator.CreateInstance(ci,OpCodes.Stloc,extraDest));
    var result = Run("TabletQuote",code);
    Check(accepted ? Ready() && Total(418)==377 && CallsName(result,"TotalLabel",wholesale)
                   : !Ready() && Total(418)==418 && result.SequenceEqual(code.Cast<object>()), reason);
}
var generator = new DynamicMethod("QuoteLocals",typeof(void),Type.EmptyTypes).GetILGenerator();
for (int i = 0; i < 300; i++) generator.DeclareLocal(typeof(object));
var local = generator.DeclareLocal(typeof(object));
Check(local.LocalIndex == 300,"fixture has a long-form local beyond byte range");
LocalPair(OpCodes.Stloc,local,OpCodes.Ldloc,(ushort)300,true,"LocalBuilder and numeric long-form slot agree");
LocalPair(OpCodes.Stloc,300,OpCodes.Ldloc,local,true,"LocalBuilder load preserves original operand");
LocalPair(OpCodes.Stloc_S,(byte)255,OpCodes.Ldloc,255,true,"mixed short and long encodings");
LocalPair(OpCodes.Stloc,300,OpCodes.Ldloc,301,false,"distinct long-form slots rejected");
LocalPair(OpCodes.Stloc,null,OpCodes.Ldloc,null,false,"unknown slots do not compare equal");
LocalPair(OpCodes.Stloc_S,256,OpCodes.Ldloc_S,256,false,"out-of-range short slots rejected");
LocalPair(OpCodes.Stloc,-1,OpCodes.Ldloc,-1,false,"negative slots rejected");
LocalPair(OpCodes.Stloc,300,OpCodes.Ldloc,local,false,"duplicate write through a different encoding rejected",true,local);
LocalPair(OpCodes.Stloc,300,OpCodes.Ldloc,local,false,"unreadable second write cannot prove uniqueness",true,"300");
Rewritten("TabletQuote","BuildBuying");
Check(Ready() && Total(418)==377,"native wholesale is restored after a rejected layout");
if (args.Length > 2) {
    var cashier=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[2]));
    var pricePass=cashier.GetType("BetterCashier.CashierPricePass",true)!;
    var redirect=pricePass.GetMethod("Redirect",flags)!;
    var displayTotal=pricePass.GetMethod("DisplayTotal",flags)!;
    IList CashierIL(IList code) {
        var changed=(IList)Activator.CreateInstance(code.GetType())!;
        foreach (var node in (IEnumerable)redirect.Invoke(null,new[]{code})!) changed.Add(node);
        return changed;
    }
    var compatible=CashierIL(Source("BuildBuying"));
    Check(compatible.Cast<object>().Count(n=>Equals(Operand(n),displayTotal))==1 &&
          !compatible.Cast<object>().Any(n=>Calls(n,"SumNegociatedValue")),
          "actual Better Cashier redirects the native tablet sum");
    var patched=Run("TabletQuote",compatible);
    Check(Ready() && Total(418)==377 && CallsName(patched,"BatchTotal",wholesale) &&
          CallsName(patched,"TotalLabel",wholesale) &&
          patched.Count(n=>Equals(Operand(n),displayTotal))==1,
          "both mods preserve the Cashier sum and apply the registered discount exactly once");
    var reversed=CashierIL(Run("TabletQuote",Source("BuildBuying")).Aggregate(
        (IList)Activator.CreateInstance(compatible.GetType())!, (list,node)=>{list.Add(node);return list;}));
    Check(Ready() && reversed.Cast<object>().Count(n=>Equals(Operand(n),displayTotal))==1 &&
          CallsName(reversed.Cast<object>().ToList(),"BatchTotal",wholesale),
          "Cashier can also redirect the preserved original call after our patch");
    var duplicate=CashierIL(Source("BuildBuying"));
    duplicate.Add(duplicate.Cast<object>().Single(n=>Equals(Operand(n),displayTotal)));
    Check(Run("TabletQuote",duplicate).SequenceEqual(duplicate.Cast<object>()) &&
          !Ready() && Total(418)==418, "duplicate Cashier sum still triggers safe fallback");
    Rewritten("TabletQuote","BuildBuying");
}
var checkout=Get("BetterFeelCheckout");
var chipType=Get("BetterFeelChips");
var line=checkout.GetMethod("NativeLinePrice",flags)!;
var config=Get("Balance").GetMethod("Load",flags)!;
var totalPrice=checkout.GetProperty("IntroPairPrice",flags)!;
bool parity=true;
int tested=0;
foreach(int explicitPrice in new[]{1,2,9,10,11,100,101,102,109,110,999999,1000000})
foreach(int hiddenPrice in new[]{1,3,200,300,301,309,999997,1000000})
foreach(int discount in Enumerable.Range(0,96)){
    config.Invoke(null,new object?[]{$"items.chip_explicit_ad_price={explicitPrice}\nitems.chip_hidden_ad_price={hiddenPrice}\nbetterfeel.first_pair_discount={discount}",null});
    int Quote(int value)=>(int)nativePercent.Invoke(null,new object[]{value,-discount})!;
    int Line(string chip)=>(int)line.Invoke(null,new[]{Enum.Parse(chipType,chip),true})!;
    parity &= (int)totalPrice.GetValue(null)! == Quote(explicitPrice+hiddenPrice) &&
        Line("Explicit")==Quote(explicitPrice) && Line("Hidden")==Quote(hiddenPrice);
    tested++;
}
Check(parity,$"{tested} chip price and discount combinations match native basket and per-item rounding");
Console.WriteLine($"Passed {count} checks.");
