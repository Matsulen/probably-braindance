using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;

if (args.Length != 3)
    throw new ArgumentException("Usage: <GameManagedDir> <v1.0.3 Workshop package> <candidate package>");
var game = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (c, n) =>
{
    var path = Path.Combine(game, n.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
};
var native = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(game, "Assembly-CSharp.dll"));
var old = new ModRun(args[1], "baseline");
var current = new ModRun(args[2], "candidate");
const string published = "0711FEDB43EE1AF49491972A6F4D13AD58A9C55E604E8610749ED99207D4D4B4";
if (old.DllSha != published) throw new InvalidOperationException("Control must be the exact released 1.0.3 Workshop DLL.");
Console.WriteLine("Workshop baseline " + old.DllSha);
Console.WriteLine("Candidate         " + current.DllSha);

var payloads = Scenarios.Generate();
var corpus = payloads.Select(s => new[] { s }).Concat(Scenarios.Mutations(payloads)).ToArray();
int accepted = 0, rejected = 0;
var sameField = new Func<string, bool>(s =>
{
    var reference = old.Read(s);
    var result = current.Read(s);
    if (reference == null)
    {
        rejected++;
        Check(result == null, "accepted invalid or unsupported tape", s);
        return false;
    }
    accepted++;
    Check(result != null, "rejected old tape", s);
    Check(old.Encode(reference) == current.Encode(result!), "changed canonical encoding", s);
    Check(old.Role(reference) == current.Role(result!), "changed role", s);
    Check(old.Protected(reference) == current.Protected(result!), "changed copy protection", s);
    return true;
});
foreach (var bucket in corpus)
    foreach (var text in bucket) sameField(text);
Check(!sameField(null!), "accepted null", "");
Check(!sameField(""), "accepted empty", "");
Console.WriteLine($"Corpus parity: {accepted:N0} accepted, {rejected:N0} rejected; versions 1–7.");

var testCases = payloads.Select(p => (Payload: p, Old: old.Read(p), Current: current.Read(p)))
    .Where(c => c.Old != null && c.Current != null)
    .Select(c => (c.Payload, Old: c.Old!, Current: c.Current!)).ToArray();
foreach (var overrides in new[] { old.Settings, "", Scenarios.CustomSettings, Scenarios.InvalidSettings, old.Settings })
{
    old.LoadSettings(overrides);
    current.LoadSettings(overrides);
    foreach (var f in testCases)
    {
        var decisions = new[] { old.Decisions(f.Old), current.Decisions(f.Current) };
        Check(decisions[0].SequenceEqual(decisions[1]), "different price, score or edit availability after config reload", f.Payload);
    }
    Check(old.WarningLog.SequenceEqual(current.WarningLog), "different configuration warnings", overrides);
}
Console.WriteLine($"Gameplay parity: {testCases.Length:N0} tapes × five config reloads; " +
    "valuation, complexity, work targets and edit status match; diagnostics match.");

var items = new Items(native);
var original = testCases.First(c => c.Payload.StartsWith("4|", StringComparison.Ordinal) && old.Role(c.Old) == 2);
var sampleRental = testCases.First(c => c.Payload.StartsWith("5|", StringComparison.Ordinal));
var sampleCopy = testCases.First(c => c.Payload.StartsWith("1|", StringComparison.Ordinal) && old.Role(c.Old) == 2);
var item = items.New("braindance_master_tape");
void ItemState(string data, bool expected)
{
    items.Tag(item, data);
    var a = old.ReadItem(item);
    var b = current.ReadItem(item);
    Check((a != null) == expected && (b != null) == expected, "native item eligibility differs", data);
    if (expected) Check(old.Encode(a!) == current.Encode(b!), "native encoded state differs", data);
}
ItemState(original.Payload, true);
ItemState(sampleRental.Payload, true);
ItemState("broken", false);
ItemState(original.Payload, true);
items.Count(item, 2);
ItemState(original.Payload, false);
items.Count(item, 1);
items.Name(item, "braindance_carrier");
ItemState(original.Payload, false);
ItemState(sampleCopy.Payload, true);
items.Name(item, "test_non_mod_item");
ItemState(sampleCopy.Payload, false);
Console.WriteLine("Native GameItem cache parity: replace payload, invalid payload, count and role/identifier changes.");

