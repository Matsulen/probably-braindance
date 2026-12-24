using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;

var root = args[0];
AssemblyLoadContext.Default.Resolving += (c, n) =>
{
    var path = Path.Combine(root, n.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
};
var native = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(root, "Assembly-CSharp.dll"));
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
const BindingFlags f = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type Mod(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
Type Game(string name) => native.GetType(name, true)!;
object Empty(string name) => RuntimeHelpers.GetUninitializedObject(Game(name));
void Field(object obj,string name,object? value) => obj.GetType().GetField(name,f)!.SetValue(obj,value);
object? Call(Type t, string name, params object?[] values) => t.GetMethod(name,f)!.Invoke(null,values);
int passed = 0;
void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); passed++; Console.WriteLine("PASS " + msg); }
var complaints = Mod("RentalFalseLabelComplaints");
var ads = Mod("AdvertisingLedger");
var leases = Mod("RentalLedger");
var id = Guid.NewGuid().ToString("N");
var row = JsonSerializer.Serialize(new { Id=id, Day=3, Price=100, Name="", Sprite="", NeedsVisit=true, Settled=false });
bool Valid(string raw) => Call(complaints,"Parse",raw) != null;
Check(Valid("") && Valid("[]") && Valid("["+row+"]"), "valid and fresh complaints");
Check(!Valid("null") && !Valid("[null]") && !Valid("[{}]") && !Valid("[") && !Valid("  "), "null, missing and malformed complaint data");
Check(!Valid("["+row+","+row+"]") && !Valid("["+row+","+row.Replace(id,id.ToUpperInvariant())+"]"), "duplicate ID regardless of case");
Check(!Valid("["+row.Replace(id,Guid.Empty.ToString("N"))+"]") && !Valid("["+row.Replace(id,"unknown")+"]"),"empty or malformed GUID");
Check(new[] {"0","-1","2200000000","null"}.All(x=>!Valid("["+row.Replace(":100",":"+x)+"]") && !Valid("["+row.Replace(":3",":"+x)+"]")), "invalid day and price");
Check(!Valid("["+row.Replace("\"Name\":\"\"","\"Name\":null")+"]") && !Valid("["+row.Replace("\"Sprite\":\"\"","\"Sprite\":null")+"]"), "invalid complaint names and sprites");
Check(Valid("["+row.Replace("false","true")+"]") && !Valid("["+row.Replace("false","true").Replace("Visit\":true","Visit\":false")+"]"), "visit settlement invariant");
var store = Empty("PlayerStore");
var station = Empty("StoreStation");
Game("PlayerStore").GetField("instance",f)!.SetValue(null,store);
Game("StoreStation").GetField("instance",f)!.SetValue(null,station);
Field(station,"dayCounter",15);
Field(store, "startingPerks", Activator.CreateInstance(Game("PlayerStore").GetField("startingPerks",f)!.FieldType));
var sec = Empty("SecData");
Field(store,"secData",sec);
Field(sec,"badChemTrackerFraud",250);
var crimes = new List<string>();
var amounts = new List<int>();
Field(sec, "crimeTypes",crimes);
Field(sec,"crimeAmount",amounts);
Field(sec,"crimeAmountTotal",new List<int>());
var helper = Game("ModHelper");
const string modId = "braindance_expansion";
const string fraudKey = "rental_false_label_fraud_v1";
const string leaseKey = "tape_rentals_v1";
const string complaintKey = "rental_false_label_sales_v1";
void Set(string key, string value) => Call(helper,"SetModData",modId,key,value);
string? Read(string key) => (string?)Call(helper,"GetModData",modId,key,"");
Set(complaintKey,"[null]");
complaints.GetField("warned",f)!.SetValue(null,true);
Call(complaints,"Notes");
Check(Read(complaintKey)=="[null]", "invalid complaints kept byte-for-byte through late hook");
Set(complaintKey,"");
var hooks = Game("ModHook");
string[] Subscribers(string phase) => ((Delegate?)hooks.GetField("OnShutterOpened"+phase,f)!.GetValue(null))?.GetInvocationList().Select(d=>d.Method.Name).ToArray() ?? Array.Empty<string>();
Call(ads,"Enable",(object?)null); Call(leases,"Enable",(object?)null); Call(complaints,"Enable");
Check(Subscribers("Early").SequenceEqual(new[]{"PayAtFirstOpening","Open"}) && Subscribers("Late").SequenceEqual(new[]{"PostOpeningNotices","DeliverNotices","Notes"}),"payment early, all paper late");
var tapeType = Mod("Tape");
var raw = Call(tapeType,"Raw",Guid.NewGuid(),3,null)!;
var rentalChip = Enum.Parse(Mod("EditKind"),"Rental");
Check(Call(tapeType,"Edit",raw,rentalChip,Guid.NewGuid()) == null, "rental chip cannot finish a raw master");
var finished = Call(tapeType,"Edit",raw,Enum.Parse(Mod("EditKind"),"RoughCut"),Guid.NewGuid())!;
var standard = Call(tapeType,"Edit",finished,rentalChip,Guid.NewGuid())!;
var vendor = tapeType.GetMethod("AsThirdPartyRental",f)!.Invoke(standard,null)!;
// The same provenance flag is persisted in the recording, not inferred from its visible label.
var trackedChip = Enum.Parse(Mod("EditKind"),"TrackedRental");
var removeChip = Enum.Parse(Mod("EditKind"),"RemoveRental");
var localTracked = Call(tapeType,"Edit",standard,trackedChip,Guid.NewGuid())!;
var vendorTracked = tapeType.GetMethod("AsThirdPartyRental",f)!.Invoke(localTracked,null)!;
string Status(object t,object operation)=>Call(tapeType,"GetEditStatus",t,operation)!.ToString()!;
Check(Status(standard,trackedChip)=="Ready" && Status(localTracked,trackedChip)=="AlreadyApplied", "shop can still upgrade its own standard rental to tracked");
foreach(var foreign in new[]{vendor,vendorTracked})
{
    var encoded=(string)tapeType.GetMethod("Encode",f)!.Invoke(foreign,null)!;
    var loaded=Call(tapeType,"Read",encoded)!;
    foreach(var operation in new[]{rentalChip,trackedChip})
    {
        Check(Status(loaded,operation)=="ThirdPartyRental" && Call(tapeType,"Edit",loaded,operation,Guid.NewGuid())==null &&
            Call(Mod("EditorJob"),"Start",Guid.NewGuid(),loaded,123,operation)==null,"foreign implant blocks rental or tracker installation and overnight work");
    }
    var removed=Call(tapeType,"Edit",loaded,removeChip,Guid.NewGuid())!;
    var content=tapeType.GetProperty("Content",f)!.GetValue(removed)!;
    Check(Status(loaded,removeChip)=="Ready" && !(bool)content.GetType().GetProperty("RentalThirdParty",f)!.GetValue(content)! &&
        Status(removed,rentalChip)=="Ready" && Status(removed,trackedChip)=="Ready","removal clears provenance and allows subsequent shop rental installation");
    Func<string,string> loc=k=>k;
    Func<string,int,string> credits=(_,d)=>d.ToString();
    var report=(string[])Call(Mod("ReaderReport"),"DetailLines",loaded,loc,credits)!;
    var cleared=(string[])Call(Mod("ReaderReport"),"DetailLines",removed,loc,credits)!;
    Check(report[0].Contains("reader_rental_third_party") && !cleared.Any(x=>x.Contains("reader_rental_third_party")),"reader prominently warns only for a third-party implant");
}
Call(leases,"RecordSale",vendor,Empty("StoreClient"),100,100,null);
Check(Read(leaseKey)=="","supplier sale cannot create a new contract");
foreach (var t in new[] {standard,vendor})
{
    var state = (string)tapeType.GetMethod("Encode",f)!.Invoke(t,null)!;
    var json = JsonSerializer.Serialize(new[]{new {Id=id, TapeState=state, Value=100, Risk=100, Sold=14, Term=3, Roll=88, PaidDays=1, NotedDays=1}});
    Set(leaseKey,json);
    Check(Call(leases,"Read")!=null, "existing rental on media format "+state[0]+" remains valid");
    Call(leases,"Open");
    Call(leases,"DeliverNotices");
    Check(Read(leaseKey)!.Contains(state),"opening preserves existing paid rental on "+state[0]);
}
int Cash() => (int)Game("PlayerStore").GetField("playerCash",f)!.GetValue(store)!;
var legacyVendor = (string)tapeType.GetMethod("Encode",f)!.Invoke(vendor,null)!;
Set(leaseKey,JsonSerializer.Serialize(new[]{new {Id=id, TapeState=legacyVendor, Value=100, Risk=100, Sold=14, Term=3, Roll=88, PaidDays=0, NotedDays=0}}));
Call(leases,"Open"); Call(leases,"Open");
Check(Cash()==10 && Read(leaseKey)!.Contains("\"PaidDays\":1") && Read(leaseKey)!.Contains("\"NotedDays\":0"),"legacy vendor lease paid once in early hook without paper");
Set("advertising_sales_v1",JsonSerializer.Serialize(new[]{new {Id=id,Due=15,Sold=100,LockedCommission=30,Route=0}}));
Call(ads,"PayAtFirstOpening"); Call(ads,"PayAtFirstOpening");
var ledger = Read("advertising_sales_v1")!;
Check(Cash()==40 && ledger.Contains("\"Paid\":true") && ledger.Contains("\"CommissionNoted\":false"),"ad commission paid once with a pending notice");
var held = Empty("GameItemElement");
Game("GameItem").GetField("<parentInventory>k__BackingField",f)!.SetValue(held,Empty("GameGridInventory"));
Check((bool)Call(ads,"TryDeliverDocument",held,null)! == false && !(bool)Game("GameItemElement").GetField("destroyed",f)!.GetValue(held)!,"placed items never destroyed");
var shop = Empty("EmporiumEntry");
Game("EmporiumEntry").GetField("<Instance>k__BackingField",f)!.SetValue(null,shop);
var inventory=Game("GameItem").GetField("<parentInventory>k__BackingField",f)!.GetValue(held)!;
Field(shop,"<invElement>k__BackingField",inventory);
var items=(System.Collections.IList)Activator.CreateInstance(Game("GameGridInventory").GetField("items",f)!.FieldType)!;
items.Add(held);
Field(inventory,"items",items);
var tagSystem=Activator.CreateInstance(Game("TagSystem"))!;
Game("TagSystem").GetMethods(f).Single(m=>m.Name=="EnableTag"&& m.GetParameters()[0].ParameterType==typeof(string)).Invoke(tagSystem,new object[]{"IS_OWNED_TAG"});
Game("GameItem").GetField("<modifiedState>k__BackingField",f)!.SetValue(held,tagSystem);
var moved = leases.GetNestedTypes(f).SelectMany(t=>t.GetMethods(f)).Single(m=>m.Name.Contains("g__OnMoved|"));
object Build(Type t) {
    var c = RuntimeHelpers.GetUninitializedObject(t);
    foreach(var field in t.GetFields(f)) field.SetValue(c,field.Name switch {
       "id"=>id, "shop"=>shop, "store"=>store, "returnedItem"=>held, "run"=>"current",
       _ when field.Name.StartsWith("CS$") => Build(field.FieldType), _=>null});
    return c;
}
var closure=Build(moved.DeclaringType!);
var onSlot = Game("GameItemFunc").GetProperty("onSlotAddItemFunc",f)!;
var callback = moved.CreateDelegate(onSlot.PropertyType,closure);
onSlot.SetValue(held,callback);
Field(store,"runID","other");
callback.DynamicInvoke(held,inventory,null);
Check(onSlot.GetValue(held)!=null && !Read(leaseKey)!.Contains("\"Collected\":true"),"foreign run ignored");
Field(store,"runID","current");
var leaseBefore = Read(leaseKey)!;
Set(leaseKey,"[null]"); callback.DynamicInvoke(held,inventory,null);
Check(onSlot.GetValue(held)!=null && Read(leaseKey)=="[null]","bad ledger retained and return callback retryable");
Set(leaseKey,leaseBefore); callback.DynamicInvoke(held,inventory,null);
Check(onSlot.GetValue(held)==null && Read(leaseKey)!.Contains("\"Collected\":true"),"native inventory collection persisted and callback removed");
Field(shop,"lastAllItemsCount",-1);
for (int i=0;i<100;i++) ((Delegate?)onSlot.GetValue(held))?.DynamicInvoke(held,inventory,null);
Check(onSlot.GetValue(held)==null,"100 further slot events do not query native inventory");
Call(ads,"Disable"); Call(leases,"Disable"); Call(complaints,"Disable");
Check(Subscribers("Early").Length==0 && Subscribers("Late").Length==0,"hooks cleanly removed");
var check = Mod("RentalCheckout+CheckFraud");
void CheckFraud(bool run) {
    object?[] state={null};
    Call(check,"Prefix",state);
    try {
        if(run) Call(check,"MarkEntered");
        Call(check,"Postfix",store,state[0]);
    } finally { Call(check,"Finalizer",state); }
}
int Vanilla() => (int)Game("SecData").GetField("badChemTrackerFraud",f)!.GetValue(sec)!;
var sale = Mod("RentalCheckout+Sale").GetConstructors(f).Single().Invoke(new object?[]{held,vendor,0,true,null});
Mod("RentalCheckout").GetField("active",f)!.SetValue(null,sale);
var buyer = Empty("StoreClient");
Field(buyer,"clientFaction","CUSTOMER");
Call(Mod("RentalCheckout+Sold"),"Postfix",held,buyer,100);
Call(Mod("RentalCheckout+Sold"),"Postfix",held,buyer,100);
Check(Read(fraudKey)=="100" && Vanilla()==250, "false label on vendor media recorded once on confirmed sale only");
CheckFraud(true);
Check(Vanilla()==250 && Read(fraudKey)=="100" && crimes.Count==0,"vanilla 250 and mod 100 stay independent");
Set(fraudKey,"662"); CheckFraud(false);
Check(Vanilla()==250 && Read(fraudKey)=="662" && crimes.Count==0,"cancelled original skips fraud");
object?[] interrupted={null};
Call(check,"Prefix",interrupted);
Call(check,"MarkEntered");
Call(check,"Postfix",store,null); // Nested call vetoed before its prefix.
CheckFraud(false);                 // Nested call vetoed after its prefix.
Call(check,"Finalizer",interrupted); // Outer original threw before returning.
CheckFraud(false);
Check(Read(fraudKey)=="662" && crimes.Count==0,"nested vetoes and interrupted checks preserve pending fraud");
CheckFraud(true); CheckFraud(true);
Check(Vanilla()==250 && Read(fraudKey)=="62" && crimes.Single()=="FRAUD" && amounts.Single()==2,"real SecData.CommitCrime once, two units, remainder 62");

