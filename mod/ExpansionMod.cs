using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    public sealed class ExpansionMod : IMod
    {
        internal const string Id = "braindance_expansion";
        internal const string MasterId = "braindance_master_tape"; // Existing registered ID; now raw.
        internal const string CarrierId = "braindance_carrier";
        internal const string MachineId = "braindance_duplicator";
        internal const string OvernightEditorId = "braindance_editor";
        internal const string EditChipId = "braindance_edit_chip_test"; // Stable save ID for denoise.
        internal const string MosaicChipId = "braindance_mosaic_chip_test";
        internal const string CategoryTag = "braindance_expansion.category";
        internal const string TapeTag = "braindance_expansion.tape_v1";
        private const string ContrabandMarkupFeature = "contrabandMarkUp";
        private static readonly HashSet<GameItem> RentalMediaLoaded = new HashSet<GameItem>();
        private static readonly HashSet<GameItem> MaskedMediaLoaded = new HashSet<GameItem>();
        private ModLog? log;

        public void Init(ModManifest manifest)
        {
            log = new ModLog(manifest);
        }

        private void LoadBalance(LoadedMod loaded)
        {
            if (loaded.Manifest.ID != Id) return;
            CinemaArt.Load(loaded, log);
            try { Balance.Load(ModHelper.ReadModFileText(Id, "Config/Balance.cfg"), message => log?.Warning(message)); }
            catch (Exception e) { Balance.Load(null); log?.Warning("Could not load Balance.cfg: " + e.GetType().Name); }
            BraindanceMarketNews.Enable(log);
        }

        public void OnEnable()
        {
            // The loader registers our folder only after Init/OnEnable. Register first so
            // catalog and news callbacks see configured values, including custom weights.
            ModHook.OnModAssetsLoaded += LoadBalance;
            NativeSaveCompatibility.Log = log;
            BraindanceStorageLoad.CheckLayout(log);
            ModHook.OnGameLoadedEarly += NativeSaveCompatibility.RestoreAfterLoad;
            NativeCategory.Subscribe(log);
            BraindanceSpecialization.Enable(log);
            BraindanceMachineView.Enable();
            BraindanceMachineManual.Enable(log);
            BuybackSign.Enable(log);
            NeonBlackLamp.Enable(log);
            CashOnlyEditorService.Enable(log);
            EditorCommerce.Enable(log);
            NativeSupplyStock.Enable(log);
            BetterFeelSupply.Enable(log);
            BraindanceBuyers.Enable(log);
            BiancaRewards.Enable();
            BiancaStory.Enable(log);
            CinemaCollectionScanner.Enable();
            CinemaCollector.Enable(log);
            SurplusValueStory.Enable(log);
            AdCommissionReceipt.Enable(log);
            AdvertisingLedger.Enable(log);
            RentalNativeLabel.Changed += RentalCategory.OnChanged;
            RentalSupply.Enable();
            RentalLedger.Enable(log);
            NativeVisitTracker.Enable();
            RentalFalseLabelComplaints.Enable();
            BraindanceAdvertising.Enable();
            VendingSales.Enable(log);
#if BRAINDANCE_ACTORS
            ActorAppointments.Enable(log);
            StreetRecordings.Enable(log);
            ActorNightRows.Enable();
#endif
            ModHook.OnModItemDirectoryInit += Register;
            ModHook.OnCreateTooltipLate += AddTapeInfo;
            ModHook.OnNewGameStarted += ResetPendingTapeLoads;
            ModHook.OnNewGameStarted += EditChipWindow.Reset;
            ModHook.OnGameLoadedInit += RentalAppraiser.Close;
            ModHook.OnGameLoadedInit += RoughCutPanel.CloseAll;
            ModHook.OnGameLoadedInit += EditChipWindow.Close;
            ModHook.OnGoingSleepEarly += RoughCutPanel.CloseAll;
            ModHook.OnGoingSleepEarly += EditChipWindow.Close;
            ModHook.OnGameLoadedLate += FinishMaskedLoad;
#if BRAINDANCE_BETTERFEEL_BATCH_QA
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA BetterFeel inspect (slot18)",
                () => log?.Log("[BD QA] BF097 " + BetterFeelBatchTracking.InspectQa()));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA BetterFeel fresh ledger in RAM",
                () => log?.Log("[BD QA] BF097 armed fresh=" + BetterFeelBatchTracking.ArmQa(0)));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA BetterFeel sold last day in RAM",
                () => log?.Log("[BD QA] BF097 armed sold=" + BetterFeelBatchTracking.ArmQa(1)));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA BetterFeel hidden refill due in RAM",
                () => log?.Log("[BD QA] BF097 armed refill=" + BetterFeelBatchTracking.ArmQa(2)));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA BetterFeel move one unowned offer to scale",
                () => log?.Log("[BD QA] BF097 staged genuine offer=" + BetterFeelBatchTracking.StageOneOfferQa()));
