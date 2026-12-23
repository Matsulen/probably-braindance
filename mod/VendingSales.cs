using System;
using System.Collections.Generic;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Vending credits the machine at night. Collecting that cash later is not a second sale.
    internal static class VendingSales
    {
        [ThreadStatic] private static Night? active;
        private static bool enabled;
        private static ModLog? log;

        internal static void Enable(ModLog? logger) { enabled = true; log = logger; }
        internal static void Disable() { enabled = false; active = null; log = null; }

        private static bool NeedsCounter(GameItem? item)
        {
            if (item == null || (item.identifier != ExpansionMod.MasterId && item.identifier != ExpansionMod.CarrierId))
                return false;
            var tape = ExpansionMod.ReadTape(item);
            return tape?.Role == TapeRole.Finished &&
                RentalRules.CanStartLease(tape.Content.IsRental, tape.Content.RentalThirdParty);
        }

        // Keep the original admission rule. A previously stocked rental can be taken out
        // of an old save, but can't be inserted again until its rental chip is removed.
        [HarmonyPatch(typeof(VendingMachineHelper), nameof(VendingMachineHelper.VendingMachine))]
        private static class Stock
        {
            private static void Postfix(GameItem __result)
            {
                if (__result == null) return;
                BindStock(VendingMachineHelper.GetVendingInventory(__result));
            }
        }

        private static void BindStock(GameInventory? grid)
        {
            if (grid == null) return;
            // GameGridInventory combines all registered predicates with OR, not just
            // the last return value. Capture the invocation list once at construction.
            var rules = grid.mayInventoryAddItemFunc?.GetInvocationList();
            grid.mayInventoryAddItemFunc = (item, inventory) =>
            {
                bool allowed = rules == null;
                if (rules != null)
                    foreach (Func<GameItem, GameInventory, bool> rule in rules)
                        allowed |= rule(item, inventory);
                return allowed && (!enabled || ReferenceEquals(item.parentInventory, inventory) || !NeedsCounter(item));
            };
        }

        // Filter before native duplicate weighting, without removing anything from the grid.
        [HarmonyPatch(typeof(VendingMachineHelper), nameof(VendingMachineHelper.CheckEligibleItem))]
        private static class Candidates
        {
            private static void Prefix(ref List<GameItem> __1)
            {
                if (!enabled || __1 == null) return;
                int first = __1.FindIndex(NeedsCounter);
                if (first < 0) return;
                var allowed = __1.GetRange(0, first);
                for (int i = first + 1; i < __1.Count; ++i)
                    if (!NeedsCounter(__1[i])) allowed.Add(__1[i]);
                __1 = allowed;
            }
        }

        private sealed class Night
        {
            internal readonly GameItem Machine;
            internal readonly GameInventory Stock;
            internal readonly PlayerStore Store;
            internal Tape? Pending;
            internal int Before, Amount;
            internal Night(GameItem machine, GameInventory stock, PlayerStore store)
            {
                Machine = machine;
                Stock = stock;
                Store = store;
            }
        }

        [HarmonyPatch(typeof(VendingMachineHelper), nameof(VendingMachineHelper.HandleNight))]
        private static class Settlement
        {
            private static void Prefix(GameItem __0, GameInventory __1, out Night? __state)
            {
                __state = active;
                active = enabled && PlayerStore.HasInstance && __0 != null && __1 != null
                    ? new Night(__0, __1, PlayerStore.Instance) : null;
            }

            private static void Finalizer(Night? __state) => active = __state;
        }

        // The native call passes the actual price including the machine bonus, before
        // Destroy clears the physical item. No money or inventory changes here.
        [HarmonyPatch(typeof(VendingMachineHelper), nameof(VendingMachineHelper.TrackMislabelledSale))]
        private static class Price
        {
            private static void Prefix(GameItem __0, int __1)
            {
                var night = active;
                if (night == null) return;
                night.Pending = null;
                if (__1 <= 0 || __0 == null || !ReferenceEquals(__0.parentInventory, night.Stock) ||
                    (__0.identifier != ExpansionMod.MasterId && __0.identifier != ExpansionMod.CarrierId) ||
                    !GeneralHelper.IsItemOwned(__0)) return;
                var tape = ExpansionMod.ReadTape(__0);
                if (tape?.Role != TapeRole.Finished) return;
                night.Before = night.Machine.ReadTagInt(VendingMachineHelper.VENDING_CASH);
                night.Amount = __1;
                night.Pending = tape;
            }
        }

        // HandleNight calls OnVendingSale immediately after writing VENDING_CASH.
        // A failed transfer, a nested machine, or a repeated notification cannot pay twice.
        [HarmonyPatch(typeof(RunStats), nameof(RunStats.OnVendingSale))]
        private static class Credited
        {
            private static void Prefix(int __0)
            {
                var night = active;
                var tape = night?.Pending;
                if (night == null || tape == null || night.Amount != __0 ||
                    !PlayerStore.HasInstance || !ReferenceEquals(night.Store, PlayerStore.Instance) ||
                    !TapeMarketRules.CreditAcknowledged(night.Before,
                        night.Machine.ReadTagInt(VendingMachineHelper.VENDING_CASH), __0)) return;
                night.Pending = null;
                try
                {
                    if (StoreStation.Instance != null && BetterFeelBatchTracking.TryRead(out var batch))
                        BetterFeelBatchTracking.Change(batch, batch.RecordCashSale(tape.Instance, StoreStation.GetDayCounter(), __0));
                    ShellUnlocks.Vended(tape,__0);
                    // There is no named customer or faction for an automated sale.
                    if (tape.Content.HasAdvertising)
                        AdvertisingLedger.RecordSale(__0, "", ComplaintRoute.None);
                }
                catch (Exception error)
                {
                    log?.Warning("Could not record a vending sale after native payment: " + error.GetType().Name);
                }
            }
        }
    }
}
