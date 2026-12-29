using BraindanceExpansion;
static Tape RoughCut(Tape? master, Guid? recording = null) =>
    Tape.Edit(master, EditKind.RoughCut, recording ?? Guid.NewGuid())
        ?? throw new InvalidOperationException("Expected a usable raw master for the rough cut");

var raw = Tape.Raw(Guid.NewGuid(), 3);
var blank = Tape.Blank(Guid.NewGuid());
var extra = Tape.Blank(Guid.NewGuid());
var cut = RoughCut(raw);
var ready = Tape.Edit(cut, EditKind.Denoise, Guid.NewGuid())!;
int count = 0;
void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); count++; Console.WriteLine("PASS " + name); }
ThemeClassificationChecks.Run(Check);
TapeComplexityChecks.Run(Check);
ExpandedTraitChecks.Run(Check);
StarterTapeChecks.Run(Check);
Check(CopyJob.Start(Guid.NewGuid(), raw, blank) is null, "raw cannot enter a copy job");
Check(Tape.Edit(blank, EditKind.Denoise, Guid.NewGuid()) is null && Tape.Edit(ready, EditKind.Denoise, Guid.NewGuid()) is null, "blank cannot edit and repeating denoise is a no-op");
Check(ready.Instance == raw.Instance && ready.Recording == cut.Recording && ready.Revision != cut.Revision &&
      ready.Role == TapeRole.Finished, "denoising a rough cut keeps its physical and recording identities");
var job = CopyJob.Start(Guid.NewGuid(), ready, blank)!;
var loaded = CopyJob.Read(job.Encode())!;
Check(loaded.Matches(ready, blank) && loaded.Workload == 17, "job persistently binds both instances, recording, and workload");
Check(!job.Matches(ready, extra), "a different blank cannot be substituted");
var otherRecording = Tape.Edit(RoughCut(raw), EditKind.Denoise, ready.Revision);
Check(otherRecording != null && otherRecording.Instance == ready.Instance && otherRecording.Revision == ready.Revision &&
      !job.Matches(otherRecording, blank), "recording cannot be substituted under the same tape ID and revision");
Check(!job.Matches(Tape.Edit(ready, EditKind.Mosaic, Guid.NewGuid()), blank), "an edited revision cannot finish a job for the earlier revision");
var otherSource = Tape.Edit(RoughCut(Tape.Raw(Guid.NewGuid(), 3), ready.Recording), EditKind.Denoise, ready.Revision);
Check(otherSource != null && otherSource.Recording == ready.Recording && otherSource.Revision == ready.Revision &&
      !job.Matches(otherSource, blank), "physical source cannot be substituted under the same recording ID and revision");
var output = Tape.Finish(loaded, ready, blank)!;
Check(output.Instance == blank.Instance && output.Source == ready.Instance && output.Role == TapeRole.Finished, "one blank becomes one finished item in place");
Check(output.Recording == ready.Recording && output.Complexity == ready.Complexity && ready.Source == Guid.Empty, "source remains unchanged; recording and complexity follow the copy");
Check(loaded.CommittedTo(Tape.Read(output.Encode())) && Tape.Finish(loaded, ready, output) is null, "reload after commit cannot duplicate the output");
Check(CopyJob.Start(Guid.NewGuid(), output, extra) == null &&
    CopyJob.Start(Guid.NewGuid(), Tape.Read(output.Encode()), extra) == null &&
    CopyJob.Start(Guid.NewGuid(), ready, extra) != null, "copies cannot seed further jobs, originals remain reusable");
Check(CopyJob.Start(Guid.NewGuid(), output, output) is null, "finished output is not a reusable blank");
var empty = Guid.Empty.ToString("N");
var oldMaster = $"1|{raw.Instance:N}|m|3|{empty}|{empty}";
var oldCopy = $"1|{blank.Instance:N}|c|3|{raw.Instance:N}|{job.Id:N}";
Check(Tape.Read(oldMaster)?.Role == TapeRole.Raw && Tape.Read(oldCopy)?.Role == TapeRole.Finished, "legacy states read defensively without minting a copy");
Check(CopyJob.Read($"1|{job.Id:N}|{ready.Instance:N}|{blank.Instance:N}|3|72") is null, "legacy queued job cannot advance");
Check(Tape.Read("broken") is null && CopyJob.Read("broken") is null, "malformed persistent state cannot start or finish");
Check(TapeComplexity.Workload(3) > TapeComplexity.Workload(2), "complexity increases workload");
Check(TrialTuning.BaseWorkload == 12 && TrialTuning.Workload(ready) == 17 && EditorTuning.BaseWorkload == 6 && EditorTuning.Workload(7) == 17, "separate base workload before complexity");
Check(TrialTuning.Speed(16, 0) > TrialTuning.Speed(0, 0), "performance raises nightly progress");
Check(TrialTuning.Speed(0, 20) > TrialTuning.Speed(0, 0), "quality raises nightly progress");
Check(TrialTuning.Speed(-100, 0) == 0, "dead configuration stops progress");
Check(SpriteKeys.TapeWidth == 2 && SpriteKeys.TapeHeight == 1, "all new tape states share one 2x1 footprint");
Check(SpriteKeys.EditChipWidth == 1 && SpriteKeys.EditChipHeight == 1, "edit chips keep a filled one-cell footprint");
var approvedEditChipArt = new (EditKind edit, string file, int price)[]
{
    (EditKind.Denoise, "c-denoise", 250),
    (EditKind.Stabilization, "a-stabilization", 250),
    (EditKind.Dolby, "a-dolby", 450),
    (EditKind.PremiumEdit, "a-premium-edit", 600),
    (EditKind.Mosaic, "c-mosaic", 750),
    (EditKind.ExplicitAdvertising, "c-explicit-ad", 100),
    (EditKind.HiddenAdvertising, "c-hidden-ad", 300),
};
var nonRentalArt = EditorCommerceRules.Chips.Where(c => !RecordingContent.IsRentalOperation(c.Edit) && !ExpandedTraits.IsEdit(c.Edit)).ToArray();
Check(nonRentalArt.Length == approvedEditChipArt.Length &&
      nonRentalArt.Select(c => SpriteKeys.EditChip(c.Edit, true)).Distinct().Count() == 7,
      "all seven base chip products bind distinct approved icons");
foreach (var (edit, file, price) in approvedEditChipArt)
    Check(SpriteKeys.EditChip(edit, true) == "edit-chip-" + file &&
          SpriteKeys.EditChip(edit, false) == SpriteKeys.PremiumChipSprite &&
          EditorCommerceRules.Chips.Single(c => c.Edit == edit).Price == price,
          "approved chip icon and its price, with unchanged legacy fallback: " + file);
var whiteFunctionalChips = new (EditKind Edit, string File)[]
{
    (EditKind.Denoise, "denoise"),
    (EditKind.Mosaic, "mosaic"),
    (EditKind.ExplicitAdvertising, "explicit-ad"),
    (EditKind.HiddenAdvertising, "hidden-ad"),
    (EditKind.Rental, "rental"),
    (EditKind.TrackedRental, "tracked-rental"),
    (EditKind.RemoveRental, "remove-rental"),
    (EditKind.PainReduction, "pain-reduction"),
    (EditKind.VertigoSuppression, "vertigo-suppression"),
};
Check(whiteFunctionalChips.All(c => SpriteKeys.EditChip(c.Edit, true) == "edit-chip-c-" + c.File &&
      SpriteKeys.EditChip(c.Edit, false) == SpriteKeys.PremiumChipSprite) &&
      whiteFunctionalChips.Select(c => SpriteKeys.EditChip(c.Edit, true)).Distinct().Count() == 9,
      "nine white functional chips have distinct art and retain the old-footprint fallback");
Check(EditorCommerceRules.RegisteredChips.Where(c => !whiteFunctionalChips.Any(w => w.Edit == c.Edit)).All(c =>
      !SpriteKeys.EditChip(c.Edit, true).StartsWith("edit-chip-c-", StringComparison.Ordinal)),
      "all other chips retain their previous art families");
