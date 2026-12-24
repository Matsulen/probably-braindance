using System;
using System.Linq;
using HarmonyLib;

namespace BraindanceExpansion
{
    // The physical case and discs are the collection. Persist only the collector's visits.
    internal static class CinemaCollector
    {
        private const string Id = ExpansionMod.Id + ".cinema_collector";
        private const string Data = "cinema_collector_v1";
        private const string UnclaimedGold = "gold:";
        private static WeakReference<GameItem>? unclaimed;
        private const string Gift = "gift", Pending = "pending", Collecting = "collecting", Offer = "offer", Done = "done";
        private static readonly BiancaRewards.PortraitBinding Portrait =
            new BiancaRewards.PortraitBinding("bd-cinema-collector", Id + ".portrait", "femaleUpper1");
        private static bool enabled;
        private static ModLog? log;
        private static bool Ready => enabled && PlayerStore.HasInstance && EmporiumEntry.Instance != null;
        private static string Read() => ModHelper.GetModData(ExpansionMod.Id, Data, "");
        private static bool Write(string stage)
        {
            ModHelper.SetModData(ExpansionMod.Id, Data, stage);
            return Read() == stage;
        }

        internal static void Enable(ModLog? logger)
        {
            if (enabled) return;
            enabled = true;
            log = logger;
            ModHook.OnModAssetsLoaded += Load;
            ModHook.OnGoingSleepEarly += Schedule;
            ModHook.OnGoingSleepEarly += BeforeCounterClear;
            ModHook.OnLeavingStoreEarly += BeforeCounterClear;
            ModHook.OnReturningStoreLate += RestoreGold;
            ModHook.OnShutterOpenedEarly += RestoreGold;
            ModHook.OnGenerateCustomerVeryLate += Queue;
        }

        private static void Load(LoadedMod mod)
        {
            if (mod.Manifest.ID == ExpansionMod.Id) Portrait.Load(mod);
        }

        internal static void Disable()
        {
            if (!enabled) return;
            enabled = false;
            ModHook.OnModAssetsLoaded -= Load;
            Portrait.Clear();
            ModHook.OnGoingSleepEarly -= Schedule;
            ModHook.OnGoingSleepEarly -= BeforeCounterClear;
            ModHook.OnLeavingStoreEarly -= BeforeCounterClear;
            ModHook.OnReturningStoreLate -= RestoreGold;
            ModHook.OnShutterOpenedEarly -= RestoreGold;
            if (unclaimed != null && unclaimed.TryGetTarget(out var item)) item.onSlotAddItemFunc -= Taken;
            unclaimed = null;
            ModHook.OnGenerateCustomerVeryLate -= Queue;
            log = null;
        }

        // The native checkout marks each single or wholesale purchase as owned here.
        // Record the first acquisition even if this exact original leaves the shop before night.
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
        private static class FirstPurchase
        {
            private static void Postfix(PlayerStore __instance, GameItem __0)
            {
                if (!enabled || __0 == null || __0.identifier != ExpansionMod.MasterId || !Ready ||
                    !ReferenceEquals(__instance, PlayerStore.Instance)) return;
                try
                {
                    if (Read() == "" && GeneralHelper.IsItemOwned(__0) && CinemaCollectionCase.OriginalId(__0) != null)
                        Write(Pending);
                }
                catch (Exception ex) { log?.Warning("Collector purchase check deferred: " + ex); }
            }
        }

        private static bool IsCase(GameItem? item) => item != null && item.identifier == CinemaCollectionCase.Id &&
            item.unitCount == 1 && GeneralHelper.IsItemOwned(item);