const string settlementKey = "tape_rental_settlement_v1";
Field(store,"contrabandFinePercentage",25);
var black = Call(Mod("RecordingContent"),"Read","robbery","","noise",Enum.Parse(Mod("EditKind"),"None"),
    true,false,750,2,Enum.Parse(Mod("RentalMode"),"None"),false)!;
object Edit(object tape,string kind) => Call(tapeType,"Edit",tape,Enum.Parse(Mod("EditKind"),kind),Guid.NewGuid())!;
var tracked = Edit(Edit(Call(tapeType,"Raw",Guid.NewGuid(),3,black)!,"RoughCut"),"TrackedRental");
var masked = Edit(tracked,"Mosaic");
string Contract(object disc) => JsonSerializer.Serialize(new[]{new{
    Id=id,TapeState=(string)tapeType.GetMethod("Encode",f)!.Invoke(disc,null)!,Value=650,Risk=650,
    Sold=10,Term=7,Roll=0,Tracked=true,PaidDays=3,NotedDays=3
}});
string Visit(int day=15)
{
    var lease = ((System.Collections.IList)Call(leases,"Read")!)[0]!;
    return lease.GetType().GetMethod("DueVisit",f)!.Invoke(lease,new object[]{day})!.ToString()!;
}
bool Settle() => (bool)Call(leases,"SettleCash",Call(leases,"Read")!,15,store)!;
Field(store,"playerCash",2000);
Set(leaseKey,Contract(masked));
Check(Visit(14)=="None" && Visit()=="Security" && Settle() && Settle() && Cash()==2000 &&
    Read(leaseKey)==Contract(masked),"masked tracked default returns via Security with no fine or seizure even after reload");