var purpleTraitChips = new (EditKind Edit, string File)[]
{
    (EditKind.Stabilization, "stabilization"),
    (EditKind.Dolby, "dolby"),
    (EditKind.PremiumEdit, "premium-edit"),
    (EditKind.BiancaStyle, "bianca-style"),
    (EditKind.ColorCorrection, "color-correction"),
    (EditKind.ShadowEnhancement, "shadow-enhancement"),
    (EditKind.HighlightControl, "highlight-control"),
    (EditKind.FrameInterpolation, "frame-interpolation"),
    (EditKind.SlowMotion, "slow-motion"),
    (EditKind.FastCut, "fast-cut"),
    (EditKind.Replay, "replay"),
    (EditKind.SeamlessLoop, "seamless-loop"),
    (EditKind.MultiAngle, "multi-angle"),
    (EditKind.FootageRepair, "footage-repair"),
    (EditKind.BreathSuppression, "breath-suppression"),
    (EditKind.DialogueEnhancement, "dialogue-enhancement"),
    (EditKind.DirectionalAudio, "directional-audio"),
    (EditKind.OriginalScore, "original-score"),
    (EditKind.HapticBoost, "haptic-boost"),
    (EditKind.EmotionAmplification, "emotion-amplification"),
    (EditKind.VoiceMasking, "voice-masking"),
    (EditKind.SensoryRemapping, "sensory-remapping"),
};
Check(purpleTraitChips.Select(c => c.Edit).Distinct().Count() == 22 &&
      purpleTraitChips.All(c => EditorCommerceRules.RegisteredChips.Count(p => p.Edit == c.Edit) == 1 &&
          SpriteKeys.EditChip(c.Edit, true) == "edit-chip-a-" + c.File &&
          SpriteKeys.EditChip(c.Edit, false) == SpriteKeys.PremiumChipSprite) &&
      purpleTraitChips.Select(c => SpriteKeys.EditChip(c.Edit, true)).Distinct().Count() == 22,
      "all 22 trait-only chips use their own purple art without changing the legacy fallback");
Check(whiteFunctionalChips.Select(c => c.Edit).Concat(purpleTraitChips.Select(c => c.Edit))
      .Append(EditKind.RoughCut).Append(EditKind.RoughCut).OrderBy(e => e).SequenceEqual(EditorCommerceRules.RegisteredChips.Select(c => c.Edit).OrderBy(e => e)),
      "both art sets and the two rough-cut variants cover the registered editor catalog");
Check(SpriteKeys.PremiumChipSprite == "edit-chip-e-premium-cut" &&
      SpriteKeys.EditChip(EditKind.None, true) == SpriteKeys.PremiumChipSprite &&
      SpriteKeys.EditChip(EditKind.Denoise | EditKind.Mosaic, true) == SpriteKeys.PremiumChipSprite,
      "empty and composite chip operations retain the premium art fallback");
Check(SpriteKeys.Tape(TapeRole.Raw, true) == "chip-b-raw-master" &&
      SpriteKeys.Tape(TapeRole.Finished, true) == "chip-b", "raw and finished use separate approved designs");
Check(SpriteKeys.Tape(TapeRole.Blank, true) == "chip-b-gray-blank", "new blank has separate neutral art");
Check(SpriteKeys.Tape(TapeRole.Raw, false) == "legacy-master" &&
      SpriteKeys.Tape(TapeRole.Blank, false) == "legacy-carrier" &&
      SpriteKeys.Tape(TapeRole.Finished, false) == "legacy-finished-placeholder", "saved legacy media keep state-specific older art");
Check(!ready.Content.HasNoise && ready.Content.HasEdit(EditKind.Denoise) &&
      raw.Content.HasNoise && raw.Content.Edits == EditKind.None, "denoise removes noise and records exactly one immutable edit");
var cleanRaw = Tape.Raw(Guid.NewGuid(), 2, RecordingContent.Empty);
Check(Tape.GetEditStatus(ready, EditKind.Denoise) == EditStatus.AlreadyApplied &&
      Tape.GetEditStatus(cleanRaw, EditKind.Denoise) == EditStatus.RequiresFinished &&
      Tape.GetEditStatus(RoughCut(cleanRaw), EditKind.Denoise) == EditStatus.NoNoise,
      "denoise distinguishes a raw master, a clean finished tape and a previously denoised tape");
var data = RecordingContent.Read("fixture-primary", "fixture-extra-a,fixture-extra-b", "noise,fixture-cut",
    EditKind.None, black: true, special: true)!;
var blackRaw = Tape.Raw(Guid.NewGuid(), 4, data);
var blackCut = RoughCut(blackRaw);
var stillBlack = Tape.Edit(blackCut, EditKind.Denoise, Guid.NewGuid())!;
Check(stillBlack.Content.IsEffectivelyContraband && stillBlack.Content.HasSpecialPremium &&
      !stillBlack.Content.IsMosaicked && !stillBlack.Content.HasNoise,
      "denoise alone does not clear native exposure eligibility or premium");
var blackBlank = Tape.Blank(Guid.NewGuid());
var blackCopy = Tape.Finish(CopyJob.Start(Guid.NewGuid(), stillBlack, blackBlank)!, stillBlack, blackBlank)!;
Check(blackCopy.Content.IsEffectivelyContraband && blackCopy.Content.HasSpecialPremium &&
      TapeMarketRules.Baseline(blackCopy) == TapeMarketRules.Percent(TrialTuning.MasterValue + TrialTuning.FixtureSpecialPremium, 80),
      "an unmasked black recording remains contraband when copied");
var masked = Tape.Edit(blackCut, EditKind.Mosaic, Guid.NewGuid())!;
Check(masked.Role == TapeRole.Finished && masked.Instance == blackRaw.Instance &&
      masked.Content.IsBlack && masked.Content.HasSpecialTag &&
      !masked.Content.IsEffectivelyContraband && !masked.Content.HasSpecialPremium,
      "mosaic on a finished black tape suppresses current exposure and the special premium");
Check(masked.Content.PrimaryTheme == data.PrimaryTheme &&
      masked.Content.ExtraContent.SequenceEqual(data.ExtraContent) &&
      masked.Content.Faults.SequenceEqual(data.Faults) &&
      masked.Content.Edits == EditKind.Mosaic, "mosaic preserves theme, extra content, and all faults");
Check(Tape.Edit(masked, EditKind.Mosaic, Guid.NewGuid()) is null &&
      Tape.GetEditStatus(masked, EditKind.Mosaic) == EditStatus.AlreadyApplied, "mosaic applies once per revision history");
Check(blackRaw.Content.IsEffectivelyContraband && blackRaw.Content.HasSpecialPremium &&
      TrialTuning.BaseValue(blackRaw) > TrialTuning.BaseValue(masked) &&
      TrialTuning.BaseValue(masked) == TrialTuning.MasterValue, "masked item base estimate excludes the fixture special premium");
var polished = Tape.Edit(masked, EditKind.Denoise, Guid.NewGuid())!;
Check(polished.Recording == masked.Recording && polished.Revision != masked.Revision &&
      polished.Role == TapeRole.Finished && polished.Content.IsBlack &&
      polished.Content.Faults.SequenceEqual(new[] { "fixture-cut" }) &&
      polished.Content.Edits == (EditKind.Mosaic | EditKind.Denoise), "finished tape may be edited again without losing other faults or edits");
var maskedBlank = Tape.Blank(Guid.NewGuid());
var maskedCopyJob = CopyJob.Start(Guid.NewGuid(), polished, maskedBlank)!;
var maskedCopy = Tape.Finish(CopyJob.Read(maskedCopyJob.Encode())!, polished, maskedBlank)!;
var restoredCopy = Tape.Read(maskedCopy.Encode())!;
Check(restoredCopy.Instance == maskedBlank.Instance && restoredCopy.Recording == polished.Recording &&
      restoredCopy.Revision == polished.Revision && restoredCopy.LastJob == maskedCopyJob.Id &&
      restoredCopy.Content.ExtraContent.SequenceEqual(data.ExtraContent) &&
      restoredCopy.Content.Edits == polished.Content.Edits, "masked copy preserves recording, revision, extra content, and edits after serialization");
Check(restoredCopy.Content.IsBlack && !restoredCopy.Content.IsEffectivelyContraband &&
      !restoredCopy.Content.HasSpecialPremium && TapeMarketRules.Baseline(restoredCopy) == TapeMarketRules.Percent(TrialTuning.MasterValue, 80),
      "masked copy stays non-contraband and free of the special premium");
var editedAgain = Tape.Edit(output, EditKind.Mosaic, Guid.NewGuid())!;
Check(editedAgain.Source == output.Source && editedAgain.LastJob == output.LastJob &&
      editedAgain.Instance == output.Instance && editedAgain.Recording == output.Recording,
      "editing an existing copy preserves physical and historical provenance");
Check(RecordingContent.Read("main", "a,a", "", EditKind.None, false, false) is null &&
      RecordingContent.Read("main", "main", "", EditKind.None, false, false) is null &&
      RecordingContent.Read("main", "", "noise", EditKind.Denoise, false, false) is null,
      "ambiguous content and contradictory edited fault states are rejected");
