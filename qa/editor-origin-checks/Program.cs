using BraindanceExpansion;

int checks = 0;
void Check(bool pass, string name)
{
    if (!pass) throw new Exception("FAIL " + name);
    Console.WriteLine("PASS " + name); checks++;
}

(GameItem box, GameGridInventory interior) Case(GameInventory root, int x)
{
    var box = new GameItem();
    Put(root, box, x, 0);
    var inner = new GameGridInventory(6, 5) { Owner = box };
    var window = new GraphNodeStorage(); box.children.Add(window); window.children.Add(inner);
    return (box, inner);
}
GameItem Chip(EditKind kind, GameInventory root, int x, int y, int turn = 0, bool flip = false)
{
    var chip = new GameItem { Kind = kind, modifiedShape = new GridShape(1, 2) };
    Put(root, chip, x, y, turn, flip);
    return chip;
}
void Put(GameInventory root, GameItem chip, int x, int y, int turn = 0, bool flip = false)
{
    chip.modifiedShape = new GridShapeBuilder(chip.modifiedShape).SetTransform(x, y, flip, turn);
    root.UncheckedAccept(chip);
}
string Pos(GameItem chip) => $"{chip.modifiedShape.minX},{chip.modifiedShape.minY},{chip.modifiedShape.orientation},{chip.modifiedShape.flipped}";
string Origin(GameItem chip) => EditorChipOrigin.Read(chip);

var shop = new EmporiumEntry();
EmporiumEntry.Instance = shop;
var machine = new GameItem();
var root = shop.backInvinvElement;
var backpackFiller = new GameItem { modifiedShape = new GridShape(4, 4) };
Put(shop.invElement, backpackFiller, 0, 0);
var (decoy, blank) = Case(root, 0);
var (box, home) = Case(root, 1);
var a = Chip(EditKind.Denoise, home, 3, 1, 1, true);
var b = Chip(EditKind.Mosaic, home, 0, 1);
var c = Chip(EditKind.Stabilization, home, 1, 2);
var posA = Pos(a);
var posB = Pos(b);
var posC = Pos(c);
var slots = new[]{ new GameSlotInventory() };
OvernightEditor.Slots = slots;
bool Install(GameItem chip, bool commit = true) =>
    EditorChipInventory.TryInstall(machine, slots, [chip], [chip.Kind], () => commit, out _);

// Reproduce the user-visible misplaced return when the native owned list omits
// a still-present case. The legacy implementation silently selects the backpack
// or counter grid instead despite the recorded container ID.
Check(Install(a) && Origin(a).Length > 0, "install from case records origin");
shop.OmitContainers = true;
bool swapped = Install(b);
if (a.parentInventory == root) Console.WriteLine("Observed misplaced chip in the counter stock grid.");
Check(swapped && a.parentInventory == home && Pos(a) == posA && blank.childItems.Count == 0,
    "replacement finds the actual case despite an incomplete owned-item list and full backpack");
// Reload simulation deliberately reconstructs the objects rather than keeping
// the original reference; the persisted tag and item ID are copied.
var bAddress = Origin(b);
Check(bAddress.Length > 0, "replacement remembers the incoming chip origin");
slots[0].Expel(b);
var reloaded = new GameItem { uniqueId = b.uniqueId, Kind = b.Kind, state = b.state, modifiedShape = b.modifiedShape };
slots[0].UncheckedAccept(reloaded);
root.Expel(box);
var (loadedBox, loadedHome) = Case(root, 2);
loadedBox.uniqueId = box.uniqueId;
foreach (var item in home.childItems.ToArray()) { home.Expel(item); loadedHome.UncheckedAccept(item); }
home = loadedHome;
Check(Install(c) && reloaded.parentInventory == home && Pos(reloaded) == posB && Origin(reloaded) == "",
    "replacement after reload follows the same case ID, coordinate and orientation");
var cAddress = Origin(c);
root.Expel(loadedBox);
Check(!Install(a) && c.parentInventory == slots[0] && Origin(c) == cAddress,
    "unavailable recorded home cannot silently divert a chip");
root.UncheckedAccept(loadedBox);
home.InsertLocked = true;
Check(!Install(a) && c.parentInventory == slots[0] && Origin(c) == cAddress,
    "locked case cannot divert the installed chip");