Set(leaseKey,Contract(tracked));
Check(Visit()=="Confiscation" && Settle() && Settle() && Cash()==1838 &&
    Read(leaseKey)!.Contains("\"SeizureReputationDue\":3"),"unmasked tracked default still posts one fine and reputation loss");

var journal = JsonSerializer.Serialize(new{Before=2000,After=1838,Changes=new[]{new{Id=id,PaidDays=0,Fine=162,Reputation=3}}});
Set(leaseKey,Contract(masked));
Set(settlementKey,journal);
Field(store,"playerCash",1900);
Check(!Settle() && Visit()=="None" && Cash()==1900 && Read(settlementKey)==journal && Read(leaseKey)==Contract(masked),
    "ambiguous legacy seizure holds the masked tape and preserves the checkpoint");
Field(store,"playerCash",2000);
Check(Settle() && Visit()=="Security" && Cash()==2000 && Read(settlementKey)=="",
    "legacy pre-debit save cancels the masked fine and permits return");
Set(settlementKey,journal);
Field(store,"playerCash",1838);
Check(Settle() && Settle() && Visit()=="Confiscation" && Cash()==1838 && Read(settlementKey)=="" &&
    Read(leaseKey)!.Contains("\"SeizurePosted\":true") && Read(leaseKey)!.Contains("\"SeizureReputationDue\":3"),
    "legacy post-debit save resumes the masked seizure without a duplicate fine or return");
