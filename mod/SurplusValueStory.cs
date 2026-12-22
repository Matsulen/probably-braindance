using System;
using System.Linq;
using Newtonsoft.Json;
using Portrait = BraindanceExpansion.BiancaRewards.PortraitBinding;

namespace BraindanceExpansion
{
    internal static class SurplusValueStory
    {
        private const string Data = "surplus_value_v1";
        private const string Prefix = ExpansionMod.Id + ".surplus_value.";
        private static readonly Portrait Mia = new Portrait("bd-surplus-value-mia", Prefix + "mia", "femaleUpper1");
        private static readonly Portrait Socket = new Portrait("bd-surplus-value-mia-socket", Prefix + "socket", "femaleUpper1");
        private static readonly Portrait Sister = new Portrait("bd-upper-actor-6", Prefix + "sister", "femaleUpper1");
        private static readonly Portrait Nails = new Portrait("bd-surplus-value-nail", Prefix + "nails", "maleBM3");
        private static readonly Portrait[] Art = { Mia, Socket, Sister, Nails };
        private static bool enabled, handling, warned, warnedEvidence;
        private static WeakReference<GameItem>? unclaimedCore;
        private static ModLog? log;
        private static bool Ready => enabled && PlayerStore.HasInstance && StoreStation.Instance != null;
        private static int Today => StoreStation.GetDayCounter();

        internal static void Enable(ModLog? logger)
        {
            if (enabled) return;
            enabled = true;
            log = logger;
            ModHook.OnModAssetsLoaded += Load;
            ModHook.OnGameLoadedEarly += Restore;
            ModHook.OnNewGameStarted += NewGame;
            ModHook.OnGenerateCustomerVeryLate += Queue;
            ModHook.OnLeavingStoreEarly += BeforeCounterClear;
            ModHook.OnGoingSleepEarly += BeforeCounterClear;
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            ModHook.OnModAssetsLoaded -= Load;
            ModHook.OnGameLoadedEarly -= Restore;
            ModHook.OnNewGameStarted -= NewGame;
            ModHook.OnGenerateCustomerVeryLate -= Queue;
            ModHook.OnLeavingStoreEarly -= BeforeCounterClear;
            ModHook.OnGoingSleepEarly -= BeforeCounterClear;
            Reset();
            foreach (var art in Art) art.Clear();
            log = null;
        }
        private static void Load(LoadedMod mod)
        {
            if (mod.Manifest.ID == ExpansionMod.Id) foreach (var art in Art) art.Load(mod);
        }
        private static void NewGame(string _) => Reset();
        private static void Restore()
        {
            Reset();
            // PlayerStore restores mod data before decoding items and their machine jobs.
            if (PlayerStore.HasInstance) Tape.SurplusValueRecordingId = ReadData()?.Torture ?? Guid.Empty;
        }

        private static void Reset()
        {
            Tape.SurplusValueRecordingId = Guid.Empty;
            warned = warnedEvidence = false;
            ForgetCore();
            SurplusValueAppraisal.Reset();
        }

        internal static void WarnEvidenceFallback()
        {
            if (warnedEvidence) return;
            warnedEvidence = true;
            log?.Warning("Surplus Value: no black theme meets the native alarm threshold. " +
                "Using level 2 for the first evidence disc of visit 12 only.");
        }

        // ClearFrontInv destroys even owned items. Only track Mia's actual handoff
        // this session, never infer a missing reward from a completed old save.
        internal static void TrackCore(GameItem item)
        {
            ForgetCore();
            unclaimedCore = new WeakReference<GameItem>(item);
            item.onSlotAddItemFunc += CoreMoved;
        }

        private static void ForgetCore()
        {
            if (unclaimedCore != null && unclaimedCore.TryGetTarget(out var item))
                item.onSlotAddItemFunc -= CoreMoved;
            unclaimedCore = null;
        }

