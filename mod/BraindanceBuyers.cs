using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BraindanceBuyers
    {
        internal const string OrdinaryId = ShowcaseRanking.OrdinaryId;
        internal const string BlackId = "braindance_expansion.black_buyer";
        internal const string DealerId = "braindance_expansion.black_tape_dealer";
        private const string QuoteCategory = "braindance_expansion.buyer_quote";
        private const string HobbyistId = ShowcaseRanking.HobbyistId;
        private const string UpperId = ShowcaseRanking.UpperId;
        private static readonly Func<StoreClient> OrdinaryFactory = () => CreateOrdinary();
        private static readonly Func<StoreClient> HobbyistFactory = () => CreateShowcaseGuest(false);
        private static readonly Func<StoreClient> UpperFactory = () => CreateShowcaseGuest(true);
        private static readonly Func<StoreClient> BlackFactory = CreateBlack;
        private static readonly Func<StoreClient> DealerFactory = CreateDealer;
        private static bool enabled;
        private static readonly ConditionalWeakTable<StoreClient, TabletRequest> Requests =
            new ConditionalWeakTable<StoreClient, TabletRequest>();

        private sealed class TabletRequest
        {
            internal readonly string Classification;
            internal readonly string Theme;
            internal readonly string Bonus;

            internal TabletRequest(string classification, string theme, string extra, bool black)
            {
                Classification = black ? "" : classification;
                Theme = black ? "" : theme;
                // BuyerDelta pays an ordinary buyer's extra only on a matching theme.
                // Black buyers can pay for the extra alone. Do not promise a fixed amount.
                bool paysMore = black ? TapeMarketRules.TipPercent > 100 :
                    (Classification.Length > 0 || Theme.Length > 0) && TapeMarketRules.ThemeExtraPercent > TapeMarketRules.ThemePercent;
                Bonus = paysMore ? extra : "";
            }
        }


        internal static void Enable(ModLog? logger = null)
        {
            enabled = true;
            ShowcaseDisplay.Reset(logger);
            ModHook.OnNewGameStarted += ReadyNew;
            ModHook.OnGameLoadedLate += Ready;
            BlackBuyerOpening.Enable();
            VisitingBlackBuyers.Enable();
            ModHook.OnShutterOpenedEarly += OpeningVisitors.Check;
        }

        internal static void Disable()
        {
            enabled = false;
            ShowcaseDisplay.Reset();
            ModHook.OnNewGameStarted -= ReadyNew;
            ModHook.OnGameLoadedLate -= Ready;
            BlackBuyerOpening.Disable();
            ModHook.OnShutterOpenedEarly -= OpeningVisitors.Check;
            VisitingBlackBuyers.Disable();
            Remove(OrdinaryId, OrdinaryFactory);
            Remove(HobbyistId, HobbyistFactory);
            Remove(UpperId, UpperFactory);
            Remove(BlackId, BlackFactory);
            RemoveDealer();
        }

        private static void ReadyNew(string _) => Ready();

        private static void Ready()
        {
            Register(OrdinaryId, OrdinaryFactory);
            Register(HobbyistId, HobbyistFactory);
            Register(UpperId, UpperFactory);
            Register(BlackId, BlackFactory);
            RegisterDealer();
            VisitingBlackBuyers.Register();
            // An old draft/test appraisal cannot carry to a newly loaded encounter.
            if (!PlayerStore.HasInstance) return;
            foreach (var item in EmporiumEntry.Instance?.GetCountersItems() ?? new List<GameItem>())
                if (IsTape(item)) ClearQuote(item);
        }

        private static bool IsTape(GameItem item) => item != null &&
            (item.identifier == ExpansionMod.MasterId || item.identifier == ExpansionMod.CarrierId);

        private static bool IsPlayer(GameItem item) => item != null && PlayerCatalog.All.Any(p => p.Id == item.identifier);

        private static bool Register(string id, Func<StoreClient> owner)
        {
            var directory = StoreClientListDict.storeClientDict;
            if (!enabled || directory == null) return false;
            if (directory.TryGetValue(id, out var saved)) return ReferenceEquals(saved, owner);
            directory.Add(id, owner);
            return true;
        }

        private static void Remove(string id, Func<StoreClient> owner)
        {
            var d = StoreClientListDict.storeClientDict;
            if (d != null && d.TryGetValue(id, out var saved) && ReferenceEquals(saved, owner)) d.Remove(id);
        }

        [ThreadStatic] private static RankingCall? ranking;

        private sealed class RankingCall
        {
            internal readonly RankingCall? Parent = ranking;
            internal bool Ranked;
            internal readonly List<GameItem>? Live;

            internal RankingCall()
            {
                var showcase = EmporiumEntry.Instance?.showcaseElement;
                if (showcase != null) Live = ShowcaseDisplay.WithBillboards(showcase);
            }
        }

        // Scope the native price query to this caller. Both the clientele panel
        // and opening-day selection call it. Restore the outer scope on errors.
        [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCaseType")]
        private static class ShowcaseRankingScope
        {
            // A bool prefix runs only if earlier prefixes allow the original.
            // A void prefix with only __state may run even after a veto.
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(out RankingCall? __state)
            {
                __state = enabled ? new RankingCall() : null;
                if (__state != null) ranking = __state;
                return true;
            }

            private static void Postfix(RankingCall? __state, List<string> __result)
            {
                // A cached empty list makes vanilla skip GetTypesByValue entirely.
                // Re-enter the same scoped ranking once, only for a live BD display.
                if (__state == null || __state.Ranked || __result == null ||
                    __result.Count != 0 || !enabled) return;
                var live = __state.Live;
                if (live == null || !live.Exists(IsMedia)) return;
                var store = PlayerStore.Instance;
                var rows = RankDisplay(store, live, TypeHelper.MAJOR_TYPES_LIST);
                int count = Math.Min(store.GetShowcaseTypeVisitorCount(), rows.Count);
                for (int i = 0; i < count; i++)
                    if (rows[i].Value > 0) __result.Add(rows[i].Key);
            }

            private static Exception? Finalizer(Exception? __exception, RankingCall? __state)
            {
                if (__state != null) ranking = __state.Parent;
                return __exception;
            }
        }

        private static bool IsMedia(GameItem item) => IsTape(item) || IsPlayer(item);

        // Hook this one call site, not every PlayerStore query. Other mods may copy,
        // extend, reorder or filter the category list, or run their own price query
        // during the forecast. None of those queries identify the showcase.
        [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.GetDisplayCaseType))]
        private static class AddBraindanceToNativeRanking
        {
            [HarmonyPriority(Priority.First)]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var query = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.GetTypesByValue),
                    new[] { typeof(List<GameItem>), typeof(List<string>) });
                var wrapper = AccessTools.Method(typeof(BraindanceBuyers), nameof(RankDisplay));
                foreach (var code in instructions)
                {
                    if (query != null && (code.opcode == OpCodes.Callvirt || code.opcode == OpCodes.Call) &&
                        query.Equals(code.operand))
                    {
                        code.opcode = OpCodes.Call;
                        code.operand = wrapper;
                    }
                    yield return code;
                }
            }
        }

        private static List<KeyValuePair<string, int>> RankDisplay(PlayerStore store, List<GameItem> items, List<string> types)
        {
            var call = ranking;
            if (!enabled || call == null || call.Ranked) return store.GetTypesByValue(items, types);
            call.Ranked = true;
            var live = call.Live;
            if (live != null && !live.SequenceEqual(items) &&
                (live.Exists(IsMedia) || items.Exists(IsMedia))) items = live;

            // Keep the native query and its patches. Never write back to a foreign
            // mod's cached rows or change the global category list.
            var rows = store.GetTypesByValue(items, types);
            int score = ScoreForForecast(Qualifying(items), item => item.GetNegociatedValue());
            if (score <= 0 && !rows.Exists(row => row.Key == NativeCategory.Type)) return rows;
            var merged = new List<KeyValuePair<string, int>>(rows);
            ShowcaseRanking.MergeCategoryScore(merged, NativeCategory.Type, score);
            return merged;
        }

        [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.CreateClientByStockType))]
        private static class BraindanceClientType
        {
            private static bool Prefix(string __0, ref string? __result)
            {
                if (!enabled || __0 != NativeCategory.Type) return true;
                var showcase = EmporiumEntry.Instance?.showcaseElement;
                if (showcase == null || StoreStation.Instance == null) return false;
                var visitor = ShowcaseRanking.PickOrdinaryBuyer(DisplayTotal(Qualifying(ShowcaseDisplay.Items(showcase))), StoreStation.GetDayCounter());
                if (visitor == OrdinaryId && !Register(OrdinaryId, OrdinaryFactory) ||
                    visitor == HobbyistId && !Register(HobbyistId, HobbyistFactory) ||
                    visitor == UpperId && !Register(UpperId, UpperFactory)) return false;
                __result = visitor;
                return false;
            }
        }

        private static List<GameItem> Qualifying(List<GameItem> items) =>
            items.Where(item => item != null && GeneralHelper.IsItemOwned(item) &&
                (IsPlayer(item) || (IsTape(item) && TapeMarketRules.MayBuy(ExpansionMod.ReadTape(item), false,
                    ContrabandHelper.IsContraband(item))))).ToList();

        private static int ScoreForForecast(List<GameItem> qualifying, Func<GameItem, long> price)
        {
            // Match the native ranking price, but don't require the redundant category tag
            // once the item itself has qualified. Some old or modded items lack the tag.
            long total = 0;
            foreach (var item in qualifying)
            {
                total += Math.Min(int.MaxValue, Math.Max(0L, price(item)));
                if (total >= int.MaxValue) return int.MaxValue;
            }
            return (int)total;
        }

        private static int DisplayTotal(List<GameItem> qualifying)
        {
            long value = 0;
            foreach (var item in qualifying)
            {
                // Exact flags from ShowcaseHelper.GetTypeTotalValue. Avoid an overflowing price mod
                // unexpectedly converting an exceptionally valuable display into the lowest tier.
                value += Math.Max(0L, Math.Min(int.MaxValue, item.GetCurrentValue(false, true, true, false, 0L)));
                if (value >= int.MaxValue) { value = int.MaxValue; break; }
            }
            return (int)value;
        }

        private static StoreClient CreateShowcaseGuest(bool upper)
        {
            var client = upper ? StoreClientListTier.CreateUpperMaid() : StoreClientListTier.CreateCitizen();
            client.identifier = upper ? UpperId : HobbyistId;
            client.displayName = ExpansionMod.L(upper ? "buyer_showcase_upper_name" : "buyer_showcase_hobbyist_name");
            if (upper) client.spriteName = SpriteDict.GetRandomUpperSpriteName();
            // SetBudget replaces the base before applying the original reputation and shop modifiers.
            client.SetBudget(ShowcaseRanking.NewBuyerBudget(upper, StoreStation.GetDayCounter(),
                n => UnityEngine.Random.Range(0, n)));
            client.attractedType = NativeCategory.Type;
            ConfigureOrdinaryDemand(client);
            return client;
        }

        private static void ConfigureOrdinaryDemand(StoreClient client, string? theme = null, string? extra = null)
        {
            // Native buy tags and IDs are independent of the preference predicate.
            client.clientBuyingTagList.Clear();
            client.clientBuyingIdList.Clear();
            ConfigureDemand(client, black: false, fixtureTheme: theme, fixtureExtra: extra);
        }

        private static StoreClient CreateOrdinary(string? theme = null, string? extra = null)
        {
            var client = StoreClientListTier.CreateCitizen();
            client.identifier = OrdinaryId;
            client.displayName = ExpansionMod.L("buyer_regular_name");
            client.attractedType = NativeCategory.Type;
            client.SetBudget(ShowcaseRanking.OrdinaryBudget(StoreStation.GetDayCounter(),
                n => UnityEngine.Random.Range(0, n)));
            ConfigureOrdinaryDemand(client, theme, extra);
            return client;
        }

        // Wild's paid contraband referral uses two dedicated factories, also used when
        // restoring the queue. Vanilla checks refusals and its buying tags before this predicate.
        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateCriminalBuyerThief))]
        private static class ReferredThief
        {
            private static void Postfix(StoreClient __result) => ExtendReferral(__result, "criminalBuyerThief");
        }

        [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateCriminelMerc))]
        private static class ReferredMercenary
        {
            private static void Postfix(StoreClient __result) => ExtendReferral(__result, "criminalBuyerMerc");
        }

        private static bool ReferralAccepts(GameItem item) =>
            enabled && IsTape(item) && VisitingBlackBuyers.Accepts(item);

        private static void ExtendReferral(StoreClient? client, string expected)
        {
            if (!enabled || client == null || client.identifier != expected ||
                client.clientIntent != StoreClient.ClientIntent.BUY) return;
            if (client.willAcceptItem == null)
            {
                client.willAcceptItem = ReferralAccepts;
                return;
            }

            // A different mod supplied a predicate. The public getter wraps the live
            // field, so chaining its return value back into the setter would recurse.
            var field = AccessTools.Field(typeof(StoreClient), "willAcceptItemPreference");
            if (field?.GetValue(client) is Func<GameItem, bool> previous && previous != ReferralAccepts)
                client.willAcceptItem = item => previous(item) || ReferralAccepts(item);
        }

        internal static StoreClient? CreateNaturalBlack() =>
            Register(BlackId, BlackFactory) ? BlackFactory() : null;

        private static StoreClient CreateBlack()
        {
            var client = new StoreClient
            {
                identifier = BlackId,
                displayName = ExpansionMod.L("buyer_black_name"),
                spriteName = "maleBM3",
                dismissable = true
            };
            StoreClientFactionSetup.InitBlackMarket(client);
            client.clientIntent = StoreClient.ClientIntent.BUY;
            ConfigureDemand(client, black: true);
            ConfigureBlackTrade(client);
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        // Native PickClient selects the faction, rolls weights, checks cooldown and tracks
        // the selected ID. Only contribute our own entry, once per loaded mod.
        private static void RegisterDealer()
        {
            if (!Register(DealerId, DealerFactory)) return;
            var pool = StoreClientList.blackMarketPool;
            if (!pool.entries.Exists(entry => ReferenceEquals(entry.create, DealerFactory)))
                pool.Add(DealerFactory, 50); // Same weight as shadyMerchant in every appeal tier.
        }

        private static void RemoveDealer()
        {
            StoreClientList.blackMarketPool.entries.RemoveAll(entry => ReferenceEquals(entry.create, DealerFactory));
            Remove(DealerId, DealerFactory);
        }

        private static StoreClient CreateDealer()
        {
            var client = new StoreClient
            {
                identifier = DealerId,
                displayName = ExpansionMod.L("buyer_black_dealer_name"),
                spriteName = SpriteDict.GetRandomShadySpriteName(),
                clientIntent = StoreClient.ClientIntent.BUY,
                dismissable = true,
                IsPersonalConsumption = false,
                acceptRetailMarkup = false,
                AcceptingContrabandOverride = true,
                noAcceptingContraband = false,
                willAcceptItem = VisitingBlackBuyers.Accepts
            };
            StoreClientFactionSetup.InitBlackMarket(client);
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            ConfigureBlackTrade(client);
            client.mainDialogue = new Dialogue();
            DialoguePages.Append(client.mainDialogue, client.displayName, ExpansionMod.L("buyer_black_dealer_greet"))
                .SetEndAction(() =>
                {
                    if (enabled && PlayerStore.HasInstance &&
                        ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                        client.OnIntroduced();
                });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private static void ConfigureBlackTrade(StoreClient client)
        {
            if (StoreStation.Instance != null)
            {
                int costly = ConfirmedThemeCatalog.Black().Where(row => row.OriginalContrabandLevel == 3)
                    .Select(row => row.FixedBase).DefaultIfEmpty(0).Max();
                var store = PlayerStore.Instance;
                int full = TapeMarketRules.Percent(costly, store.contrabandMarkupHigh);
                int budget = TapeMarketRules.BlackBudget(costly, full);
                var growth = Balance.Int("buyers.black_budget_growth", 3, 0, 10000, "黑市超梦买家每营业日的预算增长（信用点）");
                client.SetBudget((int)Math.Min(int.MaxValue / 16, budget + (long)growth * Math.Max(0, StoreStation.GetDayCounter())));
            }
        }

        // Mirror the owned-item market features in GameItem.OnAddedToWeightedArea without
        // attaching them to the showcase disc or invoking the client's placement handlers.
        private static long DisplayMarketMod(PlayerStore store, StoreClient client)
        {
            long mod = 0;
            if (client.perfumeInfluence == 1) mod += ItemFeatureList.NeuroActivePerfumeSelling().GetCurrentValueMod();
            else if (client.perfumeInfluence == 2) mod += ItemFeatureList.PheromonePerfumeSelling().GetCurrentValueMod();
            if (store.healthData != null && HealthData.HasAnyAddiction() && store.healthData.GetTotalAddictionPenalty() != 0)
                mod += ItemFeatureList.AddictionSellPenalty().GetCurrentValueMod();
            if (store.startingPerks != null && StartingPerk.IsAwfulNegotiator())
                mod += ItemFeatureList.AwfulNegotiatorSellPenalty().GetCurrentValueMod();
            if (client.clientFaction == StoreClient.FACTION_UPPER && store.storeReputations != null &&
                StoreReputation.IsPerkUnlocked("UL_TIPS"))
                mod += ItemFeatureList.Pourboire().GetCurrentValueMod();
            return mod;
        }

        private static List<Tape> AffordableDisplay(StoreClient client)
        {
            var result = new List<Tape>();
            var display = EmporiumEntry.Instance?.showcaseElement;
            if (display == null) return result;
            var store = PlayerStore.Instance;
            int budget = client.GetBudget();
            bool markup = store.IsCurrentClientAcceptMarkup();
            long marketMod = DisplayMarketMod(store, client);
            foreach (var item in display.childItems)
            {
                if (!IsTape(item) || !GeneralHelper.IsItemOwned(item) || ContrabandHelper.IsContraband(item)) continue;
                var tape = ExpansionMod.ReadTape(item);
                if (tape == null || !TapeMarketRules.MayBuy(tape, false, false)) continue;
                if (client.IsClientBuyingThisItem(item) && BuyerRequest.CounterPrice(item, markup, marketMod) <= budget)
                    result.Add(tape);
            }
            return result;
        }

        private static void ConfigureDemand(StoreClient client, bool black, string? fixtureTheme = null, string? fixtureExtra = null)
        {
            client.noAcceptingContraband = !black;
            client.willAcceptItem = item => !black && IsPlayer(item) && !ContrabandHelper.IsContraband(item) ||
                IsTape(item) && TapeMarketRules.MayBuy(ExpansionMod.ReadTape(item), black, ContrabandHelper.IsContraband(item));
            ModHelper.SetClientSource(client, ExpansionMod.Id);

            string theme = fixtureTheme ?? "";
            string classification = ThemeClassification.ForTheme(theme).FirstOrDefault() ?? "";
            string extra = fixtureExtra ?? "";
            string profile = client.identifier == HobbyistId ? "buyer_showcase_hobbyist" :
                client.identifier == UpperId ? "buyer_showcase_upper" : "buyer_regular";
            var requestLine = new Dialogue();
            string requestSpeaker = client.displayName;
            bool introduced = false;
            void Quote(GameItem item, bool placed = false)
            {
                if (!IsTape(item)) return;
                if (!client.willAcceptItem(item)) { ClearQuote(item); return; }
                var tape = ExpansionMod.ReadTape(item);
                int delta = BuyerRequest.Delta(tape, black, classification, theme, extra);
                ApplyQuote(item, delta);

                // Like the water shopper, react only to placement.
                if (!placed || !introduced || !enabled || black || (theme.Length == 0 && classification.Length == 0) || !GeneralHelper.IsItemOwned(item)) return;
                bool match = BuyerRequest.Matches(tape, classification, theme);
                if (!match && delta == 0) return;
                var line = new Dialogue { priority = match ? 1 : 4 };
                line.Append(client.displayName, match ? ExpansionMod.L("buyer_ontheme_reaction")
                    : ExpansionMod.L("buyer_offtheme_reaction", -delta));
                DialogUIManager.Instance?.StartDialogue(line, false);
            }
            // Preserve custom price feature order even though vanilla completed this blueprint already.
            var added = client.onItemAddedToWeighted;
            var removed = client.onItemRemovedToWeighted;
            GameItem? justPlaced = null;
            client.onItemAddedToWeighted = item =>
            {
                Quote(item, placed: true);
                added?.Invoke(item);
                if (!black) justPlaced = item;
            };
            client.onItemRemovedToWeighted = item => { ClearQuote(item); removed?.Invoke(item); };
            if (!black)
            {
                // Normal placement calls both handlers in order. RefreshCounterItem (e.g. perfume)
                // only calls the second one, so silently reprice an owned disc on the sales side.
                client.onItemAddedToCounters += item =>
                {
                    bool placed = ReferenceEquals(justPlaced, item);
                    justPlaced = null;
                    if (!placed && enabled && IsTape(item) && GeneralHelper.IsItemOwned(item) &&
                        ReferenceEquals(item.parentInventory, EmporiumEntry.Instance?.backInvinvElement))
                        Quote(item);
                };
            }

            void UpdateExistingQuotes(bool apply)
            {
                if (EmporiumEntry.Instance?.backInvinvElement == null) return;
                foreach (var held in EmporiumEntry.Instance.backInvinvElement.childItems.ToArray())
                    if (apply && GeneralHelper.IsItemOwned(held)) Quote(held);
                    else ClearQuote(held);
            }

            var greeting = new Dialogue();
            client.mainDialogue = greeting;
            void SetGreeting(string key)
            {
                greeting.SetNextDialogue(null);
                DialoguePages.Append(greeting, requestSpeaker, ExpansionMod.L(key)).SetNextDialogue(requestLine);
            }
            SetGreeting(black ? "buyer_black_greet" : profile + "_greet");
            bool requested = false;
            client.OnArrival += () =>
            {
                if (!requested)
                {
                    int Roll(int max) => UnityEngine.Random.Range(0, max);
                    string variant = "";
                    if (!black && theme.Length == 0 && classification.Length == 0)
                    {
                        (classification, theme, extra) = BuyerRequest.Draw(AffordableDisplay(client), client.identifier == UpperId, Roll);
                        if (client.identifier == OrdinaryId)
                        {
                            variant = BuyerRequest.GreetingSuffix(Roll);
                            if (variant.Length != 0) SetGreeting(profile + "_greet" + variant);
                        }
                    }
                    if (extra.Length == 0) extra = SupplyBalance.RequestExtra(black, Roll);
                    string extraLabel = ExpansionMod.L("content_" + extra);
                    string message = !black && theme.Length != 0 && classification.Length != 0
                        ? ExpansionMod.L(profile + "_request_extra" + variant, ThemeClassification.Label(classification), ExpansionMod.L("primary_theme_" + theme), extraLabel)
                        : ExpansionMod.L("buyer_request_extra_only", extraLabel);
                    requestLine.AppendBuyerRequest(requestSpeaker, message).SetEndAction(Introduce);
                    requested = true;
                }
                // Keep the very same draw used by the greeting and quote. Buying tags
                // are game acceptance rules, so preferences must never be added there.
                Requests.GetValue(client, _ => new TabletRequest(classification, theme, extra, black));
                UpdateExistingQuotes(true);
            };
            client.OnDismiss += () =>
            {
                Requests.Remove(client);
                UpdateExistingQuotes(false);
            };

            void Introduce()
            {
                if (introduced || !enabled || !PlayerStore.HasInstance ||
                    !ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client)) return;
                introduced = true;

                UpdateExistingQuotes(true);
                client.OnIntroduced();
            }
        }

#if BRAINDANCE_QA
        internal static bool QueueForQa(StoreClientManager manager, bool black, Action<StoreClient>? onArrivalFixture = null)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18 || manager == null) return false;
            var id = black ? BlackId : OrdinaryId;
            if (!Register(id, black ? BlackFactory : OrdinaryFactory) ||
                PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == id ||
                manager.GetClientStack().Exists(c => c.identifier == id)) return false;
            var fixture = black ? CreateBlack() : CreateOrdinary("food", "well-known");
            if (onArrivalFixture != null) fixture.OnArrival += () => onArrivalFixture(fixture);
            manager.TryAddClient(fixture, noDuplicate: true);
            return manager.GetClientStack().Exists(c => c.identifier == id);
        }
