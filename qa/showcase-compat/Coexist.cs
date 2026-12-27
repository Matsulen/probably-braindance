// Local QA only. Run via Test-Showcase.ps1, never load into the game.
// Neither mod is rewritten. The game's UI text is captured before rendering.
// Fix only environmental inputs (localization, slot count, attractiveness,
// unrelated perks, graphics, and client cosmetics). Keep original buyer ranking,
// category cutoff, tier choice, inventory membership, opening gate and queue.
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
using var unityBytes = new MemoryStream();
unity.Write(unityBytes);
unityBytes.Position = 0;
Assembly.Load(unityBytes.ToArray());
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(dir);
using var game = ModuleDefinition.ReadModule(Path.Combine(dir, "Assembly-CSharp.dll"), new ReaderParameters { AssemblyResolver = resolver });
var uiDef = game.GetType("ClienteleUIManager");
var output = new FieldDefinition("auditText", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, game.TypeSystem.String);
var slots = new FieldDefinition("auditSlots", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, game.TypeSystem.Int32);
uiDef.Fields.Add(output);
uiDef.Fields.Add(slots);
void Stub(MethodDefinition m, Instruction body)
{
    m.Body = new Mono.Cecil.Cil.MethodBody(m);
    m.Body.Instructions.Add(body);
    m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
}

Stub(game.GetType("PlayerStore").Methods.Single(x => x.Name == "GetShowcaseTypeVisitorCount"), Instruction.Create(OpCodes.Ldsfld, slots));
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
var attraction = new FieldDefinition("auditAttraction", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, game.TypeSystem.Int32);
var sampleClient = new FieldDefinition("auditClient", Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, clientDef);
uiDef.Fields.Add(attraction);
uiDef.Fields.Add(sampleClient);
Stub(game.GetType("PlayerStore").Methods.Single(x => x.Name == "GetCurrentStoreAttractiveness"), Instruction.Create(OpCodes.Ldsfld, attraction));
foreach (var m in mgrDef.Methods.Where(x => x.Name.StartsWith("IsClientBlockedBy")))
    Stub(m, Instruction.Create(OpCodes.Ldc_I4_0));
foreach (var m in mgrDef.Methods.Where(x => x.Name == "TrackClient"))
    Stub(m, Instruction.Create(OpCodes.Nop));
var create = game.GetType("StoreClientListDict").Methods.Single(m => m.Name == "CreateStoreClient");
create.Body = new Mono.Cecil.Cil.MethodBody(create);
var emit = create.Body.GetILProcessor();
emit.Emit(OpCodes.Ldsfld, sampleClient);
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

using var gameBytes = new MemoryStream();
game.Write(gameBytes);
gameBytes.Position = 0;
var native = Assembly.Load(gameBytes.ToArray());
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
var shell = Un(N("StoreClient"));
N("ClienteleUIManager").GetField("auditClient", flags)!.SetValue(null, shell);
string Open(int attractionValue = 100)
{
    stack.Clear();
    N("ClienteleUIManager").GetField("auditAttraction", flags)!.SetValue(null, attractionValue);
    Apply(N("StoreClientManager"), "HandleShowcaseClient", manager);
    if (stack.Count == 0)
        return "";
    if (stack.Count != 1 || (string)N("StoreClient").GetField("attractedType", flags)!.GetValue(stack[0])! != "BRAINDANCE_EXPANSION_MEDIA")
        return "wrong queue";
    return (string)N("StoreClient").GetField("identifier", flags)!.GetValue(stack[0])!;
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
void Slots(int count) => N("ClienteleUIManager").GetField("auditSlots", flags)!.SetValue(null, count);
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
    foreach (string name in new[] { "ShowcaseRankingScope", "AddBraindanceToNativeRanking", "BraindanceClientType" })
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
if (mode != "adfirst")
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

var mod2 = Assembly.LoadFrom(args[2]);
Type B(string name) => mod2.GetType("PawnshopBillboards." + name, true)!;
var provider = Un(N("LoadedMod"));
var manifest = Un(N("ModManifest"));
Set(manifest, "ID", "PawnshopBillboards");
Set(provider, "Manifest", manifest);
Set(provider, "IsEnabled", true);
Set(provider, "Assembly", mod2);
((IList)N("ModLoader").GetField("mods", flags)!.GetValue(null)!).Add(provider);
void BF(string t, string f, object? v) => B(t).GetField(f, flags)!.SetValue(null, v);
BF("Core", "Enabled", true);
BF("BillboardManager", "owner", store);
BF("BillboardManager", "run", "audit");
BF("BillboardManager", "initialized", true);
BF("HangingStorage", "Inventory", hanging);
var rec = Activator.CreateInstance(B("Placement"), true)!;
Set(rec, "id", signId);
Set(rec, "brightness", 1);
((IDictionary)B("BillboardManager").GetField("records", flags)!.GetValue(null)!).Add(42, rec);
foreach (string name in new[] { "GetDisplayCaseType", "GetTypeTotalValue" })
    adPatch.Patch(N("ShowcaseHelper").GetMethod(name, flags)!, transpiler: new HarmonyMethod(B("HangingDisplayEffectsHook"), "Transpiler"));
foreach (var patchName in new[] { "HangingForecastHook", "HangingSignCountHook", "AdvertisingInventoryChangeHook" })
    adPatch.CreateClassProcessor(B(patchName)).Patch();
if (mode == "adfirst")
    BdPatch();
Check(Harmony.GetPatchInfo(target).Owners.Contains("probe.bd") && Harmony.GetPatchInfo(target).Owners.Contains("probe.ad"), "both Harmony owners present");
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
    public static readonly string[] Variants = { "copy", "extended", "reversed", "filtered", "prelisted" };
    public static string Variant = "";
    public static void Extend(ref List<string> __1)
    {
        if (Variant.Length == 0) return;
        __1 = new List<string>(__1);
        switch (Variant)
        {
            case "extended": __1.Add("OTHER_MOD"); break;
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
