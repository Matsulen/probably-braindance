using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

// The executable loads the published mod unchanged. Unity cannot draw in a console,
// so intercept only the headless boundaries in a private, in-memory game image.
// Keep the tool's actual selection/use delegates, machine events, power draw,
// progress, job tags, tape commit, locks and native inventory transfer.
var dir = args[0];
AssemblyLoadContext.Default.Resolving += (ctx, name) =>
{
    var path = Path.Combine(dir, name.Name + ".dll");
    return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
};
using var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(dir);
using var game = ModuleDefinition.ReadModule(Path.Combine(dir, "Assembly-CSharp.dll"), new ReaderParameters { AssemblyResolver = resolver });
MethodDefinition G(string type, string name, int argc = -1) => game.GetType(type).Methods.Single(m => m.Name == name && (argc < 0 || m.Parameters.Count == argc));
MethodReference Mock(string name) => game.ImportReference(typeof(Shims).GetMethod(name)!);
ILProcessor Replace(MethodDefinition m)
{
    m.Body = new Mono.Cecil.Cil.MethodBody(m);
    return m.Body.GetILProcessor();
}
void Ignore(string type, string name)
{
    foreach (var m in game.GetType(type).Methods.Where(m => m.Name == name && m.ReturnType.Name == "Void"))
        Replace(m).Emit(OpCodes.Ret);
}
// Only replace the factory's call to Directory<GameItem>.Empty(). All game code
// that configures and dispatches the disposable tool itself still runs.
{
    var factory = G("ToolDirectory", "CreateTurboBooster");
    var empty = factory.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference m && m.Name == "Empty");
    var il = factory.Body.GetILProcessor();
    il.InsertBefore(empty, il.Create(OpCodes.Pop));
    empty.OpCode = OpCodes.Call;
    empty.Operand = Mock("NewTool");
    il.InsertAfter(empty, il.Create(OpCodes.Castclass, game.GetType("GameItem")));
    var sprite = Replace(G("GameItem", "SetSpriteAndShape"));
    sprite.Emit(OpCodes.Ldarg_0);
    sprite.Emit(OpCodes.Ret);
    // Observe the actual format arguments before the headless lookup returns the key.
    var localized = G("ModHelper", "GetLocalized", 3);
    var first = localized.Body.Instructions[0];
    var observe = localized.Body.GetILProcessor();
    observe.InsertBefore(first, observe.Create(OpCodes.Ldarg_1));
    observe.InsertBefore(first, observe.Create(OpCodes.Ldarg_2));
    observe.InsertBefore(first, observe.Create(OpCodes.Call, Mock("ObserveLabel")));
    var loc = Replace(G("LocHelper", "GetLocalizedItem"));
    loc.Emit(OpCodes.Ldarg_0);
    loc.Emit(OpCodes.Ret);
}
Ignore("AudioHelper", "InitPlasticMachinery");
Ignore("PowerHelper", "UpdateEnergyCreditSprite");
Ignore("Debug", "Log");
Ignore("Debug", "LogWarning");
Ignore("MachineryProgressBar", "Validate");
Ignore("MachineryText", "Validate");
foreach (var m in game.GetType("MachineryText").Methods.Where(m => m.Name == "SetText" || m.Name == "GetText"))
{
    var il = Replace(m);
    if (m.ReturnType.Name != "Void") il.Emit(OpCodes.Ldnull);
    il.Emit(OpCodes.Ret);
}
Ignore("MachineryStack", "Validate");
Ignore("SelectableElement", "SetHidden");
Ignore("SelectableElement", "SetDisabled");
Ignore("OverlayHandler", "UpdateInventoryStateUI");
foreach (var m in game.GetType("PixelElement").Methods.Where(m => m.Name == "RemoveRenderingParent" || m.Name == "SetRenderingParent"))
{
    var il = Replace(m);
    il.Emit(OpCodes.Ldc_I4_1);
    il.Emit(OpCodes.Ret);
}
Ignore("GameSlotInventory", "Validate");
Ignore("PixelWindow", "Validate");
Ignore("GameGridInventory", "Validate");
foreach (var m in game.GetType("GameItem").Methods.Where(m => m.Name == "SetSpriteQuick"))
{
    var il = Replace(m);
    if (m.ReturnType.Name != "Void") il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ret);
}
// Count exactly which object the game asks to destroy, without deleting a real
// item. Count turbo audio requests without initializing an audio device.
{
    var il = Replace(G("GameItemElement", "Destroy"));
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Call, Mock("Destroy"));
    il.Emit(OpCodes.Ret);
    var au = Replace(G("AudioManager", "get_Instance"));
    au.Emit(OpCodes.Call, Mock("Audio"));
    au.Emit(OpCodes.Castclass, game.GetType("AudioManager"));
    au.Emit(OpCodes.Ret);
    var play = Replace(G("AudioManager", "Play2", 1));
    play.Emit(OpCodes.Ldarg_1);
    play.Emit(OpCodes.Call, Mock("Play"));
    play.Emit(OpCodes.Ret);
}
// The scheduler, link lookup, ordering/filter logic and actual native transfer
// remain intact. Headless fixture substitutes only scene discovery and colours.
{
    var swatch = Replace(G("HopperHelper","Swatch"));
    // Avoid creating a managed reference to a Unity type in the test executable.
    var colorType = G("HopperHelper","Swatch").ReturnType;
    var local = new VariableDefinition(colorType);
    G("HopperHelper","Swatch").Body.Variables.Add(local);
    swatch.Emit(OpCodes.Ldloca_S,local);
    swatch.Emit(OpCodes.Initobj,colorType);
    swatch.Emit(OpCodes.Ldloc_0);
    swatch.Emit(OpCodes.Ret);
    var away=Replace(G("HopperHelper","IsAway"));
    away.Emit(OpCodes.Ldc_I4_0);away.Emit(OpCodes.Ret);
    var all=Replace(G("PlayerStore","FindAllItem",1));
    all.Emit(OpCodes.Call,Mock("HopperItems"));
    all.Emit(OpCodes.Castclass,G("PlayerStore","FindAllItem",1).ReturnType);
    all.Emit(OpCodes.Ret);
    foreach(var type in new[]{"MachineFeedDispenser","MachineBlender"})
    {
        // Scene-specific blend caches cannot exist in this machine fixture.
        var flush=Replace(G(type,"FlushPendingAutoBlend"));
        flush.Emit(OpCodes.Ldc_I4_0);flush.Emit(OpCodes.Ret);
    }
}
// Replace only the uninitialized item directory lookup. The game's own slip
// builder, ownership, counter admission, version ordering and save dictionary run.
{
    var create = G("PreBuiltItemHelper", "CreatePaperWithText");
    var item = create.Body.Instructions.Single(i => i.Operand is MethodReference m && m.DeclaringType.Name == "DirectoryMaster" && m.Name == "Item");
    item.Operand = Mock("NewPaper");
    var il = create.Body.GetILProcessor();
    il.InsertAfter(item, il.Create(OpCodes.Castclass, game.GetType("GameItem")));
}
using var bytes = new MemoryStream();
game.Write(bytes);
bytes.Position = 0;
var native = AssemblyLoadContext.Default.LoadFromStream(bytes);
var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type N(string name) => native.GetType(name, true)!;
Type M(string name) => mod.GetType("BraindanceExpansion." + name, true)!;
object Un(Type t) => RuntimeHelpers.GetUninitializedObject(t);
object? Apply(Type t, string method, object? instance, params object?[] p) => t.GetMethods(flags).Single(x => x.Name == method && x.GetParameters().Length == p.Length && !x.IsGenericMethod).Invoke(instance, p);
object Static(string type, string method, params object?[] p) => Apply(M(type), method, null, p)!;
void Set(object o, string name, object? v)
{
    if (o.GetType().GetField(name, flags) is FieldInfo f) f.SetValue(o, v);
    else o.GetType().GetProperty(name, flags)!.SetValue(o, v);
}
object Read(object o, string name) => o.GetType().GetProperty(name, flags)!.GetValue(o)!;
int passed = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception("FAIL " + message); Console.WriteLine("PASS " + message); passed++; }
object Item(string id, bool owned = true)
{
    var item = Un(N("GameItemElement"));
    Set(item, "validateLock", true);
    foreach (var member in new[] { "itemTypes", "itemFeatures" })
    {
        var field = N("GameItem").GetField(member, flags)!;
        field.SetValue(item, Activator.CreateInstance(field.FieldType));
    }
    // As in machine-checks, initialize both tag stores in this
    // no-render fixture. Native ValidateShapeState still refreshes tags.
    var tags = Activator.CreateInstance(N("TagSystem"))!;
    foreach (string member in new[] { "state", "modifiedState" }) Set(item, member, tags);
    Set(item, "identifier", id); Set(item, "unitCount", 1);
    var sh = Activator.CreateInstance(N("GridShapeBuilder"), 1, 1)!;
    foreach (string member in new[] { "shape", "modifiedShape" }) Set(item, member, sh);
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
        if (value is int i) Apply(N("TagState"), "SetInt", t, i);
        else if (value is string s) Apply(N("TagState"), "SetString", t, s);
        dict[key] = t;
    }
}
object Slot(object? current = null) { var slot = Un(N("GameSlotInventory")); Set(slot, "currentItem", current); return slot; }
object Grid() { var grid = Un(N("GameGridInventory")); Set(grid, "items", Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))); N("TagSystem").GetField("<dict>k__BackingField", flags)!.SetValue(grid, Activator.CreateInstance(N("TagSystem").GetProperty("dict",flags)!.PropertyType)); return grid; }
IList Contents(object grid) => (IList)N("GameGridInventory").GetField("items", flags)!.GetValue(grid)!;
object DiscGrid(int rows = 3)
{
    var grid = Grid();
    var gridShape = Activator.CreateInstance(N("GridShapeBuilder"), 2, rows)!;
    Apply(N("GridShapeBuilder"), "SetDataFill", gridShape, (byte)0);
    Apply(N("GridShapeBuilder"), "SetDataOutside", gridShape, (byte)1);
    Set(grid, "inventoryShape", Apply(N("GridShapeBuilder"), "Build", gridShape));
    return grid;
}
void Put(object grid, object it)
{
    Set(it, "parentInventory", grid);
    Contents(grid).Add(it);
}
object Disc(string id, object tape, bool owned)
{
    var it = Item(id, owned);
    var footprint = Activator.CreateInstance(N("GridShapeBuilder"), 2, 1)!;
    Apply(N("GridShapeBuilder"), "SetDataFill", footprint, (byte)1);
    var built = Apply(N("GridShapeBuilder"), "Build", footprint)!;
    Set(it, "shape", built); Set(it, "modifiedShape", built);
    Tag(it, "braindance_expansion.tape_v1", Apply(M("Tape"), "Encode", tape)!);
    return it;
}
var ui = Un(N("UISettings")); Set(ui, "gridSize", 16); N("UISettings").GetField("current", flags)!.SetValue(null, ui);
void InstallRule(object owner, object destination)
{
    var pred = owner.GetType().GetMethods(flags).Single(x => x.Name.StartsWith("<.ctor>") && x.ReturnType == typeof(bool) && x.GetParameters().Length == 2);
    var prop = destination.GetType().GetProperty("mayInventoryAddItemFunc", flags)!;
    Set(destination, "mayInventoryAddItemFunc", pred.CreateDelegate(prop.PropertyType, owner));
    N("TagSystem").GetMethod("EnableTag",flags,null,new[]{typeof(string)},null)!.Invoke(destination,new object[]{"NO_HOPPER_INVENTORY_TAG"});
}

