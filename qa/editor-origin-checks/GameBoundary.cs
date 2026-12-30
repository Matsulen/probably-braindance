// Simulated game boundary: the editor transaction and origin logic are linked
// production sources. No claims about Unity runtime, native graph or save I/O.
namespace BraindanceExpansion;

internal class GraphNodeStorage
{
    internal List<GraphNodeStorage> children = new();
}

internal class GridShape(int w = 1, int h = 1)
{
    internal int width = w, height = h, minX, minY, orientation;
    internal bool flipped;
    internal int maxX => minX + (orientation % 2 == 0 ? width : height) - 1;
    internal int maxY => minY + (orientation % 2 == 0 ? height : width) - 1;
}

internal sealed class GridShapeBuilder : GridShape
{
    internal GridShapeBuilder(GridShape shape) : base(shape.width, shape.height)
    {
        SetTransform(shape.minX, shape.minY, shape.flipped, shape.orientation);
    }
    internal GridShapeBuilder SetTransform(int x, int y, bool flip, int turn)
    {
        minX = x; minY = y; flipped = flip; orientation = turn; return this;
    }
    internal GridShapeBuilder SetPosition(int x, int y) => SetTransform(x, y, flipped, orientation);
    internal GridShape Build() => new GridShapeBuilder(this);
}

internal sealed class TagState
{
    internal string valueString = "";
    private bool enabled;
    internal bool IsEnabled() => enabled;
    internal void SetEnabled(bool value) => enabled = value;
    internal void SetString(string value) => valueString = value;
}

internal sealed class TagSystem : Dictionary<string, TagState>
{
    internal bool TryGetTag(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TagState? value) => TryGetValue(key, out value);
}

internal sealed class GameItem : GraphNodeStorage
{
    private static int nextId = 100;
    internal int uniqueId, unitCount = 1;
    internal bool Owned = true, Locked = false, Busy = false;
    internal EditKind Kind;
    internal string Program = "";
    internal string[] Learned = [];
    internal GameInventory? parentInventory;
    internal GridShape modifiedShape = new();
    internal TagSystem state = new();
    internal Dictionary<string, TagState> modifiedState => state;
    internal bool IsTag(string tag) => state.TryGetValue(tag, out var value) && value.IsEnabled();
    internal bool MayRemove() => parentInventory != null && !Locked && !parentInventory.IsRemoveLocked();
    internal int MaxNumRemove() => MayRemove() ? 1 : 0;
    internal int GetUniqueID() => uniqueId == 0 ? uniqueId = ++nextId : uniqueId;
    internal void ModifyTag(string tag, Action<TagState> change, bool skipValidate)
    {
        if (!state.TryGetValue(tag, out var value)) state[tag] = value = new TagState();
        change(value);
    }
}

internal abstract class GameInventory : GraphNodeStorage
{
    internal readonly List<GameItem> childItems = new();
    internal GameItem? Owner;
    internal bool InsertLocked, RemoveLocked = false;
    internal Action<GameItem>? AfterRemove, AfterAccept = null;
    internal GameItem? GetParentItem() => Owner;
    internal bool IsInsertLocked() => InsertLocked;
    internal bool IsRemoveLocked() => RemoveLocked;
    internal abstract SlotMarker? TryFindOneValidInventorySlot(GameItem chip);
    internal abstract bool CheckInventorySlotStillValid(GameItem chip, GridShape shape, Dictionary<string, TagState> state);
    internal void Expel(GameItem chip)
    {
        if (chip.parentInventory != this || !childItems.Remove(chip)) throw new InvalidOperationException("Wrong source");
        chip.parentInventory = null;
        AfterRemove?.Invoke(chip);
    }
    internal void UncheckedAccept(GameItem chip)
    {
        if (chip.parentInventory != null) throw new InvalidOperationException("Still owned by another inventory");
        chip.parentInventory = this;
        childItems.Add(chip);
        AfterAccept?.Invoke(chip);
    }
}

internal sealed class GameSlotInventory : GameInventory
{
    internal GameItem? childItem => childItems.FirstOrDefault();
    internal override SlotMarker? TryFindOneValidInventorySlot(GameItem chip) =>
        childItem == null && !InsertLocked ? new(this, chip, new GridShapeBuilder(chip.modifiedShape).SetTransform(0, 0, false, 0)) : null;
    internal override bool CheckInventorySlotStillValid(GameItem chip, GridShape shape, Dictionary<string, TagState> state) =>
        childItem == null && !InsertLocked;
}