var v2Raw = $"2|{raw.Instance:N}|r|3|{empty}|{empty}|{empty}";
var v2Finished = $"2|{ready.Instance:N}|f|3|{ready.Recording:N}|{empty}|{empty}";
var v2Job = $"2|{job.Id:N}|{ready.Instance:N}|{blank.Instance:N}|{ready.Recording:N}|3|72";
var restoredV2Raw = Tape.Read(v2Raw);
Check(restoredV2Raw?.Content.HasNoise == true && Tape.GetEditStatus(restoredV2Raw, EditKind.Denoise) == EditStatus.RequiresFinished &&
      RoughCut(restoredV2Raw).Content.HasNoise && Tape.Read(v2Finished)?.Revision == ready.Recording &&
      CopyJob.Read(v2Job)?.Matches(Tape.Read(v2Finished), blank) == true,
      "v2 masters require a rough cut while finished payloads and active jobs share a stable synthesized revision");
Check(SpriteKeys.CopierWidth == 3 && SpriteKeys.CopierHeight == 3 &&
      SpriteKeys.Copier(true) == "braindance_duplicator_a" && SpriteKeys.Copier(true, true) == "braindance_duplicator_a_on" &&
      SpriteKeys.Editor(true) == "braindance_editor_a" && SpriteKeys.Editor(true, true) == "braindance_editor_a_on" &&
      SpriteKeys.Editor(false, true) == "editor-placeholder" && SpriteKeys.Copier(false) == "legacy-duplicator",
      "new machine artwork has two states and preserves legacy footprint fallback");
var players = PlayerCatalog.All.ToDictionary(p => p.Id);
Check(players.Count == 3 && players.Keys.All(k => k != "braindance_player_test"), "three stable new product IDs, distinct from legacy placeholder");
Check(players[PlayerCatalog.BasicId].Model == "BDD-100" && players[PlayerCatalog.BasicId].BasePrice == 100, "BDD-100 base value is 100");
Check(players[PlayerCatalog.CarbonId].Model == "BDD-3007X" && players[PlayerCatalog.CarbonId].BasePrice == 250, "BDD-3007X base value is 250");
Check(players[PlayerCatalog.LimitedId].Model == "BDD-LX" && players[PlayerCatalog.LimitedId].BasePrice == 1200, "BDD-LX base value is 1200");
Check(players.Values.Where(p => p.IsLuxury).Select(p => p.Id).SequenceEqual(new[] { PlayerCatalog.LimitedId }), "only BDD-LX uses the native luxury type");
Check(players.Values.Select(p => p.TitleKey).Distinct().Count() == 3 &&
      players.Values.Select(p => p.DescriptionKey).Distinct().Count() == 3 &&
      PlayerCatalog.All.Select(p => p.SpriteKey).Distinct().Count() == 3, "products have distinct localization keys and final art");
Check(PlayerCatalog.Width == 3 && PlayerCatalog.Height == 2, "all new players use a horizontal 3 by 2 footprint");
Check(PlayerCatalog.SpriteForFootprint(players[PlayerCatalog.BasicId], true) == "bdd-100-metal-b",
      "new and reloaded 3x2 BDD-100 use approved metal B");
Check(PlayerCatalog.SpriteForFootprint(players[PlayerCatalog.CarbonId], true) == "bdd-3007x-metal-b-e",
      "new and reloaded 3x2 BDD-3007X use latest metal-B derivative E");
Check(PlayerCatalog.SpriteForFootprint(players[PlayerCatalog.LimitedId], true) == "bdd-lx-metal-b-e",
      "new and reloaded 3x2 BDD-LX use latest metal-B derivative E");
Check(players.Values.Select(p => p.SpriteKey).Distinct().Count() == 3,
      "each player model resolves a distinct approved sprite");
Check(players.Values.All(p => PlayerCatalog.SpriteForFootprint(p, false) == "player-placeholder"),
      "older saved footprints select legacy art and are not expanded");
Check(SpriteKeys.EditorWidth == 3 && SpriteKeys.EditorHeight == 3 &&
      SpriteKeys.Editor(true) == "braindance_editor_a" && SpriteKeys.Editor(false) == "editor-placeholder",
      "new editor uses the supplied A art on a full 3x3 footprint; smaller saved editor uses legacy sprite");
Check(BuybackRules.Width == 2 && BuybackRules.Height == 2 && BuybackRules.TrialSignBaseValue == 300 &&
      BuybackRules.SpriteKey == "braindance_sign_b_on", "sign uses the static B lit art and 300 credit base value");
Check(BuybackRules.ShouldStock(false, false) && !BuybackRules.ShouldStock(true, false) &&
      !BuybackRules.ShouldStock(false, true), "Jackson stocks only if the sign is not owned or already listed");
var forecast = new List<(string ClientId, int Chance, string AttractedItemId)> { ("native_seller", 75, "native_sign") };
BuybackRules.AppendForecast(forecast, BuybackRules.Chances(false, false));
Check(forecast.Count == 1, "no unavailable supplier or cut client appended");
BuybackRules.AppendForecast(forecast, BuybackRules.Chances(false, true));
BuybackRules.AppendForecast(forecast, BuybackRules.Chances(false, true));
Check(forecast.Count == 2 && forecast[0] == ("native_seller", 75, "native_sign") &&
      forecast[1] == (BuybackRules.SupplierId, 75, BuybackRules.SignId),
      "exactly one seller-only prediction, with original entries untouched");
forecast.RemoveAt(1);
var signChances = BuybackRules.Chances(true, true);
BuybackRules.AppendForecast(forecast, signChances);
Check(forecast.Count == 3 && forecast[1] == (BuybackRules.CutClientId, 50, "") &&
      forecast[2] == (BuybackRules.SupplierId, 50, BuybackRules.SignId),
      "both exclusive outcomes appear in the panel");
int signCuts=0, signOrders=0, signSales=0;
for (int role=0; role<100; role++)
    for (int kind=0; kind<100; kind++)
    {
        var guest = BuybackRules.PickGuest(signChances, role);
        if (guest == BuybackRules.CutClientId) signCuts++;
        else if (guest == BuybackRules.SupplierId)
        {
            if (StreetOrder.IsCommission(kind)) signOrders++;
            else signSales++;
        }
    }
Check((signCuts,signSales,signOrders)==(5000,1250,3750), "all 10000 sign outcomes: 50% cutting, 12.5% stock, 37.5% recording");
Check(Enumerable.Range(0,100).All(r =>
    BuybackRules.PickGuest(BuybackRules.Chances(false,true), r) == (r < 75 ? BuybackRules.SupplierId : null) &&
    BuybackRules.PickGuest(BuybackRules.Chances(true,false), r) == (r < 50 ? BuybackRules.CutClientId : null) &&
    BuybackRules.PickGuest(BuybackRules.Chances(false,false), r) == null),
    "one available guest keeps its own chance and a miss never grants a second roll");
var ordinaryOfferId = Guid.NewGuid();
var ordinaryRecording = Guid.NewGuid();
var listedTape = Tape.FromOrdinarySupplier(ordinaryOfferId, ordinaryRecording, 2);
var savedListedTape = Tape.Read(listedTape.Encode());
Check(BuybackRules.IsOrdinaryFinished(savedListedTape) && savedListedTape!.Content.HasEdit(EditKind.Denoise) &&
      savedListedTape.Instance == ordinaryOfferId && savedListedTape.Recording == ordinaryRecording &&
      savedListedTape.Revision == ordinaryRecording && savedListedTape.Source == Guid.Empty && !savedListedTape.Content.HasNoise &&
      TrialTuning.BaseValue(savedListedTape) == TrialTuning.MasterValue, "offer is a persistable normal completed recording at existing value");
Check(!BuybackRules.IsOrdinaryFinished(raw) && !BuybackRules.IsOrdinaryFinished(blank) &&
      !BuybackRules.IsOrdinaryFinished(blackRaw) && !BuybackRules.IsOrdinaryFinished(masked) &&
      !BuybackRules.IsOrdinaryFinished(blackCopy), "raw, blank, inherently black, and masked black are not ordinary supply");
Check(!BlackLampRules.IsNeonAfterCycle(false, true, false, false) &&
      !BlackLampRules.IsNeonAfterCycle(false, true, true, false) &&
      !BlackLampRules.IsNeonAfterCycle(false, false, true, true),
    "neon cannot hijack a vanilla cycle or enter without a registered seller and valid artwork");
Check(BlackLampRules.IsNeonAfterCycle(false, true, true, true) &&
      !BlackLampRules.IsNeonAfterCycle(true, true, false, true),
    "only the stock third-to-first wrap enters neon, and neon exits to the stored first target");
