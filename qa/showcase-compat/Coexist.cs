// Local QA only. No mod DLL is rewritten. The game runs in its standalone Mono runtime.
// Capture forecast text before rendering and supply deterministic Unity inputs. Use the
// actual referral / upgrade gates, stock, ranking, customer selection, tracking and queue.
// Client portraits and dialogue creation are outside the exercised paths.
#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Reflection;
using System.Collections;

var dir = args[0];
bool donated = args.Length > 4;
int trial = donated ? int.Parse(args[5]) : 0;
// Unity engine callbacks are unavailable in a standalone managed process.
using var unity = Mono.Cecil.ModuleDefinition.ReadModule(Path.Combine(dir, "UnityEngine.CoreModule.dll"));
var color = unity.GetType("UnityEngine.ColorUtility").Methods.Single(m => m.Name == "TryParseHtmlString").Body;
color.Instructions.Clear();
color.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ldc_I4_0));
color.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));
var frame = unity.GetType("UnityEngine.Time").Methods.Single(m => m.Name == "get_frameCount");
frame.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL;
frame.Body = new Mono.Cecil.Cil.MethodBody(frame);
frame.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ldc_I4_1));
frame.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ret));
var activeFlag = unity.GetType("UnityEngine.GameObject").Methods.Single(m => m.Name == "get_activeSelf");
activeFlag.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL;
activeFlag.Body = new Mono.Cecil.Cil.MethodBody(activeFlag);
activeFlag.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
activeFlag.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
if (donated)
{
    // Static initialization of StoreClientMono requests shader property IDs.
    var shader = unity.GetType("UnityEngine.Shader").Methods.Single(m => m.Name == "PropertyToID");
    shader.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL;
    shader.Body = new Mono.Cecil.Cil.MethodBody(shader);
    shader.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
    shader.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
    // In standalone Mono there is no Unity random service. Vary only its draw.
    var random = unity.GetType("UnityEngine.Random").Methods.Single(m => m.Name == "get_value");
    random.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL;
    random.Body = new Mono.Cecil.Cil.MethodBody(random);
    random.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_R4, (trial - .5f) / 10f));
    random.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}
using var unityBytes = new MemoryStream();
unity.Write(unityBytes);
unityBytes.Position = 0;
Assembly.Load(unityBytes.ToArray());
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(dir);
using var game = ModuleDefinition.ReadModule(Path.Combine(dir, "Assembly-CSharp.dll"), new ReaderParameters { AssemblyResolver = resolver });
var uiDef = game.GetType("ClienteleUIManager");
var output = new FieldDefinition("auditText", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, game.TypeSystem.String);
uiDef.Fields.Add(output);
void Stub(MethodDefinition m, Instruction body)
{
    m.Body = new Mono.Cecil.Cil.MethodBody(m);
    m.Body.Instructions.Add(body);
    m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}

foreach (var m in game.GetType("ShowcaseHelper").Methods.Where(x => x.Name is "GetDiscerningShopperChance" or "GetDiscerningShopperCooldownOpenings"))
    Stub(m, Instruction.Create(OpCodes.Ldc_I4_0));
foreach (var m in game.GetType("LocHelper").Methods.Where(x => (x.Name == "GetLocalizedMechanic" || x.Name == "GetLocalizedUI") && x.ReturnType.Name == "String" && x.Parameters[0].ParameterType.Name == "String"))
    Stub(m, Instruction.Create(OpCodes.Ldarg_0));
foreach (var m in game.GetType("StoreClientListDict").Methods.Where(x => x.Name == "GetClientDisplayName"))
    Stub(m, Instruction.Create(OpCodes.Ldstr, "test"));
var water = game.GetType("WaterFeatureHelper").Methods.FirstOrDefault(x => x.Name == ".cctor");
if (water != null)
{
    water.Body = new Mono.Cecil.Cil.MethodBody(water);
    water.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}

// Use the native opening gate and AddClient. Stub unrelated faction vetoes,
// visit tracking and cosmetic/dialogue factories. Pass the selected ID through.
var mgrDef = game.GetType("StoreClientManager");
var clientDef = game.GetType("StoreClient");
foreach (var m in mgrDef.Methods.Where(x => x.Name is "IsClientBlockedBySpecialist" or "IsClientBlockedByPopCulture"))
    Stub(m, Instruction.Create(OpCodes.Ldc_I4_0));
var create = game.GetType("StoreClientListDict").Methods.Single(m => m.Name == "CreateStoreClient");
create.Body = new Mono.Cecil.Cil.MethodBody(create);
var emit = create.Body.GetILProcessor();
// Each selected buyer needs a distinct object or later rows overwrite earlier rows.
emit.Emit(OpCodes.Newobj, clientDef.Methods.Single(m => m.IsConstructor && !m.IsStatic && !m.HasParameters));
emit.Emit(OpCodes.Dup);
emit.Emit(OpCodes.Ldarg_0);
emit.Emit(OpCodes.Stfld, clientDef.Fields.Single(f => f.Name == "identifier"));
emit.Emit(OpCodes.Ret);
foreach (var i in mgrDef.Methods.Single(x => x.Name == "HandleShowcaseClient").Body.Instructions)
    if (i.Operand is MethodReference mr && mr.Name == "Log")
    {
        i.OpCode = OpCodes.Pop;
        i.Operand = null;
    }

// Inventory tree, membership and callbacks remain real. No renderer or overlay is present.
var gridType = game.GetType("GameGridInventory");
foreach (var m in gridType.Methods.Where(m => m.Name == "UncheckedAccept" || m.Name == "Expel"))
{
    foreach (var op in m.Body.Instructions.ToArray())
    {
        if (!(op.Operand is MethodReference mr))
            continue;
        if (mr.Name is "SetRenderingParent" or "RemoveRenderingParent")
        {
            if (op.Next.OpCode != OpCodes.Pop || mr.Parameters.Count != 1)
                throw new InvalidOperationException("renderer IL changed");
            op.OpCode = OpCodes.Pop;
            op.Operand = null;
        }

        if (mr.Name == "ValidateShapeState" || mr.Name == "UpdateInventoryStateUI")
        {
            op.OpCode = OpCodes.Pop;
            op.Operand = null;
        }
    }
}

