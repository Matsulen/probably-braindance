using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Collections;
using System.Linq.Expressions;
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
object Slot(object? current=null) { var slot=Un(N("GameSlotInventory")); Set(slot,"currentItem",current); return slot; }
void AttachChipSlots(object editor, object primary)
{
    var slots=Array.CreateInstance(N("GameSlotInventory"),3);
    slots.SetValue(primary,0); slots.SetValue(Slot(),1); slots.SetValue(Slot(),2);
    Set(editor,"chipSlots",slots);
}
object Grid() { var grid=Un(N("GameGridInventory")); Set(grid,"items",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))); N("TagSystem").GetField("<dict>k__BackingField",flags)!.SetValue(grid,Activator.CreateInstance(N("TagSystem").GetProperty("dict",flags)!.PropertyType));return grid; }
IList Contents(object grid)=>(IList)N("GameGridInventory").GetField("items",flags)!.GetValue(grid)!;
object DiscGrid(int rows=3) {
    var grid=Grid();
    var gridShape=Activator.CreateInstance(N("GridShapeBuilder"),2,rows)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",gridShape,(byte)0);
    Apply(N("GridShapeBuilder"),"SetDataOutside",gridShape,(byte)1);
    Set(grid,"inventoryShape",Apply(N("GridShapeBuilder"),"Build",gridShape));
    return grid;
}
void Put(object grid, object it) {
    Set(it,"parentInventory",grid);
    Contents(grid).Add(it);
}
void InstallStaticRule(string type,int index,object slot) {
    var owner=M(type).GetNestedType("<>c",flags)!;
    var pred=owner.GetMethods(flags).Where(x=>x.Name.StartsWith("<.ctor>") && x.ReturnType==typeof(bool) && x.GetParameters().Length==2).OrderBy(x=>x.MetadataToken).ElementAt(index);
    var prop=N("GameSlotInventory").GetProperty("mayInventoryAddItemFunc",flags)!;
    Set(slot,"mayInventoryAddItemFunc",pred.CreateDelegate(prop.PropertyType,owner.GetField("<>9",flags)!.GetValue(null)));
}
bool Accept(string type,int index,object item,object? current=null) {
    var slot=Slot(current);
    InstallStaticRule(type,index,slot);
    return (bool)Apply(N("GameSlotInventory"),"MayHaveValidInventorySlot",slot,item)!;
}
const string chipId="braindance_edit_chip_test", masterId="braindance_master_tape", blankId="braindance_carrier";
var source=Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3);
var blank=Static("Tape","Blank",Guid.NewGuid());
var cutId=(string)M("EditorCommerceRules").GetField("RoughCutChipId",flags)!.GetRawConstantValue()!;
var rawMaster=Static("Tape","Raw",Guid.NewGuid(),3,null);
object Disc(string id,object tape,bool owned) {
    var it=Item(id,owned);
    var footprint=Activator.CreateInstance(N("GridShapeBuilder"),2,1)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",footprint,(byte)1);
    var built=Apply(N("GridShapeBuilder"),"Build",footprint)!;
    Set(it,"shape",built); Set(it,"modifiedShape",built);
    Tag(it,"braindance_expansion.tape_v1",Apply(M("Tape"),"Encode",tape)!);
    return it;
}
foreach(var owned in new[]{false,true}) {
    var chip=Item(chipId,owned);
    var tape=Disc(masterId,source,owned);
    var rawBlank=Disc(blankId,blank,owned);
    Check((bool)Static("BraindanceStorage","Accepts",chip)==owned,"box ownership "+owned);
    Check(Accept("OvernightEditor",0,chip)==owned,"editor chip ownership "+owned);
    Check(Accept("OvernightEditor",1,tape)==owned,"editor tape ownership "+owned);
    Check(!Accept("OvernightEditor",0,Item(cutId,owned)) &&
          !Accept("OvernightEditor",1,Disc(masterId,rawMaster,owned)),"editor refuses new rough-cut inputs "+owned);
    Check(Accept("Duplicator",0,tape)==owned,"source ownership "+owned);
    Check(!Accept("Duplicator",0,rawBlank),"reject blank as source "+owned);
    Check(!Accept("OvernightEditor",1,rawBlank),"reject blank as editor input "+owned);
}
var residentMaster=Disc(masterId,rawMaster,true);
var residentCut=Item(cutId);
Check(Accept("OvernightEditor",0,residentCut,residentCut) && Accept("OvernightEditor",1,residentMaster,residentMaster) &&
      !Accept("OvernightEditor",0,Item(cutId),residentCut) &&
      !Accept("OvernightEditor",1,Disc(masterId,rawMaster,true),residentMaster),
      "editor retains only exact restored master and rough-cut chip until withdrawn");