Check(BlackLampRules.Width == 32 && BlackLampRules.Height == 48 && BlackLampRules.MaskPixels == 340 &&
      BlackLampRules.IsInsideMaskBounds(2, 7) && BlackLampRules.IsInsideMaskBounds(29, 22) &&
      !BlackLampRules.IsInsideMaskBounds(1, 7) && !BlackLampRules.IsInsideMaskBounds(29, 23),
    "lamp overlay bounds convert native top-origin art to Unity bottom-origin pixel rows");
var lampAlphas = new byte[BlackLampRules.Width * BlackLampRules.Height];
var originalAlphaProfile = new[] { (52, 78), (103, 56), (153, 74), (204, 44), (255, 88) };
var lampMaskPositions = Enumerable.Range(0, lampAlphas.Length).Where(i =>
    BlackLampRules.IsInsideMaskBounds(i % BlackLampRules.Width, i / BlackLampRules.Width)).ToArray();
int filled = 0;
foreach (var (alpha, pixels) in originalAlphaProfile)
    for (int i = 0; i < pixels; i++) lampAlphas[lampMaskPositions[filled++]] = (byte)alpha;
Check(filled == BlackLampRules.MaskPixels && BlackLampRules.IsValidMask(lampAlphas), "native lamp alpha profile is accepted");
lampAlphas[0] = 52;
Check(!BlackLampRules.IsValidMask(lampAlphas), "cannot spill outside the native lit footprint");
lampAlphas[0] = 0;
lampAlphas[lampMaskPositions[0]] = 255;
Check(!BlackLampRules.IsValidMask(lampAlphas), "cannot flatten the native light opacity profile");
var blackOfferId = Guid.NewGuid();
var blackRecording = Guid.NewGuid();
var blackOffer = Tape.FromBlackSupplier(blackOfferId, blackRecording, 2);
var persistedBlackOffer = Tape.Read(blackOffer.Encode())!;
Check(BlackLampRules.IsBlackOffer(persistedBlackOffer) && persistedBlackOffer.Content.HasEdit(EditKind.Denoise) &&
      persistedBlackOffer.Instance == blackOfferId && persistedBlackOffer.Recording == blackRecording &&
      persistedBlackOffer.Revision == blackRecording && !persistedBlackOffer.Content.HasNoise &&
      persistedBlackOffer.Content.PrimaryTheme == "" && persistedBlackOffer.Content.ExtraContent.Count == 0 &&
      !persistedBlackOffer.Content.HasSpecialPremium && TrialTuning.BaseValue(persistedBlackOffer) == TrialTuning.MasterValue,
    "black seller offers a finished recording with inherent Black, no extra content or new premium");
Check(!BlackLampRules.IsBlackOffer(savedListedTape) && !BlackLampRules.IsBlackOffer(blackRaw) &&
      !BlackLampRules.IsBlackOffer(masked) && !BuybackRules.IsOrdinaryFinished(blackOffer),
    "ordinary, raw and masked items cannot be offered by the black seller, and ordinary seller excludes Black");
var mosaicBlackOffer = Tape.Edit(persistedBlackOffer, EditKind.Mosaic, Guid.NewGuid())!;
var copiedBlackBlank = Tape.Blank(Guid.NewGuid());
var copyOfMosaicOffer = Tape.Finish(CopyJob.Start(Guid.NewGuid(), mosaicBlackOffer, copiedBlackBlank)!,
    mosaicBlackOffer, copiedBlackBlank)!;
Check(copyOfMosaicOffer.Content.IsBlack && copyOfMosaicOffer.Content.IsMosaicked &&
      !copyOfMosaicOffer.Content.IsEffectivelyContraband && !BuybackRules.IsOrdinaryFinished(copyOfMosaicOffer),
    "mosaic and copying preserve inherent Black while suppressing current native contraband");
Check(BlackLampRules.SupplierId != BuybackRules.SupplierId && BlackLampRules.LampId != BuybackRules.SignId,
    "native black lamp invitation is separate from the ordinary buyback sign");
var editInput = RoughCut(Tape.Raw(Guid.NewGuid(), 4));
EditorBatchChecks.Run(Check, editInput);
var chipStationId = 101;
var nightEditorJob = EditorJob.Start(Guid.NewGuid(), editInput, chipStationId, EditKind.Denoise)!;
Check(nightEditorJob.Workload == EditorTuning.Workload(4) && nightEditorJob.Workload > EditorTuning.Workload(2) &&
      EditorTuning.Remaining(0, nightEditorJob.Workload, EditorTuning.BaseSpeed) == 1,
      "editor workload follows complexity and unmodded complexity-four edit takes one powered night");
var fastEdit = EditorTuning.Speed(50, 50);
Check(EditorTuning.Speed(50, 0) > EditorTuning.BaseSpeed && EditorTuning.Speed(0, 50) > EditorTuning.BaseSpeed &&
      EditorTuning.Remaining(0, 24, fastEdit) < EditorTuning.Remaining(0, 24, EditorTuning.BaseSpeed),
      "performance and quality both increase progress and reduce estimated nights");
Check(EditorTuning.Plan(0, nightEditorJob.Workload, nightEditorJob.Workload, EditorTuning.BaseSpeed, false, false) ==
      EditNightStep.PowerNeeded && nightEditorJob.PoweredNights == 0,
      "missing power cannot record a paid night");
Check(EditorTuning.Plan(0, nightEditorJob.Workload, nightEditorJob.Workload, 0, false, true) ==
      EditNightStep.Stalled &&
      EditorTuning.Plan(0, nightEditorJob.Workload, nightEditorJob.Workload, EditorTuning.BaseSpeed, true, true) ==
      EditNightStep.AlreadySpent && EditorTuning.Plan(0, 11, nightEditorJob.Workload, 24, false, true) ==
      EditNightStep.Invalid, "zero speed, duplicate day and bad progress cannot advance");
var paidEditorJob = nightEditorJob.AdvanceNight();
var editJobFromSave = EditorJob.Read(paidEditorJob.Encode())!;
Check(editJobFromSave.PoweredNights == 1 && editJobFromSave.OutputRevision == paidEditorJob.OutputRevision &&
      editJobFromSave.Matches(Tape.Read(editInput.Encode()), chipStationId, EditKind.Denoise),
      "paid night, immutable target and exact inputs survive job serialization");
Check(!editJobFromSave.Matches(editInput, chipStationId + 1, EditKind.Denoise) &&
      !editJobFromSave.Matches(editInput, chipStationId, EditKind.Mosaic) &&
      !editJobFromSave.Matches(RoughCut(Tape.Raw(Guid.NewGuid(), editInput.Complexity), editInput.Recording), chipStationId, EditKind.Denoise) &&
      !editJobFromSave.Matches(Tape.Edit(editInput, EditKind.Mosaic, Guid.NewGuid()), chipStationId, EditKind.Denoise),
      "swapped physical chip, wrong operation, replaced tape and changed revision invalidate the job");
Check(editJobFromSave.Finish(editInput, chipStationId, EditKind.Denoise, editJobFromSave.Workload - 1, editJobFromSave.Workload) == null &&
      nightEditorJob.Finish(editInput, chipStationId, EditKind.Denoise, nightEditorJob.Workload, nightEditorJob.Workload) == null &&
      EditorJob.Read(nightEditorJob.Encode()) == null && EditorJob.Read("invalid-old-editor") == null,
      "partial, never paid and nonsensical saved jobs cannot produce an edit");
var fullyPaidEditor = editJobFromSave.AdvanceNight().AdvanceNight().AdvanceNight();
var completedEdit = fullyPaidEditor.Finish(editInput, chipStationId, EditKind.Denoise, fullyPaidEditor.Workload, fullyPaidEditor.Workload)!;
Check(completedEdit.Role == TapeRole.Finished && completedEdit.Instance == editInput.Instance &&
      completedEdit.Content.HasEdit(EditKind.Denoise) && !completedEdit.Content.HasNoise &&
      fullyPaidEditor.PoweredNights == 4 && fullyPaidEditor.CommittedTo(Tape.Read(completedEdit.Encode())),
      "four paid nights denoise the same finished tape and recognize a committed result on reload");
Check(EditorTuning.Plan(96, 96, 96, 0, true, false) == EditNightStep.Commit &&
      fullyPaidEditor.Finish(completedEdit, chipStationId, EditKind.Denoise, 96, 96) == null &&
      EditorJob.Start(Guid.NewGuid(), completedEdit, chipStationId, EditKind.Denoise) == null,
      "fully paid recovery needs no power and cannot repeat the edit");
