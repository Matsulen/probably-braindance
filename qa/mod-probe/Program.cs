using System.Reflection;
using System.Runtime.Loader;
using System.Xml.Linq;
using System.Collections;
var dir=args[0];
var root=Path.GetFullPath(args[1]);
AssemblyLoadContext.Default.Resolving += (c,n)=>File.Exists(Path.Combine(dir,n.Name+".dll"))?c.LoadFromAssemblyPath(Path.Combine(dir,n.Name+".dll")):null;
var native=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"Assembly-CSharp.dll"));
var flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
LocalizationChecks.Verify(native, root);
var manifest=XDocument.Load(Path.Combine(root,"manifest.xml")).Root!;
var dllNames=manifest.Element("Assemblies")!.Elements().Select(x=>x.Value).ToArray();
var declared=manifest.Element("Capabilities")!.Elements().Select(x=>x.Value).ToArray();
var dlls=dllNames.Select(x=>Path.Combine(root,x)).ToArray();
var names=Directory.EnumerateFiles(dir,"*.dll",SearchOption.AllDirectories).Select(f=>Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
Console.WriteLine($"Managed names={names.Count}");
native.GetType("ModLoader")!.GetField("gameAssemblyNames",flags)!.SetValue(null,names);
var scan=native.GetType("ModScanner")!.GetMethod("ScanWithInactiveBuilds",flags)!.Invoke(null,new object[]{dlls,dllNames.Select(x=>Path.GetFileNameWithoutExtension(x)).ToArray(),root,true,Array.Empty<string>()})!;
object field(string id)=>scan.GetType().GetField(id,flags)!.GetValue(scan)!;
string show(object o)=>string.Join(", ",((IEnumerable)o).Cast<object>());
Console.WriteLine($"methods={field("MethodsScanned")} error=[{field("Error")}] hard=[{show(field("HardFlags"))}] pending=[{show(field("Pending"))}]");
Console.WriteLine($"findings={show(field("Findings"))}");
var dif=native.GetType("ModCapability")!.GetMethod("Undeclared",flags)!.Invoke(null,new object[]{field("Capabilities"),declared})!;
Console.WriteLine($"detected=[{show(field("Capabilities"))}] declared=[{show(declared)}] undeclared=[{show(dif)}]");
if (!string.IsNullOrEmpty(Convert.ToString(field("Error"))) || show(field("HardFlags")).Length!=0 ||
    show(field("Pending")).Length!=0 || show(dif).Length!=0)
    throw new InvalidOperationException("Game scanner or capability check failed");
var mod=AssemblyLoadContext.Default.LoadFromAssemblyPath(dlls.Single());
LocalizationChecks.VerifyStoryResolver(native, mod, root);
var cfg=mod.GetType("BraindanceExpansion.Balance")!;
var price=mod.GetType("BraindanceExpansion.BetterFeelCheckout")!;
var rng=native.GetType("RNG")!.GetMethod("CalculatePercentageOff",flags)!;
foreach(int p in new[]{100,101,102,109,110}){
 cfg.GetMethod("Load",flags)!.Invoke(null,new object?[]{$"items.chip_explicit_ad_price={p}",null});
 var quote=price.GetProperty("IntroPairPrice",flags)!.GetValue(null);
 var real=rng.Invoke(null,new object[]{300+p,-10});
 Console.WriteLine($"chip prices={p}+300 d=10% mod={quote} game={real}");
}

var targets=new List<string>();
foreach (var type in mod.GetTypes()) {
 foreach (var a in type.CustomAttributes.Where(attr=>attr.AttributeType.Name=="HarmonyPatch")){
    var par=a.ConstructorArguments;
    var cls=(Type)par[0].Value!;
    var name=(string)par[1].Value!;
    var sig=par.Count>2?((IEnumerable<CustomAttributeTypedArgument>)par[2].Value!).Select(p=>(Type)p.Value!).ToArray():null;
    var m=sig!=null?cls.GetMethod(name,flags,null,sig,null):cls.GetMethod(name,flags);
    if(m==null) throw new Exception("missing "+type.Name);
    foreach(var patch in type.GetMethods(flags).Where(z=>z.Name=="Prefix"||z.Name=="Postfix"||z.Name=="Finalizer")){
       foreach(var p in patch.GetParameters()){
          if(p.Name!.StartsWith("___")) {
             if(cls.GetField(p.Name.Substring(3),flags)==null) Console.WriteLine($"check injected field {cls.Name} {p.Name}");
          } else if(!p.Name.StartsWith("__")&&!m.GetParameters().Any(q=>q.Name==p.Name)) Console.WriteLine($"check param {cls.Name} {p.Name}");
       }
    }
    targets.Add(cls.Name+"."+name+"("+string.Join(",",m.GetParameters().Select(p=>p.ParameterType.Name))+")");
 }
}
Console.WriteLine($"{targets.Count} attributes, {targets.Distinct().Count()} targets. Overlaps: {string.Join(" / ",targets.GroupBy(x=>x).Where(g=>g.Count()>1).Select(g=>g.Key+" x"+g.Count()))}");
var node=native.GetType("SaveManager")!.GetMethod("DecodeNodesInternal",flags)!;
Console.WriteLine($"DecodeNodesInternal #2 {node.GetMethodBody()!.LocalVariables[2].LocalType}");
foreach(var cl in new[]{"StoreEventManager","StoreClientListInformation"}){
 foreach(var f in native.GetType(cl)!.GetFields(flags).Where(f=>f.Name is "normalEventBlueprints" or "informationList" or "informationListProba" or "informationEventIds"))
  Console.WriteLine($"{cl}.{f.Name} public={f.IsPublic} static={f.IsStatic} {f.FieldType}");
}
var asmItem=native.GetType("GameItem")!;
var slotCls=native.GetType("GameSlotInventory")!;
var modType=(string s)=>mod.GetType("BraindanceExpansion."+s)!;
object MakeItem(string label){
 var it=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(native.GetType("GameItemElement")!);
 asmItem.GetProperty("unitCount",flags)!.SetValue(it,1);
 asmItem.GetProperty("identifier",flags)!.SetValue(it,label);
 asmItem.GetProperty("modifiedState",flags)!.SetValue(it,Activator.CreateInstance(native.GetType("TagSystem")!));
 return it;
}
object SetTag(object it,string key,string prop,object value){
 var ts=asmItem.GetProperty("modifiedState",flags)!.GetValue(it)!;
 var map=(IDictionary)ts.GetType().GetProperty("dict",flags)!.GetValue(ts)!;
 var t=Activator.CreateInstance(native.GetType("TagState")!,new object[]{key,key})!;
 t.GetType().GetMethod(prop,flags)!.Invoke(t,new[]{value});
 map[key]=t;
 return it;
}
object CallStatic(string type,string method,params object[] par)=>native.GetType(type)!.GetMethod(method,flags,null,par.Select(p=>p.GetType()).ToArray(),null)!.Invoke(null,par)!;
var itChip=MakeItem("braindance_edit_chip_test");
var sampleSlot=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(slotCls);
var chipCallback=modType("OvernightEditor").GetNestedType("<>c",flags)!;
// Match the native machine checks without depending on compiler-generated field numbers.
MethodInfo FirstSlotPredicate(Type closure) => closure.GetMethods(flags)
    .Where(m => m.Name.StartsWith("<.ctor>",StringComparison.Ordinal) && m.ReturnType==typeof(bool)
        && m.GetParameters().Length==2)
    .OrderBy(m=>m.MetadataToken).First();
var chipPredicate=FirstSlotPredicate(chipCallback);
var slotProp=slotCls.GetProperty("mayInventoryAddItemFunc",flags)!;
slotProp.SetValue(sampleSlot,chipPredicate.CreateDelegate(slotProp.PropertyType,chipCallback.GetField("<>9",flags)!.GetValue(null)));
Console.WriteLine("chip owned="+CallStatic("GeneralHelper","IsItemOwned",itChip)+" MayOwnershipAcceptItem="+CallStatic("GeneralHelper","MayOwnershipAcceptItem",itChip,sampleSlot)+" BoxAccepts="+modType("BraindanceStorage").GetMethod("Accepts",flags)!.Invoke(null,new[]{itChip})+" Editor.MayHaveValidInventorySlot="+slotCls.GetMethod("MayHaveValidInventorySlot",flags)!.Invoke(sampleSlot,new[]{itChip}));
var machineItem=SetTag(SetTag(MakeItem("braindance_editor"),"MACHINERY_DRAWN_POWER_BASE","SetInt",4),"machinery_drawn_power","SetInt",8);
CallStatic("ModuleHelper","ApplyModifiedPower",machineItem);
Console.WriteLine("old power=8 new BASE=4 after ApplyModifiedPower="+CallStatic("MachineryHelper","GetMachinePowerUsage",machineItem));
cfg.GetMethod("Load",flags)!.Invoke(null,new object?[]{"machines.duplicator.speed=1\nmachines.editor.speed=1\nsupply.dark_lamp_native_skip_days=0",null});
foreach (string cls in new[]{"TrialTuning","EditorTuning"}) Console.WriteLine(cls+" speed(1,-16%,0%)="+modType(cls).GetMethod("Speed",flags)!.Invoke(null,new object[]{-16,0}));
Console.WriteLine("skip_days=0 target=thief MinimumGap="+modType("DarkLampVisitCooldown").GetMethod("MinimumGap",flags)!.Invoke(null,new object[]{"thief"}));
var slotTag=slotCls.GetField("currentItem",flags)!;
slotTag.SetValue(sampleSlot,itChip);
var single=modType("ExpansionMod").GetMethod("Single",flags)!;
var paramSlot=new[]{sampleSlot};
for(int i=0;i<2000;i++)single.Invoke(null,paramSlot);
long allocStart=GC.GetAllocatedBytesForCurrentThread();
for(int i=0;i<20000;i++)single.Invoke(null,paramSlot);
long resAlloc=GC.GetAllocatedBytesForCurrentThread()-allocStart;
var fast=slotCls.GetProperty("childItem",flags)!.GetMethod!;
for(int i=0;i<2000;i++) fast.Invoke(sampleSlot,null);
allocStart=GC.GetAllocatedBytesForCurrentThread();
for(int i=0;i<20000;i++) fast.Invoke(sampleSlot,null);
Console.WriteLine($"20000x slot reads Single={resAlloc}B childItem={GC.GetAllocatedBytesForCurrentThread()-allocStart}B");
var manifestObject=Activator.CreateInstance(native.GetType("ModManifest")!)!;
string id=manifest.Element("ID")!.Value;
manifestObject.GetType().GetField("ID",flags)!.SetValue(manifestObject,id);
var lm=Activator.CreateInstance(native.GetType("LoadedMod")!)!;
lm.GetType().GetField("Manifest",flags)!.SetValue(lm,manifestObject);
lm.GetType().GetField("FolderPath",flags)!.SetValue(lm,root);
var table=(IList)native.GetType("ModLoader")!.GetField("mods",flags)!.GetValue(null)!;
Console.WriteLine($"GetModFolder pre-registration=[{CallStatic("ModHelper","GetModFolder",id)}]");
table.Add(lm);
var textFromAPI=(string)CallStatic("ModHelper","ReadModFileText",id,"Config/Balance.cfg");
Console.WriteLine($"ReadModFileText after registration equals Balance.cfg: {textFromAPI==File.ReadAllText(Path.Combine(root,"Config","Balance.cfg"))}");
var secCls=native.GetType("SecData")!;
var sec=Activator.CreateInstance(secCls)!;
var crimeNames=(List<string>)secCls.GetField("crimeTypes",flags)!.GetValue(sec)!;
var crimeValues=(List<int>)secCls.GetField("crimeAmount",flags)!.GetValue(sec)!;
var ids=modType("BlackBraindanceCrime");
crimeNames.Add((string)ids.GetField("CrimeId",flags)!.GetRawConstantValue()!);
crimeValues.Add(1200);
foreach(var metric in new[]{"GetTotalTraffickingCrimes","GetContrabandTotalCrimeValue","IsStringOperation"})Console.WriteLine("unpatched black1200 "+metric+"="+secCls.GetMethod(metric,flags)!.Invoke(sec,null));
var tt=modType("Tape");
var rc=modType("RecordingContent").GetMethod("Read",flags)!.Invoke(null,new object[]{"food","","",Enum.Parse(modType("EditKind"),"None"),false,false,250,0,Enum.Parse(modType("RentalMode"),"Standard"),true})!;
var fi=tt.GetConstructors(flags).Single().Invoke(new object[]{Guid.NewGuid(),Enum.Parse(modType("TapeRole"),"Finished"),3,Guid.NewGuid(),Guid.NewGuid(),Guid.Empty,Guid.Empty,rc});
var code=(string)tt.GetMethod("Encode",flags)!.Invoke(fi,null)!;
var unowned=SetTag(MakeItem("braindance_master_tape"),"braindance_expansion.tape_v1","SetString",code);
var copier=modType("Duplicator").GetNestedType("<>c",flags)!;
var slot0=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(slotCls);
var tapePredicate=FirstSlotPredicate(copier);
slotProp.SetValue(slot0,tapePredicate.CreateDelegate(slotProp.PropertyType,copier.GetField("<>9",flags)!.GetValue(null)));
Console.WriteLine($"v{code[0]} tape owned={CallStatic("GeneralHelper","IsItemOwned",unowned)} copier.MayHaveValidInventorySlot={slotCls.GetMethod("MayHaveValidInventorySlot",flags)!.Invoke(slot0,new[]{unowned})}");
var get=System.Linq.Expressions.Expression.Parameter(typeof(object),"slot");
var arg=System.Linq.Expressions.Expression.Convert(get,slotCls);
var call=System.Linq.Expressions.Expression.Call(single,arg);
var prop=System.Linq.Expressions.Expression.Call(arg,fast);
var from=System.Linq.Expressions.Expression.Lambda<Func<object,object>>(call,get).Compile();
var direct=System.Linq.Expressions.Expression.Lambda<Func<object,object>>(prop,get).Compile();
long Measure(Func<object,object> f){
  for(int i=0;i<3000;i++) f(sampleSlot);
  long before=GC.GetAllocatedBytesForCurrentThread();
  for(int i=0;i<20000;i++) if(!ReferenceEquals(itChip,f(sampleSlot)))throw new Exception("mismatch");
  return GC.GetAllocatedBytesForCurrentThread()-before;
}
Console.WriteLine($"20000x (compiled delegates) Single={Measure(from)}B childItem={Measure(direct)}B");