// Capture just the native merchandise block. Keep its actual branches, label
// lookup keys and StringBuilder. Skip the unrelated random-customer panel.
var refresh = uiDef.Methods.Single(x => x.Name == "RefreshUI").Body;
var instr = refresh.Instructions;
var end = instr.First(i => i.Operand is FieldReference f && f.Name == "normalCustomerTitleTMP").Previous;
while (instr.Last() != end)
    instr.RemoveAt(instr.Count - 1);
end.OpCode = OpCodes.Ret;
end.Operand = null;
foreach (var handler in refresh.ExceptionHandlers.Where(h => !instr.Contains(h.HandlerEnd)).ToArray())
    refresh.ExceptionHandlers.Remove(handler);
foreach (var i in instr.ToArray())
{
    if (i.Operand is MethodReference m && m.Name == "get_activeSelf")
    {
        i.Previous.Previous.OpCode = OpCodes.Nop;
        i.Previous.OpCode = OpCodes.Nop;
        i.Previous.Operand = null;
        i.OpCode = OpCodes.Ldc_I4_1;
        i.Operand = null;
    }

    if (i.Operand is FieldReference f && f.Name == "merchandiseCustomerTMP")
    {
        i.Previous.OpCode = OpCodes.Nop;
        i.OpCode = OpCodes.Nop;
        i.Operand = null;
    }

    if (i.Operand is MethodReference setter && setter.Name == "set_text")
    {
        i.OpCode = OpCodes.Stsfld;
        i.Operand = output;
    }
}

foreach (var i in game.GetType("ShowcaseHelper").Methods.Where(x => x.Name is "GetDisplayCaseCustomer" or "CreateClientByStockType").SelectMany(x => x.Body.Instructions))
    if (i.Operand is MethodReference mr && mr.Name == "Log")
    {
        i.OpCode = OpCodes.Pop;
        i.Operand = null;
    }

if (donated)
{
    var loc = game.GetType("LocHelper");
    Stub(loc.Methods.Single(m => m.Name == "Get" && m.Parameters.Count == 3), Instruction.Create(OpCodes.Ldarg_1));
    foreach (var m in loc.Methods.Where(m => m.Name is "HasEntry" or "RefreshOnLocaleChange"))
        Stub(m, Instruction.Create(m.ReturnType.Name == "Boolean" ? OpCodes.Ldc_I4_0 : OpCodes.Nop));
    // Exercise the game's actual mod CSV loader, lookup, locale fallback and formatting.
    // Only the source of the locale code and Unity's logging sink require replacement.
    var language = new FieldDefinition("auditLocale", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, game.TypeSystem.String);
    uiDef.Fields.Add(language);
    var body = game.GetType("ModHelper").Methods.Single(m => m.Name == "GetLocalized" && m.Parameters.Count == 3).Body;
    var getLocale = body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "get_SelectedLocale");
    var code = body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "get_Code");
    getLocale.OpCode = OpCodes.Ldsfld;
    getLocale.Operand = language;
    for (var i = getLocale.Next; i != code.Next; i = i.Next) { i.OpCode = OpCodes.Nop; i.Operand = null; }
    foreach (var op in game.GetType("ModLoader").Methods.Single(m => m.Name == "LoadLocalization").Body.Instructions)
        if (op.Operand is MethodReference mr && mr.DeclaringType.FullName == "UnityEngine.Debug" && mr.Parameters.Count == 1)
        { op.OpCode = OpCodes.Pop; op.Operand = null; }
}
using var gameBytes = new MemoryStream();
game.Write(gameBytes);
gameBytes.Position = 0;
var native = Assembly.Load(gameBytes.ToArray());
if (donated)
    foreach (var entry in args[3])
        Assembly.LoadFrom(args[entry == 'B' ? 1 : entry == 'D' ? 4 : 2]);
if (args[3] == "adfirst")
    Assembly.LoadFrom(args[2]);
