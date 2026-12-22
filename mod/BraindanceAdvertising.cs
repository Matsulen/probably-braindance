using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BraindanceAdvertising
    {
        internal const string RepresentativeId = "braindance_expansion.betterfeel.ad_representative";
        private static readonly Func<StoreClient> RepresentativeFactory = CreateRepresentative;
        private static bool enabled;
        [ThreadStatic] private static SaleScope? currentSale;
        private static int NativeComplaintNoticePercent => Balance.Int("advertising.hidden.complaintNoteSharePercent", 50, 0, 100, "暗广投诉中用纸条通知而非本人回访的比例（%）。");
#if BRAINDANCE_QA
        private static ComplaintRoute fixtureRoute;
        internal static bool SetNextHiddenSaleQa(ComplaintRoute route)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18) return false;
            fixtureRoute = route;
            return true;
        }
#endif

        internal static void Enable()
        {
            enabled = true;
            ModHook.OnNewGameStarted += RegisterNew;
            ModHook.OnGameLoadedLate += Register;
#if BRAINDANCE_QA
            ModHook.OnGameLoadedInit += ClearQaRoute;
#endif
        }

        internal static void Disable()
        {
            enabled = false;
            currentSale = null;
#if BRAINDANCE_QA
            fixtureRoute = ComplaintRoute.None;
#endif
            ModHook.OnNewGameStarted -= RegisterNew;
            ModHook.OnGameLoadedLate -= Register;
#if BRAINDANCE_QA
            ModHook.OnGameLoadedInit -= ClearQaRoute;
#endif
            var table = StoreClientListDict.storeClientDict;
            if (table != null && table.TryGetValue(RepresentativeId, out var existing) &&
                ReferenceEquals(existing, RepresentativeFactory)) table.Remove(RepresentativeId);
        }

        private static void RegisterNew(string _) => Register();

#if BRAINDANCE_QA
        private static void ClearQaRoute() => fixtureRoute = ComplaintRoute.None;
#endif
        private static void Register() => CanRegister();
        private static bool CanRegister()
        {
            var table = StoreClientListDict.storeClientDict;
            if (!enabled || table == null) return false;
            if (table.TryGetValue(RepresentativeId, out var existing)) return ReferenceEquals(existing, RepresentativeFactory);
            table.Add(RepresentativeId, RepresentativeFactory);
            return true;
        }

        internal static bool QueueRepresentative(StoreClientManager manager)
        {
            if (!PlayerStore.HasInstance || manager == null || !CanRegister() ||
                PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == RepresentativeId ||
                manager.GetClientStack().Exists(c => c.identifier == RepresentativeId)) return false;
            manager.TryAddClient(RepresentativeFactory(), noDuplicate: true);
            return manager.GetClientStack().Exists(c => c.identifier == RepresentativeId);
        }

        private static StoreClient CreateRepresentative()
        {
            var name = ExpansionMod.L("ad_rep");
            var client = new StoreClient
            {
                identifier = RepresentativeId, displayName = name, spriteName = "maleScav3", dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            bool offered = false;
            client.mainDialogue = new Dialogue();
            client.mainDialogue.Append(name, ExpansionMod.L("ad_rep_intro")).SetEndAction(() =>
            {
                if (offered || !enabled || !PlayerStore.HasInstance ||
                    !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return;
                offered = true;
                foreach (var chip in EditorCommerceRules.AdvertisingChips)
                    EditorCommerce.Offer(PlayerStore.Instance, chip);
                client.OnIntroduced();
            });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private sealed class SaleScope
        {
            internal SaleScope? Previous { get; }
            internal GameItem Item { get; }
            internal bool Hidden { get; }
            internal bool Captured { get; set; }

            internal SaleScope(GameItem item, bool hidden, SaleScope? previous)
            { Item = item; Hidden = hidden; Previous = previous; }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
        private static class CashSalePatch
        {
            private static void Prefix(GameItem __0, out SaleScope? __state)
            {
                __state = null;
                if (!enabled || __0 == null || (__0.identifier != ExpansionMod.MasterId && __0.identifier != ExpansionMod.CarrierId)) return;
                var tape = ExpansionMod.ReadTape(__0);
                if (tape?.Role != TapeRole.Finished || !tape.Content.HasAdvertising || !GeneralHelper.IsItemOwned(__0)) return;
                __state = new SaleScope(__0, tape.Content.HasHiddenAdvertising, currentSale);
                currentSale = __state;
            }

            private static void Finalizer(SaleScope? __state)
            {
                if (__state != null && ReferenceEquals(currentSale, __state)) currentSale = __state.Previous;
            }
        }

        [HarmonyPatch(typeof(SoldItem), nameof(SoldItem.TrackItem), new[] { typeof(GameItem), typeof(StoreClient), typeof(int) })]
        private static class ActualSalePatch
        {
            private static void Postfix(GameItem __0, StoreClient __1, int __2)
            {
                var sale = currentSale;
                if (!enabled || sale == null || sale.Captured || !ReferenceEquals(sale.Item, __0) ||
                    __1 == null || __2 <= 0 || !PlayerStore.HasInstance || StoreStation.Instance == null) return;
                sale.Captured = true;
                var route = ComplaintRoute.None;
                if (sale.Hidden && !string.IsNullOrEmpty(__1.clientFaction))
                {
                    int chance = UnityEngine.Random.Range(0, 100);
                    if (TapeMarketRules.MayComplain(chance))
                        route = TapeMarketRules.ComplaintChoice(true, chance, UnityEngine.Random.Range(0, 100), NativeComplaintNoticePercent);
#if BRAINDANCE_QA
                    if (PlayerStore.Instance.saveSlotId == 18 && fixtureRoute != ComplaintRoute.None)
                    { route = fixtureRoute; fixtureRoute = ComplaintRoute.None; }
#endif
                }
                AdvertisingLedger.RecordCounterSale(__2, __1.clientFaction, route, RentalCheckout.ComplaintIdFor(__0));
            }
        }
    }
}