home.InsertLocked = false;
Check(!Install(a, false) && c.parentInventory == slots[0] && Origin(c) == cAddress &&
    a.parentInventory == home && Pos(a) == posA, "failed update restores both sides and origin");
Check(Install(a) && c.parentInventory == home && Pos(c) == posC, "retry restores exact original position");

// Fill only the saved position and verify the alternative remains in the same case.
var blocker = new GameItem { modifiedShape = new GridShape(2, 1) };
Put(home, blocker, 3, 1);
Check(Install(c) && a.parentInventory == home && Pos(a) != posA && a.modifiedShape.orientation == 1 &&
    a.modifiedShape.flipped && blocker.parentInventory == home && blank.childItems.Count == 0,
    "blocked original cell uses another position in its own case");
home.Expel(blocker);
Check(Install(a) && c.parentInventory == home && Pos(c) == posC,
    "reselected chip remembers its new cell, not the earlier coordinate");

// Removal callbacks may change the source graph or mutate a shape instance.
// Capture must happen before those callbacks instead of after transfer.
slots[0].Expel(a);
EditorChipOrigin.Write(a, "");
Put(home, a, 3, 1, 1, true);
var original = Pos(a);
var pointer = home.Owner;
home.AfterRemove = item =>
{
    home.Owner = null;
    item.modifiedShape.minX = 99;
};
Check(Install(a) && Origin(a).Length > 0, "source record acquired before native detach callbacks");
home.AfterRemove = null; home.Owner = pointer;
Check(Install(b = reloaded) && a.parentInventory == home && Pos(a) == original,
    "callback-altered source still returns to pre-transfer coordinates");

// An inconsistent container graph cannot create a new untracked selection.
var previousAddress = Origin(b);
var window = loadedBox.children.Single();
window.children.Remove(home);
Check(!Install(c) && b.parentInventory == slots[0] && Origin(b) == previousAddress && c.parentInventory == home,
    "unresolvable source leaves old and incoming chips untouched");
window.children.Add(home);

// Move the case from the counter to the showcase: address follows its ID.
root.Expel(loadedBox);
var showcase = new GameGridInventory(12, 12); shop.showcaseElement = showcase;
Put(showcase, loadedBox, 4, 3);
Check(Install(c) && b.parentInventory == home && Pos(b) == posB,
    "return follows the case when moved to another selectable root");
Check(Install(b), "chip can be selected again after moving the case");

// Untagged old/manual chips keep the original safe inventory fallback.
shop.invElement.Expel(backpackFiller);
slots[0].Expel(b);
EditorChipOrigin.Write(b, "");
slots[0].UncheckedAccept(b);
Check(Install(c) && b.parentInventory == shop.invElement,
    "legacy chip without origin may return to ordinary stock");
// Three-slot update must return each physical chip to its own source.
var batchShop = new EmporiumEntry();
EmporiumEntry.Instance = batchShop;
var (_, left) = Case(batchShop.backInvinvElement, 1);
var (_, right) = Case(batchShop.backInvinvElement, 2);
var first = Chip(EditKind.Denoise, left, 2, 1);
var second = Chip(EditKind.Mosaic, right, 3, 1);
var third = Chip(EditKind.Rental, left, 0, 0);
var fourth = Chip(EditKind.Stabilization, right, 0, 0);
var batchSlots = new[]{new GameSlotInventory(), new GameSlotInventory(), new GameSlotInventory()};
OvernightEditor.Slots = batchSlots;
bool Batch(GameItem[] chips) => EditorChipInventory.TryInstall(machine, batchSlots, chips,
    chips.Select(chip => chip.Kind).ToArray(), () => true, out _);
Check(Batch([first, second, third]), "three-chip plan captures separate cases");
batchShop.OmitContainers = true;
Check(Batch([first, third, fourth]) && second.parentInventory == right && Pos(second) == "3,1,0,False" &&
    first.parentInventory is GameSlotInventory && third.parentInventory is GameSlotInventory &&
    fourth.parentInventory is GameSlotInventory, "three-chip update returns only the displaced chip to its own case");
Console.WriteLine($"Passed {checks}/{checks} checks (simulated inventory boundary).");