var machine=Item("braindance_editor");
Tag(machine,"MACHINERY_DRAWN_POWER_BASE",8); Tag(machine,"machinery_drawn_power",8);
var modules=Grid();
int Draw()=> (int)Apply(N("MachineryHelper"),"GetMachinePowerUsage",null,machine)!;
Static("BraindanceMachinePower","Restore",machine,modules,4);
Check(Draw()==4,"restored machine uses power 4 instead of 8");
Tag(machine,"TOTAL_PERCENTAGE_POWER_BONUS_INT",25);
Static("BraindanceMachinePower","Restore",machine,modules,8);
Check(Draw()==6,"restored machine power with module bonus");
var ruleType=N("GameItem").GetProperty("mayInventoryRemoveItemFunc",flags)!.PropertyType;
Delegate Rule(bool allow) => Expression.Lambda(ruleType,Expression.Constant(allow),Expression.Parameter(N("GameItem")),Expression.Parameter(N("GameInventory"))).Compile();
foreach(bool old in new[]{false,true}) foreach(bool replacement in new[]{false,true}) {
    var obj=Item(chipId);
    var prev=Rule(false);
    var next=Rule(true);
    Set(obj,"mayInventoryRemoveItemFunc",prev);
    if(old){Tag(obj,"LOCKED_TAG",true);Tag(obj,"braindance_expansion.input_lock",true);}
    Static("BraindanceWorkLocks","Lock",obj);
    if(old)Apply(N("GeneralHelper"),"LoadLockItem",null,obj);
    Static("BraindanceWorkLocks","Lock",obj);
    if(replacement)Set(obj,"mayInventoryRemoveItemFunc",next);
    Static("BraindanceWorkLocks","Release",obj);
    Check(ReferenceEquals(Read(obj,"mayInventoryRemoveItemFunc"),replacement?next:prev),"restore delegate existing save="+old+" replaced="+replacement);
    Check(!(bool)Apply(N("GeneralHelper"),"IsItemLocked",null,obj)!,"unlock complete");
}
Static("Balance","Load","machines.duplicator.speed=1\nmachines.editor.speed=1",null);
foreach(var kind in new[]{"Duplicator","OvernightEditor"}) {
    var machineClass=M(kind);
    var op=Un(machineClass);
    bool editor=kind=="OvernightEditor";
    var nativeMachine=Item(editor?"braindance_editor":"braindance_duplicator");
    var job=editor?Static("EditorJob","Start",Guid.NewGuid(),source,3,Enum.Parse(M("EditKind"),"Stabilization")):Static("CopyJob","Start",Guid.NewGuid(),source,blank);
    if(editor)job=Apply(M("EditorJob"),"AdvanceNight",job)!;
    var workload=(int)Read(job,"Workload");
    Tag(nativeMachine,(string)machineClass.GetField("JobTag",flags)!.GetRawConstantValue()!,Apply(job.GetType(),"Encode",job)!);
    Tag(nativeMachine,"MACHINE_PROGRESS_CURRENT_TAG",1);
    Tag(nativeMachine,"MACHINE_PROGRESS_TARGET_TAG",workload);
    Set(op,"machine",nativeMachine);
    var held=editor?Slot(Disc(masterId,source,true)):DiscGrid();
    if(!editor)Put(held,Disc(blankId,blank,true));
    Set(op,editor?"workSlot":"carrierSlot",held);
    var output=Un(M("BraindanceMachineOutput"));
    Set(output,"Grid",Grid());Set(op,"output",output);
    bool CanCancel()=> (bool)Apply(machineClass,"CanCancel",op,nativeMachine)!;
    Check(!CanCancel(),kind+" normal speed cancellation disabled");
    Tag(nativeMachine,"TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT",-16);
    Check(CanCancel(),kind+" zero speed recovery available");
    Tag(nativeMachine,"MACHINE_PROGRESS_CURRENT_TAG",workload);
    Check(!CanCancel(),kind+" completed not cancellable");
    Tag(nativeMachine,"MACHINE_PROGRESS_CURRENT_TAG",1);
    var finished=editor?Apply(M("EditorJob"),"Finish",job,source,3,Enum.Parse(M("EditKind"),"Stabilization"),workload,workload)!:Static("Tape","Finish",job,source,blank);
    var existing=Disc(editor?masterId:blankId,finished,true);
    if(editor)Set(held,"currentItem",existing);
    else {Contents(held).Clear();Put(held,existing);}
    Check(!CanCancel(),kind+" committed product not cancellable");
    var outputGrid=output.GetType().GetField("Grid",flags)!.GetValue(output)!;
    if(editor)Set(held,"currentItem",null);
    else Contents(held).Clear();
    Put(outputGrid,existing);
    Check(!CanCancel(),kind+" output already committed not cancellable");
    var left=Slot(Item(chipId)); var right=Slot(Item(masterId));
    var locks=M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{nativeMachine,left,right});
    Set(op,"workLocks",locks);
    if (editor) AttachChipSlots(op,left);
    Tag(nativeMachine,"braindance_expansion.editor_charged_day",71);
    Apply(machineClass,"End",op,new object?[]{null});
    Check((int)Apply(N("GameItem"),"ReadTagInt",nativeMachine,"braindance_expansion.editor_charged_day")! == 71,kind+" day charge survives cancellation");
    Check(Apply(machineClass,"Active",op)==null,kind+" job tag cleared");
}
foreach(var operation in new[]{"RoughCut","Denoise"}) foreach(var committed in new[]{false,true}) {
    var edit=Enum.Parse(M("EditKind"),operation);
    var outputRevision=Guid.NewGuid();
    var physicalId=(Guid)Read(rawMaster,"Instance");
    var saved=FormattableString.Invariant($"1|{outputRevision:N}|{physicalId:N}|{Guid.Empty:N}|{Guid.Empty:N}|31|{Convert.ToUInt32(edit)}|3|48|1");
    var host=Item("braindance_editor");
    Tag(host,"braindance_expansion.editor_job_v1",saved);
    Tag(host,"MACHINE_PROGRESS_CURRENT_TAG",committed?48:1);
    Tag(host,"MACHINE_PROGRESS_TARGET_TAG",48);
    Tag(host,"braindance_expansion.editor_charged_day",71);
    var chip=Item(operation=="RoughCut"?cutId:chipId);
    var tape=!committed?rawMaster:operation=="RoughCut"?Static("Tape","Edit",rawMaster,edit,outputRevision):
        Static("Tape","FromOrdinarySupplier",physicalId,outputRevision,3);
    var disc=Disc(masterId,tape,true);
    var left=Slot(chip); var right=Slot(disc);
    // The native slot's Validate() redraws insideBorder, which only exists in Unity.
    // Keep the real parent links, ownership, tag and removal checks active.
    Set(left,"validateLock",true); Set(right,"validateLock",true);
    Set(chip,"parentInventory",left); Set(disc,"parentInventory",right);
    foreach(var part in new[]{chip,disc}) {
        Tag(part,"LOCKED_TAG",true);
        Tag(part,"braindance_expansion.input_lock",true);
        Apply(N("GeneralHelper"),"LoadLockItem",null,part);
    }
    var op=Un(M("OvernightEditor"));
    Set(op,"machine",host); Set(op,"editChipSlot",left); Set(op,"workSlot",right);
    AttachChipSlots(op,left);
    Set(op,"workLocks",M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{host,left,right}));
    Apply(M("OvernightEditor"),"RestoreJob",op);
    Check(Apply(M("OvernightEditor"),"Active",op)==null &&
          (int)Apply(N("GameItem"),"ReadTagInt",host,"braindance_expansion.editor_charged_day")! == 71 &&
          ReferenceEquals(Read(left,"childItem"),chip) && ReferenceEquals(Read(right,"childItem"),disc) &&
          Equals(Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",disc)),Apply(M("Tape"),"Encode",tape)) &&
          new[]{chip,disc}.All(part=>!(bool)Apply(N("GeneralHelper"),"IsItemLocked",null,part)! &&
              (bool)Apply(N("GameItem"),"MayRemove",part)!),
          "restore v1 master job in place, both items removable, day preserved "+operation+" committed="+committed);
}
var alreadyOwned=Item(chipId);
var legacy=Item(masterId,false);
var legacyMachine=Item("braindance_editor");
var first=Slot(alreadyOwned); var second=Slot(legacy);
var dirty=M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{legacyMachine,first,second});
Tag(legacy,"braindance_expansion.input_lock",true);
Tag(legacy,"LOCKED_TAG",true);
Check((bool)Apply(dirty.GetType(),"HasUnpaidInput",dirty)!,"unpaid legacy input detected");
Check(!(bool)Apply(dirty.GetType(),"StillOwns",dirty,alreadyOwned,legacy)!,"unpaid refused before debit/commit");
Apply(dirty.GetType(),"SetActive",dirty,true);
Check(!(bool)Apply(N("GeneralHelper"),"IsItemLocked",null,legacy)! && !(bool)Apply(N("GeneralHelper"),"IsItemOwned",null,legacy)!,"unpaid old input retains ownership, unlocked");
Tag(legacy,"IS_OWNED_TAG",true);
Check((bool)Apply(dirty.GetType(),"StillOwns",dirty,alreadyOwned,legacy)!,"owned pair accepted");
Set(first,"currentItem",Item(chipId));
Check(!(bool)Apply(dirty.GetType(),"StillOwns",dirty,alreadyOwned,legacy)!,"replacement input refused before debit/commit");
var tt=M("BraindanceMachineView").GetNestedType("TooltipSource",flags)!;
var factory=typeof(Func<>).MakeGenericType(M("MachineReadout"));
int renders=0; Action bump=()=>renders++;
var fn=Expression.Lambda(factory,Expression.Block(Expression.Invoke(Expression.Constant(bump)),Expression.Default(M("MachineReadout")))).Compile();
var view=tt.GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new object[]{fn});
var t1=Un(N("RichTextBuilder"));var t2=Un(N("RichTextBuilder"));
Apply(tt,"Begin",view,t1);Apply(tt,"Finish",view,t1);
Check(renders==1,"one state read per tooltip");
Apply(tt,"Begin",view,t1);Apply(tt,"Finish",view,t2);
Check(renders==3,"different tooltip re-reads state");
var ui=Un(N("UISettings"));Set(ui,"gridSize",16); N("UISettings").GetField("current",flags)!.SetValue(null,ui);
var input=Slot();
var gridOut=Grid();
Static("EditorBodyDrop","Bind",machine,input,gridOut);
object Marker(object grid) {var result=Un(N("SlotMarker"));Set(result,"inventory",grid);Set(result,"numTransfer",1);return result;}
object? DropResult(object device,object it,object? original,bool run) {
    object?[] state={null};
    Static("EditorBodyDrop","Prefix",state);
    try {
        if(run) Static("EditorBodyDrop","MarkEntered");
        object?[] p={device,it,state[0],original};
        Static("EditorBodyDrop","Postfix",p);
        return p[3];
    } finally { Static("EditorBodyDrop","Finalizer",state); }
}
object? Route(object? marker,bool run,bool own=true) =>
    DropResult(machine,Disc(masterId,source,own),marker,run);