        private static void CoreMoved(GameItem item, GameInventory _, SlotMarker __)
        {
            if (unclaimedCore == null || !unclaimedCore.TryGetTarget(out var core) ||
                !ReferenceEquals(core, item)) return;
            var shop = EmporiumEntry.Instance;
            if (shop != null && SafeOwnedPlacement.InSavedCustody(shop, item)) ForgetCore();
        }

        private static void BeforeCounterClear()
        {
            if (unclaimedCore == null) return;
            unclaimedCore.TryGetTarget(out var core);
            ForgetCore();
            if (core == null) return;
            try
            {
                var shop = EmporiumEntry.Instance;
                if (shop == null || !ReferenceEquals(core.parentInventory, shop.frontInvinvElement)) return;
                var s = Read();
                if (s == null || s.Scene != 0 || !SurplusValueReturn.IsGift(core, s.Gift)) return;
                try
                {
                    GraphUtils.TryAcceptAll(shop.backInvinvElement, core, 1);
                    if (ReferenceEquals(core.parentInventory, shop.frontInvinvElement))
                        GraphUtils.TryAcceptAll(shop.invElement, core, 1);
                    if (!ReferenceEquals(core.parentInventory, shop.frontInvinvElement)) return;
                }
                catch (Exception ex)
                {
                    // Expel can detach the item before an inventory callback throws.
                    // A callback after successful placement must not grant it twice.
                    log?.Warning("Surplus Value gift transfer interrupted: " + ex);
                    if (core.parentInventory != null && !ReferenceEquals(core.parentInventory, shop.frontInvinvElement)) return;
                }
                // Reuse the same pending gift if both destinations were full.
                s.Scene = 32;
                s.Due = Today + 1;
                Write(s);
            }
            catch (Exception ex) { log?.Warning("Surplus Value gift storage deferred: " + ex); }
        }

        private static SurplusValueState? Read() => Ready ? ReadData() : null;

        private static SurplusValueState? ReadData()
        {
            var raw = ModHelper.GetModData(ExpansionMod.Id, Data, "");
            // Read pre-rename test saves only until the first normal write under the new key.
            if (string.IsNullOrEmpty(raw)) raw = ModHelper.GetModData(ExpansionMod.Id, "first_hand_v1", "");
            if (string.IsNullOrEmpty(raw)) return new SurplusValueState();
            try
            {
                var s = JsonConvert.DeserializeObject<SurplusValueState>(raw);
                if (s != null && s.Valid() && (s.Scene != 5 || SurplusValueRecording.ValidOrder(s.Order))) return s;
            }
            catch (JsonException) { }
            if (!warned) log?.Warning("Surplus Value: invalid saved progress. Preserving the original entry and pausing visits.");
            warned = true;
            return null; // Never recreate a paid order or an already collected reward on a corrupt save.
        }

        private static void Write(SurplusValueState state) =>
            ModHelper.SetModData(ExpansionMod.Id, Data, JsonConvert.SerializeObject(state));

        internal static bool IsCurrent(StoreClient client) => Ready &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);

