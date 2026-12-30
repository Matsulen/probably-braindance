using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class EditorChipOrigin
    {
        private const string Tag = "braindance_expansion.editor_chip_origin_v1";

        // Use the chip's saved state directly. This private tag does not affect its shape or program.
        internal static string Read(GameItem chip) =>
            chip.state.TryGetTag(Tag, out var tag) && tag.IsEnabled() ? tag.valueString ?? "" : "";

        internal static void Write(GameItem chip, string value)
        {
            if (Read(chip) == value) return;
            chip.ModifyTag(Tag, tag => { tag.SetEnabled(value.Length != 0); tag.SetString(value); }, skipValidate: true);
        }

        // Stable indices for the five shop inventories accepted by InSelectableStock.
        private static GameInventory?[] Roots(EmporiumEntry shop) => new GameInventory?[]
        {
            shop.invElement, shop.backInvinvElement, shop.showcaseElement,
            shop.backInvinvElementCounter, shop.frontInvinvElement
        };

        // Follow the owner's native storage order, never the positions of items inside it.
        private static List<GameInventory> Compartments(GameItem owner)
        {
            var result = new List<GameInventory>();
            var pending = new Queue<GraphNodeStorage>(owner.children);
            while (pending.Count > 0)
            {
                var node = pending.Dequeue();
                if (node is GameInventory inventory) result.Add(inventory);
                else if (!(node is GameItem))
                    foreach (var child in node.children) pending.Enqueue(child);
            }
            return result;
        }

        // Use the same five roots that admit chips into the editor. Native owned-item
        // lists can be filtered; matching a saved ID does not depend on their scope.
        private static GameItem? FindOwner(EmporiumEntry shop, int id)
        {
            var pending = new Queue<GameInventory>();
            var visited = new HashSet<GameInventory>();
            foreach (var root in Roots(shop))
                if (root != null) pending.Enqueue(root);
            while (pending.Count > 0)
            {
                var inventory = pending.Dequeue();
                if (!visited.Add(inventory) || !BraindanceMarketRequests.InSelectableInventory(shop, inventory)) continue;
                foreach (var item in inventory.childItems)
                {
                    if (!ReferenceEquals(item.parentInventory, inventory) || !GeneralHelper.IsItemOwned(item)) continue;
                    if (item.uniqueId == id) return item;
                    foreach (var compartment in Compartments(item)) pending.Enqueue(compartment);
                }
            }
            return null;
        }

        internal static string Capture(EmporiumEntry shop, GameInventory source, GridShape shape)
        {
            int ownerId = 0, index = Array.IndexOf(Roots(shop), source);
            if (index < 0)
            {
                var owner = source.GetParentItem();
                if (owner == null || (index = Compartments(owner).IndexOf(source)) < 0) return "";
                ownerId = owner.GetUniqueID();
                if (ownerId <= 0) return "";
            }
            return FormattableString.Invariant($"{ownerId}|{index}|{shape.minX}|{shape.minY}|{shape.orientation}|{(shape.flipped ? 1 : 0)}");
        }

        internal static SlotMarker? ReturnSlot(EmporiumEntry shop, GameItem chip)
        {
            // Only chips without a recorded origin can use legacy stock. A recorded
            // but unavailable home must never silently divert into another inventory.
            string address = Read(chip);
            if (address.Length == 0) return Find(shop.invElement, chip) ?? Find(shop.backInvinvElement, chip);
            var fields = address.Split('|');
            if (fields.Length != 6 || !int.TryParse(fields[0], out int ownerId) || ownerId < 0 ||
                !int.TryParse(fields[1], out int index) || index < 0 ||
                !int.TryParse(fields[2], out int x) || !int.TryParse(fields[3], out int y) ||
                !int.TryParse(fields[4], out int turn) || turn < 0 || turn > 3 ||
                (fields[5] != "0" && fields[5] != "1")) return null;

            GameInventory? stock;
            if (ownerId == 0)
            {
                var roots = Roots(shop);
                stock = index < roots.Length ? roots[index] : null;
            }
            else
            {
                var owner = shop.GetAllOwnedItems(false, true).Find(item => item.uniqueId == ownerId) ??
                    FindOwner(shop, ownerId);
                if (owner == null) return null;
                var compartments = Compartments(owner);
                stock = index < compartments.Count ? compartments[index] : null;
            }
            if (stock == null) return null;
            if (!BraindanceMarketRequests.InSelectableInventory(shop, stock)) return null;
            var original = new GridShapeBuilder(chip.modifiedShape).SetTransform(x, y, fields[5] == "1", turn);
            return Find(stock, chip, original);
        }

        private static SlotMarker? Find(GameInventory? stock, GameItem chip, GridShapeBuilder? original = null)
        {
            if (stock == null || stock.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(stock)) return null;
            SlotMarker? Valid(SlotMarker? marker) => marker != null && ReferenceEquals(marker.inventory, stock) &&
                marker.targetItem == null && marker.numTransfer >= 1 ? marker : null;

            if (original != null && stock is GameGridInventory grid)
            {
                SlotMarker? At(int x, int y) => Valid(grid.TryInventorySlot(chip, 1, original.SetPosition(x, y), chip.modifiedState));
                var bounds = grid.inventoryShape;
                if (original.minX >= bounds.minX && original.minY >= bounds.minY &&
                    original.maxX <= bounds.maxX && original.maxY <= bounds.maxY &&
                    At(original.minX, original.minY) is SlotMarker exact) return exact;
                // Native free placement starts at orientation zero. Try the saved turn and flip first.
                for (int y = bounds.minY; y <= bounds.maxY; y++)
                    for (int x = bounds.minX; x <= bounds.maxX; x++)
                        if (At(x, y) is SlotMarker available) return available;
            }
            return Valid(stock.TryFindOneValidInventorySlot(chip));
        }
    }
}