var markerOut=Marker(gridOut);
var foreign=Marker(Grid());
Check(Route(null,true)==null,"no destination remains refused");
Check(ReferenceEquals(Route(markerOut,false),markerOut),"skipped native method preserves external result");
Check(ReferenceEquals(Route(foreign,true),foreign),"foreign destination preserved");
Check(ReferenceEquals(Route(markerOut,true,false),markerOut),"unowned item not redirected");
object?[] outerDrop={null};
Static("EditorBodyDrop","Prefix",outerDrop);
try {
    Static("EditorBodyDrop","MarkEntered");
    object?[] vetoed={machine,Disc(masterId,source,true),null,markerOut};
    Static("EditorBodyDrop","Postfix",vetoed);
    Check(ReferenceEquals(vetoed[3],markerOut) && ReferenceEquals(Route(markerOut,false),markerOut),
        "nested veto before or after our prefix leaves the external destination intact");
    object?[] resumed={machine,vetoed[1],outerDrop[0],markerOut};
    Static("EditorBodyDrop","Postfix",resumed);
    Check(ReferenceEquals(N("SlotMarker").GetField("inventory",flags)!.GetValue(resumed[3]),input),
        "nested veto restores the outer input preference");
} finally { Static("EditorBodyDrop","Finalizer",outerDrop); }
var preferred=Route(markerOut,true)!;
Check(ReferenceEquals(N("SlotMarker").GetField("inventory",flags)!.GetValue(preferred),input),"prefer available editor input over native output");
Set(input,"currentItem",Item(chipId));
Check(ReferenceEquals(Route(markerOut,true),markerOut),"editor full input keeps output fallback");
var duplicator=Un(M("Duplicator"));
var carrier=DiscGrid(); Set(duplicator,"carrierSlot",carrier);
void InstallRule(object owner,object destination) {
    var pred=owner.GetType().GetMethods(flags).Single(x=>x.Name.StartsWith("<.ctor>") && x.ReturnType==typeof(bool) && x.GetParameters().Length==2);
    var prop=destination.GetType().GetProperty("mayInventoryAddItemFunc",flags)!;
    Set(destination,"mayInventoryAddItemFunc",pred.CreateDelegate(prop.PropertyType,owner));
    N("TagSystem").GetMethod("EnableTag",flags,null,new[]{typeof(string)},null)!.Invoke(destination,new object[]{"NO_HOPPER_INVENTORY_TAG"});
}
InstallRule(duplicator,carrier);
bool May(object it)=> (bool)Apply(N("GameGridInventory"),"MayHaveValidInventorySlot",carrier,it)!;
Check(!May(Disc(blankId,blank,false)) && May(Disc(blankId,blank,true)),"blank ownership");
var j=Static("CopyJob","Start",Guid.NewGuid(),source,blank);
var complete=Static("Tape","Finish",j,source,blank);
var fresh=Disc(blankId,complete,true);
Check(!May(fresh),"refuse finished copy as blank");
Put(carrier,fresh);
Check(May(fresh),"allow committed copy in existing slot on recovery");
Tag(fresh,"IS_OWNED_TAG",false);
Check(!May(fresh),"unpaid committed copy cannot enter");
var observer=Slot();var slotsArray=Array.CreateInstance(N("GameSlotInventory"),1);slotsArray.SetValue(observer,0);
var calls=0;Action tick=()=>calls++;
Static("BraindanceMachineView","BindInputs",Un(N("PixelWindow")),tick,slotsArray);
Check(Read(observer,"onSlotAddItemFunc")==null && Read(observer,"onSlotRemoveItemFunc")==null,"no early refresh callback");
foreach(var hookName in new[]{"onSlotAddItemEndFunc","onSlotRemoveItemEndFunc"})
    ((Delegate)Read(observer,hookName)).DynamicInvoke(fresh,observer,null);