Check(EditorJob.Start(Guid.NewGuid(), ready, chipStationId, EditKind.Denoise) == null &&
      EditorJob.Start(Guid.NewGuid(), blank, chipStationId, EditKind.Mosaic) == null,
      "already applied/noise-free inputs and blank carriers cannot start inappropriate edit jobs");
var darkestNightEdit = EditorJob.Start(Guid.NewGuid(), stillBlack, chipStationId, EditKind.Mosaic)!.AdvanceNight();
var maskedOvernight = darkestNightEdit.Finish(stillBlack, chipStationId, EditKind.Mosaic,
    darkestNightEdit.Workload, darkestNightEdit.Workload)!;
Check(maskedOvernight.Instance == stillBlack.Instance && maskedOvernight.Recording == stillBlack.Recording &&
      maskedOvernight.Revision != stillBlack.Revision && maskedOvernight.Content.IsBlack &&
      maskedOvernight.Content.HasEdit(EditKind.Mosaic) && !maskedOvernight.Content.IsEffectivelyContraband,
      "a paid new edit on finished media keeps copyable recording identity and inherent Black");
var approvedStock = EditorCommerceRules.Machines.Concat(EditorCommerceRules.Chips).ToDictionary(p => p.Id);
Check(approvedStock.Count == 33 &&
      approvedStock["braindance_duplicator"].Price == 1200 && approvedStock["braindance_editor"].Price == 500 &&
      approvedStock["braindance_edit_chip_test"].Price == 250 && approvedStock["braindance_mosaic_chip_test"].Price == 750 &&
      approvedStock["braindance_stabilization_chip"].Price == 250 && approvedStock["braindance_dolby_chip"].Price == 450 &&
      approvedStock["braindance_premium_edit_chip"].Price == 600 &&
      approvedStock["braindance_explicit_ad_chip"].Price == 100 && approvedStock["braindance_hidden_ad_chip"].Price == 300,
      "confirmed prices and stable chip IDs");
var jacksonDraws = Enumerable.Range(0,100).Select(i=>EditorCommerceRules.JacksonBatch(i,n=>n-1)).ToArray();
Check(jacksonDraws.Count(b=>b.Length>0)==20 && jacksonDraws.Count(b=>b.Any(p=>!p.IsChip))==5 &&
      jacksonDraws.Where(b=>b.Length>0).All(b=>b.Count(p=>p.IsChip)==2 && b.Distinct().Count()==b.Length && b.All(p=>!p.IsAdvertising)),
      "Jackson: 20% total, 2 distinct normal chips, devices only on 5%");
var retiredStock = EditorCommerceRules.RetiredStock(n=>0);
Check(retiredStock.Length==11 && retiredStock.Count(p=>p.IsChip)==8 && retiredStock.Distinct().Count()==11 &&
      retiredStock.All(p=>!p.IsAdvertising) && EditorCommerceRules.AdvertisingChips.Count==2,
      "retired editor offers three machines and at most 8 distinct non-advertising chips");
var baseRetiredStock = EditorCommerceRules.RetiredStock(n=>n-1);
Check(baseRetiredStock.Count(p=>p.IsChip)==6 && baseRetiredStock.Count(p=>!p.IsChip)==3 &&
      baseRetiredStock.All(p=>!p.IsAdvertising), "retired editor always has six chips even if no extra rolls succeed");
Check(Enumerable.Range(0,100).All(i=>EditorCommerceRules.JacksonBatch(i,_=>0,false).All(p=>p.Id!="braindance_duplicator")) && EditorCommerceRules.JacksonBatch(0,_=>0,true).Any(p=>p.Id=="braindance_duplicator"), "Jackson only offers copier to licensed saves");
Check(EditorCommerceRules.RetiredStock(_=>0,false).All(p=>p.Id!="braindance_duplicator") && EditorCommerceRules.RetiredStock(_=>0,false).Any(p=>p.Id=="braindance_editor"), "retired stock gates only copier");
Check(EditorCommerceRules.ShellPrinterStock.Price==300 &&
      EditorCommerceRules.RetiredStock(_=>0,false).Count(p=>p.Id==EditorCommerceRules.ShellPrinterId)==1 &&
      EditorCommerceRules.RetiredStock(_=>0,true).Count(p=>p.Id==EditorCommerceRules.ShellPrinterId)==1 &&
      Enumerable.Range(0,100).Count(i=>EditorCommerceRules.JacksonBatch(i,n=>n-1,false).Any(p=>p.Id==EditorCommerceRules.ShellPrinterId))==5 &&
      !EditorCommerceRules.JacksonBatch(99,n=>n-1,true).Any(p=>p.Id==EditorCommerceRules.ShellPrinterId),
      "shell printer joins ordinary equipment lottery without copy licence and is always stocked by retired editor");
{
    var eligible = EditorCommerceRules.NormalChips;
    bool preferred = true;
    for (int amount = 0; amount <= eligible.Count; amount++)
    for (int seed = 0; seed < 40; seed++)
    {
        var rng = new Random(seed);
        var control = new Random(seed);
        var shuffle = new Random(seed + 422);
        var owned = eligible.OrderBy(_ => shuffle.Next())
            .Take(amount).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var stock = EditorCommerceRules.RetiredStock(rng.Next, seed % 2 == 0, owned);
        var prior = EditorCommerceRules.RetiredStock(control.Next, seed % 2 == 0);
        var chips = stock.Where(p => p.IsChip).ToArray();
        int missing = Math.Min(eligible.Count - amount, chips.Length);
        preferred &= stock.Length == prior.Length && chips.Select(p => p.Id).Distinct().Count() == chips.Length &&
            chips.All(p => eligible.Contains(p)) && chips.Take(missing).All(p => !owned.Contains(p.Id)) &&
            chips.Skip(missing).All(p => owned.Contains(p.Id)) &&
            stock.Where(p => !p.IsChip).SequenceEqual(prior.Where(p => !p.IsChip)) &&
            (amount != 0 && amount != eligible.Count || stock.SequenceEqual(prior));
    }
    Check(preferred, "retired stock prioritizes every missing chip within unchanged licensed slots, counts and pool");
}
int firstRetired = EditorCommerceRules.RetiredFirstDueOnUnlock(12, -1, -1);
Check(firstRetired == 13 && !EditorCommerceRules.MayQueueRetired(true, 12, firstRetired, -1, false) &&
      EditorCommerceRules.MayQueueRetired(true, 13, firstRetired, -1, false) &&
      EditorCommerceRules.CanOfferRetired(true, 13, firstRetired, -1) &&
      !EditorCommerceRules.MayQueueRetired(false, 13, firstRetired, -1, false),
      "first paid referral visits next calendar day, even when it is not Thursday");
Check(EditorCommerceRules.RetiredFirstDueOnUnlock(10, -1, -1) == 11 &&
      EditorCommerceRules.MayQueueRetired(true, 11, 11, -1, false) &&
      !EditorCommerceRules.MayQueueRetired(true, 11, 11, -1, true) &&
      !EditorCommerceRules.CanOfferRetired(true, 11, 11, 11) &&
      !EditorCommerceRules.MayQueueRetired(true, 12, 11, 11, false) &&
      EditorCommerceRules.MayQueueRetired(true, 18, 11, 11, false),
      "a Thursday introduction and weekly visit share one queue entry and one fulfillment");
Check(EditorCommerceRules.RetiredFirstDueOnUnlock(11, -1, -1) == 12 &&
      !EditorCommerceRules.CanOfferRetired(true, 11, 12, -1) &&
      EditorCommerceRules.CanOfferRetired(true, 12, 12, -1),
      "unlocking on Thursday after opening cannot trigger an extra same-day visit");
Check(EditorCommerceRules.RetiredFirstDueOnOpening(16, 13, -1) == 13 &&
      EditorCommerceRules.RetiredFirstDueOnUnlock(16, 13, -1) == 13 &&
      EditorCommerceRules.MayQueueRetired(true, 16, 13, -1, false) &&
      !EditorCommerceRules.MayQueueRetired(true, 16, 13, -1, true),
      "unoffered intro remains durable across a missed opening, an empty counter offer, and queue reload");
Check(EditorCommerceRules.RetiredFirstDueOnOpening(15, -1, -1) == 15 &&
      EditorCommerceRules.MayQueueRetired(true, 15, 15, -1, false) &&
      EditorCommerceRules.RetiredFirstDueOnOpening(15, -1, 11) == -1 &&
      !EditorCommerceRules.MayQueueRetired(true, 15, -1, 11, false) &&
      EditorCommerceRules.MayQueueRetired(true, 18, -1, 11, false),
      "legacy visits with no recorded offer get the next opening; fulfilled old saves remain weekly");