        // EndNight runs this before the following day's customer generation. This also
        // handles original discs already present in a save from before the case existed.
        private static void Schedule()
        {
            if (!Ready) return;
            try
            {
                string stage = Read();
                if (stage != "" && stage != Gift && stage != Pending && stage != Collecting && stage != Offer) return;
                var shop = EmporiumEntry.Instance;
                var owned = shop.GetAllOwnedItems(false, true);
                bool hasCase = false, hasOriginal = false;
                foreach (var item in owned.Concat(HiddenStashHelper.GetParkedItems()))
                {
                    if (IsCase(item) && !CinemaCollectionCase.OnOutsideCounter(item))
                    {
                        hasCase = true;
                        if (CinemaCollectionCase.IsComplete(item))
                        {
                            if (stage != Offer) Write(Offer);
                            return;
                        }
                    }
                    else if (stage == "" && !hasOriginal && item != null && item.identifier == ExpansionMod.MasterId &&
                        GeneralHelper.IsItemOwned(item) && CinemaCollectionCase.OriginalId(item) != null)
                        hasOriginal = true;
                }
                if (hasCase || stage == Offer)
                {
                    if (stage != Collecting) Write(Collecting);
                }
                else if (stage == Pending || hasOriginal) Write(Gift);
            }
            catch (Exception ex) { log?.Warning("Collector schedule postponed: " + ex); }
        }

        private static void Queue(StoreClientManager manager)
        {
            if (!Ready || manager == null || !ReferenceEquals(manager, PlayerStore.Instance.storeClientManager)) return;
            try
            {
                string stage = Read();
                if ((stage != Gift && stage != Offer) ||
                    PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()?.identifier == Id ||
                    manager.GetClientStack().Exists(c => c.identifier == Id)) return;

                var client = new StoreClient
                {
                    identifier = Id, displayName = ExpansionMod.L("collector_name"),
                    spriteName = Portrait.SpriteKey(),
                    clientFaction = StoreClient.FACTION_UPPER, clientIntent = StoreClient.ClientIntent.DIALOGUE,
                    cooldown = 0, dismissable = true
                };
                ModHelper.SetClientSource(client, ExpansionMod.Id);
                client.mainDialogue = new Dialogue();
                if (stage == Gift) ConfigureGift(client);
                else ConfigureOffer(client);
                client.AddBasicDialog();
                client.CompleteClientCreation(false);
                client.bubbleColor = "upper";
                // A visitor still in the queue must not prevent closing the shop.
                client.OnArrival += () => client.dismissable = false;
                manager.TryAddClient(client, noDuplicate: true);
            }
            catch (Exception ex) { log?.Warning("Collector visit postponed: " + ex); }
        }

        private static bool Current(StoreClient client) => Ready &&
            ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client);

        private static void Leave(StoreClient client)
        {
            if (Current(client)) PlayerStore.Instance.DismissCurrentClient(callNextWhenPossible: false);
        }

        private static void ConfigureGift(StoreClient client)
        {
            var delivery = client.mainDialogue.Append(client.displayName, ExpansionMod.L("collector_intro")).NextDialogue();
            string given = ExpansionMod.L("collector_give");
            delivery.ResolveOnStart(client.displayName, given, () =>
            {
                try
                {
                    if (Current(client) && Read() == Gift && Give()) return given;
                }
                catch (Exception ex) { log?.Warning("Collector gift postponed: " + ex); }
                return ExpansionMod.L("collector_full");
            }, last => last.SetEndAction(() => Leave(client)));
        }