Check(calls==2,"refresh registered on both end callbacks");
var probeOutput=Un(M("BraindanceMachineOutput"));
var probeGrid=DiscGrid(); Set(probeOutput,"Grid",probeGrid);
InstallRule(probeOutput,probeGrid);
// Recreate the native storage graph without constructing any Unity renderers.
// Test the same marker the game obtains while hovering and again on EndDrag.
var copier=Item("braindance_duplicator");
var originalSlot=Slot();
InstallStaticRule("Duplicator",0,originalSlot);
Contents(carrier).Clear();
var panels=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("MachineryPanel")))!;
var batterySlot=Slot();var manualSlot=Slot();var moduleBay=DiscGrid();
foreach(var reject in new[]{batterySlot,manualSlot,moduleBay})Set(reject,"mayInventoryAddItemFunc",Rule(false));
var panelOrder=new[]{batterySlot,moduleBay,originalSlot,carrier,manualSlot,probeGrid};
foreach (var field in panelOrder) {
    var panel=Un(N("MachineryPanel"));
    Set(panel,"<content>k__BackingField",field);
    panels.Add(panel);
}
var row=Un(N("MachineryPanelRow"));
Set(row,"panels",panels);
var window=Un(N("PixelWindow"));
Set(window,"<childElement>k__BackingField",row);
Set(copier,"contentWindow",window);
Check(ReferenceEquals(((IEnumerable)Read(window,"children")).Cast<object>().Single(),row) &&
      ((IEnumerable)Read(row,"children")).Cast<object>().SequenceEqual(panelOrder),
      "legacy battery/modules/source/carrier/manual/output storage node order preserved");
{
    var editor = Item("braindance_editor");
    int Level() => (int)Static("AdvancedComputeModule","Count",editor);
    Check(Level()==0, "uninitialized legacy editor has no compute upgrades");
    var ordinary = DiscGrid();
    Set(panels[1]!, "<content>k__BackingField", ordinary);
    Set(editor, "contentWindow", window);
    Apply(N("MachineHelper"), "SetupModuleBay", null, ordinary, editor, (Action)(()=>{}), null);
    Check(Level()==0, "legacy editor without a dedicated bay has no compute upgrades");
    var bay = DiscGrid();
    foreach (var storage in new[]{Slot(),Slot(),bay})
    {
        var panel = Un(N("MachineryPanel"));
        Set(panel, "<content>k__BackingField", storage);
        panels.Add(panel);
    }
    Static("AdvancedComputeModule","SetupBay",bay,editor,(Action)(()=>{}));
    Check(ReferenceEquals(Apply(N("MachineHelper"), "GetModuleInv", null, editor), ordinary) &&
        ReferenceEquals(Static("AdvancedComputeModule","Bay",editor), bay),
        "universal bay stays at storage 1 and compute bay follows both chip reserves at 8");
    const string computeId="braindance_advanced_compute_module";
    object Compute(bool owned=true)
    {
        var part=Item(computeId,owned);
        Tag(part,"MODULE_TYPE_BRAINDANCE_COMPUTE",true);
        Tag(part,"MODULE_TAG",true);
        Set(part,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
        return part;
    }
    bool Allowed(object part) => (bool)((Delegate)Read(bay,"mayInventoryAddItemFunc")).DynamicInvoke(part,bay)!;
    var basic=Item("universal");
    Tag(basic,"MODULE_TYPE_UNIVERSAL",true);
    var chem=Item("chem_module");
    Tag(chem,"MODULE_TYPE_CHEM",true);
    bool Ordinary(object part) => (bool)((Delegate)Read(ordinary,"mayInventoryAddItemFunc")).DynamicInvoke(part,ordinary)!;
    Check(Ordinary(basic) && !Ordinary(Compute()) && !Allowed(basic) && !Allowed(chem) &&
          !Allowed(Compute(false)) && Allowed(Compute()), "universal and compute bays reject each other's modules");
    Put(ordinary,basic); Put(ordinary,Compute()); Put(bay,Compute(false));
    Check(Level()==0, "unpaid or misplaced modules do not upgrade the editor");
    var installed=Compute();
    var added=((Delegate)Read(bay,"onSlotAddItemEndFunc")).GetInvocationList().Last();
    // Native lock creation localizes a Unity feature. Start at the saved locked state.
    Tag(installed,"MODULE_STUCK_TAG",true);
    Apply(N("ModuleHelper"),"SetModuleUnstuck",null,installed);
    var activeStore=N("PlayerStore").GetField("instance",flags)!;
    var previousStore=activeStore.GetValue(null);
    var loadingStore=Un(N("PlayerStore"));
    Set(loadingStore,"loadingSave",true);
    activeStore.SetValue(null,loadingStore);
    try { added.DynamicInvoke(installed,bay,null); }
    finally { activeStore.SetValue(null,previousStore); }
    Check(!(bool)Apply(N("GameItem"),"IsTag",installed,"MODULE_STUCK_TAG")!,
          "restoring an extracted module does not require another extractor use");
    Put(bay,installed);
    for(int i=1;i<4;i++) Put(bay,Compute());
    Check(Level()==4 && Level()==4 && !Allowed(Compute()) && Ordinary(basic),
          "four installed compute modules leave the universal bay independent");
    Contents(bay).Remove(installed);
    Check(Level()==3 && Allowed(Compute()), "withdrawal frees one compute upgrade");
    while(panels.Count > panelOrder.Length) panels.RemoveAt(panels.Count-1);
    Set(panels[1]!, "<content>k__BackingField", moduleBay);
}
Static("EditorBodyDrop","Bind",copier,originalSlot,probeGrid);
object? NativeDrop(object it)=>Apply(N("GameItem"),"TryFindOneValidInventorySlot",copier,it);
object? RoutedDrop(object it,object? original,bool ran=true) => DropResult(copier,it,original,ran);
object? Destination(object? mark)=>mark==null ? null : N("SlotMarker").GetField("inventory",flags)!.GetValue(mark);

// Walk the game's own nested storage graph. The only simulated action is placing
// the item after it has produced the destination marker, which normally redraws Unity.
void CheckCinemaDrops()
{
    const string box="CinemaCollectionCase";
    var ids=(IReadOnlyList<string>)M(box).GetProperty("SlotIds",flags)!.GetValue(null)!;
    var accept=M(box).GetMethod("Accepts",flags)!;
    var slots=ids.Select(id=>{
        var target=Slot();
        Set(target,"defaultGridWidth",2); Set(target,"defaultGridHeight",1);
        var item=Expression.Parameter(N("GameItem"));
        Set(target,"mayInventoryAddItemFunc",Expression.Lambda(ruleType,Expression.Call(accept,item,Expression.Constant(id)),
            item,Expression.Parameter(N("GameInventory"))).Compile());
        return target;
    }).ToArray();
    object Stack(bool vertical,IEnumerable<object> elements)
    {
        var children=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("PixelElement")))!;
        foreach(var element in elements) children.Add(element);
        var stack=Un(N("MachineryStack"));
        Set(stack,"children",children); Set(stack,"vertical",vertical);
        return stack;
    }
    var panel=Un(N("MachineryPanel"));
    var rows=new[]{slots[..4],slots[4..8],slots[8..12],slots[12..17],slots[17..]};
    Set(panel,"<content>k__BackingField",Stack(true,rows.Select(group=>Stack(false,group))));
    var layout=Un(N("MachineryPanelRow"));
    var content=(IList)Activator.CreateInstance(panels.GetType())!;
    content.Add(panel); Set(layout,"panels",content);
    var pane=Un(N("PixelWindow"));Set(pane,"<childElement>k__BackingField",layout);
    var album=Item("braindance_cinema_case"); Set(album,"contentWindow",pane);
    Check(((IEnumerable)Read(layout,"children")).Cast<object>().SequenceEqual(slots),
        "cinema case preserves all slot indices across five nested rows");
    object? Drop(object it)=>Destination(Apply(N("GameItem"),"TryFindOneValidInventorySlot",album,it));
    foreach(var (id,i) in ids.Select((id,i)=>(id,i)))
    {
        var film=Static("CinemaRelease","Find",id);
        var saved=FormattableString.Invariant($"7|{Guid.NewGuid():N}|f|3|{Guid.NewGuid():N}|{Guid.Empty:N}|{Guid.Empty:N}|{Guid.NewGuid():N}|{Read(film,"Theme")}|{Read(film,"Extra")}||0|0|0|300|0|{id}");
        var tape=Static("Tape","Read",saved);
        var copy=Static("Tape","Finish",Static("CopyJob","Start",Guid.NewGuid(),tape,blank),tape,blank);
        var original=Disc(masterId,tape,true);
        Check(Drop(Disc(blankId,copy,true))==null && Drop(Disc(masterId,tape,false))==null &&
            ReferenceEquals(Drop(original),slots[i]),"native cinema drop accepts only owned original at "+id);
        Set(slots[i],"currentItem",original);Set(original,"parentInventory",slots[i]);
        var duplicate=Static("Tape","Read",saved.Replace(((Guid)Read(tape,"Instance")).ToString("N"),Guid.NewGuid().ToString("N")));
        Check(Drop(Disc(masterId,duplicate,true))==null,"occupied "+id+" cannot spill into another film's slot");
    }
    var last=Read(slots[^1],"childItem");
    Set(slots[^1],"currentItem",null);Set(last,"parentInventory",null);
    Check(ReferenceEquals(Drop(last),slots[^1]),"the last cinema slot accepts its original again after withdrawal");
}
CheckCinemaDrops();

var originalDisc=Disc(masterId,source,true);
var copyDisc=Disc(blankId,complete,true);
Check(!Accept("Duplicator",0,copyDisc) && Accept("Duplicator",0,copyDisc,copyDisc),
      "resident legacy copy remains removable but cannot enter as a new source");
Check(NativeDrop(copyDisc)==null && RoutedDrop(copyDisc,NativeDrop(copyDisc))==null,
      "finished copy cannot be manually inserted into source or output");
{
    var medium=originalDisc;
    var nativeResult=NativeDrop(medium);
    Check(ReferenceEquals(Destination(nativeResult),originalSlot),"native copier picks source because output refuses manual insertion");
    var corrected=RoutedDrop(medium,nativeResult);
    Check(ReferenceEquals(Destination(corrected),originalSlot) &&
        ReferenceEquals(N("SlotMarker").GetField("item",flags)!.GetValue(corrected!),medium),
        "copier direct drop prefers empty source for "+Read(medium,"identifier"));
    Check(Apply(N("GameGridInventory"),"TryFindOneValidInventorySlot",probeGrid,medium)==null,
        "explicit output placement is refused");
    Set(originalSlot,"currentItem",Disc(masterId,source,true));
    var full=NativeDrop(medium);
    Check(full==null && RoutedDrop(medium,full)==null,
        "occupied copier source cannot spill into output");
    Set(originalSlot,"currentItem",null);
}
var blankDisc=Disc(blankId,blank,true);
Check(ReferenceEquals(Destination(RoutedDrop(blankDisc,NativeDrop(blankDisc))),carrier),"blank keeps carrier slot");
var wrong=Marker(probeGrid);
Check(NativeDrop(residentMaster)==null && RoutedDrop(residentMaster,null)==null &&
    ReferenceEquals(RoutedDrop(residentMaster,wrong),wrong),"raw master cannot bypass copier input rule");
Check(ReferenceEquals(RoutedDrop(originalDisc,wrong,false),wrong) &&
    ReferenceEquals(RoutedDrop(originalDisc,foreign),foreign) &&
    ReferenceEquals(RoutedDrop(Disc(masterId,source,false),wrong),wrong),"copier skips external and unowned routes");
var heldDisc=Disc(blankId,blank,true);
Static("BraindanceWorkLocks","Lock",heldDisc);
var block=Read(heldDisc,"mayInventoryRemoveItemFunc");
var sourceSlot=Slot(heldDisc);
Set(heldDisc,"parentInventory",sourceSlot);
Check((bool)Apply(probeOutput.GetType(),"HasSpace",probeOutput,heldDisc)!,"real native probe accepts locked disc");
Check(ReferenceEquals(block,Read(heldDisc,"mayInventoryRemoveItemFunc")) && !(bool)Apply(N("GameItem"),"MayRemove",heldDisc)!,"capacity probe never releases removal rule");

