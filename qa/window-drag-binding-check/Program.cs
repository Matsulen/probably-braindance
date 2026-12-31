using DseCecil;
using DseCecil.Cil;
var old = AssemblyDefinition.ReadAssembly(args[0]);
var newer = AssemblyDefinition.ReadAssembly(args[1]);
var game = AssemblyDefinition.ReadAssembly(args[2]);
static Instruction Lookup(AssemblyDefinition a) => a.MainModule.GetType("BraindanceExpansion.ModPaperWindow").Methods.Single(x=>x.Name=="Handle").Body.Instructions.Single(x=>x.Operand is MethodReference r && r.Name=="GetComponentInParent");
var prior=Lookup(old);
var current=Lookup(newer);
if(((MethodReference)prior.Operand).Parameters.Count!=0) throw new Exception("Expected baseline missing includeInactive");
if(((MethodReference)current.Operand).Parameters.Count!=1 || current.Previous.OpCode!=OpCodes.Ldc_I4_1) throw new Exception("Expected new lookup to pass true");
Console.WriteLine("PASS baseline GetComponentInParent() omits inactive roots; fixed DLL calls GetComponentInParent(true)");
var forwarder=game.MainModule.Types.Single(x=>x.Name=="CustomUIDragForwarder");
foreach(var n in new[]{"OnBeginDrag","OnDrag","OnEndDrag"}){
 var code=forwarder.Methods.Single(x=>x.Name==n).Body.Instructions;
 if(!code.Any(x=>x.Operand is MethodReference r && r.DeclaringType.Name=="UIDragHandler" && r.Name==n))
  throw new Exception(n+" missing target forwarding");
 Console.WriteLine("PASS native forwarder delegates "+n+" to UIDragHandler");
}
