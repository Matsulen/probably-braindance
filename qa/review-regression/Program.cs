using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Collections;

var dir=args[0];
AssemblyLoadContext.Default.Resolving += (c,n)=>File.Exists(Path.Combine(dir,n.Name+".dll"))?c.LoadFromAssemblyPath(Path.Combine(dir,n.Name+".dll")):null;
var native=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"Assembly-CSharp.dll"));
var mod=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
const BindingFlags flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
Type N(string name) => native.GetType(name,true)!;
Type M(string name) => mod.GetType("BraindanceExpansion."+name,true)!;
object Un(Type t) => RuntimeHelpers.GetUninitializedObject(t);
object? Apply(Type t, string method, object? instance, params object?[] p) => t.GetMethods(flags).Single(x=>x.Name==method && x.GetParameters().Length==p.Length && !x.IsGenericMethod).Invoke(instance,p);
object Static(string type, string method, params object?[] p) => Apply(M(type),method,null,p)!;
void Set(object o,string name,object? v) {
    if (o.GetType().GetField(name,flags) is FieldInfo f) f.SetValue(o,v);
    else o.GetType().GetProperty(name,flags)!.SetValue(o,v);
}
object Read(object o,string name) => o.GetType().GetProperty(name,flags)!.GetValue(o)!;
int passed=0;
void Check(bool ok,string message) { if(!ok) throw new Exception("FAIL "+message); Console.WriteLine("PASS "+message); passed++; }
object Item(string id,bool owned=true) {
    var item=Un(N("GameItemElement"));
    Set(item,"validateLock",true);
    var tags=Activator.CreateInstance(N("TagSystem"))!;
    foreach(string member in new[]{"state","modifiedState"}) Set(item,member,tags);
    Set(item,"identifier",id); Set(item,"unitCount",1);
    var sh=Activator.CreateInstance(N("GridShapeBuilder"),1,1)!;
    foreach(string member in new[]{"shape","modifiedShape"}) Set(item,member,sh);
    Tag(item,"IS_OWNED_TAG",owned);
    return item;
}
void Tag(object it,string key,object value) {
    foreach(var sys in new[]{"state","modifiedState"}) {
        var dict=(IDictionary)Read(Read(it,sys),"dict");
        var t=Activator.CreateInstance(N("TagState"),key,key)!;
        Apply(N("TagState"),"SetEnabled",t,value is bool b ? b:true);
        if(value is int i) Apply(N("TagState"),"SetInt",t,i);
        else if(value is string s) Apply(N("TagState"),"SetString",t,s);
        dict[key]=t;
    }
}