// Keep the native inventory lookup, geometry and save encoder. Simulate only
// the physical attachment because TryAcceptOnce redraws the Unity renderer.
Static("Balance","Load","",null);
Check((int)M("TrialTuning").GetProperty("BaseEnergy",flags)!.GetValue(null)! ==12,
    "new copier base energy");
Check(Static("CopyJob","Start",Guid.NewGuid(),complete,Static("Tape","Blank",Guid.NewGuid()))==null,
    "physical copy refused by job creation independently of inventory routing");
var oldBlank=Static("Tape","Blank",Guid.NewGuid());
var oldJob=FormattableString.Invariant($"3|{Guid.NewGuid():N}|{(Guid)Read(complete,"Instance"):N}|{(Guid)Read(oldBlank,"Instance"):N}|{(Guid)Read(complete,"Recording"):N}|3|17|{(Guid)Read(complete,"Revision"):N}");
var resume=Static("CopyJob","Read",oldJob);
Check((int)Read(resume,"Workload")==17 && Static("Tape","Finish",resume,complete,oldBlank)!=null,
    "pre-upgrade job with a copy in the source can finish at the saved workload");
var valued=Static("Tape","Read",FormattableString.Invariant($"4|{Guid.NewGuid():N}|f|3|{Guid.NewGuid():N}|{Guid.Empty:N}|{Guid.Empty:N}|{Guid.NewGuid():N}|romance|||0|0|0|1200|0"));
Check((int)Static("TrialTuning","Workload",valued)==80,"1200 credit disc has 80 point workload floor");
var priced=Static("Tape","Finish",Static("CopyJob","Start",Guid.NewGuid(),valued,blank),valued,blank);
Check((int)Static("TapeMarketRules","Baseline",priced)==960,"1200 credit disc produces 960 credit copies");
var editedCopy=Static("Tape","Edit",priced,Enum.Parse(M("EditKind"),"Stabilization"),Guid.NewGuid());
Check(Static("CopyJob","Start",Guid.NewGuid(),editedCopy,oldBlank)==null,"editing preserves the no-recopy flag");
object? Selected(object? active) {
    var pair=Apply(M("Duplicator"),"Carrier",duplicator,new object?[]{active})!;
    return pair.GetType().GetField("Item1")!.GetValue(pair);
}
void PlaceAtMarker(object grid,object it,object marker) {
    Set(it,"modifiedShape",N("SlotMarker").GetField("itemGridShape",flags)!.GetValue(marker));
    Put(grid,it);
}
for(int mask=0;mask<8;mask++) {
    for(int index=0;index<3;index++) {
        var it=Disc(blankId,Static("Tape","Blank",Guid.NewGuid()),true);
        if((mask & (1<<index))!=0) {
            var vertical=Activator.CreateInstance(N("GridShapeBuilder"),1,2)!;
            Apply(N("GridShapeBuilder"),"SetDataFill",vertical,(byte)1);
            var shape=Apply(N("GridShapeBuilder"),"Build",vertical)!;
            Set(it,"shape",shape);Set(it,"modifiedShape",shape);
        }
        var marker=NativeDrop(it) ?? throw new Exception("no native slot for legacy disc layout "+mask);
        PlaceAtMarker(carrier,it,marker);
    }
    Check(!(bool)Apply(N("GameGridInventory"),"HasFreeCell",carrier)! && Contents(carrier).Count==3,
        "native search fits three legacy and current discs for orientation mask "+mask);
    Contents(carrier).Clear();
}
var blanks=Enumerable.Range(0,3).Select(_=>Disc(blankId,Static("Tape","Blank",Guid.NewGuid()),true)).ToArray();
foreach(var entry in blanks) {
    var destination=NativeDrop(entry);
    Check(ReferenceEquals(Destination(destination),carrier),"native body drop admits blank "+(Contents(carrier).Count+1));
    PlaceAtMarker(carrier,entry,destination!);
}
Check(NativeDrop(blankDisc)==null && Contents(carrier).Count==3,"fourth blank refused");
Set(originalSlot,"currentItem",originalDisc);Set(originalDisc,"parentInventory",originalSlot);
Set(originalSlot,"validateLock",true);
var paper=Item("braindance_expansion_copier_manual");
Set(manualSlot,"currentItem",paper);Set(paper,"parentInventory",manualSlot);
Set(copier,"itemTypes",new List<string>());
Set(copier,"itemFeatures",Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
int[] SavedLinks() {
    Apply(N("SaveManager"),"InitHeap",null);
    foreach(var it in new[]{copier,originalDisc,paper}.Concat(blanks))Apply(N("SaveManager"),"AddHeap",null,it);
    var saved=Apply(N("SaveManager"),"EncodeNode",null,copier)!;
    return ((List<int>)N("SaveItemNode").GetField("childItemInventoryNode",flags)!.GetValue(saved)!).ToArray();
}
var oldSlot=Slot(blanks[0]);
Set(blanks[0],"parentInventory",oldSlot);
Set(panels[3]!,"<content>k__BackingField",oldSlot);
var legacyLinks=SavedLinks();
Set(blanks[0],"parentInventory",carrier);
Set(panels[3]!,"<content>k__BackingField",carrier);
var savedLinks=SavedLinks();
Check(legacyLinks.Length==3 && legacyLinks.SequenceEqual(savedLinks.Distinct()) &&
      savedLinks.Count(id=>id==legacyLinks[1])==3,"native save encoder retains old indices for source, carrier and manual");
var queueLocks=M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{copier,originalSlot,carrier});
var done=new HashSet<Guid>();
for(int index=0; index<3; ++index) {
    var activeBlank=Selected(null)!;
    var tape=Static("ExpansionMod","ReadTape",activeBlank);
    var job=Static("CopyJob","Start",Guid.NewGuid(),source,tape);
    var restored=Static("CopyJob","Read",Apply(M("CopyJob"),"Encode",job)!);
    var order=Contents(carrier);
    order.Remove(activeBlank);order.Add(activeBlank);
    Check(ReferenceEquals(Selected(restored),activeBlank),"restored job follows the selected disc after a grid reorder "+index);
    // Detach only the rendering parent while LockItem validates its tag.
    Set(activeBlank,"parentInventory",null);
    Apply(M("BraindanceWorkLocks"),"SetCarrier",queueLocks,activeBlank);
    Set(activeBlank,"parentInventory",carrier);
    Check((bool)Apply(M("BraindanceWorkLocks"),"StillOwns",queueLocks,originalDisc,activeBlank)! &&
        order.Cast<object>().All(it=>(bool)Apply(N("GeneralHelper"),"IsItemLocked",null,it)! ==ReferenceEquals(it,activeBlank)) &&
        (bool)Apply(N("GeneralHelper"),"IsItemLocked",null,originalDisc)!,"only selected workpiece and source locked "+index);
    Check((bool)Apply(M("BraindanceMachineOutput"),"HasSpace",probeOutput,activeBlank)!,
        "native output space for powered copy "+index);
    var copy=Static("Tape","Finish",restored,source,tape);
    Tag(activeBlank,"braindance_expansion.tape_v1",Apply(M("Tape"),"Encode",copy)!);
    Check(ReferenceEquals(Selected(restored),activeBlank) &&
        (bool)Apply(M("CopyJob"),"CommittedTo",restored,Static("ExpansionMod","ReadTape",activeBlank))!,
        "committed disc found before ejection after save/load "+index);
    Set(activeBlank,"parentInventory",null);
    Apply(M("BraindanceWorkLocks"),"SetCarrier",queueLocks,new object?[]{null});
    order.Remove(activeBlank);
    var target=Apply(M("BraindanceMachineOutput"),"FindForMachine",probeOutput,activeBlank)!;
    PlaceAtMarker(probeGrid,activeBlank,target);
    Check(Apply(N("GameGridInventory"),"TryFindOneValidInventorySlot",probeGrid,activeBlank)==null,
          "output admission closes after machine placement probe "+index);
    Check(done.Add((Guid)Read(copy,"Instance")) && Contents(probeGrid).Count==index+1 &&
        order.Count==2-index && Selected(restored)==null && (bool)Apply(N("GameItem"),"MayRemove",activeBlank)!,
        "one physical blank moved per completed job, no repeat or loss "+index);
}
Check(Selected(null)==null && done.Count==3 && !(bool)Apply(M("BraindanceMachineOutput"),"HasSpace",probeOutput,blankDisc)!,
    "three outputs fit and the next job pauses until output is clear");
