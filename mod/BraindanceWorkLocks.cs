using System;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    internal sealed class BraindanceWorkLocks
    {
        private const string JobLock = "braindance_expansion.input_lock";
        private const string NativeLock = "LOCKED_TAG";
        private const string NativeModuleLock = "LOCKED_WORKING_TAG";
        private readonly GameItem machine;
        private readonly GameSlotInventory firstInput;
        private readonly GameInventory workInput;
        private sealed class RemovalRule
        {
            internal readonly Func<GameItem, GameInventory, bool>? Previous;
            internal readonly Func<GameItem, GameInventory, bool> Blocker;

            internal RemovalRule(Func<GameItem, GameInventory, bool>? previous, Func<GameItem, GameInventory, bool> blocker)
            {
                Previous = ReferenceEquals(previous, blocker) ? null : previous;
                Blocker = blocker;
            }
        }

        private static readonly ConditionalWeakTable<GameItem, RemovalRule> Rules =
            new ConditionalWeakTable<GameItem, RemovalRule>();

        internal BraindanceWorkLocks(GameItem machine, GameSlotInventory first, GameInventory second)
        {
            this.machine = machine;
            firstInput = first;
            workInput = second;
        }

        // SaveManager restores child nodes with UncheckedAccept. An old, unpaid
        // input must remain removable without changing its ownership or contents.
        internal bool HasUnpaidInput()
        {
            if (firstInput.childItem is GameItem first && !GeneralHelper.IsItemOwned(first)) return true;
            if (workInput is GameSlotInventory slot)
                return slot.childItem is GameItem second && !GeneralHelper.IsItemOwned(second);
            foreach (var item in workInput.childItems)
                if (!GeneralHelper.IsItemOwned(item)) return true;
            return false;
        }

        internal bool StillOwns(GameItem? first, GameItem? second) =>
            first?.unitCount == 1 && second?.unitCount == 1 && ReferenceEquals(firstInput.childItem, first) &&
            (workInput is GameSlotInventory slot ? ReferenceEquals(slot.childItem, second) :
                ReferenceEquals(second.parentInventory, workInput) && workInput.childItems.Contains(second)) &&
            GeneralHelper.IsItemOwned(machine) &&
            GeneralHelper.IsItemOwned(first) && GeneralHelper.IsItemOwned(second);

        internal void SetActive(bool active) => SetLocks(active, null);
        internal void SetEditorInputs(bool active, bool useFirstChip) => SetLocks(active, null, useFirstChip);

        // The source and the selected blank belong to the live job. The player
        // can still remove or replace reserve blanks and the outlet during processing.
        internal void SetCarrier(GameItem? selected) => SetLocks(selected != null, selected);

        private void SetLocks(bool active, GameItem? selected, bool useFirst = true)
        {
            if (active && HasUnpaidInput()) active = false;
            if (active != machine.IsTag(NativeModuleLock))
            {
                if (active) MachineHelper.LockModuleInv(machine);
                else MachineHelper.UnlockModuleInv(machine);
            }
            if (firstInput.childItem is GameItem first)
            {
                if (active && useFirst) Lock(first);
                else Release(first);
            }
            if (workInput is GameSlotInventory slot)
            {
                if (slot.childItem is GameItem second)
                {
                    if (active) Lock(second);
                    else Release(second);
                }
                return;
            }
            foreach (var item in workInput.childItems)
            {
                if (active && ReferenceEquals(item, selected)) Lock(item);
                else Release(item);
            }
        }

        internal static void Lock(GameItem item)
        {
            if (item.IsTag(NativeLock))
            {
                if (item.IsTag(JobLock) && !Rules.TryGetValue(item, out _))
                {
                    // The save restores tags before binding the slot. Capture the factory
                    // rule before PlayerStore reinstalls the same native removal blocker.
                    var before = item.mayInventoryRemoveItemFunc;
                    GeneralHelper.LoadLockItem(item);
                    Rules.Add(item, new RemovalRule(before, item.mayInventoryRemoveItemFunc));
                }
                return;
            }
            var previous = item.mayInventoryRemoveItemFunc;
            item.EnableTag(JobLock, skipValidate: true);
            GeneralHelper.LockItem(item);
            // A surviving job may have lost its lock tags. During decode, match
            // the blocker PlayerStore will install after UncheckedAccept.
            if (SaveManager.IsDecoding) GeneralHelper.LoadLockItem(item);
            Rules.Remove(item);
            Rules.Add(item, new RemovalRule(previous, item.mayInventoryRemoveItemFunc));
        }

        internal static void Release(GameItem item)
        {
            if (!item.IsTag(JobLock)) return;
            // UnlockItem unconditionally installs a new allow-all delegate. Only
            // undo the blocker we installed, leaving a later replacement intact.
            if (Rules.TryGetValue(item, out var saved))
            {
                Rules.Remove(item);
                if (ReferenceEquals(item.mayInventoryRemoveItemFunc, saved.Blocker))
                    item.mayInventoryRemoveItemFunc = saved.Previous;
            }
            item.DisableTag(JobLock, skipValidate: true);
            item.DisableTag(NativeLock);
        }
    }
}
