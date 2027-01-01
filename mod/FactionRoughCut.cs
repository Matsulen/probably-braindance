#if BRAINDANCE_ACTORS
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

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

        // Factory registration outlives a run. Remember only rows actually added for this store.
        private sealed class Forecast
        {
            internal (string? Run, int Day) Black, Upper;
        }

        private static readonly ConditionalWeakTable<PlayerStore, Forecast> forecasts =
            new ConditionalWeakTable<PlayerStore, Forecast>();

        private static void ClearForecast()
        {
            if (PlayerStore.HasInstance) forecasts.Remove(PlayerStore.Instance);
        }

        internal static void Enable()
        {
            if (enabled) return;
            enabled = true;
            ModHook.OnGameLoadedInit += ClearForecast;
            ModHook.OnGenerateCustomerVeryLate += QueueFallback;
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            ModHook.OnGenerateCustomerVeryLate -= QueueFallback;
            ModHook.OnGameLoadedInit -= ClearForecast;
            ClearForecast();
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
            var store = PlayerStore.Instance;
            var manager = store.storeClientManager;
            if (day <= 0 || manager == null || Present(manager) || Last(DecisionDay) == day) return;
            var weights = Weights(day);
            if (weights.Black > 0 && !rows.Exists(r => r.ClientId == BlackId))
            {
                rows.Add((BlackId, weights.Black, ""));
                forecasts.GetOrCreateValue(store).Black = (store.runID, day);
            }
            if (weights.Upper > 0 && !rows.Exists(r => r.ClientId == UpperId))
            {
                rows.Add((UpperId, weights.Upper, ""));
                forecasts.GetOrCreateValue(store).Upper = (store.runID, day);
            }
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
                SaveDecision(day, choice);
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

        // Keep one decision and one quote seed even if the transient queue is rebuilt.
        private static void SaveDecision(int day, int choice)
        {
            Set(QuoteSeed, choice == 0 ? 0 : UnityEngine.Random.Range(1, int.MaxValue));
            Set(DecisionKey, choice);
            Set(DecisionDay, day);
        }

        private static StoreClient Create(bool upper)
        {
            var owner = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            var created = (Run: owner?.runID, Day: StoreStation.GetDayCounter());
            string id = upper ? UpperId : BlackId;
            // A later preview must not qualify a blueprint that already existed.
            bool forecasted = owner != null && forecasts.TryGetValue(owner, out var shown) &&
                (upper ? shown.Upper : shown.Black) == created;
            var tier = upper ? ActorTier.Upper : ActorTier.Dark;
            string key = upper ? "cut_client_upper" : "cut_client_black";
            var client = CustomerRoughCut.CreateVisitClient(id,
                ExpansionMod.L(key + "_name"), ActorPortrait.ForTier(tier),
                upper ? (Action<StoreClient>)StoreClientFactionSetup.InitUpperLevelCitizen :
                    StoreClientFactionSetup.InitBlackMarket, key + "_offer",
                guest =>
                {
                    int day = StoreStation.GetDayCounter();
                    if (!enabled || owner == null || !ReferenceEquals(owner, PlayerStore.Instance) ||
                        !owner.isClientArrived || !ReferenceEquals(owner.currentClientInstance?.GetClientBlueprint(), guest) ||
                        guest.sourceModId != ExpansionMod.Id || guest.identifier != id ||
                        day <= 0 || created != (owner.runID, day) || day == Last(BlackVisit) || day == Last(UpperVisit)) return null;
                    string last = upper ? UpperVisit : BlackVisit;
                    int choice = upper ? 2 : 1;
                    int decisionDay = Last(DecisionDay);
                    if (decisionDay == day)
                    {
                        // A queued visitor keeps the offer if the sign, machine or reputation changes.
                        if (Last(DecisionKey) != choice ||
                            !BuybackRules.FactionCutDue(day, Last(last), ActorAppointments.Unlocked(tier), out _)) return null;
                    }
                    else
                    {
                        // A forecast consumer can queue this factory before Queue runs. Only a real,
                        // eligible arrival may fill a missing decision. Never retry a miss or switch routes.
                        if (!forecasted || decisionDay > day || !HasContext() ||
                            BuybackRules.FactionCutChance(Reputation(upper), day, Last(last), ActorAppointments.Unlocked(tier)) <= 0) return null;
                    }
                    var source = upper ? ConfirmedThemeCatalog.UpperExclusive() : ConfirmedThemeCatalog.Black();
                    if (source.Length == 0) return null;
                    if (decisionDay != day) SaveDecision(day, choice);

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