Check(SavedLinks().Length==5 && SavedLinks().Skip(2).Distinct().Count()==1,"native save graph keeps all three completed discs");

// In this headless process the mod has no localization table. Let the native
// fallback return its key, skipping only the call into Unity's warning logger.
var warned=(HashSet<string>)N("ModHelper").GetField("warnedLocalizationKeys",flags)!.GetValue(null)!;
foreach(var key in new[]{"shell_output_full","shell_waiting_output","sv_disc_no_copy","sv_disc_no_edit","cinema_gold_locked","bd_machine_output_full","working","bd_machine_copier_working","edit_overnight_progress","bd_machine_editor_working"})
    warned.Add("braindance_expansion:"+key);
foreach(bool editing in new[]{true,false}) {
    string kind=editing ? "OvernightEditor" : "Duplicator";
    var op=Un(M(kind));
    var host=Item(editing ? "braindance_editor" : "braindance_duplicator");
    Set(op,"machine",host);
    Tag(host,"MACHINERY_DRAWN_POWER_BASE",editing ? 8 : 12);
    Tag(host,"machinery_drawn_power",editing ? 8 : 12);
    var power=Item("energy_credit");
    Tag(power,"power_source_item",true); Tag(power,"power_source_item_energy",99); Tag(power,"power_source_item_max_energy",100);
    Set(op,"battery",Slot(power));
    var firstInput=editing ? Item("braindance_stabilization_chip") : Disc(masterId,source,true);
    Set(firstInput,"uniqueId",121);
    var firstSlot=Slot(firstInput); Set(firstInput,"parentInventory",firstSlot);
    var workpiece=editing ? Disc(masterId,source,true) : Disc(blankId,blank,true);
    var work=editing ? Slot(workpiece) : DiscGrid();
    if(editing) Set(workpiece,"parentInventory",work);
    else Put(work,workpiece);
    Set(op,editing ? "editChipSlot" : "sourceSlot",firstSlot);
    Set(op,editing ? "workSlot" : "carrierSlot",work);
    Set(op,"workLocks",M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{host,firstSlot,work}));
    var output=Un(M("BraindanceMachineOutput"));
    var grid=DiscGrid(editing ? 2 : 3);
    Set(output,"Grid",grid); InstallRule(output,grid); Set(op,"output",output);
    Action refresh=()=>Apply(output.GetType(),"RefreshSpace",output,workpiece);
    Apply(output.GetType(),"BindChanges",output,refresh);
    void Changed(string hook,object disc)=>((Delegate)Read(grid,hook)).DynamicInvoke(disc,grid,null);
    bool Phase(string phase,int current) {
        var view=Apply(op.GetType(),"ReadDisplay",op)!;
        object Field(string field)=>view.GetType().GetField(field,flags)!.GetValue(view)!;
        return Field("Phase").ToString()==phase && (int)Field("Current")==current &&
            (phase!="Paused" || (string)Field("HoverLabel")=="bd_machine_output_full");
    }
    // The same recording must block the panel and the tooltip even before the
    // player provides a chip/blank. Removing it must leave the next job unaffected.
    var recordingId=M("Tape").GetProperty("SurplusValueRecordingId",flags)!;
    recordingId.SetValue(null,Read(source,"Recording"));
    try {
        var companion=editing ? firstSlot : work;
        if(editing) Set(companion,"currentItem",null); else Contents(companion).Clear();
        var blocked=Apply(op.GetType(),"ReadDisplay",op)!;
        var key=editing ? "sv_disc_no_edit" : "sv_disc_no_copy";
        Check(Phase("Blocked",0) && (string)Read(blocked,"WorkloadText")==key &&
            (string)M("MachineReadout").GetField("HoverLabel",flags)!.GetValue(blocked)! == key &&
            !(bool)Read(blocked,"HasWorkload") && !(bool)Read(blocked,"UseWorkingSprite"),
            kind+" immediately explains Mia's disc restriction in the panel and tooltip without accessories");
    } finally {
        recordingId.SetValue(null,Guid.Empty);
        if(editing) Set(firstSlot,"currentItem",firstInput); else Contents(work).Add(workpiece);
    }
    var drive=editing ? work : firstSlot;
    var gold=Disc(masterId,Static("Tape","GoldEdition",Guid.NewGuid(),Guid.NewGuid(),3),true);
    Set(gold,"parentInventory",drive);Set(drive,"currentItem",gold);
    var refusal=Apply(op.GetType(),"ReadDisplay",op)!;
    Check(Phase("Blocked",0) && (string)Read(refusal,"WorkloadText")==(editing ? "cinema_gold_locked" : "sv_disc_no_copy") &&
        !(bool)Read(refusal,"UseWorkingSprite"),kind+" blocks Ultimate Romance before any work starts");
    Set(drive,"currentItem",editing ? workpiece : firstInput);Set(gold,"parentInventory",null);
    // Two horizontal rows fill the editor. Two staggered vertical discs leave
    // two isolated empty cells in the copier, neither able to fit a full disc.
    for(int i=0;i<2;i++) {
        var disc=Disc(masterId,Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3),true);
        var shape=Activator.CreateInstance(N("GridShapeBuilder"),2,1)!;
        Apply(N("GridShapeBuilder"),"SetDataFill",shape,(byte)1);
        Apply(N("GridShapeBuilder"),"SetTransform",shape,editing ? 0 : i,i,false,editing ? 0 : 1);
        Set(disc,"modifiedShape",Apply(N("GridShapeBuilder"),"Build",shape));
        Put(grid,disc); Changed("onSlotAddItemEndFunc",disc);
    }
    Check((bool)Apply(N("GameGridInventory"),"HasFreeCell",grid)! != editing && Phase("Paused",0),
        kind+" shows blocked output before first night using actual disc geometry");
    var job=editing ? Static("EditorJob","Start",Guid.NewGuid(),source,121,Enum.Parse(M("EditKind"),"Stabilization")) :
        Static("CopyJob","Start",Guid.NewGuid(),source,blank);
    if(editing) job=Apply(job.GetType(),"AdvanceNight",job)!;
    Tag(host,editing ? "braindance_expansion.editor_job_v1" : "braindance_expansion.copy_job_v1",Apply(job.GetType(),"Encode",job)!);
    Tag(host,"MACHINE_PROGRESS_CURRENT_TAG",1);
    Tag(host,"MACHINE_PROGRESS_TARGET_TAG",Read(job,"Workload"));
    Set(workpiece,"parentInventory",null); // Suppress Unity redraw during lock.
    Static("BraindanceWorkLocks","Lock",workpiece);
    Set(workpiece,"parentInventory",work);
    refresh();
    Check(Phase("Paused",1) && !(bool)Apply(N("GameItem"),"MayRemove",workpiece)!,
        kind+" restores blocked progress without unlocking the input");
    var removed=Contents(grid)[0]!;
    Contents(grid).Remove(removed); Set(removed,"parentInventory",null);
    Changed("onSlotRemoveItemEndFunc",removed);
    Check(Phase("Running",1),kind+" resumes display immediately after removal without advancing progress");
    // Count native admission calls. A fresh cycle must probe again, while
    // repeated tooltip reads must never search or sort the output grid.
    var admission=(Delegate)Read(grid,"mayInventoryAddItemFunc");
    int probes=0;
    Action countProbe=()=>probes++;
    var arg1=Expression.Parameter(N("GameItem"));
    var arg2=Expression.Parameter(N("GameInventory"));
    Set(grid,"mayInventoryAddItemFunc",Expression.Lambda(ruleType,Expression.Block(
        Expression.Invoke(Expression.Constant(countProbe)),
        Expression.Invoke(Expression.Constant(admission),arg1,arg2)),arg1,arg2).Compile());
    Check(Phase("Running",1) && Phase("Running",1) && probes==0 &&
        (bool)Apply(output.GetType(),"HasSpace",output,workpiece)! && probes>0,
        kind+" keeps hover read-only and rechecks actual placement at cycle time");
    Put(grid,removed); Changed("onSlotAddItemEndFunc",removed);
    Check(Phase("Paused",1),kind+" reacts to direct output insertion while running");
}
var printer=Item("braindance_shell_printer");
Check(!(bool)Apply(N("MachineTurboBoosterAdv"),"IsTurboBoostEligible",null,printer)!,"printer without native opt-in is rejected by turbo targeting");
Static("ShellPrinter","EnableNativeTurbo",printer);
Check((bool)Apply(N("MachineTurboBoosterAdv"),"IsTurboBoostEligible",null,printer)!,"native turbo targeting accepts printer after its dedicated opt-in");
Static("ShellPrinter","EnableModuleBay",printer);
Check((bool)N("TagSystem").GetMethod("IsTag",flags,null,new[]{typeof(string)},null)!.Invoke(Read(printer,"state"),new object[]{"STANDARD_MACHINE_TAG"})!,"printer opts into native module bay and upgrades");
int PrinterSpeed(int basis,int perf,int quality)=>(int)Static("ShellPrinter","EffectiveSpeed",basis,perf,quality);
Check(PrinterSpeed(8,0,0)==8&&PrinterSpeed(8,100,0)==12&&PrinterSpeed(8,0,100)==16&&PrinterSpeed(8,-200,0)==0&&PrinterSpeed(8,100,100)==20,
    "printer uses performance 0.5 and quality 1.0 and clamps stalled operation");
