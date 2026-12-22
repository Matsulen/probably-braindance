using System;
using System.Linq;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    internal sealed class BiancaState
    {
        public BiancaPhase Phase { get; set; }
        public int Due { get; set; }
        public int Films { get; set; }
        public string Theme { get; set; } = "";
        public string RewardId { get; set; } = "";
        public string[] Offers { get; set; } = Array.Empty<string>();
    }

    internal enum BiancaPhase { First, Retry, Delivery, Repeat, Thanks, Company, Farewell, End }

    internal static class BiancaStory
    {
        internal const string BiancaId = "braindance_expansion.bianca";
        private const string EmployeeId = "braindance_expansion.bianca_employee";
        private const string Data = "bianca_story_v1";
        private const string RewardTag = "braindance_expansion.bianca_pending_reward";
        private static int Investment => Balance.Int("bianca.investment", 5000, 1, 1000000, "每部超梦投资价格（信用点）");
        private static int FirstCashThreshold => Balance.Int("bianca.first_cash_threshold", 8000, 0, 10000000, "初访当天需严格超过的信用点数");
        private static int FirstVisitMaxDays => Balance.Int("bianca.first_visit_max_days", 7, 1, 365, "解锁后初访随机延期上限（天）");
        private static int ProductionDays => Balance.Int("bianca.production_days", 4, 1, 365, "投资后交片等待时间（天）");
        private static int RepeatDays => Balance.Int("bianca.repeat_days", 14, 1, 365, "复访再次邀约的间隔（天）");
        private static int InitialRetryDays => Balance.Int("bianca.initial_retry_days", 2, 1, 365, "首次表示没钱后再次上门的时间（天）");
        private static int FilmsRequired => Balance.Int("bianca.films_required", 3, 1, 99, "触发答谢需要完成拍摄的部数");
        private static int ThanksDelay => Balance.Int("bianca.thanks_delay_days", 2, 1, 365, "最后一次交片至答谢的间隔（天）");
        private static int CompanyDelay => Balance.Int("bianca.company_delay_days", 1, 1, 365, "答谢至公司上门的间隔（天）");
        private static int FarewellDelay => Balance.Int("bianca.farewell_delay_days", 1, 1, 365, "拒绝出卖比安卡至伪装来访的间隔（天）");
        private static int InformantReward => Balance.Int("bianca.informant_reward", 500, 0, 1000000, "向公司出卖比安卡的报酬（信用点）");
        private static int NewsDelay => Balance.Int("bianca.news_delay_days", 1, 1, 365, "支线结局与报道刊登之间的间隔（天）");
        private static int NewsDuration => Balance.Int("bianca.news_duration_days", 1, 1, 365, "两种支线结局报道持续时间（天）");
        private static readonly Func<StoreClient> Actor = () => Make(false);
        private static readonly Func<StoreClient> Employee = () => Make(true);
        private static bool enabled, handling;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Dialogue, object> InvestmentMenus = new System.Runtime.CompilerServices.ConditionalWeakTable<Dialogue, object>();
        internal static bool IsInvestmentMenu(Dialogue? d) => enabled && d != null && InvestmentMenus.TryGetValue(d, out _);
        private static ModLog? log;
        private static bool Ready => enabled && PlayerStore.HasInstance && StoreStation.Instance != null;
        private static int Today => StoreStation.GetDayCounter();

        internal static void Enable(ModLog? logger)
        {
            if (enabled) return;
            enabled = true;
            log = logger;
            BiancaSecurity.Enable();
            BiancaSecurity.Ended += EndViaSecurity;
            ModHook.OnGameLoadedEarly += Register;
            ModHook.OnGameLoadedLate += RestoreNewsType;
            ModHook.OnNewGameStarted += RegisterNew;
            ModHook.OnGenerateCustomerVeryLate += Queue;
            ModHook.OnShutterOpenedEarly += OnOpen;
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            BiancaSecurity.Ended -= EndViaSecurity;
            BiancaSecurity.Disable();
            BiancaFifthChoice.Release();
            ModHook.OnGameLoadedEarly -= Register;
            ModHook.OnGameLoadedLate -= RestoreNewsType;
            ModHook.OnNewGameStarted -= RegisterNew;
            ModHook.OnGenerateCustomerVeryLate -= Queue;
            ModHook.OnShutterOpenedEarly -= OnOpen;
            Bind(BiancaId, Actor, true);
            Bind(EmployeeId, Employee, true);
            log = null;
        }

        private static void RegisterNew(string _) => Register();
        private static void Register()
        {
            Bind(BiancaId, Actor, false);
            Bind(EmployeeId, Employee, false);
        }

        private static bool Bind(string id, Func<StoreClient> factory, bool remove)
        {
            var map = StoreClientListDict.storeClientDict;
            if (map == null) return false;
            if (map.TryGetValue(id, out var previous))
            {
                if (!ReferenceEquals(previous, factory)) return false;
                if (remove) map.Remove(id);
                return true;
            }
            if (remove) return false;
            map.Add(id, factory);
            return true;
        }

        private static BiancaState? Read()
        {
            var raw = ModHelper.GetModData(ExpansionMod.Id, Data, "");
            if (string.IsNullOrEmpty(raw)) return new BiancaState();
            try
            {
                var s = JsonConvert.DeserializeObject<BiancaState>(raw);
                if (s != null && Enum.IsDefined(typeof(BiancaPhase), s.Phase) &&
                    s.Due >= 0 && s.Films >= 0 && s.Films <= 99 && s.Offers != null && s.Theme != null && s.RewardId != null &&
                    (s.RewardId.Length == 0 || (IsReward(s.Phase) && Guid.TryParseExact(s.RewardId, "N", out var reward) && reward != Guid.Empty)))
                    return s;
            }
            catch (JsonException) { }
            return null;
        }

        private static void Write(BiancaState s) => ModHelper.SetModData(ExpansionMod.Id, Data, JsonConvert.SerializeObject(s));

        private static bool IsReward(BiancaPhase p) => p == BiancaPhase.Delivery || p == BiancaPhase.Thanks || p == BiancaPhase.Farewell;

        private static bool IsOffer(BiancaPhase p) => p == BiancaPhase.First || p == BiancaPhase.Retry || p == BiancaPhase.Repeat;

        private static void OnOpen()
        {
            if (Ready) Queue(PlayerStore.Instance.storeClientManager);
        }

        private static void Queue(StoreClientManager manager)
        {
            if (!Ready || manager == null || handling || !ReferenceEquals(manager, PlayerStore.Instance.storeClientManager)) return;
            try
            {
                var state = Read();
                if (state == null || state.Phase == BiancaPhase.End) return;
                if (state.Due == 0)
                {
#if BRAINDANCE_ACTORS
                    if (!ActorAppointments.UpperUnlocked) return;
#else
                    return;
#endif
                    state.Due = Today + UnityEngine.Random.Range(1, FirstVisitMaxDays + 1);
                    Write(state);
                }
                if (Today < state.Due || (state.Phase == BiancaPhase.First && PlayerStore.Instance.GetCash() <= FirstCashThreshold)) return;
                if (IsReward(state.Phase) && state.RewardId.Length != 0 && EmporiumEntry.Instance is { } shop &&
                    FindReward(shop, state.RewardId) is { } alreadyPlaced)
                {
                    if (SafeOwnedPlacement.InSavedCustody(shop, alreadyPlaced)) CompleteReward(state);
                    return; // Outside counter is ephemeral; do not replay while the marked reward is there.
                }
                string id = state.Phase == BiancaPhase.Company ? EmployeeId : BiancaId;
                if (PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == id ||
                    manager.GetClientStack().Exists(c => c.identifier == id)) return;
                if (IsOffer(state.Phase) && state.Offers.Length != 3)
                {
                    var topics = ConfirmedThemeCatalog.Ordinary().ToList();
                    if (topics.Count < 3) return;
                    state.Offers = new string[3];
                    for (int i = 0; i < 3; i++)
                    {
                        int index = UnityEngine.Random.Range(0, topics.Count);
                        state.Offers[i] = topics[index].Id;
                        topics.RemoveAt(index);
                    }
                    Write(state);
                }
                bool company = id == EmployeeId;
            if (Bind(id, company ? Employee : Actor, false)) manager.TryAddClient(Make(company, visit: true), noDuplicate: true);
            }
            catch (Exception e) { log?.Warning("Bianca story visitor not queued: " + e); }
        }

        private static StoreClient Make(bool company, bool visit = false)
        {
            var state = Read();
            var phase = state?.Phase ?? BiancaPhase.End;
            var client = new StoreClient
            {
                identifier = company ? EmployeeId : BiancaId,
                displayName = ExpansionMod.L(company ? "bianca_rep_name" : "bianca_name"),
                spriteName = company ? BiancaRewards.CorpSprite : BiancaRewards.ActorSprite(visit),
                clientFaction = StoreClient.FACTION_UPPER,
                clientIntent = StoreClient.ClientIntent.DIALOGUE,
                cooldown = 0,
                dismissable = false
            };
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            if (!company) BiancaSecurity.Prepare(client);
            var first = new Dialogue();
            client.mainDialogue = first;
            var name = client.displayName;
            if (state != null && company && phase == BiancaPhase.Company)
            {
                var menu = DialoguePages.Append(first, name, ExpansionMod.L("bianca_rep_intro"));
                Choice(menu, client, phase, "bianca_choice_report", "bianca_rep_report", () => CompanyAnswer(0));
                Choice(menu, client, phase, "bianca_choice_lie", "bianca_rep_lie", () => CompanyAnswer(1));
                Choice(menu, client, phase, "bianca_choice_refuse", "bianca_rep_refuse", () => CompanyAnswer(2));
            }
            else if (state != null && !company && IsOffer(phase) && state.Offers.Length == 3)
            {
                var menu = DialoguePages.Append(first, name, ExpansionMod.L(phase == BiancaPhase.First ? "bianca_intro" :
                    phase == BiancaPhase.Retry ? "bianca_retry" : "bianca_repeat"));
                InvestmentMenus.Add(menu, new object());
                foreach (var theme in state.Offers)
                {
                    var option = ConfirmedThemeCatalog.Find(theme);
                    if (option == null) continue;
                    var label = ExpansionMod.L("bianca_choice_theme", ExpansionMod.L("primary_theme_" + theme), Investment);
                    AddChoice(menu, client, phase, label, "bianca_paid", () => Invest(theme), () => PlayerStore.Instance.CanPay(Investment));
                }
                Choice(menu, client, phase, "bianca_choice_decline", "bianca_decline", () => Decline(false));
                bool defer = phase == BiancaPhase.First;
                Choice(menu, client, phase, "bianca_choice_no_money", defer ? "bianca_no_money" : "bianca_decline", () => Decline(defer));
            }
            else if (state != null && !company && IsReward(phase))
            {
                var key = phase == BiancaPhase.Delivery ? "bianca_delivery" : phase == BiancaPhase.Thanks ? "bianca_thanks" : "bianca_farewell";
                var last = DialoguePages.Append(first, name, ExpansionMod.L(key));
                last.SetEndAction(() =>
                {
                    if (Run(client, phase, () => GiveReward(phase))) Leave(client);
                    else if (Current(client, phase)) Leave(client); // full counter: story remains due on next opening
                });
            }
            else
            {
                first.SetText(name, "").SetEndAction(() => Leave(client));
            }
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            if (!company) client.bubbleColor = "upper";
            return client;
        }

        private static void Choice(Dialogue menu, StoreClient client, BiancaPhase phase, string label, string response, Func<bool> action) =>
            AddChoice(menu, client, phase, ExpansionMod.L(label), response, action, () => true);

        private static void AddChoice(Dialogue menu, StoreClient client, BiancaPhase phase, string label, string response,
            Func<bool> action, Func<bool> available)
        {
            var spoken = new Dialogue().SetText("PLAYER", label);
            var npc = spoken.NextDialogue();
            menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
            {
                bool ok = Run(client, phase, action);
                string reply = ok && response == "bianca_rep_report"
                    ? ExpansionMod.L(response, InformantReward)
                    : ExpansionMod.L(ok ? response : "actor_quote_no_charge");
                DialoguePages.Append(npc, client.displayName, reply)
                    .SetEndAction(() => Leave(client));
            }, () => Current(client, phase) && available());
        }

        private static bool Current(StoreClient client, BiancaPhase phase) => Ready &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client) && Read()?.Phase == phase;

        private static bool Run(StoreClient client, BiancaPhase phase, Func<bool> action)
        {
            if (handling || !Current(client, phase)) return false;
            handling = true;
            try { return action(); }
            catch (Exception e) { log?.Warning("Bianca story transition failed: " + e); return false; }
            finally { handling = false; }
        }

        private static void Leave(StoreClient client)
        {
            if (Ready && ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
        }

        private static void Advance(BiancaState s, BiancaPhase phase, int delay)
        {
            PrepareAdvance(s, phase, delay);
            Write(s);
        }

        private static void PrepareAdvance(BiancaState s, BiancaPhase phase, int delay)
        {
            s.Phase = phase;
            s.Due = Today + delay;
            s.Offers = Array.Empty<string>();
            s.RewardId = "";
            if (phase != BiancaPhase.Delivery) s.Theme = "";
        }

        private static bool Invest(string theme)
        {
            var s = Read();
            if (s == null || !IsOffer(s.Phase) || !s.Offers.Contains(theme) || !PlayerStore.Instance.CanPay(Investment)) return false;
            s.Theme = theme;
            PrepareAdvance(s, BiancaPhase.Delivery, ProductionDays);
            return CashCommit.TryPay(PlayerStore.Instance, Investment, (Data, JsonConvert.SerializeObject(s)));
        }

        private static bool Decline(bool defer)
        {
            var s = Read();
            if (s == null || !IsOffer(s.Phase)) return false;
            if (s.Phase == BiancaPhase.Repeat) Advance(s, BiancaPhase.Repeat, RepeatDays);
            else if (s.Phase == BiancaPhase.First && defer) Advance(s, BiancaPhase.Retry, InitialRetryDays);
            else
            {
                Advance(s, BiancaPhase.End, 0);
                Publish("death");
            }
            return true;
        }

        private static bool GiveReward(BiancaPhase phase)
        {
            var s = Read();
            var shop = EmporiumEntry.Instance;
            if (s == null || shop == null || s.Phase != phase || !IsReward(phase)) return false;
            if (s.RewardId.Length == 0)
            {
                s.RewardId = Guid.NewGuid().ToString("N");
                Write(s);
            }
            if (FindReward(shop, s.RewardId) is { } existing)
            {
                if (SafeOwnedPlacement.InSavedCustody(shop, existing)) CompleteReward(s);
                return true;
            }
            var item = phase == BiancaPhase.Delivery ? BiancaRewards.MakeTape(s.Theme, Guid.ParseExact(s.RewardId, "N")) :
                phase == BiancaPhase.Thanks ? BiancaRewards.MakeChip() : BiancaRewards.MakeCore();
            if (item == null) return false;
            try
            {
                string rewardId = s.RewardId;
                item.ModifyTag(RewardTag, tag => { tag.SetEnabled(true); tag.SetString(rewardId); });
                if (!SafeOwnedPlacement.TryPlaceStoryReward(shop, item))
                {
                    // Keep the same pending ID. A full shop must not consume the reward.
                    if (ReputationUIManager.Instance != null)
                        StoreUIManager.Instance?.Notify(ExpansionMod.L("bianca_reward_full"));
                    return false;
                }
                TrackReward(shop, item, phase, rewardId);
                return true;
            }
            finally { if (item.parentInventory == null) item.Destroy(); }
        }

        private static void TrackReward(EmporiumEntry shop, GameItem item, BiancaPhase phase, string rewardId)
        {
            bool SettleIfCollected()
            {
                if (!SafeOwnedPlacement.InSavedCustody(shop, item)) return false;
                var pending = Read();
                if (pending == null) return false;
                if (pending.Phase == phase && pending.RewardId == rewardId) CompleteReward(pending);
                return true; // An already settled or superseded reward needs no further callbacks.
            }

            // Direct placement in the bag or on the inner counter is already persistent.
            if (SettleIfCollected()) return;
            var store = PlayerStore.Instance;
            var run = store.runID;
            void OnMoved(GameItem moved, GameInventory _, SlotMarker __)
            {
                if (!ReferenceEquals(moved, item) || !Ready || !ReferenceEquals(PlayerStore.Instance, store) ||
                    store.runID != run || !ReferenceEquals(EmporiumEntry.Instance, shop)) return;
                if (SettleIfCollected()) item.onSlotAddItemFunc -= OnMoved;
            }
            item.onSlotAddItemFunc += OnMoved;
        }

        private static GameItem? FindReward(EmporiumEntry shop, string rewardId) =>
            shop.GetAllOwnedItems(false, true).FirstOrDefault(item => item != null && item.ReadTagString(RewardTag) == rewardId);

        private static void CompleteReward(BiancaState state)
        {
            if (state.Phase == BiancaPhase.Delivery)
            {
                state.Films = Math.Min(99, state.Films + 1);
                bool final = state.Films >= FilmsRequired;
                Advance(state, final ? BiancaPhase.Thanks : BiancaPhase.Repeat, final ? ThanksDelay : RepeatDays);
            }
            else if (state.Phase == BiancaPhase.Thanks) Advance(state, BiancaPhase.Company, CompanyDelay);
            else if (state.Phase == BiancaPhase.Farewell) Advance(state, BiancaPhase.End, 0);
        }

        private static bool CompanyAnswer(int choice)
        {
            var s = Read();
            if (s?.Phase != BiancaPhase.Company) return false;
            if (choice == 0)
            {
                if (!TapeMarketRules.CreditFits(PlayerStore.Instance.GetCash(), InformantReward)) return false;
                Advance(s, BiancaPhase.End, 0);
                ModHelper.AddCredit(InformantReward, false);
                Publish("company");
            }
            else Advance(s, BiancaPhase.Farewell, FarewellDelay);
            return true;
        }

        private static void EndViaSecurity()
        {
            if (!Ready) return;
            var state = Read();
            if (state != null && state.Phase != BiancaPhase.End) Advance(state, BiancaPhase.End, 0);
        }

        private const string NewsPrefix = BiancaId + ".news.";

        // Save files may contain either a queued or a published pre-fix article.
        // Keep the original text and schedule, and never touch economic news.
        private static void RestoreNewsType()
        {
            var manager = StoreStation.Instance?.storeEventManager;
            if (manager == null) return;
            void Restore(StoreEvent? news)
            {
                if (news != null && news.eventType == StoreEvent.EventType.NORMALE &&
                    (news.identifier == NewsPrefix + "company" || news.identifier == NewsPrefix + "death"))
                    news.eventType = StoreEvent.EventType.COSMETIC;
            }
            Restore(manager.GetActiveEvent(NewsPrefix + "company"));
            Restore(manager.GetActiveEvent(NewsPrefix + "death"));
            if (manager.futurEvents != null)
                foreach (var news in manager.futurEvents) Restore(news);
        }

        private static void Publish(string kind)
        {
            var title = ExpansionMod.L("bianca_news_" + kind + "_title");
            var news = new StoreEvent
            {
                identifier = NewsPrefix + kind, newsName = title, displayName = title,
                newsDescription = ExpansionMod.L("bianca_news_" + kind + "_body"), duration = NewsDuration, importance = 4,
                eventArea = StoreEvent.EventArea.ALL, eventType = StoreEvent.EventType.COSMETIC,
                addClientFromEventActionId = ""
            };
            StoreStation.Instance.storeEventManager.QueueFuturEvent(news, NewsDelay, false);
        }
    }
}
