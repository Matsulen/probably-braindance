using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class RentalSupply
    {
        private sealed class Offered { }
        private static ConditionalWeakTable<StoreClient, Offered> offers = new ConditionalWeakTable<StoreClient, Offered>();
        internal static void Enable() => ModHook.OnGameLoadedInit += Reset;
        internal static void Disable() { ModHook.OnGameLoadedInit -= Reset; Reset(); }
        private static void Reset() => offers = new ConditionalWeakTable<StoreClient, Offered>();

        private static void Offer(StoreClient? visitor, string id, bool stolen)
        {
            if (!PlayerStore.HasInstance || visitor == null || visitor.identifier != id ||
                visitor.clientIntent != StoreClient.ClientIntent.SELL || offers.TryGetValue(visitor, out _)) return;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), visitor)) return;
            offers.Add(visitor, new Offered());
            if (!CashOnlyEditorService.EditorUnlocked || UnityEngine.Random.Range(0,100) >= RentalSupplyClaim.OfferChance) return;
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            var raw = ExpansionMod.ReadTape(item);
            if (item == null || raw == null) return;
            var finished = ConfirmedThemeCatalog.FreshSupply(raw, false, StoreStation.GetDayCounter());
            if (finished == null) return;
            var claim = RentalSupplyClaim.Select(UnityEngine.Random.Range(0,100), UnityEngine.Random.Range(0,100));
            var physical = claim.Prepare(finished, Guid.NewGuid());
            if (physical == null) return;
            ExpansionMod.WriteTape(item, physical);
            // Do not let table insertion snapshot the true-price item before the native label is set.
            if (!RentalNativeLabel.ApplySellerClaim(item, claim.ClaimedRental) && claim.IsMismatch) return;
            if (store.TryAddDirectSellingItemToTable(item, isOwend:false, isStolen:stolen))
                NegociationUIManager.Instance?.RefreshUI();
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.AddScavGeneralStock))]
        private static class Scavenger
        {
            private static void Postfix()
            {
                if (PlayerStore.HasInstance) Offer(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), "scavGeneral", false);
            }
        }

        private static void Attach(StoreClient? client, string id)
        {
            if (client?.identifier == id && client.mainDialogue?.nextDialogue is Dialogue stock)
                stock.endAction += () => Offer(client, id, true);
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateThief), new Type[0])]
        private static class Thief
        {
            private static void Postfix(StoreClient __result) => Attach(__result, "thief");
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreatePettyThief))]
        private static class Pickpocket
        {
            private static void Postfix(StoreClient __result) => Attach(__result, "pettyThief");
        }
    }
}
