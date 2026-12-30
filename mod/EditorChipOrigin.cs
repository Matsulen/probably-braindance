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

        internal static string Capture(EmporiumEntry shop, GameInventory source, GridShape shape)
        {
            int ownerId = 0, index = Array.IndexOf(Roots(shop), source);
            if (index < 0)
            {
                var owner = source.GetParentItem();
                if (owner == null || (index = Compartments(owner).IndexOf(source)) < 0) return "";
                ownerId = owner.GetUniqueID();
            }
            return FormattableString.Invariant($"{ownerId}|{index}|{shape.minX}|{shape.minY}|{shape.orientation}|{(shape.flipped ? 1 : 0)}");
        }

        internal static SlotMarker? ReturnSlot(EmporiumEntry shop, GameItem chip)
        {
            // Old saves, manually inserted chips and a container no longer owned by the
            // player have no recoverable destination. Keep the previous safe fallback.
            SlotMarker? Legacy() => Find(shop.invElement, chip) ?? Find(shop.backInvinvElement, chip);
            var fields = Read(chip).Split('|');
            if (fields.Length != 6 || !int.TryParse(fields[0], out int ownerId) || ownerId < 0 ||
                !int.TryParse(fields[1], out int index) || index < 0 ||
                !int.TryParse(fields[2], out int x) || !int.TryParse(fields[3], out int y) ||
                !int.TryParse(fields[4], out int turn) || turn < 0 || turn > 3 ||
                (fields[5] != "0" && fields[5] != "1")) return Legacy();

            GameInventory? stock;
            if (ownerId == 0)
            {
                var roots = Roots(shop);
                stock = index < roots.Length ? roots[index] : null;
            }
            else
            {
                var owner = shop.GetAllOwnedItems(false, true).Find(item => item.uniqueId == ownerId);
                if (owner == null) return Legacy();
                var compartments = Compartments(owner);
                stock = index < compartments.Count ? compartments[index] : null;
            }
            if (stock == null) return Legacy();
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