#endif

        // The native tablet clears infoHost on rebuild and uses this return value
        // to position the scrollable inventory below the restriction/interest rows.
        [HarmonyPatch(typeof(NegociationUIManager), "BuildInfoBlock", new[] { typeof(StoreClient) })]
        private static class BuyerThemeRow
        {
            private static (TabletUI.TagSpec[]? Classification, TabletUI.TagSpec[]? Themes, TabletUI.TagSpec[]? Bonus) Tags(StoreClient? client)
            {
                if (!enabled || client == null || !Requests.TryGetValue(client, out var request) ||
                    !client.IsClientBuying() || client.isBusinessComplete) return default;
                TabletUI.TagSpec[]? classification = null, themes = null, bonus = null;
                if (request.Classification.Length != 0)
                    classification = new[] { new TabletUI.TagSpec(ThemeClassification.Label(request.Classification),
                        new UnityEngine.Color32(44, 28, 63, 255), new UnityEngine.Color32((byte)(ThemeClassification.Color >> 16), (byte)((ThemeClassification.Color >> 8) & 255), (byte)(ThemeClassification.Color & 255), 255), null, null) };
                if (request.Theme.Length != 0)
                    themes = new[] { new TabletUI.TagSpec(ExpansionMod.L("primary_theme_" + request.Theme),
                        TabletStyle.TAG_INTEREST_BG, TabletStyle.TAG_INTEREST_TEXT, null, null) };
                if (request.Bonus.Length != 0)
                    bonus = new[] { new TabletUI.TagSpec(ExpansionMod.L("content_" + request.Bonus),
                        TabletStyle.TAG_VARIETY_BG, TabletStyle.TAG_VARIETY_TEXT, null, null) };
                return (classification, themes, bonus);
            }
            private static float Append(NegotiationTabletFrame frame, float height, string label, TabletUI.TagSpec[] tags)
            {
                // Include native word wrapping and add a gap only between visible rows.
                float y = height > 0f ? height + TabletStyle.INFO_ROW_GAP : 0f;
                return y + TabletUI.InfoRow(frame, frame.infoHost, y, ExpansionMod.L(label), tags);
            }

            private static void Postfix(StoreClient __0, NegotiationTabletFrame ___frame, ref float __result)
            {
                var (classification, themes, bonus) = Tags(__0);
                if ((classification == null && themes == null && bonus == null) || ___frame == null || ___frame.infoHost == null) return;
                if (classification != null) __result = Append(___frame, __result, "buyer_classification_or", classification);
                if (themes != null) __result = Append(___frame, __result, "buyer_primary_or", themes);
                if (bonus != null) __result = Append(___frame, __result, "buyer_bonus_tag", bonus);
            }
        }

        // The negotiated demand modifier is independent of budget. Vanilla alone handles
        // over-budget checkout; perfume, events and other native modifiers remain separate.
        internal static void ApplyQuote(GameItem item, int delta)
        {
            ClearQuote(item);
            if (delta == 0) return;
            var label = ExpansionMod.L(delta > 0 ? "buyer_quote_tip" : "buyer_quote_offtheme");
            var feature = new ItemFeature(ItemFeature.FeatureType.TemporarySelling)
                { identifier = QuoteCategory, category = QuoteCategory, isFeatureMatch = true, useCondition = false, isExposable = false };
            item.AddItemFeature(feature.SetValueStage(ItemFeature.ValueStage.Final).SetPublicDisplay(label).SetActualDisplay(label)
                .SetPreExposedValueMod(delta, true).SetExposedValueMod(delta));
        }

        private static void ClearQuote(GameItem item)
        {
            if (IsTape(item) && item.FindItemFeatureByCategory(QuoteCategory) != null)
                item.RemoveFeatureByCategory(QuoteCategory);
        }
    }
}