object Grid() { var grid=Un(N("GameGridInventory")); Set(grid,"items",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem"))));return grid; }
// The same game-supplied dossier filter remains intact; only the owned cinema case is added.
{
    var dossier=Grid();
    Apply(N("ContainerHelper"),"AllowOnlyTaggedItemsOr",null,dossier,new[]{"DOCUMENT","LOTTERY_PAPER_TAG","MAGNIFYING_GLASS","LABELER","LABELER_BLUE","SHOWCASE_SPECIAL_ITEM_TAG","MARKING_PEN_TAG","SCAV_TOKEN_TAG","GAMBLERS_COIN_TAG"},true);
    Static("CinemaCollectionCase","AllowInDossier",dossier);
    var predicate=(Delegate)N("GameInventory").GetProperty("mayInventoryAddItemFunc",flags)!.GetValue(dossier)!;
    bool Accept(object item)=>(bool)predicate.DynamicInvoke(item,dossier)!;
    var doc=Item("test-document");Tag(doc,"DOCUMENT",true);
    var collection=Item("braindance_cinema_case");
    Check(Accept(collection)&&Accept(doc)&&!Accept(Item("braindance_cinema_case",false))&&!Accept(Item("braindance_storage_case")),"native dossier admits the owned cinema collection case without changing other container acceptance");
}
var store=Un(N("PlayerStore"));
N("PlayerStore").GetField("instance",flags)!.SetValue(null,store);
var shop=Un(N("EmporiumEntry"));
N("EmporiumEntry").GetField("<Instance>k__BackingField",flags)!.SetValue(null,shop);
var seller=Un(N("StoreClient")); var visit=Un(N("StoreClientInstance"));
Set(visit,"storeClient",seller); Set(store,"currentClientInstance",visit);
var sell=Enum.Parse(N("StoreClient+ClientIntent"),"SELL");Set(seller,"clientIntent",sell);Console.WriteLine("SELL="+Convert.ToInt32(sell));
var front=Grid();var back=Grid();var held=Grid();
Set(shop,"<frontInvinvElement>k__BackingField",front);Set(shop,"<backInvinvElement>k__BackingField",back);
IList Bag(object grid)=>(IList)N("GameGridInventory").GetField("items",flags)!.GetValue(grid)!;
object NewDisc(object grid,long value) {
var disc=Item("braindance_master_tape",false);
Set(disc,"parentInventory",grid);Set(disc,"unitValue",value);Set(disc,"unitBaseValue",value);Set(disc,"itemTypes",new List<string>());
Set(disc,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));Bag(grid).Add(disc);return disc;}
var first=NewDisc(front,400);var second=NewDisc(held,600);

const string bd="braindance_expansion";
void Put(string key,string value)=>Apply(N("ModHelper"),"SetModData",null,bd,key,value);
string Get(string key)=>(string)Apply(N("ModHelper"),"GetModData",null,bd,key,"")!;
void Enable(string type)=>M(type).GetField("enabled",flags)!.SetValue(null,true);
string Json(object data)=>System.Text.Json.JsonSerializer.Serialize(data);
int Cash()=>(int)Apply(N("PlayerStore"),"GetCash",store)!;
var station=Un(N("StoreStation"));
N("StoreStation").GetField("instance",flags)!.SetValue(null,station);
Set(station,"dayCounter",10);
Set(store,"runID","audit");
Static("ConfirmedThemeCatalog","ReadCatalog",File.ReadAllText(Path.Combine(Path.GetDirectoryName(args[1])!,"Data","confirmed-primary-themes.json")),null);

// Native saves link container contents by slot index. Existing releases cannot move when the catalog grows.
void CheckCinemaCollection()
{
    const string box="CinemaCollectionCase", data="braindance_expansion.tape_v1";
    const string master="braindance_master_tape", carrier="braindance_carrier";
    var catalog=((IEnumerable)M("CinemaRelease").GetProperty("Catalog",flags)!.GetValue(null)!).Cast<object>().ToArray();
    var ids=(IReadOnlyList<string>)M(box).GetProperty("SlotIds",flags)!.GetValue(null)!;
    var firstEdition=new[]{"afterhours","wolf","steak","snow","holiday","restore","encore","star",
        "party","bride","edge","drift","fight","abyss","lost","lap","pilot","drop","whale","angel","double","dream"};
    Check((string?)M(box).GetField("Id",flags)!.GetRawConstantValue()=="braindance_cinema_case" &&
        ids.Take(firstEdition.Length).SequenceEqual(firstEdition) && ids.Count==catalog.Length &&
        catalog.Select(f=>(string)Read(f,"Id")).ToHashSet().SetEquals(ids) &&
        ids.Select((id,index)=>(int)Static(box,"IndexOf",id)==index).All(x=>x) &&
        (int)Static(box,"IndexOf","missing-film")==-1,"cinema case has stable, unique film slots and no catch-all slot");

    string Encode(object tape)=>(string)Apply(M("Tape"),"Encode",tape)!;
    object Disc(string text,string sku=master,bool owned=true)
    {
        var item=Item(sku,owned);
        Tag(item,data,text);
        return item;
    }
    string? Original(object? item)=>(string?)Static(box,"OriginalId",item);
    bool Fits(object? item,string id)=>(bool)Static(box,"Accepts",item,id);

    Check(mod.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration!="CinemaCollectionLocal",
        "the obsolete collection playtest configuration is excluded");

    var album=Item("braindance_cinema_case");
    Set(album,"parentInventory",back);
    var model=Un(M(box));
    var slots=Array.CreateInstance(N("GameSlotInventory"),ids.Count);
    Set(model,"item",album); Set(model,"slots",slots);
    var cases=M(box).GetField("Cases",flags)!.GetValue(null)!;
    cases.GetType().GetMethod("Add")!.Invoke(cases,new[]{album,model});
    bool Full()=>(bool)Static(box,"IsComplete",album);

    foreach(var film in catalog)
    {
        var id=(string)Read(film,"Id");
        var theme=Static("ConfirmedThemeCatalog","Find",Read(film,"Theme"));
        var price=Apply(M("PrimaryDefinition"),"SampleBase",theme,0);
        var normal=Apply(M("PrimaryDefinition"),"CreateLegalFinished",theme,Guid.NewGuid(),Guid.NewGuid(),3,price,Read(film,"Traits"),false)!;
        var original=Apply(M("Tape"),"Issue",normal,film)!;
        var saved=Encode(original);
        var disc=Disc(saved);
        var loaded=Static("ExpansionMod","ReadTape",disc);
        var restored=Disc(Encode(loaded));
        var slot=Un(N("GameSlotInventory"));
        Set(slot,"currentItem",restored); Set(restored,"parentInventory",slot);
        slots.SetValue(slot,(int)Static(box,"IndexOf",id));
        Check(Original(disc)==id && Original(restored)==id && Encode(loaded)==saved &&
            ids.Where(slotId=>Fits(restored,slotId)).SequenceEqual(new[]{id}),id+" survives reload and fits only its own slot");

        var stock=Disc(saved,master,false);
        Check(Original(stock)==id && !Fits(stock,id) && !Fits(Disc(Encode(normal)),id),
            id+" identifies vendor stock but rejects it and ordinary discs of the same theme");
        Tag(stock,"IS_OWNED_TAG",true);
        Check(Fits(stock,id),id+" becomes collectible on purchase");

        var blank=Static("Tape","Blank",Guid.NewGuid());
        var job=Static("CopyJob","Start",Guid.NewGuid(),loaded,blank);
        var copy=Disc(Encode(Static("Tape","Finish",job,loaded,blank)),carrier);
        Check(Read(Read(Static("ExpansionMod","ReadTape",copy),"Content"),"Release")==film &&
            Original(copy)==null && !Fits(copy,id),id+" copy retains its release but cannot be collected");
    }

    // Hand-authored v7 data predates the collection case. No new purchase flags are required.
    const string old="7|11111111111111111111111111111111|f|3|22222222222222222222222222222222|"+
        "00000000000000000000000000000000|00000000000000000000000000000000|22222222222222222222222222222222|"+
        "luxury-life|well-known||0|0|0|550|0|wolf";
    Check(Fits(Disc(old),"wolf") && !Fits(Disc(old,carrier),"wolf") && !Fits(Disc(old,"unrelated_item"),"wolf") &&
        !Fits(Disc(old.Replace("|wolf","|unknown")),"wolf") && !Fits(Disc(old.Replace("|wolf","|snow")),"snow") &&
        !Fits(Disc(old[..^2]),"wolf") && !Fits(null,"wolf") && !Fits(Item(master),"wolf") &&
        !Fits(Disc(Encode(Static("Tape","Blank",Guid.NewGuid())),carrier),"wolf") &&
        !Fits(Disc(Encode(Static("Tape","Raw",Guid.NewGuid(),3,null))),"wolf"),
        "pre-case v7 original accepted, malformed payloads, wrong physical media, blanks and masters rejected");
    Check(Full() && ids.All(id=>(bool)Static(box,"Contains",album,id)),
        "a real original for every title qualifies the entire album for purchase");
    // Drag probes reuse only immutable data. The native slot still sees every live change.
    var moving=Disc(old);
    object? Probe()=>Static("ExpansionMod","ReadTape",moving);
    var firstRead=Probe();
    Check(firstRead!=null && ReferenceEquals(Probe(),firstRead),"repeat probes reuse an unchanged v7 tape");
    Set(moving,"unitCount",2);
    Check(Probe()==null && !Fits(moving,"wolf"),"a cached tape cannot bypass stack validation");
    Set(moving,"unitCount",1); Set(moving,"identifier",carrier);
    Check(Probe()==null,"a cached original cannot be used as carrier media");
    Set(moving,"identifier",master); Tag(moving,"IS_OWNED_TAG",false);
    Check(Original(moving)=="wolf" && !Fits(moving,"wolf"),"ownership is evaluated on each slot query");
    Tag(moving,"IS_OWNED_TAG",true);
    var v4=old[..old.LastIndexOf('|')].Replace("7|111","4|111");
    Tag(moving,data,v4);
    var changed=Probe();
    Check(changed!=null && Encode(changed)==v4 && ReferenceEquals(changed,Probe()) && Original(moving)==null,
        "overwritten media invalidate the cached film and reuse the new v4 recording");
    var storyRecording=M("Tape").GetProperty("SurplusValueRecordingId",flags)!;
    var savedRecording=storyRecording.GetValue(null);
    try
    {
        storyRecording.SetValue(null,Read(changed!,"Recording"));
        Check((bool)Read(Probe()!,"IsCopyProtected"),"cached discs still see live story copy protection");
    }
    finally { storyRecording.SetValue(null,savedRecording); }
    Tag(moving,data,"invalid");
    Check(Probe()==null && Original(moving)==null,"a corrupt replacement cannot return a cached original");
    Tag(moving,data,old);
    Check(Fits(moving,"wolf"),"a repaired payload can be read again on the same object");

    const string tracker="BetterFeelBatchTracking", batchKey="betterfeel_first_batch_v1";
    var previousBatch=Get(batchKey);
    var trackingEnabled=M(tracker).GetField("enabled",flags)!;
    var oldEnabled=trackingEnabled.GetValue(null);
    try
    {
        Enable(tracker);
        var snapshot=(Guid[])Static("CinemaCollectionCase","SaleContents",album);
        Check(snapshot.Length==ids.Count && snapshot.Distinct().Count()==ids.Count &&
              snapshot.Select((guid,i)=>guid.Equals(Read(Static("ExpansionMod","ReadTape",
                  Read(slots.GetValue(i)!,"childItem")),"Instance"))).All(b=>b),
              "collector enumerates the precise original in every physical slot");
        var entry=slots.GetValue(0)!;
        var child=Read(entry,"childItem");
        Set(child,"parentInventory",null);
        Check(Static("CinemaCollectionCase","SaleContents",album)==null,"detached children cannot authorize a bundle sale");
        Set(child,"parentInventory",entry);

        var type=M("BetterFeelFirstBatch");
        var order=Guid.NewGuid();
        object FirstBatch(params Guid[] selected)
        {
            var batch=type.GetProperty("Empty",flags)!.GetValue(null)!;
            foreach(var id in selected) batch=Apply(type,"AddPaidTape",batch,order,id,8,500)!;
            return Apply(type,"CloseSupplyVisit",batch,order)!;
        }
        string SaveBatch(object state)=>(string)Apply(type,"Encode",state)!;
        object Reload()
        {
            object?[] args={Get(batchKey),null};
            if(!(bool)Apply(type,"TryDecode",null,args)!) throw new Exception("bad first batch after sale");
            return args[1]!;
        }
        bool Settle(int paid)=>(bool)Static("CinemaCollector","ConfirmSale",snapshot,300,300+paid,50000);
        var cash=Cash();
        var unconfirmed=SaveBatch(FirstBatch(snapshot[0],snapshot[^1]));
        Put(batchKey,unconfirmed);
        Check(!Settle(0) && !Settle(49999) && Get(batchKey)==unconfirmed,
            "no or partial collection payment cannot advance the first supply batch");
        Check(Settle(50000) && ((Guid[])Read(Reload(),"Sold")).SequenceEqual(new[]{snapshot[0],snapshot[^1]}) &&
            (int)Read(Reload(),"IntroDue")==11 && Cash()==cash,
            "bundle closes only the matching paid originals and schedules the next-day visit without secondary credit");
        var settled=Get(batchKey);
        Check(Settle(50000) && Get(batchKey)==settled,"reloading a committed collection sale is idempotent");
        var other=Guid.NewGuid();
        var mixed=Apply(type,"RecordCashSale",FirstBatch(snapshot[0],snapshot[1],other),snapshot[0],9,399)!;
        Put(batchKey,SaveBatch(mixed));
        Check(Settle(50000) && ((Guid[])Read(Reload(),"Sold")).SequenceEqual(snapshot.Take(2)) &&
            (int)Read(Reload(),"IntroDue")==0,"a previous sale counts once and a different physical disc stays due");
        Check((int)Read(Apply(type,"RecordCashSale",Reload(),other,13,300)!,"IntroDue")==14,
            "a later ordinary sale can complete the remaining batch after reload");
        Put(batchKey,"invalid");
        Check(Settle(50000) && Get(batchKey)=="invalid","a malformed supplier ledger is never replaced by the bundle sale");
    }
    finally
    {
        Put(batchKey,previousBatch);
        trackingEnabled.SetValue(null,oldEnabled);
        M(tracker).GetField("reported",flags)!.SetValue(null,false);
    }
    const string scanner="CinemaCollectionScanner", toggle="IS_ITEM_TOGGLE_ON_TAG";
    const string collector="CinemaCollector", key="cinema_collector_v1";
    var unity=N("EmporiumEntry").BaseType!.BaseType!.BaseType!.BaseType!;
    var ptr=unity.GetField("m_CachedPtr",flags)!;
    var previous=ptr.GetValue(shop);
    bool? Status(string id)
    {
        object?[] query={id,false};
        return (bool)Static(scanner,"TryGetStatus",query) ? (bool)query[1]! : null;
    }
    void Bought(object item)=>Static(collector+"+FirstPurchase","Postfix",store,item);
    try
    {
        // Only model Unity's live-object check. All slots and tags use the native item types.
        ptr.SetValue(shop,(IntPtr)1);
        Enable(scanner); Enable(collector);
        Apply(M(box),"BindControls",model);
        bool Ready(string action)=>(bool)Apply(N("GameItem"),"May"+action+"SlotItem",album)! &&
            (bool)Apply(N("GameItem"),"Can"+action+"SlotItem",album)!;
        bool Gold()=>(bool)Read(model,"GoldCover");
        void Click(string action)
        {
            // Exercise the actual callbacks without a Unity grid redraw or sound scene.
            Set(album,"parentInventory",null);
            try { ((Delegate)Read(album,"on"+action+"SlotItemFunc")).DynamicInvoke(album,back,null); }
            finally { Set(album,"parentInventory",back); }
        }
        bool ActivateOnClick(object target,bool open,bool activate)
        {
            object?[] request={target,open,activate};
            Static(scanner+"+SeparateOpen","Prefix",request);
            return (bool)request[2]!;
        }
        Set(model,"displayedSprite",Static("CinemaArt","CaseSprite",false));
        Check((string)Read(album,"soundDragStart")=="book_drag" && (string)Read(album,"soundDragEnd")=="book_drop" &&
            (string)Read(album,"soundActivate")=="click_vintage","cinema case uses native handbook movement and device activation audio");
        Check(!ActivateOnClick(album,true,true) && ActivateOnClick(album,false,true) && !ActivateOnClick(album,false,false) &&
            ActivateOnClick(Item("other"),true,true),"opening the case does not also activate it or change another item's shortcuts");
        Check(Ready("Activate") && !Ready("Toggle") && !Gold() && Status("wolf")==null,
            "before completion the case offers activation only, and scanning starts off");
        Click("Toggle");
        Check(!Gold() && Status("wolf")==null,"early cover toggle cannot unlock a gold case or activate it");
        Click("Activate");
        Check(Status("wolf")==true && !Gold() && !Ready("Toggle"),"activation alone starts scanning");
        Static(scanner,"Clear");
        Static(scanner,"Sync",album);
        Static(scanner,"Sync",album);
        Check(ids.All(id=>Status(id)==true),"activated case restores all titles on repeated loads");
        var wolf=slots.GetValue((int)Static(box,"IndexOf","wolf"))!;
        var original=Read(wolf,"childItem");
        Tag(album,"braindance_expansion.cinema_complete_v1",true);
        Check(Gold() && Ready("Toggle"),"an existing completed case starts gold with its cover switch unlocked");
        Set(wolf,"currentItem",null); Set(original,"parentInventory",null);
        Check(!Full() && Status("wolf")==false && Status("angel")==true,
            "removing one disc changes both the offer and the hover label");
        Click("Toggle");
        Check(!Gold() && Ready("Toggle") && Status("wolf")==false && Status("angel")==true,
            "after withdrawal the plain cover can be selected without disabling the scanner");
        Click("Activate");
        Check(Status("angel")==null && !Gold() && Ready("Toggle"),"deactivation preserves the selected cover");
        Click("Toggle");
        Check(Gold() && Status("angel")==null && !Full(),"a gold cover does not fake completion or turn on scanning");
        Click("Toggle"); Click("Activate");
        Set(wolf,"currentItem",original);
        Check(!Full(),"a stale child reference cannot authorize a sale");
        Set(original,"parentInventory",wolf);
        Check(Full() && Status("wolf")==true && !Gold(),"reinsertion restores full status without resetting the chosen cover");
        var savedCover=Item("braindance_cinema_case");
        Tag(savedCover,"braindance_expansion.cinema_complete_v1",true);
        Tag(savedCover,"braindance_expansion.cinema_plain_cover_v1",true);
        var loadedCover=Un(M(box)); Set(loadedCover,"item",savedCover);
        Check(!(bool)Read(loadedCover,"GoldCover"),"loaded plain cover preference overrides the permanent completion tag");
        Set(album,"parentInventory",null);
        Check(Status("wolf")==null,"a removed case immediately stops scanning");
        Set(album,"parentInventory",back);
        Static(scanner,"Clear");
        Check(Status("wolf")==null,"a new run never sees a previously active case");
        Static(scanner,"Sync",album);
        Tag(album,toggle,false); Static(scanner,"Sync",album);
        Check(Status("wolf")==null,"switching the case off hides both labels");
        var gift=Disc(Encode(Static("Tape","GoldEdition",Guid.NewGuid(),Guid.NewGuid(),3)));
        Check(Original(gift)==null && ids.All(id=>!Fits(gift,id)) && (bool)Static("BraindanceStorage","Accepts",gift),
            "gold bonus fits standard storage, never any of the 22 album slots");
        // An unclaimed empty case on the native temporary counter must not count as a saved handoff.
        Set(album,"parentInventory",front);
        Check((bool)Static(box,"OnOutsideCounter",album) &&
            !(bool)Static("SafeOwnedPlacement","InSavedCustody",shop,album),
            "first collector gift on the outside counter remains unclaimed");
        Set(album,"parentInventory",back);
        Check(!(bool)Static(box,"OnOutsideCounter",album) &&
            (bool)Static("SafeOwnedPlacement","InSavedCustody",shop,album),
            "moving the same case into the inner counter satisfies saved custody");
        Set(album,"parentInventory",null);
        Check(!(bool)Static(box,"OnOutsideCounter",album),"detached case has no exterior ancestry");
        Set(album,"parentInventory",back);
        var tracking=M(collector).GetField("unclaimed",flags)!;
        var pendingGold=Activator.CreateInstance(tracking.FieldType,gift)!;
        tracking.SetValue(null,pendingGold);
        Set(gift,"parentInventory",front);
        Static(collector,"Taken",gift,front,null);
        Check(ReferenceEquals(tracking.GetValue(null),pendingGold),
            "repositioning a gold gift on the outer counter preserves overnight protection");
        Set(gift,"parentInventory",back);
        Static(collector,"Taken",gift,back,null);
        Check(tracking.GetValue(null)==null,"moving the gift to the inner counter ends delivery tracking");
        Bought(gift);
        Bought(Disc(old,master,false)); Bought(Disc(old,carrier));
        Check(Get(key)=="","vendor stock and copies cannot trigger a first gift");
        Bought(Disc(old));
        Check(Get(key)=="pending","first purchase qualifies even if resold before night, never on the same day");
        foreach(var phase in new[]{"gift","collecting","offer","done"})
        {
            Put(key,phase); Bought(Disc(old));
            Check(Get(key)==phase,"new purchases preserve the collector stage "+phase);
        }
    }
    finally
    {
        Put(key,""); Static(scanner,"Clear");
        foreach(var type in new[]{scanner,collector}) M(type).GetField("enabled",flags)!.SetValue(null,false);
        ptr.SetValue(shop,previous);
    }
}
CheckCinemaCollection();

// A real native register call fails in this process because no sound scene exists.
Set(store,"playerCash",12000);
try {Apply(N("PlayerStore"),"PayMoney",store,375,true);}
catch(TargetInvocationException) {}
Check(Cash()==11625,"native register failure occurs after debit");
Set(store,"playerCash",12000);
Put("bianca_story_v1",Json(new {Phase=0,Due=1,Offers=new[]{"romance","vacation","diving"}}));
bool Invest()=>(bool)Static("BiancaStory","Invest","romance");
Check(Invest() && !Invest() && Cash()==7000 && Read(Static("BiancaStory","Read"),"Phase").ToString()=="Delivery",
    "two investment calls: 12000 -> 7000, Delivery, no audio");

void CheckBiancaNews()
{
    var eventType=N("StoreEvent");
    var managerType=N("StoreEventManager");
    var oldManager=N("StoreStation").GetField("storeEventManager",flags)!.GetValue(station);
    var manager=Activator.CreateInstance(managerType)!;
    Set(station,"storeEventManager",manager);
    var active=(IList)managerType.GetField("activeEvents",flags)!.GetValue(manager)!;
    var queued=(IList)managerType.GetField("futurEvents",flags)!.GetValue(manager)!;
    var warned=(HashSet<string>)N("ModHelper").GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
    int Count()=>(int)Apply(managerType,"GetEventCounter",manager)!;
    object Field(object news,string name)=>eventType.GetField(name,flags)!.GetValue(news)!;
    try
    {
        foreach(var id in new[]{"unrelated",bd+".bianca.news.other"})
        {
            var economic=Activator.CreateInstance(eventType)!;
            Set(economic,"identifier",id);
            Apply(eventType,"InitNormalEvent",economic);
            active.Add(economic);
        }
        foreach(var kind in new[]{"death","company"})
        {
            foreach(var suffix in new[]{"title","body"}) warned.Add(bd+":bianca_news_"+kind+"_"+suffix);
            Static("BiancaStory","Publish",kind);
            var article=queued[queued.Count-1]!;
            Check((string)Field(article,"identifier")==bd+".bianca.news."+kind &&
                Field(article,"eventType").ToString()=="COSMETIC" && Field(article,"eventArea").ToString()=="ALL" &&
                (int)Field(article,"duration")==1 && (int)Field(article,"startDay")==11 && (int)Field(article,"importance")==4,
                "Bianca "+kind+" uses cosmetic news with the original schedule and priority");
        }
        var published=queued[0]!;
        active.Add(published); queued.RemoveAt(0);
        Check(Count()==2,"published Bianca news leaves the native random event count unchanged");
        foreach(var news in new[]{published,queued[0]!})
        {
            Set(news,"eventType",Enum.Parse(N("StoreEvent+EventType"),"NORMALE"));
            Set(news,"duration",3);
            Set(news,"newsDescription","legacy");
        }
        Check(Count()==3,"legacy news consumed a normal event before migration");
        Static("BiancaStory","RestoreNewsType");
        Static("BiancaStory","RestoreNewsType");
        Check(Count()==2 && new[]{published,queued[0]!}.All(n=>Field(n,"eventType").ToString()=="COSMETIC" &&
            (int)Field(n,"duration")==3 && (string)Field(n,"newsDescription")=="legacy"),
            "queued and active old reports migrate once without replacing unrelated events or text");
    }
    finally { Set(station,"storeEventManager",oldManager); }
}
CheckBiancaNews();

void CheckPaidPickup()
{
    const string type="ActorAppointments";
    var enabled=M(type).GetField("enabled",flags)!;
    var previous=enabled.GetValue(null);
    Enable(type);
    try
    {
        foreach(bool story in new[]{true,false})
        {
            int calls=0;
            var disc=Item("braindance_master_tape");
            Set(disc,"parentInventory",front);
            var other=Read(disc,"onSlotAddItemFunc");
            Delegate? Listener()=>(Delegate?)Read(disc,"onSlotAddItemFunc");
            Action settle=()=>{ if(++calls==1) throw new InvalidOperationException("simulated write failure"); };
            Static(type,"TrackPickup",disc,shop,settle,story);
            var hook=Listener()!;
            hook.DynamicInvoke(disc,front,null);
            Check(Listener()==hook && calls==0,"master relocation on the outside counter keeps the pickup hook");
            Set(disc,"parentInventory",back); Bag(back).Add(disc);
            try
            {
                try { hook.DynamicInvoke(disc,back,null); }
                catch(TargetInvocationException ex) when (ex.InnerException is InvalidOperationException { Message:"simulated write failure" }) {}
                Check(Listener()==hook && calls==1,"an interrupted delivery can retry settlement");
                hook.DynamicInvoke(disc,back,null);
                hook.DynamicInvoke(disc,back,null);
                Check(Equals(Listener(),other) && calls==2,(story?"story":"paid")+" delivery detaches its hook once and ignores stale invocations");
            }
            finally { Bag(back).Remove(disc); }
        }
    }
    finally { enabled.SetValue(null,previous); }
}
CheckPaidPickup();

// Exercise the real pickup hook against old bianca_story_v1 records and native inventories.
{
    const string key="bianca_story_v1";
    var previous=Get(key);
    Enable("BiancaStory");
    try
    {
        foreach (var (name,next) in new[]{("Delivery","Thanks"),("Thanks","Company"),("Farewell","End")})
        foreach (bool direct in new[]{false,true})
        {
            var phase=Enum.Parse(M("BiancaPhase"),name);
            var id=Guid.NewGuid().ToString("N");
            var saved=Json(new {Phase=(int)phase,Due=10,Films=2,RewardId=id});
            Put(key,saved);
            var gift=Item("system_uncapped_neural_core");
            Tag(gift,"braindance_expansion.bianca_pending_reward",id);
            Set(gift,"parentInventory",direct ? back : front);
            Delegate? Listener() => (Delegate?)Read(gift,"onSlotAddItemFunc");
            var before=Listener();
            Static("BiancaStory","TrackReward",shop,gift,phase,id);
            if (!direct)
            {
                var moved=Listener()!;
                moved.DynamicInvoke(gift,front,null);
                Check(Get(key)==saved && Listener()==moved,name+" remains pending on the outer counter");
                Set(gift,"parentInventory",back);
                moved.DynamicInvoke(gift,back,null);
            }
            var settled=Static("BiancaStory","Read");
            Check(Read(settled,"Phase").ToString()==next && (string)Read(settled,"RewardId")=="" &&
                  Listener()==before,name+(direct?" direct delivery":" pickup")+" settles once without a residual listener");
        }
    }
    finally
    {
        Put(key,previous);
        M("BiancaStory").GetField("enabled",flags)!.SetValue(null,false);
    }
}
var booking = new[]{("actor_upper_contract_v1","a"),("actor_upper_booked_day","10")};
Check((bool)Static("CashCommit","TryPay",store,300,booking) && !(bool)Static("CashCommit","TryPay",store,300,booking) &&
    Cash()==6700 && Get(booking[0].Item1)=="a" && Get(booking[1].Item1)=="10","two-key transaction commits once");
Check(!(bool)Static("CashCommit","TryPay",store,6701,new[]{("actor_upper_contract_v1","b")}) &&
    Cash()==6700 && Get(booking[0].Item1)=="a","insufficient cash leaves contract untouched");

Enable("AdvertisingLedger");
var returnVisit=Enum.Parse(M("ComplaintRoute"),"ReturnVisit");
var adId=Guid.NewGuid().ToString("N");
const string ads="advertising_sales_v1";
Put(ads,Json(new[]{new{Id=adId,Due=9,Sold=300,LockedCommission=90,Faction="lower",Route=(int)returnVisit,Paid=true,CommissionNoted=true}}));
bool Refund()=>(bool)Static("AdvertisingLedger","Resolve",seller,adId,true);
Check(Refund() && !Refund() && Get(ads)=="" && Cash()==6400,"settled final ad refund removes ledger and cannot repeat");
var complaint=Guid.NewGuid().ToString("N");
const string labels="rental_false_label_sales_v1";
Put(labels,Json(new[]{new{Id=complaint,Day=9,Price=400,NeedsVisit=true,Noted=true}}));
var warnedLabels=(HashSet<string>)N("ModHelper").GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
foreach(string key in new[]{"ad_complaint_unresolved","ad_complaint_refunded"}) warnedLabels.Add(bd+":"+key);
bool StartsReply()
{
    var choice=Activator.CreateInstance(N("Dialogue"))!;
    // The native text renderer reads the Unity canvas, absent in this process.
    // Require the new dialogue node even when rendering cannot run here.
    try {Static("RentalFalseLabelComplaints","End",choice,seller,complaint,true);}
    catch(TargetInvocationException e) when (e.InnerException is NullReferenceException ex &&
        ex.TargetSite?.DeclaringType==N("RichTextBuilder") && ex.TargetSite.Name=="Add") {}
    return N("Dialogue").GetField("nextDialogue",flags)!.GetValue(choice)!=null;
}
string beforeLabel=Get(labels);
Set(store,"playerCash",399);
Check(StartsReply() && Cash()==399 && Get(labels)==beforeLabel,
    "a failed rental refund starts the closing reply and leaves the debt pending");
Set(store,"playerCash",6400);
Check(StartsReply() && StartsReply() &&
    Cash()==6000 && Get(labels)=="[]","one rental refund, a stale visit can still exit without charging twice");

Enable("BuybackSign");
var pages=N("StockPageHelper").GetField("pages",flags)!;
((IList)pages.GetValue(null)!).Add(held);
N("StockPageHelper").GetField("client",flags)!.SetValue(null,seller);
N("StockPageHelper").GetField("owner",flags)!.SetValue(null,shop);
var third=NewDisc(held,200);
var fourth=NewDisc(held,104);
var discs=new[]{first,second,third,fourth};
int QuoteValue(object disc)=>(int)(long)Apply(N("GameItem"),"GetNegociatedValue",disc)!;
int offerRate=(int)M("BuybackRules").GetProperty("SingleDiscount",flags)!.GetValue(null)!;
foreach(var disc in discs.Append(first)) Static("BuybackSign","AddOfferDiscount",disc,offerRate,"Offer");
int Price() => (int)Apply(N("PlayerStore"),"GetWholesalePrice",store)!;
Check(Price()==-1,"native wholesale is not quoted until the merchant offers it");
Static("BuybackSign","EnableWholesale",seller);
Check(offerRate==10 && QuoteValue(first)==360 && QuoteValue(second)==540,
    "offer is 90% per item and the same item cannot receive it twice");
void Move(object disc,object from,object to){Bag(from).Remove(disc);Bag(to).Add(disc);Set(disc,"parentInventory",to);}
Check(Price()==270,"native wholesale only includes counter stock, not held pages");
Move(second,held,back);
Check(Price()==675,"native wholesale takes 25% off the sum of the already discounted quotes");
Move(third,held,front);
Check(Price()==810,"supplemental stock has the same quote and bulk discount when on the counter");
Move(third,front,held);
Set(first,"unitValue",402L); Set(first,"unitBaseValue",402L);
Set(second,"unitValue",603L); Set(second,"unitBaseValue",603L);
Check(QuoteValue(first)==362 && QuoteValue(second)==543 && Price()==679,
    "native subtotal of 905 loses 226 once, not one separately rounded discount per item");
Apply(N("StoreClient"),"OnItemSold",seller,second,QuoteValue(second));
Apply(N("GameItem"),"RemoveFeatureTemporaryBuying",second);
Tag(second,"IS_OWNED_TAG",true);
Bag(back).Remove(second);
Check(QuoteValue(second)==603 && QuoteValue(first)==362 && Price()==272,
    "buying one clears its own temporary discount and does not override native wholesale eligibility");


void CheckBuybackTier(int day, int roll, int count, int low, int high)
{
    var plan=Static("BuybackStockPlan","ForDay",day,(Func<int,int>)(_=>roll));
    int F(string field)=>(int)plan.GetType().GetField(field,flags)!.GetValue(plan)!;
    Check(F("Count")==count&&F("Minimum")==low&&F("Maximum")==high,$"buyback stock day {day}, roll {roll}");
}
CheckBuybackTier(14,0,0,0,0);
CheckBuybackTier(15,49,1,100,250);
CheckBuybackTier(15,50,0,100,250);
CheckBuybackTier(39,0,1,100,250);
CheckBuybackTier(40,99,1,150,350);
CheckBuybackTier(74,99,1,150,350);
CheckBuybackTier(75,49,2,200,450);
CheckBuybackTier(75,50,1,200,450);
{
    var rnd=new Random(190);
    var pool=(Array)Static("ConfirmedThemeCatalog","Ordinary");
    var used=new HashSet<string>{"sex","romance"};
    bool valid=true;
    for(int i=0;i<600;i++)
    {
        var plan=Static("BuybackStockPlan","ForDay",new[]{15,40,75}[i%3],(Func<int,int>)(_=>0));
        object?[] sampleArgs={pool,used,plan,(Func<int,int>)rnd.Next,null,null,40};
        if(!(bool)Static("BuybackStockPlan","TrySupplement",sampleArgs)){valid=false;continue;}
        var candidate=sampleArgs[4]!;
        var stockSample=sampleArgs[5]!;
        var price=stockSample.GetType().GetField("Base",flags)!.GetValue(stockSample);
        var traits=stockSample.GetType().GetField("Traits",flags)!.GetValue(stockSample);
        var tape=Apply(M("PrimaryDefinition"),"CreateLegalFinished",candidate,Guid.NewGuid(),Guid.NewGuid(),2,price,traits,false)!;
        long worth=(int)Static("TapeMarketRules","Baseline",tape);
        long low=(int)plan.GetType().GetField("Minimum",flags)!.GetValue(plan)!;
        long high=(int)plan.GetType().GetField("Maximum",flags)!.GetValue(plan)!;
        valid &= !used.Contains((string)Read(candidate,"Id")) && worth>=low && worth<=high &&
            Apply(M("Tape"),"Encode",tape)!.ToString()!.StartsWith("4|",StringComparison.Ordinal);
    }
    Check(valid,"600 supplemental samples have distinct eligible themes, real bounded valuation, and no cinema edition");
    var impossiblePlan=Activator.CreateInstance(M("BuybackStockPlan+Plan"),flags,null,new object[]{1,1000000,1000000},null)!;
    object?[] none={pool,used,impossiblePlan,(Func<int,int>)rnd.Next,null,null,40};
    Check(!(bool)Static("BuybackStockPlan","TrySupplement",none),"impossible customized value range returns no filler");
}

var random=new Random(111);
foreach(bool dark in new[]{false,true})
{
    bool compatible=true;
    for(int i=0;i<10000;i++)
    {
        var extras=(string[])Static("SupplyBalance","RollActorExtras",dark,dark,dark?2:3,(Func<int,int>)random.Next);
        compatible &= extras.Length==(dark?2:3) && !extras.Contains("clear-audio");
    }
    Check(compatible,"10000 new actor rolls without clear audio + noise, dark="+dark);
}
var candidates=Array.CreateInstance(M("ActorOption"),3);
int slot=0;
foreach(var theme in new[]{"romance","diving","racing"})candidates.SetValue(Activator.CreateInstance(M("ActorOption"),flags,null,new object[]{theme,slot==0?150:250},null),slot++);
var def=M("ActorContract").GetMethod("Start",flags)!.GetParameters()[9].DefaultValue;
var order=Static("ActorContract","Start",Guid.NewGuid(),Enum.Parse(M("ActorTier"),"Upper"),9,-1,10000,true,true,false,candidates,def,false);
var selected=new[]{"clear-audio","single-pov","memory-gap"};
var fee=Apply(M("ActorOption"),"QuoteFor",candidates.GetValue(0),(object)selected)!;
var paid=Apply(M("ActorContract"),"Choose",order,0,10,fee,true,selected)!;
Put("actor_upper_contract_v1",(string)Apply(M("ActorContract"),"Encode",paid)!);
var loaded=Static("ActorAppointments","Read",Enum.Parse(M("ActorTier"),"Upper"));
var delivered=Apply(M("ActorContract"),"BuildDelivery",loaded,11,Static("ConfirmedThemeCatalog","Find","romance"),2,false)!;
var sample=Static("Tape","Edit",delivered,Enum.Parse(M("EditKind"),"RoughCut"),Guid.NewGuid());
// Use actual game grids, ownership and tape tags. Only the Unity-dependent event price
// and the roll are supplied by the fixture.
var showcase=Grid();
Set(shop,"<showcaseElement>k__BackingField",showcase);
{
    // The doctor's previous purchases and current availability are distinct concepts.
{
    const string denoise="braindance_edit_chip_test", rentalRecipe="braindance_rental_chip",
        remove="braindance_remove_rental_chip", rough="braindance_rough_cut_chip";
    var stockItems=Bag(Grid());
    HashSet<string> Available() => (HashSet<string>)Static("EditorCommerce","AvailableChips",stockItems);
    int Covered() => (int)Static("EditorCommerce","CoveredBasics",stockItems);
    var recipe=Item("braindance_programmable_edit_chip");
    Tag(recipe,"braindance_expansion.edit_memory_v1",rentalRecipe+";"+rentalRecipe+";"+rough+";unknown");
    var starter=Item(denoise);
    stockItems.Add(starter);
    stockItems.Add(recipe);
    stockItems.Add(Item(remove,false));
    stockItems.Add(null);
    stockItems.Add(Item(null!));
    var empty=Item(rough);
    Set(empty,"unitCount",0);
    stockItems.Add(empty);
    Check(Available().SetEquals(new[]{denoise,rentalRecipe}) && Covered()==3,
        "owned chips and usable recipes count once, ignoring unpaid, empty and unknown stock");
    stockItems.Clear();
    Check(Covered()==0 && Available().Count==0,"starter gifts and memory alone do not leave a purchase receipt");
    var purchase=Item(remove);
    Tag(purchase,"BOUGHT_PRICE_TAG",500);
    stockItems.Add(purchase);
    Check(Covered()==4 && Available().SetEquals(new[]{remove}),"older paid receipt recovered from an owned chip");
    stockItems.Clear();
    Check(Covered()==4 && Available().Count==0,"doctor remembers a lost purchase while the retired editor prioritizes it again");
    Put("editor_basic_chips_bought_v1","0");
    var nativeInventory=N("HiddenStashHelper").GetMethod("GetAllOwnedItemsWithStash",flags);
    var bound=M("EditorCommerce").GetField("OwnedWithStash",flags)!.GetValue(null) as Delegate;
    Check(bound?.Method==nativeInventory,"stock inventory query matches the native API on this game version");
}
var merch=(IList)N("OutOfStockSignHelper").GetField("Merchants",flags)!.GetValue(null)!;
    int originalCount=merch.Count;
    Static("EditorCommerce","RegisterRetiredSign");
    Static("EditorCommerce","RegisterRetiredSign");
    Check(merch.Count==originalCount+1,"retired editor added once to native sign roster");
    var row=merch.Cast<object>().Last();
    Check((string)row.GetType().GetField("id")!.GetValue(row)! == "braindance_expansion.retired_editor" &&
        (int)row.GetType().GetField("weekday")!.GetValue(row)! == 4,"retired editor native sign identity and Thursday");
    var sign=Item("sign_out_of_stock"); Set(sign,"parentInventory",showcase);
    Tag(sign,"OUT_OF_STOCK_SIGN_OFF_STRING","braindance_expansion.retired_editor");
    Bag(showcase).Add(sign);
    Check((bool)Apply(N("OutOfStockSignHelper"),"IsOff",null,sign,"braindance_expansion.retired_editor")!,"native sign recognizes retired editor filter");
    Tag(sign,"OUT_OF_STOCK_SIGN_OFF_STRING","retired_gunsmith");
    Check(!(bool)Apply(N("OutOfStockSignHelper"),"IsOff",null,sign,"braindance_expansion.retired_editor")!,"other disabled merchant does not match retired editor");
    Bag(showcase).Remove(sign);
    Static("EditorCommerce","UnregisterRetiredSign");
    Check(merch.Count==originalCount,"mod disable removes only its own native sign row");
}
// The panel sees the sign, but the native quota loop must never see it.
{
    const string signId="braindance_buyback_sign", supplierId="braindance_expansion_ordinary_supplier";
    const string cutId="braindance_expansion.rough_cut_client";
    var nativeRow=("native_seller",60,"native_sign");
    List<(string,int,string)> Forecast() {
        var rows=new List<(string,int,string)>{nativeRow};
        Static("BuybackSign+SupplierPredictionPatch","Postfix",rows);
        return rows;
    }
    var signManager=Un(N("StoreClientManager"));
    var pending=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreClient")))!;
    Set(signManager,"clientStack",pending);
    Set(store,"storeClientManager",signManager);
    Static("BuybackSign","Enable",(object?)null);
    Delegate? SignHook() => ((Delegate?)N("ModHook").GetField("OnGenerateCustomerVeryLate",flags)!.GetValue(null))?
        .GetInvocationList().SingleOrDefault(d=>d.Method.DeclaringType==M("BuybackSign"));
    var late=SignHook()!;
    (int Cut,int Seller) Available() => ((int,int))Static("BuybackSign","SignChances",true);
    List<(string,int,string)> NativeRows() {
        object?[] state={null};
        Apply(M("BuybackSign+NormalInvitations"),"Prefix",null,state);
        try { return Forecast(); }
        finally { Static("BuybackSign+NormalInvitations","Finalizer",state[0]); }
    }
    late.DynamicInvoke(signManager);
    Check(Forecast().SequenceEqual(new[]{nativeRow}) && pending.Count==0 && Available()==default,
        "no sign preserves the native prediction and queues no guest");
    var unowned=Item(signId,false);
    Set(unowned,"parentInventory",showcase);Bag(showcase).Add(unowned);
    late.DynamicInvoke(signManager);
    Check(Available()==default && pending.Count==0,"unowned signs cannot invite anyone");
    int hangingCount=0;
    int NativeDisplayCount(string id) => (int)Apply(N("ShowcaseHelper"),"GetShowCaseContainItemCount",null,id)!;
    Func<string,int> extendedCount=id=>NativeDisplayCount(id)+hangingCount;
    bool HasExtendedSign() => (bool)Static("BuybackSign","HasExtendedDisplaySign",Bag(showcase),extendedCount);
    Check(NativeDisplayCount(signId)==1 && !HasExtendedSign(),
        "base-game sign query counts an unpaid shelf item but it cannot attract mod visitors");
    hangingCount=1;
    Check(HasExtendedSign(),"one lit mounted sign qualifies even with an unpaid shelf sign");
    Bag(showcase).Remove(unowned);
    Check(NativeDisplayCount(signId)==0 && HasExtendedSign(),
        "an active hanging sign qualifies with an empty shelf");
    hangingCount=0;
    Check(!HasExtendedSign(),"off, removed, or no hanging mod does not activate the sign");
    bool SignInvited() => (bool)Static("BuybackSign","AlreadyInvited",10);
    var sign=Item(signId);
    Set(sign,"parentInventory",showcase); Bag(showcase).Add(sign);
    Check(Forecast().SequenceEqual(new[]{nativeRow,(supplierId,75,signId)}) &&
        NativeRows().SequenceEqual(new[]{nativeRow}) && Available()==(0,75),
        "without a cutter only the independent seller roll has a 75 percent chance");
    var cutter=Item("braindance_rough_cutter");
    var instances=M("RoughCutter").GetField("Instances",flags)!.GetValue(null)!;
    Apply(instances.GetType(),"Add",instances,cutter,Un(M("RoughCutter")));
    Set(cutter,"parentInventory",back); Bag(back).Add(cutter);
    var both=Forecast();
    Check(both.SequenceEqual(new[]{nativeRow,(cutId,50,""),(supplierId,50,signId)}),
        "panel shows complementary chances without consuming an invitation");
    Static("BuybackSign+SupplierPredictionPatch","Postfix",both);
    Check(both.SequenceEqual(Forecast()),"repeated prediction does not duplicate sign invitations");
    var duplicateSign=Item(signId);
    Set(duplicateSign,"parentInventory",showcase);Bag(showcase).Add(duplicateSign);
    Check(NativeRows().SequenceEqual(new[]{nativeRow}) && Forecast().SequenceEqual(both) && Available()==(50,50),
        "multiple signs leave the native quota untouched and share one independent roll");
    Bag(showcase).Remove(duplicateSign);
    Static("Balance","Load","supply.cut_client_chance=37\nsupply.buyback_supplier_chance=81",null);
    Check(Forecast().SequenceEqual(new[]{nativeRow,(cutId,37,""),(supplierId,63,signId)}) &&
        Available()==(37,63) && NativeRows().SequenceEqual(new[]{nativeRow}),"configured split uses the full remaining share");
    Static("Balance","Load","supply.cut_client_chance=0",null);
    Check(Available()==(0,75),"disabled cut client leaves the seller intact");
    Static("Balance","Load","supply.buyback_supplier_chance=0",null);
    Check(Available()==(50,0),"disabled seller cannot be selected");
    Static("Balance","Load","supply.cut_client_chance=100",null);
    Check(Available()==(100,0),"exclusive editing needs no secondary roll");
    Static("Balance","Load","supply.cut_client_chance=0\nsupply.buyback_supplier_chance=0",null);
    late.DynamicInvoke(signManager);
    Check(Available()==default && pending.Count==0,"both roles disabled leaves the slot empty");
    Static("Balance","Load",null,null);
    foreach(string role in new[]{cutId,supplierId}) {
        var guestForSign=Activator.CreateInstance(N("StoreClient"))!;
        Apply(N("ModHelper"),"SetClientSource",null,guestForSign,bd);
        Set(guestForSign,"identifier",role);Set(guestForSign,"attractedItemId",signId);
        pending.Add(guestForSign);
        Check(SignInvited() && Forecast().SequenceEqual(both) && NativeRows().SequenceEqual(new[]{nativeRow}),
            "a pending visitor leaves both sign rates visible without sharing them with native generation");
        late.DynamicInvoke(signManager);
        Check(Available()==default && pending.Count==1,role+" suppresses any second sign invitation while queued");
        pending.Clear();
        Check(Available()==(50,50) && Get("buyback_sign_last_visit_day")=="",
            "a lost transient queue can be rebuilt before arrival");
        Set(visit,"storeClient",guestForSign);
        Check(SignInvited() && Forecast().SequenceEqual(both) && NativeRows().SequenceEqual(new[]{nativeRow}),
            "at the counter the panel still describes the sign, without a second native invitation");
        late.DynamicInvoke(signManager);
        Check(Available()==default && pending.Count==0,role+" also reserves the slot while at the counter");
        Static("BuybackSign+SignSellerPatch","Postfix",guestForSign);
        ((Action)FieldOf(guestForSign,"OnArrival"))();
        Set(visit,"storeClient",seller);
        Static("BuybackSign","RegisterSupplier");
        Static("BuybackSign","RegisterSupplier");
        late.DynamicInvoke(signManager);
        Check(Available()==default && pending.Count==0 && Forecast().SequenceEqual(both) &&
            NativeRows().SequenceEqual(new[]{nativeRow}) &&
            Get("buyback_sign_last_visit_day")=="10",role+" saved arrival survives repeated loads");
        Set(station,"dayCounter",11);
        Check(Available()==(50,50) && Forecast().SequenceEqual(both) && Get("buyback_sign_last_visit_day")=="10",
            "a saved arrival unlocks the next day without changing the saved day on refresh");
        Set(station,"dayCounter",10);
        Put("buyback_sign_last_visit_day","");
    }
    // With no cutter the 75% seller roll can miss. The panel still describes the current display.
    Bag(back).Remove(cutter);
    var sellerOnly=new[]{nativeRow,(supplierId,75,signId)};
    M("BuybackSign").GetField("missedDay", flags)!.SetValue(null,10);
    Check(SignInvited() && Available()==default &&
        Forecast().SequenceEqual(sellerOnly) && NativeRows().SequenceEqual(new[]{nativeRow}),
        "a missed invitation keeps the seller rate without reopening the daily roll");
    Bag(showcase).Remove(sign);
    Check(Forecast().SequenceEqual(new[]{nativeRow}) && Available()==default,
        "a removed sign immediately stops advertising even after the roll");
    Bag(showcase).Add(sign);
    Check(Forecast().SequenceEqual(sellerOnly) && Available()==default,
        "putting the sign back restores its rate but cannot reroll a miss");
    Bag(back).Add(cutter);
    late.DynamicInvoke(signManager);
    Check(Forecast().SequenceEqual(both) && Available()==default && pending.Count==0 &&
        Get("buyback_sign_last_visit_day")=="",
        "adding a cutter refreshes the split without rerolling or saving a missed visit");
    Set(station,"dayCounter",11);
    Check(Available()==(50,50),"a miss only blocks invitations for its own day");
    Set(station,"dayCounter",10);
    M("BuybackSign").GetField("missedDay", flags)!.SetValue(null,-1);
    const string blackCut="braindance_expansion.rough_cut_black", upperCut="braindance_expansion.rough_cut_upper";
    var cutReps=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreReputation")))!;
    object Rep(string faction, double value) {
        var rep=Un(N("StoreReputation")); Set(rep,"factionId",faction); Set(rep,"amount",value); return rep;
    }
    cutReps.Add(Rep("FACTION_BLACK_MARKET",30));
    cutReps.Add(Rep("FACTION_UPPER_LEVEL",50));
    Set(store,"storeReputations",cutReps);

    // Match the real service unlock chain: registration flags plus native purchased states.
    var networkField=N("PlayerStore").GetField("networkUpgrade",flags)!;
    var previousNetwork=networkField.GetValue(store);
    var upgradeType=N("NetworkUpgrade");
    var upgrades=(IDictionary)Apply(upgradeType,"InitUpgradeDict",null)!;
    networkField.SetValue(store,upgrades);
    string Key(string owner,string member)=>(string)M(owner).GetField(member,flags)!.GetRawConstantValue()!;
    var apprentice=Key("CashOnlyEditorService","ApprenticeId");
    var upper=Key("ActorAppointments","UpperId");
    var dark=Key("ActorAppointments","DarkId");
    var actorsEnabled=M("ActorAppointments").GetField("enabled",flags)!;
    var apprenticeAvailable=M("CashOnlyEditorService").GetField("apprenticeAvailable",flags)!;
    var oldActorEnabled=actorsEnabled.GetValue(null);
    var oldApprenticeAvailable=apprenticeAvailable.GetValue(null);
    actorsEnabled.SetValue(null,true);
    apprenticeAvailable.SetValue(null,true);
    void PurchaseState(string key,bool bought)
    {
        if (!upgrades.Contains(key))
            upgrades[key]=Activator.CreateInstance(upgradeType,flags,null,new object[]{key},null)!;
        Set(upgrades[key]!,"state",bought?2:1);
    }
    (int Black,int Upper) CutForecast(int day)
    {
        Set(station,"dayCounter",day);
        var rows=Forecast();
        int Chance(string id)=>rows.SingleOrDefault(r=>r.Item1==id).Item2;
        return (Chance(blackCut),Chance(upperCut));
    }
    try
    {
        PurchaseState(apprentice,false); PurchaseState(upper,false); PurchaseState(dark,false);
        Check(CutForecast(60)==(0,0),"faction visits require purchased performer referrals even on day sixty");
        PurchaseState(apprentice,true);
        Check(CutForecast(60)==(0,0),"apprenticeship alone does not unlock faction visitors");
        PurchaseState(upper,true);
        Check(CutForecast(60)==(0,20),"upper referral alone unlocks only the upper route");
        PurchaseState(dark,true);
        Check(CutForecast(14)==(0,0),"both faction routes are locked before day fifteen");
        Check(CutForecast(15)==(10,10) && CutForecast(29)==(10,10),"day fifteen to twenty-nine faction routes use ten-percent caps");
        var middle=CutForecast(30);
        var factionForecast=Forecast();
        Check(middle==(10,20) && CutForecast(59)==(10,20) &&
            factionForecast.Contains((cutId,50,"")) && NativeRows().SequenceEqual(new[]{nativeRow}),
            "day thirty to fifty-nine caps are twenty percent with separate faction reputations and independent ordinary visits");
        Set(cutReps[0]!,"amount",100d); Set(cutReps[1]!,"amount",100d);
        Check(CutForecast(59)==(20,20) && CutForecast(60)==(30,30),"high reputation reaches the increased day-sixty cap");
        Set(cutReps[0]!,"amount",19d); Set(cutReps[1]!,"amount",20d);
        Check(CutForecast(60)==(0,5),"faction reputation threshold is twenty, independently for each route");
        Set(cutReps[0]!,"amount",30d); Set(cutReps[1]!,"amount",50d);
        Put("faction_rough_cut_black_last","29");
        Check(CutForecast(30)==(0,20),"one route in cooldown does not suppress the other");
        Check(CutForecast(31)==(10,20),"black route reopens two calendar days after arrival");
        Put("faction_rough_cut_roll_day","31");
        Put("faction_rough_cut_roll","0");
        Check(CutForecast(31)==(0,0),"a saved missed roll cannot invite another faction guest that day");
        Put("faction_rough_cut_roll_day","");
        Bag(showcase).Remove(sign);
        Check(CutForecast(31)==(0,0),"faction clients still require a displayed sign");
    }
    finally
    {
        actorsEnabled.SetValue(null,oldActorEnabled);
        apprenticeAvailable.SetValue(null,oldApprenticeAvailable);
        networkField.SetValue(store,previousNetwork);
        Put("faction_rough_cut_black_last","");
        Put("faction_rough_cut_roll_day","");
        Put("faction_rough_cut_roll","");
    }
    Set(store,"storeReputations",null);
    Set(station,"dayCounter",10);
    Static("BuybackSign","Disable");
    Check(SignHook()==null && Available()==default,"unloading removes the independent sign callback");
    Set(store,"storeClientManager",null);
    Bag(back).Remove(cutter); Bag(showcase).Remove(sign);
}
var blackThemes=(Array)Static("ConfirmedThemeCatalog","Black");
object InCase(object tape,long price,bool owned=true,string sku="braindance_master_tape")
{
    var disc=Item(sku,owned);
    Set(disc,"parentInventory",showcase);
    Set(disc,"unitValue",price);
    Tag(disc,"braindance_expansion.tape_v1",(string)Apply(M("Tape"),"Encode",tape)!);
    Bag(showcase).Add(disc);
    return disc;
}
var blackTheme=blackThemes.GetValue(0)!;
var blackRaw=Apply(M("PrimaryDefinition"),"CreateRaw",blackTheme,Guid.NewGuid(),2,Read(blackTheme,"FixedBase"),"",false,false)!;
var blackDisc=Static("Tape","Edit",blackRaw,Enum.Parse(M("EditKind"),"RoughCut"),Guid.NewGuid());
Func<object,long> valuation=disc=>(long)Read(disc,"unitValue");
(int total,int highest) Display() => ((int,int))Static("VisitingBlackBuyers","ReadShowcase",valuation);
string? Pick(int day,int roll)
{
    var v=Display();
    return (string?)Static("VisitingBlackBuyers","PickVisitor",day,v.total,v.highest,(Func<int,bool>)(chance=>roll<chance));
}
const string upperId="braindance_expansion.upper_black_tape_buyer", touristId="braindance_expansion.tourist_black_tape_buyer";
InCase(blackRaw,4500);InCase(Static("Tape","Blank",Guid.NewGuid()),1100,true,"braindance_carrier");
InCase(blackDisc,2000,false);InCase(sample,4000,true,"unrelated_item");
Check(Display()==(0,0) && Pick(20,0)==null,"masters, blanks, unowned displays and unrelated goods do not count");
var ordinaryDisc=InCase(sample,600);
const string nativeBdType="BRAINDANCE_EXPANSION_MEDIA";
Set(ordinaryDisc,"itemTypes",new List<string>());
Set(ordinaryDisc,"parentInventory",null);
Static("ExpansionMod","ApplyCategory",ordinaryDisc,true);
Check((bool)Apply(N("GameItem"),"IsGameItemType",ordinaryDisc,nativeBdType)!,
    "finished tape receives native category without the Unity localization table");
Static("ExpansionMod","ApplyCategory",ordinaryDisc,false);
Check(!(bool)Apply(N("GameItem"),"IsGameItemType",ordinaryDisc,nativeBdType)!,
    "unfinished or blank tape does not keep the native category");
Set(ordinaryDisc,"parentInventory",showcase);
Check(Display()==(600,0) && Pick(14,0)==null,"exactly 600 credits does not qualify");
int valued=0;
Func<object,long> forecastPrice = obj =>
{
    Check(ReferenceEquals(obj,ordinaryDisc),"only owned eligible media are valued");
    valued++;
    return valuation(obj);
};
Check(!(bool)Apply(N("GameItem"),"IsGameItemType",ordinaryDisc,nativeBdType)! &&
      (int)Static("BraindanceBuyers","DisplayTotal",Bag(showcase),forecastPrice)==600 && valued==1,
      "owned finished tape without a native tag counts; blanks, masters and unpaid goods do not");
Check((int)Static("BraindanceBuyers","DisplayTotal",Bag(showcase),(Func<object,long>)(_=>long.MaxValue))==int.MaxValue,
      "extreme modded prices cannot overflow the Braindance forecast score");
var ordinaryBlank=Static("Tape","Blank",Guid.NewGuid());
var ordinaryJob=Static("CopyJob","Start",Guid.NewGuid(),sample,ordinaryBlank);
var ordinaryCopy=Static("Tape","Finish",ordinaryJob,sample,ordinaryBlank);
InCase(ordinaryCopy,1,true,"braindance_carrier");
Check(Display()==(601,0) && Pick(13,0)==null && Pick(14,29)==upperId && Pick(14,30)==null &&
    !(bool)Static("VisitingBlackBuyers","Accepts",ordinaryDisc),
    "ordinary originals and copies attract a mod hedonist at 601 but cannot be sold to them");
(int upper,int tourist) ForecastVisitor(int day)
{
    var v=Display();
    return ((int,int))Static("VisitingBlackBuyers","VisitorChances",day,v.total,v.highest);
}
Check(ForecastVisitor(13)==(0,0) && ForecastVisitor(14)==(30,0),
    "unmodified native showcase with 601 legal credits previews only 30% hedonist");
var blackItem=InCase(blackDisc,300);
Check(ForecastVisitor(14)==(30,70) && ForecastVisitor(13)==(0,100),
    "mixed showcase previews complementary chances; before day 14 tourist only");
for(int day=13;day<=15;day++)
{
    var odds=ForecastVisitor(day);
    var actual=Enumerable.Range(0,100).Select(roll=>Pick(day,roll)).ToArray();
    Check(actual.Count(x=>x==upperId)==odds.upper && actual.Count(x=>x==touristId)==odds.tourist,
        "forecast matches all 100 actual roll outcomes on day "+day);
}
string Preview(string text,(int,int) odds)=>(string)Static("VisitingBlackBuyers","FormatForecast",text,"No goods detected",odds,"Hedonist","Tourist");
Check(Preview("No goods detected",(0,100))=="- Tourist (100%)" &&
      Preview("- Buyer (Braindance)",(30,0))=="- Buyer (Braindance)\n- Hedonist (30%)" &&
      Preview("- Tourist (100%)",(0,100))=="- Tourist (100%)" &&
      Preview("No goods detected",(0,0))=="No goods detected",
      "UI forecast replaces empty row, preserves native rows, and does not duplicate");

{
    // Fixtures reproduce factory fields without starting the game's UI, RNG or localization services.
    object Client(string id, bool blackOffer, bool dealer=false) {
        var c=Activator.CreateInstance(N("StoreClient"))!;
        Set(c,"identifier",id);
        Set(c,"clientIntent",Enum.Parse(N("StoreClient+ClientIntent"),"BUY"));
        if(dealer) Apply(N("StoreClientFactionSetup"),"InitBlackMarket",null,c);
        else Set(c,"clientFaction","FACTION_UPPER_LEVEL");
        if(blackOffer) {
            Set(c,"AcceptingContrabandOverride",true);
            Set(c,"noAcceptingContraband",false);
            Set(c,"willAcceptItem",M("VisitingBlackBuyers").GetMethod("Accepts",flags)!.CreateDelegate(typeof(Func<,>).MakeGenericType(N("GameItem"),typeof(bool))));
        } else {
            ((IList)FieldOf(c,"clientBuyingTagList")).Add("SUBSTANCE");
        }
        Apply(N("StoreClient"),"CompleteClientCreation",c,false);
        return c;
    }
    var visitor=Client("upperLowerVisitor",false);
    var upperBlack=Client(upperId,true);
    var market=Client("braindance_expansion.black_tape_dealer",true,true);
    Check((string)FieldOf(market,"clientFaction")=="FACTION_BLACK_MARKET" && !(bool)FieldOf(market,"isNoContributeToEvidence"),"dealer faction set by native InitBlackMarket and crime reporting enabled");
    var sec=Un(N("SecData"));
    int Modifier(object client,int value)=>(int)N("SecData").GetMethod("ApplyCrimeModifier",flags,null,new[]{N("StoreClient"),typeof(int)},null)!.Invoke(sec,new object[]{client,value})!;
    foreach (int val in new[]{1,500,1000,1001,2999}) {
        var m=Modifier(market,val);
        var u=Modifier(upperBlack,val);
        Check(m==val/2 && u==val,"native ApplyCrimeModifier: value "+val+" black-market "+m+" upper "+u);
    }
    void Media(object item, string type, bool contraband) {
        Set(item,"itemTypes",new List<string>{type});
        Set(item,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
        Tag(item,type,true);
        Tag(item,"CONTRABAND_ITEM_TAG",contraband);
    }
    Media(blackItem,"BRAINDANCE_EXPANSION_MEDIA",true);
    Media(ordinaryDisc,"BRAINDANCE_EXPANSION_MEDIA",false);
    var sub=Item("sample_substance");
    Media(sub,"SUBSTANCE",false);
    Check((string)Static("BlackBraindanceCrime","ClassifySale","CONTRABAND_TRAFFICKING",blackItem)=="BRAINDANCE_EXPANSION_BLACK_TRAFFICKING","black disc retains its own crime label");
    bool Accept(object c,object item)=>(bool)Apply(N("StoreClient"),"IsClientBuyingThisItem",c,item)!;
    Check(Accept(visitor,sub) && !Accept(visitor,blackItem) && !Accept(visitor,ordinaryDisc),"native upperLowerVisitor SUBSTANCE only: positive control accepted, black and ordinary discs rejected");
    foreach(var c in new[]{upperBlack,market}) {
        Check(Accept(c,blackItem) && !Accept(c,ordinaryDisc) && !Accept(c,sub) && (bool)((Delegate)Read(c,"willAcceptItem")).DynamicInvoke(blackItem)!,FieldOf(c,"identifier")+": native acceptance incl. contraband, rejects ordinary and substance");
    }
    // Wild's referral factories depend on Unity localization and portrait RNG. Use their
    // registered IDs and buying tags with the actual native refusal and purchase methods.
    var referralFactories=(IDictionary)N("StoreClientListDict").GetField("storeClientDict",flags)!.GetValue(null)!;
    object ReferralDisc(object tape, bool isBlack, string sku="braindance_master_tape")
    {
        var disc=Item(sku);
        Tag(disc,"braindance_expansion.tape_v1",(string)Apply(M("Tape"),"Encode",tape)!);
        Media(disc,"BRAINDANCE_EXPANSION_MEDIA",isBlack);
        return disc;
    }
    var rawItem=ReferralDisc(blackRaw,true);
    var blankItem=ReferralDisc(ordinaryBlank,false,"braindance_carrier");
    var blackJob=Static("CopyJob","Start",Guid.NewGuid(),blackDisc,ordinaryBlank);
    var blackCopy=ReferralDisc(Static("Tape","Finish",blackJob,blackDisc,ordinaryBlank),true,"braindance_carrier");
    var maskedItem=ReferralDisc(Static("Tape","Edit",blackDisc,Enum.Parse(M("EditKind"),"Mosaic"),Guid.NewGuid()),false);
    // The Out of Stock sign can occupy the cell beside a rotated disc. Neither the buyer
    // nor the badge should treat it as media, even with a merchant filter configured.
    {
        var sign=Item("sign_out_of_stock");
        Set(sign,"itemTypes",new List<string>());
        Set(sign,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
        Tag(sign,"IMPORTANT_TAG",true);
        Tag(sign,"OUT_OF_STOCK_SIGN_OFF_STRING",bd+".retired_editor");
        Tag(sign,"SHOWCASE_SPECIAL_ITEM_TAG","");
        var buyer=Client(bd+".ordinary_buyer",false);
        Set(buyer,"displayName","Buyer");
        warnedLabels.Add(bd+":buyer_regular_greet");
        try { Static("BraindanceBuyers","ConfigureOrdinaryDemand",buyer,"romance","clear-audio"); }
        catch(TargetInvocationException e) when (e.InnerException is NullReferenceException ex &&
            ex.TargetSite?.DeclaringType==N("RichTextBuilder") && ex.TargetSite.Name=="Add") {}
        var wants=(Delegate)Read(buyer,"willAcceptItem");
        Check((bool)Apply(N("OutOfStockSignHelper"),"IsSign",null,sign)! && !(bool)wants.DynamicInvoke(sign)! &&
            !Accept(buyer,sign) && !Accept(upperBlack,sign) && !Accept(market,sign) && Accept(buyer,ordinaryDisc),
            "Out of Stock sign is neither preferred nor bought, finished disc is accepted");
        string Heart(object it) => Static("BuyerRequest","Match",Static("ExpansionMod","ReadTape",it),
            false,"","romance","missing",false).ToString()!;
        Check(Heart(sign)=="None" && Heart(ordinaryDisc)=="Partial","only the matching disc gets a hollow heart");
        var shape=Activator.CreateInstance(N("GridShapeBuilder"),2,1)!;
        foreach(int turn in new[]{0,1,2,3})
        {
            Apply(N("GridShapeBuilder"),"SetOrientation",shape,turn);
            var corner=Static("BraindanceBuyers+BuyerHearts","TopRight",shape,32,2);
            Check((float)FieldOf(corner,"x")== (turn%2==0 ? 62 : 30) && (float)FieldOf(corner,"y")==-2,
                "heart stays inside the rightmost occupied cell at turn "+turn);
        }
    }
    var lockedItem=ReferralDisc(blackDisc,true);
    Tag(lockedItem,"NOT_FOR_RESALE",true);
    var medical=Item("test_medical");
    Media(medical,"MEDICAL",true);
    var previousPredicate=(Func<object,bool>)(item=>ReferenceEquals(item,sub));
    var switchField=M("BraindanceBuyers").GetField("enabled",flags)!;
    var priorSwitch=switchField.GetValue(null);
    foreach(var (id,method,patch,tags) in new[]{
        ("criminalBuyerThief","CreateCriminalBuyerThief","ReferredThief",new[]{"ACCESS_CARD","MEDICAL","MELEE_WEAPON"}),
        ("criminalBuyerMerc","CreateCriminelMerc","ReferredMercenary",new[]{"ARMOR","MEDICAL","WEAPON","MUNITION","AMMUNITION","SECURITY_SUPPLY"})})
    {
        void Attach(object c)=>Static("BraindanceBuyers+"+patch,"Postfix",c);
        var buyer=Client(id,false,true);
        var nativeTags=(IList)FieldOf(buyer,"clientBuyingTagList");
        nativeTags.Clear();
        foreach(string tag in tags)nativeTags.Add(tag);
        Set(buyer,"clientBudget",625);
        Check(((Delegate)referralFactories[id]!).Method.Name==method && Accept(buyer,medical) && !Accept(buyer,blackItem),
            "Wild "+id+" starts with the native referral factory and original tags");
        Enable("BraindanceBuyers");
        Attach(buyer);
        Attach(buyer);
        Check(Accept(buyer,blackItem) && Accept(buyer,blackCopy) && Accept(buyer,maskedItem) &&
            (bool)((Delegate)Read(buyer,"willAcceptItem")).DynamicInvoke(blackItem)! &&
            !Accept(buyer,ordinaryDisc) && !Accept(buyer,rawItem) && !Accept(buyer,blankItem) && !Accept(buyer,lockedItem),
            "Wild "+id+" buys finished black discs and copies only, retains native resale veto");
        Check(Accept(buyer,medical) && !Accept(buyer,sub) && nativeTags.Cast<string>().SequenceEqual(tags) &&
            (int)FieldOf(buyer,"clientBudget")==625 && Modifier(buyer,1001)==500,
            "Wild "+id+" keeps original stock, budget and native black-market crime modifier");
        Attach(visitor);
        Check(!Accept(visitor,blackItem) && Accept(visitor,sub),"Wild "+id+" leaves unrelated buyers untouched");
        var custom=Client(id,false,true);
        ((IList)FieldOf(custom,"clientBuyingTagList")).Clear();
        Set(custom,"willAcceptItem",previousPredicate);
        Attach(custom);
        Check(Accept(custom,sub) && Accept(custom,blackItem) && !Accept(custom,ordinaryDisc),
            "Wild "+id+" preserves a pre-existing item preference without recursion");
        switchField.SetValue(null,false);
        Check(!Accept(buyer,blackItem) && Accept(buyer,medical) && Accept(custom,sub) && !Accept(custom,blackItem),
            "Wild "+id+" removes only the extra acceptance when disabled");
    }
    switchField.SetValue(null,priorSwitch);

}

Check(Display()==(901,300) && Pick(13,0)==touristId && Pick(14,29)==upperId && Pick(14,30)==touristId &&
    (bool)Static("VisitingBlackBuyers","Accepts",blackItem),
    "mixed cabinet uses all finished discs and preserves the tourist's black-only budget floor on a miss");
Bag(showcase).Clear();
InCase(blackDisc,601);
Check(Pick(14,29)==upperId && Pick(14,30)==touristId,"black-only showcase has the same 30 percent split");
int Budget(int day,int add)=>(int)Static("ShowcaseRanking","BlackVisitorBudget",blackThemes,day,(Func<int,int,int>)((a,b)=>Math.Clamp(add,a,b)));
var mean=blackThemes.Cast<object>().Average(t=>(int)Read(t,"FixedBase"));
Check(Budget(14,0)==(int)Math.Round(mean*1.5)+14 && Budget(14,85)==Budget(14,0)+85 && Budget(114,0)==Budget(14,0)+100,
    "hedonist budget from all "+blackThemes.Length+" active black themes, day 14 range "+Budget(14,0)+".."+Budget(14,85));
Bag(showcase).Clear();
Check(((string)Apply(M("Tape"),"Encode",sample)!).Contains("clear-audio") && (bool)Read(Read(sample,"Content"),"HasNoise"),
    "old paid actor contract kept its original traits through read, delivery and rough cut");

var rental=Static("Tape","Edit",sample,Enum.Parse(M("EditKind"),"Rental"),Guid.NewGuid());
var encoded=(string)Apply(M("Tape"),"Encode",rental)!;
var physical=((Guid)Read(rental,"Instance")).ToString("N");
string NewId()=>Guid.NewGuid().ToString("N");
string TapeState()=>encoded.Replace(physical,NewId());
const string rentals="tape_rentals_v1";
object Lease(int charge, bool taken, int paidDays=1)=>new {
    Id=NewId(),TapeState=TapeState(),Sold=5,Term=1,Value=600,Risk=600,Roll=77,PaidDays=paidDays,
    Placed=true,Collected=taken,NotedDays=0,LockedDailyCharge=charge
};
IList Leases()=>(IList)Static("RentalLedger","Read");
Enable("RentalLedger");
{
    Set(station,"dayCounter",10);
    var activeRows = new[]{new {Id=NewId(),TapeState=TapeState(),Sold=8,Term=5,Value=600,Risk=600,Roll=77,PaidDays=1,Placed=false,Collected=false,NotedDays=0,LockedDailyCharge=60},
        new {Id=NewId(),TapeState=TapeState(),Sold=9,Term=5,Value=900,Risk=900,Roll=77,PaidDays=0,Placed=false,Collected=false,NotedDays=0,LockedDailyCharge=90},
        new {Id=NewId(),TapeState=TapeState(),Sold=5,Term=1,Value=300,Risk=300,Roll=77,PaidDays=1,Placed=true,Collected=true,NotedDays=1,LockedDailyCharge=30}};
    var snapshot=Json(activeRows);
    Put(rentals,snapshot);int previousCash=Cash();
    var cards=(IList)Static("RentalLedger","DisplayRows");
    Check(cards.Count==2,"rental management excludes collected contracts");
    Check((int)Read(cards[0]!,"Days")==2&&(int)Read(cards[0]!,"Value")==600&&(int)Read(cards[0]!,"Daily")==60&&(long)Read(cards[0]!,"Received")==60L,
        "rental display uses elapsed days, pre-rental value and actual credited rent");
    Check((int)Read(cards[1]!,"Days")==1&&(long)Read(cards[1]!,"Received")==0L,"unpaid day does not appear as income");
    Check(Get(rentals)==snapshot&&Cash()==previousCash,"rental management projection never mutates balance or saved ledger");
    var trackedRental=Static("Tape","Edit",sample,Enum.Parse(M("EditKind"),"TrackedRental"),Guid.NewGuid());
    var trackedText=(string)Apply(M("Tape"),"Encode",trackedRental)!;
    string TrackedState()=>trackedText.Replace(((Guid)Read(trackedRental,"Instance")).ToString("N"),NewId());
    string lostId=NewId(), trackingId=NewId(), liveId=NewId();
    Put(rentals,Json(new[]{
      new {Id=lostId,TapeState=TapeState(),Tracked=false,Sold=5,Term=7,Value=600,Risk=600,Roll=0,PaidDays=3,NotedDays=2,LockedDefault=true},
      new {Id=trackingId,TapeState=TrackedState(),Tracked=true,Sold=5,Term=7,Value=600,Risk=600,Roll=0,PaidDays=3,NotedDays=3,LockedDefault=true},
      new {Id=liveId,TapeState=TapeState(),Tracked=false,Sold=8,Term=7,Value=600,Risk=600,Roll=0,PaidDays=2,NotedDays=2,LockedDefault=true}}));
    string RowStatus(string wanted)=>(string)Read(((IList)Static("RentalLedger","DisplayRows")).Cast<object>().Single(r=>(string)Read(r,"Id")==wanted),"Status").ToString()!;
    Check(RowStatus(lostId)=="Lost"&&RowStatus(trackingId)=="Tracking"&&RowStatus(liveId)=="Active","rental management reveals default only after it becomes effective");
    Check(!(bool)Static("RentalLedger","Dismiss",trackingId)&&!(bool)Static("RentalLedger","Dismiss",liveId),"tracking and active rentals cannot be dismissed");
    Check((bool)Static("RentalLedger","Dismiss",lostId)&&((IList)Static("RentalLedger","DisplayRows")).Count==2&&Leases().Count==3&&Cash()==previousCash,"dismissal hides lost card without removing outstanding receipt or changing credits");
    var retained=Leases();var lost=retained.Cast<object>().Single(r=>(string)Read(r,"Id")==lostId);Set(lost,"NotedDays",3);Static("RentalLedger","Prune",retained,10);
    Check(retained.Count==2,"dismissed lost row retires after final receipt bookkeeping");
    Put(rentals,"broken-json");
    Check(Static("RentalLedger","DisplayRows")==null&&Get(rentals)=="broken-json","invalid ledger is reported and preserved");
    Put(rentals,"");
    Check(((IList)Static("RentalLedger","DisplayRows")).Count==0,"empty ledger displays no rentals");
    Check((int)Static("RentalManagementPanel","Pages",0)==1&&(int)Static("RentalManagementPanel","Pages",6)==1&&(int)Static("RentalManagementPanel","Pages",7)==2,
        "rental cards paginate six per page");
}
Put(rentals,Json(new[]{Lease(0,true), Lease(0,false), Lease(60,true)}));
Static("RentalLedger","Open");
var open=Leases();
Check(open.Count==2 && (int)Read(open[0]!,"NotedDays")==1 && (int)Read(open[1]!,"NotedDays")==0 &&
    (int)Read(open[1]!,"LockedDailyCharge")==60 && Cash()==6000,"zero-rate history pruned only for collected rows, positive receipt still due");
Static("RentalLedger","DeliverNotices");
Static("RentalLedger","Open");
Check(Leases().Count==2 && (int)Read(Leases()[1]!,"NotedDays")==0 && Cash()==6000,
    "no document delivery available: retry receipt without repeat cash");
Put(rentals,Json(new[]{Lease(0,true,0)}));
Static("RentalLedger","Open");
Check(Get(rentals)=="" && Cash()==6000,"new zero-rate rental settles and retires on opening");
var voucher=Static("AdReceiptData","Create",300L,1,false);
var document=Apply(M("AdReceiptData"),"Encode",voucher);
Static("Balance","Load","advertising.commissionPercent=0\nrental.dailyRentPercent=0",null);
Check(Static("AdReceiptData","Read",document)!=null && Static("AdReceiptData","Create",0L,1,true)==null,
    "changing rates to zero preserves old receipt and rejects zero amount");
Put(ads,Json(new[]{new{Id=NewId(),Due=9,Sold=1000,LockedCommission=300,Paid=true}}));
Static("AdvertisingLedger","Write",Static("AdvertisingLedger","Read"));
Check((int)Static("AdvertisingLedger","Commission",((IList)Static("AdvertisingLedger","Read"))[0])==300,
    "locked unpaid document survives a zero commission setting");
Static("Balance","Load",null,null);

const string orderKey="betterfeel_order_v1";
Enable("BetterFeelSupply");
Put("betterfeel_card_delivered","1");
var phone=Un(N("StorePhoneClient"));
var contacts=(IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(long),N("StorePhoneClient")))!;
Set(phone,"locID",M("BetterFeelClientName").GetField("Key",flags)!.GetRawConstantValue());
Set(phone,"dialogFuncId",M("BetterFeelSupply").GetField("ContactId",flags)!.GetRawConstantValue());
Set(phone,"phoneState",Enum.Parse(N("StorePhoneClient+PhoneState"),"Regular"));
contacts.Add(Static("BetterFeelSupply","get_PhoneNumber"),phone);
Set(store,"PhoneClientDict",contacts);
bool CanOrder()=>(bool)Static("BetterFeelSupply","CanOrder",phone);
bool Archive(string value)=>(bool)Static("BetterFeelSupply","ArchiveUnreadable",value);
void RetireBlanks()=>Static("BetterFeelSupply","RetireBlankOnlyRemainder");
string Remainder(int count,string player="")=>Json(new{Due=10, PlayerSku=player, BlankDiscsRemaining=count, Works=Array.Empty<object>()});
Put(orderKey,Remainder(2));
RetireBlanks(); RetireBlanks();
Check(Get(orderKey)=="" && CanOrder(),"a legacy delivery of unsold blanks alone cannot block the next call");
foreach (string saved in new[]{Remainder(2,"braindance_player_bdd_100"),Remainder(-1),Remainder(21),"{invalid",
    Json(new{Due=10,PlayerSku="",BlankDiscsRemaining=1,Works=new[]{new{Theme="romance",OriginalBase=150,Recording=NewId()}}})})
{
    Put(orderKey,saved);
    RetireBlanks();
    Check(Get(orderKey)==saved && !CanOrder(),"retain outstanding players, recordings and unreadable orders during upgrade");
}
Static("Balance","Load","betterfeel.blank_discs_per_order=20\nbetterfeel.blank_disc_markup_percent=100",null);
var freshOrder=(string)Static("BetterFeelSupply","PlanOrder",10,(Func<int,int>)new Random(115).Next);
Check(!freshOrder.Contains("BlankDiscsRemaining") && Static("BetterFeelSupply","ParseOrder",freshOrder)!=null,
    "a legacy Balance.cfg cannot restore blank disc sales");
Static("Balance","Load",null,null);
string legacy=Json(new{Due=10,Works=new[]{new{Theme="romance",OriginalBase=150,Recording=NewId()}}});
Put(orderKey,legacy);
Check(Static("BetterFeelSupply","ReadOrder")!=null && !Archive(legacy) && Get(orderKey)==legacy,
    "legacy order without player SKU loads and cannot be cancelled by recovery");
var broken=new[]{"{invalid",legacy.Replace("romance","removed"),
    legacy.Replace("\"Theme\":","\"FilmId\":\"future_movie\",\"Theme\":")};
var data=(Dictionary<string,string>)Apply(N("PlayerStore"),"ModData",store)!;
foreach(var bad in broken)
{
    Put(orderKey,bad);
    Check(Static("BetterFeelSupply","ReadOrder")==null && Get(orderKey)==bad && !CanOrder(),"unreadable order remains unchanged");
    Put(orderKey,legacy);
    Check(!Archive(bad) && Get(orderKey)==legacy,"stale cancellation cannot overwrite newer order");
    Put(orderKey,bad);
    Check(Archive(bad) && !Archive(bad) && Get(orderKey)=="" && CanOrder() &&
        data.Any(entry=>entry.Key.StartsWith(bd+":betterfeel_order_backup_v1_") && entry.Value==bad),
        "explicit cancellation preserves the exact original in this store");
}
Check(data.Keys.Count(k=>k.StartsWith(bd+":betterfeel_order_backup_v1_"))==3,"recovery backups do not overwrite earlier records");
Set(phone,"phoneState",Enum.Parse(N("StorePhoneClient+PhoneState"),"Cooldown"));
Check(!CanOrder(),"recovery never bypasses contact cooldown");

var sellItems=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
sellItems.Add(first);sellItems.Add(second);
object Begin()
{
    object?[] argsForPrefix={sellItems,null};
    Apply(M("SaleBatch"),"Prefix",null,argsForPrefix);
    return argsForPrefix[1]!;
}
void End(object scope)=>Static("SaleBatch","Finalizer",scope);
void AdSale(int value)=>Static("AdvertisingLedger","RecordSale",value,"",Enum.Parse(M("ComplaintRoute"),"None"));
IList Receipts()=>(IList)Static("AdvertisingLedger","Read");
Put(ads,"");
var scope=Begin();
Check(scope!=null && ReferenceEquals(scope,Static("SaleBatch","Current",10)),"batch starts for mod discs");
AdSale(100); AdSale(200);
Check(Receipts().Count==2 && (int)Read(Receipts()[1]!,"Sold")==200,"partial batch immediately readable");
var fromElsewhere=Json(new[]{new{Id=NewId(),Due=12,Sold=999}});
Put(ads,fromElsewhere);
AdSale(300);
Check(Receipts().Count==2 && (int)Read(Receipts()[0]!,"Sold")==999,"changed ledger invalidates the short path");
Put(ads,"bad-json");AdSale(400);
Check(Get(ads)=="bad-json","batch refuses to replace damaged ledger");
End(scope!);
Check(Static("SaleBatch","Current",10)==null,"finalizer expires batch without deferred writes");

// Use prebuilt leases to bypass Unity RNG only. Exercise the shipped persistence path,
// including loading old leases, the physical ID index and partial batch durability.
var payloads=Enumerable.Range(0,16).Select(_=>new {
    Id=NewId(),TapeState=TapeState(),Sold=10,Term=3,Value=600,Risk=600,Roll=77,LockedDailyCharge=60
}).ToArray();
Put(rentals,Json(payloads));
var prepared=Leases();
var ids=payloads.Select(p=>(Guid)Read(Static("Tape","Read",p.TapeState),"Instance")).ToArray();
var commit=M("RentalLedger").GetMethod("CommitLease",flags)!;
void Commit(int i,object? batch)=>commit.Invoke(null,new object?[]{prepared[i],ids[i],null,batch});
Put(rentals,"");
scope=Begin();
Commit(0,scope);
Check((bool)Apply(M("SaleBatch"),"CanAppendRental",scope,rentals,ids[1])! &&
    !(bool)Apply(M("SaleBatch"),"CanAppendRental",scope,rentals,ids[0])!,"reservation index distinguishes original disc and copy");
Commit(1,scope);
Commit(0,scope);
Check(Leases().Count==2,"partial rental batch visible immediately and duplicate rejected");
Put(rentals,Json(new[]{Lease(0,false)}));
Commit(2,scope);
Check(Leases().Count==2 && (bool)Read(Leases()[0]!,"Placed"),"replacement invalidates rental cache and retains outstanding return");
var nativeScope=Static("NativeSaveCompatibility","BeginNativeSave",store);
Check(Static("SaleBatch","Current",10)==null && Leases().Count==2,"native save invalidates active batch with all completed rows available");
Static("NativeSaveCompatibility","Finalizer",store,nativeScope);
End(scope);
scope=Begin();
Set(store,"currentClientInstance",null);
Check(Static("SaleBatch","Current",10)==null,"customer change invalidates batch");
Set(store,"currentClientInstance",visit);
End(scope);

string history=Json(Enumerable.Range(0,50).Select(_=>Lease(60,false)));
long Measure(bool batch)
{
    long start=GC.GetAllocatedBytesForCurrentThread();
    for(int iter=0;iter<5;iter++)
    {
        Put(rentals,history);
        object? checkout=batch?Begin():null;
        try { for(int i=0;i<payloads.Length;i++) Commit(i,checkout); }
        finally { if(checkout!=null) End(checkout); }
    }
    return (GC.GetAllocatedBytesForCurrentThread()-start)/5;
}
Measure(false);Measure(true);
long plain=Measure(false);
string canonical=Get(rentals);
long grouped=Measure(true);
Check(Get(rentals)==canonical && Leases().Count==66,"16 rentals on 50 existing rows: batch matches normal serialization byte for byte");
Console.WriteLine("Rental allocation per 16 sales on 50 rows: standalone="+plain+" bytes, batch="+grouped+" bytes");
// Verify the actual game pool, native reputation function and native identity tracker.
var bmPool=N("StoreClientList").GetField("blackMarketPool",flags)!.GetValue(null)!;
var poolEntries=(IList)N("RandomClientPool").GetField("entries",flags)!.GetValue(bmPool)!;
var clientList=(IDictionary)N("StoreClientListDict").GetField("storeClientDict",flags)!.GetValue(null)!;
var nativeEntries=poolEntries.Cast<object>().ToArray();
object FieldOf(object value,string field)=>value.GetType().GetField(field,flags)!.GetValue(value)!;
int[] Weights(object entry)=>(int[])FieldOf(entry,"tierWeights");
var merchant=nativeEntries.Single(e=>((Delegate)FieldOf(e,"create")).Method.Name=="CreateShadyMerchant");
var dealerId=(string)M("BraindanceBuyers").GetField("DealerId",flags)!.GetRawConstantValue()!;
var originalUpper=clientList["upperLevelHedonist"];
var originalMerchant=clientList["shadyMerchant"];
Check(ReferenceEquals(bmPool,Apply(N("StoreClientList"),"GetRandomClientPool",null,"FACTION_BLACK_MARKET")) &&
    Weights(merchant).SequenceEqual(new[]{50,50,50}),"native black pool and shady merchant weights verified");
Enable("BraindanceBuyers");
void RegisterDealer()=>Static("BraindanceBuyers","RegisterDealer");
void RemoveDealer()=>Static("BraindanceBuyers","RemoveDealer");
RegisterDealer();RegisterDealer();RegisterDealer();
var bmDealer=poolEntries.Cast<object>().Single(e=>ReferenceEquals(FieldOf(e,"create"),clientList[dealerId]));
Check(poolEntries.Count==nativeEntries.Length+1 && Weights(bmDealer).SequenceEqual(Weights(merchant)) &&
    ((Delegate)FieldOf(bmDealer,"create")).Method.Name=="CreateDealer" &&
    nativeEntries.SequenceEqual(poolEntries.Cast<object>().Take(nativeEntries.Length)) &&
    ReferenceEquals(originalUpper,clientList["upperLevelHedonist"]) && ReferenceEquals(originalMerchant,clientList["shadyMerchant"]),
    "three registrations add exactly one dealer without replacing original entries or visitor factories");

// New organic stock uses the actual native general pool without touching existing factories.
{
    const string supply = "NaturalBraindanceSupply";
    var nativePool = N("StoreClientList").GetField("generalPool",flags)!.GetValue(null)!;
    var entries = (IList)N("RandomClientPool").GetField("entries",flags)!.GetValue(nativePool)!;
    var directory = (IDictionary)N("StoreClientListDict").GetField("storeClientDict",flags)!.GetValue(null)!;
    var original = entries.Cast<object>().ToArray();
    var id = (string)M(supply).GetField("SellerId",flags)!.GetRawConstantValue()!;
    var factory = (Delegate)M(supply).GetField("Factory",flags)!.GetValue(null)!;
    void Register()=>Static(supply,"Register");
    Enable(supply);
    Register(); Register(); Register();
    var added = entries.Cast<object>().Single(e=>ReferenceEquals(FieldOf(e,"create"),factory));
    var cheapId=(string)M(supply).GetField("CheapSellerId",flags)!.GetRawConstantValue()!;
    var cheapFactory=(Delegate)M(supply).GetField("CheapFactory",flags)!.GetValue(null)!;
    var cheapEntry=entries.Cast<object>().Single(e=>ReferenceEquals(FieldOf(e,"create"),cheapFactory));
    Check(ReferenceEquals(directory[cheapId],cheapFactory) && Weights(cheapEntry).SequenceEqual(new[]{70,70,70}),"cheap supplier registers exactly once in native general pool");
    Check(entries.Count==original.Length+2 && original.SequenceEqual(entries.Cast<object>().Take(original.Length)) &&
        ReferenceEquals(directory[id],factory) && Weights(added).SequenceEqual(new[]{80,100,120}),
        "organic seller registers once with native lower-sector 80/100/120 weights");
    Check((int)Static(supply,"OfferChance",false)==30 && (int)Static(supply,"OfferChance",true)==15,
        "scavenger and thief disc-offer percentages are independent of their other stock");
    Static(supply,"Disable");
    Check(!directory.Contains(id) && entries.Cast<object>().SequenceEqual(original),
        "disable removes only the organic seller's factory and weight");
    var foreign = (Delegate)FieldOf(original[0],"create");
    directory.Add(id, foreign);
    Enable(supply); Register();
    Check(ReferenceEquals(directory[id],foreign) && entries.Count==original.Length+1 && entries.Cast<object>().Take(original.Length).SequenceEqual(original),
        "foreign identifier ownership prevents duplicate pool registration");
    Static(supply,"Disable"); directory.Remove(id);

    var visitor = Activator.CreateInstance(N("StoreClient"))!;
    Set(visitor,"identifier",id); Set(visitor,"sourceModId",bd);
    var other = Activator.CreateInstance(N("StoreClient"))!;
    Set(other,"identifier","scavGeneral");
    foreach(var part in new[]{"SkipSavedCooldown","SkipSavedVisitCount"}) {
        var patch=M(supply).GetNestedType(part,BindingFlags.NonPublic)!;
        Check(!(bool)Apply(patch,"Prefix",null,visitor)! && (bool)Apply(patch,"Prefix",null,other)!,
            part+" excludes only the mod's organic seller");
    }
    bool TryStock(object who,bool stolen,int roll,Func<bool,bool> place)=>(bool)Static(supply,"TryAddOn",who,stolen,(Func<int,int>)(_=>roll),place);
    var placements=new List<bool>();
    bool Place(bool stolen) { placements.Add(stolen); return true; }
    object Guest()=>Activator.CreateInstance(N("StoreClient"))!;
    var scav=Guest(); var thief=Guest(); var miss=Guest(); var full=Guest();
    Check(TryStock(scav,false,29,Place) && TryStock(thief,true,14,Place) &&
        !TryStock(scav,false,0,Place) && !TryStock(thief,true,0,Place) &&
        placements.SequenceEqual(new[]{false,true}),"live visits stock one tape only and preserve theft flag");
    Check(!TryStock(miss,false,30,Place) && !TryStock(miss,false,0,Place) &&
        !TryStock(Guest(),true,15,Place) && !TryStock(full,false,0,_=>false) && !TryStock(full,false,0,Place),
        "unsuccessful rolls and full counters do not reroll within a visit");
    Enable(supply);
    var unique=M(supply).GetNestedType("UniqueFiller",BindingFlags.NonPublic)!;
    bool Allowed(object client,bool prior=true) {
        object?[] args={client,prior};
        unique.GetMethod("Postfix",flags)!.Invoke(null,args);
        return (bool)args[1]!;
    }
    var q = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreClient")))!;
    var manager2=Un(N("StoreClientManager"));
    Set(manager2,"clientStack",q);
    Set(store,"storeClientManager",manager2);
    Check(Allowed(visitor) && !Allowed(visitor,false),"native validity is preserved in empty queue");
    var cheapGuest=Guest(); Set(cheapGuest,"identifier",cheapId); Set(cheapGuest,"sourceModId",bd);
    Set(station,"dayCounter",4); Check(!Allowed(cheapGuest),"cheap supplier unavailable before day five");
    Set(station,"dayCounter",5); Check(Allowed(cheapGuest),"cheap supplier eligible on day five");
    q.Add(cheapGuest); Check(!Allowed(cheapGuest),"duplicate cheap supplier suppressed");
    q.Remove(cheapGuest); Set(station,"dayCounter",10);
    Set(cheapGuest,"cooldown",3); Set(cheapGuest,"cooldownStartsOnArrival",true);
    Set(manager2,"clientTracker",new Dictionary<string,int>());
    Set(manager2,"permanentClientTracker",new Dictionary<string,int>());
    Apply(N("StoreClientManager"),"TrackClient",manager2,cheapGuest);
    var cooldownQuery=N("StoreClientManager").GetMethod("IsClientOnCooldown",flags,null,new[]{N("StoreClient")},null)!;
    Check(!(bool)cooldownQuery.Invoke(manager2,new[]{cheapGuest})!,"queued cheap seller does not prematurely initiate cooldown");
    Apply(N("StoreClientManager"),"TrackClientVisit",manager2,cheapGuest);
    Check(((Dictionary<string,int>)FieldOf(manager2,"clientTracker"))[cheapId]==3 &&
        (bool)cooldownQuery.Invoke(manager2,new[]{cheapGuest})!,"native arrival records three-day cheap seller cooldown");
    q.Add(visitor);
    Check(!Allowed(visitor) && Allowed(other),"native queue rejects a duplicate organic seller only");
    Set(store,"storeClientManager",null);
    Static(supply,"Disable");

    object themes = Static("ConfirmedThemeCatalog","Ordinary");
    var organicRandom=new Random(1222);
    var all=new HashSet<string>();
    var extras=new HashSet<string>();
    for(int batch=0;batch<1000;batch++){
        var used = new HashSet<string>();
        for(int i=0;i<2;i++){
            Guid guid=Guid.NewGuid();
            object? tape = Static(supply,"Sample",themes,used,guid,2,100,350,(Func<int,int>)organicRandom.Next);
            if(tape==null)throw new Exception("Unable to roll an in-range ordinary disc");
            var content=Read(tape,"Content");
            var primary=(string)Read(content,"PrimaryTheme");
            var tapeValue=(int)Static("TapeMarketRules","Baseline",tape);
            var extra=(IReadOnlyList<string>)Read(content,"ExtraContent");
            if (!used.Add(primary) || (Guid)Read(tape,"Instance")!=guid || extra.Count==0 ||
                tapeValue<100 || tapeValue>350 || (bool)Read(content,"IsRental") || Read(content,"Release")!=null ||
                !(bool)Static("BuybackRules","IsOrdinaryFinished",tape))
                throw new Exception("Organic tape violated theme, value, identity, trait, legality, rental, or cinema rules");
            all.Add(primary); extras.UnionWith(extra);
        }
    }
    Check(all.Count>5 && extras.Count>5,"1,000 seeded pairs are distinct, legal non-cinema tapes within 100–350, with varied random themes and traits");
    var cheapOrigin=Enum.Parse(M("FinishedSupplier"),"Cheap");
    foreach(var (day,lo,hi) in new[]{(5,100,250),(15,100,500),(40,150,800)})
    {
        bool valid=true;
        for(int run=0;run<300;run++)
        {
            var used=new HashSet<string>();
            for(int i=0;i<3;i++)
            {
                var t=Static(supply,"SampleFor",themes,used,Guid.NewGuid(),2,lo,hi,(Func<int,int>)organicRandom.Next,cheapOrigin,day);
                if(t==null){valid=false;break;}
                var content=Read(t,"Content");
                int value=(int)Static("TapeMarketRules","Baseline",t);
                var faults=(IReadOnlyList<string>)Read(content,"Faults");
                valid &= value>=lo && value<=hi && faults.Count>=1 && faults.Count<=3 &&
                    faults.Distinct().Count()==faults.Count && used.Add((string)Read(content,"PrimaryTheme")) &&
                    (bool)Static("BuybackRules","IsOrdinaryFinished",t);
            }
        }
        Check(valid,$"300 three-disc cheap supplier batches meet day {day} range {lo}–{hi} with unique faults and themes");
    }
    Check(Static(supply,"Sample",themes,new HashSet<string>(),Guid.NewGuid(),2,350,100,(Func<int,int>)organicRandom.Next)==null,
        "invalid custom value range fails closed");
}
var rep=Un(N("StoreReputation"));Set(rep,"factionId","FACTION_BLACK_MARKET");
var reputationList=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreReputation")))!;
reputationList.Add(rep);Set(store,"storeReputations",reputationList);
var roll=(Func<int>)FieldOf(bmPool,"getChance");
Check(new[]{(-1,4),(0,7),(24,7),(25,14),(49,14),(50,17)}.All(t=>{
    Set(rep,"amount",(double)t.Item1);return roll()==t.Item2;
}),"native black market slot chances at reputation boundaries: 4, 7, 14 and 17 percent");
var manager=Un(N("StoreClientManager"));
var tracker=new Dictionary<string,int>();
Set(manager,"clientTracker",tracker);Set(store,"storeClientManager",manager);
var guest=Activator.CreateInstance(N("StoreClient"))!;Set(guest,"identifier",dealerId);
Apply(N("StoreClientManager"),"TrackClient",manager,guest);
Check(tracker[dealerId]==1 && !tracker.ContainsKey("shadyMerchant"),"dealer consumes only its own native cooldown");
Apply(N("StoreClientManager"),"UpdateTracker",manager);
Check(tracker[dealerId]==0,"dealer cooldown resets during the next native customer generation");
// Run the game's ClientGenCheck, then inject a repeat from the later opening phases.
{
    const string blackId="braindance_expansion.black_buyer", supplierId="braindance_expansion_ordinary_supplier";
    const string cutId="braindance_expansion.rough_cut_client";
    object Visitor(string id,string face,string source=bd) {
        var c=Activator.CreateInstance(N("StoreClient"))!;
        Set(c,"identifier",id);Set(c,"spriteName",face);
        Apply(N("ModHelper"),"SetClientSource",null,c,source);
        return c;
    }
    var queue=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreClient")))!;
    Set(manager,"clientStack",queue);
    var prevState=FieldOf(store,"storeState");
    Set(store,"storeState",Enum.Parse(prevState.GetType(),"OPEN"));
    var shady=Visitor("shadyMerchant","shadyMerchant","");
    var buyer=Visitor(blackId,"maleBM3");
    var dealer=Visitor(dealerId,"femaleBM1");
    queue.Add(shady);queue.Add(buyer);queue.Add(dealer);
    Apply(N("StoreClientManager"),"ClientGenCheck",manager);
    Check(queue.Cast<object>().SequenceEqual(new[]{shady,buyer,dealer}),
        "native generation keeps the original merchant and both different black-disc roles");
    queue.Add(Visitor(blackId,"maleBM4"));queue.Add(dealer);
    var cut=Visitor(cutId,"maleLower4");var offer=Visitor(supplierId,"maleLower3");
    queue.Add(cut);queue.Add(offer);queue.Add(Visitor(cutId,"maleLower5"));queue.Add(offer);
    var other=Visitor(blackId,"femaleBM4","other_mod");
    var promised=Visitor("braindance_expansion.sign_recording_delivery","maleLower7");
    queue.Add(other);queue.Add(promised);
    foreach(var kind in new[]{"rental_return","rental_complaint","ad_complaint"})
        for(int i=0;i<2;i++) queue.Add(Visitor(bd+"."+kind,"maleScav2"));
    var contracts=queue.Cast<object>().TakeLast(6).ToArray();
    void Opening()=>Static("OpeningVisitors","Check");
    Opening();Opening();
    Check(queue.Cast<object>().SequenceEqual(new[]{shady,buyer,dealer,cut,other,promised}.Concat(contracts)),
        "one shared sign slot survives repeated checks; foreign visitors and independent obligations remain");
    Check(tracker.Count==1 && tracker[dealerId]==0,"checking the live queue never changes cooldowns");
    Set(visit,"storeClient",buyer);Set(store,"isClientArrived",true);
    Opening();
    Check(!queue.Contains(buyer) && queue.Contains(other) && queue.Contains(shady) && queue.Contains(dealer),
        "an already served mod buyer cannot also wait in line, without blocking the vanilla merchant");
    Set(visit,"storeClient",seller);Set(store,"isClientArrived",false);
    queue.Clear();
    Set(offer,"spriteName","maleLower7");
    queue.Add(offer);queue.Add(promised);queue.Add(shady);queue.Add(buyer);
    var draws=new List<string>();
    void Faces(string candidate)=>Static("OpeningVisitors","Resolve",queue,null,
        (Func<string,string>)(id=>{draws.Add(id);return candidate;}));
    Faces("default");Faces("shadyMerchant");
    Check((string)FieldOf(offer,"spriteName")=="maleLower7","unavailable or occupied replacements preserve the initial face");
    Faces("femaleLower2");Faces("maleLower5");
    Check(draws.SequenceEqual(Enumerable.Repeat(supplierId,3)) && (string)FieldOf(offer,"spriteName")=="femaleLower2" &&
        (string)FieldOf(promised,"spriteName")=="maleLower7" && (string)FieldOf(shady,"spriteName")=="shadyMerchant" &&
        queue.Count==4,"only colliding random visitors redraw, preserving saved delivery portraits and native clients");
    queue.Clear();queue.Add(Visitor(blackId,"maleBM3"));Opening();
    Check(queue.Count==1,"a new opening can invite the same buyer again");
    queue.Clear();Set(store,"storeState",prevState);
}
RemoveDealer();RemoveDealer();
Check(nativeEntries.SequenceEqual(poolEntries.Cast<object>()) && !clientList.Contains(dealerId),
    "disabling restores the original native pool exactly");
clientList[dealerId]=originalMerchant;
RegisterDealer();RemoveDealer();
Check(ReferenceEquals(clientList[dealerId],originalMerchant) && nativeEntries.SequenceEqual(poolEntries.Cast<object>()),
    "a foreign dealer ID cannot be overwritten or registered into our pool");

// Exercise the scenario callback with the native inventory and serialized oldKitFlags.
{
    // Replay a day-one shop without checking a player save into Git.
    // An optional third argument accepts a read-only matching legacy save.
    var rawState=args.Length>2 ? File.ReadAllText(args[2]) : Json(new Dictionary<string,object>{
        ["startScenarioId"]="braindance_expansion.braindance_shop",
        [bd+":braindance_shop_kit_v1"]="255",["playerCash"]=100,["dayCounter"]=1
    });
    string Value(string key)=>System.Text.RegularExpressions.Regex.Match(rawState,
        "\""+System.Text.RegularExpressions.Regex.Escape(key)+"\"\\s*:\\s*\"?([^\"},]+)").Groups[1].Value;
    string scenario=Value("startScenarioId");
    const string kit="braindance_shop_kit_v1", given="editor_service_starter_delivered";
    var oldKitFlags=Value(bd+":"+kit);
    int credits=int.Parse(Value("playerCash"));
    Check(scenario=="braindance_expansion.braindance_shop" && oldKitFlags=="255" && Value(bd+":"+given)=="" &&
        !rawState.Contains("braindance_expansion_editor_handbook"),"legacy fixture is a shop that has no handbook or delivery flag");
    Put(kit,oldKitFlags); Put(given,"0");
    Set(store,"startScenarioId",scenario);Set(store,"playerCash",credits);
    Set(station,"dayCounter",int.Parse(Value("dayCounter")));
    // Non-scene fixture has no Unity instance. Model a non-destroyed Unity object
    // for the null checks only. No Unity native calls or scene operations occur here.
    var unityObject=N("EmporiumEntry").BaseType!.BaseType!.BaseType!.BaseType!;
    if(unityObject.FullName!="UnityEngine.Object") throw new Exception(unityObject.FullName);
    unityObject.GetField("m_CachedPtr",flags)!.SetValue(shop,(IntPtr)1);
    var inventory=Grid();
    Set(shop,"<invElement>k__BackingField",inventory);
    var ownedBook=Item("braindance_expansion_editor_handbook",true);
    Set(ownedBook,"parentInventory",inventory); Bag(inventory).Add(ownedBook);
    Set(store,"startScenarioId","default");
    Static("BraindanceSpecialization","Resume");
    Check(Get(given)=="0","unrelated scenarios do not claim the book through a stale kit key");
    Set(store,"startScenarioId",scenario);
    Static("BraindanceSpecialization","Resume");
    Check(Get(given)=="4" && Get(kit)==oldKitFlags && Cash()==credits && Bag(inventory).Count==1,"native shop callback recognizes an owned manual and writes only its bit");
    Bag(inventory).Clear(); Static("BraindanceSpecialization","Resume");
    Static("BraindanceSpecialization","RetryShopHandbook");
    Check(Get(given)=="4" && Cash()==credits && Bag(inventory).Count==0,"real load and retry callbacks respect a redeemed book after removal");
}

// Exercise the shipped purchase/sale Harmony callbacks for a later cohort, not just codec methods.
{
    const string batchTracker="BetterFeelBatchTracking", batchKey="betterfeel_first_batch_v1";
    var prior=Get(batchKey); var cash=Cash();
    var oldClient=N("PlayerStore").GetField("currentClientInstance",flags)!.GetValue(store);
    var oldDay=(int)N("StoreStation").GetField("dayCounter",flags)!.GetValue(station)!;
    var batchType=M("BetterFeelFirstBatch");
    object Ledger(){object?[] a={null};if(!(bool)Static(batchTracker,"TryRead",a))throw new Exception("ledger read failed");return a[0]!;}
    bool Unsold(Guid id)=>(bool)Apply(batchType,"HasUnsoldTape",Ledger(),id)!;
    try
    {
        Enable(batchTracker); Put(batchKey,""); Set(store,"currentClientInstance",visit);
        Guid older=Guid.Empty, newerA=Guid.Empty, newerB=Guid.Empty;
        object? laterA=null,laterB=null;
        for(int i=0;i<7;i++)
        {
            int day=10+i; Set(station,"dayCounter",day);
            var supplier=Un(N("StoreClient")); Set(visit,"storeClient",supplier);
            Static(batchTracker,"BeginSupplierVisit",supplier,store);
            var stock=new List<(object Item,Guid Id)>();
            for(int j=0;j<(i==6?2:1);j++)
            {
                var id=Guid.NewGuid();
                // Create distinct physical originals through the existing native tape fixture.
                var tape=Apply(M("PrimaryDefinition"),"CreateLegalFinished",Static("ConfirmedThemeCatalog","Find","vacation"),id,Guid.NewGuid(),2,150,null,false)!;
                var disc=InCase(tape,150,false);
                Static(batchTracker,"MarkStock",supplier,disc,id);
                object?[] buy={store,disc,null};Static(batchTracker+"+NativeCashBuy","Prefix",buy);
                Check(buy[2]!=null,"supplier purchase hook tracks paid cohort "+(i+1));
                Static(batchTracker+"+CaptureNativeQuote","Prefix",store,disc,135);
                Set(store,"playerCash",Cash()-135);Tag(disc,"IS_OWNED_TAG",true);
                Static(batchTracker+"+NativeCashBuy","Postfix",store,buy[2]);Static(batchTracker+"+NativeCashBuy","Finalizer",buy[2]);
                Check(Unsold(id),"purchase hook records paid original");stock.Add((disc,id));
            }
            // Delegate is the precise callback registered by BeginSupplierVisit.
            var dismiss=N("StoreClient").GetField("OnDismiss",flags)!.GetValue(supplier) as Delegate;
            if(dismiss==null)throw new Exception("supplier dismissal callback missing");dismiss.DynamicInvoke();
            if(i==0)older=stock[0].Id;
            if(i==6){(laterA,newerA)=stock[0];(laterB,newerB)=stock[1];}
        }
        Check(Unsold(older)&&Unsold(newerA)&&Unsold(newerB),"all independent supplier visits survive persistent ledger reads");
        Set(station,"dayCounter",20);Set(visit,"storeClient",seller);
        void Sell(object disc,int paid){object?[] sale={store,disc,null};Static(batchTracker+"+NativeCashSell","Prefix",sale);
            Check(sale[2]!=null,"later paid original recognized in native sale prefix");
            Static(batchTracker+"+CountThePaidSale","Postfix",disc,seller,paid);Static(batchTracker+"+NativeCashSell","Finalizer",sale[2]);}
        Sell(laterA!,0);Check(Unsold(newerA),"zero payment does not mark later cohort sold");
        Sell(laterA!,150);Check(!Unsold(newerA)&&Unsold(newerB)&&(int)Read(Ledger(),"IntroDue")==0,"one sale from later two-disc cohort is insufficient");
        Sell(laterB!,150);Check((int)Read(Ledger(),"IntroDue")==21 && !(bool)Apply(batchType,"MayQueueIntro",Ledger(),20)! && (bool)Apply(batchType,"MayQueueIntro",Ledger(),21)!,"native sale callbacks unlock following day despite unsold earlier cohorts");
    }
    finally{Put(batchKey,prior);Set(store,"playerCash",cash);Set(station,"dayCounter",oldDay);Set(store,"currentClientInstance",oldClient);Set(visit,"storeClient",seller);}
}

// The two cash-only channels use the same physical ID. No sale is inferred from
// an item disappearing, a zero-price transfer, or a later withdrawal of machine cash.
{
    Set(store,"currentClientInstance",visit);Set(visit,"storeClient",seller);Set(station,"dayCounter",10);
    Set(seller,"useClientBudget",true);Set(seller,"clientBudget",0);
    Enable("VendingSales");Enable("BetterFeelBatchTracking");Enable("AdvertisingLedger");
    const string batchKey="betterfeel_first_batch_v1";
    var adTape=Static("Tape","Edit",sample,Enum.Parse(M("EditKind"),"ExplicitAdvertising"),Guid.NewGuid());
    var original=InCase(adTape,250);
    var rentalItem=InCase(Static("Tape","Read",TapeState()),60);
    var otherRental=Static("Tape","Edit",blackDisc,Enum.Parse(M("EditKind"),"Rental"),Guid.NewGuid());
    var thirdParty=InCase(Apply(M("Tape"),"AsThirdPartyRental",otherRental)!,60);
    var copyItem=InCase(ordinaryCopy,250);
    var orderId=Guid.NewGuid();
    var batchType=M("BetterFeelFirstBatch");
    var stockState=batchType.GetProperty("Empty",flags)!.GetValue(null)!;
    stockState=Apply(batchType,"AddPaidTape",stockState,orderId,Read(adTape,"Instance"),8,225)!;
    stockState=Apply(batchType,"CloseSupplyVisit",stockState,orderId)!;
    var unsold=(string)Apply(batchType,"Encode",stockState)!;
    Put(batchKey,unsold);Put(ads,"");
    bool Allow(object item,bool nativeResult=true) {
        object?[] sale={store,item,nativeResult};
        Static("SaleBatch+PaidDisc","Postfix",sale);
        return (bool)sale[2]!;
    }
    Check(Allow(rentalItem),"no counter restriction outside native batch checkout");
    var checkout=Begin();
    Check(!Allow(rentalItem) && !Allow(original),"exhausted budget keeps both a player lease and an unsold first-batch disc");
    Check(Allow(copyItem) && Allow(thirdParty) && Allow(Item("other")) && !Allow(copyItem,false),
        "untracked, third-party and native ineligible items keep their original eligibility");
    Set(seller,"clientBudget",1);
    Set(rentalItem,"unitBaseValue",60L);Set(rentalItem,"itemTypes",new List<string>());
    Set(rentalItem,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
    Check(Allow(rentalItem),"the native positive partial payment path is preserved");
    End(checkout);
    Check(Get(batchKey)==unsold && Receipts().Count==0,"skipping an unpaid line does not create a sale");

    var machine=Item("vending");Tag(machine,"VENDING_CASH",50);
    var stock=Grid();
    Func<object,object,bool> rules=(it,_)=>!ReferenceEquals(it,copyItem);
    rules+=(_,_)=>false;
    Set(stock,"mayInventoryAddItemFunc",rules);
    Static("VendingSales","BindStock",stock);
    bool Admit(object it)=>(bool)((Delegate)Read(stock,"mayInventoryAddItemFunc")).DynamicInvoke(it,stock)!;
    Check(Admit(original) && !Admit(copyItem) && Admit(thirdParty) && !Admit(rentalItem),
        "vending admission composes with the existing predicate and only blocks player leases");
    foreach(var it in new[]{original,rentalItem,thirdParty}) Move(it,showcase,stock);
    object?[] selection={Bag(stock)};
    Static("VendingSales+Candidates","Prefix",selection);
    Check(Admit(rentalItem) && Bag(stock).Count==3 && ((IList)selection[0]!).Cast<object>().SequenceEqual(new[]{original,thirdParty}),
        "legacy stocked rental stays accessible but is excluded before native vending selection");
    object? StartNight() {
        object?[] night={machine,stock,null};
        Static("VendingSales+Settlement","Prefix",night);
        return night[2];
    }
    void FinishNight(object? previous)=>Static("VendingSales+Settlement","Finalizer",previous);
    void Credit(int value)=>Static("VendingSales+Credited","Prefix",value);
    var oldNight=StartNight();
    Static("VendingSales+Price","Prefix",original,275);
    Credit(275);
    Check(Get(batchKey)==unsold && Receipts().Count==0,"sale selection before machine payment posts no revenue");
    var parentNight=StartNight();
    Tag(machine,"VENDING_CASH",325);Credit(275);
    FinishNight(parentNight);Credit(250);
    Check(Get(batchKey)==unsold && Receipts().Count==0,"nested vending callbacks and mismatched credits cannot settle another sale");
    Credit(275);Credit(275);FinishNight(oldNight);
    Tag(machine,"VENDING_CASH",0);Credit(275);
    object?[] readBatch={null};
    Check((bool)Static("BetterFeelBatchTracking","TryRead",readBatch) && (int)Read(readBatch[0]!,"IntroDue")==11,
        "vending records the actual original disc and unlocks the next-day introduction");
    Check(Receipts().Count==1 && (int)Read(Receipts()[0]!,"Sold")==275,
        "advertising uses the actual vending bonus once across callbacks and withdrawal");
    Put(batchKey,"invalid");
    oldNight=StartNight();
    Static("VendingSales+Price","Prefix",thirdParty,60);Tag(machine,"VENDING_CASH",60);Credit(60);
    FinishNight(oldNight);
    Check(Get(batchKey)=="invalid" && Receipts().Count==1,"invalid old batch data is never overwritten");
    Static("VendingSales","Disable");
    Move(rentalItem,stock,showcase);
    Check(Admit(rentalItem) && !Admit(copyItem),"disabled vending hook respects the native predicate");
}

// The gift is committed on the outer counter, so only this session's exact
// still-unclaimed core may reopen the delivery if both permanent grids reject it.
void CheckMiaDelivery()
{
    const string story="SurplusValueStory", key="surplus_value_v1";
    var ptr=N("EmporiumEntry").BaseType!.BaseType!.BaseType!.BaseType!.GetField("m_CachedPtr",flags)!;
    var ui=N("UISettings").GetField("current",flags)!;
    var overlay=N("OverlayHandler").GetField("current",flags)!;
    var oldOverlay=overlay.GetValue(null);
    var oldUi=ui.GetValue(null);
    var oldPtr=ptr.GetValue(shop);
    var oldState=Get(key);
    var oldBag=Read(shop,"invElement");
    var id=Guid.NewGuid();
    string done=Json(new { Scene=0, Gift=id, Arrested=true });
    object Shape(byte fill)
    {
        var b=Activator.CreateInstance(N("GridShapeBuilder"),1,1)!;
        Apply(N("GridShapeBuilder"),"SetDataFill",b,fill);
        Apply(N("GridShapeBuilder"),"SetDataOutside",b,(byte)1);
        return Apply(N("GridShapeBuilder"),"Build",b)!;
    }
    object Counter(bool full=false)
    {
        var grid=Grid();
        Set(grid,"inventoryShape",Shape(full?(byte)1:(byte)0));
        return grid;
    }
    var outer=Counter();
    object Core(Guid giftId, bool legacy=false)
    {
        var core=Item("system_capped_neural_core");
        Tag(core,bd+(legacy?".first_hand_gift_v1":".surplus_value_gift_v1"),giftId.ToString("N"));
        Set(core,"shape",Shape(1));
        Set(core,"modifiedShape",Read(core,"shape"));
        Set(core,"parentInventory",outer);
        Bag(outer).Add(core);
        Static(story,"TrackCore",core);
        return core;
    }
    void Clear()=>Static(story,"BeforeCounterClear");
    try
    {
        ui.SetValue(null,Un(N("UISettings")));
        overlay.SetValue(null,Un(N("OverlayHandler")));
        Enable(story);
        ptr.SetValue(shop,(IntPtr)1);
        Set(shop,"<frontInvinvElement>k__BackingField",outer);
        Put(key,done);
        Clear();
        Check(Get(key)==done,"an old terminal Mia save alone never reissues her gift");
        foreach(int capacity in new[]{2,1,0})
        {
            var inner=Counter(capacity<2);
            var bag=Counter(capacity<1);
            Set(shop,"<backInvinvElement>k__BackingField",inner);
            Set(shop,"<invElement>k__BackingField",bag);
            var gift=Core(id,capacity==1);
            var listener=(Delegate)Read(gift,"onSlotAddItemFunc");
            listener.DynamicInvoke(gift,outer,null);
            Check(Read(gift,"onSlotAddItemFunc")!=null,"moving Mia's gift on the outer counter keeps protection");
            Clear();
            Check(Read(gift,"onSlotAddItemFunc")==null,"clearing the counter releases Mia's listener");
            if (capacity!=0)
            {
                Check(Get(key)==done && ReferenceEquals(Read(gift,"parentInventory"),capacity==2 ? inner : bag),
                    "unclaimed core moves into "+(capacity==2 ? "inner counter" : "bag when counter is full"));
                continue;
            }
            var pending=Get(key);
            Clear();
            Static(story,"Reset");
            var state=Static(story,"Read");
            Check((int)Read(state,"Scene")==32 && (int)Read(state,"Due")==11 &&
                (Guid)Read(state,"Gift")==id && (bool)Read(state,"Arrested") && Get(key)==pending,
                "full shop restores a single delivery with the same ID after repeated clears and reload");
        }
        Put(key,done);
        // Native Expel detaches the item before the overlay notification.
        // An interrupted callback at that point must not consume the gift.
        Set(shop,"<backInvinvElement>k__BackingField",Counter());
        overlay.SetValue(null,null);
        var interrupted=Core(id);
        Clear();
        Check(Read(interrupted,"parentInventory")==null && (int)Read(Static(story,"Read"),"Scene")==32,
            "interrupted transfer after detach remains eligible for one retry");
        Put(key,done);
        var taken=Core(id);
        var stored=Read(shop,"backInvinvElement");
        Set(taken,"parentInventory",held);
        ((Delegate)Read(taken,"onSlotAddItemFunc")).DynamicInvoke(taken,held,null);
        Check(Read(taken,"onSlotAddItemFunc")!=null,"temporary storage does not count as a permanent pickup");
        Set(taken,"parentInventory",stored);
        ((Delegate)Read(taken,"onSlotAddItemFunc")).DynamicInvoke(taken,stored,null);
        Check(Read(taken,"onSlotAddItemFunc")==null,"inner-counter pickup removes the protection callback");
        Set(taken,"parentInventory",outer);
        Clear();
        Check(Get(key)==done,"returning an already collected core cannot trigger another visit");
        Core(Guid.NewGuid());
        Clear();
        Check(Get(key)==done,"a different gift ID cannot reopen completed progress");
        var sold=Core(id);
        Tag(sold,"IS_OWNED_TAG",false);
        Clear();
        Check(Get(key)==done,"a sold core is never reissued");
        var previous=Core(id);
        Static(story,"Reset");
        Clear();
        Check(Get(key)==done && Read(previous,"onSlotAddItemFunc")==null,
            "loading another run forgets the previous gift and removes its listener");
    }
    finally
    {
        Static(story,"Reset");
        M(story).GetField("enabled",flags)!.SetValue(null,false);
        Set(shop,"<frontInvinvElement>k__BackingField",front);
        Set(shop,"<backInvinvElement>k__BackingField",back);
        Set(shop,"<invElement>k__BackingField",oldBag);
        ui.SetValue(null,oldUi);
        overlay.SetValue(null,oldOverlay);
        ptr.SetValue(shop,oldPtr);
        Put(key,oldState);
    }
}
CheckMiaDelivery();

// The native bell and dismiss button consume tryInterceptDismiss before removing
// the visitor. Invoke the same callback without starting Unity's departure animation.
void CheckMiaAppraisal()
{
    const string appraisal="SurplusValueAppraisal", story="SurplusValueStory";
    var client=N("StoreClient");
    var mia=Un(client);
    var oldVisitor=N("StoreClientInstance").GetField("storeClient",flags)!.GetValue(visit);
    var hook=client.GetField("tryInterceptDismiss",flags)!;
    var enabled=M(story).GetField("enabled",flags)!;
    var before=enabled.GetValue(null);
    var preview=Item("hand",false);
    var inspect=N("InspectionUIManager");
    var instance=inspect.GetField("<Instance>k__BackingField",flags)!;
    var oldUI=instance.GetValue(null);
    var ui=Un(inspect);
    var active=M(appraisal).GetField("active",flags)!;
    var state=Activator.CreateInstance(M("SurplusValueState"))!;
    Set(state,"Scene",6); Set(state,"Due",80);
    int calls=0;
    Action finish=()=>{
        calls++;
        Check((bool)Apply(state.GetType(),"Advance",state,6,80,false,false)!,"Mia skip advances the pending appointment");
    };
    object? Capture(object? item)
    {
        Set(ui,"currentInspectingItem",item);
        object?[] inputs={ui,null};
        Static(appraisal+"+ClosePatch","Prefix",inputs);
        return inputs[1];
    }
    bool Dismiss()
    {
        var action=(Func<bool>)hook.GetValue(mia)!;
        hook.SetValue(mia,null);
        return action();
    }
    try
    {
        Enable(story);
        Set(visit,"storeClient",mia);
        instance.SetValue(null,ui);
        var session=Activator.CreateInstance(M(appraisal+"+Session"),flags,null,new[]{mia,preview,finish},null)!;
        active.SetValue(null,session);
        Set(session,"WindowOpen",true);
        Set(preview,"parentInventory",front);
        var foreign=Item("hand",false);
        Check(Capture(foreign)==null && ReferenceEquals(Capture(preview),session) && ReferenceEquals(Capture(null),session),
            "closing Mia's inspector tolerates a cleared preview and ignores a different hand");
        Set(ui,"currentInspectingItem",null);
        Static(appraisal+"+ClosePatch","Postfix",ui,session);
        Check(ReferenceEquals(active.GetValue(null),session) && ReferenceEquals(Read(preview,"parentInventory"),front) && !(bool)session.GetType().GetField("WindowOpen",flags)!.GetValue(session)!, "ESC closes UI without removing the physical commission hand");
        Check((bool)Static(appraisal+"+InspectPatch","Prefix",preview)!, "same hand can be inspected again");
        object?[] activate={preview,false}; Static(appraisal+"+ActivateCommissionHand","Postfix",activate);
        object?[] remove={preview,true}; Static(appraisal+"+ProtectCommissionHand","Postfix",remove);
        Check((bool)activate[1]! && !(bool)remove[1]!, "exact unpaid commission hand is inspectable but not removable");
        bool Quote(object hand,int price)=>(bool)Static(appraisal+"+EstimatePatch","Prefix",hand,price);
        object? Amount()=>session.GetType().GetField("Amount",flags)!.GetValue(session);
        Check(Quote(foreign,123) && !Quote(preview,-1) && Amount()==null,"foreign estimates stay native and invalid prices do not become quotes");
        Check(!Quote(preview,160) && !Quote(preview,0) && (int)Amount()! ==160,
            "Mia's first valid estimate alone is kept without invoking native fee or XP handling");
        active.SetValue(null,null);
        Check(Capture(null)==null && Quote(preview,42),"after inspection, the estimate and close patches leave vanilla alone");
        Static(appraisal,"AllowSkip",mia,finish);
        Check((bool)Apply(N("PlayerStore"),"IsClientDimissable",store)! && calls==0,
            "closing the preview unlocks the native bell without completing the visit by itself");
        Set(visit,"storeClient",seller);
        Check(!Dismiss() && calls==0,"a stale bell callback cannot advance Mia's appointment");
        Set(visit,"storeClient",mia);
        Static(appraisal,"AllowSkip",mia,finish);
        Check(!Dismiss() && calls==1 && (int)Read(state,"Scene")==7 && (int)Read(state,"Due")==86,
            "the bell falls through to native dismissal and schedules Mia's new job six days later");
    }
    finally
    {
        active.SetValue(null,null);
        instance.SetValue(null,oldUI);
        Set(visit,"storeClient",oldVisitor);
        enabled.SetValue(null,before);
    }
}
CheckMiaAppraisal();

// Only the first disc in the arrest scene can override a catalog with no serious contraband.
void CheckNailsEvidence()
{
    var pool=(Array)Static("ConfirmedThemeCatalog","Black");
    var minor=Array.CreateInstance(M("PrimaryDefinition"),pool.Length);
    int Level(object t)=>(int)Read(t,"OriginalContrabandLevel");
    object First(int scene, Array choices, int i=0) =>
        Static("SurplusValueSeller","FirstTheme",scene,choices,(Func<int,int>)(n=>i%n));
    for(int i=0;i<minor.Length;i++)
    {
        var t=pool.GetValue(i)!;
        minor.SetValue(Activator.CreateInstance(M("PrimaryDefinition"),flags,null,new object[]{
            Read(t,"Id"),Read(t,"LabelZh"),true,1,Read(t,"FixedBase"),0,0,0 },null),i);
    }
    var available=pool.Cast<object>().Where(t=>Level(t)>=2).ToArray();
    Check(available.Length>0 && available.Select((t,i)=>ReferenceEquals(First(12,pool,i),t)).All(x=>x),
        "Nails uses unmodified serious catalog entries whenever available");
    var evidence=First(12,minor);
    var source=minor.GetValue(0)!;
    Check(Level(evidence)==2 && Level(source)==1 && Equals(Read(evidence,"Id"),Read(source,"Id")) &&
        Equals(Read(evidence,"FixedBase"),Read(source,"FixedBase")) &&
        new[]{8,21,23}.All(scene=>ReferenceEquals(First(scene,minor),source)),
        "all-minor config promotes only scene 12 evidence, preserving configured price and other stock");
    var tape=Apply(M("PrimaryDefinition"),"CreateFinished",evidence,Guid.NewGuid(),Guid.NewGuid(),3,
        Read(evidence,"FixedBase"),null,false)!;
    var loaded=Static("Tape","Read",Apply(M("Tape"),"Encode",tape));
    Check((int)Read(Read(loaded,"Content"),"EffectiveContrabandLevel")==2,
        "Nails' story-only level survives the original tape format");
    var disc=Item("braindance_master_tape",false);
    Set(disc,"itemTypes",new List<string>());
    Apply(N("ContrabandHelper"),"InitContrabandItem",null,disc,Read(Read(loaded,"Content"),"EffectiveContrabandLevel"));
    var counter=Grid();
    Set(shop,"<frontInvinvElement>k__BackingField",counter);
    Set(shop,"<backInvinvElement>k__BackingField",Grid());
    try
    {
        Bag(counter).Add(disc);
        Check((bool)Apply(N("StoreClient"),"IsSellingContraband",seller)!,
            "native alarm accepts the medium-level disc on the seller's table");
    }
    finally
    {
        Set(shop,"<frontInvinvElement>k__BackingField",front);
        Set(shop,"<backInvinvElement>k__BackingField",back);
    }
}
CheckNailsEvidence();

void CheckPerfumeBuyerPremium()
{
    var managerField=N("StoreStation").GetField("storeEventManager",flags)!;
    var oldManager=managerField.GetValue(station);
    managerField.SetValue(station,Activator.CreateInstance(N("StoreEventManager")));
    try
    {
        var disc=NewDisc(back,1000);
        Tag(disc,"IS_OWNED_TAG",true);
        var features=(IList)N("GameItem").GetField("itemFeatures",flags)!.GetValue(disc)!;
        object Feature(string id,string stage,int percent)
        {
            var f=Activator.CreateInstance(N("ItemFeature"),Enum.Parse(N("ItemFeature+FeatureType"),"TemporarySelling"))!;
            Set(f,"identifier",id);Set(f,"category",id);Set(f,"isFeatureMatch",true);
            Apply(N("ItemFeature"),"SetValueStage",f,Enum.Parse(N("ItemFeature+ValueStage"),stage));
            Apply(N("ItemFeature"),"SetPreExposedValueMod",f,percent,true);
            features.Add(f);
            return f;
        }
        var warned=(HashSet<string>)N("ModHelper").GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
        warned.Add("braindance_expansion:buyer_quote_tip");
        warned.Add("braindance_expansion:buyer_quote_offtheme");
        const string quote="braindance_expansion.buyer_quote";
        void ApplyQuote(int delta)=>Static("BraindanceBuyers","ApplyQuote",disc,delta);
        int Mod(object f)=>(int)Apply(N("ItemFeature"),"GetCurrentValueMod",f)!;
        object? Current()=>Apply(N("GameItem"),"FindItemFeatureByCategory",disc,quote);
        foreach(int delta in new[]{-10,15,30,15,30,0})
        {
            ApplyQuote(delta);
            Check(QuoteValue(disc)==1000+delta*10 &&
                (delta==0?Current()==null:Mod(Current()!)==delta),
                $"fixed demand pricing, repeated quote replaces old feature: {delta}%");
        }
        foreach(var (id,percent) in new[]{("neuroActivePerfumeSelling",15),("pheromonePerfumeSelling",25)})
        {
            var perfume=Feature(id,"Market",percent);
            foreach(int delta in new[]{15,30,-10})
            {
                ApplyQuote(delta);
                Check(Mod(Current()!)==delta && QuoteValue(disc)==
                    (int)Math.Round(1000*(1+percent/100d)*(1+delta/100d),MidpointRounding.ToEven),
                    $"perfume retains fixed {delta}% request modifier: {percent}");
            }
            features.Remove(perfume);
        }
        ApplyQuote(0);
        var other=NewDisc(back,2500);
        var third=NewDisc(back,2500);
        var nativeList=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
        nativeList.Add(other);
        var sum=N("NegociationUIManager").GetMethod("SumNegociatedValue",flags)!;
        Check((int)sum.Invoke(null,new object[]{nativeList})! ==2500,"native one-disc quote = 2500");
        nativeList.Add(third);
        Check((int)sum.Invoke(null,new object[]{nativeList})! ==5000,"native two-disc quote = 5000, no sale-side discount");
        Bag(back).Remove(other); Bag(back).Remove(third);
        Bag(back).Remove(disc);
    }
    finally{managerField.SetValue(station,oldManager);}
}
CheckPerfumeBuyerPremium();
void CheckAdMerchantPaidCustody()
{
    const string name="BetterFeelAdMerchant", key="betterfeel_first_batch_v1";
    var merchant=M(name);
    var visitType=merchant.GetNestedType("Visit",flags)!;
    var lineType=merchant.GetNestedType("StockLine",flags)!;
    var paymentType=merchant.GetNestedType("Payment",flags)!;
    var chip=M("BetterFeelChips");
    var ptr=N("EmporiumEntry").BaseType!.BaseType!.BaseType!.BaseType!.GetField("m_CachedPtr",flags)!;
    var oldPtr=ptr.GetValue(shop); var oldCash=Cash(); var oldLedger=Get(key);
    var oldEnabled=merchant.GetField("enabled",flags)!.GetValue(null);
    var tracking=M("BetterFeelBatchTracking").GetField("enabled",flags)!;
    var oldTracking=tracking.GetValue(null);
    var payField=merchant.GetField("payment",flags)!;
    object Make(Type type,params object[] args)=>Activator.CreateInstance(type,flags,null,args,null)!;
    object Flag(string name)=>Enum.Parse(chip,name);
    var batchType=M("BetterFeelFirstBatch");
    object Fresh()
    {
        var record=batchType.GetProperty("Empty",flags)!.GetValue(null)!;
        var order=Guid.NewGuid(); var tape=Guid.NewGuid();
        record=Apply(batchType,"AddPaidTape",record,order,tape,8,100)!;
        record=Apply(batchType,"CloseSupplyVisit",record,order)!;
        record=Apply(batchType,"RecordCashSale",record,tape,9,100)!;
        return Apply(batchType,"ShowIntro",record,10)!;
    }
    object Ledger()
    {
        object?[] a={Get(key),null};
        Check((bool)Apply(batchType,"TryDecode",null,a)!,"ad merchant persisted ledger decodes");
        return a[1]!;
    }
    bool Owned(object item)=>(bool)Apply(N("GeneralHelper"),"IsItemOwned",null,item)!;
    // Real native GameGridInventory data, with only the Unity drawing method suppressed.
    var ab=System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
        new AssemblyName("AdMerchantHeadlessGrid"),System.Reflection.Emit.AssemblyBuilderAccess.Run);
    var tb=ab.DefineDynamicModule("main").DefineType("HeadlessGrid",TypeAttributes.Public,N("GameGridInventory"));
    var ctor=tb.DefineConstructor(MethodAttributes.Public,CallingConventions.Standard,new[]{typeof(int),typeof(int)});
    var il=ctor.GetILGenerator();
    il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);il.Emit(System.Reflection.Emit.OpCodes.Ldarg_2);
    il.Emit(System.Reflection.Emit.OpCodes.Call,N("GameGridInventory").GetConstructor(new[]{typeof(int),typeof(int)})!);
    il.Emit(System.Reflection.Emit.OpCodes.Ret);
    var method=tb.DefineMethod("Validate",MethodAttributes.Public|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes);
    method.GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
    tb.DefineMethodOverride(method,N("GameGridInventory").GetMethod("Validate")!);
    var headless=tb.CreateType()!;
    object Counter()
    {
        var grid=Un(headless);
        N("GameGridInventory").GetField("items",flags)!.SetValue(grid,Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem"))));
        return grid;
    }
    try
    {
        ptr.SetValue(shop,(IntPtr)1);
        Enable(name);Enable("BetterFeelBatchTracking");
        foreach(var scenario in new[]{"Explicit","Hidden","Both","None","Unpaid","WrongReceipt","Perfume15","Perfume25Pair"})
        {
            var outer=Counter();var inner=Counter();
            Set(shop,"<frontInvinvElement>k__BackingField",outer);
            Set(shop,"<backInvinvElement>k__BackingField",inner);
            var state=Fresh();Put(key,(string)Apply(batchType,"Encode",state)!);
            var live=Make(visitType,store,seller,true,10,0);
            var a=Item("braindance_explicit_ad_chip",false); var b=Item("braindance_hidden_ad_chip",false);
            Set(a,"parentInventory",outer);Bag(outer).Add(a);
            Set(b,"parentInventory",inner);Bag(inner).Add(b);
            var al=Make(lineType,a,Flag("Explicit"));var bl=Make(lineType,b,Flag("Hidden"));
            var stock=(IList)visitType.GetField("Stock",flags)!.GetValue(live)!;stock.Add(al);stock.Add(bl);
            bool bulk=scenario=="Both"||scenario=="Perfume25Pair", hidden=scenario=="Hidden", paid=scenario!="None" && scenario!="Unpaid", valid=paid && scenario!="WrongReceipt";
            foreach(var (item,value) in new[]{(a,100L),(b,300L)})
            {
                Set(item,"unitValue",value);Set(item,"unitBaseValue",value);Set(item,"itemTypes",new List<string>());
                Set(item,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
                if(scenario.StartsWith("Perfume"))
                {
                    // Native feature factories use the Unity localization manager. Build the
                    // equivalent native Market-stage feature, then invoke the game's real price.
                    var feature=Activator.CreateInstance(N("ItemFeature"),Enum.Parse(N("ItemFeature+FeatureType"),"TemporaryBuying"))!;
                    Set(feature,"identifier","perfume-fixture");Set(feature,"category","perfume-fixture");
                    Set(feature,"isFeatureMatch",true);
                    Apply(N("ItemFeature"),"SetValueStage",feature,Enum.Parse(N("ItemFeature+ValueStage"),"Market"));
                    Apply(N("ItemFeature"),"SetPreExposedValueMod",feature,scenario=="Perfume15"?-15:-25,true);
                    ((IList)N("GameItem").GetField("itemFeatures",flags)!.GetValue(item)!).Add(feature);
                }
            }
            Set(seller,"wholesaleDiscount",-10);
            var choice=Flag(bulk?"Both":hidden?"Hidden":"Explicit");
            var lines=Array.CreateInstance(lineType,bulk?2:1);lines.SetValue(hidden?bl:al,0);if(bulk)lines.SetValue(bl,1);
            Set(store,"playerCash",1000);
            int amount=scenario=="Perfume15"?85:scenario=="Perfume25Pair"?270:bulk?360:hidden?300:100;
            int lineA=scenario=="Perfume15"?85:scenario=="Perfume25Pair"?68:bulk?90:100;
            int lineB=scenario=="Perfume25Pair"?203:bulk?270:300;
            var pending=Make(paymentType,live,lines,choice,bulk);
            Check((bool)paymentType.GetField("Valid",flags)!.GetValue(pending)! &&
                (int)paymentType.GetField("Amount",flags)!.GetValue(pending)! == amount,
                "native cash quote including perfume and basket rounding: "+scenario);
            payField.SetValue(null,pending);
            var observed=(IDictionary)paymentType.GetField("Observed",flags)!.GetValue(pending)!;
            if(scenario!="None") observed.Add(hidden?bl:al,hidden?lineB:lineA);
            if(bulk) observed.Add(bl,lineB);
            if(paid)
            {
                Tag(hidden?b:a,"BOUGHT_PRICE_TAG",scenario=="WrongReceipt"?99:hidden?lineB:lineA);
                if(bulk)Tag(b,"BOUGHT_PRICE_TAG",lineB);
                Set(store,"playerCash",1000-amount);
                // Simulate vanilla ownership on checkout, but leave the first chip on the
                // outside counter, which the old reconciliation rejects.
                Tag(hidden?b:a,"IS_OWNED_TAG",true);
                if(bulk)Tag(b,"IS_OWNED_TAG",true);
            }
            if(scenario=="Hidden") Tag(b,"IS_OWNED_TAG",false);
            Static(name,"Commit",pending);
            var mask=(int)Convert.ToInt32(Read(Ledger(),"Chips"));
            int expected=valid?(bulk?3:hidden?2:1):0;
            Check(mask==expected,"ad merchant records exactly the paid chip(s): "+scenario);
            // Restore only confirmed paid items at dismissal; the other item must stay unowned.
            payField.SetValue(null,null);
            if(scenario=="Explicit") Tag(a,"IS_OWNED_TAG",false);
            Static(name,"Close",live);
            Check(Owned(a)==(paid&&!hidden) && Owned(b)==(paid&&(hidden||bulk)),
                "dismissal protects purchased chip only: "+scenario);
            Check((int)lineType.GetField("PaidPrice",flags)!.GetValue(al)! ==(valid && !hidden ? lineA:0) &&
                (int)lineType.GetField("PaidPrice",flags)!.GetValue(bl)! ==(valid && (hidden||bulk) ? lineB:0),
                "only exact paid item references have departure protection: "+scenario);
        }
    }
    finally
    {
        payField.SetValue(null,null);merchant.GetField("enabled",flags)!.SetValue(null,oldEnabled);
        tracking.SetValue(null,oldTracking);Put(key,oldLedger);Set(store,"playerCash",oldCash);
        ptr.SetValue(shop,oldPtr);
        Set(shop,"<frontInvinvElement>k__BackingField",front);
        Set(shop,"<backInvinvElement>k__BackingField",back);
    }
}
CheckAdMerchantPaidCustody();
void CheckBraindanceMarketRequests()
{
    const string market = "BraindanceMarketRequests";
    var kindType = M("MarketBraindanceKind");
    var requestType = N("StoreRequest");
    foreach (string key in new[] { "primary_theme_real-meat-feast", "primary_theme_space-yacht",
        "tape_classification_exploration", "tape_classification_crime" })
        warnedLabels.Add(bd + ":" + key);
    foreach (string group in new[] { "lower", "upper", "club", "black" })
        foreach (string field in new[] { "title", "requester", "desc", "item" })
            warnedLabels.Add(bd + ":market_request_" + group + "_" + field);
    object Kind(string s) => Enum.Parse(kindType, s);
    object Request(string kind, string subject, bool hi = false) =>
        Static(market, "Create", Kind(kind), subject, (Func<int,int,int>)((min,max) => hi ? max - 1 : min));
    object Field(object obj, string name) => obj.GetType().GetField(name,flags)!.GetValue(obj)!;
    bool Match(object? tape, string kind, string subject, bool contraband = false) =>
        (bool)Static(market, "Matches", tape, Kind(kind), subject, contraband, 0);
    object Finished(string subject, string extras, int grade, bool rental = false, bool copy = false)
    {
        var content = Static("RecordingContent", "Read", subject, extras, "", Enum.Parse(M("EditKind"),"None"),
            grade > 0, false, 300, grade, Enum.Parse(M("RentalMode"), rental ? "Standard" : "None"), false);
        var r = Guid.NewGuid();
        return Static("Tape", "RestoreFinished", Guid.NewGuid(), 4, r, r,
            copy ? Guid.NewGuid() : Guid.Empty, copy ? Guid.NewGuid() : Guid.Empty, content);
    }

    foreach (var (kind, subject, n, days, min, max) in new[]
    {
        ("Lower", "real-meat-feast", 2, 7, 450, 700), ("Upper", "space-yacht", 1, 7, 900, 1500),
        ("Club", "exploration", 3, 9, 1200, 1800), ("Black", "crime", 1, 7, 1500, 2500)
    })
    {
        var req = Request(kind, subject);
        var high = Request(kind, subject, true);
        Check((int)Field(req,"duration")==days && (int)Field(req,"requiredItemCount")==n &&
            (int)Field(req,"creditReward")==min && (int)Field(high,"creditReward")==max &&
            (bool)Field(req,"useCustomItemName"), "native marketplace profile: "+kind);
        var parse = M(market).GetMethod("TryRead",flags)!;
        object?[] args = {req, null, null};
        Check((bool)parse.Invoke(null,args)! && Equals(args[1],Kind(kind)) && Equals(args[2],subject) &&
            requestType.GetField("id",flags)!.CustomAttributes.Any(a => a.AttributeType.Name=="ES3Serializable") &&
            requestType.GetField("requiredItem",flags)!.CustomAttributes.Any(a => a.AttributeType.Name=="ES3Serializable"),
            "native save records stable market request id/subject: "+kind);
        var fill = M(market+"+Fill").GetMethod("Prefix",flags)!;
        Check(!(bool)fill.Invoke(null,new[]{req})! &&
           (bool)fill.Invoke(null,new[]{Activator.CreateInstance(requestType)!})!,
           "custom FillRequest never auto-discards; native requests unmodified: "+kind);
    }

    // The same serialized request can be reused by the native UI, then
    // replaced or edited in place on a later refresh or after a load.
    var reused = Request("Black", "crime");
    var reader = M(market).GetMethod("TryRead", flags)!;
    var marker = (string)Field(reused, "requiredItem");
    string savedCrime = (string)Field(reused, "id");
    const string marketPrefix = "braindance_expansion.market_request.v1.";
    bool Reads(string id, string? expected = null, string kind = "Black")
    {
        Set(reused, "id", id);
        object?[] values = { reused, null, null };
        bool ok = (bool)reader.Invoke(null, values)!;
        return expected == null ? !ok : ok && Equals(values[1], Kind(kind)) && Equals(values[2], expected);
    }
    Check(Reads(savedCrime, "crime") && Reads(savedCrime, "crime") &&
        Reads(new string(savedCrime.ToCharArray()), "crime") &&
        Reads(marketPrefix + "black.horror", "horror") && Reads(marketPrefix + "black.thrill", "thrill") &&
        Reads(savedCrime, "crime"), "market IDs alternate, restore and roundtrip across string instances");
    Set(reused, "requiredItem", "energy_credit");
    Check(Reads(savedCrime), "matching cached ID never bypasses the native item guard");
    Set(reused, "requiredItem", new string(marker.ToCharArray()));
    Check(Reads(savedCrime, "crime") &&
        Reads(marketPrefix + "lower.real-meat-feast", "real-meat-feast", "Lower") &&
        Reads(marketPrefix + "upper.space-yacht", "space-yacht", "Upper") &&
        Reads(marketPrefix + "club.exploration", "exploration", "Club") &&
        Reads(marketPrefix + "club.shell-showcase", "shell-showcase", "Club"),
        "subject validation is specific to the request kind");
    Check(new[] { "", "BLACK.crime", "black.Crime", "black", "black.", ".crime", "black.crime.",
        "black.crime.x", "black.unknown", "black.crime ", "lower." + new string('a', 65) }
        .All(x => Reads(marketPrefix + x)) && Reads("other_mod.black.crime") && Reads(savedCrime, "crime"),
        "invalid, oversized and foreign requests do not inherit a recognized category");
    Check(!(bool)Static("ThemeClassification", "IsKnown", "Crime") &&
        !(bool)Static("ThemeClassification", "IsKnown", "unknown") &&
        (bool)Static("ThemeClassification", "IsKnown", "lower") &&
        (bool)Static("ThemeClassification", "IsKnown", "upper"),
        "original category membership remains ordinal, including the regional groups");

    var affordable = (string[])Static(market,"SubjectPool",Kind("Lower"));
    var upperSubjects = (string[])Static(market,"SubjectPool",Kind("Upper"));
    Check(affordable.Length > 1 && affordable.Contains("real-meat-feast") && !affordable.Contains("sex") &&
        affordable.All(x => (bool)Read(Static("ConfirmedThemeCatalog","Find",x),"LegalOrdinary")),
        "lower commission draws from multiple accessible original themes, not a fixed classification");
    Check(upperSubjects.Contains("space-yacht") && !upperSubjects.Contains("real-meat-feast"),
        "upper commission draws from the upper actor's exclusive topics");
    Check(((string[])Static(market,"SubjectPool",Kind("Club"))).Contains("exploration") &&
        ((string[])Static(market,"SubjectPool",Kind("Black"))).Contains("crime"),
        "classification requests have live catalog candidates");
    Check((int)Static(market,"Chance",Kind("Upper"),-26)==4 &&
        (int)Static(market,"Chance",Kind("Upper"),-25)==8 &&
        (int)Static(market,"Chance",Kind("Upper"),25)==12,
        "market commission rolls follow native reputation thresholds");

    var lower = Finished("real-meat-feast","vertigo",0);
    var lowerCopy = Finished("real-meat-feast","",0,copy:true);
    var upper = Finished("space-yacht","vertigo,eva",0);
    var upperCopy = Finished("space-yacht","vertigo,eva",0,copy:true);
    var black = Finished("murder","",3);
    Check(Match(lower,"Lower","real-meat-feast") && Match(lowerCopy,"Lower","real-meat-feast") &&
        !Match(upper,"Lower","real-meat-feast"), "lower requires matching exact theme and accepts copies");
    Check(Match(upper,"Upper","space-yacht") && !Match(upperCopy,"Upper","space-yacht") &&
        !Match(Finished("space-yacht","vertigo",0),"Upper","space-yacht"),
        "private collection requires exact theme, original, and two extras");
    Check(Match(upper,"Club","exploration") && Match(upperCopy,"Club","exploration") &&
        !Match(upper,"Club","crime") && !Match(upper,"Club","exploration",true),
        "club accepts legal copies and rejects wrong category/contraband");
    Check(Match(black,"Black","crime",true) && !Match(black,"Black","crime") &&
        !Match(Finished("murder","",2),"Black","crime",true),
        "black request requires highest effective grade and native contraband");
    Check(!Match(Finished("real-meat-feast","vertigo",0,rental:true),"Lower","real-meat-feast") &&
        !Match(Static("Tape","Blank", Guid.NewGuid()),"Lower","real-meat-feast") &&
        !Match(Static("Tape","GoldEdition",Guid.NewGuid(),Guid.NewGuid(),3),"Club","exploration"),
        "rental discs, empty carriers, and gold originals are never eligible");

    var loan = NewDisc(back,400);
    Set(loan,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
    Tag(loan,"IS_OWNED_TAG",true);
    Tag(loan,"braindance_expansion.tape_v1",(string)Apply(M("Tape"),"Encode",lower)!);
    var saved = Activator.CreateInstance(M("MarketSelectionEntry"),flags,null,new[]{loan,lower},null)!;
    Check((bool)Apply(M("MarketSelectionEntry"),"StillSame",saved)!,"selection holds original physical reference and tape state");
    Tag(loan,"braindance_expansion.shell_appearance_v1","classic//");
    Check(!(bool)Apply(M("MarketSelectionEntry"),"StillSame",saved)!,"reprinting a selected tape invalidates its old market selection");
    Tag(loan,"braindance_expansion.shell_appearance_v1","");
    Check((bool)Apply(M("MarketSelectionEntry"),"StillSame",saved)!,"restored identical appearance remains selectable");
    Set(loan,"parentInventory",front);
    Check(!(bool)Apply(M("MarketSelectionEntry"),"StillSame",saved)!,"moving an item between grids invalidates stale selection");
    Set(loan,"parentInventory",back);
    Tag(loan,"braindance_expansion.tape_v1",(string)Apply(M("Tape"),"Encode",lowerCopy)!);
    Check(!(bool)Apply(M("MarketSelectionEntry"),"StillSame",saved)!,"replacement or changed tape invalidates stale selection");

    var nativeMatcher = requestType.GetMethod("CanThisItemFillRequest",flags)!;
    var fresh = Request("Lower", "real-meat-feast");
    Check(!(bool)nativeMatcher.Invoke(fresh,new[]{loan})!,"vanilla without the mod cannot match the custom request sentinel");
    var rows = N("PlayerStore").GetField("storeRequests",flags)!;
    var savedRows = rows.GetValue(store);
    int money = Cash();
    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(requestType))!;
    rows.SetValue(store, list);
    list.Add(fresh);
    var selectionType=M("MarketSelectionEntry");
    var checkMethod = requestType.GetMethod("CheckDeliveredItem",flags)!;
    var evidence = M(market).GetField("checkDelivered",flags)!;
    evidence.SetValue(null,checkMethod.CreateDelegate(evidence.FieldType));
    Enable(market);
    try
    {
        object Place(object tape, object grid)
        {
            var item = NewDisc(grid,400);
            if ((Guid)Read(tape,"Source") != Guid.Empty) Set(item,"identifier","braindance_carrier");
            Tag(item,"IS_OWNED_TAG",true);
            Tag(item,"braindance_expansion.tape_v1",(string)Apply(M("Tape"),"Encode",tape)!);
            return item;
        }
        object Snapshot(object item, object tape) => Activator.CreateInstance(selectionType,flags,null,new[]{item,tape},null)!;
        bool Deliver(params object[] entries)
        {
            Array chosen=Array.CreateInstance(selectionType,entries.Length);
            for (int i=0;i<entries.Length;i++) chosen.SetValue(entries[i],i);
            return (bool)Static(market,"Deliver",store,fresh,chosen);
        }

        object a=Place(lower,back), b=Place(lowerCopy,back), c=Place(Finished("real-meat-feast","eva",0),back);
        var aa=Snapshot(a,lower); var bb=Snapshot(b,lowerCopy);
        var fill = M(market+"+Fill").GetMethod("Prefix",flags)!;
        Check(!(bool)fill.Invoke(null,new[]{fresh})! && Cash()==money &&
            Bag(back).Contains(a) && Bag(back).Contains(b) && Bag(back).Contains(c) && list.Contains(fresh),
            "attempting direct native fill without a live selector cannot consume goods or pay out");
        Check(!Deliver(aa) && !Deliver(aa,aa) && Cash()==money && list.Contains(fresh),
            "partial and duplicate delivery confirmations are rejected by actual entry point");

        bool Eligible(object item) => (bool)Static(market,"Eligible",shop,item,Kind("Lower"),"real-meat-feast");
        Check(Eligible(a) && Eligible(b),"ordinary originals and copies in player inventory are selectable");
        // Go through the real supplier, codec, ownership and native tags, not just a grade-3 mock.
        var topic = Static("ConfirmedThemeCatalog","Find","murder");
        var traits = Activator.CreateInstance(M("SuppliedTraits"),flags,null,
            new object[]{"heavy-gore","",Enum.Parse(M("EditKind"),"None")},null)!;
        var premium = Apply(M("PrimaryDefinition"),"CreateFinished",topic,Guid.NewGuid(),Guid.NewGuid(),4,
            Read(topic,"FixedBase"),traits,false)!;
        var blank = Static("Tape","Blank",Guid.NewGuid());
        var copy = Static("Tape","Finish",Static("CopyJob","Start",Guid.NewGuid(),premium,blank),premium,blank);
        object Stock(object tape)
        {
            var item = Place(tape,back);
            Tag(item,"CONTRABAND_ITEM_TAG",true);
            Tag(item,"CONTRABAND_LEVEL","CONTRABAND_LEVEL_HIGH");
            return item;
        }
        bool Black(object item, string category="crime") =>
            (bool)Static(market,"Eligible",shop,item,Kind("Black"),category);
        var original = Stock(premium);
        var physicalCopy = Stock(copy);
        Check((bool)Read(Read(premium,"Content"),"HasSpecialTag") && Black(original) && Black(physicalCopy) &&
            Black(original,"horror") && !Black(original,"thrill") && !Black(original,"sensation"),
            "heavy-gore supplier discs and copies qualify for matching black categories only");
        var matchPrefix = M(market + "+Match").GetMethod("Prefix", flags)!;
        bool Answers(object item, bool allowed)
        {
            object?[] parameters = { reused, item, !allowed };
            return !(bool)matchPrefix.Invoke(null, parameters)! && Equals(parameters[2], allowed);
        }
        Check(Answers(original, true) && Answers(physicalCopy, true) && Answers(a, false) &&
            Answers(original, true), "market button rechecks the item after each match");
        Set(original, "unitCount", 2);
        Check(Answers(original, false), "stacks cannot inherit a matching single disc's result");
        Set(original, "unitCount", 1);
        Tag(original, "IS_OWNED_TAG", false);
        Check(Answers(original, false), "a previous match cannot outlive ownership");
        Tag(original, "IS_OWNED_TAG", true);
        Set(reused, "requiredItem", "energy_credit");
        Check(Answers(original, false), "a changed market sentinel blocks actual button matching");
        Set(reused, "requiredItem", marker);
        Set(reused, "id", marketPrefix + "black.thrill");
        Check(Answers(original, false), "a changed category invalidates a previous button match");
        Set(reused, "id", savedCrime);
        Check(Answers(original, true), "a restored matching category re-enables the same button");
        Set(reused, "id", "other_mod.request");
        Check((bool)matchPrefix.Invoke(null, new object[] { reused, original, false })!,
            "other mods' market requests keep the original match path");
        Set(reused, "id", savedCrime);
        Tag(original,"CONTRABAND_ITEM_TAG",false);
        Check(!Black(original),"special content cannot replace the native contraband marker");
        Tag(original,"CONTRABAND_ITEM_TAG",true);
        Tag(original,"ITEM_BEHIND_LOCK_TAG",true);
        Check(!Black(original),"premium black discs still obey physical stock locks");
        Tag(original,"ITEM_BEHIND_LOCK_TAG",false);
        object Edited(string edit) => Static("Tape","Edit",premium,Enum.Parse(M("EditKind"),edit),Guid.NewGuid());
        Check(!Black(Stock(Edited("Rental"))) && !Black(Stock(Edited("Mosaic"))) &&
            !Black(Stock(Finished("murder","",2))),
            "rental, masked and explicitly lower-grade recordings cannot use an inconsistent native badge");
        var encoded = (string)Apply(M("Tape"),"Encode",premium)!;
        // The native callback can update an item before the predicate returns.
        const string removeHook = "mayInventoryRemoveItemFunc";
        const string discPayload = "braindance_expansion.tape_v1";
        void RefreshDuringRemoval(string label, Action change, Action restore)
        {
            int visits = 0;
            Set(original, removeHook, (Func<object, object, bool>)((_, _) => { visits++; change(); return true; }));
            bool rejected = Answers(original, false);
            Set(original, removeHook, null);
            restore();
            Check(visits == 1 && rejected && Answers(original, true), "recheck after native removal callback: " + label);
        }
        var gradeTwo = (string)Apply(M("Tape"), "Encode", Finished("murder", "", 2))!;
        RefreshDuringRemoval("grade", () => Tag(original, discPayload, gradeTwo), () => Tag(original, discPayload, encoded));
        RefreshDuringRemoval("quantity", () => Set(original, "unitCount", 2), () => Set(original, "unitCount", 1));
        RefreshDuringRemoval("ownership", () => Tag(original, "IS_OWNED_TAG", false), () => Tag(original, "IS_OWNED_TAG", true));
        foreach (var key in new[] { "ITEM_BEHIND_LOCK_TAG", "NOT_FOR_RESALE", "LOCKED_TAG" })
            RefreshDuringRemoval(key, () => Tag(original, key, true), () => Tag(original, key, false));

        RefreshDuringRemoval("order subject", () => Set(reused, "id", marketPrefix + "black.thrill"),
            () => Set(reused, "id", savedCrime));
        RefreshDuringRemoval("order marker", () => Set(reused, "requiredItem", "energy_credit"),
            () => Set(reused, "requiredItem", marker));

        int blockedCalls = 0;
        Set(original, removeHook, (Func<object, object, bool>)((_, _) => { blockedCalls++; return true; }));
        Tag(original, "LOCKED_TAG", true);
        Check(Answers(original, false) && blockedCalls == 0, "a locked item never runs removal callbacks");
        Tag(original, "LOCKED_TAG", false);
        Set(original, removeHook, null);

        void ChangeAtConfirmation(string field, Action change)
        {
            int calls = 0;
            Set(a, removeHook, (Func<object, object, bool>)((_, _) =>
            {
                if (++calls == 2) change();
                return true;
            }));
            Check(!Deliver(aa, bb) && calls == 2 && Cash() == money && list.Contains(fresh) &&
                Bag(back).Contains(a) && Bag(back).Contains(b), "reject a last-moment change to " + field);
            Set(a, removeHook, null);
        }
        // Both payloads meet the order, but only the selected one may leave the shop.
        var alternative = (string)Apply(M("Tape"), "Encode", Finished("real-meat-feast", "eva", 0))!;
        ChangeAtConfirmation(discPayload, () => Tag(a, discPayload, alternative));
        Check(!(bool)Apply(selectionType, "StillSame", aa)!, "replacement disc remains in the original slot");
        Tag(a, discPayload, (string)Apply(M("Tape"), "Encode", lower)!);
        foreach (var (field, value) in new (string, object)[] {
            ("id", marketPrefix + "lower.racing"), ("requiredItem", "energy_credit"),
            ("requiredItemCount", 1), ("creditReward", 1) })
        {
            var previous = Field(fresh, field);
            ChangeAtConfirmation(field, () => Set(fresh, field, value));
            Set(fresh, field, previous);
        }

        var fields = encoded.Split('|');
        fields[9] = "single-pov";
        Check(!Black(Stock(Static("Tape","Read",string.Join("|",fields)))),
            "an unrelated special flag is still protected");
        fields[0] = "3";
        fields[13] = "0";
        var oldPayload = string.Join("|",fields.Take(14));
        var legacy = Stock(Static("Tape","Read",oldPayload));
        Check(Black(legacy) && (string)Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",legacy))! == oldPayload,
            "pre-catalog black tapes use native grade without rewriting old data");
        Tag(legacy,"CONTRABAND_LEVEL","CONTRABAND_LEVEL_MID");
        Check(!Black(legacy),"pre-catalog black tapes still need sufficient native grade");
        Tag(legacy,"CONTRABAND_LEVEL","");
        Check(!Black(legacy),"missing native grade cannot promote legacy recordings");
        var protectedId = M("Tape").GetProperty("SurplusValueRecordingId",flags)!;
        var oldId = protectedId.GetValue(null);
        try
        {
            protectedId.SetValue(null, Read(premium,"Recording"));
            Check(!Black(original),"story original with matching bonus trait remains protected");
        }
        finally { protectedId.SetValue(null,oldId); }

        Bag(back).Remove(b);
        Set(b,"parentInventory",null);
        Check(!Deliver(aa,bb) && Bag(back).Contains(a) && Cash()==money && list.Contains(fresh),
            "a deleted selected disc never causes replacement stock to be consumed");
        Bag(back).Add(b);
        Set(b,"parentInventory",back);
        Tag(b,"ITEM_BEHIND_LOCK_TAG",true);
        Check(!Eligible(b) && !Deliver(aa,bb) && Bag(back).Contains(a) && Cash()==money,
            "locked disc is omitted and rechecked at delivery");
        Tag(b,"ITEM_BEHIND_LOCK_TAG",false);
        Set(store,"playerCash",int.MaxValue);
        Check(!Deliver(aa,bb) && Bag(back).Contains(a) && Bag(back).Contains(b) && list.Contains(fresh),
            "cash overflow rejects batch without removing any discs or the order");
        Set(store,"playerCash",money);
        list.Remove(fresh);
        Check(!Deliver(aa,bb) && !Deliver(aa,bb) && Bag(back).Contains(a) && Cash()==money,
            "stale callbacks and repeated confirmation cannot settle an inactive order");
    }
    finally
    {
        Set(store,"playerCash",money);
        rows.SetValue(store,savedRows);
        evidence.SetValue(null,null);
        M(market).GetField("enabled",flags)!.SetValue(null,false);
    }


    var go = M("MarketDeliveryTransaction").GetMethod("Run",flags)!.MakeGenericMethod(typeof(int));
    foreach (var scenario in new[]{"reject", "throw", "no_cash", "ok", "post_commit_throw"})
    {
        var stock = new HashSet<int>{1,2,3};
        var consumed = new List<int>();
        int credit=0, errors=0;
        var confirmed = (bool)go.Invoke(null,new object[]{
            new[]{1,2},
            (Func<int,bool>)(i=>{
                stock.Remove(i);
                if(i==2 && scenario=="throw") throw new InvalidOperationException();
                return !(i==2 && scenario=="reject");
            }),
            (Action<int>)(i=>stock.Add(i)),
            (Func<bool>)(()=>{if (scenario=="no_cash") return false; credit++; return true;}),
            (Action<int>)(i=>{
                consumed.Add(i);
                if(i==1 && scenario=="post_commit_throw") throw new InvalidOperationException();
            }),
            (Action)(()=>{}), (Action<Exception>)(_=>errors++)
        })!;
        bool expect = scenario=="ok" || scenario=="post_commit_throw";
        Check(confirmed==expect && credit==(expect?1:0) && errors==((scenario=="throw" || scenario=="post_commit_throw")?1:0) &&
            (expect ? stock.SetEquals(new[]{3}) && consumed.SequenceEqual(new[]{1,2}) :
                stock.SetEquals(new[]{1,2,3}) && consumed.Count==0),
            "market transaction preserves unselected discs and settles once: "+scenario);
    }
}
CheckBraindanceMarketRequests();
void CheckShellAppearance()
{
    var appearance=M("ShellAppearance");
    var cfg=Path.Combine(Path.GetDirectoryName(args[1])!,"Data","shell-printer.json");
    Static("ShellCatalog","Parse",File.ReadAllText(cfg));
    foreach(var (kind,count) in new[]{("shapes",17),("palettes",56),("screens",36)})
        Check(((string[])Static("ShellCatalog","Options",kind)).Length==count+1,"shell catalog defaults plus "+kind);
    string[] ByType(string axis,bool black)=>(string[])Static("ShellCatalog","OptionsFor",axis,black);
    Check(ByType("shapes",false).Length==14 && ByType("shapes",true).Length==18 &&
        ByType("palettes",false).Length==47 && ByType("palettes",true).Length==11 &&
        ByType("screens",false).Length==31 && ByType("screens",true).Length==7,
        "ordinary and black printer catalogs include only permitted options plus native reset");
    object Appearance(string shape,string palette,string screen)=>Activator.CreateInstance(appearance,flags,null,new object[]{shape,palette,screen},null)!;
    bool Can(object look,object tape)=>(bool)Static("ShellCatalog","CanPrintFor",look,(bool)Read(Read(tape,"Content"),"IsBlack"));
    var exclusive=Appearance("xbd-bastion","xbd-cordon","xbd-caution");
    var shared=Appearance("classic","xbd-cordon","xbd-cipher");
    var regular=Appearance("classic","slate","wave");
    var normal=Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3);
    var masked=Static("Tape","Edit",blackDisc,Enum.Parse(M("EditKind"),"Mosaic"),Guid.NewGuid());
    Check(Can(exclusive,blackDisc)&&Can(shared,blackDisc)&&!Can(regular,blackDisc)&&!Can(exclusive,normal)&&Can(regular,normal),
        "type rules enforce all three selector axes at print confirmation");
    Check(Can(exclusive,masked)&&!Can(regular,masked),"mosaic retains black recording identity and exclusive artwork eligibility");
    foreach(var bad in new[]{Appearance("xbd-bastion","",""),Appearance("","xbd-cordon",""),Appearance("","","xbd-caution")})
        Check(!Can(bad,normal),"ordinary recording cannot bypass a single exclusive axis");
    foreach(var bad in new[]{Appearance("","slate",""),Appearance("","","wave")})
        Check(!Can(bad,blackDisc),"black recording cannot select ordinary palette or pattern");
    Check(Can(Appearance("","",""),blackDisc)&&Can(Appearance("","",""),normal),"native reset remains available to either type");
    var normalized=Static("ShellCatalog","NormalizeFor",regular,true);
    Check((string)Apply(appearance,"Encode",normalized)! =="classic//","legacy black cosmetic can be revised while preserving its shared shell");
    var beforeClaims=Cash();
    object Entry(string axis,string id)=>Static("ShellCatalog","Find",axis,id);
    bool Unlocked(object e)=>(bool)Static("ShellCatalog","Unlocked",e);
    bool Claim(object e,bool black=false)=>(bool)Static("ShellCatalog","TryClaim",e,black);
    var dual = Entry("palettes","dual-pearl-teal");
    var dualBlack=Entry("palettes","dual-ink-cyan");
    Put("shell_sales_v1","5999");
    Check(!Can(Appearance("","dual-pearl-teal",""),normal)&&!Claim(dual),"dual palette stays locked below threshold");
    Put("shell_sales_v1","6000");
    Check(!(bool)Static("ShellCatalog","CanClaim",dual,true)&&(bool)Static("ShellCatalog","CanClaim",dual,false)&&!Unlocked(dual),
        "printer readiness respects recording type at the sales threshold without unlocking");
    Check(Claim(dual)&&Can(Appearance("","dual-pearl-teal",""),normal)&&!Can(Appearance("","dual-pearl-teal",""),blackDisc)&&
        !Can(Appearance("","dual-ink-cyan",""),normal)&&!Unlocked(dualBlack),"dual palette unlock and eligibility remain separate by tape type");
    Put("shell_sales_v1","0");
    Check(Unlocked(dual)&&!Claim(dual),"dual palette claim survives subsequent balance changes");
    foreach(var (shape,screen) in new[]{("luna","case-crescent"),("air","case-comet"),("sprout","case-sprig"),("chord","case-pulse"),("tide","case-wave"),("purr","case-cat")})
        Check((string)Static("ShellArt","OriginalMotif",shape)==screen&&Can(Appearance("","",screen),normal)==!(screen is "case-crescent" or "case-pulse" or "case-cat")&&
            !Can(Appearance("","",screen),blackDisc),"separate authored screen motif "+screen);
    foreach(var (id, threshold) in new[]{("case-pulse",15000),("case-cat",25000)})
    {
        var prize=Entry("screens",id);
        Put("shell_sales_v1",(threshold-1).ToString());
        Check(!Claim(prize)&&!Can(Appearance("","",id),normal),"locked screen rejects progress below target "+id);
        Put("shell_sales_v1",threshold.ToString());
        Check(!Unlocked(prize)&&Claim(prize)&&Can(Appearance("","",id),normal)&&!Claim(prize),"screen unlocks once at exact sales threshold "+id);
    }
    Put("shell_sales_v1","0");
    var paid=Entry("shapes","rounded");
    var sale=Entry("shapes","industrial");
    bool SortedShapes()=>ByType("shapes",false).Skip(1).Select(id=>Unlocked(Entry("shapes",id))?0:1).SequenceEqual(ByType("shapes",false).Skip(1).Select(id=>Unlocked(Entry("shapes",id))?0:1).OrderBy(x=>x));
    Check(SortedShapes(),"unlocked shapes precede locked shapes before purchase");
    var first=Entry("shapes","compact");var second=Entry("shapes","tide");
    Put("shell_manual_unlock_v1","1");
    Set(store,"playerCash",209);
    Check(!Claim(paid)&&Cash()==209&&!Unlocked(paid),"printer purchase rejects insufficient credits without unlocking");
    Set(store,"playerCash",1000);
    Check(Claim(paid)&&Cash()==790&&Unlocked(paid)&&!Claim(paid)&&Cash()==790,
        "printer purchase unlocks permanently and charges exactly once");
    Check(SortedShapes()&&Array.IndexOf(ByType("shapes",false),"rounded")<Array.IndexOf(ByType("shapes",false),"industrial"),"newly purchased shape moves immediately into unlocked selection group");
    Put("shell_sales_v1","3999");
    Check(!Claim(sale)&&!Unlocked(sale),"sales milestone needs the exact threshold");
    Put("shell_sales_v1","4000");
    Check(!Unlocked(sale)&&Claim(sale)&&Unlocked(sale)&&Cash()==790,"reached sales milestone requires manual claim without a fee");
    Put("shell_sales_v1","0");
    Check(Unlocked(sale),"claimed sales reward is permanent");
    var rewards=(Array)Static("ShellCatalog","PendingMarket");
    Check(rewards.Length==6,"six independent market orders remain pending");
    var subjects=new HashSet<string>();
    foreach(var reward in rewards)
    {
        var id=(string)Read(reward!,"Id");
        var sample=Static("BraindanceMarketRequests","ShellSampleFor",id);
        var theme=(string)sample.GetType().GetField("Item1")!.GetValue(sample)!;
        var edit=sample.GetType().GetField("Item2")!.GetValue(sample)!;
        var reqSubject=(string)Static("ShellCatalog","MarketSubject",reward!);
        object SampleTape(string topic,object operation,bool copy=false)
        {
            var content=Static("RecordingContent","Read",topic,"","",operation,false,false,250,0,Enum.Parse(M("RentalMode"),"None"),false);
            var revision=Guid.NewGuid();
            return Static("Tape","RestoreFinished",Guid.NewGuid(),4,revision,revision,copy?Guid.NewGuid():Guid.Empty,copy?Guid.NewGuid():Guid.Empty,content);
        }
        bool Matches(object tape,bool nativeContraband=false)=>(bool)Static("BraindanceMarketRequests","MatchesShellOrder",reqSubject,tape,nativeContraband);
        var correct=SampleTape(theme,edit);
        Check(subjects.Add(reqSubject)&&Matches(correct)&&Matches(SampleTape(theme,edit,true))&&
            !Matches(SampleTape(theme,Enum.Parse(M("EditKind"),"None")))&&!Matches(SampleTape(theme=="racing"?"diving":"racing",edit))&&
            !Matches(correct,true),"unique market reward "+id+" requires exact primary theme and editing trait, no cosmetic");
    }
    Check(!Claim(first)&&!Claim(second),"unfulfilled exclusive orders cannot be claimed");
    Static("ShellCatalog","CompleteMarket",first);
    Check(!Unlocked(first)&&Claim(first)&&Unlocked(first)&&!Claim(first)&&!Claim(second)&&Cash()==790,
        "fulfillment permits exactly its own manual reward without consuming credits");
    Check(((Array)Static("ShellCatalog","PendingMarket")).Length==5,"completed showcase never generates again");
    var repEntry=Entry("shapes","deluxe");
    var savedReps=store.GetType().GetField("storeReputations",flags)!.GetValue(store);
    var shellReps=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreReputation")))!;
    var shellRep=Un(N("StoreReputation"));Set(shellRep,"factionId","FACTION_UPPER_LEVEL");Set(shellRep,"amount",49d);
    shellReps.Add(shellRep);Set(store,"storeReputations",shellReps);
    Check(!Claim(repEntry),"reputation unlock rejects a value below threshold");
    Set(shellRep,"amount",50d);
    Put("shell_sales_v1","");Put("shell_orders_v1","");Put("shell_manual_unlock_v1","");
    Static("ShellCatalog","MigrateAutomatic");
    Check(!Unlocked(repEntry),"first upgrade from public pre-printer save does not auto-claim reputation appearance");
    Set(shellRep,"amount",50d);
    Check(!Unlocked(repEntry)&&Claim(repEntry)&&Unlocked(repEntry),"reputation claim requires manual confirmation");
    var crescent=Entry("screens","case-crescent");
    Set(shellRep,"amount",79d);
    Check(!Claim(crescent)&&!Can(Appearance("","","case-crescent"),normal),"crescent rejects reputation below 80");
    Set(shellRep,"amount",80d);
    Check(Claim(crescent)&&Can(Appearance("","","case-crescent"),normal)&&!Claim(crescent),"crescent unlocks once at reputation 80");
    Set(shellRep,"amount",0d);
    Check(Unlocked(repEntry),"claimed reputation reward survives reputation loss");
    Set(store,"storeReputations",savedReps);
    Put("shell_manual_unlock_v1","");
    Put("shell_sales_v1","8000");Put("shell_orders_v1","1");
    Static("ShellCatalog","MigrateAutomatic");
    Check(Unlocked(Entry("shapes","overdrive"))&&Unlocked(Entry("palettes","cyan"))&&!Unlocked(second),
        "legacy automatic unlocks preserved once with historical milestone counts");
    Put("shell_orders_v1","2");
    Static("ShellCatalog","MigrateAutomatic");
    Check(!Unlocked(second),"subsequent legacy counter changes no longer unlock new independent rewards");
    Set(store,"playerCash",beforeClaims);
    var parse=appearance.GetMethod("TryRead",flags)!;
    object?[] clean={"classic/slate/wave",null};
    Check((bool)parse.Invoke(null,clean)!&&(string)Apply(appearance,"Encode",clean[1])! =="classic/slate/wave",
        "shell customization uses a stable independent option-triplet save tag");
    Check((bool)Static("ShellCatalog","Known",clean[1])&&(bool)Static("ShellCatalog","CanPrint",clean[1]),
        "starter shell design is unlocked");
    foreach(string malformed in new[]{"a/b","a/b/c/d","<>/foo/bar",new string('x',78)})
    {
        object?[] broken={malformed,null};
        Check(!(bool)parse.Invoke(null,broken)!,"malformed shell tag fails closed");
    }
    object?[] legacy={null,null};
    Check((bool)parse.Invoke(null,legacy)!&&(string)Apply(appearance,"Encode",legacy[1])! =="",
        "pre-printer saves retain their default natural appearance");
    var subject=Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3);
    Check((bool)Static("ShellArt","Supports",subject)&&
      !(bool)Static("ShellArt","Supports",Static("Tape","GoldEdition",Guid.NewGuid(),Guid.NewGuid(),3)),
      "only non-theatrical finished tapes admit shell colors");
    var jobType=M("ShellPrinter+Job");
    var guid=(Guid)Read(subject,"Instance");var rev=(Guid)Read(subject,"Revision");
    var job=jobType.GetMethod("Read",flags)!.Invoke(null,new object[]{guid.ToString("N")+":"+rev.ToString("N")+":12:classic/slate/wave"});
    Check(job!=null&&(bool)Apply(jobType,"Matches",job,subject)!&&
      !(bool)Apply(jobType,"Matches",job,Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3))!,
      "pending print survives parse and remains bound to same exact recording revision");


