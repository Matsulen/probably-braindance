using BraindanceExpansion;

internal static class ExpandedTraitChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Tape Media(string extras) => Tape.FromRecordedSupplier(Tape.Raw(Guid.NewGuid(), 2,
            RecordingContent.Read("food", extras, "", EditKind.None, false, false, 250, 0)!), Guid.NewGuid())!;
        var media = Media("");
        check(ExpandedTraits.Extras.Length == 20 && ExpandedTraits.Edits.Length == 20, "20 distinct expansions in each catalog");
        foreach (var def in ExpandedTraits.Extras)
        {
            var tape = Media(def.Id);
            check(TapeMarketRules.Baseline(tape) == 250 + def.Value &&
                TapeComplexity.Score(tape) == TapeComplexity.Score(media) + ExpandedTraits.Tier(def.Value) &&
                BuyerRequest.Delta(tape, false, "", "food", def.Id) == 30 &&
                Tape.Read(tape.Encode())?.Content.ExtraContent.Single() == def.Id,
                "extra price, complexity, buyer request and save: " + def.Id);
        }
        foreach (var def in ExpandedTraits.Edits)
        {
            var tape = def.Required == null ? media : Media(def.Required);
            var chip = EditorCommerceRules.NormalChips.Single(p => p.Edit == def.Kind);
            var started = EditorJob.Start(Guid.NewGuid(), tape, 27, chip.Edit)!;
            var job = EditorJob.Read(started.AdvanceNight().Encode())!;
            var finished = job.Finish(tape, 27, chip.Edit, job.Workload, job.Workload)!;
            var reload = Tape.Read(finished.Encode())!;
            var blank = Tape.Blank(Guid.NewGuid());
            var copy = Tape.Finish(CopyJob.Start(Guid.NewGuid(), reload, blank)!, reload, blank)!;
            check(chip.Price == 50 + 2 * def.Value && chip.TraitLabel != chip.Label &&
                EditorCommerceRules.TryGetChip(chip.Id, out var registered) && ReferenceEquals(chip, registered) &&
                job.Workload == EditorTuning.Workload(TapeComplexity.Score(tape) + ExpandedTraits.Tier(def.Value)) &&
                job.CommittedTo(reload) && copy.Content.HasEdit(def.Kind) &&
                Tape.Edit(reload, def.Kind, Guid.NewGuid()) == null &&
                TapeComplexity.Score(reload) == TapeComplexity.Score(media) + ExpandedTraits.Tier(def.Value) &&
                TapeMarketRules.Baseline(reload) == 250 + def.Value &&
                (def.Required == null || !reload.Content.ExtraContent.Contains(def.Required)) &&
                (def.Required == null || Tape.GetEditStatus(media, def.Kind) == EditStatus.MissingSourceTrait),
                "chip stock, job, price, persistence, copy and no stacking: " + def.Kind);
        }
        var observed = new HashSet<EditKind>();
        var random = new Random(92);
        for (int i = 0; i < 500; i++)
            observed.UnionWith(EditorCommerceRules.RetiredStock(n => random.Next(n)).Select(p => p.Edit));
        check(ExpandedTraits.Edits.All(x => observed.Contains(x.Kind)), "all new chips can appear in the standard retired stock path");
        var all = ExpandedTraits.Edits.Aggregate(EditKind.None, (bits, entry) => bits | entry.Kind);
        var everyEdit = RecordingContent.Read("food", "", "", all, false, false, 250, 0)!;
        // Exercise both high-bit and combined bit patterns without changing legacy save versions.
        var large = media.Encode().Split('|');
        large[11] = ((uint)everyEdit.Edits).ToString(System.Globalization.CultureInfo.InvariantCulture);
        check(Tape.Read(string.Join("|", large))?.Content.Edits == all &&
            RecordingContent.Read("food", "", "", all | EditKind.RoughCut, false, false, 250, 0) == null,
            "combined high bits round trip and do not admit editor-only operations");
        check(EditorTuning.Workload(media, EditKind.SensoryRemapping) >
              EditorTuning.Workload(media, EditKind.ColorCorrection),
            "higher-value editing chip takes more work on the same recording");
        CheckConfigured(check, media);
    }

    private static void CheckConfigured(Action<bool,string> check, Tape media)
    {
        Balance.Load("tape.editValue.ColorCorrection=120\ncomplexity.edit.ColorCorrection=4");
        try
        {
            var edited = Tape.Edit(media, EditKind.ColorCorrection, Guid.NewGuid())!;
            check(TapeMarketRules.Baseline(edited) == 370 &&
                  TapeComplexity.Score(edited) == TapeComplexity.Score(media) + 4 &&
                  EditorTuning.Workload(media, EditKind.ColorCorrection) == EditorTuning.Workload(TapeComplexity.Score(media) + 4),
                  "configured supplemental value and work affect real valuation and job creation");
        }
        finally { Balance.Load(null); }
    }
}