        // The outer counter is temporary and is cleared by vanilla on sleep/exit.
        // Like BetterFeel's card, only a claimed case advances the collector's stage.
        private static bool Give()
        {
            var shop = EmporiumEntry.Instance;
            var front = shop.frontInvinvElement;
            if (shop.GetAllOwnedItems(false, true).Exists(i => IsCase(i) && !CinemaCollectionCase.OnOutsideCounter(i)) ||
                HiddenStashHelper.GetParkedItems().Exists(IsCase))
                return Write(Collecting);
            if (front == null) return false;
            if (front.childItems.Exists(IsCase)) return true;

            var item = ModHelper.SpawnItem(CinemaCollectionCase.Id);
            if (item == null) return false;
            try
            {
                if (item.identifier != CinemaCollectionCase.Id || item.contentWindow == null) return false;
                var store = PlayerStore.Instance;
                string run = store.runID;
                void Claimed(GameItem moved, GameInventory destination, SlotMarker slot)
                {
                    if (!ReferenceEquals(moved, item) || ReferenceEquals(destination, front) ||
                        !Ready || !ReferenceEquals(store, PlayerStore.Instance) || run != store.runID ||
                        !ReferenceEquals(shop, EmporiumEntry.Instance)) return;
                    if (!IsCase(moved) || !SafeOwnedPlacement.InSavedCustody(shop, moved)) return;
                    if (Read() == Gift && !Write(Collecting)) return;
                    moved.onSlotAddItemFunc -= Claimed;
                }
                item.onSlotAddItemFunc += Claimed;

                return PlaceGiftOutside(shop, item);
            }
            finally { if (item.parentInventory == null) item.Destroy(); }
        }

        // Bypass only this new case's normal outer-counter ban during native placement.
        // Restore its original filter even if the counter rejects the gift.
        private static bool PlaceGiftOutside(EmporiumEntry shop, GameItem item)
        {
            var front = shop.frontInvinvElement;
            if (front == null || item.identifier != CinemaCollectionCase.Id || item.parentInventory != null) return false;
            var filter = item.mayInventoryAddItemFunc;
            try
            {
                item.mayInventoryAddItemFunc = (candidate, destination) =>
                    (ReferenceEquals(candidate, item) && ReferenceEquals(destination, front)) ||
                    (filter?.Invoke(candidate, destination) ?? true);
                return SafeOwnedPlacement.TryPlaceOutside(shop, item);
            }
            finally { item.mayInventoryAddItemFunc = filter; }
        }

        private static bool Presented(GameItem item) => IsCase(item) && item.parentInventory != null &&
            ReferenceEquals(item.parentInventory, EmporiumEntry.Instance.backInvinvElement) &&
            CinemaCollectionCase.IsComplete(item);

        private static void ConfigureOffer(StoreClient client)
        {
            int price = Balance.Int("collector.set_price", 50000, 1, 1000000, "超梦收藏家收购全套院线原盘及收藏盒的一次性报价（信用点）");
            string name = client.displayName;
            var request = client.mainDialogue.Append(name, ExpansionMod.L("collector_return"));
            bool finished = false, started = false, shown = false;
            bool Live() => !finished && Current(client) && Read() == Offer;

            void Choice(Dialogue menu, string key, string answer, Func<bool> act)
            {
                string label = key == "collector_sell" ? ExpansionMod.L(key, price) : ExpansionMod.L(key);
                var spoken = new Dialogue().SetText("PLAYER", label);
                var reply = spoken.NextDialogue();
                menu.AddChoice(DirectoryMaster.Item("$", true), label, "", spoken, () =>
                {
                    if (!Live()) return;
                    finished = true;
                    bool ok = false;
                    try { ok = act(); }
                    catch (Exception ex) { log?.Warning("Collector transaction postponed: " + ex); }
                    reply.Append(name, ExpansionMod.L(ok ? answer : "collector_retry")).SetEndAction(() => Leave(client));
                }, Live);
            }
            void Decline(Dialogue menu) => Choice(menu, "collector_keep", "collector_declined", () => Write(Done));
            void Quote(Dialogue page, GameItem item)
            {
                var menu = page.Append(name, ExpansionMod.L("collector_offer", price));
                Choice(menu, "collector_sell", "collector_sold", () => Sell(item, price));
                Decline(menu);
            }
            request.SetStartAction(() =>
            {
                if (started || !Live()) return;
                started = true;
                var presented = EmporiumEntry.Instance.backInvinvElement.childItems.Find(Presented);
                if (presented != null)
                {
                    Quote(request.NextDialogue(), presented);
                    return;
                }
                Choice(request, "collector_later", "collector_retry", () => Write(Collecting));
                Decline(request);
                void Placed(GameItem item)
                {
                    if (shown || !Live() || !Presented(item)) return;
                    var ui = DialogUIManager.Instance;
                    if (ui == null || !ReferenceEquals(ui.GetCurrentDialog(), request)) return;
                    var quote = new Dialogue();
                    Quote(quote, item);
                    shown = true;
                    ui.HideChoiceBubble();
                    if (ui.StartDialogue(quote, true)) client.onItemAddedToCounters -= Placed;
                    else shown = false;
                }
                client.onItemAddedToCounters += Placed;
                client.OnDismiss += () => client.onItemAddedToCounters -= Placed;
            });
        }

