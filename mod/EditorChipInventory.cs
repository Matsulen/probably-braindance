using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class EditorChipInventory
    {
        internal static bool Usable(GameItem chip, EditKind? expected = null)
        {
            var operation = ExpansionMod.GetEditKind(chip);
            bool current = operation != EditKind.None && operation != EditKind.RoughCut &&
                (!expected.HasValue || expected == operation);
            if (!current && ProgrammableEditChip.LearnedId(chip, expected) == null) return false;
            return chip.unitCount == 1 && !chip.IsTag("ITEM_BEHIND_LOCK_TAG") && !ProgrammableChipHelper.IsBusy(chip) &&
                GeneralHelper.IsItemEffectivelyOwned(chip);
        }

        private static bool Removable(GameItem chip) => chip.MayRemove() && chip.MaxNumRemove() >= 1;

        internal static bool Selectable(GameItem chip) => Usable(chip) && Removable(chip);

        internal static bool Installed(GameSlotInventory[] slots, GameItem chip) =>
            chip.parentInventory is GameSlotInventory slot && ReferenceEquals(slot.childItem, chip) &&
            Array.IndexOf(slots, slot) >= 0;

        // Each physical chip appears once, even if it knows several programs. Browsing never allocates IDs.
        internal static GameItem[] Available(GameItem machine)
        {
            var slots = OvernightEditor.ChipSlots(machine);
            if (slots.Length == 0 || !GeneralHelper.IsItemEffectivelyOwned(machine)) return Array.Empty<GameItem>();
            var result = new List<GameItem>();
            foreach (var slot in slots)
                if (slot.childItem is GameItem chip && ReferenceEquals(chip.parentInventory, slot) &&
                    Selectable(chip)) result.Add(chip);

            if (EmporiumEntry.Instance is EmporiumEntry shop)
                foreach (var item in shop.GetAllOwnedItems(false, false))
                    if (Usable(item) && BraindanceMarketRequests.InSelectableStock(shop, item) &&
                        Removable(item) && !result.Contains(item)) result.Add(item);
            return result.ToArray();
        }

        internal static bool Free(GameSlotInventory slot) => slot.childItem == null && !slot.IsInsertLocked();

        private static int Shortfall(GameSlotInventory[] slots, GameItem[] chips)
        {
            int needed = 0;
            foreach (var chip in chips) if (!Installed(slots, chip)) needed++;
            foreach (var slot in slots) if (Free(slot)) needed--;
            return needed;
        }

        private static SlotMarker? ReturnSlot(EmporiumEntry shop, GameSlotInventory slot, GameItem[] selected)
        {
            if (!(slot.childItem is GameItem chip) || !ReferenceEquals(chip.parentInventory, slot) ||
                slot.IsInsertLocked() || Array.IndexOf(selected, chip) >= 0 || !Selectable(chip)) return null;
            return EditorChipOrigin.ReturnSlot(shop, chip);
        }

        internal static bool CanFit(GameItem machine, GameItem[] chips)
        {
            var slots = OvernightEditor.ChipSlots(machine);
            var needed = Shortfall(slots, chips);
            if (needed <= 0) return true;
            if (!(EmporiumEntry.Instance is EmporiumEntry shop)) return false;
            foreach (var slot in slots)
                if (ReturnSlot(shop, slot, chips) != null && --needed == 0) return true;
            return false;
        }

        internal static bool TryInstall(GameItem machine, GameSlotInventory[] slots, GameItem[] chips,
            EditKind[] operations, Func<bool> commit, out bool noRoom)
        {
            noRoom = false;
            if (chips.Length == 0 || chips.Length > slots.Length || chips.Length != operations.Length ||
                !GeneralHelper.IsItemEffectivelyOwned(machine) || !(EmporiumEntry.Instance is EmporiumEntry shop))
                return false;

            var programs = new List<(GameItem Chip, string Before, string After)>();
            for (int i = 0; i < chips.Length; i++)
            {
                var chip = chips[i];
                if (Array.IndexOf(operations, operations[i]) != i || Array.IndexOf(chips, chip) != i) return false;
                if (!ProgrammableEditChip.IsChip(chip)) continue;
                var id = ProgrammableEditChip.LearnedId(chip, operations[i]);
                if (id == null) return false;
                programs.Add((chip, ProgrammableEditChip.SelectedId(chip), id));
            }

            var moves = new List<(GameItem Chip, GameInventory Source, GridShape Shape, GameInventory Target, string Origin)>();
            bool Transfer(GameItem chip, GameInventory source, SlotMarker marker, bool incoming)
            {
                var shape = new GridShapeBuilder(chip.modifiedShape).Build();
                // Capture while the source still owns the chip, before native transfer
                // callbacks can change its shape, container or storage graph.
                string origin = incoming ? EditorChipOrigin.Capture(shop, source, shape) : "";
                if (incoming && origin.Length == 0) return false;
                moves.Add((chip, source, shape, marker.inventory, EditorChipOrigin.Read(chip)));
                if (marker.TryAcceptOnce(1) != 1 || !ReferenceEquals(chip.parentInventory, marker.inventory)) return false;
                EditorChipOrigin.Write(chip, origin);
                return EditorChipOrigin.Read(chip) == origin;
            }

            bool committed = false;
            try
            {
                for (int i = 0; i < chips.Length; i++)
                {
                    var chip = chips[i];
                    if (!Usable(chip, operations[i])) return false;
                    if (Installed(slots, chip))
                    {
                        if (!Removable(chip)) return false;
                        continue;
                    }
                    if (!(chip.parentInventory is GameInventory source) || !source.childItems.Contains(chip) ||
                        !BraindanceMarketRequests.InSelectableStock(shop, chip)) return false;
                    var target = Array.Find(slots, Free);
                    // Make room one chip at a time. A later swap can reuse the
                    // incoming chip's vacated cell. Undo both directions together.
                    for (int j = slots.Length - 1; target == null && j >= 0; j--)
                    {
                        var slot = slots[j];
                        var outgoing = slot.childItem;
                        var home = ReturnSlot(shop, slot, chips);
                        if (home == null || outgoing == null) continue;
                        if (!ReferenceEquals(outgoing.parentInventory, slot) || !Selectable(outgoing)) return false;
                        if (!Transfer(outgoing, slot, home, incoming: false) ||
                            !GeneralHelper.IsItemOwned(outgoing) || !Free(slot)) return false;
                        target = slot;
                    }
                    // Two displacements can compete for the same last cell after the UI preview.
                    if (target == null) { noRoom = true; return false; }
                    var marker = target.TryFindOneValidInventorySlot(chip);
                    if (marker == null || !ReferenceEquals(marker.inventory, target) ||
                        marker.targetItem != null || marker.numTransfer < 1 || !Removable(chip) || !Free(target) ||
                        !ReferenceEquals(chip.parentInventory, source) || !Usable(chip, operations[i]) ||
                        !BraindanceMarketRequests.InSelectableStock(shop, chip)) return false;

                    // Native transfer expels first. Either side can throw after changing the graph.
                    if (!Transfer(chip, source, marker, incoming: true)) return false;
                }
                for (int i = 0; i < chips.Length; i++)
                    if (!Installed(slots, chips[i]) || !Usable(chips[i], operations[i])) return false;
                // Inventory callbacks can change a later program. Only switch once every chip is in place.
                foreach (var program in programs)
                {
                    if (ProgrammableEditChip.SelectedId(program.Chip) != program.Before) return false;
                    if (program.After != program.Before) ProgrammableEditChip.SetPlanProgram(program.Chip, program.After);
                }
                committed = GeneralHelper.IsItemEffectivelyOwned(machine) && commit();
                return committed;
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("Editor chip installation: " + error);
                return false;
            }
            finally
            {
                if (!committed)
                {
                    for (int i = moves.Count - 1; i >= 0; i--)
                    {
                        var move = moves[i];
                        try { Restore(move.Chip, move.Source, move.Shape, move.Target, shop, move.Origin); }
                        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Editor chip recovery: " + error); }
                    }
                    foreach (var program in programs)
                    {
                        try
                        {
                            if (ProgrammableEditChip.SelectedId(program.Chip) != program.Before)
                                ProgrammableEditChip.SetPlanProgram(program.Chip, program.Before);
                        }
                        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Editor program recovery: " + error); }
                    }
                }
            }
        }

        private static void Restore(GameItem chip, GameInventory source, GridShape shape, GameInventory target,
            EmporiumEntry shop, string previousOrigin)
        {
            if (chip.parentInventory != null && !ReferenceEquals(chip.parentInventory, target)) return;
            var installedShape = chip.modifiedShape;
            try
            {
                // Check the original cell after expulsion: callbacks may have reused it.
                try { if (ReferenceEquals(chip.parentInventory, target)) target.Expel(chip); }
                finally
                {
                    // Reserve slots accept only the incoming selection. A previously
                    // installed chip can still go back to its exact, now empty slot.
                    if (chip.parentInventory == null && (source is GameSlotInventory origin && !(target is GameSlotInventory) ? origin.childItem == null :
                        source.CheckInventorySlotStillValid(chip, shape, chip.modifiedState)))
                    {
                        chip.modifiedShape = shape;
                        source.UncheckedAccept(chip);
                    }
                }
            }
            finally
            {
                // Expel or UncheckedAccept may throw after the chip has already moved back.
                if (ReferenceEquals(chip.parentInventory, source)) EditorChipOrigin.Write(chip, previousOrigin);
                if (chip.parentInventory == null && (target is GameSlotInventory slot ? slot.childItem == null :
                    target.CheckInventorySlotStillValid(chip, installedShape, chip.modifiedState)))
                {
                    chip.modifiedShape = installedShape;
                    target.UncheckedAccept(chip);
                }
                if (chip.parentInventory == null && GeneralHelper.IsItemOwned(chip))
                    SafeOwnedPlacement.TryPlace(shop, chip);
            }
        }
    }
}