var mod = Assembly.LoadFrom(Path.GetFullPath(args[1]));
Console.WriteLine("TEST game=" + native.GetType("ModGameVersion")!.GetProperty("Current", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) + " runtime=" + (Type.GetType("Mono.Runtime") != null ? "Mono" : "CoreCLR"));
const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type N(string name) => native.GetType(name, true)!;
Type M(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
object Un(Type t) => System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
object? Apply(Type t, string method, object? instance, params object? [] p) => t.GetMethods(flags).Single(x => x.Name == method && x.GetParameters().Length == p.Length && !x.IsGenericMethod).Invoke(instance, p);
object Static(string type, string method, params object? [] p) => Apply(M(type), method, null, p)!;
void Set(object o, string name, object? v)
{
    if (o.GetType().GetField(name, flags)is FieldInfo f)
        f.SetValue(o, v);
    else
        o.GetType().GetProperty(name, flags)!.SetValue(o, v);
}

object Read(object o, string name) => o.GetType().GetProperty(name, flags)!.GetValue(o)!;
int passed = 0, failures = 0;
void Check(bool ok, string message)
{
    if (!ok)
    {
        failures++;
        Console.WriteLine("FAIL " + message);
        return;
    }

    Console.WriteLine("PASS " + message);
    passed++;
}

object Item(string id, bool owned = true)
{
    var item = Un(N("GameItemElement"));
    Set(item, "validateLock", true);
    var tags = Activator.CreateInstance(N("TagSystem"))!;
    foreach (string member in new[] { "state", "modifiedState" })
        Set(item, member, tags);
    Set(item, "identifier", id);
    Set(item, "unitCount", 1);
    var sh = Activator.CreateInstance(N("GridShapeBuilder"), 1, 1)!;
    foreach (string member in new[] { "shape", "modifiedShape" })
        Set(item, member, sh);
    Tag(item, "IS_OWNED_TAG", owned);
    return item;
}

void Tag(object it, string key, object value)
{
    foreach (var sys in new[] { "state", "modifiedState" })
    {
        var dict = (IDictionary)Read(Read(it, sys), "dict");
        var t = Activator.CreateInstance(N("TagState"), key, key)!;
        Apply(N("TagState"), "SetEnabled", t, value is bool b ? b : true);
        if (value is int i)
            Apply(N("TagState"), "SetInt", t, i);
        else if (value is string s)
            Apply(N("TagState"), "SetString", t, s);
        dict[key] = t;
    }
}

object Grid()
{
    var grid = Un(N("GameGridInventory"));
    Set(grid, "items", Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem"))));
    return grid;
}

var store = Un(N("PlayerStore"));
N("PlayerStore").GetField("instance", flags)!.SetValue(null, store);
var shop = Un(N("EmporiumEntry"));
N("EmporiumEntry").GetField("<Instance>k__BackingField", flags)!.SetValue(null, shop);
var manager = Un(N("StoreClientManager"));
var stack = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreClient")))!;
Set(manager, "clientStack", stack);
Set(manager, "clientTracker", new Dictionary<string, int>());
Set(store, "startingPerks", Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StartingPerk"))));
var service = Un(N("StoreService"));
Set(service, "id", "BUY_REFERAL");
var services = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("StoreService")))!;
services.Add(service);
Set(store, "storeService", services);
var upgrades = (IDictionary)Activator.CreateInstance(N("PlayerStore").GetField("networkUpgrade", flags)!.FieldType)!;
foreach (string key in new[] { "SHOWCASE_I", "SHOWCASE_II" }) upgrades.Add(key, Un(N("NetworkUpgrade")));
Set(store, "networkUpgrade", upgrades);
List<(string id, string type)> Queue(int attractionValue = 100)
{
    stack.Clear();
    Set(store, "baseStoreAttractiveness", attractionValue);
    Apply(N("StoreClientManager"), "HandleShowcaseClient", manager);
    return stack.Cast<object>().Select(c => ((string)N("StoreClient").GetField("identifier", flags)!.GetValue(c)!,
        (string)N("StoreClient").GetField("attractedType", flags)!.GetValue(c)!)).ToList();
}
string Open(int attractionValue = 100)
{
    var queue = Queue(attractionValue);
    if (queue.Count == 0) return "";
    return queue.Count == 1 && queue[0].type == "BRAINDANCE_EXPANSION_MEDIA" ? queue[0].id : "wrong queue";
}
var front = Grid();
var back = Grid();
Set(shop, "<frontInvinvElement>k__BackingField", front);
Set(shop, "<backInvinvElement>k__BackingField", back);
IList Bag(object grid) => (IList)N("GameGridInventory").GetField("items", flags)!.GetValue(grid)!;
object NewDisc(object grid, long value)
{
    var disc = Item("braindance_master_tape", false);
    Set(disc, "parentInventory", grid);
    Set(disc, "unitValue", value);
    Set(disc, "unitBaseValue", value);
    Set(disc, "itemTypes", new List<string>());
    Set(disc, "itemFeatures", Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
    Bag(grid).Add(disc);
    return disc;
}

void Enable(string type) => M(type).GetField("enabled", flags)!.SetValue(null, true);
var station = Un(N("StoreStation"));
N("StoreStation").GetField("instance", flags)!.SetValue(null, station);
Set(station, "dayCounter", 10);
Set(store, "runID", "audit");
Static("ConfirmedThemeCatalog", "ReadCatalog", File.ReadAllText(Path.Combine(Path.GetDirectoryName(args[1])!, "Data", "confirmed-primary-themes.json")), null);
var showcase = Grid();
Set(shop, "<showcaseElement>k__BackingField", showcase);
const string signId = "braindance_buyback_sign";
var mounted = Item(signId);
var hanging = Grid();
Set(mounted, "parentInventory", hanging);
Set(mounted, "uniqueId", 42);
Bag(hanging).Add(mounted);
Set(station, "storeEventManager", Activator.CreateInstance(N("StoreEventManager")));
Enable("BraindanceBuyers");
Set(mounted, "itemTypes", new List<string>());
Set(mounted, "itemFeatures", Activator.CreateInstance(typeof(List<>).MakeGenericType(N("ItemFeature"))));
Set(mounted, "unitValue", 200L);
Set(mounted, "unitBaseValue", 200L);
Tag(mounted, "SHOWCASE_SPECIAL_ITEM_TAG", "braindance_expansion.ordinary_supplier_sign");
const string cat = "BRAINDANCE_EXPANSION_MEDIA";
// Install the gameplay patches on their native methods, in both orders.
var bdPatch = new Harmony("probe.bd");
var adPatch = new Harmony("probe.ad");
var panel = Un(N("ClienteleUIManager"));
void Slots(int count)
{
    Set(service, "isUsing", count >= 2);
    Set(upgrades["SHOWCASE_I"]!, "state", count >= 3 ? 2 : 0);
    Set(upgrades["SHOWCASE_II"]!, "state", count >= 4 ? 2 : 0);
    if ((int)Apply(N("PlayerStore"), "GetShowcaseTypeVisitorCount", store)! != count)
        throw new InvalidOperationException("Native referral / showcase upgrade count mismatch");
}
Slots(1);
string Screen()
{
    var outputField = N("ClienteleUIManager").GetField("auditText", flags)!;
    outputField.SetValue(null, null);
    Apply(N("ClienteleUIManager"), "RefreshUI", panel);
    return (string)outputField.GetValue(null)!;
}

List<string> Types() => (List<string>)Apply(N("ShowcaseHelper"), "GetDisplayCaseType", null)!;
List<(string, string)> Clients() => (List<(string, string)>)Apply(N("ShowcaseHelper"), "GetDisplayCaseCustomer", null)!;
void BdPatch()
{
    // Old workshop binaries have an extra scope class. Use them unchanged as negative controls.
    var oldScope = M("BraindanceBuyers").GetNestedType("ShowcaseRankingScope", flags);
    if (oldScope != null) bdPatch.CreateClassProcessor(oldScope).Patch();
    foreach (string name in new[] { "AddBraindanceToNativeRanking", "BraindanceClientType" })
        bdPatch.CreateClassProcessor(M("BraindanceBuyers+" + name)).Patch();
}

var veto = new Harmony("probe.veto");
var target = N("ShowcaseHelper").GetMethod("GetDisplayCaseType", flags)!;
veto.Patch(target, prefix: new HarmonyMethod(typeof(Veto), nameof(Veto.Skip)) { priority = Priority.First });
// A third-party stock mod can replace the input with its own list before BD runs.
veto.Patch(N("PlayerStore").GetMethod("GetTypesByValue", flags)!,
    prefix: new HarmonyMethod(typeof(Veto), nameof(Veto.Extend)) { priority = Priority.First + 100, before = new[] { "probe.bd" } });
var mode = args[3];
Console.WriteLine("Mode=" + mode + " Harmony=" + typeof(Harmony).Assembly.FullName);
if (!donated && mode != "adfirst")
    BdPatch();
if (mode == "late")
    Check(Screen().Contains("no_merch"), "early refresh without billboard");
var ordinary = ((Array)Static("ConfirmedThemeCatalog", "Ordinary")).GetValue(0)!;
var raw = Apply(M("PrimaryDefinition"), "CreateRaw", ordinary, Guid.NewGuid(), 2, Read(ordinary, "FixedBase"), "", false, false)!;
var tape = Static("Tape", "Edit", raw, Enum.Parse(M("EditKind"), "RoughCut"), Guid.NewGuid());
if (mode == "solo")
{
    var single = AddDisc(showcase, 600, 43);
    Check(Screen().Contains("type_braindance_expansion_media") && Types().Single() == cat && Clients().Single().Item2 == cat, "standalone BD");
    foreach (var variant in Veto.Variants)
    {
        Veto.Variant = variant;
        Check(Screen().Contains("type_braindance_expansion_media") && Types().SequenceEqual(new[] { cat }) &&
            Clients().SingleOrDefault().Item2 == cat && Open() == "braindance_expansion.ordinary_buyer", "standalone " + variant);
    }
    Veto.Variant = "";
    Check(Move(false, single) && Types().Count == 0 && Screen().Contains("no_merch"), "standalone removal");
    Check(Move(true, single) && Types().Single() == cat, "standalone native accept");
    Console.WriteLine($"RESULT checks={passed} failures={failures}");
    if (failures != 0)
        Environment.ExitCode = 1;
    return;
}

Assembly? mod2 = null;
object provider = null!, rec = null!;
Type B(string name) => mod2!.GetType("PawnshopBillboards." + name, true)!;
void BF(string t, string f, object? v) => B(t).GetField(f, flags)!.SetValue(null, v);
void BillboardPatch()
{
    mod2 = Assembly.LoadFrom(args[2]);
    provider = Un(N("LoadedMod"));
    var manifest = Un(N("ModManifest"));
    Set(manifest, "ID", "PawnshopBillboards");
    Set(provider, "Manifest", manifest);
    Set(provider, "IsEnabled", true);
    Set(provider, "Assembly", mod2);
    rec = Activator.CreateInstance(B("Placement"), true)!;
    Set(rec, "id", signId);
    Set(rec, "brightness", 1);
    ((IList)N("ModLoader").GetField("mods", flags)!.GetValue(null)!).Add(provider);
    BF("Core", "Enabled", true);
    BF("BillboardManager", "owner", store);
    BF("BillboardManager", "run", "audit");
    BF("BillboardManager", "initialized", true);
    BF("HangingStorage", "Inventory", hanging);
    ((IDictionary)B("BillboardManager").GetField("records", flags)!.GetValue(null)!).Add(42, rec);
    if (donated) { adPatch.PatchAll(mod2); return; }
    foreach (string name in new[] { "GetDisplayCaseType", "GetTypeTotalValue" })
        adPatch.Patch(N("ShowcaseHelper").GetMethod(name, flags)!, transpiler: new HarmonyMethod(B("HangingDisplayEffectsHook"), "Transpiler"));
    foreach (var patchName in new[] { "HangingForecastHook", "HangingSignCountHook", "AdvertisingInventoryChangeHook" })
        adPatch.CreateClassProcessor(B(patchName)).Patch();
}
if (!donated) BillboardPatch();
if (mode == "adfirst")
    BdPatch();
if (!donated) Check(Harmony.GetPatchInfo(target).Owners.Contains("probe.bd") && Harmony.GetPatchInfo(target).Owners.Contains("probe.ad"), "both Harmony owners present");
IList Visible() => (IList)Apply(B("HangingAdvertising"), "DisplayItems", null, showcase)!;
void ResetCache() => Apply(B("HangingAdvertising"), "Invalidate", null);
object AddDisc(object grid, long price, int id)
{
    var result = NewDisc(grid, price);
    Tag(result, "IS_OWNED_TAG", true);
    Set(result, "uniqueId", id);
    Tag(result, "braindance_expansion.tape_v1", (string)Apply(M("Tape"), "Encode", tape)!);
    return result;
}

bool Move(bool add, object medium) => (bool)Apply(N("GameGridInventory"), add ? "UncheckedAccept" : "Expel", showcase, medium)!;
const string typeKey = "type_braindance_expansion_media";
const string normal = "braindance_expansion.ordinary_buyer", hobby = "braindance_expansion.showcase_hobbyist", upper = "braindance_expansion.showcase_upper";
bool Sign() => (bool)Static("BuybackSign", "HasDisplayedSign");
void SetPrice(object d, long price)
{
    Set(d, "unitValue", price);
    Set(d, "unitBaseValue", price);
}

void SetTape(object d, object t) => Tag(d, "braindance_expansion.tape_v1", (string)Apply(M("Tape"), "Encode", t)!);
if (donated)
{
    const string organType = "pcc_organ", stoneType = "pcc_kidney_stone";
    var guestMod = Assembly.LoadFrom(args[4]);
    Type D(string name) => guestMod.GetType("ProbablyDonated." + name, true)!;
    var guestPatch = new Harmony("probe.donated");
    object RegisterFiles(Assembly owner, string id)
    {
        var loaded = Activator.CreateInstance(N("LoadedMod"), true)!;
        var descriptor = Un(N("ModManifest"));
        Set(descriptor, "ID", id);
        Set(descriptor, "Name", id);
        Set(loaded, "Manifest", descriptor);
        Set(loaded, "Assembly", owner);
        Set(loaded, "IsEnabled", true);
        Set(loaded, "FolderPath", Path.GetDirectoryName(owner.Location));
        ((IList)N("ModLoader").GetField("mods", flags)!.GetValue(null)!).Add(loaded);
        Apply(N("ModLoader"), "LoadLocalization", Un(N("ModLoader")), loaded);
        return loaded;
    }
    void Language(string code) => N("ClienteleUIManager").GetField("auditLocale", flags)!.SetValue(null, code);
    string Label(string key) => (string)Apply(N("TypeHelper"), "GetTypeDisplayName", null, key)!;
    Set(panel, "panel", Un(N("ClienteleUIManager").GetField("panel", flags)!.FieldType));
    Language("zh");
    foreach (char which in mode)
    {
        Console.WriteLine("INSTALL " + which);
        if (which == 'B')
        {
            bdPatch.PatchAll(mod);
            RegisterFiles(mod, "braindance_expansion");
        }
        else if (which == 'A') BillboardPatch();
        else if (which == 'D')
        {
            guestPatch.PatchAll(guestMod);
            var files = RegisterFiles(guestMod, "probably_chest_cavity");
            Apply(D("ItemTypeLocalization"), "OnModAssetsLoaded", null, files);
        }
        else throw new ArgumentException(mode);
    }
    Console.WriteLine($"PATCHES BD={bdPatch.GetPatchedMethods().Count()} D={guestPatch.GetPatchedMethods().Count()} A={adPatch.GetPatchedMethods().Count()}");
    Check(new[] { "probe.bd", "probe.donated" }.All(Harmony.GetPatchInfo(target).Owners.Contains), "both ranking owners installed");
    Check(mode.Contains("A") == (adPatch.GetPatchedMethods().Any() && mod2 != null),
        "only requested billboard integration active");
    // Load the actual embedded visitor rules, leaving unrelated NPCs and surgery UI uninitialized.
    var daily = Un(D("DailyVisits"));
    var config = Apply(D("DailyNpcCatalog"), "Load", null)!;
    Set(daily, "Catalog", config);
    var roster = Un(D("NpcRoster"));
    Set(roster, "Daily", daily);
    var visits = Un(D("NpcVisits"));
    Set(visits, "roster", roster);
    D("NpcVisits").GetField("active", flags)!.SetValue(null, visits);
    var firstDay = (int)Read(Read(config, "Director"), "FirstDay");
    var upgrade = Un(N("NetworkUpgrade"));
    upgrades.Add("probably_chest_cavity.organ_trading", upgrade);
    Set(upgrade, "state", 2);
    int day = Math.Max(firstDay, 40);
    Set(station, "dayCounter", day);
    var initial = ((List<string>)N("TypeHelper").GetField("MAJOR_TYPES_LIST", flags)!.GetValue(null)!).ToArray();
    string[] keys = { cat, organType, stoneType };
    foreach (string language in new[] { "zh", "en", "es", "ja", "ru", "zh" })
    {
        Language(language);
        var names = keys.Select(Label).ToArray();
        Console.WriteLine("LABEL " + language + " | " + string.Join(" | ", names));
        Check(names.Distinct().Count() == 3 && names.All(s => !string.IsNullOrWhiteSpace(s) && !s.Contains("?") && !s.StartsWith("type_")) &&
            (language != "zh" || names.SequenceEqual(new[] { "超梦", "器官", "肾结石" })), "localized labels " + language);
    }
    Check(Label("FOOD") == "type_food" && Label("EXTERNAL") == "type_external", "unowned labels remain native");
    Check(new[] { "BRAINDANCE_EXPANSION_UNFINISHED", "BRAINDANCE_EXPANSION_RENTAL", "BRAINDANCE_EXPANSION_COPY", "braindance_expansion.ordinary_supplier_sign" }
        .Select(Label).SequenceEqual(new[] { "未完成", "仅限出租", "复制品", "超梦" }), "other original BD labels");
    object AddProduct(string type, int value)
    {
        var product = NewDisc(showcase, value);
        Set(product, "identifier", "test_" + type);
        Set(product, "itemTypes", new List<string> { type });
        Tag(product, "IS_OWNED_TAG", true);
        Tag(product, type, true);
        return product;
    }

    // Run the same items through the game's merchandise UI, type list, buyer selection and
    // opening queue. Customers read back from clientStack must match in both order and identity.
    var media = AddDisc(showcase, 600, 45);
    var organ = AddProduct(organType, 800);
    Console.WriteLine($"ENV trial={trial} mode={mode} firstDay={firstDay} day={day} draw={(trial - .5f) / 10f:0.00}");
    int cases = 0;
    void ExpectQueue(string label, int places, params (string type, string buyer)[] expected)
    {
        Slots(places);
        var screen = Screen();
        var types = Types();
        var clients = Clients();
        var queued = Queue();
        string names = string.Concat(expected.Select(x => "- ui_clientele_buyer (" + Label(x.type) + ")\n"));
        var expectedRows = expected.Select(x => (x.buyer, x.type)).ToArray();
        bool ok = screen == names && !screen.Contains("?") && !screen.Contains("？") &&
            types.SequenceEqual(expected.Select(x => x.type)) && types.Count == types.Distinct().Count() &&
            clients.SequenceEqual(expectedRows) && queued.SequenceEqual(expectedRows) &&
            queued.Select(x => x.id).Distinct().Count() == queued.Count;
        Console.WriteLine($"CASE {label} | slots={places} | {screen.Trim().Replace("\n", " / ")} | " +
            $"types={string.Join(",", types)} | buyers={string.Join(",", clients.Select(x => x.Item1))} | " +
            $"queued={string.Join(",", queued.Select(x => x.id + "@" + x.type))} | {(ok ? "OK" : "FAIL")}");
        Check(ok, label);
        cases++;
    }

    var bd600 = (cat, hobby);
    var bd1000 = (cat, upper);
    var organ800 = (organType, "organ_upper_buyer");
    // The other mod draws a stone buyer first, excluding that NPC when it then rolls for organs.
    string DonatedBuyer(int price, bool stones, string? exclude) =>
        (string)Read(Apply(D("DailyNpcDirector"), "ShowcaseBuyer", null, config, day, price,
            (Func<double>)(() => (trial - .5f) / 10f), stones, exclude)!, "Id");
    string stoneId = DonatedBuyer(700, true, null);
    string organId = DonatedBuyer(500, false, stoneId);
    Check(new[] { stoneId, organId }.OrderBy(x => x).SequenceEqual(new[] { "organ_med_buyer", "organ_rev_medic" }),
        "distinct donor buyer pool matches 0.5.3");
    var stone700 = (stoneType, stoneId);
    ExpectQueue("organ800-bd600", 2, organ800, bd600);
    Check(Queue(99).Count == 0, "attractiveness 99 respects the original opening gate");
    ExpectQueue("one-slot-organ", 1, organ800);
    SetPrice(media, 1000);
    ExpectQueue("bd1000-organ800", 2, bd1000, organ800);
    ExpectQueue("one-slot-bd", 1, bd1000);
    SetPrice(media, 800);
    ExpectQueue("equal800", 2, organ800, bd600);
    SetPrice(media, 600);

    // A newer save has the explicit type, an older one may have only the tape tag.
    Check(Move(false, media), "take tape out before updating its saved category");
    Apply(N("GameItem"), "SetGameItemType", media, cat);
    Check(Move(true, media), "put typed tape back in the showcase");
    Veto.Variant = "prelisted";
    ExpectQueue("type-already-listed", 2, organ800, bd600);
    SetTape(media, raw);
    ExpectQueue("master-not-for-sale", 2, organ800);
    SetTape(media, tape);
    Tag(media, "IS_OWNED_TAG", false);
    ExpectQueue("unowned", 2, organ800);
    Tag(media, "IS_OWNED_TAG", true);
    Veto.Variant = "";
    Set(upgrade, "state", 0);
    ExpectQueue("organ-trading-locked", 2, bd600);
    Set(upgrade, "state", 2);
    Set(station, "dayCounter", firstDay - 1);
    Check(Types().SequenceEqual(new[] { cat }) && Queue().Count == 0, "day before donated eligibility and vanilla tutorial");
    Set(station, "dayCounter", day);

    var stone = AddProduct(stoneType, 700);
    if (mode.Contains("A")) ResetCache();
    ExpectQueue("all-three", 3, organ800, stone700, bd600);
    ExpectQueue("lower-bd-cut-off", 2, organ800, stone700);
    SetPrice(media, 1000);
    ExpectQueue("higher-bd-displaces-stone", 2, bd1000, organ800);
    SetPrice(organ, 500);
    ExpectQueue("all-three-reversed", 3, bd1000, stone700, (organType, organId));
    SetPrice(organ, 800);
    SetPrice(media, 600);

    var foodItem = AddProduct("FOOD", 650);
    if (mode.Contains("A")) ResetCache();
    ExpectQueue("plus-vanilla-food", 4, organ800, stone700, ("FOOD", "privateChef"), bd600);
    Bag(showcase).Remove(foodItem);
    Bag(showcase).Remove(stone);
    if (mode.Contains("A")) ResetCache();
    foreach (var variant in Veto.Variants)
    {
        Veto.Variant = variant;
        ExpectQueue("types-" + variant, 2, organ800, bd600);
    }
    Veto.Variant = "";
    // A daily visit already resolved by the other mod must not be granted again.
    var state = Activator.CreateInstance(D("DailyDirectorState"), true)!;
    Set(state, "LastEvaluatedDay", day);
    var data = (IDictionary)Apply(N("PlayerStore"), "ModData", store)!;
    const string stateKey = "probably_chest_cavity.npc.daily_director";
    var persisted = (string)Apply(D("DailyDirectorState"), "Save", state)!;
    data[stateKey] = persisted;
    Check(Types().SequenceEqual(new[] { organType, cat }) && Queue().SequenceEqual(new[] { (hobby, cat) }) &&
        (string)data[stateKey]! == persisted, "respect the other mod's daily visit guard and saved state");
    data.Remove(stateKey);
    Check(((List<string>)N("TypeHelper").GetField("MAJOR_TYPES_LIST", flags)!.GetValue(null)!).SequenceEqual(initial),
        "no changes to global categories");
    var visibleBefore = Screen();
    for (int i = 0; i < 25; i++)
        if (Screen() != visibleBefore) throw new InvalidOperationException("forecast changed on repeat");
    ExpectQueue("repeat-25", 2, organ800, bd600);
    Check(Move(false, media), "remove media through game inventory");
    ExpectQueue("removed", 2, organ800);
    Check(Move(true, media), "reinsert media through game inventory");
    ExpectQueue("restored", 2, organ800, bd600);
    // Another extension can refresh the UI or fail while assessing prices.
    bool nested = false;
    Veto.DuringRank = () =>
    {
        Veto.DuringRank = null;
        Check(Move(false, media), "remove the tape for a nested ranking");
        try { nested = Types().SequenceEqual(new[] { organType }); }
        finally { Check(Move(true, media), "restore the tape after nested ranking"); }
    };
    Check(Types().SequenceEqual(new[] { organType, cat }) && nested, "independent nested snapshots");
    var fault = new InvalidOperationException("foreign price failure");
    Veto.DuringRank = () => throw fault;
    bool propagated = false;
    try { Types(); }
    catch (TargetInvocationException e) when (ReferenceEquals(e.InnerException, fault)) { propagated = true; }
    finally { Veto.DuringRank = null; }
    Check(propagated, "unrelated price exceptions are not swallowed");
    Veto.Enabled = true;
    Check(Types().Count == 0 && Veto.Hits == 1, "respect another extension's forecast veto");
    Veto.Enabled = false;
    ExpectQueue("after-veto-and-error", 2, organ800, bd600);
    // A fourth extension may project a filtered list after the shelf or wall read.
    // Exercise both precedence orders only after the unmodified pair/triple cases.
    Veto.StockType = typeof(List<>).MakeGenericType(N("GameItem"));
    Veto.Hidden = media;
    veto.Patch(target, transpiler: new HarmonyMethod(typeof(Veto), nameof(Veto.FilterStock))
        { priority = trial % 2 == 0 ? Priority.High : Priority.Low });
    ExpectQueue("foreign-stock-hide-media", 2, organ800);
    Veto.Hidden = organ;
    ExpectQueue("foreign-stock-hide-organ", 2, bd600);
    Veto.Hidden = null;
    ExpectQueue("foreign-stock-restored", 2, organ800, bd600);
    Console.WriteLine($"RESULT order={mode} trial={trial} checks={passed} cases={cases} failures={failures}");
    if (failures != 0) throw new InvalidOperationException("Joint showcase assertions failed");
    return;
}
int samples = 0;
void Expect(string id, string label, bool trace = true)
{
    var text = Screen().Trim();
    var types = Types();
    var buyers = Clients();
    bool expected = id.Length > 0;
    var actual = buyers.Count == 1 ? buyers[0].Item1 : buyers.Count == 0 ? "" : "duplicate";
    var queue = Open();
    var ok = queue == id && actual == id && (expected ? types.SequenceEqual(new[] { cat }) && buyers[0].Item2 == cat && text.Split(new[] { typeKey }, StringSplitOptions.None).Length == 2 : types.Count == 0 && text.Contains("no_merch"));
    if (trace || !ok)
        Console.WriteLine($"CASE {label} | shelf={Bag(showcase).Count} BB={Visible().Count} | {text} | buyer={actual} queued={queue} | {(ok ? "OK" : "FAIL")}");
    if (!ok)
        failures++;
    samples++;
}

Expect("", "wall sign only");
// Optional negative control: disable only BD's legacy invalidation delegate,
// leaving the whole billboard mod and its public query running unmodified.
if (mode == "publiconly")
{
    M("ShowcaseCacheGuard").GetField("invalidate", flags)!.SetValue(null, null);
    Console.WriteLine("TEST public interface only");
}

// Inject stale input by replacing the backing contents without transfer
// notifications. Real Expel/UncheckedAccept and their callbacks are covered below.
var disc = AddDisc(showcase, 600, 43);
Expect(normal, "added by snapshot replacement without callbacks");
ResetCache();
Expect(normal, "fresh");
Check(Sign(), "active wall sign");
Set(rec, "brightness", 0);
Check(!Sign(), "dark wall sign");
Expect(normal, "sign off");
Check(Move(false, disc), "native Expel");
Expect("", "empty while dark");
Bag(showcase).Add(disc);
Set(disc, "parentInventory", showcase);
Expect(normal, "zero-visible short circuit");
Check(Move(false, disc) && Move(true, disc), "native UncheckedAccept");
Expect(normal, "normal transfer");
foreach (var id in new[] { "sign_water", "sign_food", "sign_material", "sign_household", "sign_firearm" })
{
    Set(mounted, "identifier", id);
    Set(rec, "id", id);
    Expect(normal, id);
}

Set(mounted, "identifier", signId);
Set(rec, "id", signId);
Set(rec, "brightness", 1);
Set(station, "dayCounter", 14);
Expect(hobby, "day 14");
Check(Open(99) == "", "native opening gate below 100");
Set(station, "dayCounter", 1);
Check(Open() == "" && Types().Single() == cat, "day one tutorial blocks opening only");
Set(store, "skipIntro", true);
Check(Open() == normal, "day one skipped tutorial");
Set(store, "skipIntro", false);
Set(station, "dayCounter", 14);
var same = AddDisc(showcase, 1100, 43);
Bag(showcase).Remove(disc);
Expect(upper, "same count and same uniqueId replacement");
Bag(showcase).Remove(same);
Bag(showcase).Add(disc);
Expect(hobby, "restore 600");
BF("BillboardManager", "busy", true);
Check(!Sign(), "busy sign");
Expect(hobby, "busy");
BF("BillboardManager", "busy", false);
BF("BillboardManager", "displayFault", true);
Check(!Sign(), "fault sign");
Expect(hobby, "display fault");
BF("BillboardManager", "displayFault", false);
Tag(mounted, "IS_OWNED_TAG", false);
Check(!Sign(), "unowned sign");
Expect(hobby, "unowned sign");
Tag(mounted, "IS_OWNED_TAG", true);
Tag(disc, "IS_OWNED_TAG", false);
Expect("", "unowned disc");
Tag(disc, "IS_OWNED_TAG", true);
SetTape(disc, raw);
Expect("", "raw master");
var black = Static("Tape", "FromBlackSupplier", Guid.NewGuid(), Guid.NewGuid(), 3);
SetTape(disc, black);
Expect("", "unmasked black");
var masked = Static("Tape", "Edit", black, Enum.Parse(M("EditKind"), "Mosaic"), Guid.NewGuid());
SetTape(disc, masked);
Expect(hobby, "masked legal");
Tag(disc, "CONTRABAND_ITEM_TAG", true);
Expect("", "native contraband");
Tag(disc, "CONTRABAND_ITEM_TAG", false);
SetTape(disc, tape);
SetPrice(disc, 0);
Expect("", "zero price");
SetPrice(disc, 600);
var food = NewDisc(showcase, 600);
Set(food, "identifier", "test_food");
Set(food, "itemTypes", new List<string> { "FOOD" });
Tag(food, "IS_OWNED_TAG", true);
if (mode != "publiconly")
{
    // This physical replacement deliberately bypasses all inventory notifications.
    Check(Types().SequenceEqual(new[] { "FOOD" }) && Clients().Single().Item1 == "privateChef", "native food tier after stale shelf");
}

ResetCache();
Check(Types().SequenceEqual(new[] { "FOOD" }) && !Screen().Contains(typeKey), "tie and one slot");
Slots(2);
Check(Types().SequenceEqual(new[] { "FOOD", cat }) && Screen().Contains(typeKey), "tie and two slots");
Slots(1);
SetPrice(food, 599);
Check(Types().SequenceEqual(new[] { cat }), "BD leads by one");
SetPrice(food, 601);
Check(Types().SequenceEqual(new[] { "FOOD" }), "food leads by one");
Bag(showcase).Remove(food);
Expect(hobby, "stale higher competitor removed");
// A real wall listing must influence the category and its selected tier together.
var wall = AddDisc(hanging, 600, 44);
var rec2 = Activator.CreateInstance(B("Placement"), true)!;
Set(rec2, "id", "braindance_master_tape");
Set(rec2, "brightness", 1);
((IDictionary)B("BillboardManager").GetField("records", flags)!.GetValue(null)!).Add(44, rec2);
ResetCache();
Expect(upper, "shelf 600 plus active hanging 600");
Check(Move(false, disc), "remove physical for wall-only case");
Expect(hobby, "wall disc only");
Set(rec2, "brightness", 0);
Expect("", "wall disc off");
Set(rec2, "brightness", 1);
Bag(showcase).Add(wall);
Expect(hobby, "duplicate reference during handoff");
Bag(showcase).Clear();
Set(rec2, "brightness", 0);
Set(wall, "parentInventory", showcase);
Bag(hanging).Remove(wall);
Bag(showcase).Add(wall);
Expect(hobby, "wall back to shelf");
Check(Move(false, wall), "clear shelf");
var major = (List<string>)N("TypeHelper").GetField("MAJOR_TYPES_LIST", flags)!.GetValue(null)!;
Check(Move(true, disc), "native add after wall");
var direct = (List<KeyValuePair<string, int>>)Apply(N("PlayerStore"), "GetTypesByValue", store, Bag(showcase), major)!;
Check(!direct.Any(x => x.Key == cat) && !major.Contains(cat), "no leakage outside showcase scope");
var unchanged = major.ToArray();
foreach (var variant in Veto.Variants)
{
    Veto.Variant = variant;
    Expect(hobby, "category list " + variant);
}
Veto.Variant = "extended";
var competing = NewDisc(showcase, 601);
Set(competing, "identifier", "other_product");
Set(competing, "itemTypes", new List<string> { "OTHER_MOD" });
Tag(competing, "IS_OWNED_TAG", true);
ResetCache();
Check(Types().SequenceEqual(new[] { "OTHER_MOD" }), "new product wins a single slot at 601");
Slots(2);
Check(Types().SequenceEqual(new[] { "OTHER_MOD", cat }), "two slots retain both mods");
SetPrice(competing, 600);
Check(Types().SequenceEqual(new[] { "OTHER_MOD", cat }), "third-party product retains tie precedence");
Slots(1);
SetPrice(competing, 599);
Expect(hobby, "BD wins over third-party product at 599");
Bag(showcase).Remove(competing);
ResetCache();
Veto.Variant = "";
Check(major.SequenceEqual(unchanged), "unchanged global major categories");
// Change the physical inventory object, as on shop re-entry.
var previous = showcase;
showcase = Grid();
Set(shop, "<showcaseElement>k__BackingField", showcase);
Expect("", "new inventory object");
showcase = previous;
Set(shop, "<showcaseElement>k__BackingField", showcase);
Expect(hobby, "restored inventory object");
// Mirror the timing of EmporiumEntry callbacks while the two actual
// AdvertisingInventoryChangeHook wrappers have the inventory marked busy.
int callbacks = 0;
Action<object, object, object> added = (item, inventory, slot) =>
{
    if (!Screen().Contains(typeKey))
        throw new Exception("add callback missed");
    callbacks++;
};
Action<object, object, object> removed = (item, inventory, slot) =>
{
    if (!Screen().Contains("no_merch"))
        throw new Exception("remove callback stale");
    callbacks++;
};
Set(showcase, "onSlotAddItemLateFunc", added);
Set(showcase, "onSlotRemoveItemEndFunc", removed);
for (int i = 0; i < 128; i++)
{
    Set(rec, "brightness", i % 2);
    if (!Move(false, disc))
        throw new Exception("remove");
    Expect("", "removed " + i, false);
    SetPrice(disc, i % 2 == 0 ? 399 : 1000);
    if (!Move(true, disc))
        throw new Exception("insert");
    Expect(i % 2 == 0 ? normal : upper, "added " + i, false);
}

Check(callbacks == 256, "256 native UI refresh callbacks");
Set(provider, "IsEnabled", false);
BF("Core", "Enabled", false);
Check(!Sign(), "inactive billboard provider");
Expect(upper, "disabled billboard");
Set(provider, "IsEnabled", true);
BF("Core", "Enabled", true);
Expect(upper, "re-enabled billboard");
if (mode == "publiconly")
{
    var query = M("ShowcaseDisplay").GetField("displayedItems", flags)!;
    var original = query.GetValue(null);
    var bad = Delegate.CreateDelegate(query.FieldType, typeof(Veto).GetMethod(nameof(Veto.BrokenProvider))!.MakeGenericMethod(N("GameItem")));
    query.SetValue(null, bad);
    Expect(upper, "wall provider unavailable");
    query.SetValue(null, original);
    Check(Sign(), "retry after provider exception");
}

Veto.Enabled = true;
var vetoed = Types();
Console.WriteLine("TEST veto hits=" + Veto.Hits + " categories=" + string.Join(",", vetoed));
Veto.Enabled = false;
Check(Veto.Hits == 1 && vetoed.Count == 0, "earlier foreign veto retained");
Expect(upper, "after veto removed");
Console.WriteLine($"RESULT checks={passed} ui+ranking+buyer+queue={samples} failures={failures}");
if (failures != 0)
    Environment.ExitCode = 1;
public static class Veto
{
    public static IEnumerable<T> BrokenProvider<T>() => throw new InvalidOperationException("simulated unavailable wall query");
    public static readonly string[] Variants = { "copy", "extended", "extended-64", "reversed", "filtered", "prelisted" };
    public static string Variant = "";
    public static Type StockType = null!;
    public static object? Hidden;
    public static IEnumerable<CodeInstruction> FilterStock(IEnumerable<CodeInstruction> instructions)
    {
        var filter = typeof(Veto).GetMethod(nameof(Visible))!.MakeGenericMethod(StockType.GetGenericArguments()[0]);
        foreach (var op in instructions)
        {
            yield return op;
            if (op.operand is MethodInfo method && method.ReturnType == StockType &&
                (method.Name == "get_childItems" || method.Name == "DisplayItems"))
                yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, filter);
        }
    }
    public static List<T> Visible<T>(List<T> stock) => stock.Where(item => !ReferenceEquals(item, Hidden)).ToList();
    public static Action? DuringRank;
    public static void Extend(ref List<string> __1)
    {
        DuringRank?.Invoke();
        if (Variant.Length == 0) return;
        __1 = new List<string>(__1);
        switch (Variant)
        {
            case "extended": __1.Add("OTHER_MOD"); break;
            case "extended-64":
                for (int i = 0; i < 64; i++) __1.Add("OTHER_MOD_" + i);
                break;
            case "reversed": __1.Reverse(); break;
            case "filtered": __1.RemoveAt(0); break;
            case "prelisted": __1.Add("BRAINDANCE_EXPANSION_MEDIA"); break;
        }
    }
    public static bool Enabled;
    public static int Hits;
    public static bool Skip(ref List<string> __result)
    {
        if (!Enabled)
            return true;
        Hits++;
        __result = new List<string>();
        return false;
    }
}