var marketPayloads = testCases.Where(c => c.Payload[0] >= '3' && old.Role(c.Old) == 2).ToArray();
var repeatCases = marketPayloads.Select(c =>
{
    var nativeItem = items.New(c.Payload.Split('|')[5] == Scenarios.EmptyGuid ? "braindance_master_tape" : "braindance_carrier");
    items.Tag(nativeItem, c.Payload);
    Check(old.ReadItem(nativeItem) != null && current.ReadItem(nativeItem) != null, "timing fixture not recognized", c.Payload);
    return (c.Payload, Item: nativeItem);
}).ToArray();
int resultBase;
int resultRefactored;
resultBase = MarketLoop(old, repeatCases.Length * 5);
resultRefactored = MarketLoop(current, repeatCases.Length * 5);
Check(resultBase == resultRefactored, "timing workload results differ", "");

Console.WriteLine("Paired single-thread .NET 10 measurements (seven alternating-order trials; median; managed allocations):");
PrintCase("Cold tape decode (mixed v1–v7)", n => DecodeLoop(old, n), n => DecodeLoop(current, n), 100_000);
PrintCase("Canonical encode (same tape revision)", n => EncodeLoop(old, n), n => EncodeLoop(current, n), 160_000);
PrintCase("Cold tape decode + first canonical encode", n => DecodeEncode(old, n), n => DecodeEncode(current, n), 100_000);
PrintCase("Item read + price + complexity + copy workload", n => MarketLoop(old, n), n => MarketLoop(current, n), 100_000);
PrintCase("Cold tape decode + price + complexity + copy work", n => ColdMarketLoop(old, n), n => ColdMarketLoop(current, n), 70_000);
Console.WriteLine("Measurements cover code paths, not Unity frame time, entire game startup, or overall FPS.");

int DecodeLoop(ModRun m, int repeats)
{
    int sum = 0;
    for (int i = 0; i < repeats; i++)
        sum += m.Read(testCases[i % testCases.Length].Payload) == null ? 0 : 1;
    return sum;
}
int EncodeLoop(ModRun m, int repeats)
{
    int sum = 0;
    bool isOld = ReferenceEquals(m, old);
    for (int i = 0; i < repeats; i++)
    {
        var selected = marketPayloads[i % marketPayloads.Length];
        sum += m.Encode(isOld ? selected.Old : selected.Current).Length;
    }
    return sum;
}
int DecodeEncode(ModRun m, int repeats)
{
    int sum = 0;
    for (int i = 0; i < repeats; i++)
        sum += m.Encode(m.Read(testCases[i % testCases.Length].Payload)!).Length;
    return sum;
}
int MarketLoop(ModRun m, int repeats)
{
    int sum = 0;
    for (int i = 0; i < repeats; i++)
    {
        var t = m.ReadItem(repeatCases[i % repeatCases.Length].Item)!;
        sum += m.Value(t) + m.Score(t) + m.CopyWork(t);
    }
    return sum;
}
int ColdMarketLoop(ModRun m, int repeats)
{
    int sum = 0;
    for (int i = 0; i < repeats; i++)
    {
        var t = m.Read(marketPayloads[i % marketPayloads.Length].Payload)!;
        sum += m.Value(t) + m.Score(t) + m.CopyWork(t);
    }
    return sum;
}
void PrintCase(string title, Func<int, int> a, Func<int, int> b, int n)
{
    Check(a(10_000) == b(10_000), "benchmark sums differ", title);
    var x = new (double Ns, double Bytes)[7];
    var y = new (double Ns, double Bytes)[7];
    for (int i = 0; i < x.Length; i++)
    {
        if (i % 2 == 0) { x[i] = Measure(a, n); y[i] = Measure(b, n); }
        else { y[i] = Measure(b, n); x[i] = Measure(a, n); }
    }
    double Median(IEnumerable<double> values) => values.Order().ElementAt(x.Length / 2);
    double oldNs = Median(x.Select(r => r.Ns));
    double newNs = Median(y.Select(r => r.Ns));
    Console.WriteLine(FormattableString.Invariant(
        $"{title}: {oldNs:F1} -> {newNs:F1} ns, {oldNs / newNs:F2}x; {Median(x.Select(r => r.Bytes)):F1} -> {Median(y.Select(r => r.Bytes)):F1} B/op"));
}
(double Ns, double Bytes) Measure(Func<int, int> f, int n)
{
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    int checksum = f(n);
    double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
    long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
    GC.KeepAlive(checksum);
    return (ns / n, (double)bytes / n);
}
static void Check(bool condition, string what, string input)
{
    if (!condition) throw new InvalidOperationException(what + ": " + input);
}