internal sealed class GameGridInventory(int w, int h) : GameInventory
{
    internal GridShape inventoryShape = new(w, h);
    internal SlotMarker? TryInventorySlot(GameItem chip, int count, GridShape shape, Dictionary<string, TagState> state) =>
        count == 1 && CheckInventorySlotStillValid(chip, shape, state) ? new(this, chip, new GridShapeBuilder(shape)) : null;
    internal override bool CheckInventorySlotStillValid(GameItem chip, GridShape shape, Dictionary<string, TagState> state) =>
        !InsertLocked && shape.minX >= 0 && shape.minY >= 0 && shape.maxX <= inventoryShape.maxX &&
        shape.maxY <= inventoryShape.maxY && childItems.All(item => ReferenceEquals(item, chip) ||
            item.modifiedShape.maxX < shape.minX || item.modifiedShape.minX > shape.maxX ||
            item.modifiedShape.maxY < shape.minY || item.modifiedShape.minY > shape.maxY);
    internal override SlotMarker? TryFindOneValidInventorySlot(GameItem chip)
    {
        var shape = new GridShapeBuilder(chip.modifiedShape);
        for (int y = 0; y <= inventoryShape.maxY; y++)
            for (int x = 0; x <= inventoryShape.maxX; x++)
                if (TryInventorySlot(chip, 1, shape.SetTransform(x, y, false, 0), chip.modifiedState) is SlotMarker marker)
                    return marker;
        return null;
    }
}

internal sealed class SlotMarker(GameInventory inventory, GameItem chip, GridShape shape)
{
    internal readonly GameInventory inventory = inventory;
    internal GameItem? targetItem => null;
    internal int numTransfer => 1;
    internal int TryAcceptOnce(int amount)
    {
        if (amount != 1 || chip.parentInventory is not GameInventory source) return 0;
        source.Expel(chip);
        chip.modifiedShape = shape;
        inventory.UncheckedAccept(chip);
        return 1;
    }
}

internal sealed class EmporiumEntry
{
    internal static EmporiumEntry? Instance;
    internal GameInventory invElement = new GameGridInventory(4, 4);
    internal GameInventory backInvinvElement = new GameGridInventory(12, 12);
    internal GameInventory? showcaseElement = null, backInvinvElementCounter = null, frontInvinvElement = null;
    // Explicitly model an incomplete owned enumeration. All physical roots remain present.
    internal bool OmitContainers;
    internal List<GameItem> GetAllOwnedItems(bool a, bool b)
    {
        var all = new List<GameItem>();
        void Visit(GraphNodeStorage node)
        {
            if (node is GameInventory inv)
                foreach (var item in inv.childItems) Visit(item);
            else if (node is GameItem item)
            {
                if (!OmitContainers || item.children.Count == 0) all.Add(item);
                foreach (var child in item.children) Visit(child);
            }
            else foreach (var child in node.children) Visit(child);
        }
        foreach (var inv in new[]{invElement, backInvinvElement, showcaseElement, backInvinvElementCounter, frontInvinvElement})
            if (inv != null) Visit(inv);
        return all;
    }
}

internal enum EditKind { None, RoughCut, Denoise, Mosaic, Rental, Stabilization }
internal static class ExpansionMod
{
    internal static EditKind GetEditKind(GameItem chip) => chip.Kind;
}
internal static class GeneralHelper
{
    internal static bool IsItemOwned(GameItem item) => item.Owned;
    internal static bool IsItemEffectivelyOwned(GameItem item) => item.Owned;
    internal static bool MayPlayerInsertInto(GameInventory inventory) => !inventory.InsertLocked;
}
internal static class ProgrammableChipHelper
{
    internal static bool IsBusy(GameItem chip) => chip.Busy;
}
internal static class ProgrammableEditChip
{
    internal static bool IsChip(GameItem chip) => chip.Learned.Length > 0;
    internal static string? LearnedId(GameItem chip, EditKind? expected) =>
        chip.Learned.FirstOrDefault(x => expected == null || x == expected.ToString());
    internal static string SelectedId(GameItem chip) => chip.Program;
    internal static void SetPlanProgram(GameItem chip, string id) => chip.Program = id;
}
internal static class OvernightEditor
{
    internal static GameSlotInventory[] Slots = [];
    internal static GameSlotInventory[] ChipSlots(GameItem machine) => Slots;
}
internal static class BraindanceMarketRequests
{
    internal static bool InSelectableStock(EmporiumEntry shop, GameItem item) => InSelectableInventory(shop, item.parentInventory);
    internal static bool InSelectableInventory(EmporiumEntry shop, GameInventory? inventory)
    {
        for (int depth = 0; inventory != null && depth < 64; depth++)
        {
            if (inventory.IsRemoveLocked()) return false;
            if (ReferenceEquals(inventory, shop.invElement) || ReferenceEquals(inventory, shop.backInvinvElement) ||
                ReferenceEquals(inventory, shop.showcaseElement) || ReferenceEquals(inventory, shop.backInvinvElementCounter) ||
                ReferenceEquals(inventory, shop.frontInvinvElement)) return true;
            if (inventory.Owner is not GameItem owner || !owner.Owned || owner.Locked) return false;
            inventory = owner.parentInventory;
        }
        return false;
    }
}
internal static class SafeOwnedPlacement
{
    internal static bool TryPlace(EmporiumEntry shop, GameItem chip) =>
        throw new InvalidOperationException("Unexpected emergency fallback");
}
