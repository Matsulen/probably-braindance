using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal static partial class ActorAppointments
    {
        internal const string UpperId = "braindance_expansion.upper_actor_service_v1";
        internal const string DarkId = "braindance_expansion.dark_actor_service_v1";
        private const string UpperVisit = "braindance_expansion.upper_actor_visit";
        private const string DarkVisit = "braindance_expansion.dark_actor_visit";
        private static readonly Func<StoreClient> UpperFactory = () => BuildClient(ActorTier.Upper);
        private static readonly Func<StoreClient> DarkFactory = () => BuildClient(ActorTier.Dark);
        private static bool enabled;
        private static bool transacting;
        private static int upperQueue = -1, darkQueue = -1;
        private static int badUpperPortraitDay = -1, badDarkPortraitDay = -1;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            log = modLog;
            enabled = true;
            ActorPortraitPools.Enable(modLog);
            ModHook.OnGenerateCustomerVeryLate += Generate;
            ModHook.OnGameLoadedInit += Reset;
            ModHook.OnNewGameStarted += ResetNew;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGenerateCustomerVeryLate -= Generate;
            ModHook.OnGameLoadedInit -= Reset;
            ModHook.OnNewGameStarted -= ResetNew;
            RemoveFactory(UpperVisit, UpperFactory);
            RemoveFactory(DarkVisit, DarkFactory);
            ActorPortraitPools.Disable();
            log = null;
        }

        internal static bool Active => enabled && PlayerStore.HasInstance && StoreStation.Instance != null;
        internal static bool UpperUnlocked => Active && CashOnlyEditorService.ApprenticeUnlocked &&
            ModHelper.IsNetworkUpgradeUnlocked(UpperId);
        internal static bool DarkUnlocked => UpperUnlocked && ModHelper.IsNetworkUpgradeUnlocked(DarkId);
        internal static bool Unlocked(ActorTier tier) => tier == ActorTier.Upper ? UpperUnlocked : DarkUnlocked;

        private static void ResetNew(string ignored) => Reset();
        private static void Reset() { upperQueue = darkQueue = badUpperPortraitDay = badDarkPortraitDay = -1; transacting = false; }

        private static string LastPaidKey(ActorTier tier) => tier == ActorTier.Upper ? "actor_upper_booked_day" : "actor_dark_booked_day";
        private static string ClientId(ActorTier tier) => tier == ActorTier.Upper ? UpperVisit : DarkVisit;
        internal static string Title(ActorTier tier) =>
            ExpansionMod.L(tier == ActorTier.Upper ? "actor_upper_visit" : "actor_dark_visit");

        private static int LastPaid(ActorTier tier) => ModHelper.GetModDataInt(ExpansionMod.Id, LastPaidKey(tier), -1);
        private static string FirstDayKey(ActorTier tier) => tier == ActorTier.Upper
            ? "actor_upper_first_unlock_day" : "actor_dark_first_unlock_day";
        private static int FirstDay(ActorTier tier) => ModHelper.GetModDataInt(ExpansionMod.Id, FirstDayKey(tier), -1);
        private static bool FirstPending(ActorTier tier) => FirstDay(tier) >= 0 &&
            string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id, ContractKey(tier), ""));

        internal static void ScheduleFirst(ActorTier tier)
        {
            // Only a new unlock schedules the complimentary visit, not loading an already unlocked save.
            if (Active && FirstDay(tier) < 0 && LastPaid(tier) < 0 &&
                string.IsNullOrEmpty(ModHelper.GetModData(ExpansionMod.Id, ContractKey(tier), "")))
                ModHelper.SetModDataInt(ExpansionMod.Id, FirstDayKey(tier), StoreStation.GetDayCounter());
        }

        private static int LastBooking(ActorTier tier) => Math.Max(LastPaid(tier), FirstDay(tier));
        private static bool HasRecordingTopics(ActorTier tier) =>
            tier == ActorTier.Dark ? ConfirmedThemeCatalog.Black().Length >= 3 : ConfirmedThemeCatalog.HasUpperTopics;

        internal static ActorNightAvailability NightAvailability(ActorTier tier)
        {
            if (!Unlocked(tier)) return default;
            string stored = ModHelper.GetModData(ExpansionMod.Id, ContractKey(tier), "");
            var contract = ActorContract.Read(stored, ConfirmedThemeCatalog.Find);
            bool unreadable = !string.IsNullOrEmpty(stored) && (contract == null || contract.Tier != tier);
            return ActorNightAvailability.For(tier, true, HasRecordingTopics(tier), unreadable,
                FirstPending(tier) ? ActorContractState.AwaitingChoice : contract?.State, StoreStation.GetDayCounter(), LastBooking(tier));
        }

        internal static int CooldownLeft(ActorTier tier) =>
            EditorServiceRules.CooldownRemaining(StoreStation.GetDayCounter(), LastBooking(tier), ActorContract.BookingInterval(tier));

        internal static bool CanBook(ActorTier tier) =>
            !transacting && NightAvailability(tier).IsReady &&
            PlayerStore.Instance.CanPay(ActorContract.BookingCost(tier));

        // Called by the night UI only on actual EndNight after its opt-in. Never saves/advances time.
        internal static bool BookConfirmedNight(ActorTier tier)
        {
            if (!CanBook(tier)) return false;
            int today = StoreStation.GetDayCounter();
            var store = PlayerStore.Instance;
            var order = CreateOrder(tier, today, store.GetCash(), LastBooking(tier), sponsored: false);
            if (order == null) return false;
            transacting = true;
            try
            {
                if (!CashCommit.TryPay(store, ActorContract.BookingCost(tier),
                    (ContractKey(tier), order.Encode()),
                    (LastPaidKey(tier), today.ToString(System.Globalization.CultureInfo.InvariantCulture)))) return false;
                ActorPortraitPools.Remember(order);
                return true;
            }
            finally { transacting = false; }
        }

        private static ActorContract? CreateOrder(ActorTier tier, int day, int cash, int lastBooking, bool sponsored)
        {
            if (!TryDrawThemes(tier, n => UnityEngine.Random.Range(0, n), out var rows))
                return null;
            var choices = Array.ConvertAll(rows, p => new ActorOption(p.Id,
                p.SampleBase(UnityEngine.Random.Range(0, p.SamplingCount))));
            var orderId = Guid.NewGuid();
            return ActorContract.StartNew(orderId, tier, day, lastBooking, cash,
                Unlocked(tier), true, false, choices, ActorPortraitPools.RollForBooking(tier, orderId, Read(tier)), sponsored);
        }

        private static void Generate(StoreClientManager manager)
        {
            if (!Active) return;
            MaybeQueue(manager, ActorTier.Upper, UpperFactory, ref upperQueue);
            MaybeQueue(manager, ActorTier.Dark, DarkFactory, ref darkQueue);
        }

        private static void MaybeQueue(StoreClientManager manager, ActorTier tier, Func<StoreClient> factory, ref int queued)
        {
            if (!Unlocked(tier)) return;
            int today = StoreStation.GetDayCounter();
            if (FirstPending(tier) && today > FirstDay(tier))
            {
                var first = CreateOrder(tier, FirstDay(tier), 0, -1, sponsored: true);
                if (first == null) return;
                Write(first);
                ActorPortraitPools.Remember(first);
            }
            var contract = Read(tier);
            if (contract == null || contract.Tier != tier || today < contract.Due || queued == today ||
                (contract.State != ActorContractState.AwaitingChoice && contract.State != ActorContractState.AwaitingDelivery)) return;
            if (contract.State == ActorContractState.AwaitingDelivery && EmporiumEntry.Instance is { } shop && (object)shop != null &&
                FindPresentMaster(shop, contract.Id, out bool onFront))
            {
                if (!onFront) Write(contract.MarkDelivered(true));
                return;
            }
            var id = ClientId(tier);
            var index = StoreClientListDict.storeClientDict;
            if (index == null || (index.TryGetValue(id, out var existing) && !ReferenceEquals(factory, existing))) return;
            index[id] = factory;
            if (PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == id ||
                manager.GetClientStack().Exists(other => other.identifier == id)) return;
            // A missing SpriteDict key would make the native renderer choose a random scav
            // independently on each visit. Leave the paid visit pending instead.
            var portrait = ActorPortraitPools.ForContract(contract, tier);
            var actorSprite = ResolvePortrait(portrait);
            if (actorSprite == null)
            {
                int lastWarning = tier == ActorTier.Upper ? badUpperPortraitDay : badDarkPortraitDay;
                if (lastWarning != today)
                {
                    if (tier == ActorTier.Upper) badUpperPortraitDay = today;
                    else badDarkPortraitDay = today;
                    log?.Warning("Braindance actor visit remains pending: no registered sprite for " + portrait);
                }
                return;
            }
#if BRAINDANCE_QA
            log?.Log($"[BD QA] ACTOR PORTRAIT enqueue day={today} tier={tier} phase={contract.State} " +
                $"contract={contract.Id:N} alias={portrait} resolved={actorSprite.name}");
#endif
            manager.TryAddClient(factory(), noDuplicate: true);
            queued = today;
        }

        private static void RemoveFactory(string id, Func<StoreClient> own)
        {
            var index = StoreClientListDict.storeClientDict;
            if (index != null && index.TryGetValue(id, out var found) && ReferenceEquals(found, own)) index.Remove(id);
        }

        private static UnityEngine.Sprite? ResolvePortrait(string key)
        {
            var registry = SpriteDict.Instance;
            return registry != null && registry.spriteDictionary != null &&
                registry.spriteDictionary.TryGetValue(key, out var sprite) && sprite != null ? sprite : null;
        }

        private static StoreClient BuildClient(ActorTier tier)
        {
            var contract = Read(tier);
            var client = new StoreClient
            {
                identifier = ClientId(tier),
                displayName = Title(tier),
                spriteName = ActorPortraitPools.ForContract(contract, tier),
                clientFaction = tier == ActorTier.Upper ? StoreClient.FACTION_UPPER : StoreClient.FACTION_CRIME,
                dismissable = true
            };
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            var key = contract?.State == ActorContractState.AwaitingDelivery ? "actor_delivery_greeting" : "actor_greeting";
            client.mainDialogue = new Dialogue();
            var greeting = client.mainDialogue.Append(client.displayName, ExpansionMod.L(key));
            if (contract?.State == ActorContractState.AwaitingChoice)
            {
                if (contract.Sponsored)
                {
                    greeting = greeting.NextDialogue().Append(client.displayName, ExpansionMod.L("actor_first_sponsored"));
                    client.OnDismiss += () =>
                    {
                        var latest = Read(tier);
                        if (latest?.Id == contract.Id && latest.State == ActorContractState.AwaitingChoice)
                        {
                            var declined = latest.Decline(StoreStation.GetDayCounter());
                            if (declined != null) Write(declined);
                        }
                    };
                }
                AddRecordingChoices(greeting, client, contract);
            }
            else if (contract?.State == ActorContractState.AwaitingDelivery)
            {
                client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
                AddDeliveryDialogue(greeting, client, contract);
            }
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

#if BRAINDANCE_QA
        internal static void InspectProof(ModLog log, PlayerStore store)
        {
            log.Log("[BD QA] ACTORS " + DescribeForQa());
            var queue = store.storeClientManager?.GetClientStack();
            var present = store.currentClientInstance?.GetClientBlueprint()?.identifier;
            var owned = EmporiumEntry.Instance?.GetAllOwnedItems(false, true);
            foreach (var tier in new[] { ActorTier.Upper, ActorTier.Dark })
            {
                var id = ClientId(tier);
                bool queued = queue?.Exists(candidate => candidate != null && candidate.identifier == id) == true;
                var contract = Read(tier);
                log.Log($"[BD QA] ACTOR QUEUE tier={tier} queued={queued} current={present == id} " +
                    $"queuedAttemptDay={(tier == ActorTier.Upper ? upperQueue : darkQueue)}");
                if (contract == null) continue;
                var portrait = ActorPortraitPools.ForContract(contract, tier);
                var sprite = ResolvePortrait(portrait);
                var shown = present == id ? StoreClientMono.Instance?.image?.sprite : null;
                var renderAlias = present == id ? store.currentClientInstance?.GetClientBlueprint()?.spriteName : null;
                log.Log($"[BD QA] ACTOR PORTRAIT inspect tier={tier} phase={contract.State} contract={contract.Id:N} " +
                    $"alias={portrait} resolved={sprite?.name ?? "-"} liveAlias={renderAlias ?? "-"} " +
                    $"rendered={shown?.name ?? "-"} matched={(shown != null && sprite != null && shown == sprite)}");

                log.Log($"[BD QA] ACTOR CONTRACT tier={tier} id={contract.Id:N} state={contract.State} due={contract.Due} " +
                    $"options={string.Join(" / ", contract.Options.Select((o, i) => o.Theme + ":" + o.RolledBase + "->" + contract.Quote(i, contract.PlanExtras(i, ConfirmedThemeCatalog.Find(o.Theme)?.IsBlack == true))))} " +
                    $"selected={contract.Selected?.Theme ?? "-"} extras={string.Join(",", contract.ExtraIds)}");
                if (owned == null) continue;
                foreach (var item in owned)
                {
                    if (item == null || item.identifier != ExpansionMod.MasterId) continue;
                    var tape = ExpansionMod.ReadTape(item);
                    if (tape?.Instance != contract.Id) continue;
                    log.Log($"[BD QA] ACTOR TAPE tier={tier} id={tape.Instance:N} role={tape.Role} " +
                        $"theme={tape.Content.PrimaryTheme} recordedBase={tape.Content.RecordedPrimaryBase} " +
                        $"black={tape.Content.IsBlack} level={tape.Content.EffectiveContrabandLevel} " +
                        $"nativeContraband={ContrabandHelper.IsContraband(item)} edits={tape.Content.Edits} " +
                        $"extras={string.Join(",", tape.Content.ExtraContent)}");
                }
            }
        }

        internal static string DescribeForQa()
        {
            if (!Active) return "actors=no-store";
            string TierState(ActorTier tier)
            {
                var record = Read(tier);
                return $"{tier} unlocked={Unlocked(tier)} last={LastPaid(tier)} " +
                    $"cooldown={CooldownLeft(tier)} contract={record?.State.ToString() ?? "-"} " +
                    $"due={record?.Due ?? -1} selected={record?.Selected?.Theme ?? "-"} price={(record != null && record.SelectedIndex >= 0 ? record.Quote(record.SelectedIndex, record.ExtraIds) : 0)}";
            }
            return TierState(ActorTier.Upper) + "; " + TierState(ActorTier.Dark);
        }
#endif

        private static void AddDeliveryDialogue(Dialogue first, StoreClient client, ActorContract contract)
        {
            string greeting = ExpansionMod.L("actor_delivering");
            first.NextDialogue().ResolveOnStart(client.displayName, greeting, () =>
            {
                var result = DeliverToFront(client, contract);
                if (result == Delivery.Ready) return greeting;
                string key = result == Delivery.FrontFull ? "actor_delivery_front_full" :
                    result == Delivery.Collected ? "actor_delivery_already_collected" : "actor_delivery_later";
                return ExpansionMod.L(key);
            }, last => LeaveAfterFinalPage(last, client));
        }

        private static Delivery DeliverToFront(StoreClient client, ActorContract contract)
        {
            if (!IsCurrent(client, contract, ActorContractState.AwaitingDelivery) || contract.Selected == null)
                return Delivery.Pending;
            var theme = ConfirmedThemeCatalog.Find(contract.Selected.Theme);
            if (theme == null) return Delivery.Pending;
            void Collected()
            {
                var latest = Read(contract.Tier);
                if (latest?.Id == contract.Id && latest.State == ActorContractState.AwaitingDelivery)
                    Write(latest.MarkDelivered(true));
            }
            return PlacePaidMaster(contract.Id, () => contract.BuildDelivery(StoreStation.GetDayCounter(), theme,
                TrialTuning.StarterComplexity, contract.ExtraIds.Contains("heavy-gore")), Collected);
        }
    }
}