var baseline = args.Length > 2 && args[2] == "baseline";
var patch = mod.GetType("BraindanceExpansion.DisposableEditorTurbo", !baseline);
var factoryType = N("ToolDirectory");
var td = Un(factoryType);
N("GameMaster").GetField("<current>k__BackingField", flags)!.SetValue(null, Un(N("GameMaster")));
var station = Un(N("StoreStation"));
N("StoreStation").GetField("instance", flags)!.SetValue(null, station);
var player = Un(N("PlayerStore"));
N("PlayerStore").GetField("instance", flags)!.SetValue(null, player);
Set(player, "startingPerks", Activator.CreateInstance(N("PlayerStore").GetField("startingPerks", flags)!.FieldType));
N("OverlayHandler").GetField("current", flags)!.SetValue(null, Un(N("OverlayHandler")));
Shims.audio = Un(N("AudioManager"));
void CheckUpdateNote()
{
    var shop = Un(N("EmporiumEntry"));
    var current = N("EmporiumEntry").GetField("<Instance>k__BackingField", flags)!;
    var previous = current.GetValue(null);
    var store = N("PlayerStore").GetField("instance", flags)!;
    var saved = store.GetValue(null);
    object Save() {
        var profile = Un(N("PlayerStore"));
        foreach (var name in new[] { "startingPerks", "storeReputations" })
            Set(profile, name, Activator.CreateInstance(N("PlayerStore").GetField(name,flags)!.FieldType));
        return profile;
    }
    var run = Save();
    var modEntry = Un(M("ExpansionMod"));
    var toggle = Activator.CreateInstance(N("ConfigEntry`1").MakeGenericType(typeof(bool)), flags, null, new object[] { false }, null)!;
    Set(modEntry, "deliverUpdateNotes", toggle);
    void EnableNotes(bool enabled) => Apply(toggle.GetType(), "Set", toggle, enabled);
    var front = DiscGrid(1);
    Set(shop, "<frontInvinvElement>k__BackingField", front);
    string Seen() => (string)Apply(N("ModHelper"), "GetModData", null, "braindance_expansion", "update_note_version", "")!;
    void Open(string version) {
        Set(modEntry, "modVersion", version);
        Apply(modEntry.GetType(), "DeliverUpdateNote", modEntry);
    }
    object Paper(string id) {
        var item = Item(id, false);
        var shape = Activator.CreateInstance(N("GridShapeBuilder"), 1, 1)!;
        Apply(N("GridShapeBuilder"), "SetDataFill", shape, (byte)1);
        var footprint = Apply(N("GridShapeBuilder"), "Build", shape);
        Set(item, "shape", footprint); Set(item, "modifiedShape", footprint);
        return item;
    }
    Shims.paper = Paper;
    try
    {
        current.SetValue(null, shop);
        store.SetValue(null, run);
        var letter = Paper("slip");
        var paper = Paper("slip");
        Attach(front, letter);
        Open("1.0.10");
        Open("1.0.10-a");
        Check(Seen()=="" && Contents(front).Count==1 && Contents(front).Contains(letter),
            "disabling update notes across versions leaves the counter and receipt unchanged");
        EnableNotes(true);
        Attach(front, paper);
        Open("1.0.10-a");
        Check(Seen()=="" && Contents(front).Count==2 && Contents(front).Contains(letter) && Contents(front).Contains(paper),
            "a full counter keeps vanilla mail and defers the update note");
        Apply(N("GameGridInventory"), "Expel", front, paper);
        Open("1.0.10-a");
        var note = Contents(front).Cast<object>().Single(it => it!=letter);
        Check(Seen()=="1.0.10-a" && Contents(front).Contains(letter) &&
            (string)Read(note,"identifier")=="slip" && Has(note,"IS_OWNED_TAG") && !Has(note,"SLIP_DATA") &&
            (string)Apply(N("GameItem"),"ReadTagString",note,"SLIP_TITLE")! == "update_note_title" &&
            (string)Apply(N("GameItem"),"ReadTagString",note,"SLIP_BODY")! == "update_note_body_1.0.10-a" &&
            (string)Apply(N("GameItem"),"ReadTagString",note,"braindance_expansion.update_note_version")! == "1.0.10-a" &&
            !Has(letter,"braindance_expansion.update_note_version"),
            "old save receives the native info dealer slip without an event countdown alongside vanilla mail");
        // With no locale table the native helper returns the key, as on a downgrade.
        Tag(note, "SLIP_TITLE", "Saved title");
        Tag(note, "SLIP_BODY", "Saved text");
        Static("ExpansionMod", "LocalizeUpdateNote", note);
        Check((string)Apply(N("GameItem"),"ReadTagString",note,"SLIP_TITLE")! == "Saved title" &&
            (string)Apply(N("GameItem"),"ReadTagString",note,"SLIP_BODY")! == "Saved text",
            "loading an unknown version preserves the original slip text");
        EnableNotes(false);
        Open("1.0.10-b");
        Check(Seen()=="1.0.10-a" && Contents(front).Contains(note), "turning notes off preserves previously delivered slips");
        Apply(N("GameGridInventory"), "Expel", front, note);
        EnableNotes(true);
        Open("1.0.10-a");
        Open("1.0.10");
        Open("1.0.9-z");
        Check(Seen()=="1.0.10-a" && Contents(front).Count==1, "reopening and downgrading cannot replay or lower the update note");
        store.SetValue(null, Save());
        Apply(modEntry.GetType(), "InitializeUpdateNote", modEntry, "new_shop");
        Open("1.0.9-z");
        Check(Seen()=="1.0.9-z" && Contents(front).Count==1, "new shops begin at the installed version without a spurious update note");
        Open("1.0.10");
        Check(Seen()=="1.0.10" && Contents(front).Count==2, "numeric upgrade from 9 to 10 is ordered numerically");
        Apply(N("GameGridInventory"), "Expel", front, Contents(front).Cast<object>().Single(it=>it!=letter));
        store.SetValue(null, run);
        Open("1.0.10-a");
        Check(Seen()=="1.0.10-a" && Contents(front).Count==1, "switching saves retains independent update note receipts");
        Open("1.0.10-b");
        Check(Seen()=="1.0.10-b" && Contents(front).Count==2, "the next lowercase suffix delivers a new update note");
        Apply(N("GameGridInventory"), "Expel", front, Contents(front).Cast<object>().Single(it=>it!=letter));
        Open("1.0.11");
        var featureSlip = Contents(front).Cast<object>().Single(it=>it!=letter);
        Check(Seen()=="1.0.11" && Contents(front).Contains(letter) &&
            (string)Apply(N("GameItem"),"ReadTagString",featureSlip,"SLIP_BODY")! == "update_note_body_1.0.11",
            "the feature update delivers its own note after 1.0.10-b");
        Apply(N("GameGridInventory"), "Expel", front, featureSlip);
        Open("1.0.11");
        Check(Contents(front).Count==1 && Contents(front).Contains(letter), "the feature note is delivered only once");
        Open("1.0.11-a");
        var patchSlip = Contents(front).Cast<object>().Single(it=>it!=letter);
        Static("ExpansionMod", "LocalizeUpdateNote", featureSlip);
        Check(Seen()=="1.0.11-a" && (string)Apply(N("GameItem"),"ReadTagString",patchSlip,"SLIP_BODY")! == "update_note_body_1.0.11-a" &&
            (string)Apply(N("GameItem"),"ReadTagString",featureSlip,"SLIP_BODY")! == "update_note_body_1.0.11",
            "the chip patch delivers its own note and preserves the previous feature slip");
        Apply(N("GameGridInventory"), "Expel", front, patchSlip);
        Open("1.0.11-a");
        Check(Contents(front).Count==1 && Contents(front).Contains(letter), "the chip patch note is delivered only once");
        Open("1.0.11-b");
        var editorSlip = Contents(front).Cast<object>().Single(it=>it!=letter);
        Static("ExpansionMod", "LocalizeUpdateNote", patchSlip);
        Check(Seen()=="1.0.11-b" && (string)Apply(N("GameItem"),"ReadTagString",editorSlip,"SLIP_BODY")! == "update_note_body_1.0.11-b" &&
            (string)Apply(N("GameItem"),"ReadTagString",patchSlip,"SLIP_BODY")! == "update_note_body_1.0.11-a",
            "the editor update delivers its own note and preserves the programmable chip slip");
        Apply(N("GameGridInventory"), "Expel", front, editorSlip);
        Open("1.0.11-b");
        Check(Contents(front).Count==1 && Contents(front).Contains(letter), "the editor update note is delivered only once");
    }
    finally
    {
        current.SetValue(null, previous);
        store.SetValue(null, saved);
        Shims.paper = null!;
    }
}
void CheckCollectorCounterPlacement()
{
    var shop=Un(N("EmporiumEntry"));
    var instance=N("EmporiumEntry").GetField("<Instance>k__BackingField",flags)!;
    var old=instance.GetValue(null);
    var front=Grid();
    var gs=Activator.CreateInstance(N("GridShapeBuilder"),18,4)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",gs,(byte)0);
    Apply(N("GridShapeBuilder"),"SetDataOutside",gs,(byte)1);
    Set(front,"inventoryShape",Apply(N("GridShapeBuilder"),"Build",gs));
    Set(shop,"<frontInvinvElement>k__BackingField",front);
    var field=N("GameItem").GetProperty("mayInventoryAddItemFunc",flags)!;
    var caseItem=Item("braindance_cinema_case");
    var shape=Activator.CreateInstance(N("GridShapeBuilder"),3,3)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",shape,(byte)1);
    var built=Apply(N("GridShapeBuilder"),"Build",shape)!;
    Set(caseItem,"shape",built); Set(caseItem,"modifiedShape",built);
    var rule=typeof(Shims).GetMethod("Reject")!.CreateDelegate(field.PropertyType);
    Set(caseItem,"mayInventoryAddItemFunc",rule);
    try
    {
        instance.SetValue(null,shop);
        Check((bool)Static("CinemaCollector","PlaceGiftOutside",shop,caseItem) &&
            ReferenceEquals(Read(caseItem,"parentInventory"),front) && Contents(front).Count==1,
            "collector case uses native centered outer-counter placement");
        Check((int)Read(Read(caseItem,"modifiedShape"),"minX")==7,
            "3x3 collector case is centered horizontally on the 18x4 counter");
        Check(ReferenceEquals(field.GetValue(caseItem),rule),
            "first delivery restores the original player-placement restriction");
        // The same geometry can fall back to a nearby free region if the center is taken.
        var second=Item("braindance_cinema_case");
        var secondShape=Activator.CreateInstance(N("GridShapeBuilder"),3,3)!;
        Apply(N("GridShapeBuilder"),"SetDataFill",secondShape,(byte)1);
        var secondBuilt=Apply(N("GridShapeBuilder"),"Build",secondShape)!;
        Set(second,"shape",secondBuilt); Set(second,"modifiedShape",secondBuilt);
        Set(second,"mayInventoryAddItemFunc",rule);
        Check((bool)Static("CinemaCollector","PlaceGiftOutside",shop,second) &&
            ReferenceEquals(Read(second,"parentInventory"),front) && Contents(front).Count==2 &&
            (int)Read(Read(second,"modifiedShape"),"minX")!=7,
            "occupied center falls back to another valid outer-counter slot");

        // Fill every possible 3x3 region with existing stock.
        for(int x=0;x<18;x++)
        {
            var blocker=Item("blocker");
            var footprint=Activator.CreateInstance(N("GridShapeBuilder"),1,1)!;
            Apply(N("GridShapeBuilder"),"SetDataFill",footprint,(byte)1);
            var blockShape=Apply(N("GridShapeBuilder"),"Build",footprint)!;
            Apply(N("GridShapeBuilder"),"SetTransform",blockShape,x,2,false,0);
            Set(blocker,"shape",blockShape); Set(blocker,"modifiedShape",blockShape); Put(front,blocker);
        }
        var full=Item("braindance_cinema_case");
        var fullShape=Activator.CreateInstance(N("GridShapeBuilder"),3,3)!;
        Apply(N("GridShapeBuilder"),"SetDataFill",fullShape,(byte)1);
        var fullBuilt=Apply(N("GridShapeBuilder"),"Build",fullShape)!;
        Set(full,"shape",fullBuilt); Set(full,"modifiedShape",fullBuilt);
        Set(full,"mayInventoryAddItemFunc",rule);
        Check(!(bool)Static("CinemaCollector","PlaceGiftOutside",shop,full) &&
            Read(full,"parentInventory")==null && Contents(front).Count==20 &&
            ReferenceEquals(field.GetValue(full),rule),
            "blocked outer counter leaves a gift unplaced and restores admission policy");
    }
    finally { instance.SetValue(null,old); }
}
CheckCollectorCounterPlacement();

