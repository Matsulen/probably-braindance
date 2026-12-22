using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;

// Optional, read-only sample compatibility test. Takes a user-selected ES3 directory;
// no names, IDs, save files or game data are copied into the release package.
var dir = args[0];
AssemblyLoadContext.Default.Resolving += (c,n) =>
{
    var file=Path.Combine(dir,n.Name+".dll");
    return File.Exists(file)?c.LoadFromAssemblyPath(file):null;
};
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
Type Get(string name) => mod.GetType("BraindanceExpansion."+name,true)!;
var root=Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
var catalog=Get("ConfirmedThemeCatalog");
catalog.GetMethod("ReadCatalog",flags)!.Invoke(null,new object?[]{
    File.ReadAllText(Path.Combine(root,"Data","confirmed-primary-themes.json")),null});
var lookup=catalog.GetMethod("Find",flags)!;
var parseContract=Get("ActorContract").GetMethod("Read",flags)!;
var find=lookup.CreateDelegate(parseContract.GetParameters()[1].ParameterType);
var booking=new Regex("""braindance_expansion:actor_(upper|dark)_contract_v1":"([^"]+)""");
var street=new Regex("""braindance_expansion:sign_recordings_v1":"([^"]+)""");
int streetOrders=0;
int contracts=0,deliveries=0;
var tag = new Regex("""TYPE-STRING_braindance_expansion\.(tape_v1|editor_job_v1|copy_job_v1)","valueEnabled":true,"internalValueString":"([^"]+)""");
var batch = new Regex("""braindance_expansion:betterfeel_first_batch_v1":"([^"]+)""");
var shape = new Regex("""identifier":"braindance_storage_case"[^{}]*"itemShape":\{[^}]*?"<width>k__BackingField":(\d+),"<height>k__BackingField":(\d+)""");
var phone = new Regex("""locID":"braindance_expansion_betterfeel_phone_name","dialogFuncId":"braindance_expansion.betterfeel.contact""");
int saves=0,tapes=0,copy=0,edit=0,batches=0,boxes=0,contacts=0,matched=0,invalid=0;
using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
void Verify(object obj) => hash.AppendData(Encoding.UTF8.GetBytes((string)obj.GetType().GetMethod("Encode",flags)!.Invoke(obj,null)!+"\n"));
foreach(string file in Directory.EnumerateFiles(args[2],"save_*.es3").Order(StringComparer.Ordinal))
{
    var raw=File.ReadAllText(file);
    if (!raw.Contains("braindance_expansion")) continue;
    saves++;
    var s=raw.Replace("\\\"","\"");
    var media=new List<object>();
    var jobs=new List<object>();
    foreach(Match m in street.Matches(s))
    {
        var argsForOrders=new object?[]{m.Groups[1].Value,null};
        if(!(bool)Get("StreetOrder").GetMethod("TryRead",flags)!.Invoke(null,argsForOrders)!)
        { invalid++;continue; }
        foreach(object order in (System.Collections.IEnumerable)argsForOrders[1]!)
        {
            var id=(string)Get("StreetOrder").GetProperty("Theme",flags)!.GetValue(order)!;
            var master=Get("StreetOrder").GetMethod("BuildDelivery",flags)!.Invoke(order,
                new object?[]{int.MaxValue,lookup.Invoke(null,new object[]{id}),3});
            if(master==null)invalid++;
            else streetOrders++;
        }
    }
    foreach(Match m in booking.Matches(s))
    {
        var value=m.Groups[2].Value;
        var order=parseContract.Invoke(null,new object[]{value,find});
        if(order==null || (string)order.GetType().GetMethod("Encode",flags)!.Invoke(order,null)! != value)
        { invalid++; continue; }
        contracts++;
        var parts=value.Split('|');
        if(parts[4]!="1")continue;
        var id=parts[6].Split(',')[int.Parse(parts[5])].Split(':')[0];
        var theme=lookup.Invoke(null,new object[]{id});
        var delivered=order.GetType().GetMethod("BuildDelivery",flags)!.Invoke(order,
            new object?[]{int.Parse(parts[3]),theme,3,false});
        if(delivered==null){invalid++;continue;}
        var content=delivered.GetType().GetProperty("Content",flags)!.GetValue(delivered)!;
        if((string)content.GetType().GetProperty("PrimaryTheme",flags)!.GetValue(content)! != id)
        {invalid++;continue;}
        deliveries++;
    }
    foreach(Match m in tag.Matches(s))
    {
        string kind=m.Groups[1].Value switch { "tape_v1"=>"Tape","copy_job_v1"=>"CopyJob", _=>"EditorJob" };
        var obj=Get(kind).GetMethod("Read",flags)!.Invoke(null,new object[]{m.Groups[2].Value});
        if(obj==null){invalid++; continue;}
        Verify(obj);
        if(kind=="Tape"){tapes++; media.Add(obj);}
        else if(kind=="CopyJob"){copy++; jobs.Add(obj);}
        else edit++;
    }
    foreach(var job in jobs)
    {
        bool Matches(object a,object b) => (bool)job.GetType().GetMethod("Matches",flags)!.Invoke(job,new[]{a,b})!;
        if (media.Any(t=>(bool)job.GetType().GetMethod("CommittedTo",flags)!.Invoke(job,new[]{t})!) ||
            media.Any(a=>media.Any(b=>Matches(a,b)))) matched++;
    }
    foreach(Match m in batch.Matches(s))
    {
        var p=new object?[]{m.Groups[1].Value,null};
        if(!(bool)Get("BetterFeelFirstBatch").GetMethod("TryDecode",flags)!.Invoke(null,p)!){invalid++;continue;}
        Verify(p[1]!); batches++;
    }
    boxes+=shape.Matches(s).Count(m=>m.Groups[1].Value=="3" && m.Groups[2].Value=="2");
    contacts+=phone.Matches(s).Count;
}
Console.WriteLine($"saves={saves} tapes={tapes} copy={copy} matched={matched} edit={edit} batches={batches} legacyBoxes={boxes} contacts={contacts} contracts={contracts} deliveries={deliveries} street={streetOrders} invalid={invalid}");
Console.WriteLine("Aggregate canonical state "+Convert.ToHexString(hash.GetHashAndReset()));
return saves>0 && tapes>0 && invalid==0 && matched==copy ? 0 : 1;
