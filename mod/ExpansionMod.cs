using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    public sealed partial class ExpansionMod : IMod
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
        private ModLog? log;

        public void Init(ModManifest manifest)
        {
            log = new ModLog(manifest);
            modVersion = manifest.ModVersion;
        }

        // The key belongs to this save. New shops start at the installed version.
        private const string UpdateNoteKey = "update_note_version";
        internal const string UpdateNoteTag = Id + ".update_note_version";
        private const string UpdateBodyPrefix = "update_note_body_";
        private string modVersion = "";
        private ConfigEntry<bool> deliverUpdateNotes = null!;

        private void InitializeUpdateNote(string _) => ModHelper.SetModData(Id, UpdateNoteKey, modVersion);

        private void DeliverUpdateNote()
        {
            if (!deliverUpdateNotes.Value || !PlayerStore.HasInstance) return;
            var previous = ModHelper.GetModData(Id, UpdateNoteKey, "");
            if (previous == modVersion) return;
            // The game's numeric comparison ignores our -a, -b, ... patch suffixes.
            int order = ModGameVersion.Compare(modVersion, previous);
            if (order < 0 || (order == 0 && string.CompareOrdinal(modVersion, previous) < 0)) return;

            // Vanilla opening mail arrives first. Retry on another morning if the counter is full.
            if (EmporiumEntry.Instance?.frontInvinvElement?.HasFreeCell() != true) return;
            var note = PreBuiltItemHelper.CreatePaperWithText(L(UpdateBodyPrefix + modVersion), L("update_note_title", modVersion));
            note.ModifyTag(UpdateNoteTag, tag => tag.Enable().SetString(modVersion), skipValidate: false);
            if (PlayerStore.Instance.TryAddDirectSellingItemToTable(note, isOwend: true, isStolen: false))
                ModHelper.SetModData(Id, UpdateNoteKey, modVersion);
        }

        // Native slips save literal text. Reopen this issue in the selected language,
        // even when the player has since installed a newer version.
        internal static void LocalizeUpdateNote(GameItem note)
        {
            var version = note.ReadTagString(UpdateNoteTag);
            var key = UpdateBodyPrefix + version;
            var body = L(key);
            if (body == key) return; // An older installation may not know this issue.
            var title = L("update_note_title", version);
            note.name = title;
            note.ModifyTag("SLIP_TITLE", tag => tag.Enable().SetString(title), skipValidate: false);
            note.ModifyTag("SLIP_BODY", tag => tag.Enable().SetString(body), skipValidate: false);
        }

        private void LoadBalance(LoadedMod loaded)
        {
            if (loaded.Manifest.ID != Id) return;
            CinemaArt.Load(loaded, log);
            ShellArt.Load(loaded);
            ShellCatalog.Load(log);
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
            BraindanceSpecialization.Enable(log);
            BraindanceMachineView.Enable();
            BraindanceMachineManual.Enable(log);
            BuybackSign.Enable(log);
            NeonBlackLamp.Enable(log);
            CashOnlyEditorService.Enable(log);
            EditorCommerce.Enable(log);
            NativeSupplyStock.Enable(log);
            ShellUnlocks.Enable();
            ModHook.OnGameLoadedInit += ShellPrinter.CloseChoice;
            ModHook.OnGoingSleepEarly += ShellPrinter.CloseChoice;
            BetterFeelSupply.Enable(log);
            BraindanceBuyers.Enable(log);
            BraindanceMarketRequests.Enable(log);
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
            ModHelper.AddGameOptionSection(Id, "braindance", () => L("rental_terminal_option_section"));
            RentalManagement.Enable(log);
            const string noteOption = "deliver_update_notes";
            string NoteLabel() => L(noteOption);
            deliverUpdateNotes = ModConfig.For(Id).Define(noteOption, true, "General", NoteLabel);
            ModHelper.AddGameOptionToggle(Id, "braindance", noteOption, NoteLabel, () => deliverUpdateNotes.Value, deliverUpdateNotes.Set);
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
            ModHook.OnNewGameStarted += InitializeUpdateNote;
            ModHook.OnShutterOpenedLate += DeliverUpdateNote;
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
            // Detach the private showcase hooks before UI cleanup.
            BraindanceBuyers.Disable();
            BraindanceSpecialization.Disable();
#if BRAINDANCE_QA
            QaCommerceFixture.Disable();
#endif
            ModHook.OnModItemDirectoryInit -= Register;
            ModHook.OnCreateTooltipLate -= AddTapeInfo;
            ModHook.OnNewGameStarted -= ResetPendingTapeLoads;
            ModHook.OnNewGameStarted -= EditChipWindow.Reset;
            ModHook.OnNewGameStarted -= InitializeUpdateNote;
            ModHook.OnShutterOpenedLate -= DeliverUpdateNote;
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
            ModHelper.RemoveGameOptions(Id);
            RentalManagement.Disable();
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
            BraindanceMarketRequests.Disable();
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
            ShellArt.Release();
            ShellUnlocks.Disable();
            ModHook.OnGameLoadedInit -= ShellPrinter.CloseChoice;
            ModHook.OnGoingSleepEarly -= ShellPrinter.CloseChoice;
            ShellPrinter.CloseChoice();
            ModHook.OnGameLoadedEarly -= NativeSaveCompatibility.RestoreAfterLoad;
            BraindanceMarketNews.Disable();
        }

        private static void Register(ModItemDirectory dir)
        {
            BraindanceMachineManual.Register(dir);
            dir.Add(CopyLicenseDocument.Id, CopyLicenseDocument.Create);
            dir.Add(MasterId, () => CreateTape(MasterId, Tape.Raw(Guid.NewGuid(), TrialTuning.StarterComplexity)));
            dir.Add(CarrierId, () => CreateTape(CarrierId, Tape.Blank(Guid.NewGuid())));
            dir.Add(MachineId, Duplicator.Create);
            dir.Add(ShellPrinter.Id,ShellPrinter.Create);
            ShellCatalog.Register(dir);
            dir.Add(BuybackRules.SignId, BuybackSign.CreateItem);
            dir.Add(BetterFeelSupply.CardId, BetterFeelSupply.CreateCard);
            dir.Add(AdCommissionReceipt.ItemId, AdCommissionReceipt.Create);
            dir.Add(RentalAppraiser.Id, RentalAppraiser.Create);
            dir.Add(BraindanceStorage.Id, BraindanceStorage.Create);
            dir.Add(CinemaCollectionCase.Id, CinemaCollectionCase.Create);
            dir.Add(OvernightEditorId, OvernightEditor.Create);
            dir.Add(AdvancedComputeModule.Id, AdvancedComputeModule.Create);
            dir.Add(EditorCommerceRules.ProgramId, ProgrammableEditChip.Create);
            dir.Add(EditorServiceRules.RoughCutterId, RoughCutter.Create);
            foreach (var chip in EditorCommerceRules.RegisteredChips)
                dir.Add(chip.Id, () => CreateEditChip(chip));
            foreach (var product in PlayerCatalog.All)
                dir.Add(product.Id, () => CreatePlayerProduct(product));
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
            if (ExpandedTraits.RequiredExtra(chip.Edit) is string replaced)
                return string.Format(localize("edit_chip_replace_desc"), effect, Label("content_" + replaced));
            string normal = string.Format(localize("edit_chip_desc"), effect);
            var repairs = FaultCatalog.RepairedBy(chip.Edit);
            if (repairs.Count == 0) return normal;
            var labels = string.Join(localize("tape_list_sep"), repairs.Select(id => Label("content_" + id)));
            return normal + "\n" + string.Format(localize("edit_chip_repair_desc"), labels);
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

        internal static GameItem? Single(GameSlotInventory slot)
        {
            var item = slot.childItem;
            return item != null && item.unitCount == 1 ? item : null;
        }

        internal static string L(string key, params object[] args) => ModHelper.GetLocalized(Id, key, args);
    }
}