sealed class ModRun
{
    internal const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private readonly Assembly mod;
    internal readonly string DllSha;
    internal readonly string Settings;
    internal readonly Func<string, object?> Read;
    internal readonly Func<object, object?> ReadItem;
    internal readonly Func<object, string> Encode;
    internal readonly Func<object, int> Role, Score, Value, CopyWork;
    internal readonly Func<object, bool> Protected;
    private readonly Func<object, int, int> editStatus;
    private readonly Func<object, int> copyValue, copyContribution, discount;
    private readonly Action<string, Action<string>> settings;
    internal readonly List<string> WarningLog = new();

    internal ModRun(string package, string name)
    {
        var dir = Path.GetFullPath(package);
        var dll = Path.Combine(dir, "BraindanceExpansion.dll");
        DllSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll)));
        var ctx = new AssemblyLoadContext(name);
        ctx.Resolving += (_, request) =>
        {
            try { return AssemblyLoadContext.Default.LoadFromAssemblyName(request); }
            catch (FileNotFoundException) { return null; }
        };
        mod = ctx.LoadFromAssemblyPath(dll);
        Settings = File.ReadAllText(Path.Combine(dir, "Config", "Balance.cfg"));
        Read = Bind<Func<string, object?>>(Find("Tape", "Read"));
        ReadItem = Bind<Func<object, object?>>(Find("ExpansionMod", "ReadTape"));
        Encode = Bind<Func<object, string>>(Find("Tape", "Encode"));
        Role = Bind<Func<object, int>>(Type("Tape").GetProperty("Role", Flags)!.GetMethod!);
        Protected = Bind<Func<object, bool>>(Type("Tape").GetProperty("IsCopyProtected", Flags)!.GetMethod!);
        Score = Bind<Func<object, int>>(Find("TapeComplexity", "Score"));
        Value = Bind<Func<object, int>>(Find("TapeMarketRules", "Baseline"));
        CopyWork = Bind<Func<object, int>>(Find("TrialTuning", "Workload"));
        copyValue = Bind<Func<object, int>>(Find("TapeMarketRules", "CopyWorkValue"));
        copyContribution = Bind<Func<object, int>>(Find("TapeMarketRules", "CopyContribution"));
        discount = Bind<Func<object, int>>(Find("TapeMarketRules", "ExplicitDiscountContribution"));
        editStatus = Bind<Func<object, int, int>>(Find("Tape", "GetEditStatus"));
        settings = Bind<Action<string, Action<string>>>(Find("Balance", "Load"));
        LoadSettings(Settings);
    }

    internal void LoadSettings(string text)
    {
        WarningLog.Clear();
        settings(text, WarningLog.Add);
    }
    internal int[] Decisions(object tape)
    {
        var values = new List<int> { Score(tape), Value(tape), CopyWork(tape), copyValue(tape), copyContribution(tape), discount(tape) };
        for (int i = 0; i < 32; i++) values.Add(editStatus(tape, unchecked(1 << i)));
        return values.ToArray();
    }
    private Type Type(string name) => mod.GetType("BraindanceExpansion." + name, throwOnError: true)!;
    private MethodInfo Find(string type, string method) => Type(type).GetMethod(method, Flags)!;
    private static T Bind<T>(MethodInfo target) where T : Delegate
    {
        var signature = typeof(T).GetMethod("Invoke")!;
        var input = signature.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
        int offset = target.IsStatic ? 0 : 1;
        Expression? instance = target.IsStatic ? null : Expression.Convert(input[0], target.DeclaringType!);
        var call = Expression.Call(instance, target, target.GetParameters().Select((p, i) => Expression.Convert(input[i + offset], p.ParameterType)));
        Expression body = signature.ReturnType == typeof(void) ? call : Expression.Convert(call, signature.ReturnType);
        return Expression.Lambda<T>(body, input).Compile();
    }
}
sealed class Items
{
    private readonly Type impl, tagSystem, tagStateType;
    private readonly PropertyInfo id, count, modified, dictionary;
    private readonly MethodInfo stringSet, boolSet;
    internal Items(Assembly native)
    {
        const BindingFlags flags = ModRun.Flags;
        Type T(string name) => native.GetType(name, true)!;
        var gameItem = T("GameItem");
        impl = T("GameItemElement");
        tagSystem = T("TagSystem");
        tagStateType = T("TagState");
        id = gameItem.GetProperty("identifier", flags)!;
        count = gameItem.GetProperty("unitCount", flags)!;
        modified = gameItem.GetProperty("modifiedState", flags)!;
        dictionary = tagSystem.GetProperty("dict", flags)!;
        stringSet = tagStateType.GetMethod("SetString", flags)!;
        boolSet = tagStateType.GetMethod("SetEnabled", flags)!;
    }
    internal object New(string name)
    {
        var item = RuntimeHelpers.GetUninitializedObject(impl);
        id.SetValue(item, name);
        count.SetValue(item, 1);
        modified.SetValue(item, Activator.CreateInstance(tagSystem));
        return item;
    }
    internal void Name(object item, string name) => id.SetValue(item, name);
    internal void Count(object item, int value) => count.SetValue(item, value);
    internal void Tag(object item, string value)
    {
        const string key = "braindance_expansion.tape_v1";
        var map = (IDictionary)dictionary.GetValue(modified.GetValue(item))!;
        var tag = Activator.CreateInstance(tagStateType, [key, key])!;
        boolSet.Invoke(tag, [true]);
        stringSet.Invoke(tag, [value]);
        map[key] = tag;
    }
}
static class Scenarios
{
    internal const string EmptyGuid = "00000000000000000000000000000000";
    internal const string CustomSettings = """
        tape.price.minimum=600
        tape.price.blank=99
        tape.price.legacyMaster=199
        tape.price.legacySpecialPremium=450
        tape.copy_price_percent=91
        tape.traitValue.noise=-222
        tape.traitValue.well-known=-600
        tape.traitValue.zero-gravity=444
        tape.editValue.Denoise=400
        tape.editValue.PremiumEdit=777
        complexity.minimum=7
        complexity.theme.vacation_low=1
        complexity.theme.vacation_high=33
        complexity.theme.racing=15
        complexity.trait.well-known=10
        complexity.trait.zero-gravity=9
        complexity.edit.PremiumEdit=13
        complexity.edit.rental=11
        complexity.edit.tracked_rental=12
        advertising.explicit.pricePercent=62
        machines.duplicator.base_workload=999
        machines.duplicator.value_per_work=7
        machines.workload_percent=185
        """;
    internal const string InvalidSettings = """
        tape.price.minimum=-1
        tape.traitValue.zero-gravity=10000001
        tape.editValue.PremiumEdit=-99999
        complexity.theme.racing=9999
        complexity.edit.rental=-1
        advertising.explicit.pricePercent=120
        """;
    private static string G(int id) => id.ToString("x32", CultureInfo.InvariantCulture);
    private static string Join(params string[] parts) => string.Join('|', parts);
    internal static string[] Generate()
    {
        var rows = new List<string>();
        for (int i = 0; i < 40; i++)
        {
            var track = G(100 + i);
            var source = G(200 + i);
            var job = G(300 + i);
            var revision = G(500 + i);
            string theme = i % 4 == 0 ? "racing" : i % 4 == 1 ? "vacation" : i % 4 == 2 ? "murder" : "tower-cleaning";
            string price = i % 4 == 1 ? (100 + i * 25 % 425).ToString(CultureInfo.InvariantCulture) : i % 4 == 2 ? "1500" : "350";
            string edits = i % 3 == 0 ? "1" : i % 3 == 1 ? "32" : "20";
            string faults = i % 3 == 0 ? "low-picture-quality" : "noise,poor-quality";
            string extras = "well-known,high-picture-quality,zero-gravity,clear-audio,celebrity-recording";
            string black = i % 4 == 2 ? "1" : "0";
            rows.Add(Join("1", G(601 + i), "m", "2", EmptyGuid, EmptyGuid));
            rows.Add(Join("1", G(701 + i), "c", "3", source, job));
            rows.Add(Join("2", G(801 + i), "f", "4", track, EmptyGuid, EmptyGuid));
            rows.Add(Join("3", G(901 + i), "b", "0", EmptyGuid, EmptyGuid, EmptyGuid, EmptyGuid, "", "", "", "0", "0", "0"));
            rows.Add(Join("3", G(1001 + i), "f", "3", track, EmptyGuid, EmptyGuid, revision, "", "", "", "0", black, black));
            rows.Add(Join("4", G(1101 + i), "r", "3", EmptyGuid, EmptyGuid, EmptyGuid, EmptyGuid, theme, extras, "noise", "0", black, black, price, black));
            rows.Add(Join("4", G(1201 + i), "f", "6", track, EmptyGuid, EmptyGuid, revision, theme, extras, faults, edits, black, black, price, black));
            rows.Add(Join("4", G(1301 + i), "f", "4", track, source, job, revision, theme, extras, faults, edits, black, black, price, black));
            rows.Add(Join("5", G(1401 + i), "f", "3", track, EmptyGuid, EmptyGuid, revision, theme, extras, faults, edits, black, black, price, black, "1"));
            rows.Add(Join("6", G(1501 + i), "f", "3", track, EmptyGuid, EmptyGuid, revision, theme, extras, faults, edits, black, black, price, black, "2", "1"));
            rows.Add(Join("7", G(1601 + i), "f", "3", track, EmptyGuid, EmptyGuid, revision, "sex", "empathic-link", "", "0", "0", "0", "600", "0", "afterhours"));
            rows.Add(Join("7", G(1701 + i), "f", "3", track, EmptyGuid, EmptyGuid, track, "romance", "", "", "0", "0", "0", "5000", "0", "ultimate-romance"));
            rows.Add(Join("4", G(1801 + i), "f", "3", track, EmptyGuid, EmptyGuid, revision, theme, "well-known,high-picture-quality,heavy-gore", "well-known,poor-quality", "2", black, black, price, "4"));
        }
        return rows.ToArray();
    }

    internal static IEnumerable<string[]> Mutations(string[] rows)
    {
        var rng = new Random(412302);
        var replacement = new[] { "", "+1", "-1", "0001", "00000", "0", "040", "XYZ", "null", "x", "-", "_", "é",
            "real-pain,real-pain", "noise,", ",noise", "1\u0000", "\t", new string('a', 48), new string('a', 49),
            "4294967296", "2147483648", "4000000000", "9999999999999999999999999", "100", "1000000", "1000001",
            "well-known,noise", "00000000-0000-0000-0000-000000000000", string.Join(',', Enumerable.Range(1, 24).Select(i => "x" + i)),
            string.Join(',', Enumerable.Range(1, 25).Select(i => "x" + i)) };
        yield return [new string('|', 4096), new string('0', 4097), "\u0000", "1\n|"];
        for (int i = 0; i < 24_000; i++)
        {
            var value = rows[rng.Next(rows.Length)];
            var f = value.Split('|');
            f[rng.Next(f.Length)] = replacement[rng.Next(replacement.Length)];
            var changed = Join(f);
            yield return [changed, changed + "|", changed[..rng.Next(changed.Length)]];
        }
    }
}
