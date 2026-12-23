using System;
using TMPro;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class VisitingBlackBuyers
    {
        internal const string HedonistId = "braindance_expansion.upper_black_tape_buyer";
        internal const string TouristId = "braindance_expansion.tourist_black_tape_buyer";
        private static readonly Func<StoreClient> Hedonist = () => Create(true, 0);
        private static readonly Func<StoreClient> Tourist = () => Create(false, DisplayValues().highestBlack);
        private static bool enabled;

        internal static void Enable() => enabled = true;
        internal static void Register()
        {
            if (!enabled) return;
            Own(HedonistId, Hedonist, false);
            Own(TouristId, Tourist, false);
        }
        internal static void Disable()
        {
            enabled = false;
            Own(HedonistId, Hedonist, true);
            Own(TouristId, Tourist, true);
        }
        private static void Own(string id, Func<StoreClient> factory, bool remove)
        {
            var directory = StoreClientListDict.storeClientDict;
            if (directory == null) return;
            if (directory.TryGetValue(id, out var previous))
            {
                if (remove && ReferenceEquals(previous, factory)) directory.Remove(id);
                return;
            }
            if (!remove) directory.Add(id, factory);
        }

        internal static bool Accepts(GameItem item) => item != null &&
            TapeMarketRules.MayVisitForBlackTape(ExpansionMod.ReadTape(item));

        private static (int total, int highestBlack) DisplayValues() =>
            ReadShowcase(item => item.GetCurrentValue(false, true, true, false, 0L));

        private static (int total, int highestBlack) ReadShowcase(Func<GameItem, long> valueOf)
        {
            long total = 0, highestBlack = 0;
            var showcase = EmporiumEntry.Instance?.showcaseElement;
            if (showcase == null) return (0, 0);
            foreach (var item in showcase.childItems)
            {
                if (item == null || (item.identifier != ExpansionMod.MasterId && item.identifier != ExpansionMod.CarrierId) ||
                    !GeneralHelper.IsItemOwned(item)) continue;
                var tape = ExpansionMod.ReadTape(item);
                if (tape?.Role != TapeRole.Finished) continue;
                long value = Math.Max(0L, Math.Min(int.MaxValue, valueOf(item)));
                total = Math.Min(int.MaxValue, total + value);
                if (tape.Content.IsBlack) highestBlack = Math.Max(highestBlack, value);
            }
            return ((int)total, (int)highestBlack);
        }

        private static string? PickVisitor(int day, int total, int highestBlack, Func<int, bool> roll)
        {
            if (ShowcaseRanking.RollHedonist(day, total, roll)) return HedonistId;
            // Ordinary discs can attract the hedonist, but never a black-tape tourist.
            return highestBlack > 0 ? TouristId : null;
        }

        // Both the actual independent visitor slot and its UI forecast use the same gates.
        private static bool CanAttract()
        {
            if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null) return false;
            var store = PlayerStore.Instance;
            return (store.skipIntro || StoreStation.GetDayCounter() != 1) &&
                store.GetCurrentStoreAttractiveness() >= 100 && store.GetShowcaseTypeVisitorCount() > 0;
        }

        private static (int upper, int tourist) VisitorChances(int day, int total, int highestBlack)
        {
            int upper = ShowcaseRanking.HedonistChance(day, total);
            return (upper, highestBlack > 0 ? 100 - upper : 0);
        }

        // The native merchandise list only shows native ranking categories. Our separate
        // visitor slot bypasses that ranking; append its forecast after native rendering.
        // Do not add these rows to GetDisplayCaseType: that would consume a native buyer slot.
        [HarmonyPatch(typeof(ClienteleUIManager), nameof(ClienteleUIManager.RefreshUI))]
        private static class VisitorForecast
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(UnityEngine.GameObject ___panel, TextMeshProUGUI ___merchandiseCustomerTMP)
            {
                if (___panel == null || !___panel.activeSelf || ___merchandiseCustomerTMP == null ||
                    !CanAttract()) return;
                var display = DisplayValues();
                var odds = VisitorChances(StoreStation.GetDayCounter(), display.total, display.highestBlack);
                if (odds == default) return;
                ___merchandiseCustomerTMP.text = FormatForecast(___merchandiseCustomerTMP.text,
                    LocHelper.GetLocalizedUI("ui_clientele_no_merch_detected"), odds,
                    ExpansionMod.L("buyer_upper_black_name"), ExpansionMod.L("buyer_tourist_black_name"));
            }
        }

        private static string FormatForecast(string original, string empty, (int upper, int tourist) odds,
            string upperName, string touristName)
        {
            if (odds == default) return original;
            string result = original.TrimEnd();
            if (result == empty.TrimEnd()) result = "";
            if (odds.upper > 0) result = AppendRow(result, upperName, odds.upper);
            if (odds.tourist > 0) result = AppendRow(result, touristName, odds.tourist);
            return result;
        }
        private static string AppendRow(string text, string name, int chance)
        {
            string row = "- " + name + " (" + chance + "%)";
            if (text.Length == 0) return row;
            foreach (string line in text.Split('\n'))
                if (line.TrimEnd('\r') == row) return text;
            return text + "\n" + row;
        }

        // One mod-only slot after vanilla finishes its own showcase selection.
        [HarmonyPatch(typeof(StoreClientManager), nameof(StoreClientManager.HandleShowcaseClient))]
        private static class AddVisitor
        {
            private static void Postfix(StoreClientManager __instance)
            {
                if (!CanAttract()) return;
                var store = PlayerStore.Instance;
                int day = StoreStation.GetDayCounter();
                if (!ReferenceEquals(store.storeClientManager, __instance)) return;
                var active = store.currentClientInstance?.GetClientBlueprint()?.identifier;
                if (IsVisitor(active) || __instance.GetClientStack().Exists(c => IsVisitor(c.identifier))) return;
                var display = DisplayValues();
                var id = PickVisitor(day, display.total, display.highestBlack, RNG.Roll);
                if (id == null) return;
                bool upper = id == HedonistId;
                var factory = upper ? Hedonist : Tourist;
                Register();
                if (StoreClientListDict.storeClientDict.TryGetValue(id, out var current) && ReferenceEquals(current, factory))
                    __instance.TryAddClient(upper ? Hedonist() : Create(false, display.highestBlack), noDuplicate: true);
            }
        }

        private static bool IsVisitor(string? id) => id == HedonistId || id == TouristId;

        private static StoreClient Create(bool upper, int highestBlack)
        {
            var client = new StoreClient
            {
                identifier = upper ? HedonistId : TouristId,
                displayName = ExpansionMod.L(upper ? "buyer_upper_black_name" : "buyer_tourist_black_name"),
                spriteName = upper ? SpriteDict.GetRandomUpperSpriteName() : SpriteDict.GetRandomLowerLevelSpriteName(),
                clientIntent = StoreClient.ClientIntent.BUY,
                attractedType = NativeCategory.Type,
                AcceptingContrabandOverride = true,
                dismissable = true
            };
            if (upper) client.clientFaction = StoreClient.FACTION_UPPER;
            else StoreClientFactionSetup.InitTourist(client);

            ModHelper.SetClientSource(client, ExpansionMod.Id);
            client.noAcceptingContraband = false;
            client.willAcceptItem = Accepts;
            BlackBuyerWholesale.Configure(client);
            int day = StoreStation.Instance == null ? 0 : Math.Max(0, StoreStation.GetDayCounter());
            // SetBudget applies the game's reputation and shop modifiers once.
            int budget = ShowcaseRanking.BlackVisitorBudget(ConfirmedThemeCatalog.Black(), day, RNG.GetRandomInt);
            client.SetBudget(upper ? budget : TapeMarketRules.VisitingBlackBudget(budget, highestBlack));

            string key = upper ? "buyer_upper_black" : "buyer_tourist_black";
            var first = new Dialogue();
            var last = DialoguePages.Append(first, client.displayName, ExpansionMod.L(key + "_intro"));
            if (upper)
                last = last.NextDialogue().Append(client.displayName, ExpansionMod.L(key + "_budget", client.GetBudget()));
            last.SetEndAction(() =>
            {
                if (enabled && PlayerStore.HasInstance &&
                    ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                    client.OnIntroduced();
            });
            client.mainDialogue = first;
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }
    }
}