#endif
#if BRAINDANCE_REP_PORTRAIT_QA
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA replay only portrait slot 18",
                () => log?.Log("[BD QA] BETTERFEEL PORTRAIT armed=" + BetterFeelSupply.ArmPortraitReplay()));
#endif
#if BRAINDANCE_BLACK_BUYER_QA
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA inspect natural black buyer (slot 18)",
                () => log?.Log("[BD QA] BLACK OPEN " + BlackBuyerOpening.InspectForQa()));
#endif
#if BRAINDANCE_QA
            QaCommerceFixture.Enable(log);
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA appraisal tools (slot 18)", () => QaRentalFixture.Appraisal(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA rental disc (slot 18)", () => QaRentalFixture.Place(log, false));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA tracked rental disc (slot 18)", () => QaRentalFixture.Place(log, true));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA BetterFeel receipt visual only (slot 18)",
                () => AdCommissionReceipt.PlacePreview(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA prepare explicit sale (slot 18)",
                () => QaMarketFixture.PrepareExplicitSale(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA market inspect (slot 18)", () => QaMarketFixture.Inspect(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA market buyer: food and known", () => QaMarketFixture.Queue(log, 0));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA market buyer: black", () => QaMarketFixture.Queue(log, 1));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA market ad representative", () => QaMarketFixture.Queue(log, 2));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA next hidden sale: notice", () =>
                log?.Log("[BD QA] forced next hidden sale notice=" + BraindanceAdvertising.SetNextHiddenSaleQa(ComplaintRoute.Notice)));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA next hidden sale: return visit", () =>
                log?.Log("[BD QA] forced next hidden sale visit=" + BraindanceAdvertising.SetNextHiddenSaleQa(ComplaintRoute.ReturnVisit)));
            string[] marketSamples = { "off-theme", "match", "extra", "black", "mosaic", "explicit", "hidden", "player" };
            for (int i = 0; i < marketSamples.Length; i++)
            {
                int sample = i;
                ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA market sample: " + marketSamples[i],
                    () => QaMarketFixture.Place(log, sample));
            }
#if BRAINDANCE_ACTORS
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA actor grant 15000 (slot 18)",
                () => QaActorFunding.GrantOnce(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA inspect actor test slot 18",
                () => QaActorFunding.Inspect(log));
#endif
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA inspect BetterFeel and Wild",
                () => QaCommerceFixture.Inspect(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA place BetterFeel visual card",
                () => QaCommerceFixture.PlaceCardOnly(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA queue denoise fixture",
                () => QaEditorFixture.Run(log, EditKind.Denoise));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPAWN, "BD QA queue mosaic fixture",
                () => QaEditorFixture.Run(log, EditKind.Mosaic));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA inspect editors",
                () => QaEditorFixture.Inspect(log));
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_COMMAND, "BD QA charge denoise fixture",
                () => QaEditorFixture.ChargeDenoise(log));