        // Like Wilde's card, an owned disc survives DismissCurrentClient. The unclaimed
        // gift needs protection when ClearFrontInv destroys even owned items at night or on exit.
        private static void Taken(GameItem item, GameInventory destination, SlotMarker _)
        {
            // A move between cells of the same counter also fires the native add callback.
            if (ReferenceEquals(destination, EmporiumEntry.Instance?.frontInvinvElement)) return;
            item.onSlotAddItemFunc -= Taken;
            if (unclaimed != null && unclaimed.TryGetTarget(out var tracked) && ReferenceEquals(item, tracked))
                unclaimed = null;
        }

        private static void BeforeCounterClear()
        {
            if (unclaimed == null || !unclaimed.TryGetTarget(out var item)) return;
            unclaimed = null;
            item.onSlotAddItemFunc -= Taken;
            try
            {
                if (!Ready || !ReferenceEquals(item.parentInventory, EmporiumEntry.Instance.frontInvinvElement) ||
                    !GeneralHelper.IsItemOwned(item) || Read() != Done) return;
                var tape = ExpansionMod.ReadTape(item);
                if (tape?.Content.Release != CinemaRelease.Gold) return;
                var shop = EmporiumEntry.Instance;
                // If neither permanent surface has space, retain the exact v7 physical and recording IDs.
                if (!Write(UnclaimedGold + tape.Encode())) return;
                GraphUtils.TryAcceptAll(shop.backInvinvElement, item, 1);
                if (ReferenceEquals(item.parentInventory, shop.frontInvinvElement))
                    GraphUtils.TryAcceptAll(shop.invElement, item, 1);
                if (SafeOwnedPlacement.InSavedCustody(shop, item)) Write(Done);
            }
            catch (Exception ex) { log?.Warning("Collector disc storage postponed: " + ex); }
        }

        private static void RestoreGold()
        {
            if (!Ready) return;
            try
            {
                string state = Read();
                if (!state.StartsWith(UnclaimedGold, StringComparison.Ordinal)) return;
                string payload = state.Substring(UnclaimedGold.Length);
                var tape = Tape.Read(payload);
                if (tape?.Content.Release != CinemaRelease.Gold) return;
                var shop = EmporiumEntry.Instance;
                bool Matches(GameItem i) => i.identifier == ExpansionMod.MasterId && i.ReadTagString(ExpansionMod.TapeTag) == payload;
                if (shop.GetAllOwnedItems(false, true).Exists(Matches) || HiddenStashHelper.GetParkedItems().Exists(Matches))
                {
                    Write(Done);
                    return;
                }
                var disc = ModHelper.SpawnItem(ExpansionMod.MasterId);
                if (disc == null || disc.parentInventory != null) return;
                try
                {
                    ExpansionMod.WriteTape(disc, tape);
                    if (Matches(disc) && SafeOwnedPlacement.TryPlaceStarterGift(shop, disc)) Write(Done);
                }
                finally { if (disc.parentInventory == null) disc.Destroy(); }
            }
            catch (Exception ex) { log?.Warning("Collector disc delivery postponed: " + ex); }
        }