var oldPrinterNode=Un(N("SaveItemNode"));
Set(oldPrinterNode,"identifier","braindance_shell_printer");
Set(oldPrinterNode,"itemState",Activator.CreateInstance(N("TagSystem")));
var oldIndices=new List<int>{0,1,2,2};
Set(oldPrinterNode,"childItemInventoryNode",oldIndices);
var remapped=(List<int>)Static("BraindanceStorageLoad","PrinterModuleIndices",oldPrinterNode);
Check(remapped.SequenceEqual(new[]{0,2,3,3})&&oldIndices.SequenceEqual(new[]{0,1,2,2}),
    "legacy printer battery, input and both output discs map to their new native storage indices");
var listType=typeof(List<>).MakeGenericType(N("SaveItemNode"));
var list=(IList)Activator.CreateInstance(listType)!;list.Add(oldPrinterNode);
object?[] migrationArgs={list,null};Static("BraindanceStorageLoad","Prefix",migrationArgs);
var printerIndexField=N("SaveItemNode").GetField("childItemInventoryNode",flags)!;
Check(((List<int>)printerIndexField.GetValue(oldPrinterNode)!).SequenceEqual(new[]{0,2,3,3}),"decoder sees migrated inventory indices");
Static("BraindanceStorageLoad","Finalizer",migrationArgs[1]);
Check(ReferenceEquals(printerIndexField.GetValue(oldPrinterNode),oldIndices),"decoder restores source node list for repeated loads");
Set(oldPrinterNode,"itemState",Read(printer,"state"));
Check(Static("BraindanceStorageLoad","PrinterModuleIndices",oldPrinterNode)==null,"new printer saves do not shift module or tape indices again");
Set(oldPrinterNode,"identifier","other_machine");
Check(Static("BraindanceStorageLoad","PrinterModuleIndices",oldPrinterNode)==null,"unrelated machine storage is untouched");
var printerGrid=DiscGrid(2);
int outputRows=(int)M("ShellPrinter").GetField("OutputRows",flags)!.GetRawConstantValue()!;
int RequiredPrinterRows(int minimum=1)=>(int)Static("ShellPrinter","RequiredRows",printerGrid,minimum);
Check(RequiredPrinterRows()==1 && outputRows==5 && RequiredPrinterRows(outputRows)==5,"printer input remains 2x1 and output expands to 2x5");
var formerOutput=Disc(masterId,source,true);
var formerShape=Activator.CreateInstance(N("GridShapeBuilder"),2,1)!;
Apply(N("GridShapeBuilder"),"SetDataFill",formerShape,(byte)1);
Apply(N("GridShapeBuilder"),"SetTransform",formerShape,0,1,false,0);
Set(formerOutput,"modifiedShape",Apply(N("GridShapeBuilder"),"Build",formerShape));
Put(printerGrid,formerOutput);
Check(RequiredPrinterRows()==2 && RequiredPrinterRows(outputRows)==5,"printer retains a previously saved second-row output without moving or deleting it");
Contents(printerGrid).Remove(formerOutput);
Check(RequiredPrinterRows()==1 && RequiredPrinterRows(outputRows)==5,"printer input may shrink to 2x1, output stays 2x5 after removal");
Apply(N("GridShapeBuilder"),"SetTransform",formerShape,0,0,false,1);
Set(formerOutput,"modifiedShape",Apply(N("GridShapeBuilder"),"Build",formerShape));
Put(printerGrid,formerOutput);
Check(RequiredPrinterRows()==2 && RequiredPrinterRows(outputRows)==5,"printer retains a restored vertical tape until it is removed");
var fiveOutput=Un(M("BraindanceMachineOutput"));
var fiveGrid=DiscGrid(outputRows);
Set(fiveOutput,"Grid",fiveGrid);InstallRule(fiveOutput,fiveGrid);
var printerDiscs=Enumerable.Range(0,6).Select(_=>Disc(masterId,source,true)).ToArray();
foreach(var disc in printerDiscs.Take(5)) {
    Check(Apply(N("GameGridInventory"),"TryFindOneValidInventorySlot",fiveGrid,disc)==null,
        "printer output refuses manual insertion with free space");
    var marker=Apply(M("BraindanceMachineOutput"),"FindForMachine",fiveOutput,disc);
    Check(marker!=null,"native printer placement finds output row "+(Contents(fiveGrid).Count+1));
    PlaceAtMarker(fiveGrid,disc,marker!);
}
Check(Contents(fiveGrid).Count==5 && !(bool)Apply(M("BraindanceMachineOutput"),"HasSpace",fiveOutput,printerDiscs[5])!,
    "2x5 printer output holds five physical discs and blocks sixth");
var take=printerDiscs[2];Contents(fiveGrid).Remove(take);Set(take,"parentInventory",null);
var retry=Apply(M("BraindanceMachineOutput"),"FindForMachine",fiveOutput,printerDiscs[5]);
Check(retry!=null,"removing one product reopens output for pending sixth");
PlaceAtMarker(fiveGrid,printerDiscs[5],retry!);
Check(Contents(fiveGrid).Count==5 && !Contents(fiveGrid).Contains(take),"retry fills exactly one free row without duplication");

// Preserve native direction, ownership and single-item media rules.
int autoRows=(int)M("BraindanceMachineOutput").GetField("AutomationRows",flags)!.GetRawConstantValue()!;
Check(autoRows==5 && (int)M("Duplicator").GetField("QueueCapacity",flags)!.GetRawConstantValue()! == autoRows,
      "automation grids hold three horizontal discs alongside a 2x2 hopper");