    // Exercise the real native per-run dictionary and the same compiled code the UI calls.
    void CheckFavorites()
    {
        const string key = "shell_favorites_v1";
        var instance = N("PlayerStore").GetField("instance",flags)!;
        var savedOwner = instance.GetValue(null);
        var run = Un(N("PlayerStore"));
        var book = M("ShellFavorites");
        object Open(bool black=false) => Activator.CreateInstance(book,flags,null,new object[]{black},null)!;
        int Count(object list) => (int)Read(list,"Count");
        int Pages(object list) => (int)Read(list,"Pages");
        object? At(object list,int page,int slot) => Apply(book,"At",list,page,slot);
        bool Toggle(object list,object look) => (bool)Apply(book,"Toggle",list,look)!;
        bool Undo(object list) => (bool)Apply(book,"Undo",list)!;
        bool HasKey() => (bool)Apply(N("ModHelper"),"HasModData",null,bd,key)!;
        try
        {
            instance.SetValue(null,run);
            var list = Open();
            Check(!HasKey() && Count(list)==0 && Pages(list)==1 && At(list,0,0)==null,
                "old saves open with an empty gallery and no data written");
            var original = Activator.CreateInstance(appearance)!;
            var ordinary = Appearance("angular","ivory","scan");
            var black = Appearance("xbd-cryo","xbd-cordon","xbd-cipher");
            var shared = Appearance("classic","","");
            var locked = Appearance("purr","","case-cat");
            Check(!Toggle(list,black) && !Toggle(list,locked) && !Toggle(list,Appearance("no-such-shape","","")) && !HasKey(),
                "favorites cannot add incompatible, unknown or locked components");
            Check(Toggle(list,original) && Get(key)=="//" && original.Equals(At(Open(),0,0)) &&
                Toggle(list,Appearance("","","")) && !HasKey() && Undo(list) && !Undo(list) && original.Equals(At(list,0,0)),
                "native defaults round-trip and deleting the final entry supports one undo");
            Check(Toggle(list,shared) && Toggle(list,ordinary) && Count(Open())==3 &&
                ordinary.Equals(At(Open(),0,0)) && shared.Equals(At(list,0,1)),
                "new favorites come first and a new printer in the same run reuses stable component ids");
            var other = Open(true);
            Check(Count(other)==2 && !Toggle(other,ordinary) && Toggle(other,black) &&
                black.Equals(At(Open(true),0,0)) && Count(Open())==3,
                "black and ordinary media share only compatible combinations");
            string before = Get(key);
            Check(!Toggle(list,ordinary) && Get(key)==before && !(bool)Read(list,"CanUndo") &&
                Toggle(list,ordinary) && Count(Open(true))==3 && Undo(list) && Get(key)==before,
                "editing a stale view cannot clobber newer saves and undo preserves hidden records in order");
            Put(key,"unknown/new/id;bad;angular/ivory/scan;purr//case-cat;angular/ivory/scan;///");
            list=Open();
            Check(Count(list)==1 && !Toggle(list,locked) && Toggle(list,ordinary) && Count(Open())==0 &&
                Get(key)=="unknown/new/id;bad;purr//case-cat;///" && Get("shell_blueprint_v1.screens.case-cat")=="",
                "duplicate entries collapse, malformed and hidden data survive unrelated removals without granting rights");
            Apply(book,"ForgetUndo",list);
            Check(!Undo(list) && !(bool)Read(list,"CanUndo"),"expired undo cannot restore a removed favorite");
            Put("shell_blueprint_v1.shapes.purr","1");
            Put("shell_blueprint_v1.screens.case-cat","1");
            Apply(book,"Reload",list);
            Check(locked.Equals(At(list,0,0)) && Count(list)==1,"a newly unlocked saved combination becomes visible");
            Put(key,"");
            list=Open();
            var looks=(from shape in new[]{"classic","angular","air","luna"}
                       from palette in new[]{"slate","ivory","native-tech","native-life","native-action"}
                       select Appearance(shape,palette,"wave")).Take(19).ToArray();
            Check(looks.All(look=>Toggle(list,look)) && Count(list)==19 && Pages(list)==3 &&
                looks.Reverse().Select((x,i)=>x.Equals(At(list,i/9,i%9))).All(x=>x) &&
                At(list,-1,0)==null && At(list,0,9)==null && At(list,2,1)==null && At(list,3,0)==null,
                "nine-slot pages preserve newest-first order and reject empty and out-of-range cells");
            before=Get(key);
            Check(Toggle(list,looks[0]) && Pages(list)==2 && Undo(list) && Get(key)==before &&
                (int)Apply(book,"PageOf",list,looks[0])! ==2 && Pages(Open())==3,
                "removing the last occupied page and undoing restores the original page");
            Check(Toggle(list,looks[4]) && Toggle(Open(),looks[2]) && !Undo(list) && Count(Open())==17,
                "undo cannot rewind an intervening edit from another view");
            before=Get(key);
            instance.SetValue(null,Un(N("PlayerStore")));
            Check(Count(Open())==0 && !Toggle(list,original) && !HasKey(),
                "a second save starts independently and refuses writes from the previous printer");
            instance.SetValue(null,run);
            Check(Get(key)==before && Count(Open())==17,"returning to a run retains its exact favorites");
        }
        finally { instance.SetValue(null,savedOwner); }
    }
    CheckFavorites();
}
CheckShellAppearance();
Console.WriteLine("PASS "+passed+" review regression assertions");
