using BraindanceExpansion;

internal static class TapeComplexityChecks
{
    internal static void Run(Action<bool, string> check)
    {
        Tape Raw(string topic, string extra = "", string fault = "", bool black = false, int value = 100) =>
            Tape.Raw(Guid.NewGuid(), black ? 4 : 2,
                RecordingContent.Read(topic, extra, fault, EditKind.None, black, false, value, black ? 3 : 0)!);
        Tape Finish(Tape tape, params EditKind[] edits)
        {
            foreach (var edit in edits)
                tape = Tape.Edit(tape, edit, Guid.NewGuid()) ?? throw new InvalidOperationException("unreachable edit combination");
            return tape;
        }
        check(TapeComplexity.Score(Tape.Blank(Guid.NewGuid())) == 0 &&
              TapeComplexity.Score(Tape.Raw(Guid.NewGuid(), 3)) == 3,
            "blank has no displayed complexity; legacy media preserve their number");
        check(TapeComplexity.Score(Raw("shopping", fault: "noise")) == 1 &&
              TapeComplexity.Score(Raw("shopping", fault: "poor-quality")) == 1,
            "low-value tape with faults remains at minimum one");
        check(TapeComplexity.Score(Raw("vacation", value: 100)) == 2 &&
              TapeComplexity.Score(Raw("vacation", value: 300)) == 5 &&
              TapeComplexity.Score(Raw("vacation", value: 500)) == 8, "vacation complexity follows its recorded price");
        const string best = "olfactory-data,heavy-gore,dual-pov,celebrity-recording";
        var master = Raw("murder", best, "noise", black: true, value: 1500);
        var finished = Finish(master, EditKind.RoughCut, EditKind.Denoise, EditKind.Stabilization, EditKind.Dolby, EditKind.PremiumEdit, EditKind.BiancaStyle);
        check(TapeComplexity.Score(finished) == 47, "legacy black tape with its original positive edits remains 47");
        var regular = Finish(Raw("sex", "olfactory-data,dual-pov,celebrity-recording,clear-audio", "noise", value: 600),
            EditKind.RoughCut, EditKind.Denoise, EditKind.Stabilization, EditKind.Dolby, EditKind.PremiumEdit, EditKind.BiancaStyle);
        check(TapeComplexity.Score(regular) == 35, "top ordinary actor tape plus all positive edits reaches 35");
        var bianca = Finish(Raw("sex", "single-pov,celebrity-recording,high-picture-quality,clear-audio,well-known", "noise", value: 600),
            EditKind.RoughCut, EditKind.Stabilization, EditKind.Dolby, EditKind.PremiumEdit);
        check(TapeComplexity.Score(bianca) == 25, "top Bianca delivery starts at 25");
        check(TapeComplexity.Score(Finish(finished, EditKind.Mosaic, EditKind.HiddenAdvertising, EditKind.TrackedRental)) == 47,
            "mosaic, ads and rental are neutral defaults, keeping their own tuning");
        var saved = Tape.Read(finished.Encode())!;
        var blank = Tape.Blank(Guid.NewGuid());
        var job = CopyJob.Start(Guid.NewGuid(), saved, blank)!;
        var copy = Tape.Finish(job, saved, blank)!;
        check(TapeComplexity.Score(saved) == 47 && TapeComplexity.Score(copy) == 47 && job.Workload == 230,
            "copy retains its score; work above the old level cap survives in the save");
        check(TrialTuning.BaseSpeed == 12 && EditorTuning.BaseSpeed == 16, "nightly speed defaults are 12/16");
        foreach (var (score, work, editNights, copyNights) in new (int,int,int,int)[]
            { (6,9,1,2), (7,11,2,2), (8,12,2,2), (12,18,2,3), (13,20,2,3), (16,24,2,3), (25,38,3,5), (41,62,5,7) })
            check(TapeComplexity.Workload(score) == work && EditorTuning.Remaining(0, work + EditorTuning.BaseWorkload, EditorTuning.BaseSpeed) == editNights &&
                  EditorTuning.Remaining(0, work + TrialTuning.BaseWorkload, TrialTuning.BaseSpeed) == copyNights, "confirmed timing at complexity " + score);
        var premium = Finish(Raw("sex", value: 1200), EditKind.RoughCut);
        var next = Tape.Finish(CopyJob.Start(Guid.NewGuid(), premium, blank)!, premium, blank)!;
        var improved = Finish(next, EditKind.Dolby);
        check(TrialTuning.Workload(premium) == 80 && TrialTuning.BaseEnergy == 12 &&
              EditorTuning.BaseEnergy == 8 && TapeMarketRules.Baseline(next) == 960 &&
              TapeMarketRules.CopyContribution(next) == -240 && TapeMarketRules.Baseline(improved) == 1120 &&
              CopyJob.Start(Guid.NewGuid(), improved, Tape.Blank(Guid.NewGuid())) == null,
              "1200 original takes 80 work, 960 copy stays discounted once after editing and cannot become a source");
        check(TrialTuning.Workload(Finish(Raw("sex", value: 1201),EditKind.RoughCut)) == 81 &&
              TrialTuning.Workload(Finish(Raw("shopping", value: 100),EditKind.RoughCut)) == 15,
              "value minimum rounds up and never reduces existing complexity work");
        var source = Finish(Raw("performance", "dual-pov", "noise", value: 300), EditKind.RoughCut);
        var editing = EditorJob.Start(Guid.NewGuid(), source, 10, EditKind.BiancaStyle)!;
        check(TapeComplexity.Score(source) == 8 && editing.Workload == 18 &&
              TapeComplexity.Score(Finish(source, EditKind.BiancaStyle)) == 12, "editing counts input, not its resulting edit");
        var tracked = Finish(finished, EditKind.TrackedRental);
        check(EditorJob.Start(Guid.NewGuid(), tracked, 10, EditKind.RemoveRental)!.Workload == 154,
            "tracker removal doubles the base and rounded complexity subtotal");
        string[] oldCopy = job.Encode().Split('|');
        oldCopy[6] = "96";
        var previousCopy = CopyJob.Read(string.Join("|", oldCopy))!;
        string[] oldEditor = editing.AdvanceNight().Encode().Split('|');
        oldEditor[8] = "48";
        var previousEditor = EditorJob.Read(string.Join("|", oldEditor))!;
        check(previousCopy.Workload == 96 && previousCopy.Matches(saved, blank) &&
              previousEditor.Workload == 48 && previousEditor.PoweredNights == 1 &&
              previousEditor.Matches(source, 10, EditKind.BiancaStyle), "active pre-upgrade jobs retain prior targets and progress");
        Balance.Load("complexity.theme.murder=25\ncomplexity.trait.olfactory-data=10\ncomplexity.edit.BiancaStyle=8\nmachines.duplicator.value_per_work=0");
        try
        {
            check(TapeComplexity.Score(saved) == 61 && CopyJob.Start(Guid.NewGuid(), saved, blank)!.Workload == 104 && CopyJob.Read(job.Encode())!.Workload == 230,
                "config overrides change new jobs but preserve saved targets");
        }
        finally { Balance.Load(null); }
    }
}
