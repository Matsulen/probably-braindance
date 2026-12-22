using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    // Only reuse a canonical array we wrote during this SellMultiple. Native ModHelper
    // stores the exact string reference, so an external replacement forces full validation.
    [HarmonyPatch(typeof(NegociationUIManager), "SellMultiple")]
    internal sealed class SaleBatch
    {
        [ThreadStatic] private static SaleBatch? active;
        private readonly SaleBatch? prior;
        private readonly PlayerStore store;
        private readonly StoreClientInstance? visit;
        private readonly StoreClient? customer;
        private readonly string run;
        private readonly int day;
        private string? rentals, ads;
        private HashSet<Guid>? reserved;
        private bool retained;

        private SaleBatch(PlayerStore owner)
        {
            prior = active;
            store = owner;
            run = owner.runID;
            visit = owner.currentClientInstance;
            customer = visit?.GetClientBlueprint();
            day = StoreStation.GetDayCounter();
        }

        private static void Prefix(List<GameItem> __0, out SaleBatch? __state)
        {
            __state = null;
            if (__0 == null || __0.Count == 0 || !PlayerStore.HasInstance) return;
            foreach (var item in __0)
                if (item?.identifier == ExpansionMod.MasterId || item?.identifier == ExpansionMod.CarrierId)
                {
                    active = __state = new SaleBatch(PlayerStore.Instance);
                    return;
                }
        }

        private static void Finalizer(SaleBatch? __state)
        {
            if (__state == null || !ReferenceEquals(active, __state)) return;
            active = __state.prior;
            if (__state.retained)
                StoreUIManager.Instance?.Notify(ExpansionMod.L("buyer_unpaid_tape_retained"));
        }

        // Native over-budget confirmation keeps iterating after the last credit is
        // spent. Only keep discs whose transfer requires a paid sale. Positive partial
        // payments, other items, and the native order of sales are unchanged.
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem))]
        private static class PaidDisc
        {
            private static void Postfix(PlayerStore __instance, GameItem __0, ref bool __result)
            {
                if (!__result || active == null || __0 == null ||
                    (__0.identifier != ExpansionMod.MasterId && __0.identifier != ExpansionMod.CarrierId) ||
                    !ReferenceEquals(__instance, active.store) || StoreStation.Instance == null) return;
                var batch = Current(StoreStation.GetDayCounter());
                var buyer = batch?.customer;
                if (batch == null || buyer == null || !GeneralHelper.IsItemOwned(__0) ||
                    ((!buyer.useClientBudget || buyer.GetBudget() > 0) && __0.GetNegociatedValue() > 0)) return;
                var tape = ExpansionMod.ReadTape(__0);
                if (tape?.Role != TapeRole.Finished) return;
                if (!RentalRules.CanStartLease(tape.Content.IsRental, tape.Content.RentalThirdParty) &&
                    !(BetterFeelBatchTracking.TryRead(out var first) && Array.IndexOf(first.Tapes, tape.Instance) >= 0 &&
                      Array.IndexOf(first.Sold, tape.Instance) < 0)) return;
                __result = false;
                batch.retained = true;
            }
        }

        internal static void Reset() => active = null;

        internal static SaleBatch? Current(int today)
        {
            var batch = active;
            if (batch != null && (batch.day != today || !PlayerStore.HasInstance ||
                !ReferenceEquals(batch.store, PlayerStore.Instance) || batch.store.runID != batch.run ||
                !ReferenceEquals(batch.visit, batch.store.currentClientInstance) ||
                !ReferenceEquals(batch.customer, batch.visit?.GetClientBlueprint()))) Reset();
            return active;
        }

        internal void RememberRentals(string text, HashSet<Guid> ids)
        {
            rentals = text;
            reserved = ids;
        }

        internal void RememberAds(string text) => ads = text;

        // Re-sales of an existing reservation must take the normal path (including
        // the Placed/Collected transition). No deferred writes, even on exceptions.
        internal bool CanAppendRental(string key, Guid id) =>
            reserved != null && !reserved.Contains(id) && Matches(key, rentals);

        internal bool AppendRental(string key, Guid id, object row)
        {
            if (!CanAppendRental(key, id)) return false;
            rentals = Append(key, rentals!, row);
            reserved!.Add(id);
            return true;
        }

        internal bool AppendAd(string key, object row)
        {
            if (!Matches(key, ads)) return false;
            ads = Append(key, ads!, row);
            return true;
        }

        private bool Matches(string key, string? text) =>
            ReferenceEquals(active, this) && text != null && text.Length > 2 &&
            text[0] == '[' && text[text.Length - 1] == ']' &&
            ReferenceEquals(ModHelper.GetModData(ExpansionMod.Id, key, ""), text);

        private static string Append(string key, string previous, object row)
        {
            var updated = string.Concat(previous.Substring(0, previous.Length - 1), ",", JsonConvert.SerializeObject(row), "]");
            ModHelper.SetModData(ExpansionMod.Id, key, updated);
            return updated;
        }
    }
}