Set(leaseKey,Read(leaseKey)!.Replace("\"SeizureReputationDue\":3","\"SeizureReputationDue\":0"));
Check(Settle() && Visit()=="Confiscation" && Cash()==1838 && Read(leaseKey)!.Contains("\"SeizureNoted\":false"),
    "legacy paid masked seizure awaiting its receipt is still recognized");
Set(leaseKey,Read(leaseKey)!.Replace("\"SeizureNoted\":false","\"SeizureNoted\":true"));
var settled = (System.Collections.IList)Call(leases,"Read")!;
Call(leases,"Prune",settled,15);
Check(settled.Count==1 && Cash()==1838,"completed seizure is retained until dismissed");
Call(leases,"Enable",(object?)null);
Check((bool)Call(leases,"Dismiss",id)! && Read(leaseKey)=="" && Cash()==1838,"dismissed completed seizure retires without another fine");
Call(leases,"Disable");

// Replay the two independently rolled visit outcomes after native SellItem.
// The game draws Unity random numbers before these records are persisted.
void CheckJointComplaints()
{
    const string adKey = "advertising_sales_v1";
    string lower = (string)Game("StoreClient").GetField("FACTION_LOWER",f)!.GetValue(null)!;
    var checkout = Mod("RentalCheckout");
    var slot = checkout.GetField("active",f)!;
    var visit = Empty("StoreClientInstance");
    Field(visit,"storeClient",buyer);
    Field(store,"currentClientInstance",visit);
    Field(buyer,"clientFaction",lower);
    Call(ads,"Enable",(object?)null);
    string current = (string)Call(checkout,"ComplaintIdFor",held)!;
    var later = Mod("RentalCheckout+Sale").GetConstructors(f).Single().Invoke(new object?[]{held,vendor,0,true,sale});
    slot.SetValue(null,later);
    string next = (string)Call(checkout,"ComplaintIdFor",held)!;
    Call(Mod("RentalCheckout+SaleScope"),"Finalizer",later);
    Check(current != next && Guid.TryParseExact(current,"N",out _) && Call(checkout,"ComplaintIdFor",Empty("GameItemElement"))==null &&
        (string)Call(checkout,"ComplaintIdFor",held)! == current,"one refund ID per checkout, including nested resale of the same disc");
    Call(Mod("RentalCheckout+SaleScope"),"Finalizer",sale);
    Check(Call(checkout,"ComplaintIdFor",held)==null,"checkout ID is not retained after sale");
    Set(adKey,"");
    var route=Enum.Parse(Mod("ComplaintRoute"),"ReturnVisit");
    Field(station,"dayCounter",14);
    Call(ads,"RecordCounterSale",300,lower,route,current);
    Field(station,"dayCounter",15);
    string ad = Read(adKey)!;
    string Label(string receipt,bool noted=false,bool needsVisit=true,bool checkAd=true) =>
        JsonSerializer.Serialize(new[]{new {Id=receipt,Day=15,Price=300,NeedsVisit=needsVisit,Noted=noted,CheckAd=checkAd}});
    var warned=(HashSet<string>)helper.GetField("warnedLocalizationKeys",f)!.GetValue(null)!;
    foreach(string key in new[]{"ad_complaint_unresolved","ad_complaint_refunded"}) warned.Add(modId+":"+key);
    void RentalReply(string receipt)
    {
        var choice=Activator.CreateInstance(Game("Dialogue"))!;
        try { Call(complaints,"End",choice,buyer,receipt,true); }
        catch(TargetInvocationException e) when (e.InnerException is NullReferenceException ex &&
            ex.TargetSite?.DeclaringType==Game("RichTextBuilder") && ex.TargetSite.Name=="Add") { }
        Check(Game("Dialogue").GetField("nextDialogue",f)!.GetValue(choice)!=null,"complaint can close without a Unity canvas");
    }
    bool Resolve(bool pay=true) => (bool)Call(ads,"Resolve",buyer,current,pay)!;
    bool Joint(string raw)
    {
        var returns=(System.Collections.IDictionary)Call(ads,"ReturnVisits")!;
        var candidate=((System.Collections.IList)Call(complaints,"Parse",raw)!)[0]!;
        var receipt=returns[current]!;
        return (bool)receipt.GetType().GetMethod("JointVisit",f)!.Invoke(receipt,new[]{candidate})!;
    }
    string label=Label(current);
    Check(Joint(label) && !Joint(Label(next)) && !Joint(Label(current,needsVisit:false)) &&
        !Joint(Label(current,checkAd:false)) && !Joint(label.Replace(":300",":301")) && !Joint(label.Replace(":15",":16")),
        "one combined visit only for two matching checkout IDs, prices, dates and visit routes");
    Set(complaintKey,label);
    Field(store,"playerCash",299);
    Check(!Resolve() && Read(adKey)==ad && Read(complaintKey)==label && Cash()==299,"insufficient cash retains both pending complaints");
    Field(store,"playerCash",1000);
    Check(Resolve() && !Resolve() && Cash()==700 && Read(adKey)!.Contains("\"Resolved\":true") &&
        Read(complaintKey)!.Contains("\"Settled\":true") && Read(complaintKey)!.Contains("\"Noted\":false"),
        "ad refund settles both records once and preserves the undelivered rental reputation notice");
    RentalReply(current);
    Set("ad_last_open_day","14");
    Call(ads,"PayAtFirstOpening"); Call(ads,"PayAtFirstOpening");
    Check(Cash()==790 && Read(adKey)!.Contains("\"Paid\":true"),"stale rental choice cannot charge again and commission still posts exactly once");
    string paid=ad.Replace("\"Paid\":false","\"Paid\":true").Replace("\"CommissionNoted\":false","\"CommissionNoted\":true");
    Set(adKey,paid);
    Set(complaintKey,Label(current,true));
    Field(store,"playerCash",1000);
    RentalReply(current);
    Check(!Resolve() && Read(adKey)=="" && Read(complaintKey)=="[]" && Cash()==700,"rental callback first also commits and prunes both rows only once");
    Set(adKey,paid);
    Set(complaintKey,Label(next,true));
    Field(store,"playerCash",1000);
    Check(Resolve() && Read(complaintKey)==Label(next,true),"same price and day on a second checkout do not merge");
    RentalReply(next);
    Check(Cash()==400,"different checkout remains refundable");
    Set(adKey,paid);
    Set(complaintKey,Label(current,needsVisit:false));
    Field(store,"playerCash",1000);
    Check(Resolve() && Cash()==700 && Read(complaintKey)==Label(current,needsVisit:false),"note-only rental complaint remains independent");
    Set(complaintKey,Label(current,true));
    Set(adKey,"[null]");
    RentalReply(current);
    Check(Cash()==700 && Read(complaintKey)==Label(current,true) && Read(adKey)=="[null]","unreadable linked ledger pauses a refund without losing either record");
    Set(complaintKey,"["+row+"]");
    RentalReply(id);
    Check(Cash()==600 && Read(adKey)=="[null]","unlinked legacy refund works even if the advertising ledger is unreadable");
    Set(adKey,paid);
    Set(complaintKey,label);
    var rep=Empty("StoreReputation");
    Field(rep,"factionId",lower);
    Field(rep,"amount",10d);
    Field(rep,"perks",Activator.CreateInstance(Game("StoreReputation").GetField("perks",f)!.FieldType));
    var reps=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Game("StoreReputation")))!;
    reps.Add(rep);
    Field(store,"storeReputations",reps);
    Check(Resolve(false) && !Resolve(false) && Cash()==600 && Read(adKey)=="" &&
        Read(complaintKey)!.Contains("\"Settled\":true") && Read(complaintKey)!.Contains("\"Noted\":false") &&
        (double)Game("StoreReputation").GetField("amount",f)!.GetValue(rep)! == 7d,
        "joint decline applies ad reputation once, leaves the rental notice due and keeps cash unchanged");
    Call(ads,"Disable");
}
CheckJointComplaints();
void CheckGroupedReturns()
{
    Call(leases,"Enable",(object?)null);
    try
    {
        var renter = Empty("StoreClient");
        var identical = Empty("StoreClient");
        foreach (var who in new[]{renter,identical})
        {
            Field(who,"displayName","Customer");
            Field(who,"spriteName","maleScav2");
            Field(who,"clientFaction",Game("StoreClient").GetField("FACTION_LOWER",f)!.GetValue(null));
        }
        var firstVisit = Empty("StoreClientInstance");
        var nextVisit = Empty("StoreClientInstance");
        var repeatBlueprint = Empty("StoreClientInstance");
        Field(firstVisit,"storeClient",renter);
        Field(nextVisit,"storeClient",identical);
        Field(repeatBlueprint,"storeClient",renter);
        object Party(object client,object visit,int term) => Call(leases,"PartyFor",visit,client,15,term)!;
        object? Prop(object x,string key) => x.GetType().GetProperty(key,f)!.GetValue(x);
        var first = Party(renter,firstVisit,2);
        Check(ReferenceEquals(first,Party(renter,firstVisit,7)) && (int)Prop(first,"Term")! == 2,
            "rentals to one current visitor reuse the first term across separate checkout clicks");
        var other = Party(identical,nextVisit,2);
        Check(!Equals(Prop(first,"Id"),Prop(other,"Id")) &&
            !Equals(Prop(first,"Id"),Prop(Party(renter,repeatBlueprint,2),"Id")) &&
            Call(leases,"PartyFor",firstVisit,identical,15,2)==null,
            "the same display name, portrait, faction or even a reused blueprint do not identify a visit");

        var state = (string)tapeType.GetMethod("Encode",f)!.Invoke(standard,null)!;
        string physical = ((Guid)Prop(standard,"Instance")!).ToString("N");
        string NewId() => Guid.NewGuid().ToString("N");
        var trackedTape = Call(tapeType,"Edit",finished,Enum.Parse(Mod("EditKind"),"TrackedRental"),Guid.NewGuid());
        string trackedState = trackedTape == null ? "" : (string)tapeType.GetMethod("Encode",f)!.Invoke(trackedTape,null)!;
        string trackedPhysical = trackedTape == null ? "" : ((Guid)Prop(trackedTape,"Instance")!).ToString("N");
        object Row(string? group, int term=2, bool placed=false, bool collected=false, bool tracked=false) => new {
            Id=NewId(), ReturnGroup=group,
            TapeState=tracked ? trackedState.Replace(trackedPhysical,NewId()) : state.Replace(physical,NewId()),
            Value=100, Risk=tracked ? 900:100, Sold=15, Term=term, Roll=tracked ? 10:88, Placed=placed, Collected=collected,
            Name="Customer", Sprite="maleScav2", Faction=(string)Game("StoreClient").GetField("FACTION_LOWER",f)!.GetValue(null)!,
            Tracked=tracked, LockedDefault=tracked
        };
        var firstId=(string)Prop(first,"Id")!;
        var otherId=(string)Prop(other,"Id")!;
        const string prefix="braindance_expansion.rental_return.";
        var saved = new[]{Row(firstId),Row(firstId),Row(firstId),Row(firstId),Row(otherId),Row(null),Row(null,term:4)};
        Set(leaseKey,JsonSerializer.Serialize(saved));
        System.Collections.IDictionary Groups(int day) =>
            (System.Collections.IDictionary)Call(leases,"ReturnGroups",Call(leases,"Read"),day)!;
        int Count(System.Collections.IDictionary groups,string key) => ((System.Collections.IList)groups[key]!).Count;
        Check(Groups(16).Count==0, "shared renter returns do not appear early");
        var groups=Groups(17);
        Check(groups.Count==3 && Count(groups,prefix+firstId)==4 && Count(groups,prefix+otherId)==1,
            "four same-visit leases generate one logical return alongside independent lookalike and legacy returns");
        var onDue=(System.Collections.IList)groups[prefix+firstId]!;
        Check(onDue.Cast<object>().All(x=>(int)Prop(Prop(x,"Plan")!,"TermDays")! == 2),
            "the saved group UUID maps to unchanged individual rent plans");
        Check(Groups(19).Count==4 && Groups(19).Values.Cast<System.Collections.IList>().Count(x=>x.Count==1)==3,
            "older saves keep their own timing and never merge lookalike tenants");

        var manager=Activator.CreateInstance(Game("StoreClientManager"))!;
        Field(store,"storeClientManager",manager);
        Field(station,"dayCounter",17);
        var listType=groups[prefix+firstId]!.GetType();
        var make=new HeadlessClientFactory(Game("StoreClient"),renter,f);
        var factoryMethod=typeof(HeadlessClientFactory).GetMethod(nameof(HeadlessClientFactory.Create))!
            .MakeGenericMethod(listType,Game("StoreClient"));
        var factory=factoryMethod.CreateDelegate(typeof(Func<,,>).MakeGenericType(listType,typeof(int),Game("StoreClient")),make);
        void Generate()=>Call(leases,"QueueDue",manager,factory);
        var queue=(System.Collections.IList)Game("StoreClientManager").GetMethod("GetClientStack",f)!.Invoke(manager,null)!;
        var unity=Game("EmporiumEntry");
        while(unity.FullName!="UnityEngine.Object") unity=unity.BaseType!;
        var pointer=unity.GetField("m_CachedPtr",f)!;
        pointer.SetValue(shop,(IntPtr)1);
        try { Generate(); Generate(); }
        finally { pointer.SetValue(shop,IntPtr.Zero); }
        Check(queue.Count == 3 && make.Sizes.SequenceEqual(new[]{4,1,1}),"repeated native visitor generation queues one customer per due group");
        var tracker = (System.Collections.IEnumerable)Call(Mod("NativeVisitTracker"),"Pending",manager)!;
        Check(tracker.Cast<string>().Count(x=>x==prefix+firstId)==1,"native pending tracker uses the saved group ID exactly once");

        var target=queue[0]!;
        var returnVisit=Empty("StoreClientInstance");
        Field(returnVisit,"storeClient",target);
        Field(store,"currentClientInstance",returnVisit);
        var outer=Empty("GameGridInventory");
        var inside=Empty("GameGridInventory");
        System.Collections.IList InitGrid(object grid)
        {
            var list=(System.Collections.IList)Activator.CreateInstance(Game("GameGridInventory").GetField("items",f)!.FieldType)!;
            Field(grid,"items",list);
            return list;
        }
        var outsideList=InitGrid(outer);
        var insideList=InitGrid(inside);
        Field(shop,"<frontInvinvElement>k__BackingField",outer);
        Field(shop,"<backInvinvElement>k__BackingField",inside);
        var simulation=new HeadlessReturn(Game("GameItemElement"),Game("GameItem"),Game("TagSystem"),Game("TagState"),outer,inside,outsideList,insideList,f);
        var leaseType=listType.GetGenericArguments()[0];
        var restoreMethod=typeof(HeadlessReturn).GetMethod(nameof(HeadlessReturn.Restore))!.MakeGenericMethod(leaseType,tapeType,Game("GameItem"));
        var restore=restoreMethod.CreateDelegate(typeof(Func<,,>).MakeGenericType(leaseType,tapeType,Game("GameItem")),simulation);
        var placeMethod=typeof(HeadlessReturn).GetMethod(nameof(HeadlessReturn.Place))!.MakeGenericMethod(Game("EmporiumEntry"),Game("GameItem"));
        var place=placeMethod.CreateDelegate(typeof(Func<,,,>).MakeGenericType(Game("EmporiumEntry"),Game("GameItem"),typeof(bool),typeof(bool)),simulation);
        var ids=onDue.Cast<object>().Select(x=>(string)Prop(x,"Id")!).ToArray();
        var route=Enum.Parse(Mod("RentalVisit"),"Customer");
        int Deliver()=> (int)Call(leases,"Deliver",ids,route,true,target,restore,place)!;
        pointer.SetValue(shop,(IntPtr)1);
        try
        {
            simulation.OutsideCapacity=1; simulation.InsideCapacity=1;
            Field(shop,"lastAllItemsCount",0);

            var delivered=Deliver();

            Check(delivered==2 && outsideList.Count==1 && insideList.Count==1 && simulation.Spawned==4,
                "one visitor places what fits on the outside counter plus saved overflow");
            Check(((System.Collections.IList)Call(leases,"Read")!).Cast<object>().Count(x=>(bool)Prop(x,"Placed")!)==2 &&
                ((System.Collections.IList)Call(leases,"Read")!).Cast<object>().Count(x=>(bool)Prop(x,"Collected")!)==1 &&
                simulation.Discarded==2, "only successful returns persist and only unplaced temporary items are destroyed");
            Check(Deliver()==2 && outsideList.Count==1 && insideList.Count==1, "replaying dialogue does not duplicate already-placed discs");
            Check(Groups(18)[prefix+firstId] is System.Collections.IList group &&
                group.Cast<object>().Count(x=>!(bool)Prop(x,"Placed")!)==2,"only two undelivered leases need an actual placement retry");
            queue.Clear();
            Field(store,"currentClientInstance",nextVisit);
            Field(station,"dayCounter",18);
            make.Sizes.Clear();
            Generate();
            Check(make.Sizes.First()==2,"next-day native queue excludes returned discs even while one remains on the outer counter");
            simulation.OutsideCapacity=3;
            Field(store,"currentClientInstance",returnVisit);
            Check(Deliver()==4 && outsideList.Count==3 && insideList.Count==1 &&
                Deliver()==4 && outsideList.Count==3 && insideList.Count==1, "retry returns the exact remaining discs and cannot duplicate on replay");
        }
        finally { pointer.SetValue(shop,IntPtr.Zero); }
        Set(leaseKey,JsonSerializer.Serialize(new[]{Row(firstId,term:5),Row(firstId,term:5,tracked:true)}));
        groups=Groups(20);
        Check(groups.Count==2 && Count(groups,prefix+firstId)==1 &&
            Count(groups,"braindance_expansion.rental_security_return."+firstId)==1,
            "security recoveries do not merge into the renter’s return");
    }
    finally { Call(leases,"Disable"); }
}
CheckGroupedReturns();
Console.WriteLine("Passed " + passed);

