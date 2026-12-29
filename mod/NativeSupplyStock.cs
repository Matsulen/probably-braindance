using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class NativeSupplyStock
    {
        private sealed class Marker { }
        private static ConditionalWeakTable<StoreClient,Marker> offered = new ConditionalWeakTable<StoreClient,Marker>();
        private static bool enabled;
        private static ModLog? log;

        internal static void Enable(ModLog? logger)
        {
            enabled = true;
            log = logger;
            NaturalBraindanceSupply.Enable();
            ModHook.OnGameLoadedInit += Reset;
        }

        internal static void Disable()
        {
            enabled = false;
            log = null;
            NaturalBraindanceSupply.Disable();
            ModHook.OnGameLoadedInit -= Reset;
            Reset();
        }

        private static void Reset() => offered = new ConditionalWeakTable<StoreClient,Marker>();
        private static int Roll(int limit) => UnityEngine.Random.Range(0, limit);
        private static StoreClient? Current(PlayerStore store) => store.currentClientInstance?.GetClientBlueprint();

        private static bool Add(PlayerStore store, string? id, bool stolen = false)
        {
            if (id == null) return false;
            var item = ModHelper.SpawnItem(id);
            return item != null && store.TryAddDirectSellingItemToTable(item, isOwend: false, isStolen: stolen);
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.PlaceInventorInventory), new[] { typeof(bool) })]
        private static class JacksonOrdinaryStock
        {
            private static void Postfix(bool __0)
            {
                if (!enabled || !PlayerStore.HasInstance) return;
                var store = PlayerStore.Instance;
                if (__0)
                {
                    // In-store opponent is already bound; one offer callback per live Jackson.
                    // At the night stall the native controller binds the visitor after stocking.
                    var client = Current(store);
                    if (client?.identifier != "inventor" || offered.TryGetValue(client, out _)) return;
                    offered.Add(client, new Marker());
                }

                bool unlocked = CashOnlyEditorService.EditorUnlocked;
                if (unlocked)
                {
                    int blankExtra = Balance.Int("supply.jackson_blank_extra_chance", 50, 0, 100, "杰克逊博士每次额外上架一张空白盘的概率（独立判定两次，%）");
                    int count = SupplyBalance.BlankStock(Roll(100) < blankExtra, Roll(100) < blankExtra,
                        NetworkUpgrade.IsJackson1Unlocked(), NetworkUpgrade.IsJackson2Unlocked());
                    int listed = 0;
                    for (int i = 0; i < count; i++)
                        if (Add(store, ExpansionMod.CarrierId)) listed++;
                    if (listed < count) log?.Log($"Jackson braindance blank capacity: {listed}/{count}.");
                }

                // Match chemistry_guide_adv only in ordinary stock. The late chip hook also fires for special stock.
                bool offerHandbook = false;
                if (unlocked || CashOnlyEditorService.ApprenticeUnlocked || ModHelper.IsStartingScenario(BraindanceSpecialization.Id))
                {
                    var shop = EmporiumEntry.Instance;
                    if (shop != null)
                    {
                        // Share one post-stocking snapshot. A specialty start alone only enables the handbook.
                        bool needAppraiser = unlocked, needCase = unlocked;
                        offerHandbook = true;
                        foreach (var item in shop.GetAllOwnedItems(false, true))
                        {
                            switch (item?.identifier)
                            {
                                case RentalAppraiser.Id: needAppraiser = false; break;
                                case BraindanceStorage.Id: needCase = false; break;
                                case EditorServiceRules.HandbookId: offerHandbook = false; break;
                            }
                            if (!needAppraiser && !needCase && !offerHandbook) break;
                        }
                        if (needAppraiser) Add(store, RentalAppraiser.Id);
                        if (needCase) Add(store, BraindanceStorage.Id);
                    }
                }
                Add(store, SupplyBalance.PlayerFor(StockChannel.Jackson, Roll));
                if (unlocked) EditorCommerce.OfferComputeModules(store, retired: false);
                if (offerHandbook && EditorHandbook.MissingFrom(HiddenStashHelper.GetParkedItems()))
                    EditorHandbook.Offer(store, log);
            }
        }

        private static void OfferPlayer(StoreClient? client, string expected, StockChannel channel, bool stolen)
        {
            if (!enabled || !PlayerStore.HasInstance || client == null || client.identifier != expected ||
                client.clientIntent != StoreClient.ClientIntent.SELL || offered.TryGetValue(client, out _)) return;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(Current(store), client)) return;
            offered.Add(client, new Marker()); // A failed roll or full table never gets a second chance within one visit.
            if (Add(store, SupplyBalance.PlayerFor(channel, Roll), stolen))
                NegociationUIManager.Instance?.RefreshUI();
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.AddScavGeneralStock))]
        private static class ScavengerStock
        {
            private static void Postfix()
            {
                if (!enabled || !PlayerStore.HasInstance) return;
                OfferPlayer(Current(PlayerStore.Instance), "scavGeneral", StockChannel.Scavenger, stolen: false);
            }
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateThief), new Type[0])]
        private static class ThiefStock
        {
            private static void Postfix(StoreClient __result)
            {
                if (!enabled || __result?.identifier != "thief" ||
                    !(__result.mainDialogue?.nextDialogue is Dialogue stock)) return;
                stock.endAction += () => OfferPlayer(__result, "thief", StockChannel.Thief, stolen: true);
            }
        }
    }
}
