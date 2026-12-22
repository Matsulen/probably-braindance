using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Native DNA-style grid. No item is spawned here: the machine moves its
    // original workpiece into output, so IDs, ownership and saved features survive.
    internal sealed class BraindanceMachineOutput
    {
        internal readonly GameGridInventory Grid;
        private GameItem? planning;
        internal bool Blocked { get; private set; }

        internal BraindanceMachineOutput(int rows = 2)
        {
            Grid = new GameGridInventory(2, rows);
            // Match DNA editor: an owned finished disk is legal here, including on save restore.
            // An unfinished disk is accepted only during a capacity probe, never during transfer.
            Grid.mayInventoryAddItemFunc = (item, _) => item.unitCount == 1 &&
                GeneralHelper.IsItemOwned(item) &&
                (ReferenceEquals(item, planning) || ExpansionMod.ReadTape(item)?.Role == TapeRole.Finished);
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

        internal bool HasSpace(GameItem item)
        {
            // Native slot search checks MaxNumRemove, so a capacity probe does not
            // need to lift the job's removal lock or overwrite another mod's rule.
            var previous = planning;
            planning = item;
            try { return Find(item) != null; }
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
            var slot = Find(item);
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
