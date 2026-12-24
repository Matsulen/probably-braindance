using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Native DNA-style grid. No item is spawned here: the machine moves its
    // original workpiece into output, so IDs, ownership and saved features survive.
    internal sealed class BraindanceMachineOutput
    {
        // Three horizontal discs plus one 2x2 native hopper fit without changing old coordinates.
        internal const int AutomationRows = 5;
        internal readonly GameGridInventory Grid;
        private readonly bool allowIntake;
        private GameItem? planning;
        internal bool Blocked { get; private set; }

        internal BraindanceMachineOutput(int rows = 2, bool allowIntake = false)
        {
            Grid = new GameGridInventory(2, rows);
            this.allowIntake = allowIntake;
            // Match the hydroponic output: reject player inserts; briefly admit only the machine workpiece during its own placement probe.
            // Native save restoration and SlotMarker.TryAcceptOnce use UncheckedAccept.
            // Keep NO_HOPPER_INVENTORY_TAG to disable the unconditional native
            // bypass for both hopper types, but explicitly permit intake in these grids.
            // It only controls grid-rule bypass, not actual linked hopper transfers.
            Grid.mayInventoryAddItemFunc = (item, _) => item.unitCount == 1 && GeneralHelper.IsItemOwned(item) &&
                (ReferenceEquals(item, planning) || (this.allowIntake && HopperHelper.IsIntake(item)));
            Grid.EnableTag(HopperHelper.NO_HOPPER_INVENTORY_TAG);
        }

        internal MachineryPanel Panel() =>
            MachineHelper.Panel(LocHelper.GetLocalizedMechanic("mech_dna_label_output"), Grid, "eject");

        internal void BindChanges(Action refresh)
        {
            Grid.onSlotAddItemEndFunc += (_, __, ___) => refresh();
            Grid.onSlotRemoveItemEndFunc += (_, __, ___) => refresh();
        }

        // Native placement searches can sort the grid. Run them on inventory changes,
        // never in a tooltip. The overnight cycle still checks the live grid before charging.
        internal void RefreshSpace(GameItem? workpiece) =>
            Blocked = workpiece != null && !HasSpace(workpiece);

        internal bool HasSpace(GameItem item) => FindForMachine(item) != null;

        private SlotMarker? FindForMachine(GameItem item)
        {
            // Scope admission to the exact object during native placement search only.
            var previous = planning;
            planning = item;
            try { return Find(item); }
            finally { planning = previous; }
        }

        private SlotMarker? Find(GameItem item)
        {
            var slot = Grid.TryFindOneValidInventorySlot(item);
            return slot != null && ReferenceEquals(slot.inventory, Grid) && slot.targetItem == null &&
                slot.numTransfer >= 1 ? slot : null;
        }

        internal bool TryEject(GameItem item, GameInventory input)
        {
            if (ReferenceEquals(item.parentInventory, Grid)) return true;
            if (!ReferenceEquals(item.parentInventory, input) || !GeneralHelper.IsItemOwned(item) ||
                GeneralHelper.IsItemLocked(item) || !item.MayRemove() || ExpansionMod.ReadTape(item)?.Role != TapeRole.Finished)
                return false;
            var slot = FindForMachine(item);
            if (slot == null) return false;
            // TryAcceptOnce expels before accepting. A failed destination must not
            // strand the already committed physical disc outside the saved graph.
            var originalShape = item.modifiedShape;
            try { slot.TryAcceptOnce(1); }
            finally
            {
                if (item.parentInventory == null && (!(input is GameSlotInventory single) || single.childItem == null))
                {
                    item.modifiedShape = originalShape;
                    input.UncheckedAccept(item);
                }
            }
            return ReferenceEquals(item.parentInventory, Grid);
        }

        internal bool HasCommitted(Func<Tape?, bool> committed) =>
            Grid.childItems.Exists(item => committed(ExpansionMod.ReadTape(item)));

        [ThreadStatic] private static UnityEngine.Sprite? placeholderBeingBound;

        internal static void SetPlaceholder(GameSlotInventory slot, string key)
        {
            // The stock slot builder only accepts atlas strings. Use the mod cache for
            // the duration of this one native call; its ordinary atlas lookup is unchanged.
            var sprite = CustomUIManager.Instance?.GetModSprite(ExpansionMod.Id, key, true);
            if (sprite == null) return;
            var previous = placeholderBeingBound;
            placeholderBeingBound = sprite;
            try { slot.SetBackgroundFadeSprite(ExpansionMod.Id, key, 0.5f, 0.5f); }
            finally { placeholderBeingBound = previous; }
        }

        [HarmonyPatch(typeof(RenderHandler), nameof(RenderHandler.LoadFromAtlas))]
        private static class NativeSlotSprite
        {
            private static bool Prefix(string __0, ref UnityEngine.Sprite __result)
            {
                var sprite = placeholderBeingBound;
                if (__0 != ExpansionMod.Id || sprite == null) return true;
                __result = sprite;
                return false;
            }
        }
    }
}
