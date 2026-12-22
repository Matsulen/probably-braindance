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
Check(settled.Count==0 && Cash()==1838,"completed legacy seizure is pruned after its receipt");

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
Console.WriteLine("Passed " + passed);