var holidayTheme = new PrimaryDefinition("vacation", "度假", false, 0, 0, 100, 500, 25);
Check(holidayTheme.Valid() && holidayTheme.SamplingCount == 17 &&
      holidayTheme.SampleBase(0) == 100 && holidayTheme.SampleBase(16) == 500 &&
      !holidayTheme.MatchesBase(101) && !holidayTheme.MatchesBase(525), "vacation value is one of 17 approved fixed samples");
var holidayMaster = holidayTheme.CreateLegalFinished(Guid.NewGuid(), Guid.NewGuid(), 2, holidayTheme.SampleBase(5))!;
var holidayLoaded = Tape.Read(holidayMaster.Encode())!;
var editedHoliday = Tape.Edit(holidayLoaded, EditKind.Mosaic, Guid.NewGuid())!;
var holidayBlank = Tape.Blank(Guid.NewGuid());
var holidayCopy = Tape.Finish(CopyJob.Start(Guid.NewGuid(), editedHoliday, holidayBlank)!, editedHoliday, holidayBlank)!;
Check(holidayMaster.Content.PrimaryTheme == "vacation" && holidayLoaded.Content.RecordedPrimaryBase == 225 &&
      editedHoliday.Content.RecordedPrimaryBase == 225 && holidayCopy.Content.RecordedPrimaryBase == 225 &&
      TrialTuning.BaseValue(holidayLoaded) == 225, "catalog price is written once, survives save/edit/copy, and is used for supplied originals");
Check(TrialTuning.BaseValue(holidayCopy) == 225 && Tape.Read(ready.Encode())?.Content.RecordedPrimaryBase == null &&
      ready.Encode().StartsWith("3|") && holidayMaster.Encode().StartsWith("4|"), "old recording and unresolved finished-copy pricing stay unchanged");
var highTheme = new PrimaryDefinition("murder", "杀人", true, 3, 1500, 0, 0, 0);
var blackActorRaw = highTheme.CreateRaw(Guid.NewGuid(), 2, 1500, "heavy-gore", special: true)!;
var maskedActor = Tape.Edit(RoughCut(Tape.Read(blackActorRaw.Encode())), EditKind.Mosaic, Guid.NewGuid())!;
Check(highTheme.CreateLegalFinished(Guid.NewGuid(), Guid.NewGuid(), 2, 1500) == null &&
      maskedActor.Content.IsBlack && maskedActor.Content.OriginalContrabandLevel == 3 &&
      maskedActor.Content.EffectiveContrabandLevel == 0 && maskedActor.Content.RecordedPrimaryBase == 1500,
      "civilian supplier rejects Black, mosaic preserves its underlying theme and base but not current contraband");
Check(ConfirmedThemeRules.TrySelectDistinct(new[] { holidayTheme, highTheme,
      new PrimaryDefinition("dream", "梦境", false, 0, 150, 0, 0, 0) }, 3, _ => 0, out var candidates) &&
      candidates.Select(v => v.Id).Distinct().Count() == 3 && ConfirmedThemeRules.ActorQuote(225) == 169 &&
      ConfirmedThemeRules.ActorQuote(150) == 113,
      "distinct actor topics and positive half-credit rounding away from zero");
foreach (var plan in new[] { EditorPlan.EditorPending, EditorPlan.EditorDelivered })
    Check(EditorServiceRules.PendingGifts(true, 0, plan) == StarterGift.Chip &&
        EditorServiceRules.PendingGifts(true, 4, plan) == StarterGift.Chip &&
        EditorServiceRules.PendingGifts(true, 2, plan) == StarterGift.None &&
        EditorServiceRules.PendingGifts(false, 0, plan) == StarterGift.None,
        "new editor plan neither gives nor consumes the apprentice handbook: " + plan);
var fullBagGift = EditorServiceRules.MarkDelivered(0, StarterGift.Chip, false);
var chipOnly = EditorServiceRules.MarkDelivered(fullBagGift, StarterGift.Chip, true);
Check(EditorServiceRules.PendingGifts(false, 0, EditorPlan.LegacyCutter) == StarterGift.None &&
      EditorServiceRules.PendingGifts(true, 0, EditorPlan.LegacyCutter) == (StarterGift.Chip | StarterGift.Handbook) &&
      fullBagGift == 0 && chipOnly == 2 && EditorServiceRules.PendingGifts(true, chipOnly, EditorPlan.LegacyCutter) == StarterGift.Handbook &&
      EditorServiceRules.MarkDelivered(0, (StarterGift)1, true) == 0 &&
      EditorServiceRules.PendingGifts(true, 6, EditorPlan.LegacyCutter) == StarterGift.None,
      "gift records only confirmed physical placements and retries just the undelivered item");
Check(EditorServiceRules.MarkDelivered(3, StarterGift.Handbook, false) == 3 &&
      EditorServiceRules.PendingGifts(false, 3, EditorPlan.LegacyCutter) == StarterGift.None &&
      EditorServiceRules.MarkDelivered(3, StarterGift.Handbook, true) == 7 &&
      EditorServiceRules.PendingGifts(true, 7, EditorPlan.LegacyCutter) == StarterGift.None,
      "legacy editor owners get only the handbook, retry a full counter and never receive a second book");
Check(Enumerable.Range(0, 8).All(bits =>
      EditorServiceRules.MarkDelivered(bits | 16, StarterGift.Handbook, true) == (bits | 20) &&
      EditorServiceRules.PendingGifts(true, bits | 4, EditorPlan.LegacyCutter) == (StarterGift)(2 & ~bits)) &&
      EditorServiceRules.MarkDelivered(0, StarterGift.All, true) == 0,
      "book delivery preserves every legacy or unknown bit and cannot mark a combined grant");
Check(EditorServiceRules.EditorIntroduction == 650 && EditorServiceRules.ApprenticeIntroduction == 400 && EditorServiceRules.UpperIntroduction == 500 &&
      EditorServiceRules.DarkIntroduction == 800 && EditorServiceRules.CopyLicenseIntroduction == 800 && !EditorServiceRules.CanPay(799, 800) &&
      EditorServiceRules.CanPay(800, 800), "Wild services retain base prices; cash affordability is for bookings, not Wild unlocks");
Check(EditorServiceRules.UpperInterval == 4 && EditorServiceRules.DarkInterval == 7 &&
      !EditorServiceRules.CanSchedule(5, 2, EditorServiceRules.UpperInterval, false) &&
      EditorServiceRules.CanSchedule(6, 2, EditorServiceRules.UpperInterval, false) &&
      !EditorServiceRules.CanSchedule(8, 2, EditorServiceRules.DarkInterval, false) &&
      EditorServiceRules.CanSchedule(9, 2, EditorServiceRules.DarkInterval, false) &&
      !EditorServiceRules.CanSchedule(9, 2, EditorServiceRules.DarkInterval, true) &&
      EditorServiceRules.NextDay(6) == 7, "booking uses stored paid day with exact upper +4 and dark +7 thresholds");
ActorNightAvailability NightView(ActorTier tier, int day, ActorContractState? state = null, int lastPaid = 2,
    bool unlocked = true, bool roster = true, bool unreadable = false) =>
    ActorNightAvailability.For(tier, unlocked, roster, unreadable, state, day, lastPaid);
Check(!NightView(ActorTier.Upper, 7, unlocked: false).Visible &&
      NightView(ActorTier.Upper, 7, lastPaid: -1).IsReady &&
      NightView(ActorTier.Dark, 7, lastPaid: -1).IsReady, "only locked services disappear; new unlocked services remain available");
var upperCooldownView = NightView(ActorTier.Upper, 3, ActorContractState.AwaitingChoice);
var darkCooldownView = NightView(ActorTier.Dark, 3, ActorContractState.AwaitingDelivery);
Check(upperCooldownView.Visible && upperCooldownView.Status == ActorNightStatus.CoolingDown &&
      upperCooldownView.RemainingDays == 3 && !upperCooldownView.DisabledWithoutCountdown &&
      darkCooldownView.RemainingDays == 6 && !darkCooldownView.IsReady &&
      NightView(ActorTier.Upper, 5, ActorContractState.Delivered).RemainingDays == 1 &&
      NightView(ActorTier.Dark, 8, ActorContractState.Declined).RemainingDays == 1,
    "pending or early-finished bookings still display real remaining days until the interval expires");