{
    var module = Item("braindance_advanced_compute_module");
    Set(module, "name", "先进计算模组");
    Set(module, "shortDescription", "Old saved upgrade details: 1 / 2 / 3 / 4, 25%");
    Static("AdvancedComputeModule", "ApplyLabels", module);
    // Without a locale table the native helper returns the requested key.
    Check((string)Read(module, "name") == "advanced_compute_module",
        "the load callback replaces the previous language's saved compute module name");
    Check((string)Read(module, "shortDescription") == "advanced_compute_module_desc",
        "the load callback replaces saved compute upgrade details with the localized item summary");
}

// Use a real tracked rental whose removal takes three ordinary steps at stock
// speed. The test-only balance is isolated from all player-edited files.
Static("Balance", "Load", "machines.editor.base_workload=6\nmachines.editor.energy=8\nmachines.editor.speed=16\nmachines.workload_percent=150\nmachines.editor.trackerRemovalMultiplier=2\ncomplexity.theme.animal-senses=14", null);
var details = Static("RecordingContent", "Read", "animal-senses", "", "noise", Enum.Parse(M("EditKind"), "None"), false, false, 750, 0, Enum.Parse(M("RentalMode"), "None"), false);
object Edit(object it, string kind) => Static("Tape", "Edit", it, Enum.Parse(M("EditKind"), kind), Guid.NewGuid());
var source = Edit(Edit(Static("Tape", "Raw", Guid.NewGuid(), 3, details), "RoughCut"), "TrackedRental");
const string masterId = "braindance_master_tape", paidTag = "braindance_expansion.editor_charged_day", jobTag = "braindance_expansion.editor_job_v1";
const string energyTag = "power_source_item_energy";
int Number(object it, string k) => (int)Apply(N("GameItem"), "ReadTagInt", it, k)!;
bool Has(object it, string k) => (bool)Apply(N("GameItem"), "IsTag", it, k)!;

object NewTool(bool external = false)
{
    Shims.tool = Item("turbo_booster");
    var tool = Apply(factoryType, "CreateTurboBooster", td)!;
    Set(tool, "canUseOutsideCombat", true);
    if (external)
    {
        var check = (Delegate)Read(tool, "canThisTargetItemFunc");
        var act = (Delegate)Read(tool, "onThisTargetItemFunc");
        var veto = typeof(Shims).GetMethod("ForeignCheck")!.CreateDelegate(check.GetType());
        var listen = typeof(Shims).GetMethod("ForeignUse")!.CreateDelegate(act.GetType());
        Set(tool, "canThisTargetItemFunc", Delegate.Combine(veto, check, veto));
        Set(tool, "onThisTargetItemFunc", Delegate.Combine(listen, act, listen));
    }
    // Manually dispatch the production postfix without installing global detours.
    patch?.GetMethod("Postfix", flags)!.Invoke(null, new[] { tool });
    return tool;
}
bool Allowed(object tool, object target) =>
    (bool)Apply(N("GameItem"), "MayTarget", tool, target)! &&
    (bool)Apply(N("GameItem"), "CanTarget", tool, target)!;
void Use(object tool, object target) => Apply(N("GameItem"), "Target", tool, target);
void Dispatch(object host, string prop)
{
    if (Read(host, prop) is Delegate method) method.DynamicInvoke(host, null, null);
}
const string programmer="braindance_programmable_edit_chip", clean="braindance_edit_chip_test", rental="braindance_rental_chip", removal="braindance_remove_rental_chip";
const string memoryKey="braindance_expansion.edit_memory_v1", activeKey="braindance_expansion.edit_active_v1";
object ProgramOp(string name,params object[] args)=>Static("ProgrammableEditChip",name,args);
string Selected(object chip)=>Static("ExpansionMod","GetEditKind",chip).ToString()!;
void Programs()
{
    var chip=Item(programmer);
    var first=Item(clean);
    int Scan(object other)=>(int)ProgramOp("Scan",chip,other);
    bool Change(string id)=>(bool)ProgramOp("Activate",chip,id);
    bool Remove(string id)=>(bool)ProgramOp("Delete",chip,id);
    Check(Selected(chip)=="None" && !Change(clean) && !Remove(clean),"empty programmable chip");
    Check(Scan(Item("programmable_printer_chip"))==0 && Scan(Item("braindance_rough_cut_chip"))==0 &&
        Scan(chip)==0 && Scan(Item(clean,false))==0 && Scan(Item(masterId))==0,"reject printers, rough cut, self, unowned chips and media");
    Check(Scan(first)==1 && Selected(chip)=="Denoise" && Scan(first)==0 &&
        (int)Read(first,"unitCount")==1 && Has(first,"IS_OWNED_TAG"),"first scan activates, no duplicate or consumption");
    Check(Scan(Item(rental))==1 && Selected(chip)=="Denoise" && Change(rental) && Selected(chip)=="Rental","additional scan preserves selection");
    var copy=Item(programmer);
    Check((int)ProgramOp("Scan",copy,chip)==2 && Selected(copy)=="Rental" && Scan(copy)==0,"programmer copies memory and active recipe");
    Check((int)ProgramOp("Scan",copy,Item(removal))==1 && Change(clean) && Scan(copy)==1 && Selected(chip)=="Denoise","only missing entries merge");
    Tag(chip,"LOCKED_TAG",true);
    Check(!Change(removal) && !Remove(clean) && Remove(rental) && Selected(chip)=="Denoise","busy chip protects selected function only");
    Tag(chip,"LOCKED_TAG",false);
    Check(Remove(clean) && Selected(chip)=="None" && Change(removal) && Selected(chip)=="RemoveRental","delete active clears it without selecting another");
    var loaded=Item(programmer);
    foreach(string key in new[]{memoryKey,activeKey}) Tag(loaded,key,(string)Apply(N("GameItem"),"ReadTagString",chip,key)!);
    Check(Selected(loaded)=="RemoveRental" && ((IList)ProgramOp("Memory",loaded)).Count==1,"saved program tags restore selection");
    Tag(loaded,memoryKey,"unknown;prefix"+clean+";"+clean+"suffix;braindance_rough_cut_chip");
    Tag(loaded,activeKey,clean);
    Check(Selected(loaded)=="None" && !(bool)ProgramOp("Activate",loaded,clean) && Scan(loaded)==0,"invalid and partial IDs never execute");
    Tag(loaded,activeKey,"braindance_rough_cut_chip");
    Check(Selected(loaded)=="None","injected rough cut remains unusable");
    Tag(chip,"IS_OWNED_TAG",false);
    Check(!Change(removal) && !Remove(removal) && Scan(first)==0,"stale UI actions after sale are harmless");
}
object ChipCatalog(object[] available, object? plan = null, params object[] moreOwned)
{
    Array Items(object[] items)
    {
        var result = Array.CreateInstance(N("GameItem"), items.Length);
        items.CopyTo(result, 0);
        return result;
    }
    return M("EditorChipCatalog").GetConstructors(flags).Single(c => !c.IsStatic)
        .Invoke(new[] { Items(available), Items(available.Concat(moreOwned).ToArray()), plan });
}
Array EditKinds(string[] edits)
{
    var kinds = Array.CreateInstance(M("EditKind"), edits.Length);
    for (int i = 0; i < edits.Length; i++) kinds.SetValue(Enum.Parse(M("EditKind"), edits[i]), i);
    return kinds;
}
object[]? ResolveChips(object catalog, string[] edits, Func<object[], bool>? fits = null) =>
    (object[]?)Apply(catalog.GetType(), "Resolve", catalog, EditKinds(edits), fits);
