using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Uses a native lower-level filler slot; never queues an extra visitor or sets a sign ID.
    internal static class NaturalBraindanceSupply
    {
        internal const string SellerId = "braindance_expansion.lower_level_tape_seller";
        private static readonly Func<StoreClient> Factory = Create;
        private sealed class AddOnMarker { }
        private static ConditionalWeakTable<StoreClient, AddOnMarker> addOns = new ConditionalWeakTable<StoreClient, AddOnMarker>();
        private static bool enabled;

        internal static void Enable()
        {
            enabled = true;
            ModHook.OnGameLoadedInit += ResetAddOns;
            ModHook.OnGameLoadedLate += Register;
            ModHook.OnNewGameStarted += RegisterNew;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGameLoadedInit -= ResetAddOns;
            ResetAddOns();
            ModHook.OnGameLoadedLate -= Register;
            ModHook.OnNewGameStarted -= RegisterNew;
            StoreClientList.generalPool?.entries.RemoveAll(e => ReferenceEquals(e.create, Factory));
            var directory = StoreClientListDict.storeClientDict;
            if (directory != null && directory.TryGetValue(SellerId, out var existing) &&
                ReferenceEquals(existing, Factory)) directory.Remove(SellerId);
        }

        private static void RegisterNew(string _) => Register();
        private static void Register()
        {
            if (!enabled) return;
            var pool = StoreClientList.generalPool;
            var directory = StoreClientListDict.storeClientDict;
            if (directory == null || pool == null) return;
            if (directory.TryGetValue(SellerId, out var existing) && !ReferenceEquals(existing, Factory)) return;
            var entry = pool.entries.Find(e => ReferenceEquals(e.create, Factory));
            var weights = Weights();
            if (entry != null && entry.tierWeights[0] == weights.Low && entry.tierWeights[1] == weights.Mid &&
                entry.tierWeights[2] == weights.High) return;
            if (entry != null) pool.entries.Remove(entry);
            if (weights.Low == 0 && weights.Mid == 0 && weights.High == 0)
            {
                if (ReferenceEquals(existing, Factory)) directory.Remove(SellerId);
                return;
            }
            directory[SellerId] = Factory;
            pool.Add(Factory, weights.Low, weights.Mid, weights.High);
        }

        internal static (int Low, int Mid, int High) Weights() =>
            (Balance.Int("supply.natural_seller_low_weight", 80, 0, 1000, "低吸引力档的自然超梦卖家抽取权重。"),
             Balance.Int("supply.natural_seller_mid_weight", 100, 0, 1000, "中吸引力档的自然超梦卖家抽取权重。"),
             Balance.Int("supply.natural_seller_high_weight", 120, 0, 1000, "高吸引力档的自然超梦卖家抽取权重。"));

        internal static int OfferChance(bool stolen) => stolen
            ? Balance.Int("supply.natural_thief_tape_chance", 15, 0, 100, "每次原版小偷到访出售一张普通超梦的概率（%）。")
            : Balance.Int("supply.natural_scav_tape_chance", 30, 0, 100, "每次原版普通拾荒者到访出售一张普通超梦的概率（%）。");

        private static bool IsSeller(StoreClient? client) => client != null && client.identifier == SellerId &&
            client.sourceModId == ExpansionMod.Id;

        // Native tracking writes by identifier even when cooldown is zero. This filler uses
        // only the live queue for de-duplication and needs no persisted tracker entry.
        [HarmonyPatch(typeof(StoreClientManager), "TrackClient")]
        private static class SkipSavedCooldown
        {
            private static bool Prefix(StoreClient __0) => !IsSeller(__0);
        }

        [HarmonyPatch(typeof(StoreClientManager), "TrackClientVisit")]
        private static class SkipSavedVisitCount
        {
            private static bool Prefix(StoreClient __0) => !IsSeller(__0);
        }

        [HarmonyPatch(typeof(StoreClientManager), "IsClientValid")]
        private static class UniqueFiller
        {
            private static void Postfix(StoreClient __0, ref bool __result)
            {
                if (!__result || !IsSeller(__0) || !PlayerStore.HasInstance) return;
                var store = PlayerStore.Instance;
                if (IsSeller(store.currentClientInstance?.GetClientBlueprint()) ||
                    store.storeClientManager?.GetClientStack()?.Exists(IsSeller) == true) __result = false;
            }
        }

        private static void ResetAddOns() =>
            addOns = new ConditionalWeakTable<StoreClient, AddOnMarker>();

        private static void OfferAddOn(StoreClient? visitor, string expected, bool stolen)
        {
            if (!enabled || visitor == null || visitor.identifier != expected ||
                visitor.clientIntent != StoreClient.ClientIntent.SELL || !PlayerStore.HasInstance) return;
            var store = PlayerStore.Instance;
            if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), visitor)) return;
            if (TryAddOn(visitor, stolen, Roll, claimed =>
                Place(store, new HashSet<string>(StringComparer.Ordinal), discounted: false, stolen: claimed)))
                NegociationUIManager.Instance?.RefreshUI();
        }

        internal static bool TryAddOn(StoreClient visitor, bool stolen, Func<int, int> roll, Func<bool, bool> place)
        {
            if (addOns.TryGetValue(visitor, out _)) return false;
            addOns.Add(visitor, new AddOnMarker());
            return roll(100) < OfferChance(stolen) && place(stolen);
        }

        // Keep the original player/rental patches and their ordering unchanged. The
        // lower-priority supplemental tape cannot push earlier stock off the counter.
        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.AddScavGeneralStock))]
        [HarmonyPriority(Priority.Last)]
        private static class ScavengerStock
        {
            private static void Postfix()
            {
                if (enabled && PlayerStore.HasInstance)
                    OfferAddOn(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), "scavGeneral", false);
            }
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateThief), new Type[0])]
        [HarmonyPriority(Priority.Last)]
        private static class ThiefStock
        {
            private static void Postfix(StoreClient __result)
            {
                if (enabled && __result?.identifier == "thief" && __result.mainDialogue?.nextDialogue is Dialogue stock)
                    stock.endAction += () => OfferAddOn(__result, "thief", true);
            }
        }

        private static int Roll(int max) => UnityEngine.Random.Range(0, max);

        private static StoreClient Create()
        {
            var client = new StoreClient
            {
                identifier = SellerId,
                displayName = LocHelper.GetLocalizedClientName("name_lower_level_citizen"),
                spriteName = SpriteDict.GetRandomLowerLevelSpriteName(),
                dismissable = true,
                clientIntent = StoreClient.ClientIntent.SELL
            };
            StoreClientFactionSetup.InitLowerLevelCitizen(client);
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            bool offered = false;
            client.mainDialogue = DialoguePages.Line(client.displayName, ExpansionMod.L("natural_tape_seller_offer"), () =>
            {
                if (offered || !enabled || !PlayerStore.HasInstance) return;
                var store = PlayerStore.Instance;
                if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return;
                offered = true;
                var used = new HashSet<string>(StringComparer.Ordinal);
                int listed = 0;
                if (Place(store, used, discounted: true, stolen: false)) listed++;
                if (listed == 1 && Place(store, used, discounted: true, stolen: false)) listed++;
                if (listed == 2) client.SetWholesale(BuybackRules.WholesaleDiscount);
                client.OnIntroduced();
            });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        internal static Tape? Sample(IReadOnlyList<PrimaryDefinition> themes, ISet<string> used, Guid instance,
            int complexity, int min, int max, Func<int, int> roll)
        {
            if (max < min) return null;
            var options = new List<PrimaryDefinition>(themes.Count);
            foreach (var theme in themes)
                if (theme.LegalOrdinary && theme.Valid() && !used.Contains(theme.Id)) options.Add(theme);
            for (int i = 0; options.Count > 0 && i < 128; i++)
            {
                var theme = options[roll(options.Count)];
                var traits = SupplyBalance.RollTraits(FinishedSupplier.BuybackSign, roll);
                var tape = theme.CreateLegalFinished(instance, Guid.NewGuid(), complexity,
                    theme.SampleBase(roll(theme.SamplingCount)), traits);
                if (BuybackRules.IsOrdinaryFinished(tape) && tape != null && !tape.Content.IsRental)
                {
                    int value = TapeMarketRules.Baseline(tape);
                    if (value >= min && value <= max && tape.Content.ExtraContent.Count > 0) return tape;
                }
            }
            return null;
        }

        internal static bool Place(PlayerStore store, ISet<string> used, bool discounted, bool stolen)
        {
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            if (item == null) return false;
            bool submitted = false;
            try
            {
                var raw = ExpansionMod.ReadTape(item);
                if (raw?.Role != TapeRole.Raw) return false;
                int minimum = Balance.Int("supply.natural_tape_min_value", 100, 0, 1000000, "自然卖家普通超梦的折扣前最低价值（信用点）。");
                int maximum = Balance.Int("supply.natural_tape_max_value", 350, 0, 1000000, "自然卖家普通超梦的折扣前最高价值（信用点）。");
                var tape = Sample(ConfirmedThemeCatalog.Ordinary(), used, raw.Instance, raw.Complexity, minimum, maximum, Roll);
                if (tape == null) return false;
                ExpansionMod.WriteTape(item, tape);
                if (ContrabandHelper.IsContraband(item)) return false;
                int discount = discounted ? Balance.Int("supply.natural_seller_discount_percent", 10, 0, 25, "自然卖家单件报价折扣（%）；整批使用原版批发。") : 0;
                if (discount > 0)
                {
                    const string featureId = "braindance_expansion.natural_seller_discount";
                    int delta = -discount;
                    var label = LocHelper.GetLocalizedMechanic("item_feature_supplier_discount");
                    var feature = new ItemFeature(ItemFeature.FeatureType.TemporaryBuying)
                        { identifier = featureId, category = featureId, isFeatureMatch = true, isExposable = false };
                    item.AddItemFeature(feature.SetValueStage(ItemFeature.ValueStage.Final)
                        .SetPublicDisplay(label).SetActualDisplay(label)
                        .SetPreExposedValueMod(delta, true).SetExposedValueMod(delta));
                }
                submitted = true;
                if (!store.TryAddDirectSellingItemToTable(item, isOwend: false, isStolen: stolen)) return false;
                used.Add(tape.Content.PrimaryTheme);
                return true;
            }
            finally
            {
                // Native placement owns disposal after a submitted offer fails.
                if (!submitted && item.parentInventory == null) item.Destroy();
            }
        }
    }
}