        private static void Queue(StoreClientManager manager)
        {
            if (!Ready || handling || manager == null || !ReferenceEquals(manager, PlayerStore.Instance.storeClientManager)) return;
            handling = true;
            try
            {
                int day = Today;
                var s = Read();
                if (s == null || s.Scene == 0) return;
                if (s.Due == 0)
                {
                    if (!s.CanRoll(day) || !(CashOnlyEditorService.ApprenticeUnlocked || CashOnlyEditorService.EditorUnlocked) ||
                        EmporiumEntry.Instance?.showcaseElement?.childItems?.Any(i => i != null &&
                            i.identifier == BuybackRules.SignId && GeneralHelper.IsItemOwned(i)) != true) return;
#if BRAINDANCE_SURPLUS_VALUE_LOCAL
                    if (s.Roll(day, 0)) Write(s);
#else
                    if (s.Roll(day, UnityEngine.Random.Range(0, 100))) Write(s);
#endif
                }
                if (!s.CanVisit(day) ||
                    PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == Prefix + "visit" ||
                    manager.GetClientStack().Exists(c => c.identifier == Prefix + "visit")) return;
                // The original shutter flow distributes the newspaper after customer generation.
                // A refused event remains due without another lottery roll or a premature visit.
                if (s.NeedsOpening)
                {
                    if (s.TryOpen(day, PublishOpening)) Write(s);
                    return;
                }
                // Native queues are rebuilt each morning. A successfully displayed
                // batch must not be reissued if another event interrupted dismissal.
                if (s.Listed > 0)
                {
                    if (!s.RecoverListing(day)) return;
                    Write(s);
                    if (!s.CanVisit(day)) return;
                }
#if BRAINDANCE_SURPLUS_VALUE_LOCAL
                // Bring only this story visitor to the front. Native filters still apply.
                if (StoreClientManager.IsClientOnCooldown(Prefix + "visit")) return;
                if (s.BringForward(day)) Write(s);
                manager.AddNextClient(Make(s));
#else
                manager.TryAddClient(Make(s), noDuplicate: true);
#endif
            }
            catch (Exception ex) { log?.Warning("Surplus Value visit postponed: " + ex); }
            finally { handling = false; }
        }

        // The owned master can stay on the front counter after Mia leaves.
        // Only the exact outstanding order can be completed by a later pickup.
        internal static void CollectMaster(string order)
        {
            var s = Read();
            if (s?.Scene == 5 && s.Order == order && s.Advance(5, Today)) Write(s);
        }

        private static StoreClient Make(SurplusValueState initial)
        {
            int scene = initial.Scene;
            bool sister = scene == 20 || scene == 22;
            bool dealer = scene == 8 || scene == 9 || scene == 12 || scene == 21 || scene == 23;
            string id = Prefix + "visit";
            StoreClient client = null!;
            SurplusValueState? Current()
            {
                var s = IsCurrent(client) ? Read() : null;
                return s != null && s.Scene == scene && s.Due == initial.Due ? s : null;
            }
            bool Finish(bool yes = false, bool arrest = false)
            {
                var s = Current();
                if (s == null || !s.Advance(scene, Today, yes, arrest)) return false;
                Write(s);
                if (scene == 21 || (arrest && s.Scene == 31)) Publish(s.Scene == 31);
                return true;
            }
            bool Reserve(string order)
            {
                var s = Current();
                if (s == null || !SurplusValueRecording.TryGetFee(order, out int fee) || !s.Advance(4, Today, true)) return false;
                s.Order = order;
                return CashCommit.TryPay(PlayerStore.Instance, fee, (Data, JsonConvert.SerializeObject(s)));
            }
            void Stopped()
            {
                var s = Current();
                if (s == null || scene != 12) return;
                s.Stopped = true;
                Write(s);
            }

            if (scene == 10)
            {
                client = SurplusValueOfficer.Create(id, item =>
                {
                    if (!GeneralHelper.IsItemOwned(item) || !ContrabandHelper.IsContraband(item)) return false;
                    var tape = ExpansionMod.ReadTape(item);
                    return tape != null && BlackLampRules.IsBlackOffer(tape) && initial.Discs.Contains(tape.Recording);
                }, item => Current()?.Recognized == true && initial.Torture != Guid.Empty &&
                    ExpansionMod.ReadTape(item)?.Recording == initial.Torture, named => Finish(named));
                ModHelper.SetClientSource(client, ExpansionMod.Id);
                return client;
            }
            client = new StoreClient
            {
                identifier = id,
                displayName = SurplusValueText.L(dealer ? "nails" : sister || scene < 3 ? "resident" : "mia"),
                spriteName = (dealer ? Nails : sister ? Sister : scene == 31 ? Socket : Mia).SpriteKey(),
                clientFaction = dealer ? StoreClient.FACTION_CRIME : StoreClient.FACTION_LOWER,
                clientIntent = StoreClient.ClientIntent.DIALOGUE,
                mainDialogue = new Dialogue(), cooldown = 0, dismissable = false
            };
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            if (dealer) SurplusValueSeller.Configure(client, scene, initial.Informed, initial.Discount,
                accepted => Finish(accepted), () => Finish(arrest: true), initial.Stopped, Stopped);
            else if (scene == 4 || scene == 5)
                SurplusValueRecording.Configure(client, scene, initial.Order, Reserve, () => Finish());
            else if (scene == 6) SurplusValueAppraisal.Configure(client, () => Finish());
            else if (scene == 31 || scene == 32)
                SurplusValueReturn.Configure(client, scene, initial.Hand, initial.Gift, accepted => Finish(accepted));
            else SurplusValueShopping.Configure(client, scene, () => Finish());
            client.CompleteClientCreation(false);
            // CanEndDay also examines waiting customers. Only lock a required
            // conversation once this visitor actually reaches the counter.
            if (!client.dismissable)
            {
                client.dismissable = true;
                client.OnArrival += () => client.dismissable = false;
            }
            return client;
        }

