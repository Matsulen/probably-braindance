using System.Reflection;
using System.Runtime.Loader;
using System.Collections;
var dir = args[0];
AssemblyLoadContext.Default.Resolving += (c,n) =>
{
    string path = Path.Combine(dir, n.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
};
var harmony=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir,"0Harmony.dll"));
var native = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "Assembly-CSharp.dll"));
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type H(string name) => harmony.GetType("HarmonyLib."+name,true)!;
var instance=Activator.CreateInstance(H("Harmony"),"audit.harmony");
var processor=H("Harmony").GetMethod("CreateClassProcessor")!;
var get=H("GeneralExtensions").GetMethod("HasHarmonyAttribute",flags)!;
var prepare=H("PatchClassProcessor").GetMethods(flags).Single(m=>m.Name=="RunMethod" && m.GetGenericArguments().Length==2).MakeGenericMethod(H("HarmonyPrepare"),typeof(bool));
var aux=H("PatchClassProcessor").GetField("auxilaryMethods",flags)!;

var attrs=H("PatchClassProcessor").GetField("patchMethods",flags)!;
var resolve=H("PatchTools").GetMethod("GetOriginalMethod",flags)!;
var methods=new HashSet<MethodBase>();
var il=new Dictionary<MethodBase,List<(string type,MethodInfo patch)>>();
var auxCount=0; var types=0; var errors=0; var injections=0;
foreach (var t in mod.GetTypes().Where(t=>(bool)get.Invoke(null,new object[]{t})!))
{
    ++types;
    try
    {
        var p=processor.Invoke(instance,new object[]{t})!;
        var auxs=(IDictionary)aux.GetValue(p)!;
        foreach (DictionaryEntry pair in auxs)
        {
            ++auxCount;
            Console.WriteLine($"{t} aux {pair.Key} -> {pair.Value}");
        }
        foreach (var attr in (IList)attrs.GetValue(p)!)
        {
            ++injections;
            var info=attr.GetType().GetField("info",flags)!.GetValue(attr);
            var original=(MethodBase?)resolve.Invoke(null,new object?[]{info});
            if(original==null)throw new Exception("Missing original: "+info);
            methods.Add(original);
            var kind=(attr.GetType().GetField("type",flags)!.GetValue(attr)??throw new Exception("missing role")).ToString()!;
            var injection=(MethodInfo)info!.GetType().GetField("method",flags)!.GetValue(info)!;
            // Older Harmony releases either reject this argument or silently pass false.
            if(injection.GetParameters().Any(arg=>arg.Name=="__runOriginal"))
                throw new Exception("Incompatible Harmony parameter on "+injection);
            if(!il.TryGetValue(original,out var items))il.Add(original,items=new());
            items.Add((kind,injection));
        }
        var enabled=(bool)prepare.Invoke(p,new object?[]{true,false,null,Array.Empty<object>()})!;
        if(!enabled) throw new Exception("disabled by prepare");
    }
    catch(Exception e)
    {
        ++errors;
        if (errors==1) Console.WriteLine($"{t} -> {e.GetBaseException()}");
        else if(errors<=4) Console.WriteLine($"{t} -> {e.GetBaseException().Message}");
    }
}
Console.WriteLine($"Harmony {harmony.GetName().Version} patchClasses={types} methods={methods.Count} injections={injections} auxiliary={auxCount} errors={errors}");
int ok=0,fail=0;
foreach(var (method,items) in il)
{
    try
    {
        List<MethodInfo> P(string type)=>items.Where(i=>i.type==type).Select(i=>i.patch).ToList();
        object? Infix()=>Activator.CreateInstance(typeof(List<>).MakeGenericType(H("Infix")));
        var cfg=H("MethodCreatorConfig").GetConstructors(flags).Single(c=>c.GetParameters().Length==9).Invoke(new object?[]{method,null,P("Prefix"),P("Postfix"),P("Transpiler"),P("Finalizer"),Infix(),Infix(),false});
        var creator=H("MethodCreator").GetConstructors(flags).Single(c=>c.GetParameters().Length==1).Invoke(new object?[]{cfg});
        var result=H("MethodCreator").GetMethod("CreateReplacement",flags)!.Invoke(creator,null)!;
        if(result.GetType().GetField("Item1")!.GetValue(result) is not MethodInfo replacement)throw new Exception("no replacement");
        ++ok;
    }
    catch(Exception e)
    {
        ++fail;
        Console.WriteLine($"{method.DeclaringType}.{method.Name} -> {(fail==1?e.GetBaseException().ToString():e.GetBaseException().Message)}");
    }
}
Console.WriteLine($"In-memory wrappers created={ok} failed={fail}");
errors+=fail;
return errors;