void CheckChipCatalog()
{
    const string stabilizer = "braindance_stabilization_chip";
    object Programmed(string memory, string active)
    {
        var chip = Item(programmer);
        Tag(chip, memoryKey, memory);
        Tag(chip, activeKey, active);
        return chip;
    }
    (int, int) Counts(object catalog, string edit)
    {
        var sources = Apply(catalog.GetType(), "get_Item", catalog, Enum.Parse(M("EditKind"), edit))!;
        int Count(string field) => (int)sources.GetType().GetField(field, flags)!.GetValue(sources)!;
        return (Count("Ordinary"), Count("Programs"));
    }
    var a = Programmed(clean + ";" + stabilizer + ";" + clean + ";unknown;braindance_rough_cut_chip", clean);
    var b = Programmed(clean + ";" + rental, rental);
    var c = Programmed(rental, "");
    var ordinary = Item(clean);
    var single = ChipCatalog(new[] { a, a }, null, Item(rental, false));
    string[] two = { "Denoise", "Stabilization" };
    string[] three = { "Denoise", "Rental", "Stabilization" };
    Check(Counts(single, "Denoise") == (0, 1) && Counts(single, "Stabilization") == (0, 1) &&
        Counts(single, "Rental") == (0, 0), "learned programs appear once, unknown effects and unpaid stock stay hidden");
    Check(ResolveChips(single, new[] { "Stabilization" })!.Single() == a && ResolveChips(single, two) == null,
        "one programmer can preview an inactive edit but cannot supply both");
    var pair = ChipCatalog(new[] { a, b });
    Check(ResolveChips(pair, two)!.SequenceEqual(new[] { b, a }) && ResolveChips(pair, three) == null,
        "two chips reassign overlapping programs and reject a third concurrent edit");
    var triple = ChipCatalog(new[] { a, b, c });
    Check(ResolveChips(triple, three)!.SequenceEqual(new[] { b, c, a }) &&
        ResolveChips(triple, three.Reverse().ToArray())!.SequenceEqual(new[] { a, c, b }),
        "three overlapping programs backtrack in both selection orders");
    Check(ResolveChips(ChipCatalog(new[] { c, b }), new[] { "Rental" })!.Single() == b,
        "the active program outranks an idle duplicate");
    var mixed = ChipCatalog(new[] { a, b, ordinary });
    Check(Counts(mixed, "Denoise") == (1, 2) && ResolveChips(mixed, three)!.SequenceEqual(new[] { ordinary, b, a }),
        "ordinary and program counts stay separate and a normal chip frees the shared programmer");
    var parked = ChipCatalog(new[] { c }, null, a);
    Check(Counts(parked, "Denoise") == (0, 1) && ResolveChips(parked, new[] { "Denoise" }) == null,
        "parked memory counts as owned but cannot supply an edit");
    Set(a, "parentInventory", Slot(a));
    Check(ResolveChips(mixed, new[] { "Denoise" }, chips => chips[0] == a)!.Single() == a &&
        ResolveChips(mixed, three, _ => false) == null, "slot pressure permits a resident alternative or rejects the entire plan");
    Check(ResolveChips(ChipCatalog(new[] { a, b, Item(removal) }), new[] { "Rental", "RemoveRental" }) == null &&
        ResolveChips(mixed, new[] { "Denoise", "Denoise" }) == null, "programs respect conflicting and duplicate edit rules");
    Check(Selected(a) == "Denoise" && Selected(b) == "Rental" && Selected(c) == "None" &&
        new[] { a, b, c, ordinary }.All(chip => (int)Read(chip, "uniqueId") == 0),
        "catalog and previews leave programs and native IDs untouched");
}
bool Insert(object target, object part)
{
    var marker = Apply(N("GameSlotInventory"), "TryFindOneValidInventorySlot", target, part);
    return marker != null && (int)Apply(N("SlotMarker"), "TryAcceptOnce", marker, 1)! == 1 &&
        Read(target, "childItem") == part && Read(part, "parentInventory") == target;
}
void Editor(string mode, object? transferred = null)
{
    Shims.Reset();
    Set(station, "dayCounter", 12);
    var host = Item("braindance_editor");
    var op = Un(M("OvernightEditor"));
    Set(op, "machine", host);
    Tag(host, "STANDARD_MACHINE_TAG", true);
    Tag(host, "MACHINERY_DRAWN_POWER_BASE", 8);
    Tag(host, "machinery_drawn_power", 8);
    var power = Item("energy_credit");
    Tag(power, "power_source_item", true);
    Tag(power, energyTag, 99);
    Tag(power, "power_source_item_max_energy", 100);
    var cell = Slot(power);
    Set(op, "battery", cell);
    Set(power, "parentInventory", cell);
    var chip = transferred ?? Item(mode=="program" ? programmer : removal);
    if (transferred == null) Set(chip, "uniqueId", 121);
    var tape = Disc(masterId, source, true);
    var first = Slot(transferred == null ? chip : null);
    var work = Slot(tape);
    if (transferred == null) Set(chip, "parentInventory", first);
    Set(tape, "parentInventory", work);
    Set(op, "editChipSlot", first);
    var chipSlots = Array.CreateInstance(N("GameSlotInventory"), 3);
    chipSlots.SetValue(first, 0); chipSlots.SetValue(Slot(null), 1); chipSlots.SetValue(Slot(null), 2);
    Set(op, "chipSlots", chipSlots);
    Set(op, "workSlot", work);
    Set(op, "workLocks", M("BraindanceWorkLocks").GetConstructors(flags).Single(c => !c.IsStatic).Invoke(new[] { host, first, work }));
    var output = Un(M("BraindanceMachineOutput"));
    var grid = DiscGrid(mode == "automation" ? 5 : 2);
    Set(output, "Grid", grid);
    InstallRule(output, grid);
    Set(op, "output", output);
    Set(op, "modules", Grid());
    Set(op, "workloadLabel", Un(N("MachineryText")));
    Set(op, "progressLayout", Un(N("MachineryStack")));
    Set(op, "bar", Un(N("MachineryProgressBar")));
    Apply(N("MachineProgressHelper"), "InitProgressTypeMachine", null, host, 16, false);
    var callback = M("OvernightEditor").GetMethods(flags).Single(x => x.Name.StartsWith("<.ctor>") && x.ReturnType == typeof(void) && x.GetParameters().Length == 3);
    var eventType = N("GameItemFunc").GetProperty("onCycleEndSlotItemFunc", flags)!.PropertyType;
    var fn = callback.CreateDelegate(eventType, op);
    Set(host, "onCycleEndSlotItemFunc", fn);
    Set(host, "onCycleEndEarlySlotItemFunc", typeof(Shims).GetMethod("Early")!.CreateDelegate(eventType));
    M("OvernightEditor").GetMethod("BindTurbo", flags)?.Invoke(null, new[] { op });
    int Energy() => Number(power, energyTag);
    int Progress() => Number(host, "MACHINE_PROGRESS_CURRENT_TAG");
    int Target() => Number(host, "MACHINE_PROGRESS_TARGET_TAG");
    int Day() => Number(host, paidTag);
    void Night()
    {
        Dispatch(host, "onCycleEndEarlySlotItemFunc");
        Dispatch(host, "onCycleEndSlotItemFunc");
    }
    void Boost()
    {
        var tool = NewTool();
        if (!Allowed(tool, host)) throw new Exception("valid turbo rejected");
        Use(tool, host);
    }
    void Complete(int count)
    {
        Check(Energy() == 75 && !Has(host, jobTag) && Progress() == 0 &&
            ReferenceEquals(Read(tape, "parentInventory"), grid) && Contents(grid).Count == 1 && ReferenceEquals(Contents(grid)[0], tape),
            mode + " commits the same disc and ejects it exactly once");
        var updated = Static("ExpansionMod", "ReadTape", tape);
        Check(!(bool)Read(Read(updated, "Content"), "IsRental") && !Has(chip, "LOCKED_TAG") && !Has(tape, "LOCKED_TAG"),
            mode + " removes the tracker and releases locks");
        Check(Shims.count == count && Shims.sounds == count && Shims.early == 3, mode + " one tool and sound per successful boost");
        var extra = NewTool();
        Check(!Allowed(extra, host), mode + " no repeat after commit");
        Use(extra, host);
        Night();
        Check(Shims.count == count && Shims.sounds == count && Energy() == 75 && Contents(grid).Count == 1, mode + " stale action and idle night do nothing");
    }
    if (transferred != null)
    {
        Set(first, "mayInventoryAddItemFunc", (Func<object,object,bool>)((_,_) => true));
        Apply(op.GetType(), "BindChipAccess", op);
        Check(Insert(first, chip) && (int)Read(chip, "uniqueId") == 121, "second editor takes the same recovered chip");
        for (int d = 12; d <= 14; d++) { Set(station, "dayCounter", d); Night(); }
        Complete(0);
        return;
    }
    if (mode is "panel" or "handoff")
    {
        var bay = Grid();
        var compute = Grid();
        Set(op, "modules", bay);
        var panels = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("MachineryPanel")))!;
        // The visible column renders every physical slot, but only the original slot is saved here.
        var column = Un(M("EditorChipView"));
        Set(column, "slots", chipSlots);
        Set(op, "chipView", column);
        bool Visible(params int[] expected) => chipSlots.Cast<object>().Select((slot, i) =>
            (bool)Read(slot, "isHidden") != expected.Contains(i)).All(x => x);
        foreach (var slot in new[] {cell, bay, column, work, Slot(), grid, chipSlots.GetValue(1)!, chipSlots.GetValue(2)!, compute})
        {
            var panel = Un(N("MachineryPanel"));
            Set(panel, "<content>k__BackingField", slot);
            if (panels.Count is 6 or 7) Set(panel, "isHidden", true);
            panels.Add(panel);
        }
        var row = Un(N("MachineryPanelRow"));
        Set(row, "panels", panels);
        var window = Un(N("PixelWindow"));
        Set(window, "<childElement>k__BackingField", row);
        Set(host, "contentWindow", window);
        Set(op, "openEditor", Un(N("MachineryButton")));
        object Stored(int index) => Apply(N("MachineHelper"), "GetSlot", null, host, index)!;
        Check(Stored(2) == first && Stored(3) == work && Stored(5) == grid &&
            Stored(6) == chipSlots.GetValue(1) && Stored(7) == chipSlots.GetValue(2) && Stored(8) == compute,
            "native stack and hidden chip storage preserve all editor slot indices");
        // The separate machine suite tests which kinds of chip the manual input accepts.
        Set(first, "mayInventoryAddItemFunc", (Func<object,object,bool>)((_,_) => true));
        Apply(op.GetType(), "BindChipAccess", op);
        bool Accepts(object part) => (bool)((Delegate)Read(first, "mayInventoryAddItemFunc")).DynamicInvoke(part, first)!;
        bool CanTake(object part) => (bool)Apply(N("GameItem"), "MayRemove", part)!;
        var spare = Item(clean);
        for (int i = 0; i < 4; i++)
        {
            Check(Accepts(spare) == (i < 2) && CanTake(chip) && Accepts(chip), "manual chip access at level " + i);
            if (mode == "handoff" && i == 1)
            {
                Attach(DiscGrid(), chip);
                Check(Insert(first, chip), "one module permits a manual installation");
            }
            if (mode == "handoff" && i == 2)
            {
                var savedChip = ReloadItem(chip);
                Set(first, "currentItem", null);
                Set(chip, "parentInventory", null);
                Check((bool)Apply(N("GameSlotInventory"), "UncheckedAccept", first, savedChip)!,
                    "native decode restores the manually installed chip after the second module");
                Apply(op.GetType(), "OnLoad", op);
                Check(!Accepts(spare) && CanTake(savedChip) && Read(first, "childItem") == savedChip && Visible(0),
                    "reloaded upgraded editor keeps the old manual chip removable");
                Attach(DiscGrid(), savedChip);
                Check(Read(first, "childItem") == null && !Insert(first, savedChip) && Visible(),
                    "taking the legacy chip does not authorize a new manual insertion");
                Editor("second editor", savedChip);
                return;
            }
            var module = Item("braindance_advanced_compute_module");
            Tag(module, "MODULE_TYPE_BRAINDANCE_COMPUTE", true);
            Put(compute, module);
        }
        Check(!Accepts(spare) && CanTake(chip) && Read(first,"childItem") == chip, "upgrade retains the resident chip in place");
        var incoming = Array.CreateInstance(N("GameItem"), 1);
        incoming.SetValue(spare, 0);
        Set(op, "installing", incoming);
        Check(Accepts(spare) && !Accepts(Item(clean)), "only the exact UI selection may enter the hidden input");
        Set(op, "installing", null);
        var programmed = Item(programmer);
        Tag(programmed, memoryKey, clean + ";" + removal);
        Tag(programmed, activeKey, clean);
        var selected = Array.CreateInstance(N("GameItem"), 3);
        var edits = Array.CreateInstance(M("EditKind"), 3);
        var installed = new[] {chip, programmed, Item("braindance_stabilization_chip")};
        for (int i = 0; i < 3; i++)
        {
            var part = installed[i];
            Apply(N("GridShapeBuilder"), "SetDataFill", Read(part, "modifiedShape"), (byte)1);
            Set(part, "uniqueId", 121 + i);
            Set(part, "parentInventory", chipSlots.GetValue(i));
            Set(chipSlots.GetValue(i)!, "currentItem", part);
            selected.SetValue(part, i);
            edits.SetValue(Static("ExpansionMod", "GetEditKind", part), i);
        }
        var shop = N("EmporiumEntry").GetField("<Instance>k__BackingField", flags)!;
        var previous = shop.GetValue(null);
        shop.SetValue(null, Un(N("EmporiumEntry")));
        try
        {
            bool Queue() => (bool)Static("OvernightEditor", "TryStart", host, source, selected, edits, false);
            bool CanOpen() => (bool)Static("OvernightEditor", "CanOpen", host);
            bool Cancel() => (bool)Static("OvernightEditor", "TryCancelPlan", host);
            object? Plan() => Static("OvernightEditor", "PendingPlan", host);
            string? PlanText() => Plan() is object plan ? (string)Apply(plan.GetType(), "Encode", plan)! : null;
            bool Locked(bool value) => installed.Append(tape).All(item => Has(item, "LOCKED_TAG") == value) &&
                new[]{bay,compute}.All(b => (bool)Apply(N("GameInventory"),"IsInsertLocked",b)! == value &&
                    (bool)Apply(N("GameInventory"),"IsRemoveLocked",b)! == value);
            int PreviewWork(Array kinds) => (int)Static("EditorPanel", "PreviewWorkload", source, kinds);
            int PlannedWork() => (int)Read(Plan()!, "Workload");
            // The second selection requests Denoise, while its physical chip is running RemoveRental.
            Tag(programmed, activeKey, removal);
            Night();
            Check(!Has(host, jobTag) && Energy() == 99 && Selected(programmed) == "RemoveRental",
                "panel waits for confirmation without switching a resident chip");
            Tag(power, energyTag, 0);
            Check(CanOpen() && !Queue() && Locked(false) && Selected(programmed) == "RemoveRental",
                "unpowered panel cannot switch a program or lock a job");
            Tag(power, energyTag, 99);
            // Exercise the same catalog -> TryStart path at both lower graphical limits.
            var upgrades = Contents(compute).Cast<object>().ToArray();
            foreach (var part in upgrades.Skip(2))
            {
                Contents(compute).Remove(part);
                Set(part, "parentInventory", null);
            }
            for (int level = 2; level <= 3; level++)
            {
                var catalog = ChipCatalog(installed);
                bool Confirm(int count)
                {
                    var requested = new[] { "Denoise", "Stabilization", "RemoveRental" }.Take(count).ToArray();
                    var resolved = ResolveChips(catalog, requested)!;
                    var kinds = EditKinds(requested);
                    int workPreview = PreviewWork(kinds);
                    bool ok = (bool)Static("OvernightEditor", "TryStart", host, source, resolved, kinds, false);
                    if (ok) Check(PlannedWork() == workPreview, $"level {level} preview matches the confirmed {count}-chip workload");
                    return ok;
                }
                Check(!Confirm(level) && Plan() == null && Selected(programmed) == "RemoveRental",
                    $"level {level} refuses one edit over capacity before switching programs");
                Check(Confirm(level - 1) && Selected(programmed) == "Denoise" && (int)Read(Plan()!, "Count") == level - 1 &&
                    Cancel() && Selected(programmed) == "Denoise" && Energy() == 99 && Locked(false),
                    $"level {level} commits its exact capacity and cancellation leaves the confirmed program intact");
                Tag(programmed, activeKey, removal);
                Put(compute, upgrades[level]);
            }
            int batchPreview = PreviewWork(edits);
            Check(Queue() && Selected(programmed) == "Denoise", "first confirmation switches to the learned, inactive program");
            Check(PlannedWork() == batchPreview, "three-chip preview includes the original disc's tracked removal surcharge");
            Check(CanOpen(), "confirmed plan can be reopened before work");
            Check(Queue(), "same selection may be confirmed twice");
            Check(Locked(false) && Progress() == 0 && Energy() == 99,
                "confirmation reserves inputs without starting the machine");
            Check(!(bool)Apply(op.GetType(), "CanCancelAtMachine", op, host)! &&
                installed.All(c => CanTake(c) && (bool)Static("EditorChipInventory","Selectable",c)),
                "all installed chips can be taken before work starts");
            // Replace one resident from the back inventory, keeping the same pending operations.
            var backpack = DiscGrid();
            var warehouse = DiscGrid();
            Set(shop.GetValue(null)!, "<invElement>k__BackingField", backpack);
            Set(shop.GetValue(null)!, "<backInvinvElement>k__BackingField", warehouse);
            Set(spare, "uniqueId", 127);
            var spareShape = Read(spare, "modifiedShape");
            Apply(N("GridShapeBuilder"), "SetDataFill", spareShape, (byte)1);
            Apply(N("GridShapeBuilder"), "SetTransform", spareShape, 1, 2, true, 3);
            Put(warehouse, spare);
            var replacement = (Array)selected.Clone();
            replacement.SetValue(spare, 1);
            string Origin(object part) => (string)Static("EditorChipOrigin", "Read", part);
            Check((bool)Static("OvernightEditor", "TryStart", host, source, replacement, edits, false) &&
                Read(programmed,"parentInventory") == backpack && Origin(spare) != "" && Cancel() &&
                Read(chipSlots.GetValue(1)!, "childItem") == spare && Origin(spare) != "",
                "a manual resident uses legacy storage and cancelling keeps its replacement and origin");
            Set(warehouse, "overrideLockInsert", true);
            Check(!(bool)Static("EditorChipInventory", "CanFit", host, selected) && !Queue() &&
                Read(spare,"parentInventory") == chipSlots.GetValue(1) && Contents(backpack).Contains(programmed),
                "a locked home cannot divert the replacement into an open backpack");
            Set(warehouse, "overrideLockInsert", false);
            Check(Queue() && Read(spare, "parentInventory") == warehouse && Origin(spare) == "" &&
                (int)Read(Read(spare,"modifiedShape"),"minX")==1 && (int)Read(Read(spare,"modifiedShape"),"minY")==2 &&
                (int)Read(Read(spare,"modifiedShape"),"orientation")==3 && (bool)Read(Read(spare,"modifiedShape"),"flipped"),
                "updating through the editor returns the spare to its exact back inventory cell");
            var saved = PlanText();
            var parts = Contents(compute).Cast<object>().ToArray();
            for (int level = 3; level >= 0; level--)
            {
                Contents(compute).Remove(parts[level]);
                Set(parts[level], "parentInventory", null);
                Apply(op.GetType(), "Refresh", op);
                Apply(op.GetType(), "OnLoad", op);
                Night();
                Shims.MissingModules = null;
                Apply(op.GetType(), "ReadDisplay", op);
                Check(Shims.MissingModules == 4 - level, $"editor shows {4-level} missing modules with {level} installed");
                Check(PlanText() == saved && Progress() == 0 && Energy() == 99 && CanOpen() == (level >= 2) &&
                    !(bool)Static("OvernightEditor", "CanUseTurbo",host) && CanTake(chip) &&
                    (bool)Apply(op.GetType(), "CanCancelAtMachine",op,host)! == (level < 2) &&
                    installed.Select((part,i) => Read(chipSlots.GetValue(i)!,"childItem") == part).All(x => x),
                    "downgrade preserves plan and physical chips without power, turbo or manual fallback at level " + level);
            }
            foreach (var part in parts) Put(compute, part);
            Apply(op.GetType(), "Refresh", op);
            Shims.MissingModules = null;
            Apply(op.GetType(), "ReadDisplay", op);
            Check(Shims.MissingModules == null, "restoring all four modules clears the missing module hint");
            Check(PlanText() == saved && CanOpen() && (bool)Static("OvernightEditor","CanUseTurbo",host),
                "reinstalling modules resumes the original batch");
            var initialPlan = Plan()!;
            Check((int)Read(initialPlan, "Count") == 3 && Enumerable.Range(0, 3).All(i =>
                (int)Apply(initialPlan.GetType(), "ChipAt", initialPlan, i)! == 121 + i &&
                Equals(Apply(initialPlan.GetType(), "EditAt", initialPlan, i), edits.GetValue(i))), "reopening restores exact chip IDs and operation order");
            var reopened = ChipCatalog(installed.Append(Item(clean)).ToArray(), initialPlan);
            Check(ResolveChips(reopened, new[] { "RemoveRental", "Denoise", "Stabilization" })!.SequenceEqual(installed),
                "reopened plans retain the assigned programmer even when a new ordinary copy is available");
            // Legacy panel confirmation saved a zero-progress native job with work locks.
            N("MachineProgressHelper").GetMethod("StartProgressTypeMachine", flags, new[] { N("GameItem"), typeof(int) })!
                .Invoke(null, new[] { host, Read(initialPlan, "Workload") });
            foreach (var part in installed.Append(tape)) Static("BraindanceWorkLocks", "Lock", part);
            Set(host, "name", "超梦编辑器");
            Apply(op.GetType(), "OnLoad", op);
            Check((string)Apply(N("GameItem"), "GetDisplayName", host, true)! == "editor" &&
                (string)Read(host, "shortDescription") == "bd_machine_editor_desc",
                "loading an editor replaces its saved name and description with the current locale keys");
            Apply(N("GeneralHelper"), "SetCustomName", null, host, "Studio A");
            Set(host, "name", "超梦编辑器");
            Apply(op.GetType(), "OnLoad", op);
            Check((string)Apply(N("GameItem"), "GetDisplayName", host, true)! == "Studio A",
                "loading an editor preserves the player's custom display name");
            Apply(N("GeneralHelper"), "SetCustomName", null, host, "");
            Check((string)Apply(N("GameItem"), "GetDisplayName", host, true)! == "editor",
                "clearing the custom name reveals the relocalized editor name");
            Check(CanOpen() && Locked(false) && PlanText() == saved && Progress() == 0 && Energy() == 99,
                "legacy unbilled confirmation becomes an editable plan and survives repeated loads");
            var one = Array.CreateInstance(N("GameItem"), 1);
            var operation = Array.CreateInstance(M("EditKind"), 1);
            one.SetValue(programmed, 0);
            bool Revise(int index)
            {
                operation.SetValue(edits.GetValue(index), 0);
                return (bool)Static("OvernightEditor", "TryStart", host, source, one, operation, false);
            }
            Check(Revise(1) && (int)Read(Plan()!, "Count") == 1 && (int)Read(Plan()!, "ChipId") == 122 && Locked(false) &&
                Visible(0, 1, 2), "one selected reserve chip keeps every installed chip visible");
            var prior = PlanText();
            int trackerPreview = PreviewWork(EditKinds(new[] { "RemoveRental" }));
            Check(PreviewWork(EditKinds(Array.Empty<string>())) == 0 && trackerPreview == 48 &&
                PlanText() == prior && Selected(programmed) == "Denoise" && Read(work, "childItem") == tape &&
                installed.Select((part, i) => Read(chipSlots.GetValue(i)!, "childItem") == part).All(x => x) &&
                Energy() == 99 && Progress() == 0 && Locked(false),
                "previewing tracked removal and clearing chips leaves the plan, programs and physical inputs untouched");
            Check(!Revise(2) && PlanText() == prior && Selected(programmed) == "Denoise" && Read(work,"childItem") == tape,
                "an unlearned operation cannot overwrite the program, plan or disc");
            Check(Revise(0) && Selected(programmed) == "RemoveRental" && (int)Read(Plan()!, "ChipId") == 122 &&
                Equals(Read(Plan()!, "Operation"), edits.GetValue(0)), "a reserve chip can change programs without changing identity");
            Check(PlannedWork() == trackerPreview, "the confirmed program change uses the previewed workload");
            var revised = PlanText();
            Apply(op.GetType(), "OnLoad", op);
            Check(PlanText() == revised && Selected(programmed) == "RemoveRental" && Locked(false),
                "reloading an unpaid update retains the selected program and matching plan");
            Attach(backpack, chip);
            Check(PlanText() == revised && Selected(programmed) == "RemoveRental" && Read(first, "childItem") == null && Visible(1, 2),
                "taking an unused chip with the same effect leaves the planned programmer untouched");
            Tag(power, energyTag, 0);
            Night();
            Check(CanOpen() && Locked(false) && PlanText() == revised && Progress() == 0 && Cancel() && !Cancel(),
                "unpowered first night leaves the plan editable and cancellable exactly once");
            Tag(power, energyTag, 99);
            Night();
            Check(Energy() == 99 && !Has(host,jobTag) && Locked(false), "cancelled zero-night job cannot fall back to automatic editing");
            Check(Selected(programmed) == "RemoveRental" && Queue() && Selected(programmed) == "Denoise",
                "cancelling leaves the committed program intact until another selection is confirmed");
            Tag(programmed, activeKey, removal);
            Night();
            Check(!Has(host, jobTag) && Energy() == 99 && Locked(false), "changed program invalidates whole batch before billing");
            Tag(programmed, activeKey, clean);
            Check(Queue(), "panel accepts the restored program");
            var middle = chipSlots.GetValue(1)!;
            var beforeTake = PlanText();
            var address = Origin(programmed);
            var full = DiscGrid(1);
            Attach(full, Disc(masterId, source, true));
            Check(Apply(N("GameGridInventory"), "TryFindOneValidInventorySlot", full, programmed) == null &&
                Read(middle, "childItem") == programmed && PlanText() == beforeTake && Origin(programmed) == address,
                "a full drag target preserves the pending plan and the exact chip");
            var drop = Apply(N("GameSlotInventory"), "GetItemInventorySlot", middle, programmed);
            Check(drop != null && (int)Apply(N("SlotMarker"), "TryAcceptOnce", drop, 1)! == 1 &&
                PlanText() == beforeTake && Origin(programmed) == address && Read(middle, "childItem") == programmed,
                "native same-slot drop accepts only the resident without changing the plan");
            Check((bool)Apply(N("GameSlotInventory"), "Expel", middle, programmed)! &&
                PlanText() == beforeTake && Origin(programmed) == address && address != "" &&
                (bool)Apply(N("GameSlotInventory"), "UncheckedAccept", middle, programmed)! &&
                PlanText() == beforeTake && Origin(programmed) == address && Selected(programmed) == "Denoise",
                "returning a chip to its own slot keeps the plan, program and automatic return address");

            bool Remaining(params int[] indices)
            {
                var plan = Plan();
                if (plan == null || (int)Read(plan, "Count") != indices.Length) return false;
                var operations = EditKinds(indices.Select(i => edits.GetValue(i)!.ToString()!).ToArray());
                return PlannedWork() == PreviewWork(operations) && indices.Select((id, i) =>
                    (int)Apply(plan.GetType(), "ChipAt", plan, i)! == 121 + id &&
                    Equals(Apply(plan.GetType(), "EditAt", plan, i), edits.GetValue(id))).All(x => x);
            }
            Attach(warehouse, programmed);
            Check(Origin(programmed) == "" && Selected(programmed) == "Denoise" && Read(middle, "childItem") == null &&
                Remaining(0, 2) && Visible(0, 2), "taking the middle programmer retains two exact edits and their original-disc workload");
            Apply(op.GetType(), "OnLoad", op);
            var reduced = Plan()!;
            var kept = EditKinds(Enumerable.Range(0, 2).Select(i => Apply(reduced.GetType(), "EditAt", reduced, i)!.ToString()!).ToArray());
            var preview = Read(Static("EditorJob", "Preview", source, kept), "Content");
            Check((bool)Read(preview, "HasNoise") && !(bool)Read(preview, "IsRental") &&
                (bool)Apply(preview.GetType(), "HasEdit", preview, edits.GetValue(2))!,
                "preview recomputed from the original keeps noise after removing the denoiser");
            Check(Remaining(0, 2) && CanOpen(), "the shortened plan reopens across a load with the middle slot empty");
            Attach(backpack, chip);
            Check(Remaining(2) && Visible(2) && PlannedWork() < trackerPreview,
                "taking the tracker remover drops its surcharge without selecting an alternative");
            Attach(backpack, installed[2]);
            Night();
            Check(!Has(host, jobTag) && CanOpen() && Visible() && Locked(false) && Progress() == 0 && Energy() == 99 &&
                Read(work, "childItem") == tape && Equals(Apply(M("Tape"), "Encode", source),
                    Apply(M("Tape"), "Encode", Static("ExpansionMod", "ReadTape", tape))),
                "taking the last chip cancels the plan without editing or billing");
            Check(chipSlots.Cast<object>().All(slot => !Insert(slot, programmed)) &&
                Read(programmed, "parentInventory") == warehouse, "all three upgraded slots reject manual installation");
            Check(Queue() && Origin(programmed) != "" && Origin(programmed) != address && Read(middle, "childItem") == programmed,
                "reconfirming records the same programmer's new home");

            Night(); Night();
            Apply(op.GetType(), "OnLoad", op);
            Check(!Revise(0) && !(bool)ProgramOp("Activate", programmed, removal) && Selected(programmed) == "Denoise",
                "paid work blocks plan changes and manual program switches after reload");
            Check(Progress() == 20 && Energy() == 91 && Locked(true) && installed.All(p => !CanTake(p)) &&
                !CanOpen() && Plan() == null && !Queue() &&
                !Cancel() && !(bool)Apply(op.GetType(), "CanCancel", op, host)!,
                "full upgrade retains a single speed bonus, one charge per night and paid progress on reload");
            Set(station, "dayCounter", 13);
            Tag(power, energyTag, 0);
            Night();
            Check(Progress() == 20 && Locked(true), "no power leaves the original paid batch intact");
            Tag(power, energyTag, 91);
            Night();
            Set(station, "dayCounter", 14);
            Night(); Night();
            var result = Read(Static("ExpansionMod", "ReadTape", tape), "Content");
            Check(!Has(host, jobTag) && Locked(false) && Energy() == 75 && Contents(grid).Count == 1 &&
                ReferenceEquals(Contents(grid)[0], tape) && !(bool)Read(result, "IsRental") &&
                !(bool)Read(result, "HasNoise") && (bool)Apply(result.GetType(), "HasEdit", result, edits.GetValue(2))! &&
                installed.Select((part, i) => ReferenceEquals(Read(chipSlots.GetValue(i)!, "childItem"), part)).All(x => x),
                "panel applies all operations to one physical disc once and releases three reusable chips");
            Check(Origin(programmed) != "" && installed.All(CanTake) && Visible(0, 1, 2),
                "completion keeps the automatic return address and releases every upgraded slot");
            Attach(warehouse, programmed);
            Check(Origin(programmed) == "" && Selected(programmed) == "Denoise",
                "removing the completed programmer clears only its return address");
            foreach (var part in parts) { Contents(compute).Remove(part); Set(part, "parentInventory", null); }
            Attach(backpack, installed[2]);
            Check(Origin(installed[2]) == "" && Visible(0),
                "manual removal after downgrade clears the earlier automatic return address");

            // Keep two unused chips installed while only the programmer works on a new disc.
            foreach (var part in parts) Put(compute, part);
            var next = Disc(masterId, source, true);
            Check(Insert(work, next) && Queue() && Revise(0), "another disc can use a single program with three occupied slots");
            Set(station, "dayCounter", 15);
            Night();
            Check(!CanTake(programmed) && CanTake(chip) && CanTake(installed[2]) && Progress() == 20 && Target() == trackerPreview,
                "only the participant is locked after the first paid step");
            Attach(backpack, chip);
            Attach(warehouse, installed[2]);
            Check(Visible(1) && !CanTake(programmed) && Progress() == 20 && Energy() == 67,
                "taking idle chips during work preserves the running program and paid progress");
            for (int day = 16; day <= 17; day++) { Set(station, "dayCounter", day); Night(); }
            var final = Read(Static("ExpansionMod", "ReadTape", next), "Content");
            Check(CanTake(programmed) && !Has(host, jobTag) && Contents(grid).Contains(next) &&
                !(bool)Read(final, "IsRental") && (bool)Read(final, "HasNoise") &&
                !(bool)Apply(final.GetType(), "HasEdit", final, edits.GetValue(2))!,
                "only the planned operation runs and releases its participant at completion");
        }
        finally { shop.SetValue(null, previous); }
        return;
    }
    if (mode == "automation")
    {
        var intake=Hopper(true,2001,11);
        var outlet=Hopper(false,2002);
        var destination=DiscGrid(7);
        Attach(grid,intake);
        Attach(destination,outlet);
        Apply(N("HopperHelper"),"Link",null,intake,outlet);
        var list=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
        list.Add(intake);list.Add(outlet);Shims.items=list;
        for (int d=12;d<=14;d++) { Set(station,"dayCounter",d);Night(); }
        Check(Energy()==75 && !Has(host,jobTag) && ReferenceEquals(Read(tape,"parentInventory"),grid) &&
            Contents(grid).Count==2 && ReferenceEquals(Read(chip,"parentInventory"),first) && !Has(chip,"LOCKED_TAG"),
            "actual editor completes same physical disc and preserves chip with output intake installed");
        var expected=(string)Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",tape))!;
        Apply(N("HopperHelper"),"RunWindow",null,2);
        Check(Contents(grid).Count==2,"native phase 2 respects phase 3 editing-output schedule");
        Apply(N("HopperHelper"),"RunWindow",null,3);
        Check(ReferenceEquals(Read(tape,"parentInventory"),destination) && Contents(grid).Count==1 &&
            expected==(string)Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",tape))!,
            "native phase 3 transfers the edited tape with complete unchanged committed content");
        return;
    }
    if (mode == "external listeners")
    {
        var tool = NewTool(true);
        Check(Allowed(tool, host), "native target reduction keeps external listeners");
        Use(tool, host);
        Check(Shims.trace == "01" && Shims.count == 1 && Progress() == 16, "external action order preserved");
        return;
    }
    if (mode == "duplicate callback")
    {
        Set(host, "onCycleEndSlotItemFunc", Delegate.Combine(fn, fn));
        Boost();
        Check(Energy() == 91 && Progress() == 16 && Shims.count == 1, "duplicate event advances only once");
        return;
    }
    if (mode == "baseline")
    {
        Boost();
        Check(Energy() == 91 && Progress() == 16 && Day() == 12, "old tool wrongly sets the night marker");
        Boost();
        Check(Energy() == 91 && Progress() == 16 && Shims.count == 2 && Shims.sounds == 2, "old second tool consumed without progress");
        Night();
        Check(Energy() == 91 && Progress() == 16, "old same-day night lost");
        Set(station, "dayCounter", 13);
        Night();
        Check(Energy() == 83 && Progress() == 32 && Day() == 13, "old next-day callback resumes");
        return;
    }
    if (mode == "two boosts then night" || mode == "finish on boost")
    {
        Boost();
        Check(Energy() == 91 && Progress() == 16 && Target() == 48 && !Has(host, paidTag) && Shims.count == 1, mode + " first step");
        Boost();
        Check(Energy() == 83 && Progress() == 32 && !Has(host, paidTag) && Shims.count == 2, mode + " second step");
        if (mode == "finish on boost") Boost(); else Night();
        Check(Day() == (mode == "finish on boost" ? 0 : 12), mode + " overnight billing isolated");
        Complete(mode == "finish on boost" ? 3 : 2);
        return;
    }
    if (mode == "existing night")
    {
        Night();
        Boost();
        Check(Energy() == 83 && Progress() == 32 && Day() == 12, mode + " prior night marker preserved");
        Night();
        Check(Energy() == 83 && Progress() == 32 && Day() == 12, mode + " duplicate nightly callback still rejected");
        Set(station, "dayCounter", 13);
        Night();
        Check(Energy() == 75 && !Has(host, jobTag) && Day() == 13 && Contents(grid).Count == 1, mode + " next night completes normally");
        return;
    }
    if (mode == "program")
    {
        Check(!Allowed(NewTool(),host),"blank program refuses boost");
        Night();
        Check(!Has(host,jobTag) && Energy()==99 && !Has(host,paidTag),"blank program does not spend a night");
        Shims.Reset();
        Check((int)ProgramOp("Scan",chip,Item(removal))==1 && (int)ProgramOp("Scan",chip,Item(clean))==1 &&
            Selected(chip)=="RemoveRental","program loaded in editor");
        Boost();
        Check(Progress()==16 && Target()==48 && !(bool)ProgramOp("Activate",chip,clean) &&
            !(bool)ProgramOp("Delete",chip,removal),"in-flight program locked to the paid operation");
        var job=Apply(op.GetType(),"Active",op)!;
        Tag(host,jobTag,(string)Apply(job.GetType(),"Encode",job)!);
        Apply(op.GetType(),"OnLoad",op);
        Check(Selected(chip)=="RemoveRental" && Progress()==16 && Energy()==91,"program restored during a running job");
        Boost(); Night(); Complete(2);
        Check((bool)ProgramOp("Activate",chip,clean) && Selected(chip)=="Denoise","completed job releases programmer");
        return;
    }
    if (mode == "same-day reload")
    {
        Boost();
        var job = Apply(op.GetType(), "Active", op)!;
        var encoded = (string)Apply(job.GetType(), "Encode", job)!;
        Tag(host, jobTag, encoded);
        Apply(op.GetType(), "OnLoad", op);
        Check(Progress() == 16 && !Has(host, paidTag) && Energy() == 91, "reload retains progress and unspent overnight slot");
        Boost();
        Night();
        Complete(2);
        return;
    }
    if (mode == "blocked then resume")
    {
        Boost();
        Tag(power, energyTag, 7);
        var stalled = NewTool();
        Check(!Allowed(stalled, host), "reject low power mid-job");
        Use(stalled, host);
        Check(Progress() == 16 && Energy() == 7 && Shims.count == 1 && Shims.sounds == 1, "unchanged job after refusal");
        Tag(power, energyTag, 16);
        Use(stalled, host);
        Check(Progress() == 32 && Energy() == 8 && Shims.count == 2, "retry same tool after recharging");
        Night();
        Check(Energy() == 0 && Contents(grid).Count == 1 && !Has(host, jobTag), "exactly funded final night");
        return;
    }
    var reserved = NewTool();
    if (!Allowed(reserved, host)) throw new Exception("ready state rejected");
    switch (mode)
    {
        case "missing cell": Set(cell, "currentItem", null); break;
        case "missing chip": Set(first, "currentItem", null); break;
        case "missing tape": Set(work, "currentItem", null); break;
        case "unowned chip": Tag(chip, "IS_OWNED_TAG", false); break;
        case "unowned host": Tag(host, "IS_OWNED_TAG", false); break;
        case "unowned tool": Tag(reserved, "IS_OWNED_TAG", false); break;
        case "insufficient energy": Tag(power, energyTag, 7); break;
        case "invalid old job": Tag(host, jobTag, "invalid"); break;
        case "zero speed": Tag(host, "TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT", -100); break;
        case "missing cycle callback": Set(host, "onCycleEndSlotItemFunc", null); break;
        case "power lost in early callback": Shims.before = () => Tag(power, energyTag, 0); break;
        case "blocked output":
            for (int i = 0; i < 2; i++)
            {
                var disc = Disc(masterId, source, true);
                Apply(N("GridShapeBuilder"), "SetTransform", Read(disc, "modifiedShape"), 0, i, false, 0);
                Put(grid, disc);
            }
            Apply(output.GetType(), "RefreshSpace", output, tape); break;
        default: throw new Exception("unexpected case " + mode);
    }
    if (mode != "power lost in early callback" && mode != "missing cycle callback")
        Check(!Allowed(reserved, host), mode + " admission refused");
    int before = Energy();
    Use(reserved, host); // Call even after rejection to exercise stale UI dispatch.
    Check(Shims.count == 0 && Shims.sounds == 0 && Progress() == 0 && Energy() == (mode == "power lost in early callback" ? 0 : before),
        mode + " no tool, sound or billing");
}
// Restore the same partially paid job into fresh inventories on every run.
// SaveManager attaches the saved children in storage order. PlayerStore then
// reinstalls native removal rules, whose delegates differ from a fresh lock.
var original = Static("Tape", "FromOrdinarySupplier", Guid.NewGuid(), Guid.NewGuid(), 3);
var blank = Static("Tape", "Blank", Guid.NewGuid());
var copyJob = Static("CopyJob", "Start", Guid.NewGuid(), original, blank);
void RestoreCopier(string mode)
{
    const string jobKey = "braindance_expansion.copy_job_v1", inputLock = "braindance_expansion.input_lock";
    var host = Item("braindance_duplicator");
    var op = Un(M("Duplicator"));
    var first = Slot();
    var blanks = DiscGrid();
    var output = Un(M("BraindanceMachineOutput"));
    var grid = DiscGrid();
    Set(output, "Grid", grid);
    InstallRule(output, grid);
    Set(op, "output", output);
    Set(op, "machine", host);
    Set(op, "sourceSlot", first);
    Set(op, "carrierSlot", blanks);
    Set(op, "modules", Grid());
    Set(op, "workLocks", M("BraindanceWorkLocks").GetConstructors(flags).Single(c => !c.IsStatic).Invoke(new[] { host, first, blanks }));
    Set(op, "workloadLabel", Un(N("MachineryText")));
    Set(op, "progressLayout", Un(N("MachineryStack")));
    Set(op, "bar", Un(N("MachineryProgressBar")));
    var power = Item("energy_credit");
    Tag(power, "power_source_item", true);
    Tag(power, energyTag, 99);
    Tag(power, "power_source_item_max_energy", 100);
    var cell = Slot(power);
    Set(op, "battery", cell);
    Set(power, "parentInventory", cell);
    Tag(host, "STANDARD_MACHINE_TAG", true);
    Tag(host, "MACHINERY_DRAWN_POWER_BASE", 12);
    Tag(host, "machinery_drawn_power", 12);
    Apply(N("MachineProgressHelper"), "InitProgressTypeMachine", null, host, 12, false);
    int target = (int)Read(copyJob, "Workload");
    string encoded = (string)Apply(M("CopyJob"), "Encode", copyJob)!;
    if (mode == "v2 missing locks") encoded = "2" + encoded[1..encoded.LastIndexOf('|')];
    Tag(host, jobKey, encoded);
    Tag(host, "LOCKED_WORKING_TAG", true);
    Tag(host, "MACHINE_PROGRESS_CURRENT_TAG", target - 1);
    Tag(host, "MACHINE_PROGRESS_TARGET_TAG", target);
    var tape = Disc(masterId, original, true);
    var carrier = Disc("braindance_carrier", blank, true);
    var removalRule = N("GameItem").GetProperty("mayInventoryRemoveItemFunc", flags)!.PropertyType;
    var prior = typeof(Shims).GetMethod("AllowRemoval")!.CreateDelegate(removalRule);
    Set(tape, "mayInventoryRemoveItemFunc", prior);
    if (mode != "v2 missing locks")
        foreach (var disc in new[] { tape, carrier }) { Tag(disc, inputLock, true); Tag(disc, "LOCKED_TAG", true); }
    bool Removable(object item) => (bool)Apply(N("GameItem"), "MayRemove", item)!;
    void Refresh() => Apply(op.GetType(), "Refresh", op);
    Action<object, object, object> added = (_, _, _) => Refresh();
    Set(first, "onSlotAddItemEndFunc", added);
    Set(blanks, "onSlotAddItemEndFunc", added);
    void Attach(object inventory, object disc)
    {
        if (inventory == blanks)
            Apply(N("GridShapeBuilder"), "SetTransform", Read(disc, "modifiedShape"), 0, Contents(blanks).Count, false, 0);
        if (!(bool)Apply(inventory.GetType(), "UncheckedAccept", inventory, disc)!) throw new Exception("attachment failed");
    }
    var decoding = N("SaveManager").GetProperty("IsDecoding", flags)!;
    decoding.SetValue(null, true);
    try
    {
        if (mode == "blank first") Attach(blanks, carrier);
        Attach(first, tape);
        Check(Has(tape, "LOCKED_TAG") && Has(host, "LOCKED_WORKING_TAG"), mode + " retains source and module locks during decoding");
        if (mode == "full queue")
            for (int i = 0; i < 2; i++) Attach(blanks, Disc("braindance_carrier", Static("Tape", "Blank", Guid.NewGuid()), true));
        if (mode != "blank first" && mode != "missing blank") Attach(blanks, carrier);
    }
    finally { decoding.SetValue(null, false); }
    if (mode == "blank first") Apply(op.GetType(), "OnLoad", op);
    foreach (var disc in Contents(blanks).Cast<object>().Append(tape)) Apply(N("GeneralHelper"), "LoadLockItem", null, disc);
    Apply(op.GetType(), "OnLoad", op);
    Refresh();
    void Cycle() => Apply(op.GetType(), "Cycle", op);
    if (mode == "missing blank")
    {
        Cycle();
        Check(!Has(host, jobKey) && Removable(tape) && Number(power, energyTag) == 99, "invalid job releases the restored source without charge");
        return;
    }
    Check(!Removable(tape) && !Removable(carrier) && Number(host, "MACHINE_PROGRESS_CURRENT_TAG") == target - 1 &&
        Contents(blanks).Cast<object>().Where(it => it != carrier).All(Removable), mode + " locks only the active pair and keeps paid progress");
    if (mode == "cancel")
    {
        var rule = typeof(Shims).GetMethod("ForeignCheck")!.CreateDelegate(removalRule);
        Set(tape, "mayInventoryRemoveItemFunc", rule);
        Tag(host, "TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT", -100);
        Check((bool)Apply(op.GetType(), "CanCancel", op, host)!, "restored stalled copy can be cancelled");
        Apply(op.GetType(), "End", op, (object?)null);
        Refresh();
        Check(ReferenceEquals(Read(tape, "mayInventoryRemoveItemFunc"), rule) && !Has(tape, inputLock) &&
            !Has(tape, "LOCKED_TAG") && Removable(carrier) && Number(power, energyTag) == 99, "cancel preserves a later removal rule");
        return;
    }
    if (mode == "full queue")
    {
        for (int i = 0; i < 3; i++)
        {
            var disc = Disc(masterId, source, true);
            Apply(N("GridShapeBuilder"), "SetTransform", Read(disc, "modifiedShape"), 0, i, false, 0);
            Put(grid, disc);
        }
        Cycle();
        Check(!Removable(tape) && !Removable(carrier) && Number(power, energyTag) == 99, "blocked copy retains locks without charge");
        Contents(grid).Clear();
    }
    Cycle();
    Check(ReferenceEquals(Read(tape, "mayInventoryRemoveItemFunc"), prior), mode + " restores the original removal rule");
    Check(!Has(host, jobKey) && !Has(host, "LOCKED_WORKING_TAG") && !Has(tape, inputLock) && !Has(tape, "LOCKED_TAG") &&
        Removable(tape) && Removable(carrier) && Number(power, energyTag) == 87 && Contents(grid).Count == 1 &&
        ReferenceEquals(Contents(grid)[0], carrier), mode + " commits to the scheduled blank and frees both discs");
}
object Hopper(bool intake,int id,int order=1) {
    var h=Item(intake?"intake_hopper":"outlet_hopper");
    Set(h,"uniqueId",id);
    Tag(h,intake?"HOPPER_INTAKE_TAG":"HOPPER_OUTLET_TAG",true);
    Tag(h,"HOPPER_ORDER_INT",order);
    Tag(h,"HOPPER_FILTER_MODE_INT",0);
    Tag(h,"HOPPER_FILTER_STRING","");
    Tag(h,"HOPPER_KEEP_INT",0);
    Tag(h,"HOPPER_ON_ADD_BOOL",false);
    // Native hopper is a 2x2 piece; not a fake one-cell marker.
    var footprint=Activator.CreateInstance(N("GridShapeBuilder"),2,2)!;
    Apply(N("GridShapeBuilder"),"SetDataFill",footprint,(byte)1);
    var shape=Apply(N("GridShapeBuilder"),"Build",footprint)!;
    Set(h,"shape",shape);Set(h,"modifiedShape",shape);
    return h;
}
// Recreate an item from the native save node without carrying over its old inventory or delegates.
object ReloadItem(object original)
{
    var save = N("SaveManager");
    Apply(save, "InitHeap", null);
    Apply(save, "AddHeap", null, original);
    var node = Apply(save, "EncodeNode", null, original)!;
    object Field(string key) => node.GetType().GetField(key, flags)!.GetValue(node)!;
    var loaded = Item((string)Field("identifier"));
    Set(loaded, "uniqueId", Field("uniqueId"));
    Set(loaded, "state", Field("itemState"));
    Set(loaded, "modifiedState", Field("itemState"));
    Set(loaded, "shape", Field("itemShape"));
    Set(loaded, "modifiedShape", Field("itemModifiedShape"));
    Apply(save, "InitHeap", null);
    return loaded;
}
void Attach(object grid,object item) {
    var chosen=Apply(N("GameGridInventory"),"TryFindOneValidInventorySlot",grid,item)!;
    Check(chosen!=null,"native grid accepts "+Read(item,"identifier"));
    Apply(N("SlotMarker"),"TryAcceptOnce",chosen,1);
    Check(ReferenceEquals(Read(item,"parentInventory"),grid),"native transfer places "+Read(item,"identifier"));
}
void Automation()
{
    Shims.Reset();
    int rows=(int)M("BraindanceMachineOutput").GetField("AutomationRows",flags)!.GetRawConstantValue()!;
    // Build the usual headless machine graph, retaining production Cycle,
    // native power accounting, committed tape revision and all locks.
    var copier=Un(M("Duplicator"));
    var host=Item("braindance_duplicator");
    Set(copier,"machine",host);
    Set(copier,"modules",Grid());
    Set(copier,"workloadLabel",Un(N("MachineryText")));
    Set(copier,"progressLayout",Un(N("MachineryStack")));
    Set(copier,"bar",Un(N("MachineryProgressBar")));
    var power=Item("energy_credit");
    Tag(power,"power_source_item",true);Tag(power,energyTag,99);Tag(power,"power_source_item_max_energy",100);
    var cell=Slot(power);
    Set(copier,"battery",cell);Set(power,"parentInventory",cell);
    Tag(host,"STANDARD_MACHINE_TAG",true);
    Tag(host,"MACHINERY_DRAWN_POWER_BASE",12);Tag(host,"machinery_drawn_power",12);
    Apply(N("MachineProgressHelper"),"InitProgressTypeMachine",null,host,12,false);
    var sourceDisc=Disc(masterId,original,true);
    var first=Slot(sourceDisc);
    Set(sourceDisc,"parentInventory",first);Set(copier,"sourceSlot",first);
    var blankGrid=DiscGrid(rows);
    Set(copier,"carrierSlot",blankGrid);InstallRule(copier,blankGrid);
    Set(copier,"workLocks",M("BraindanceWorkLocks").GetConstructors(flags).Single(c=>!c.IsStatic).Invoke(new[]{host,first,blankGrid}));
    var supply=DiscGrid(7);
    var destination=DiscGrid(rows);
    var intake=Hopper(true,1001);
    var outlet=Hopper(false,1002);
    Attach(supply,intake);
    Attach(blankGrid,outlet);
    var result=Un(M("BraindanceMachineOutput"));
    var resultGrid=DiscGrid(rows);
    Set(result,"Grid",resultGrid);InstallRule(result,resultGrid);Set(copier,"output",result);
    var outputIntake=Hopper(true,1003,6);
    var deliveryOutlet=Hopper(false,1004);
    Attach(resultGrid,outputIntake);
    Attach(destination,deliveryOutlet);
    Apply(N("HopperHelper"),"Link",null,intake,outlet);
    Apply(N("HopperHelper"),"Link",null,outputIntake,deliveryOutlet);
    Check(Number(intake,"HOPPER_LINK_INT")==1002 && Number(outputIntake,"HOPPER_LINK_INT")==1004,
        "real hopper link stores the native outlet unique ID");
    var inBlank=Disc("braindance_carrier",Static("Tape","Blank",Guid.NewGuid()),true);
    var pinned=Disc("braindance_carrier",Static("Tape","Blank",Guid.NewGuid()),true);
    Tag(pinned,"PINNED_TAG",true);
    var finished=Disc(masterId,Static("Tape","FromOrdinarySupplier",Guid.NewGuid(),Guid.NewGuid(),3),true);
    var raw=Disc(masterId,Static("Tape","Raw",Guid.NewGuid(),3,null),true);
    var edited=Disc("braindance_carrier",completeCopy(),true);
    object completeCopy() {
        var b=Static("Tape","Blank",Guid.NewGuid());
        var j=Static("CopyJob","Start",Guid.NewGuid(),original,b);
        return Static("Tape","Finish",j,original,b);
    }
    foreach(var it in new[]{inBlank,pinned,finished,raw,edited})Attach(supply,it);
    var list=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(N("GameItem")))!;
    list.Add(intake);list.Add(outlet);list.Add(outputIntake);list.Add(deliveryOutlet);
    Shims.items=list;
    // Use native before-machines scheduler. Role filter belongs to the destination,
    // independent of shared item identifier or intake whitelist.
    Apply(N("HopperHelper"),"RunWindow",null,1);
    Check(Contents(blankGrid).Count==2 && Contents(blankGrid).Contains(inBlank) &&
        Contents(supply).Contains(pinned) && Contents(supply).Contains(finished) &&
        Contents(supply).Contains(raw) && Contents(supply).Contains(edited),
        "native phase 1 transfers only the unpinned blank, not finished carrier or raw master");
    string before=(string)Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",inBlank))!;
    // Force a one-night copy without altering production values or flow.
    Static("Balance","Load","machines.duplicator.speed=1000",null);
    Apply(copier.GetType(),"Cycle",copier);
    var copied=Static("ExpansionMod","ReadTape",inBlank);
    Check(ReferenceEquals(Read(inBlank,"parentInventory"),resultGrid) &&
        Read(copied,"Role").ToString()=="Finished" && Number(power,energyTag)==87 &&
        !Has(host,"braindance_expansion.copy_job_v1") && !Has(outlet,"LOCKED_TAG") &&
        ReferenceEquals(Read(sourceDisc,"parentInventory"),first) &&
        Equals(Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",sourceDisc)),Apply(M("Tape"),"Encode",original)),
        "actual copy night consumes 12 power, preserves master, and ejects one physical output beside intake");
    Apply(copier.GetType(),"Cycle",copier);
    Check(Number(power,energyTag)==87,"hopper with no remaining blank never starts or pays for a job");
    Apply(N("HopperHelper"),"RunWindow",null,1);
    Check(ReferenceEquals(Read(inBlank,"parentInventory"),resultGrid),"phase 1 does not run phase 2 output hopper");
    Apply(N("HopperHelper"),"RunWindow",null,2);
    Check(ReferenceEquals(Read(inBlank,"parentInventory"),destination) &&
        Contents(resultGrid).Count==1 && Contents(blankGrid).Count==1 &&
        (string)Apply(M("Tape"),"Encode",Static("ExpansionMod","ReadTape",inBlank))! == (string)Apply(M("Tape"),"Encode",copied)! &&
        before!=(string)Apply(M("Tape"),"Encode",copied)!,
        "native phase 2 delivers the same physical committed copy and data once");
    Apply(N("HopperHelper"),"RunWindow",null,2);
    Check(Contents(destination).Count==2,"re-running hopper phase does not duplicate the output");
    // Keep, filter and pin are vanilla rules, not a new transfer implementation.
    Tag(pinned,"PINNED_TAG",false);Tag(intake,"HOPPER_FILTER_MODE_INT",1);Tag(intake,"HOPPER_FILTER_STRING",masterId);
    Apply(N("HopperHelper"),"RunWindow",null,1);
    Check(Contents(blankGrid).Count==1,"native inclusion filter can hold back the blank");
    Tag(intake,"HOPPER_FILTER_MODE_INT",0);Tag(intake,"HOPPER_KEEP_INT",1);
    // One blank and one finished carrier share the native ID. The native keep
    // counter counts the identifier, not the contents; admission still rejects the copy.
    Apply(N("HopperHelper"),"RunWindow",null,1);
    Check(Contents(blankGrid).Count==2 && Contents(blankGrid).Contains(pinned) && Contents(supply).Contains(edited),
        "native keep and shared carrier ID leave the unsuitable disc untouched");
    // A full destination must leave the existing disc physically in machine output.
    for(int i=0;i<rows-3;i++)Attach(destination,Disc(masterId,original,true));
    // Cycle must pause before charging when the linked destination AND local
    // output are full. Restore one output row through native delivery.
    for(int i=0;i<rows-2;i++)
    {
        var disc=Disc(masterId,original,true);
        var mark=Apply(result.GetType(),"FindForMachine",result,disc)!;
        Apply(N("SlotMarker"),"TryAcceptOnce",mark,1);
    }
    Apply(N("HopperHelper"),"RunWindow",null,2);
    Check(Contents(resultGrid).Count==rows-1,"full linked destination retains every product in machine output");
    Apply(copier.GetType(),"Cycle",copier);
    Check(Number(power,energyTag)==87 && ReferenceEquals(Read(pinned,"parentInventory"),blankGrid) &&
        Read(Static("ExpansionMod","ReadTape",pinned),"Role").ToString()=="Blank",
        "full local output with a hopper pauses copy without debiting or changing blank");
    Apply(N("GameGridInventory"),"Expel",destination,Contents(destination)[1]);
    Apply(N("HopperHelper"),"RunWindow",null,2);
    Check(Contents(resultGrid).Count==rows-2 && Contents(destination).Count==rows-1,"freeing one destination row enables one native transfer");
    Apply(copier.GetType(),"Cycle",copier);
    Check(Number(power,energyTag)==75 && ReferenceEquals(Read(pinned,"parentInventory"),resultGrid) &&
        Contents(resultGrid).Count==rows-1 && !Has(host,"braindance_expansion.copy_job_v1"),
        "next cycle completes the held blank exactly once when a local slot opens");
    Static("Balance","Load","machines.editor.base_workload=6\nmachines.editor.energy=8\nmachines.editor.speed=16\nmachines.workload_percent=150\nmachines.editor.trackerRemovalMultiplier=2\ncomplexity.theme.animal-senses=14",null);
}
if (baseline) Editor("baseline");
else
{
    CheckUpdateNote();
    CheckChipCatalog();
    EditorChipInventoryChecks.Run(native, mod, Item, DiscGrid, Attach, Slot, Set, Tag, Check, ReloadItem);
    Programs(); Editor("program"); Automation(); Editor("automation"); Editor("handoff"); Editor("panel");
    foreach (string mode in new[] { "external listeners", "duplicate callback", "two boosts then night", "finish on boost", "existing night", "same-day reload", "blocked then resume", "missing cell", "missing chip", "missing tape", "unowned chip", "unowned host", "unowned tool", "insufficient energy", "invalid old job", "zero speed", "missing cycle callback", "power lost in early callback", "blocked output" })
        Editor(mode);
    Shims.Reset();
    var machine = Item("unrelated_machine");
    Tag(machine, "STANDARD_MACHINE_TAG", true);
    var eventType = N("GameItemFunc").GetProperty("onCycleEndSlotItemFunc", flags)!.PropertyType;
    Set(machine, "onCycleEndEarlySlotItemFunc", typeof(Shims).GetMethod("Early")!.CreateDelegate(eventType));
    Set(machine, "onCycleEndSlotItemFunc", typeof(Shims).GetMethod("Regular")!.CreateDelegate(eventType));
    var tool = NewTool();
    Check(Allowed(tool, machine), "unrelated standard machine accepted");
    Use(tool, machine);
    Check(Shims.early == 1 && Shims.regular == 1 && Shims.count == 1 && Shims.sounds == 1, "unrelated machine retains original callback chain");
    foreach (string mode in new[] { "source first", "blank first", "full queue", "cancel", "missing blank", "v2 missing locks" })
        RestoreCopier(mode);
}
Console.WriteLine("PASS " + passed + " turbo checks");
public static class Shims
{
    public static int? MissingModules;
    public static void ObserveLabel(string key, object[] args)
    {
        if (key == "editor_plan_modules") MissingModules = (int)args.Single();
    }
    public static object tool = null!, audio = null!;
    public static int count, sounds, early, regular;
    public static string trace = "";
    public static void ForeignUse(object source, object target) => trace += count;
    public static bool ForeignCheck(object source, object target) => false;
    public static bool AllowRemoval(object item, object inventory) => true;
    public static Action? before;
    public static Func<string, object> paper = null!;
    public static object NewPaper(string id, bool _) => paper(id);
    public static object NewTool() => tool;
    public static object items = null!;
    public static bool Reject(object item, object inventory) => false;
    public static object HopperItems() => items;
    public static void Destroy(object o)
    {
        if (!ReferenceEquals(o, tool)) throw new Exception("wrong item destroyed");
        count++;
    }
    public static object Audio() => audio;
    public static bool Play(string key)
    {
        if (key == "turbo") sounds++;
        return true;
    }
    public static void Early(object item, object inventory, object marker)
    {
        early++;
        before?.Invoke();
    }
    public static void Regular(object item, object inventory, object marker) => regular++;
    public static void Reset()
    {
        count = sounds = early = regular = 0;
        before = null;
        trace = "";
    }
}
