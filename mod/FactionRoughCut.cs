#if BRAINDANCE_ACTORS
using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class FactionRoughCut
    {
        internal const string BlackId = "braindance_expansion.rough_cut_black";
        internal const string UpperId = "braindance_expansion.rough_cut_upper";
        private const string DecisionDay = "faction_rough_cut_roll_day";
        private const string DecisionKey = "faction_rough_cut_roll";
        private const string QuoteSeed = "faction_rough_cut_quote_seed";
        private const string BlackVisit = "faction_rough_cut_black_last";
        private const string UpperVisit = "faction_rough_cut_upper_last";
        private static readonly Func<StoreClient> BlackFactory = () => Create(false);
        private static readonly Func<StoreClient> UpperFactory = () => Create(true);
        private static bool enabled;

        internal static void Enable()
        {
            if (enabled) return;
            enabled = true;
            ModHook.OnGenerateCustomerVeryLate += QueueFallback;
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            ModHook.OnGenerateCustomerVeryLate -= QueueFallback;
            var directory = StoreClientListDict.storeClientDict;
            if (directory?.TryGetValue(BlackId, out var b) == true && ReferenceEquals(b, BlackFactory)) directory.Remove(BlackId);
            if (directory?.TryGetValue(UpperId, out var u) == true && ReferenceEquals(u, UpperFactory)) directory.Remove(UpperId);
        }

        private static bool Register(string id, Func<StoreClient> factory)
        {
            var directory = StoreClientListDict.storeClientDict;
            if (directory == null) return false;
            if (directory.TryGetValue(id, out var found)) return ReferenceEquals(found, factory);
            directory.Add(id, factory);
            return true;
        }

        private static bool HasContext() => enabled && PlayerStore.HasInstance &&
            BuybackSign.HasDisplayedSign() && CustomerRoughCut.HasCutter();

        private static bool IsFactionClient(StoreClient? c) => c != null &&
            c.sourceModId == ExpansionMod.Id && (c.identifier == BlackId || c.identifier == UpperId);

        private static bool Present(StoreClientManager manager) =>
            IsFactionClient(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()) ||
            manager.GetClientStack()?.Exists(IsFactionClient) == true;

        private static int Last(string key) => ModHelper.GetModDataInt(ExpansionMod.Id, key, 0);
        private static void Set(string key, int value) => ModHelper.SetModDataInt(ExpansionMod.Id, key, value);
        private static string Faction(bool upper) => upper ? StoreClient.FACTION_UPPER : StoreClient.FACTION_CRIME;
        private static double Reputation(bool upper) =>
            PlayerStore.Instance.storeReputations == null ? 0 :
                StoreReputation.GetStoreReputation(Faction(upper))?.GetReputationExact() ?? 0;
        private static int Roll(int max) => UnityEngine.Random.Range(0, max);

        private static (int Black, int Upper) Weights(int day)
        {
            int black = BuybackRules.FactionCutChance(Reputation(false), day, Last(BlackVisit), ActorAppointments.DarkUnlocked);
            int upper = BuybackRules.FactionCutChance(Reputation(true), day, Last(UpperVisit), ActorAppointments.UpperUnlocked);
            return (black > 0 && ConfirmedThemeCatalog.Black().Length > 0 && Register(BlackId, BlackFactory) ? black : 0,
                upper > 0 && ConfirmedThemeCatalog.UpperExclusive().Length > 0 && Register(UpperId, UpperFactory) ? upper : 0);
        }

        internal static void AppendForecast(List<(string ClientId, int Chance, string AttractedItemId)> rows)
        {
            if (!HasContext()) return;
            int day = StoreStation.GetDayCounter();
            var manager = PlayerStore.Instance.storeClientManager;
            if (day <= 0 || manager == null || Present(manager) || Last(DecisionDay) == day) return;
            var weights = Weights(day);
            if (weights.Black > 0 && !rows.Exists(r => r.ClientId == BlackId))
                rows.Add((BlackId, weights.Black, ""));
            if (weights.Upper > 0 && !rows.Exists(r => r.ClientId == UpperId))
                rows.Add((UpperId, weights.Upper, ""));
        }

        private static void QueueFallback(StoreClientManager manager)
        {
            if (!BuybackSign.HasNormalQueueBoundary) Queue(manager);
        }

        internal static void Queue(StoreClientManager manager)
        {
            if (!HasContext() || !ReferenceEquals(manager, PlayerStore.Instance.storeClientManager) || Present(manager)) return;
            int day = StoreStation.GetDayCounter();
            if (day <= 0 || day == Last(BlackVisit) || day == Last(UpperVisit)) return;
            var weights = Weights(day);
            if (weights == default) return;
            int choice;
            if (Last(DecisionDay) == day) choice = Last(DecisionKey);
            else
            {
                choice = BuybackRules.PickFactionCut(weights.Black, weights.Upper, Roll(100));
                // Save the roll, not the transient queue. Reload may restore an unserved
                // visitor but never changes the chosen route or turns a miss into a hit.
                Set(QuoteSeed, choice == 0 ? 0 : UnityEngine.Random.Range(1, int.MaxValue));
                Set(DecisionKey, choice);
                Set(DecisionDay, day);
            }
            if (choice == 1 && weights.Black > 0 || choice == 2 && weights.Upper > 0)
            {
                string id = choice == 1 ? BlackId : UpperId;
                var client = StoreClientListDict.CreateStoreClient(id);
                if (client != null && IsFactionClient(client) && client.identifier == id)
                {
                    client.spriteName = ActorPortraitPools.ForGuest(choice == 2 ? ActorTier.Upper : ActorTier.Dark,
                        new Random(Last(QuoteSeed) ^ 0x4a81).Next);
                    manager.AddClient(client);
                }
            }
        }

        private static StoreClient Create(bool upper)
        {
            var tier = upper ? ActorTier.Upper : ActorTier.Dark;
            string key = upper ? "cut_client_upper" : "cut_client_black";
            var client = CustomerRoughCut.CreateVisitClient(upper ? UpperId : BlackId,
                ExpansionMod.L(key + "_name"), ActorPortrait.ForTier(tier),
                upper ? (Action<StoreClient>)StoreClientFactionSetup.InitUpperLevelCitizen :
                    StoreClientFactionSetup.InitBlackMarket, key + "_offer",
                _ =>
                {
                    int day = StoreStation.GetDayCounter();
                    string last = upper ? UpperVisit : BlackVisit;
                    if (!HasContext() || day != Last(DecisionDay) || Last(DecisionKey) != (upper ? 2 : 1) ||
                        day <= 0 || day == Last(BlackVisit) || day == Last(UpperVisit) ||
                        BuybackRules.FactionCutChance(Reputation(upper), day, Last(last), ActorAppointments.Unlocked(tier)) <= 0) return null;
                    var source = upper ? ConfirmedThemeCatalog.UpperExclusive() : ConfirmedThemeCatalog.Black();
                    if (source.Length == 0) return null;

                    var random = new Random(Last(QuoteSeed));
                    var theme = source[random.Next(source.Length)];
                    var extras = SupplyBalance.RollActorExtras(!upper, !upper, upper ? 3 : 2, random.Next);
                    int basis = theme.SampleBase(random.Next(theme.SamplingCount));
                    int value = TapeMarketRules.CommissionValue(basis, extras);
                    if (!upper)
                    {
                        var store = PlayerStore.Instance;
                        int markup = theme.OriginalContrabandLevel == 1 ? store.contrabandMarkupLow :
                            theme.OriginalContrabandLevel == 2 ? store.contrabandMarkupMid : store.contrabandMarkupHigh;
                        value = (int)Math.Min(int.MaxValue, value + (long)TapeMarketRules.Percent(value, Math.Max(0, markup)));
                    }
                    int grade = upper ? 3 : (theme.OriginalContrabandLevel >= 3 ? 3 : 2);
                    Set(last, day);
                    return (grade, BuybackRules.FactionCutFee(upper, value),
                        ExpansionMod.L("primary_theme_" + theme.Id), value);
                });
            client.attractedItemId = BuybackRules.SignId;
            return client;
        }
    }
}

#endif
