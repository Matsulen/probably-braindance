using BraindanceExpansion;

internal static class RoughCutChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var content = RecordingContent.Read("body-horror", "single-pov,heavy-gore", "noise,rough-cut",
            EditKind.None, true, true, 1500, 3)!;
        var raw = Tape.Raw(Guid.NewGuid(), 3, content);
        var revision = Guid.NewGuid();
        var blank = Tape.Blank(Guid.NewGuid());
        var finished = Tape.Edit(raw, EditKind.RoughCut, revision)!;
        check(raw.Role == TapeRole.Raw && finished.Role == TapeRole.Finished &&
            finished.Instance == raw.Instance && finished.Complexity == raw.Complexity &&
            finished.Source == raw.Source && finished.LastJob == raw.LastJob &&
            finished.Recording == revision && finished.Revision == revision,
            "rough cut finishes the exact same master and assigns only the recording IDs the finished role requires");
        check(ReferenceEquals(finished.Content, raw.Content) &&
            finished.Content.ExtraContent.SequenceEqual(raw.Content.ExtraContent) &&
            finished.Content.Faults.SequenceEqual(raw.Content.Faults) &&
            finished.Content.IsBlack && finished.Content.HasSpecialTag &&
            finished.Content.EffectiveContrabandLevel == raw.Content.EffectiveContrabandLevel &&
            TapeMarketRules.Baseline(finished) == 1650 && TapeMarketRules.Baseline(raw) == 825,
            "black master keeps all traits and faults and carries half of the finished valuation");
        var floor = Tape.Raw(Guid.NewGuid(), 1, RecordingContent.Read("food", "", "noise", EditKind.None, false, false, 100, 0));
        var legacy = Tape.Raw(Guid.NewGuid(), 1);
        check(TapeMarketRules.Baseline(floor) == 50 &&
              TapeMarketRules.Baseline(Tape.Edit(floor,EditKind.RoughCut,Guid.NewGuid())!) == 100 &&
              TapeMarketRules.Baseline(Tape.Read(legacy.Encode())!) == TapeMarketRules.Percent(TrialTuning.BaseValue(legacy),50) &&
              TapeMarketRules.Baseline(blank) == TrialTuning.BaseValue(blank),
              "floor applies before halving, legacy masters are halved once and blanks keep their value");
        var restored = Tape.Read(finished.Encode())!;
        check(restored.Role == TapeRole.Finished && restored.Content.Edits == EditKind.None &&
            restored.Content.HasNoise && restored.Content.RecordedPrimaryBase == 1500 &&
            restored.Content.OriginalContrabandLevel == 3 && restored.Content.ExtraContent.SequenceEqual(raw.Content.ExtraContent),
            "rough cut round trips as a finished master without adding an edit bit");
        check(Tape.GetEditStatus(raw, EditKind.RoughCut) == EditStatus.Ready &&
            Tape.GetEditStatus(blank, EditKind.RoughCut) == EditStatus.MissingTape &&
            Tape.Edit(blank, EditKind.RoughCut, Guid.NewGuid()) == null &&
            EditorJob.Start(Guid.NewGuid(), blank, 31, EditKind.RoughCut) == null &&
            Tape.GetEditStatus(finished, EditKind.RoughCut) == EditStatus.RequiresRaw &&
            Tape.Edit(finished, EditKind.RoughCut, Guid.NewGuid()) == null &&
            !RecordingContent.IsSingleEdit(EditKind.RoughCut) &&
            !RecordingContent.IsEditorOperation(EditKind.RoughCut | EditKind.Denoise) &&
            RecordingContent.Read("body-horror", "", "", EditKind.RoughCut, true, false, 1500) == null,
            "rough cut rejects blanks, finished media, composite operations and misuse as a recorded modifier");
        check(Tape.GetEditStatus(raw, EditKind.None) == EditStatus.MissingTape &&
            Tape.Edit(raw, EditKind.RoughCut | EditKind.Denoise, Guid.NewGuid()) == null &&
            EditorJob.Start(Guid.NewGuid(), raw, 31, EditKind.RoughCut | EditKind.Denoise) == null,
            "an empty chip slot stays idle and a composite operation cannot bypass the rough cut");
        var unchanged = raw.Encode();
        foreach (var chip in EditorCommerceRules.RegisteredChips.Where(c => c.Edit != EditKind.RoughCut))
        {
            var op = chip.Edit;
            var next = Guid.NewGuid();
            check(Tape.GetEditStatus(raw, op) == EditStatus.RequiresFinished &&
                Tape.Edit(raw, op, next) == null && EditorJob.Start(next, raw, 32, op) == null &&
                Tape.GetEditStatus(blank, op) == EditStatus.MissingTape &&
                Tape.Edit(blank, op, next) == null && EditorJob.Start(next, blank, 32, op) == null,
                "only the rough-cut chip can finish a master and blank carriers cannot be edited: " + op);

            var expected = restored.Content.StatusFor(op);
            var direct = Tape.Edit(restored, op, next);
            var started = EditorJob.Start(next, restored, 32, op);
            check(Tape.GetEditStatus(restored, op) == expected &&
                (direct != null) == (expected == EditStatus.Ready) &&
                (started != null) == (expected == EditStatus.Ready),
                "finished rough cuts follow each chip's content requirements: " + op);
            if (started == null || direct == null) continue;
            var resumed = EditorJob.Read(started.AdvanceNight().Encode())!;
            var result = resumed.Finish(restored, 32, op, resumed.Workload, resumed.Workload);
            check(!resumed.IsLegacyMaster && !resumed.Matches(raw, 32, op) &&
                resumed.Finish(raw, 32, op, resumed.Workload, resumed.Workload) == null &&
                result != null && result.Encode() == direct.Encode() && resumed.CommittedTo(result) &&
                result.Instance == raw.Instance && result.Recording == revision && result.Revision == next,
                "a paid edit binds to the finished recording and cannot consume the original raw master: " + op);
        }
        check(raw.Encode() == unchanged, "rejected edits leave the original master unchanged");
        check(EditorJob.Start(revision, raw, 31, EditKind.RoughCut) == null &&
            EditorJob.Start(Guid.NewGuid(), finished, 31, EditKind.RoughCut) == null,
            "the overnight editor never starts a rough cut");
        foreach (var oldOp in new[] { EditKind.RoughCut, EditKind.Denoise })
        {
            // Both generations of paid overnight master jobs used an empty recording/revision pair.
            string saved = FormattableString.Invariant($"1|{revision:N}|{raw.Instance:N}|{Guid.Empty:N}|{Guid.Empty:N}|31|{(uint)oldOp}|{raw.Complexity}|48|1");
            var old = EditorJob.Read(saved)!;
            check(old.Encode() == saved && old.IsLegacyMaster && !old.Matches(raw, 31, oldOp) &&
                !old.Matches(finished, 31, oldOp) && old.Finish(raw, 31, oldOp, 48, 48) == null &&
                !old.CommittedTo(raw), "v1 master job stays readable but cannot run: " + oldOp);
            var delivered = oldOp == EditKind.RoughCut ? restored :
                Tape.FromOrdinarySupplier(raw.Instance, revision, raw.Complexity);
            check(old.CommittedTo(delivered) &&
                !old.CommittedTo(Tape.FromOrdinarySupplier(Guid.NewGuid(), revision, raw.Complexity)),
                "v1 master job recognizes its exact committed output: " + oldOp);
        }
        check(CopyJob.Start(Guid.NewGuid(), raw, blank) == null && CopyJob.Start(Guid.NewGuid(), finished, blank) != null &&
            Tape.Edit(finished, EditKind.Denoise, Guid.NewGuid())?.Content.HasNoise == false &&
            Tape.Edit(raw, EditKind.Denoise, Guid.NewGuid()) == null,
            "a noisy master must be rough-cut before it can be copied or denoised");
        var randomPool = EditorCommerceRules.Machines.Concat(EditorCommerceRules.NormalChips).ToArray();
        check(EditorServiceRules.StarterChipId(false) == "braindance_edit_chip_test" &&
            EditorServiceRules.StarterChipId(true) == EditorCommerceRules.RoughCutChipId &&
            EditorServiceRules.PendingGifts(true, 3, EditorPlan.LegacyCutter) == StarterGift.Handbook &&
            EditorServiceRules.PendingGifts(true, 1, EditorPlan.LegacyCutter) == (StarterGift.Chip | StarterGift.Handbook) &&
            EditorCommerceRules.RegisteredChips.Count == EditorCommerceRules.Chips.Count + 3 &&
            EditorCommerceRules.RegisteredChips.Contains(EditorCommerceRules.RoughCutStarter) &&
            EditorCommerceRules.RegisteredChips.Contains(EditorCommerceRules.AutoRoughCut) &&
            EditorCommerceRules.AutoRoughCut.Price == 500 &&
            EditorCommerceRules.IsRoughCutChip(EditorCommerceRules.AutoRoughCut.Id) &&
            !randomPool.Contains(EditorCommerceRules.AutoRoughCut) &&
            !EditorCommerceRules.RetiredStock(_ => 0).Contains(EditorCommerceRules.AutoRoughCut) &&
            EditorCommerceRules.RegisteredChips.Contains(EditorCommerceRules.BiancaReward) &&
            !randomPool.Contains(EditorCommerceRules.BiancaReward) &&
            !EditorCommerceRules.RetiredStock(_ => 0).Contains(EditorCommerceRules.BiancaReward) &&
            !randomPool.Contains(EditorCommerceRules.RoughCutStarter) &&
            !EditorCommerceRules.RetiredStock(_ => 0).Contains(EditorCommerceRules.RoughCutStarter),
            "the starter chip keeps the existing entitlement bit and stays outside the randomized retail pools");
        check(SpriteKeys.RoughCutChipSprite == "edit-chip-e-rough-cut" &&
            SpriteKeys.EditChip(EditKind.RoughCut, true) == SpriteKeys.RoughCutChipSprite &&
            SpriteKeys.EditChip(EditKind.RoughCut, false) == SpriteKeys.RoughCutChipSprite &&
            EditorCommerceRules.RegisteredChips.Where(c => c.Edit != EditKind.RoughCut).All(c =>
                SpriteKeys.EditChip(c.Edit, true) != SpriteKeys.RoughCutChipSprite &&
                SpriteKeys.EditChip(c.Edit, false) != SpriteKeys.RoughCutChipSprite),
            "the rough-cut icon is exclusive to the rough-cut chip on current and legacy footprints");
    }
}