        // This direct payment bypasses SoldItem.TrackItem. Only advance the supplier
        // ledger once, after the wallet confirms the bundle price. No per-disc income.
        private static bool ConfirmSale(Guid[] discs, int before, int after, int price)
        {
            if (price <= 0 || !TapeMarketRules.CreditAcknowledged(before, after, price)) return false;
            try
            {
                if (StoreStation.Instance != null && BetterFeelBatchTracking.TryRead(out var batch))
                {
                    int day = StoreStation.GetDayCounter();
                    var next = batch;
                    foreach (var id in discs) next = next.RecordCashSale(id, day, price);
                    BetterFeelBatchTracking.Change(batch, next);
                }
            }
            catch (Exception ex)
            {
                // Payment has committed. Never return a second filled case to the player.
                log?.Warning("Could not record collector sale in first batch: " + ex);
            }
            return true;
        }

        private static bool Sell(GameItem item, int price)
        {
            var store = PlayerStore.Instance;
            int before = store.GetCash();
            if (price <= 0 || !TapeMarketRules.CreditFits(before, price) || Read() != Offer ||
                !Presented(item) || ItemPinHelper.IsPinned(item) || !item.MayRemove() || item.MaxNumRemove() < 1)
                return false;

            var counter = item.parentInventory;
            GameItem? reward = null;
            bool sold = false, staged = false;
            try
            {
                var gift = ModHelper.SpawnItem(ExpansionMod.MasterId);
                if (gift == null || gift.parentInventory != null) return false;
                reward = gift;
                var raw = ExpansionMod.ReadTape(reward);
                if (reward.identifier != ExpansionMod.MasterId || raw?.Role != TapeRole.Raw) return false;
                ExpansionMod.WriteTape(reward, Tape.GoldEdition(raw.Instance, Guid.NewGuid(), raw.Complexity));
                if (ExpansionMod.ReadTape(reward)?.Content.Release != CinemaRelease.Gold) return false;

                // A full bag is fine: removing the 3x3 case frees space for the 2x1 bonus.
                // Keep the original object and its entire storage graph alive until payment succeeds.
                if (!counter.Expel(item) || item.parentInventory != null || !IsCase(item) ||
                    !CinemaCollectionCase.IsComplete(item) || Read() != Offer || store.GetCash() != before) return false;
                if (!SafeOwnedPlacement.TryPlaceStoryReward(EmporiumEntry.Instance, reward) ||
                    !GeneralHelper.IsItemOwned(reward)) return false;
                var discs = CinemaCollectionCase.SaleContents(item);
                if (discs == null || Read() != Offer || store.GetCash() != before) return false;
                staged = true;
                if (!Write(Done)) return false;
                // ModCash(false) only credits the wallet. A third-party postfix may throw afterwards.
                try { ModHelper.AddCredit(price, false); }
                catch (Exception) when (TapeMarketRules.CreditAcknowledged(before, store.GetCash(), price)) { }
                sold = ConfirmSale(discs, before, store.GetCash(), price);
                if (sold && ReferenceEquals(reward.parentInventory, EmporiumEntry.Instance.frontInvinvElement))
                {
                    unclaimed = new WeakReference<GameItem>(reward);
                    reward.onSlotAddItemFunc += Taken;
                }
                return sold;
            }
            finally
            {
                if (sold)
                {
                    item.Destroy();
                    try { EmporiumAudioPlayer.Instance?.PlayRegister(); }
                    catch (Exception) { /* Optional sound after settlement. */ }
                }
                else
                {
                    // Free the reserved counter space before returning the same filled case.
                    try { reward?.Destroy(); }
                    finally
                    {
                        try { if (staged && Read() == Done) Write(Collecting); }
                        finally { if (item.parentInventory == null) counter.UncheckedAccept(item); }
                    }
                }
            }
        }
    }
}
