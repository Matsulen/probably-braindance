using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static class BuybackSign
    {
        private const string ShowcaseType = "braindance_expansion.ordinary_supplier_sign";
        private const string PreviewPortrait = "maleLower4";
        private static readonly string[] PitchVariants = { "", "_home", "_used" };
        private static readonly Func<StoreClient> SupplierFactory = CreateSupplier;
        private static bool enabled;
        private static bool listingSign;
        private static bool reportedConflict;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            enabled = true;
            log = modLog;
            reportedConflict = false;
            ModHook.OnPlaceInventorInventoryItemLate += PlaceJacksonStock;
            ModHook.OnGameLoadedLate += RegisterSupplier;
            ModHook.OnNewGameStarted += RegisterSupplierOnNewGame;
            ModHook.OnGenerateCustomerVeryLate += QueueSignGuestFallback;
#if BRAINDANCE_ACTORS
            FactionRoughCut.Enable();
#endif
            RegisterSupplier();
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnPlaceInventorInventoryItemLate -= PlaceJacksonStock;
            ModHook.OnGameLoadedLate -= RegisterSupplier;
            ModHook.OnNewGameStarted -= RegisterSupplierOnNewGame;
            ModHook.OnGenerateCustomerVeryLate -= QueueSignGuestFallback;
#if BRAINDANCE_ACTORS
            FactionRoughCut.Disable();
#endif
            var directory = StoreClientListDict.storeClientDict;
            if (directory != null && directory.TryGetValue(BuybackRules.SupplierId, out var factory) &&
                ReferenceEquals(factory, SupplierFactory)) directory.Remove(BuybackRules.SupplierId);
            CustomerRoughCut.Unregister();
            log = null;
        }

        internal static GameItem CreateItem()
        {
            var item = ItemDirectory.CreateEmptyItem(BuybackRules.SignId);
            item.name = ExpansionMod.L("buyback_sign_name");
            item.shortDescription = ExpansionMod.L("buyback_sign_desc");
            item.SetSpriteAndShapeFromMod(ExpansionMod.Id, BuybackRules.SpriteKey);
            InventoryArt.SetNewFootprint(item, BuybackRules.Width, BuybackRules.Height);
            item.SetValue(BuybackRules.TrialSignBaseValue);
            item.unitBaseValue = BuybackRules.TrialSignBaseValue;
            item.EnableTag(GeneralHelper.IMPORTANT_TAG);
            ShowcaseHelper.InitShowcaseSpecialItem(item, ShowcaseType);
            item.onLoaded += saved =>
            {
                // Saved copies may still carry the old dynamic sprite or prior base price.
                saved.SetSpriteQuick(ExpansionMod.Id, BuybackRules.SpriteKey);
                EditorCommerce.ApplyPrice(saved, BuybackRules.TrialSignBaseValue);
            };
            return item;
        }

        private static void RegisterSupplierOnNewGame(string ignored) => RegisterSupplier();

        private static void RegisterSupplier()
        {
            missedDay = -1;
            TryRegisterSupplier();
            if (enabled) CustomerRoughCut.Register();
        }

        private static bool TryRegisterSupplier()
        {
            var directory = StoreClientListDict.storeClientDict;
            if (!enabled || directory == null) return false;
            if (directory.TryGetValue(BuybackRules.SupplierId, out var found))
            {
                if (ReferenceEquals(found, SupplierFactory)) return true;
                if (!reportedConflict)
                {
                    reportedConflict = true;
                    log?.Warning("Braindance sign supplier ID already in use; supplier prediction not added.");
                }
                return false;
            }
            directory.Add(BuybackRules.SupplierId, SupplierFactory);
            return true;
        }

        private static void PlaceJacksonStock(List<GameItem> owned)
        {
            if (!enabled || listingSign || !PlayerStore.HasInstance) return;
            var ownedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in owned)
                if (item != null) ownedIds.Add(item.identifier);
            bool listed = ContainsSign(EmporiumEntry.Instance?.GetCountersItems(), ownedOnly: false);
            if (!BuybackRules.ShouldStock(ownedIds.Contains(BuybackRules.SignId), listed)) return;
            listingSign = true;
            try
            {
                // Same check, game stock placement, price modifiers and payment as the household sign.
                StoreClientList.AddIfNotOwn(BuybackRules.SignId, ownedIds);
            }
            finally { listingSign = false; }
        }

        private static bool ContainsSign(List<GameItem>? items, bool ownedOnly)
        {
            if (items == null) return false;
            foreach (var item in items)
                if (item != null && item.identifier == BuybackRules.SignId &&
                    (!ownedOnly || GeneralHelper.IsItemOwned(item))) return true;
            return false;
        }

        internal static bool HasDisplayedSign()
        {
            var items = EmporiumEntry.Instance?.showcaseElement?.childItems;
            if (items == null) return false;
            if (ContainsSign(items, ownedOnly: true)) return true;
            return HasExtendedDisplaySign(items, ShowcaseHelper.GetShowCaseContainItemCount);
        }

        // Proper Signboards extends the stock sign query with owned, lit hanging items.
        // Vanilla also counts any unowned sign on the shelf, so subtract that physical
        // count before treating the remainder as an effective display outside the shelf.
        private static bool HasExtendedDisplaySign(List<GameItem> physicalItems, Func<string, int> countDisplayed)
        {
            int physicalCount = 0;
            foreach (var item in physicalItems)
                if (item != null && item.identifier == BuybackRules.SignId) physicalCount++;
            return countDisplayed(BuybackRules.SignId) > physicalCount;
        }

        private const string LastVisitKey = "buyback_sign_last_visit_day";

        // The forecast also feeds the native quota loop. Only the panel should see our rows.
        [ThreadStatic] private static bool generatingNormal;
        private static int missedDay = -1;

        [HarmonyPatch(typeof(StoreClientManager), "HandleNormalClient")]
        private static class NormalInvitations
        {
            private static void Prefix(out bool __state)
            {
                __state = generatingNormal;
                generatingNormal = true;
            }

            private static void Finalizer(bool __state) => generatingNormal = __state;
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = instructions.ToList();
                var rolled = AccessTools.Method(typeof(ShowcaseHelper), "OnRuinedMachineSignRolled");
                var pick = AccessTools.Method(typeof(StoreClientManager), "PickClient", Type.EmptyTypes);
                var queue = AccessTools.Method(typeof(BuybackSign), nameof(QueueAfterNativeSignGuests));
                hasNormalQueueBoundary = false;
                if (rolled == null || pick == null || queue == null) return code;
                var nativeEnd = code.Select((op, index) => (op, index)).Where(x => x.op.Calls(rolled)).ToArray();
                var filler = code.Select((op, index) => (op, index)).Where(x => x.op.Calls(pick)).ToArray();
                if (nativeEnd.Length != 1 || filler.Length != 1 || nativeEnd[0].index >= filler[0].index) return code;
                code.InsertRange(nativeEnd[0].index + 1, new[] {
                    new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, queue)
                });
                hasNormalQueueBoundary = true;
                return code;
            }
        }

        private static bool hasNormalQueueBoundary;

        private static void QueueSignGuestFallback(StoreClientManager manager)
        {
            if (!hasNormalQueueBoundary) QueueSignGuest(manager);
        }

        internal static bool HasNormalQueueBoundary => hasNormalQueueBoundary;

        private static void QueueAfterNativeSignGuests(StoreClientManager manager)
        {
            QueueSignGuest(manager);
#if BRAINDANCE_ACTORS
            FactionRoughCut.Queue(manager);
#endif
        }

        private static bool IsGuest(StoreClient? client) => client != null &&
            client.sourceModId == ExpansionMod.Id && BuybackRules.IsSignGuest(client.identifier);

        private static string? DailyStatusKey(int day)
        {
            var store = PlayerStore.Instance;
            if (IsGuest(store.currentClientInstance?.GetClientBlueprint()) ||
                (day > 0 && ModHelper.GetModDataInt(ExpansionMod.Id, LastVisitKey, 0) == day))
                return "buyback_sign_status_visited";
            if (store.storeClientManager?.GetClientStack()?.Exists(IsGuest) == true)
                return "buyback_sign_status_queued";
            return day == missedDay ? "buyback_sign_status_missed" : null;
        }

        private static bool AlreadyInvited(int day) => DailyStatusKey(day) != null;

        // Status lines belong to the UI, never to the native invitation/odds list.
        [HarmonyPatch(typeof(ClienteleUIManager), nameof(ClienteleUIManager.RefreshUI))]
        private static class ClienteleSignStatusPatch
        {
            private static void Postfix(UnityEngine.GameObject ___panel, TMPro.TextMeshProUGUI ___normalCustomerTMP)
            {
                if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null ||
                    ___panel == null || !___panel.activeSelf || ___normalCustomerTMP == null) return;

                string? key = DailyStatusKey(StoreStation.GetDayCounter());
                if (key == null && !HasDisplayedSign() &&
                    ContainsSign(EmporiumEntry.Instance?.GetAllOwnedItems(false, false), ownedOnly: true))
                    key = "buyback_sign_status_inactive";
                if (key == null) return;

                string status = ExpansionMod.L(key);
                if (string.IsNullOrWhiteSpace(status) || status == key) return;
                string previous = ___normalCustomerTMP.text;
                ___normalCustomerTMP.text = string.IsNullOrEmpty(previous) ? status : previous.TrimEnd() + "\n" + status;
            }
        }

        private static void RecordArrival()
        {
            if (!enabled || !PlayerStore.HasInstance) return;
            int day = StoreStation.GetDayCounter();
            if (day > 0) ModHelper.SetModDataInt(ExpansionMod.Id, LastVisitKey, day);
        }

        private static (int Cut, int Seller) AvailableChances()
        {
            if (!enabled || !PlayerStore.HasInstance) return default;
            if (!HasDisplayedSign() ||
                AlreadyInvited(StoreStation.GetDayCounter())) return default;

            bool canCut = BuybackRules.CutClientChance > 0 && CustomerRoughCut.Register() && CustomerRoughCut.HasCutter();
            return BuybackRules.Chances(canCut, TryRegisterSupplier());
        }

        [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.GetDisplayCasePrediction))]
        private static class SupplierPredictionPatch
        {
            private static void Postfix(List<(string ClientId, int Chance, string AttractedItemId)> __result)
            {
                if (!generatingNormal && __result != null)
                {
                    BuybackRules.AppendForecast(__result, AvailableChances());
#if BRAINDANCE_ACTORS
                    FactionRoughCut.AppendForecast(__result);
#endif
                }
            }
        }

        private static void QueueSignGuest(StoreClientManager manager)
        {
            if (manager == null || !PlayerStore.HasInstance ||
                !ReferenceEquals(manager, PlayerStore.Instance.storeClientManager)) return;
            var chances = AvailableChances();
            if (chances == default) return;

            var id = BuybackRules.PickGuest(chances, Roll(100));
            if (id == null)
            {
                // Repeated generation in this session must not reroll a miss. The native
                // queue is transient, so only an actual arrival belongs in the save.
                missedDay = StoreStation.GetDayCounter();
                return;
            }
            var guest = StoreClientListDict.CreateStoreClient(id);
            if (guest == null || guest.identifier != id) return;
            guest.attractedItemId = BuybackRules.SignId;
            manager.AddClient(guest);
        }

        [HarmonyPatch(typeof(StoreClientManager), "AddClient", new[] { typeof(StoreClient) })]
        private static class SignSellerPatch
        {
            private static void Prefix(ref StoreClient __0)
            {
                if (!enabled || __0 == null) return;
                if (__0.identifier == BuybackRules.CutClientId && CustomerRoughCut.Registered)
                {
                    __0.attractedItemId = BuybackRules.SignId;
                    var resident = SpriteDict.GetRandomLowerLevelSpriteName();
                    if (!string.IsNullOrEmpty(resident) && resident != "default") __0.spriteName = resident;
                    return;
                }
                if (__0.identifier != BuybackRules.SupplierId ||
                    __0.attractedItemId != BuybackRules.SignId || !TryRegisterSupplier()) return;
#if BRAINDANCE_ACTORS
                var commission = StreetRecordings.Offer();
                if (commission != null) { __0 = commission; return; }
#endif
                string portrait = SpriteDict.GetRandomLowerLevelSpriteName();
                if (!string.IsNullOrEmpty(portrait) && portrait != "default") __0.spriteName = portrait;
                int variant = UnityEngine.Random.Range(0, PitchVariants.Length);
                if (variant != 0) SetSalesPitch(__0, PitchVariants[variant]);
            }

            private static void Postfix(StoreClient __0)
            {
                if (enabled && IsGuest(__0) && __0.attractedItemId == BuybackRules.SignId)
                    __0.OnArrival += RecordArrival;
            }
        }

        [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName))]
        private static class SupplierForecastLabel
        {
            private static bool Prefix(string __0, ref string __result)
            {
                if (!enabled || __0 != ShowcaseType) return true;
                __result = ExpansionMod.L("buyback_sign_forecast_type");
                return false;
            }
        }

        private static StoreClient CreateSupplier()
        {
            // Prediction/UI can call this factory, so goods must not be created here.
            var client = new StoreClient
            {
                identifier = BuybackRules.SupplierId,
                displayName = ExpansionMod.L("buyback_supplier_name"),
                spriteName = PreviewPortrait,
                clientFaction = StoreClient.FACTION_LOWER,
                dismissable = true
            };
            StoreClientFactionSetup.InitScav(client);
            client.clientIntent = StoreClient.ClientIntent.SELL;
            ModHelper.SetClientSource(client, ExpansionMod.Id);

            SetSalesPitch(client, PitchVariants[0]);
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            return client;
        }

        private static void SetSalesPitch(StoreClient client, string variant)
        {
            bool offerAttempted = false;
            client.mainDialogue = new Dialogue();
            DialoguePages.Append(client.mainDialogue, client.displayName, ExpansionMod.L("buyback_supplier_greet" + variant))
                .NextDialogue().Append(client.displayName, ExpansionMod.L("buyback_supplier_offer" + variant))
                .SetEndAction(() =>
                {
                    if (offerAttempted || !enabled || !PlayerStore.HasInstance) return;
                    var store = PlayerStore.Instance;
                    if (!ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client)) return;
                    offerAttempted = true;
                    int listed = 0;
                    if (ConfirmedThemeRules.TrySelectDistinct(ConfirmedThemeCatalog.Ordinary(), 2, Roll, out var selected))
                    {
                        foreach (var theme in selected)
                        {
                            if (!PlaceFinishedTape(store, theme, false, default)) break;
                            listed++;
                        }
                        if (listed == 2)
                        {
                            var plan = BuybackStockPlan.ForDay(StoreStation.GetDayCounter(), Roll);
                            var used = new HashSet<string>(StringComparer.Ordinal) { selected[0].Id, selected[1].Id };
                            for (int i = 0; i < plan.Count; i++)
                            {
                                if (!BuybackStockPlan.TrySupplement(ConfirmedThemeCatalog.Ordinary(), used, plan, Roll,
                                    out var theme, out var sample)) break;
                                if (!PlaceFinishedTape(store, theme!, true, sample)) break;
                                listed++;
                                used.Add(theme!.Id);
                            }
                        }
                    }
                    if (listed >= 2) EnableWholesale(client);
                    client.OnIntroduced();
                });
        }

        // Let the game quote and purchase the counter stock and advance stock pages.
        private static void EnableWholesale(StoreClient client) => client.SetWholesale(BuybackRules.WholesaleDiscount);

        private const string SingleFeature = "braindance_expansion.buyback_single_discount";

        private static void AddOfferDiscount(GameItem item, int percent, string label)
        {
            if (percent <= 0) return;
            var feature = new ItemFeature(ItemFeature.FeatureType.TemporaryBuying)
                { identifier = SingleFeature, category = SingleFeature, isFeatureMatch = true, isExposable = false };
            item.AddItemFeature(feature.SetValueStage(ItemFeature.ValueStage.Final)
                .SetPublicDisplay(label).SetActualDisplay(label)
                .SetPreExposedValueMod(-percent, true).SetExposedValueMod(-percent));
        }

        private static int Roll(int max) => UnityEngine.Random.Range(0, max);

        private static bool PlaceFinishedTape(PlayerStore store, PrimaryDefinition theme, bool supplement, BuybackStockPlan.Sample sample)
        {
            var item = ModHelper.SpawnItem(ExpansionMod.MasterId);
            if (item == null) return false;
            bool submitted = false;
            var raw = ExpansionMod.ReadTape(item);
            var finished = raw?.Role != TapeRole.Raw ? null : supplement
                ? theme.CreateLegalFinished(raw.Instance, Guid.NewGuid(), raw.Complexity, sample.Base, sample.Traits)
                : ConfirmedThemeCatalog.SignDisc(raw, theme, Roll);
            if (finished != null && BuybackRules.IsOrdinaryFinished(finished))
            {
                ExpansionMod.WriteTape(item, finished);
                int discount = BuybackRules.SingleDiscount;
                if (discount > 0) AddOfferDiscount(item, discount, LocHelper.GetLocalizedMechanic("item_feature_supplier_discount"));
                if (!ContrabandHelper.IsContraband(item))
                {
                    submitted = true;
                    if (store.TryAddDirectSellingItemToTable(item, isOwend: false, isStolen: false)) return true;
                }
            }
            // Native placement already destroys a submitted item that cannot be listed.
            if (!submitted && item.parentInventory == null) item.Destroy();
            log?.Log("Ordinary braindance supplier could not list the remaining tapes.");
            return false;
        }
    }
}