object Hopper(bool intake,bool owned=true) {
    var hopper=Item(intake?"intake_hopper":"outlet_hopper",owned);
    Tag(hopper,intake?"HOPPER_INTAKE_TAG":"HOPPER_OUTLET_TAG",true);
    var builder=Activator.CreateInstance(N("GridShapeBuilder"),2,2)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",builder,(byte)1);
    var shape=Apply(N("GridShapeBuilder"),"Build",builder);
    foreach(var member in new[]{"shape","modifiedShape"})Set(hopper,member,shape);
    return hopper;
}
var upgradedCopier=Un(M("Duplicator"));
var upgradedBlank=DiscGrid(autoRows);
Set(upgradedCopier,"carrierSlot",upgradedBlank);InstallRule(upgradedCopier,upgradedBlank);
var outHopper=Hopper(false);
var inHopper=Hopper(true);
object? FindSlot(object gr,object it)=>Apply(N("GameGridInventory"),"TryFindOneValidInventorySlot",gr,it);
Check(FindSlot(upgradedBlank,inHopper)==null && FindSlot(upgradedBlank,Hopper(false,false))==null &&
    FindSlot(upgradedBlank,outHopper)!=null,"copier blank inventory admits only owned outlet hopper");
PlaceAtMarker(upgradedBlank,outHopper,FindSlot(upgradedBlank,outHopper)!);
var upgradedMedia=Enumerable.Range(0,6).Select(_=>Disc(blankId,Static("Tape","Blank",Guid.NewGuid()),true)).ToArray();
foreach (var disc in upgradedMedia.Take(3))PlaceAtMarker(upgradedBlank,disc,FindSlot(upgradedBlank,disc)!);
Check(Contents(upgradedBlank).Count==4 && FindSlot(upgradedBlank,upgradedMedia[3])==null &&
    FindSlot(upgradedBlank,Disc(blankId,complete,true))==null &&
    FindSlot(upgradedBlank,residentMaster)==null && FindSlot(upgradedBlank,Disc(masterId,source,true))==null,
    "three blank media fit beside the hopper; raw, original and finished-carrier contents are refused");
var pair=Apply(M("Duplicator"),"Carrier",upgradedCopier,new object?[]{null})!;
Check(ReferenceEquals(pair.GetType().GetField("Item1")!.GetValue(pair),upgradedMedia[0]),
    "native hopper not selected as the copier workpiece");
var retained=upgradedMedia[2];
var active=Static("CopyJob","Start",Guid.NewGuid(),source,Static("ExpansionMod","ReadTape",retained));
var order2=Contents(upgradedBlank);
order2.Remove(retained);order2.Add(retained);
var activePair=Apply(M("Duplicator"),"Carrier",upgradedCopier,active)!;
Check(ReferenceEquals(activePair.GetType().GetField("Item1")!.GetValue(activePair),retained),
    "active saved job still tracks the chosen blank after hopper and queue reorder");
// Fit the intake before, during and after stocking an existing output grid.
foreach(int stocked in new[]{0,1,3}) {
    var o=Un(M("BraindanceMachineOutput"));
    var gr=DiscGrid(autoRows);
    Set(o,"Grid",gr);InstallRule(o,gr);
    var discs=Enumerable.Range(0,4).Select(_=>Disc(masterId,source,true)).ToArray();
    void Eject(object disc)=>PlaceAtMarker(gr,disc,Apply(o.GetType(),"FindForMachine",o,disc)!);
    foreach(var disc in discs.Take(stocked)) Eject(disc);
    var intake=Hopper(true);
    var stack=Hopper(true); Set(stack,"unitCount",2);
    Check(FindSlot(gr,intake)!=null && FindSlot(gr,Hopper(false))==null &&
        FindSlot(gr,Hopper(true,false))==null && FindSlot(gr,stack)==null,
        "printer output admits a single owned intake only, with "+stocked+" discs already present");
    Check(FindSlot(gr,Disc(masterId,source,true))==null && FindSlot(gr,Disc(blankId,blank,true))==null &&
        FindSlot(gr,Item(chipId))==null, "finished output refuses manual inserts");
    PlaceAtMarker(gr,intake,FindSlot(gr,intake)!);
    foreach(var disc in discs.Skip(stocked).Take(3-stocked)) Eject(disc);
    Check(Contents(gr).Count==4 && !(bool)Apply(o.GetType(),"HasSpace",o,discs[3])!,
        "printer output holds three discs plus an intake and blocks the fourth");
    var pending=Un(M("ShellPrinter"));
    var host=Item("braindance_shell_printer");
    Set(pending,"machine",host);Set(pending,"output",o);
    Tag(host,"braindance_expansion.shell_printer_plan_v1",$"{Guid.NewGuid():N}:{Guid.NewGuid():N}:12:/native-dream/rocket");
    Tag(host,"MACHINE_PROGRESS_CURRENT_TAG",12);Tag(host,"MACHINE_PROGRESS_TARGET_TAG",12);
    string PendingStatus() {
        Apply(o.GetType(),"RefreshSpace",o,discs[3]);
        var view=Apply(pending.GetType(),"Display",pending)!;
        return (string)M("MachineReadout").GetField("Label",flags)!.GetValue(view)!;
    }
    Check(PendingStatus()=="shell_output_full","completed printer shows a blocked output until the hopper moves a disc");
    Contents(gr).Remove(discs[2]);Set(discs[2],"parentInventory",null);
    Check(PendingStatus()=="shell_waiting_output","the printer stops reporting full as soon as a row is free");
    Check((bool)Apply(o.GetType(),"HasSpace",o,discs[3])!, "one free row permits a pending disc");
    Eject(discs[3]);
    Check(Contents(gr).Count==4 && Contents(gr).Contains(intake) && !Contents(gr).Contains(discs[2]),
        "retry fills one free row without displacing the hopper");
}
// Preserve the old node order even though the real grids are larger and
// now contain native hopper items. Native encoder records those same indices.
var enlargedOutput=Un(M("BraindanceMachineOutput"));
var installedOutput=DiscGrid(autoRows);
Set(enlargedOutput,"Grid",installedOutput);InstallRule(enlargedOutput,installedOutput);
Set(panels[3]!,"<content>k__BackingField",upgradedBlank);
Set(panels[5]!,"<content>k__BackingField",installedOutput);
Check(ReferenceEquals(Destination(NativeDrop(Hopper(false))),upgradedBlank)==false,
    "full blank inventory does not spill a second outlet into finished output");
Check(ReferenceEquals(Destination(NativeDrop(inHopper)),installedOutput),
    "drop intake onto copier body routes to the only eligible finished-output grid");
PlaceAtMarker(installedOutput,inHopper,FindSlot(installedOutput,inHopper)!);
var oldRowDisc=Disc(masterId,source,true);
var oldRowShape=Activator.CreateInstance(N("GridShapeBuilder"),2,1)!;
Apply(N("GridShapeBuilder"),"SetDataFill",oldRowShape,(byte)1);
Apply(N("GridShapeBuilder"),"SetTransform",oldRowShape,0,2,false,0);
Set(oldRowDisc,"modifiedShape",Apply(N("GridShapeBuilder"),"Build",oldRowShape));
Put(installedOutput,oldRowDisc);
Apply(N("SaveManager"),"InitHeap",null);
foreach(var it in new[]{copier,originalDisc,paper,outHopper,inHopper,oldRowDisc}.Concat(upgradedMedia.Take(3)))
    Apply(N("SaveManager"),"AddHeap",null,it);
var upgradedSaved=Apply(N("SaveManager"),"EncodeNode",null,copier)!;
var upgradedLinks=(List<int>)N("SaveItemNode").GetField("childItemInventoryNode",flags)!.GetValue(upgradedSaved)!;
Check(upgradedLinks.SequenceEqual(new[]{legacyLinks[0],legacyLinks[1],legacyLinks[1],legacyLinks[1],legacyLinks[1],
            legacyLinks[2],legacyLinks[2]+1,legacyLinks[2]+1}),
    "native save encoder preserves source/blank/manual/output node numbers including both hoppers");
Console.WriteLine("TOTAL "+passed);

