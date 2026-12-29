using HarmonyLib;
using System.Linq;
using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class EditorCommerce
    {
        internal const string ReferralId = CashOnlyEditorService.EditorId;
        private const string RetiredId = "braindance_expansion.retired_editor";
        private const string LastFulfilledDay = "editor_vendor_last_offer_day";
        private const string GreetedKey = "editor_vendor_greeted_v1";
        private const string FirstDueDay = "editor_vendor_first_due_day_v1";
        private static readonly Func<StoreClient> RetiredFactory = MakeRetired;
        // New game builds expose the native sign. Older supported builds may not.
        private static bool NativeRetirementSignAvailable =>
            AccessTools.TypeByName("OutOfStockSignHelper")!=null &&
            AccessTools.TypeByName("OutOfStockSignHelper+Merchant")!=null;
        internal static void RegisterRetiredSign()
        { if(NativeRetirementSignAvailable) RetirementSign.Register(); }
        internal static void UnregisterRetiredSign()
        { if(NativeRetirementSignAvailable) RetirementSign.Unregister(); }
        internal static bool IsRetiredTurnedAway()=>NativeRetirementSignAvailable && RetirementSign.TurnedAway();
        // Isolate the new API in non-inlined methods so older game assemblies can
        // still load EditorCommerce and run its ordinary merchant scheduling.
        private static class RetirementSign
        {
            private static readonly OutOfStockSignHelper.Merchant Entry=new OutOfStockSignHelper.Merchant
            {
                id=RetiredId, weekday=4, name=()=>ExpansionMod.L("retired_editor_name"),
                isUnlocked=()=>CashOnlyEditorService.EditorUnlocked
            };
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static void Register()
            { if(!OutOfStockSignHelper.Merchants.Any(m=>m.id==RetiredId)) OutOfStockSignHelper.Merchants.Add(Entry); }
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static void Unregister()=>OutOfStockSignHelper.Merchants.Remove(Entry);
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static bool TurnedAway()=>OutOfStockSignHelper.IsTurnedAway(RetiredId);
        }
        private static ModLog? log;
        private static bool enabled;
        private static int queuedDay = -1;
        private static WeakReference<List<GameItem>>? lastJacksonStockSnapshot;
        private static bool placingJackson;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            ResetForRun();
            RegisterRetiredSign();
            ModHook.OnPlaceInventorInventoryItemLate += OnJacksonStock;
            ModHook.OnGameLoadedInit += ResetForRun;
            ModHook.OnNewGameStarted += ResetNewGame;
            ModHook.OnGenerateCustomerVeryLate += TryQueueRetired;
            ModHook.OnNetworkUpgradeUnlocked += RecordReferralUnlock;
        }

        internal static void Disable()
        {
            enabled = false;
            UnregisterRetiredSign();
            ModHook.OnPlaceInventorInventoryItemLate -= OnJacksonStock;
            ModHook.OnGameLoadedInit -= ResetForRun;
            ModHook.OnNewGameStarted -= ResetNewGame;
            ModHook.OnGenerateCustomerVeryLate -= TryQueueRetired;
            ModHook.OnNetworkUpgradeUnlocked -= RecordReferralUnlock;
            ResetForRun();
            var clientDirectory = StoreClientListDict.storeClientDict;
            if (clientDirectory != null && clientDirectory.TryGetValue(RetiredId, out var registered) &&
                ReferenceEquals(registered, RetiredFactory)) clientDirectory.Remove(RetiredId);
            log = null;
        }

        private static void ResetNewGame(string ignored) => ResetForRun();

        private static void ResetForRun()
        {
            queuedDay = -1;
            lastJacksonStockSnapshot = null;
        }

        // In newer builds both inventor callbacks receive the result of this same
        // native query. Bind once without creating a hard dependency on it in 1.0.1.5.
        private static readonly Func<List<GameItem>>? OwnedWithStash = BindOwnedWithStash();

        private static Func<List<GameItem>>? BindOwnedWithStash()
        {
            var method = typeof(HiddenStashHelper).GetMethod("GetAllOwnedItemsWithStash",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(List<GameItem>)) return null;
            return (Func<List<GameItem>>)Delegate.CreateDelegate(typeof(Func<List<GameItem>>), method);
        }

        private static List<GameItem> IncludeLegacyStash(List<GameItem> owned)
        {
            var parked = HiddenStashHelper.GetParkedItems();
            if (parked.Count == 0) return owned;
            // The inventor callback shares its list with other subscribers.
            var all = new List<GameItem>(owned.Count + parked.Count);
            all.AddRange(owned);
            all.AddRange(parked);
            return all;
        }

        private static void OnJacksonStock(List<GameItem> owned)
        {
            if (!enabled || placingJackson || !PlayerStore.HasInstance) return;
            // The same native hook covers in-store dialogue and belowground pre-stocking.
            // The latter intentionally runs before the Jackson client is bound.
            if (lastJacksonStockSnapshot != null && lastJacksonStockSnapshot.TryGetTarget(out var prior) &&
                ReferenceEquals(prior, owned)) return;
            lastJacksonStockSnapshot = new WeakReference<List<GameItem>>(owned);
            placingJackson = true;
            try
            {
                var store = PlayerStore.Instance;
                if (CashOnlyEditorService.ApprenticeUnlocked)
                    Offer(store, EditorCommerceRules.AutoRoughCut);
                if (!CashOnlyEditorService.EditorUnlocked) return;
                int roll = UnityEngine.Random.Range(0, 100);
                bool licensed = CashOnlyEditorService.CopyLicenseUnlocked;
                if (OwnedWithStash == null) owned = IncludeLegacyStash(owned);
                bool needsCopier = licensed && !owned.Exists(IsOwnedCopier);
                bool needsPrinter = !owned.Exists(IsOwnedPrinter);
                var batch = EditorCommerceRules.JacksonBatch(roll, n => UnityEngine.Random.Range(0, n), licensed);
                bool copierListed = needsCopier && Offer(store, EditorCommerceRules.Machines[0]);
                bool printerListed = needsPrinter && Offer(store, EditorCommerceRules.ShellPrinterStock);
                int covered = CoveredBasics(owned);
                foreach (var product in EditorCommerceRules.Essentials)
                    if ((covered & EditorCommerceRules.EssentialBit(product.Id)) == 0)
                        Offer(store, product);
                // An essential already offered above still occupies its original random draw.
                foreach (var listing in batch)
                {
                    if ((copierListed && listing.Id == ExpansionMod.MachineId) ||
                        (printerListed && listing.Id == EditorCommerceRules.ShellPrinterId)) continue;
                    int bit = EditorCommerceRules.EssentialBit(listing.Id);
                    if (bit == 0 || (covered & bit) != 0) Offer(store, listing);
                }
                if (UnityEngine.Random.Range(0, 100) < EditorCommerceRules.ProgrammableChance)
                    Offer(store, EditorCommerceRules.Programmable);
            }
            finally { placingJackson = false; }
        }

        private static bool IsOwnedCopier(GameItem? item) => item != null &&
            item.identifier == ExpansionMod.MachineId && GeneralHelper.IsItemEffectivelyOwned(item);

        internal static bool IsOwnedPrinter(GameItem? item) => item != null &&
            item.identifier == EditorCommerceRules.ShellPrinterId && GeneralHelper.IsItemEffectivelyOwned(item);

        private const string BoughtKey = "editor_basic_chips_bought_v1";
        private static int Bought => ModHelper.GetModDataInt(ExpansionMod.Id, BoughtKey, 0);

        // Only the doctor remembers purchases. The retired editor checks current ownership.
        private static int CoveredBasics(List<GameItem> owned)
        {
            int before = Bought, bought = before, held = 0;
            void Observe(GameItem item)
            {
                if (item == null) return;
                int bit = EditorCommerceRules.EssentialBit(item.identifier);
                if (bit == 0 && item.identifier != EditorCommerceRules.ProgramId) return;
                if (!GeneralHelper.IsItemEffectivelyOwned(item)) return;
                if (bit == 0)
                {
                    foreach (var id in ProgrammableEditChip.Memory(item))
                        held |= EditorCommerceRules.EssentialBit(id);
                    return;
                }
                held |= bit;
                // Preserve older receipts without mistaking a starter gift for a sale.
                if (item.IsTag("BOUGHT_PRICE_TAG")) bought |= bit;
            }
            foreach (var item in owned) Observe(item);
            if (bought != before) ModHelper.SetModDataInt(ExpansionMod.Id, BoughtKey, bought);
            return bought | held;
        }

        // Shared by counter purchases, buy-all and wholesale. Merely viewing or moving stock never pays.
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
        private static class RememberPurchase
        {
            private static void Postfix(PlayerStore __instance, GameItem __0, int __1)
            {
                if (!enabled || __0 == null || __1 <= 0) return;
                int bit = EditorCommerceRules.EssentialBit(__0.identifier);
                if (bit == 0 || !PlayerStore.HasInstance || !ReferenceEquals(__instance, PlayerStore.Instance) ||
                    !GeneralHelper.IsItemOwned(__0) || !__0.IsTag("BOUGHT_PRICE_TAG")) return;
                int previous = Bought;
                if ((previous & bit) == 0) ModHelper.SetModDataInt(ExpansionMod.Id, BoughtKey, previous | bit);
            }
        }

        private static int LastOfferDay() => ModHelper.GetModDataInt(ExpansionMod.Id, LastFulfilledDay, -1);
        private static int FirstVisitDue() => ModHelper.GetModDataInt(ExpansionMod.Id, FirstDueDay, -1);

        private static void RecordReferralUnlock(string upgradeId)
        {
            if (!enabled || upgradeId != ReferralId || !CashOnlyEditorService.EditorUnlocked ||
                !PlayerStore.HasInstance || StoreStation.Instance == null) return;
            int previous = FirstVisitDue();
            int due = EditorCommerceRules.RetiredFirstDueOnUnlock(StoreStation.GetDayCounter(), previous, LastOfferDay());
            if (due != previous) ModHelper.SetModDataInt(ExpansionMod.Id, FirstDueDay, due);
        }

        private static void TryQueueRetired(StoreClientManager manager)
        {
            if (!enabled || !CashOnlyEditorService.EditorUnlocked || !PlayerStore.HasInstance ||
                StoreStation.Instance == null || manager == null) return;
            var store = PlayerStore.Instance;
            int day = StoreStation.GetDayCounter();
            int lastOffer = LastOfferDay();
            int previous = FirstVisitDue();
            int due = EditorCommerceRules.RetiredFirstDueOnOpening(day, previous, lastOffer);
            if (due != previous) ModHelper.SetModDataInt(ExpansionMod.Id, FirstDueDay, due);
            // The native client queue is transient; a reload can rebuild it until stock is actually offered.
            bool currentOrQueued = queuedDay == day ||
                store.currentClientInstance?.GetClientBlueprint()?.identifier == RetiredId ||
                manager.GetClientStack().Exists(candidate => candidate != null && candidate.identifier == RetiredId);
            if (!EditorCommerceRules.MayQueueRetired(true, day, due, lastOffer, currentOrQueued) || IsRetiredTurnedAway()) return;
            var directory = StoreClientListDict.storeClientDict;
            if (directory == null) return;
            if (directory.TryGetValue(RetiredId, out var found))
            {
                if (!ReferenceEquals(found, RetiredFactory)) return;
            }
            else directory.Add(RetiredId, RetiredFactory);

            var candidateClient = RetiredFactory();
            manager.TryAddClient(candidateClient, noDuplicate: true);
            if (manager.GetClientStack().Exists(candidate => ReferenceEquals(candidate, candidateClient)))
                queuedDay = day;
        }

        private static HashSet<string> AvailableChips(List<GameItem> items)
        {
            var available = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (item == null || item.unitCount <= 0) continue;
                if (item.identifier == EditorCommerceRules.ProgramId)
                {
                    if (!ProgrammableEditChip.Usable(item)) continue;
                    foreach (var id in ProgrammableEditChip.Memory(item))
                        if (ProgrammableEditChip.Recipe(id) != null) available.Add(id);
                }
                else if (EditorCommerceRules.TryGetChip(item.identifier, out _) && GeneralHelper.IsItemEffectivelyOwned(item))
                    available.Add(item.identifier);
            }
            return available;
        }

        private static StoreClient MakeRetired()
        {
            // Do not make items or mutate state from a client-blueprint factory.
            var client = new StoreClient
            {
                identifier = RetiredId,
                displayName = ExpansionMod.L("retired_editor_name"),
#if BRAINDANCE_ACTORS
                spriteName = ActorPortraitPools.ForRetiredEditor(),
#else
                spriteName = "maleScav3",
#endif
                clientFaction = StoreClient.FACTION_LOWER,
                dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            // Vanilla retired merchants register this difficulty-controlled buying feature.
            client.clientItemFeatureBuying.Add("premiumBuy15");
            ModHelper.SetClientSource(client, ExpansionMod.Id);
            var offered = false;
            client.mainDialogue = new Dialogue();
            bool firstVisit = LastOfferDay() < 0 && ModHelper.GetModDataInt(ExpansionMod.Id, GreetedKey, 0) == 0;
            var sales = client.mainDialogue;
            if (firstVisit)
            {
                sales.Append(client.displayName, ExpansionMod.L("retired_editor_greet"));
                sales.SetStartAction(() =>
                {
                    if (PlayerStore.HasInstance && ReferenceEquals(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint(), client))
                        ModHelper.SetModDataInt(ExpansionMod.Id, GreetedKey, 1);
                });
                sales = sales.NextDialogue();
            }
            sales.Append(client.displayName, ExpansionMod.L("retired_editor_offer"))
                .SetEndAction(() =>
                {
                    if (offered || !enabled || !CashOnlyEditorService.EditorUnlocked || !PlayerStore.HasInstance ||
                        StoreStation.Instance == null) return;
                    var store = PlayerStore.Instance;
                    if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return;
                    int day = StoreStation.GetDayCounter();
                    if (!EditorCommerceRules.CanOfferRetired(true, day, FirstVisitDue(), LastOfferDay())) return;
                    offered = true;
                    ModHelper.SetModDataInt(ExpansionMod.Id, GreetedKey, 1);
                    bool fulfilled = false;
                    // Prioritize the guaranteed content reader before the larger random chip assortment.
                    var shop = EmporiumEntry.Instance;
                    var available = shop == null ? null : AvailableChips(
                        OwnedWithStash?.Invoke() ?? IncludeLegacyStash(shop.GetAllOwnedItems(false, true)));
                    var stock = EditorCommerceRules.RetiredStock(n => UnityEngine.Random.Range(0, n),
                        CashOnlyEditorService.CopyLicenseUnlocked, available);
                    foreach (var listing in new[] { RentalAppraiser.Listing }.Concat(stock).Append(BraindanceStorage.Listing))
                    {
                        if (Offer(store, listing) && !fulfilled)
                        {
                            ModHelper.SetModDataInt(ExpansionMod.Id, LastFulfilledDay, day);
                            fulfilled = true;
                        }
                    }
                    // Early saves received denoise instead. Also allow replacing a lost reusable chip.
                    if (CashOnlyEditorService.ApprenticeUnlocked && available != null &&
                        !available.Contains(EditorCommerceRules.RoughCutChipId))
                        Offer(store, EditorCommerceRules.RoughCutStarter);
                    // Keep this guaranteed machine outside the shared Jackson pool and visit cooldown.
                    var cutter = SpawnRoughCutter();
                    if (cutter != null && !store.TryAddDirectSellingItemToTable(cutter))
                        log?.Log("Braindance rough cutter could not be placed in the vendor's stock.");
                    OfferComputeModules(store, retired: true);
                    // Like CreateRetiredChemist, always offer the guide last. Only the original stock sets the cooldown.
                    EditorHandbook.Offer(store, log);
                    client.OnIntroduced();
                });
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        internal static GameItem? SpawnRoughCutter()
        {
            var item = ModHelper.SpawnItem(EditorServiceRules.RoughCutterId);
            if (item == null || item.parentInventory != null) return null;
            // A missing native factory returns a dummy bearing the requested ID.
            if (item.identifier == EditorServiceRules.RoughCutterId && item.unitCount == 1 && item.contentWindow != null)
                return item;
            item.Destroy();
            log?.Warning("Braindance rough cutter is missing its machine window.");
            return null;
        }

        // Match the independent chem_module offers on each native supplier's shelf.
        internal static void OfferComputeModules(PlayerStore store, bool retired)
        {
            var module = EditorCommerceRules.ComputeModule;
            if (retired || (NetworkUpgrade.IsJackson2Unlocked() && RNG.Roll(50))) Offer(store, module);
            if ((retired || NetworkUpgrade.IsJackson1Unlocked()) && RNG.Roll(50)) Offer(store, module);
            if (RNG.Roll(50)) Offer(store, module);
            if (RNG.Roll(25)) Offer(store, module);
        }

        internal static bool Offer(PlayerStore store, EditorStockProduct product)
        {
            bool offered = store.TryAddDirectSellingItemToTable(product.Id);
            if (!offered) log?.Log("Braindance supplier table had no space for " + product.Id + ".");
            return offered;
        }

        internal static void ApplyPrice(GameItem item, int price)
        {
            item.SetValue(price);
            item.unitBaseValue = price;
        }
    }
}
