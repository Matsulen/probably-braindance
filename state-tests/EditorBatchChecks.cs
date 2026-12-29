using BraindanceExpansion;

internal static class EditorBatchChecks
{
    internal static void Run(Action<bool, string> check, Tape original)
    {
        check(Enumerable.Range(0, 5).Select(EditorJob.SelectionLimit).SequenceEqual(new[]{0, 0, 1, 2, 3}) &&
            EditorTuning.EffectiveSpeed(0, 0, 0) == 16 &&
            Enumerable.Range(1, 4).All(n => EditorTuning.EffectiveSpeed(0, 0, n) == 20 &&
                EditorTuning.EffectiveSpeed(50, 25, n) == EditorTuning.Speed(50, 25) * 5 / 4),
            "compute upgrade grants the native-adjusted speed bonus once and unlocks one to three selections");

        var ids = new[]{31, 32, 33};
        var edits = new[]{EditKind.Denoise, EditKind.SensoryRemapping, EditKind.TrackedRental};
        var preview = EditorJob.Preview(original, edits)!;
        check(EditorJob.Preview(original, Array.Empty<EditKind>()) == original &&
            preview.Instance == original.Instance && preview.Content.Rental == RentalMode.Tracked &&
            preview.Content.HasEdit(EditKind.SensoryRemapping) && !preview.Content.HasNoise && original.Content.HasNoise,
            "three operations preview the actual effects without changing the source");
        check(EditorJob.StartPanel(original, ids, edits, 3) == null &&
            EditorJob.StartPanel(original, new[]{31, 32, 31}, edits, 4) == null &&
            EditorJob.StartPanel(original, ids, new[]{edits[0], edits[0], edits[1]}, 4) == null &&
            EditorJob.Preview(original, new[]{EditKind.Rental, EditKind.TrackedRental}) == null &&
            EditorJob.Preview(original, new[]{EditKind.Rental, EditKind.RemoveRental}) == null &&
            EditorJob.Preview(original, new[]{EditKind.ExplicitAdvertising, EditKind.HiddenAdvertising}) == null &&
            EditorJob.Preview(original, new[]{EditKind.RoughCut}) == null &&
            EditorJob.Preview(original, new[]{EditKind.Denoise, EditKind.RemoveRental}) == null,
            "batches reject insufficient levels, repeated chips, invalid operations and mutually exclusive effects");
        var one = EditorJob.StartPanel(original, ids[..1], edits[..1], 2)!;
        var two = EditorJob.StartPanel(original, ids[..2], edits[..2], 3)!;
        var queued = EditorJob.StartPanel(original, ids, edits, 4)!;
        check(one.Workload == EditorTuning.Workload(original, edits[0]) && two.Workload > one.Workload &&
            queued.Workload > two.Workload && queued.Workload < edits.Sum(edit => EditorTuning.Workload(original, edit)),
            "one chip keeps its legacy target, batches share source work and charge each additional operation");
        var saved = queued.Encode();
        ids[1] = 99;
        edits[1] = EditKind.Dolby;
        var restored = EditorJob.Read(saved)!;
        check(queued.Encode() == saved && restored.Encode() == saved && restored.FromPanel &&
            restored.Count == 3 && restored.ChipAt(1) == 32 && restored.EditAt(1) == EditKind.SensoryRemapping &&
            restored.PoweredNights == 0 && restored.FinishWork(original, queued.Workload, queued.Workload) == null &&
            EditorJob.Read(saved + "|31|4") == null && EditorJob.Read(saved + "|") == null &&
            EditorJob.Read(saved.Replace("|32|", "|31|")) == null && EditorJob.Read("1" + saved[1..]) == null,
            "panel job v2 snapshots chip IDs and programs, cannot finish unpaid, and rejects malformed batches");
        var paid = EditorJob.Read(restored.AdvanceNight().Encode())!;
        var actual = paid.FinishWork(original, paid.Workload, paid.Workload)!;
        check(paid.FinishWork(original, paid.Workload - 1, paid.Workload) == null &&
            paid.FinishWork(original, paid.Workload, paid.Workload + 1) == null &&
            paid.FinishWork(preview, paid.Workload, paid.Workload) == null &&
            paid.CommittedTo(Tape.Read(actual.Encode())) && actual.Revision == paid.OutputRevision &&
            actual.Encode().Replace(actual.Revision.ToString("N"), preview.Revision.ToString("N")) == preview.Encode() &&
            paid.FinishWork(actual, paid.Workload, paid.Workload) == null,
            "one atomic revision matches preview, survives reload and refuses a second write");
    }
}