var upperWaitingView = NightView(ActorTier.Upper, 6, ActorContractState.AwaitingChoice);
var darkWaitingView = NightView(ActorTier.Dark, 9, ActorContractState.AwaitingDelivery);
Check(upperWaitingView.Visible && upperWaitingView.Status == ActorNightStatus.Pending &&
      upperWaitingView.RemainingDays == 0 && upperWaitingView.DisabledWithoutCountdown &&
      darkWaitingView.Visible && darkWaitingView.Status == ActorNightStatus.Pending &&
      darkWaitingView.RemainingDays == 0 && darkWaitingView.DisabledWithoutCountdown,
    "unresolved choice and pickup remain visible and cannot book again after the actual cooldown ends");
Check(NightView(ActorTier.Upper, 6, ActorContractState.Delivered).IsReady &&
      NightView(ActorTier.Dark, 9, ActorContractState.Declined).IsReady &&
      NightView(ActorTier.Upper, 6, roster: false).Status == ActorNightStatus.Unavailable &&
      NightView(ActorTier.Dark, 9, ActorContractState.AwaitingChoice, unreadable: true).Status == ActorNightStatus.Unavailable,
    "resolved bookings become available exactly on the threshold, while unusable data is not called pending");
var actorOptions = new[] { new ActorOption("vacation", 225), new ActorOption("dream", 150),
    new ActorOption("food", 250) };
var actorBooking = ActorContract.Start(Guid.NewGuid(), ActorTier.Upper, 4, 0, 50, true, true, false, actorOptions)!;
Check(ActorContract.MayUnlock(ActorTier.Upper, true, false, false) &&
      !ActorContract.MayUnlock(ActorTier.Dark, true, false, false) && ActorContract.MayUnlock(ActorTier.Dark, true, true, false) &&
      actorBooking.Due == 5 && actorBooking.Options.Select(o => o.QuoteFor(Array.Empty<string>())).SequenceEqual(new[] {94, 75, 113}),
      "actor service dependency and next-day fixed three-option quotes");
Check(ActorContract.Start(Guid.NewGuid(), ActorTier.Upper, 4, 0, 49, true, true, false, actorOptions) == null &&
      ActorContract.Start(Guid.NewGuid(), ActorTier.Dark, 4, 2, 200, true, true, false, actorOptions) == null &&
      ActorContract.Start(Guid.NewGuid(), ActorTier.Dark, 7, 0, 199, true, true, false, actorOptions) == null &&
      ActorContract.Start(Guid.NewGuid(), ActorTier.Dark, 7, 0, 200, true, true, false, actorOptions) != null &&
      ActorContract.Start(Guid.NewGuid(), ActorTier.Upper, 4, 0, 100, true, true, false,
          new[] {actorOptions[0], actorOptions[0], actorOptions[1]}) == null,
      "actor booking cannot bypass credits, minimum tier interval or unique options");
Check(actorBooking.Choose(0, 4, 94, true, Array.Empty<string>()) == null &&
      actorBooking.Choose(0, 5, 93, true, Array.Empty<string>()) == null &&
      actorBooking.Choose(0, 5, 94, false, Array.Empty<string>()) == null &&
      actorBooking.Decline(5)?.State == ActorContractState.Declined,
      "appointment waits until due, rejects insufficient or unconfirmed payment, and permits decline");
var actorDelivery = actorBooking.Choose(0, 5, 169, true, new[] {"single-pov"})!;
var contractTape = actorDelivery.BuildDelivery(6, holidayTheme, 2, special: false)!;
Check(actorDelivery.BuildDelivery(5, holidayTheme, 2, special: false) == null &&
      actorDelivery.BuildDelivery(6, highTheme, 2, special: false) == null &&
      contractTape.Role == TapeRole.Raw && contractTape.Instance == actorDelivery.Id &&
      contractTape.Content.PrimaryTheme == "vacation" && contractTape.Content.RecordedPrimaryBase == 225 &&
      contractTape.Content.ExtraContent.SequenceEqual(new [] {"single-pov"}),
      "actor sends one matched unedited master with original rolled amount and separate extras on next day");
Check(actorDelivery.MarkDelivered(false).State == ActorContractState.AwaitingDelivery &&
      actorDelivery.MarkDelivered(true).BuildDelivery(7, holidayTheme, 2, special: false) == null,
      "full inventory does not clear actor delivery and successful transfer cannot recreate the master");
var priceLookup = new Dictionary<string, PrimaryDefinition> {
  ["vacation"] = holidayTheme, ["dream"] = new PrimaryDefinition("dream", "梦境", false, 0, 150, 0, 0, 0),
  ["food"] = new PrimaryDefinition("food", "美食", false, 0, 250, 0, 0, 0)
};
foreach (var tier in new[] { ActorTier.Upper, ActorTier.Dark })
{
    var free = ActorContract.Start(Guid.NewGuid(), tier, 10, -1, 0, true, true, false, actorOptions, sponsored: true)!;
    var reload = ActorContract.Read(free.Encode(), id => priceLookup.GetValueOrDefault(id))!;
    Check(reload.Sponsored && reload.Due == 11 && reload.Quote(0, new[] { "single-pov" }) == 0 &&
        reload.Choose(0, 10, 0, true, Array.Empty<string>()) == null &&
        ActorNightAvailability.For(tier, true, true, false, reload.State, 10, 10).Status == ActorNightStatus.CoolingDown,
        "sponsored first visit persists, arrives next day and blocks a second overnight booking: " + tier);
    var accepted = reload.Choose(0, 11, 0, true, new[] { "single-pov" })!;
    var pending = ActorContract.Read(accepted.Encode(), id => priceLookup.GetValueOrDefault(id))!;
    Check(pending.Sponsored && pending.Due == 11 && pending.BuildDelivery(10, holidayTheme, 2, false) == null &&
        pending.BuildDelivery(11, holidayTheme, 2, false)?.Instance == reload.Id &&
        pending.MarkDelivered(true).BuildDelivery(12, holidayTheme, 2, false) == null &&
        reload.Decline(11)?.Sponsored == true,
        "sponsored order needs no funds, and keeps ordinary one-time delivery and decline rules: " + tier);
}
PrimaryDefinition? LookupActorTheme(string key) => priceLookup.GetValueOrDefault(key);
var restoredActor = ActorContract.Read(actorDelivery.Encode(), LookupActorTheme)!;
Check(restoredActor.Id == actorDelivery.Id && restoredActor.State == ActorContractState.AwaitingDelivery &&
      restoredActor.Due == 6 && restoredActor.Selected?.RolledBase == 225 &&
      restoredActor.BuildDelivery(6, holidayTheme, 2, false)?.Content.ExtraContent.SequenceEqual(new[] {"single-pov"}) == true,
      "actor persisted quote restores same actor decision, date, deliverable ID, rolled price and extras");
Check(ActorContract.Read(actorDelivery.Encode().Replace("vacation:225", "vacation:226"), LookupActorTheme)?.Selected?.RolledBase == 226 &&
      ActorContract.Read(actorDelivery.Encode().Replace("dream:150", "vacation:225"), LookupActorTheme) == null,
      "actor storage preserves already agreed price across changed tuning and rejects duplicate options");
Check(!EditorServiceRules.MayRegisterAuthorsUpgrade(false, false) &&
      !EditorServiceRules.MayRegisterAuthorsUpgrade(true, false) &&
      !EditorServiceRules.MayRegisterAuthorsUpgrade(false, true) &&
      EditorServiceRules.MayRegisterAuthorsUpgrade(true, true),
      "the title and partially initialized store cannot register Wild upgrades");
var vanillaRow = new ActorOption("native-service", 100);
var actorUiRow = new ActorOption("actor-test", 100);
var foreignCollision = new ActorOption("native-service", 200);
var listForUi = new List<ActorOption> { vanillaRow };
using (var outerDraw = new TemporaryRows<ActorOption>(listForUi, x => x.Theme, actorUiRow, foreignCollision))
{
    using (var nestedRefresh = new TemporaryRows<ActorOption>(listForUi, x => x.Theme, actorUiRow))
        Check(listForUi.Count == 2 && ReferenceEquals(listForUi[0], vanillaRow) &&
            ReferenceEquals(listForUi[1], actorUiRow), "temporary nightly rows never overwrite any existing ID or duplicate on nested vanilla refresh");
    Check(listForUi.Count == 2, "nested UI refresh must not remove its parent UI rows");
}
Check(listForUi.Count == 1 && ReferenceEquals(listForUi[0], vanillaRow),
    "nightly actor rows are absent outside the native UI draw and cannot be charged twice");