#endif
        }

        public void OnDisable()
        {
            BraindanceSpecialization.Disable();
#if BRAINDANCE_QA
            QaCommerceFixture.Disable();
#endif
            ModHook.OnModItemDirectoryInit -= Register;
            ModHook.OnCreateTooltipLate -= AddTapeInfo;
            ModHook.OnNewGameStarted -= ResetPendingTapeLoads;
            ModHook.OnNewGameStarted -= EditChipWindow.Reset;
            ModHook.OnGameLoadedInit -= RentalAppraiser.Close;
            ModHook.OnGameLoadedInit -= RoughCutPanel.CloseAll;
            ModHook.OnGameLoadedInit -= EditChipWindow.Close;
            ModHook.OnGoingSleepEarly -= RoughCutPanel.CloseAll;
            ModHook.OnGoingSleepEarly -= EditChipWindow.Close;
            EditChipWindow.Close();
            RoughCutPanel.CloseAll();
            RentalAppraiser.Close();
            ModHook.OnGameLoadedLate -= FinishMaskedLoad;
            MaskedMediaLoaded.Clear();
            ModHelper.RemoveDebugFunctions(Id);
#if BRAINDANCE_ACTORS
            ActorNightRows.Disable();
            StreetRecordings.Disable();
            ActorAppointments.Disable();
#endif
            VendingSales.Disable();
            BraindanceAdvertising.Disable();
            RentalFalseLabelComplaints.Disable();
            NativeVisitTracker.Disable();
            RentalLedger.Disable();
            RentalSupply.Disable();
            RentalNativeLabel.Changed -= RentalCategory.OnChanged;
            RentalNativeLabel.Disable();
            RentalMediaLoaded.Clear();
            AdvertisingLedger.Disable();
            AdCommissionReceipt.Disable();
            SurplusValueStory.Disable();
            CinemaCollector.Disable();
            CinemaCollectionScanner.Disable();
            BiancaStory.Disable();
            BiancaRewards.Disable();
            BraindanceBuyers.Disable();
            NativeSaveCompatibility.Detach();
            BraindanceStorageLoad.Log = null;
            BetterFeelSupply.Disable();
            NativeSupplyStock.Disable();
            EditorCommerce.Disable();
            CashOnlyEditorService.Disable();
            NeonBlackLamp.Disable();
            BuybackSign.Disable();
            BraindanceMachineManual.Disable();
            BraindanceMachineView.Disable();
            ModHook.OnModAssetsLoaded -= LoadBalance;
            CinemaArt.Release();
            ModHook.OnGameLoadedEarly -= NativeSaveCompatibility.RestoreAfterLoad;
            BraindanceMarketNews.Disable();
            NativeCategory.Unsubscribe();
        }

        private static void Register(ModItemDirectory dir)
        {
            BraindanceMachineManual.Register(dir);
            dir.Add(MasterId, () => CreateTape(MasterId, Tape.Raw(Guid.NewGuid(), TrialTuning.StarterComplexity)));
            dir.Add(CarrierId, () => CreateTape(CarrierId, Tape.Blank(Guid.NewGuid())));
            dir.Add(MachineId, Duplicator.Create);
            dir.Add(BuybackRules.SignId, BuybackSign.CreateItem);
            dir.Add(BetterFeelSupply.CardId, BetterFeelSupply.CreateCard);
            dir.Add(AdCommissionReceipt.ItemId, AdCommissionReceipt.Create);
            dir.Add(RentalAppraiser.Id, RentalAppraiser.Create);
            dir.Add(BraindanceStorage.Id, BraindanceStorage.Create);
            dir.Add(CinemaCollectionCase.Id, CinemaCollectionCase.Create);
            dir.Add(OvernightEditorId, OvernightEditor.Create);
            dir.Add(EditorCommerceRules.ProgramId, ProgrammableEditChip.Create);
            dir.Add(EditorServiceRules.RoughCutterId, RoughCutter.Create);
            foreach (var chip in EditorCommerceRules.RegisteredChips)
                dir.Add(chip.Id, () => CreateEditChip(chip));
            foreach (var product in PlayerCatalog.All)
                dir.Add(product.Id, () => CreatePlayerProduct(product));
        }

        private static GameItem CreateTape(string id, Tape state)
        {
            var item = ItemDirectory.CreateEmptyItem(id);
            item.SetSpriteAndShapeFromMod(Id, SpriteKeys.TapeForFootprint(state.Role, horizontal: true, vertical: false, content: state.Content));
            InventoryArt.SetNewFootprint(item, SpriteKeys.TapeWidth, SpriteKeys.TapeHeight);
            LimitToOne(item);
            WriteTape(item, state);
            item.onLoaded += OnTapeLoaded;
            return item;
        }

        private static GameItem CreateEditChip(EditorStockProduct chip)
        {
            var item = ItemDirectory.CreateEmptyItem(chip.Id);
            item.SetSpriteAndShapeFromMod(Id, ResolveEditChipSprite(chip, fullNativeFootprint: true));
            InventoryArt.SetNewFootprint(item, SpriteKeys.EditChipWidth, SpriteKeys.EditChipHeight);
            ApplyChipCopy(item, chip);
            EditorCommerce.ApplyPrice(item, chip.Price);
            item.onLoaded += loaded =>
            {
                // The save restored the mask. Change only the artwork, never reshape this item in place.
                loaded.SetSpriteQuick(Id, ResolveEditChipSprite(chip,
                    InventoryArt.HasFullFootprint(loaded, SpriteKeys.EditChipWidth, SpriteKeys.EditChipHeight)));
                ApplyChipCopy(loaded, chip);
                EditorCommerce.ApplyPrice(loaded, chip.Price);
            };
            LimitToOne(item);
            return item;
        }

        private static void ApplyChipCopy(GameItem item, EditorStockProduct chip)
        {
            item.name = L(chip.Label);
            item.shortDescription = ChipDescription(chip, key => L(key));
        }

        private static string ChipDescription(EditorStockProduct chip, Func<string,string> localize)
        {
            // Keep saved descriptions plain. EditorChipTooltip colors native text slices.
            // Keep these brackets literal; colored tags are still used in the disc reader.
            string Label(string key) => "[" + localize(key) + "]";
            switch (chip.Edit)
            {
                case EditKind.RoughCut: return localize(chip.Id == EditorCommerceRules.AutoRoughCutChipId ?
                    "auto_rough_cut_chip_desc" : "rough_cut_chip_desc");
                case EditKind.Denoise: return localize("edit_chip_function_denoise");
                case EditKind.Mosaic: return localize("edit_chip_function_mosaic");
                case EditKind.ExplicitAdvertising:
                    return string.Format(localize("edit_chip_function_explicit_ad"),
                        100 - TapeMarketRules.ExplicitAdPercent, TapeMarketRules.CommissionPercent);
                case EditKind.HiddenAdvertising:
                    return string.Format(localize("edit_chip_function_hidden_ad"), TapeMarketRules.CommissionPercent);
                case EditKind.Rental:
                case EditKind.TrackedRental:
                    return string.Format(localize(chip.Edit == EditKind.Rental ?
                        "edit_chip_function_rental" : "edit_chip_function_tracked_rental"),
                        RentalRules.SalePercent, RentalRules.RentPercent);
                case EditKind.RemoveRental:
                    return string.Format(localize("edit_chip_remove_rental_desc"), Label("edit_effect_Rental"));
            }

            var effect = Label(chip.TraitLabel);
            return ExpandedTraits.RequiredExtra(chip.Edit) is string replaced
                ? string.Format(localize("edit_chip_replace_desc"), effect, Label("content_" + replaced))
                : string.Format(localize("edit_chip_desc"), effect);
        }

        private static string ResolveEditChipSprite(EditorStockProduct chip, bool fullNativeFootprint)
        {
            string key = chip.Id == EditorCommerceRules.AutoRoughCutChipId ? SpriteKeys.AutoRoughCutChipSprite :
                SpriteKeys.EditChip(chip.Edit, fullNativeFootprint);
            if (key == SpriteKeys.PremiumChipSprite) return key;

            var sprite = CustomUIManager.Instance?.GetModSprite(Id, key, true);
            if (sprite == null || sprite.rect.width != 16 || sprite.rect.height != 16)
                return chip.Id == EditorCommerceRules.AutoRoughCutChipId ? SpriteKeys.RoughCutChipSprite : SpriteKeys.PremiumChipSprite;
            return key;
        }

        internal static EditKind GetEditKind(GameItem? chip)
        {
            if (chip != null && ProgrammableEditChip.IsChip(chip)) return ProgrammableEditChip.Active(chip)?.Edit ?? EditKind.None;
            return chip != null && EditorCommerceRules.TryGetChip(chip.identifier, out var product)
                ? product.Edit : EditKind.None;
        }

        private static GameItem CreatePlayerProduct(PlayerProduct product)
        {
            var item = ItemDirectory.CreateEmptyItem(product.Id);
            item.SetSpriteAndShapeFromMod(Id, product.SpriteKey);
            InventoryArt.SetNewFootprint(item, PlayerCatalog.Width, PlayerCatalog.Height);
            LimitToOne(item);
            ApplyPlayerProduct(item, product);
            var clickArea = new PlayerClickArea();
            clickArea.Refresh(item);
            item.onLoaded += loaded =>
            {
                // The save has restored its shape. Rebind the matching sprite without expanding it.
                loaded.SetSpriteQuick(Id, PlayerCatalog.SpriteForFootprint(product,
                    !InventoryArt.HasFullFootprint(loaded, 2, 2)));
                ApplyPlayerProduct(loaded, product);
                clickArea.Refresh(loaded);
            };
            return item;
        }

        private static void ApplyPlayerProduct(GameItem item, PlayerProduct product)
        {
            item.name = L(product.TitleKey);
            item.shortDescription = L(product.DescriptionKey);
            item.SetValue(product.BasePrice);
            item.unitBaseValue = product.BasePrice;
            ApplyCategory(item, true);
            // Native item type: never a prose imitation, never register a new buyer matching rule.
            if (product.IsLuxury && !item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.SetGameItemType(TypeHelper.LUXURY_ITEM);
            else if (!product.IsLuxury && item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.RemoveGameItemType(TypeHelper.LUXURY_ITEM);
        }

        internal static void LimitToOne(GameItem item)
        {
            item.mayStackItemFunc = (first, second) => false;
            item.maxSlotAmountItemFunc = (element, inventory, slot) => 1;
            item.SetUnitCount(1);
        }

        // A single drag can probe multiple machine inputs, outputs and collection slots.
        // Only the immutable decoded payload is reusable. Always recheck the physical item.
        private sealed class TapeCache
        {
            internal string? Payload;
            internal Tape? Decoded;
        }
        private static readonly ConditionalWeakTable<GameItem, TapeCache> Tapes =
            new ConditionalWeakTable<GameItem, TapeCache>();

        internal static Tape? ReadTape(GameItem? item)
        {
            if (item == null || item.unitCount != 1 ||
                (item.identifier != MasterId && item.identifier != CarrierId)) return null;
            var payload = item.ReadTagString(TapeTag);
            if (string.IsNullOrEmpty(payload)) return null;
            var cache = Tapes.GetValue(item, _ => new TapeCache());
            if (cache.Payload != payload)
            {
                cache.Decoded = Tape.Read(payload);
                cache.Payload = payload;
            }
            var tape = cache.Decoded;
            if (tape == null) return null;
            return (item.identifier == MasterId && tape.Role != TapeRole.Blank && tape.Source == Guid.Empty) ||
                   (item.identifier == CarrierId && (tape.Role == TapeRole.Blank ||
                    (tape.Role == TapeRole.Finished && tape.Source != Guid.Empty))) ? tape : null;
        }

        internal static void WriteTape(GameItem item, Tape state)
        {
            var previous = ReadTape(item);
            if (previous?.Role == TapeRole.Finished && previous.Revision != state.Revision) BraindanceSpecialization.ClearStarterEstimate(item);
            if (previous?.Content.IsRental == true && !state.Content.IsRental) RentalNativeLabel.ClearSupplierSticker(item);
            item.ModifyTag(TapeTag, tag => { tag.SetEnabled(true); tag.SetString(state.Encode()); }, skipValidate: true);
            ApplyPresentation(item, state);
        }

        private static void ApplyPresentation(GameItem item, Tape? state)
        {
            item.RemoveGameItemType(TypeHelper.LOWTECH);
            ApplyCategory(item, state?.Role == TapeRole.Finished);
            NativeCategory.SyncCopy(item, state);
            bool isLuxury = TapeMarketRules.HasLuxuryType(state);
            if (isLuxury && !item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.SetGameItemType(TypeHelper.LUXURY_ITEM);
            else if (!isLuxury && item.IsGameItemType(TypeHelper.LUXURY_ITEM))
                item.RemoveGameItemType(TypeHelper.LUXURY_ITEM);
            if (state?.Role == TapeRole.Raw && NativeCategory.EnsureUnfinished())
            {
                if (!item.IsGameItemType(NativeCategory.UnfinishedType))
                    item.SetGameItemType(NativeCategory.UnfinishedType);
            }
            else if (item.IsGameItemType(NativeCategory.UnfinishedType))
                item.RemoveGameItemType(NativeCategory.UnfinishedType);
            if (state == null)
            {
                item.name = L("unreadable_tape");
                return;
            }
            var name = L(state.Role == TapeRole.Raw ? "raw" : state.Role == TapeRole.Blank ? "blank" :
                state.Content.IsBlack ? "finished_black" : "finished");
            item.name = state.Content.Release is CinemaRelease film
                ? L(film == CinemaRelease.Gold ? "cinema_gold_name" : "cinema_name", L(film.TitleKey)) :
                state.Role == TapeRole.Finished && ConfirmedThemeCatalog.Find(state.Content.PrimaryTheme) is PrimaryDefinition theme
                ? L("finished_with_theme", name, L("primary_theme_" + theme.Id)) : name;
            // Loaded items retain their saved footprint. A state change only rebinds art.
            bool vertical = InventoryArt.HasFullFootprint(item, 1, 2);
            bool square = InventoryArt.HasFullFootprint(item, 1, 1);
            var sprite = state.Content.Release != null ? CinemaArt.FilmSprite(state.Content.Release, vertical, square) :
                state.IsSurplusValueOriginal && !vertical && !square ? SpriteKeys.SurplusValueDisc :
                SpriteKeys.TapeForFootprint(state.Role, !vertical && !square, vertical, state.Content);
            item.SetSpriteQuick(Id, sprite);
            BiancaRewards.Apply(item, state);
            if (state.Content.IsMosaicked)
                RemoveCurrentContraband(item);
            else if (state.Content.IsEffectivelyContraband)
            {
                if (state.Content.RecordedPrimaryBase.HasValue)
                {
                    int targetLevel = state.Content.EffectiveContrabandLevel;
                    if (ContrabandHelper.GetContrabandLevelInInt(item) != targetLevel)
                    {
                        if (item.FindItemFeatureByCategory(ContrabandMarkupFeature) != null)
                            item.RemoveFeatureByCategory(ContrabandMarkupFeature);
                        ContrabandHelper.InitContrabandItem(item, targetLevel);
                    }
                }
                else if (!ContrabandHelper.IsContraband(item)) ContrabandHelper.InitContrabandItem(item);
            }
            // Special-content trial premium is item-local; vanilla applies any contraband markup itself.
            var value = BraindanceSpecialization.Price(item, state);
            item.SetValue(value);
            item.unitBaseValue = value;
            RentalNativeLabel.Apply(item, state);
            RentalCategory.Sync(item, state);
        }

        private static void OnTapeLoaded(GameItem item)
        {
            var state = ReadTape(item);
            ApplyPresentation(item, state);
            if (state?.Content.IsMosaicked == true) MaskedMediaLoaded.Add(item);
            if (state?.Role == TapeRole.Finished) RentalMediaLoaded.Add(item);
        }

        private static void FinishMaskedLoad()
        {
            // Native saved item features can restore after onLoaded. Visit only masked tapes from that load.
            try
            {
                foreach (var item in RentalMediaLoaded)
                {
                    var rentalTape = ReadTape(item);
                    if (rentalTape == null) continue;
                    NativeCategory.SyncCopy(item, rentalTape);
                    RentalNativeLabel.Apply(item, rentalTape);
                    RentalCategory.Sync(item, rentalTape);
                }
                foreach (var item in MaskedMediaLoaded)
                {
                    var state = ReadTape(item);
                    if (state?.Content.IsMosaicked != true) continue;
                    RemoveCurrentContraband(item);
                    var value = BraindanceSpecialization.Price(item, state);
                    item.SetValue(value);
                    item.unitBaseValue = value;
                }
            }
            finally { MaskedMediaLoaded.Clear(); RentalMediaLoaded.Clear(); }
        }

        private static void RemoveCurrentContraband(GameItem item)
        {
            // This changes only the item now, not any prior sale, suspicion, heat, or investigation.
            ContrabandHelper.RemoveContrabandStatus(item);
            if (item.FindItemFeatureByCategory(ContrabandMarkupFeature) != null)
                item.RemoveFeatureByCategory(ContrabandMarkupFeature);
        }

        private static void ApplyCategory(GameItem item, bool finishedOrPlayer)
        {
            item.SetEnableDisableTag(CategoryTag, finishedOrPlayer);
            // The category drives native gameplay even before the localized label is ready.
            if (finishedOrPlayer)
            {
                if (!item.IsGameItemType(NativeCategory.Type))
                    item.SetGameItemType(NativeCategory.Type);
            }
            else if (item.IsGameItemType(NativeCategory.Type))
                item.RemoveGameItemType(NativeCategory.Type);
        }

        private static void AddTapeInfo(RichTextBuilder builder, GameItem item)
        {
            if (ProgrammableEditChip.IsChip(item)) { ProgrammableEditChip.Tooltip(builder, item); return; }
            if (item.identifier != MasterId && item.identifier != CarrierId) return;
            var tape = ReadTape(item);
            if (tape == null || tape.Role == TapeRole.Blank) return;
            builder.AddLine(L("complexity", TapeComplexity.Score(tape)));
            var content = tape.Content;
            if (content.Release == CinemaRelease.Gold)
            {
                builder.AddLine(L("cinema_gold_desc"), true, (RenderHandler.ColorPalette)0xFFD477);
                builder.AddLine(L("cinema_gold_locked"));
            }
            else if (content.Release != null)
            {
                builder.AddLine(L("cinema_locked"));
                CinemaCollectionScanner.AddHint(builder, content.Release);
            }
            if (TapeMarketRules.IsCopy(tape)) builder.AddLine(L("bd_copy_value", TapeMarketRules.CopyPercent));
            if (tape.Role == TapeRole.Raw) builder.AddLine(L("reader_master_value"));
            var row = new TraitNameRow(builder);
            if (ConfirmedThemeCatalog.Find(content.PrimaryTheme) is PrimaryDefinition topic)
            {
                foreach (var classification in ThemeClassification.ForTheme(topic.Id))
                    row.Add("tape_classification_line", ThemeClassification.Label(classification), 0, ThemeClassification.Color);
                row.Add("tape_catalog_theme", L("primary_theme_" + topic.Id), TapeMarketRules.PrimaryContribution(tape));
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string trait in content.ExtraContent)
                row.Add("tape_extra_trait", TraitLabel(trait), TapeMarketRules.TraitContribution(content, trait, seen));
            foreach (string fault in content.Faults)
                row.Add("tape_fault_trait", TraitLabel(fault), TapeMarketRules.TraitContribution(content, fault, seen));

            foreach (var chip in EditorCommerceRules.RegisteredChips)
            {
                // Covert ads deliberately have no visible player-facing trait.
                if (chip.Edit == EditKind.HiddenAdvertising || chip.Edit == EditKind.Rental ||
                    chip.Edit == EditKind.TrackedRental || chip.Edit == EditKind.RemoveRental || !content.HasEdit(chip.Edit)) continue;
                var delta = chip.Edit == EditKind.ExplicitAdvertising ? TapeMarketRules.ExplicitDiscountContribution(tape) :
                    TapeMarketRules.EditContribution(content, chip.Edit);
                row.Add("tape_edits", L(chip.TraitLabel), delta);
            }
            row.End();
            if (tape.IsSurplusValueOriginal)
                builder.AddLine(L("sv_disc_blood", L("rental_scanner_name")));
        }


        private struct TraitNameRow
        {
            private readonly RichTextBuilder builder;
            private string? group;
            private string suffix;
            internal TraitNameRow(RichTextBuilder builder) { this.builder = builder; group = null; suffix = ""; }

            internal void Add(string category, string label, int delta, int? fixedColor = null)
            {
                if (group != category)
                {
                    End();
                    group = category;
                    var heading = L(category, "{0}");
                    var slot = heading.IndexOf("{0}", StringComparison.Ordinal);
                    if (slot < 0) builder.Add(heading + " ");
                    else
                    {
                        builder.Add(heading.Substring(0, slot));
                        suffix = heading.Substring(slot + 3);
                    }
                }
                else builder.Add(" ");

                var color = (RenderHandler.ColorPalette)(fixedColor ?? ReaderReport.TraitColor(delta));
                builder.Add("[" + label + "]", color);
            }

            internal void End()
            {
                if (group == null) return;
                if (suffix.Length != 0) builder.Add(suffix);
                builder.NextLine();
                suffix = "";
                group = null;
            }
        }

        private static string TraitLabel(string id) => TapeMarketRules.IsKnownTrait(id) ? L("content_" + id) : id;

        private static void ResetPendingTapeLoads(string unused) { RoughCutPanel.CloseAll(); MaskedMediaLoaded.Clear(); RentalMediaLoaded.Clear(); }

        internal static GameItem? Single(GameSlotInventory slot)
        {
            var item = slot.childItem;
            return item != null && item.unitCount == 1 ? item : null;
        }

        internal static string L(string key, params object[] args) => ModHelper.GetLocalized(Id, key, args);
    }
}