sealed class HeadlessClientFactory(Type clientType, object template, BindingFlags flags)
{
    public readonly List<int> Sizes = new();
    // Substitute only the dialogue-bearing factory; StoreClientManager.TryAddClient
    // and NativeVisitTracker are the shipped/native implementations.
    public TClient Create<TRows,TClient>(TRows rows,int _)
    {
        Sizes.Add(((System.Collections.IList)(object)rows!).Count);
        var client=Activator.CreateInstance(clientType)!;
        foreach(var name in new[]{"displayName","spriteName","clientFaction"})
        {
            var field=clientType.GetField(name,flags)!;
            field.SetValue(client,field.GetValue(template));
        }
        clientType.GetField("identifier",flags)!.SetValue(client,"braindance_expansion.rental_return");
        clientType.GetField("cooldown",flags)!.SetValue(client,0);
        return (TClient)client;
    }
}
sealed class HeadlessReturn(Type element, Type itemType, Type tagSystem, Type tagType, object outside, object inside,
    System.Collections.IList outsideList,System.Collections.IList insideList,BindingFlags flags)
{
    public int OutsideCapacity,InsideCapacity,Spawned,Discarded;
    private Type? disposableType;

    public TItem Restore<TLease,TTape,TItem>(TLease row,TTape _)
    {
        if (disposableType == null)
        {
            var asm=System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("RentalHeadlessItem"),
                System.Reflection.Emit.AssemblyBuilderAccess.Run);
            var b=asm.DefineDynamicModule("main").DefineType("RentalItem",TypeAttributes.Public,element);
            var parent=element.GetConstructors(flags).First();
            var ctor=b.DefineConstructor(MethodAttributes.Public,CallingConventions.Standard,parent.GetParameters().Select(p=>p.ParameterType).ToArray());
            var ctorIL=ctor.GetILGenerator();
            ctorIL.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
            for(int i=1;i<=parent.GetParameters().Length;i++) ctorIL.Emit(System.Reflection.Emit.OpCodes.Ldarg,i);
            ctorIL.Emit(System.Reflection.Emit.OpCodes.Call,parent);
            ctorIL.Emit(System.Reflection.Emit.OpCodes.Ret);
            var destroyed=b.DefineField("OnDestroyed",typeof(Action),FieldAttributes.Public);
            var d=b.DefineMethod("Destroy",MethodAttributes.Public|MethodAttributes.Virtual,typeof(void),Type.EmptyTypes);
            var il=d.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
            il.Emit(System.Reflection.Emit.OpCodes.Ldfld,destroyed);
            il.Emit(System.Reflection.Emit.OpCodes.Callvirt,typeof(Action).GetMethod("Invoke")!);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            b.DefineMethodOverride(d,element.GetMethod("Destroy")!);
            disposableType=b.CreateType()!;
        }
        var item=RuntimeHelpers.GetUninitializedObject(disposableType);
        disposableType.GetField("OnDestroyed")!.SetValue(item,(Action)(()=>Discarded++));
        itemType.GetField("<identifier>k__BackingField",flags)!.SetValue(item,"braindance_master_tape");
        itemType.GetField("<unitCount>k__BackingField",flags)!.SetValue(item,1);
        var sys=Activator.CreateInstance(tagSystem)!;
        itemType.GetField("<modifiedState>k__BackingField",flags)!.SetValue(item,sys);
        var dict=(System.Collections.IDictionary)tagSystem.GetProperty("dict",flags)!.GetValue(sys)!;
        void Tag(string key,string? value)
        {
            var tag=Activator.CreateInstance(tagType,key,key)!;
            tagType.GetMethod("SetEnabled",flags)!.Invoke(tag,[true]);
            if(value!=null) tagType.GetMethod("SetString",flags)!.Invoke(tag,[value]);
            dict[key]=tag;
        }
        Tag("IS_OWNED_TAG",null);
        Tag("braindance_expansion.tape_v1", (string)row!.GetType().GetProperty("TapeState",flags)!.GetValue(row)!);
        Spawned++;
        return (TItem)item;
    }
    public bool Place<TShop,TItem>(TShop _,TItem item,bool grouped)
    {
        object dest;
        if (outsideList.Count < OutsideCapacity) { outsideList.Add(item); dest=outside; }
        else if (grouped && insideList.Count < InsideCapacity) { insideList.Add(item); dest=inside; }
        else return false;
        itemType.GetField("<parentInventory>k__BackingField",flags)!.SetValue(item,dest);
        return true;
    }
}