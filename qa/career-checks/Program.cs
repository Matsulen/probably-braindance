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

object Field(object o,string name) => o.GetType().GetField(name,flags)!.GetValue(o)!;
var store=Un(N("PlayerStore"));
N("PlayerStore").GetField("instance",flags)!.SetValue(null,store);
var nu=N("NetworkUpgrade");
var service=M("CashOnlyEditorService"); 
string Key(string name)=>(string) service.GetField(name,flags)!.GetRawConstantValue()!;
var apprentice=Key("ApprenticeId");
var editor=Key("EditorId");
var license=Key("CopyLicenseId");
string Actor(string name)=>(string)M("ActorAppointments").GetField(name,flags)!.GetRawConstantValue()!;
var upper=Actor("UpperId");
var dark=Actor("DarkId");
var spec=N("SpecialistHelper");
var groups=(IDictionary)spec.GetField("UpgradeGroups",flags)!.GetValue(null)!;
var owners=(IDictionary)spec.GetField("GroupOwners",flags)!.GetValue(null)!;
var group=Key("EditingGroup");
var initialGroups=groups.Count;
var initialOwners=owners.Count;
int Outside()=>(int)Apply(spec,"CountOutsideGroupsOpened",null)!;
bool Own()=>(bool)Apply(spec,"IsOwnGroup",null,group)!;
int Percent(string id)=>(int)Apply(spec,"GetPricePercent",null,id)!;
var perks=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StartingPerk")))!;
var specialist=Un(N("StartingPerk")); Set(specialist,"id","specialist");
void Setup(string scenario)
{
    Set(store,"startScenarioId",scenario);
    Set(store,"startType",Enum.Parse(N("NewGameData+StartType"),scenario=="apprentice"?"APPRENTICE":"MODDED"));
    Set(store,"startingPerks",perks);
    Set(store,"storeReputations",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreReputation"))));
    Set(store,"difficultyId","normal");
}
Setup("apprentice");
var dict=(IDictionary)Apply(nu,"InitUpgradeDict",null)!;
int Cost(string id)=>(int)Apply(nu,"GetCost",dict[id]!)!;
Static("Balance","Load",File.ReadAllText(Path.Combine(Path.GetDirectoryName(args[1])!,"Config","Balance.cfg")),null);
Set(store,"networkUpgrade",dict);
object Legacy(string key, bool bought, int cost, string? pre = null)
{
    var x=Activator.CreateInstance(nu,flags,null,new object[]{key},null)!;
    Set(x,"cost",cost);
    Set(x,"state",bought ? 2 : 1);
    if(pre!=null) ((List<string>)Field(x,"prerequisite")).Add(pre);
    dict[key]=x;
    return x;
}
var olded=Legacy(editor,args.Contains("purchased"),4500);
var oldup=Legacy(upper,false,3500,editor);
var olddk=Legacy(dark,false,5000,upper);
Check((bool)Read(oldup.GetType(),"IsClass"),"native runtime setup");
Static("CashOnlyEditorService","EnsureReadyAndDeliver");
Check(dict.Contains(apprentice),"the existing runtime receives an apprentice upgrade");
var definitions=Apply(nu,"GetDefinitionsInOrder",null)!;
var tabs=(IList)Apply(N("NetworkUpgradeLayout"),"Build",null,definitions)!;
var rows=(IList)Field(tabs[0]!,"cards");
var ourCard=rows.Cast<object>().Single(card=>Field(card,"subtitle").Equals(Key("EditingGroup")));
var cells=(IList)Field(ourCard,"cells");
var order=new[]{apprentice,upper,dark,editor,license};
var desired=new[]{"0,0,True","0,1,True","0,2,False","1,0,True","1,1,False"};
foreach(var cell in cells)
{
  var id=(string)Field(cell!,"id");
  var position=$"{Field(cell!,"row")},{Field(cell!,"column")},{Field(cell!,"connectorToNext")}";
  Check(position==desired[Array.IndexOf(order,id)],id+" row,column,arrow: "+position);
}
Check(cells.Count==5 && (int)Field(ourCard,"rows")==2,"3+2 positions");
Check((int)Field(oldup,"cost")==500 && (int)Field(olddk,"cost")==800 && (int)Field(dict[apprentice]!,"cost")==400 && (int)Field(dict[license]!,"cost")==800,"refreshed unbought service prices");
Check(((List<string>)Field(oldup,"prerequisite")).SequenceEqual(new[]{apprentice}),"obsolete prerequisite removed");
bool IsUnlocked(string id)=>(bool)Apply(nu,"IsUnlocked",dict[id]!)!;
bool Ready(string id)=>(bool)Apply(nu,"IsHavePrerequisite",dict[id]!)!;
int Data(string key)=>(int)Apply(N("ModHelper"),"GetModDataInt",null,"braindance_expansion",key,0)!;
Check(groups.Count==initialGroups+5 && order.All(id=>Equals(groups[id],group)) && !Own(),
    "all services share one specialist profession without owning it on a vanilla start");
foreach(var (difficulty,full,remaining) in new[]{("cozy",3150,1300),("normal",3150,1300),("hard",4725,1950),("challenge",6300,2600)})
{
    Set(store,"difficultyId",difficulty);
    int unpaid=order.Where(id=>!IsUnlocked(id)).Sum(Cost);
    Check(unpaid==(args.Contains("purchased") ? remaining : full) && order.All(id=>Percent(id)==100),
        "native non-specialist outstanding cost on "+difficulty+": "+unpaid);
}
Set(store,"difficultyId","normal");
perks.Add(specialist);
if(args.Contains("purchased")){
  Check((int)Field(olded,"cost")==4500 && Outside()==1 && order.All(id=>Percent(id)==100) &&
      Percent("RETIRED_FARMER")==300,"legacy paid price and single outside group survive automatic apprentice grant");
} else {
  Check(Outside()==0 && order.All(id=>Percent(id)==200) && Cost(apprentice)==800 && Cost(editor)==1300,
      "either entry can be the first specialist purchase");
  Set(store,"difficultyId","hard");
  Check(Cost(apprentice)==1200 && Cost(editor)==1950,"specialist multiplier stacks with vanilla difficulty");
  Set(store,"difficultyId","normal");
  Set(dict["RETIRED_FARMER"]!,"state",2);
  Check(Cost(apprentice)==1200 && Cost(editor)==1950 && Percent("PLANT_DNA")==100,
      "prior farming purchase raises only the first price of the new profession");
  Set(dict["RETIRED_FARMER"]!,"state",1);
}
if(args.Contains("purchased")){
  Check(IsUnlocked(apprentice)&&IsUnlocked(editor)&&IsUnlocked(license)&&Ready(upper)&&!Ready(dark),"legacy editor silently receives the apprentice rank");
  Check(Data("apprentice_kit_v1")==0&&Data("editor_service_equipment_v2")==0,"no current gift granted in legacy saves");
} else {
  Check(!IsUnlocked(apprentice)&&!IsUnlocked(editor)&&!IsUnlocked(license)&&!Ready(license)&&!Ready(upper)&&!Ready(dark),"neither service previously unlocked");
  Check((int)Field(olded,"cost")==650,"unbought editor refreshes");
  Apply(nu,"Unlock",olded);
  Check(Cost(apprentice)==400 && Percent(upper)==100 && Outside()==1,
      "buying the independent editor first removes apprentice premium without granting it");
  Check(Data("editor_service_equipment_v2")==3&&Data("apprentice_kit_v1")==0,"new editor callback on pre-existing runtime");
  Static("CashOnlyEditorService","EnsureReadyAndDeliver");
  Check(!Ready(upper) && Ready(license) && !IsUnlocked(license),"new editor enables but does not grant license");
  Apply(nu,"Unlock",dict[license]);
  Static("CashOnlyEditorService","EnsureReadyAndDeliver");
  Check(IsUnlocked(license),"purchased license survives refresh");
  Apply(nu,"Unlock",dict[apprentice]);
  Check(Data("apprentice_kit_v1")>0,"new apprentice callback grants kit entitlement");
}
Check(Ready(upper),"apprentice prerequisite satisfied");
Apply(nu,"Unlock",oldup);
Check(Ready(dark),"upper actor now opens dark service");
Check(Outside()==1 && order.All(id=>Percent(id)==100) && Percent("RETIRED_CHEMIST")==300,
    "apprentice, editor and upper actor count once toward the next profession");

// Recreate separate saves in the same process. MODDED alone must not confer ownership.
void LoadRun(string scenario)
{
    store=Un(N("PlayerStore"));
    N("PlayerStore").GetField("instance",flags)!.SetValue(null,store);
    Setup(scenario);
    dict=(IDictionary)Apply(nu,"InitUpgradeDict",null)!;
    Set(store,"networkUpgrade",dict);
}
void Refresh()=>Static("CashOnlyEditorService","EnsureReadyAndDeliver");
var shopId=(string)M("BraindanceSpecialization").GetField("Id",flags)!.GetRawConstantValue()!;
LoadRun(shopId);
Refresh();
Check(Own() && Outside()==0 && order.All(id=>Percent(id)==100) && !IsUnlocked(apprentice),
    "legacy shop is the home profession even without a saved apprentice kit");
Apply(N("ModHelper"),"SetModDataInt",null,"braindance_expansion","apprentice_kit_v1",513);
Refresh();Refresh();
Check(IsUnlocked(apprentice) && Cost(editor)==650 && Outside()==0 && Percent("RETIRED_FARMER")==200 &&
    Data("apprentice_kit_v1")==513,"shop starter kit never increases the first outside price or duplicates pending gifts");
LoadRun("another_mod.shop");
Refresh();
Check(!Own() && Percent(apprentice)==200 && Outside()==0,"unrelated MODDED run does not inherit shop exemption");
Apply(nu,"Unlock",dict[apprentice]);
Refresh();
Check(!Own() && Outside()==1 && Percent(editor)==100 && Percent(upper)==100 && !IsUnlocked(editor),
    "paid apprentice unlock removes editor premium but does not confer profession ownership");
// Saves from the old version have no migration marker, including those with delivered editor equipment.
LoadRun("apprentice");
Set(dict.Contains(editor) ? dict[editor]! : Legacy(editor,true,2000),"state",2);
Apply(N("ModHelper"),"SetModDataInt",null,"braindance_expansion","editor_service_equipment_v2",4);
Set(store,"playerCash",3210); Set(store,"wildFavor",400);
Refresh();Refresh();
Check(IsUnlocked(license) && (int)Field(store,"playerCash")==3210 && (int)Field(store,"wildFavor")==400 && Data("copy_license_migration_v1")==2,"old editor automatically inherits license without payment or gifts");
LoadRun("apprentice"); Refresh();
Apply(nu,"Unlock",dict[editor]); Refresh(); Refresh();
Check(!IsUnlocked(license) && Ready(license) && Data("copy_license_migration_v1")==1,"new editor never inherits license across repeat registration");
foreach(var saved in order)
{
    LoadRun("apprentice");
    Set(dict[saved]!,"state",2);
    Set(dict[saved]!,"cost",4321);
    Set(dict[saved]!,"cooldownCurrent",3);
    Set(store,"playerCash",3210);Set(store,"wildFavor",400);
    if(saved==editor) Apply(N("ModHelper"),"SetModDataInt",null,"braindance_expansion","editor_service_equipment_v2",4);
    Refresh();Refresh();
    Check(Outside()==1 && order.All(id=>Percent(id)==100) && IsUnlocked(saved) &&
        (int)Field(dict[saved]!,"cost")==4321 && (int)Field(dict[saved]!,"cooldownCurrent")==3 &&
        (int)Field(store,"playerCash")==3210 && (int)Field(store,"wildFavor")==400 &&
        Data("apprentice_kit_v1")==0 && (saved==apprentice || !IsUnlocked(apprentice)),
        "reloading one paid service preserves funds, cooldown, entitlement and group: "+saved);
}
{
    var station=Un(N("StoreStation"));
    N("StoreStation").GetField("instance",flags)!.SetValue(null,station);
    M("ActorAppointments").GetField("enabled",flags)!.SetValue(null,true);
    bool BlackBuyerUnlocked() => (bool)M("BlackBuyerOpening").GetProperty("IsUnlocked",flags)!.GetValue(null)!;
    LoadRun("apprentice");
    Refresh();
    Check(!BlackBuyerUnlocked(),"new shop does not unlock natural black braindance buyers");
    Set(dict[editor]!,"state",2);
    Check(!BlackBuyerUnlocked(),"formal editor alone no longer unlocks natural black braindance buyers");
    Set(dict[editor]!,"state",1);
    Set(dict[apprentice]!,"state",2);
    Set(dict[upper]!,"state",2);
    Check(!BlackBuyerUnlocked(),"upper performer alone does not unlock natural black braindance buyers");
    Set(dict[dark]!,"state",2);
    Check(BlackBuyerUnlocked() && !IsUnlocked(editor),"existing dark performer entitlement unlocks natural black buyers without formal editor");
}
LoadRun(shopId);
Refresh();
Static("CashOnlyEditorService","Disable");
Check(groups.Count==initialGroups && owners.Count==initialOwners && order.All(id=>!groups.Contains(id)) &&
    !owners.Contains(group),"disable removes only owned specialist bindings");
groups[upper]="other_mod.group";
Refresh();
Check(Equals(groups[upper],"other_mod.group"),"do not overwrite a foreign mapping");
groups[editor]="other_mod.override";
var replacement=Array.CreateInstance(N("NewGameData+StartType"),0);
owners[group]=replacement;
Static("CashOnlyEditorService","Disable");
Check(Equals(groups[editor],"other_mod.override") && Equals(groups[upper],"other_mod.group") &&
    ReferenceEquals(owners[group],replacement),"foreign additions and replacements survive cleanup");
Console.WriteLine(passed+" total");