        private static StoreEvent News(string key, int priority)
        {
            var title = SurplusValueText.L(key);
            return new StoreEvent
            {
                identifier = Prefix + key, newsName = title, displayName = title,
                newsDescription = SurplusValueText.L(key + "_body"), duration = 1, importance = priority,
                eventArea = StoreEvent.EventArea.ALL, eventType = StoreEvent.EventType.COSMETIC
            };
        }

        private static bool PublishOpening()
        {
            var manager = StoreStation.Instance.storeEventManager;
            var warning = News("warning", 8);
            if (manager.GetActiveEvent(warning.identifier) == null)
                manager.ActivateEvent(warning, false, false);
            return manager.GetActiveEvent(warning.identifier) != null;
        }

        private static void Publish(bool rescued)
        {
            var news = News(rescued ? "rescue" : "missing", 4);
            StoreStation.Instance.storeEventManager.QueueFuturEvent(news, SurplusValueState.NewsDelay(rescued), false);
        }

        internal static GameItem[] SecondBatch()
        {
            var a = SurplusValueSeller.Disc(ConfirmedThemeCatalog.Find("torture"));
            var b = SurplusValueSeller.Disc(ConfirmedThemeCatalog.Find("near-death-experience"));
            var hand = SurplusValueAppraisal.MakeHand();
            if (a == null || b == null || hand == null)
            {
                a?.Destroy();
                b?.Destroy();
                hand?.Destroy();
                return Array.Empty<GameItem>();
            }
            hand.ModifyTag(SurplusValueReturn.HandTag, tag =>
            {
                tag.SetEnabled(true);
                tag.SetString(Guid.NewGuid().ToString("N"));
            });
            return new[] { a, b, hand };
        }

        internal static void CommitBatch(int scene, GameItem[] items)
        {
            var s = Read();
            if (s == null || s.Scene != scene || s.Listed != 0) return;
            var first = ExpansionMod.ReadTape(items[0]);
            var second = ExpansionMod.ReadTape(items[1]);
            if (first == null || second == null) return;
            if (scene == 9)
            {
                if (!Guid.TryParseExact(items[2].ReadTagString(SurplusValueReturn.HandTag), "N", out var hand)) return;
                s.Hand = hand;
                s.Torture = first.Recording;
            }
            s.Discs.Add(first.Recording);
            s.Discs.Add(second.Recording);
            s.Listed = Today;
            Write(s);
            if (scene == 9)
            {
                // The item was created before the full batch reached the counter.
                Tape.SurplusValueRecordingId = s.Torture;
                items[0].SetSpriteQuick(ExpansionMod.Id, SpriteKeys.SurplusValueDisc);
            }
        }

        internal static bool IsRecording(Guid id) => id != Guid.Empty && Read()?.Torture == id;
        internal static bool Recognize(Guid id)
        {
            var s = Read();
            if (id == Guid.Empty || s == null || s.Torture != id) return false;
            s.Recognized = true;
            Write(s);
            return true;
        }
    }
}