Check(EditorServiceRules.NeedsWildRegistration(false, true) &&
      EditorServiceRules.NeedsWildRegistration(true, false) &&
      !EditorServiceRules.NeedsWildRegistration(true, true),
      "cold load with an ES3 row but no runtime definition re-registers without resetting purchases");
Check(ActorPortrait.ForTier(ActorTier.Upper) == "femaleUpper1" &&
      ActorPortrait.ForTier(ActorTier.Dark) == "maleBM3", "both actors use the exact verified native aliases rather than the exported filenames");
Check(actorDelivery.PortraitKey == actorBooking.PortraitKey &&
      restoredActor.PortraitKey == actorBooking.PortraitKey &&
      restoredActor.MarkDelivered(true).PortraitKey == actorBooking.PortraitKey &&
      actorBooking.Decline(5)?.PortraitKey == actorBooking.PortraitKey,
    "quote, reload, decline and delivery use the identical service portrait");
var oldActorParts = actorBooking.Encode().Split('|');
var legacyActor = ActorContract.Read(actorBooking.Encode(), LookupActorTheme);
Check(oldActorParts.Length == 8 && oldActorParts[0] == "1" && legacyActor?.PortraitKey == "femaleUpper1" &&
      legacyActor.Options.Select((o,i) => o.QuoteFor(legacyActor.PlanExtras(i,false))).SequenceEqual(
          actorBooking.Options.Select((o,i) => o.QuoteFor(actorBooking.PlanExtras(i,false)))) &&
      legacyActor.Due == actorBooking.Due,
    "the saved appointment schema stays v1; portrait correction cannot change the quote or due day");
Check(ActorContract.Start(Guid.NewGuid(), ActorTier.Dark, 9, 2, 300, true, true, false, actorOptions)?.PortraitKey == "maleBM3",
    "a different contract ID cannot consume run RNG or change a tier's fixed portrait");
MarketChecks.Run(Check);
SupplyChecks.Run(Check);
ActorPortraitChecks.Run(Check);
SurplusValueChecks.Run(Check);
StreetOrderChecks.Run(Check);
CounterDialogueChecks.Run(Check);
UpperActorChecks.Run(Check);
BuyerRequestChecks.Run(Check);
ActorCounterChecks.Run(Check);
RoughCutChecks.Run(Check);
RentalEditorChecks.Run(Check);
Check(TapeMarketRules.MayVisitForBlackTape(blackCopy) &&
    TapeMarketRules.MayVisitForBlackTape(maskedActor) && TapeMarketRules.MayVisitForBlackTape(persistedBlackOffer),
    "both new visitors buy finished black tapes regardless of theme, editing, or current contraband");
Check(!TapeMarketRules.MayVisitForBlackTape(blackRaw) &&
    !TapeMarketRules.MayVisitForBlackTape(blackBlank) && !TapeMarketRules.MayVisitForBlackTape(savedListedTape) &&
    !TapeMarketRules.MayVisitForBlackTape(null), "new visitor demand excludes regular tapes, unfinished tapes and other goods");
foreach (int level in new[] { 1, 2, 3 })
{
    var theme = new PrimaryDefinition("new-visitor-theme-" + level, "Test", true, level, 600, 0, 0, 0);
    var visitorRaw = theme.CreateRaw(Guid.NewGuid(), 2, 600, "", special: false)!;
    var disc = RoughCut(visitorRaw);
    Check(TapeMarketRules.MayVisitForBlackTape(disc), "new visitors buy black-tape contraband grade " + level);
}
Check(TapeMarketRules.VisitingBlackBudget(200, 175) == 200 &&
    TapeMarketRules.VisitingBlackBudget(200, 2700) == 2700 &&
    TapeMarketRules.VisitingBlackBudget(420, 2700) == 2700 &&
    TapeMarketRules.VisitingBlackBudget(420, int.MaxValue) == int.MaxValue / 16,
    "tourists retain the highest displayed black disc as a floor without budget overflow");
var falseLabelBlack = Tape.Edit(blackCopy, EditKind.Rental, Guid.NewGuid())!;
var falseLabelMasked = Tape.Edit(maskedActor, EditKind.Rental, Guid.NewGuid())!;
var falseLabelOrdinary = Tape.Edit(savedListedTape, EditKind.Rental, Guid.NewGuid())!;
Check(TapeMarketRules.ExemptFalseRentalLabel(falseLabelBlack, tourist: true) &&
    TapeMarketRules.ExemptFalseRentalLabel(falseLabelMasked, tourist: true),
    "tourist false-label exemption applies to unmasked and masked black finished discs");
Check(!TapeMarketRules.ExemptFalseRentalLabel(falseLabelBlack, tourist: false) &&
    !TapeMarketRules.ExemptFalseRentalLabel(falseLabelMasked, tourist: false) &&
    !TapeMarketRules.ExemptFalseRentalLabel(falseLabelOrdinary, tourist: true),
    "false-label exemption does not change other factions or ordinary braindance");
var signatureBefore = Tape.Edit(RoughCut(highTheme.CreateRaw(Guid.NewGuid(), 2, 1500, "", special: false)),
    EditKind.PremiumEdit, Guid.NewGuid())!;
var signatureJob = EditorJob.Start(Guid.NewGuid(), signatureBefore, 37, EditKind.BiancaStyle)!.AdvanceNight();
var signatureReload = EditorJob.Read(signatureJob.Encode())!;
var signatureAfter = signatureReload.Finish(signatureBefore, 37, EditKind.BiancaStyle,
    signatureReload.Workload, signatureReload.Workload)!;
var signatureSaved = Tape.Read(signatureAfter.Encode())!;
var signatureBlank = Tape.Blank(Guid.NewGuid());
var signatureCopy = Tape.Finish(CopyJob.Start(Guid.NewGuid(), signatureSaved, signatureBlank)!,
    signatureSaved, signatureBlank)!;
Check(signatureReload.CommittedTo(signatureAfter) && signatureSaved.Content.HasEdit(EditKind.BiancaStyle) &&
    signatureSaved.Content.HasEdit(EditKind.PremiumEdit) && signatureCopy.Content.HasEdit(EditKind.BiancaStyle) &&
    TapeMarketRules.Baseline(signatureSaved) == TapeMarketRules.Baseline(signatureBefore) + 300 &&
    TapeMarketRules.EditContribution(signatureSaved.Content, EditKind.PremiumEdit) == 200 &&
    Tape.Edit(signatureSaved, EditKind.BiancaStyle, Guid.NewGuid()) == null,
    "signature edit is a separate, persisted +300 edit and cannot stack with itself");
var signatureLegacy = Tape.Edit(blackCopy, EditKind.BiancaStyle, Guid.NewGuid())!;
Check(TapeMarketRules.Baseline(signatureLegacy) == TapeMarketRules.Baseline(blackCopy) + 240,
    "legacy copies receive 80% of the signature adjustment");
BlackBuyerOddsChecks.Run(Check);
BetterFeelBatchChecks.Run(Check);
BetterFeelCheckoutChecks.Run(Check);
var cfgWarnings = new List<string>();
Balance.Load("# note\nitems.copier_price=725\nservices.editor_unlock=3200\nbetterfeel.order_tapes=5\nitems.chip_explicit_ad_price=150\nitems.chip_hidden_ad_price=350\nbetterfeel.first_pair_discount=20\nactors.quote_percent=200\nunrelated=x\nconflict=1\nconflict=2\nrange=101", cfgWarnings.Add);
Check(EditorCommerceRules.CopierPrice == 725 && EditorServiceRules.EditorIntroduction == 3200 &&
    BetterFeelCheckout.IntroPairPrice == 400 && ConfirmedThemeRules.ActorQuote(250) == 500,
    "configured services, items, wholesale total and actor quote reach gameplay rules");
Check(EditorCommerceRules.Machines[0].Price == 725 &&
    EditorCommerceRules.AdvertisingChips.Single(p => p.Edit == EditKind.ExplicitAdvertising).Price == 150 &&
    EditorCommerceRules.AdvertisingChips.Single(p => p.Edit == EditKind.HiddenAdvertising).Price == 350,
    "catalog built before the asset hook still uses loaded prices");
Check(Balance.Int("conflict", 8, 0, 100, "test") == 8 &&
    Balance.Int("range", 9, 0, 100, "test") == 9 && cfgWarnings.Count == 3,
    "malformed, duplicate and out-of-range config entries are isolated");
Balance.Load(null);
Check(EditorCommerceRules.CopierPrice == 1200 && EditorServiceRules.EditorIntroduction == 650 &&
    BetterFeelCheckout.IntroPairPrice == 360, "reset restores built-in defaults");
Console.WriteLine($"Passed {count}/{count} checks.");
