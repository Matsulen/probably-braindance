using BraindanceExpansion;
using System.Text.Json;

internal static class SurplusValueChecks
{
    internal static void Run(Action<bool, string> check)
    {
        static SurplusValueState Reload(SurplusValueState s) =>
            JsonSerializer.Deserialize<SurplusValueState>(JsonSerializer.Serialize(s))!;

        var paidEarly = JsonSerializer.Deserialize<SurplusValueState>(
            "{\"Scene\":5,\"Due\":6,\"LocalVisitDay\":5,\"OpeningPublished\":true," +
            "\"Order\":\"1;11111111111111111111111111111111|6|tower-cleaning|125||mia\"}")!;
        check(paidEarly.Valid() && !paidEarly.CanRoll(6) && !paidEarly.CanVisit(5) && paidEarly.CanVisit(6) &&
            paidEarly.Advance(5, 6) && paidEarly.Order == "" && !paidEarly.Advance(5, 6) &&
            paidEarly.Scene == 6 && !paidEarly.CanVisit(7) && paidEarly.CanVisit(12),
            "Surplus Value: local prepayment delivers on day 6 and returns to the ordinary appraisal interval");
        var s = new SurplusValueState();
        check(s.Valid() && !s.Advance(1, 18) && !s.Roll(18, -1) && !s.Roll(18, 100) &&
            !new SurplusValueState { Scene = 11, Due = 18 }.Valid() &&
            !new SurplusValueState { Scene = 5, Due = 19 }.Valid() &&
            !new SurplusValueState { Scene = 32, Due = 20 }.Valid() &&
            !new SurplusValueState { Recognized = true }.Valid(),
            "Surplus Value: an empty state is safe, corrupt scenes and missing order, gift or recording are invalid");
        check(!s.CanRoll(17) && !s.Roll(17, 0) && s.CanRoll(18) && s.Misses == 0 && s.Due == 0 &&
            s.Roll(18, 25) && s.Misses == 1 && s.RollDay == 18 && s.Due == 0,
            "Surplus Value: day 18 is the earliest roll and 25 is a miss");
        s = Reload(s);
        check(!s.Roll(18, 0) && s.Misses == 1 && s.Due == 0 &&
            s.Roll(20, 99) && s.Roll(22, 99) && s.Due == 0 && s.Misses == 3 &&
            s.Roll(28, 99) && s.Due == 28 && !s.Roll(29, 0),
            "Surplus Value: no reroll on reload, fourth eligible opening guaranteed even after gaps");

        s = new SurplusValueState();
        check(s.Roll(18, 24) && s.Due == 18 && !s.Advance(2, 18) && !s.Advance(1, 17) &&
            s.Scene == 1 && s.Due == 18, "Surplus Value: 24 wins, stale and premature callbacks do nothing");

        int printed = 0;
        bool Print() { printed++; return true; }
        check(!new SurplusValueState().TryOpen(18, Print) && !s.TryOpen(17, Print) && !s.Advance(1, 18) &&
            printed == 0, "Surplus Value: no advance or publication before a successful roll");
        check(s.TryOpen(18, Print) && s.OpeningPublished && s.Due == 19 && !s.Advance(1, 18) &&
            !s.TryOpen(18, Print) && printed == 1, "Surplus Value: warning only on the opening day, no same-day visit");
        s = Reload(s);
        check(!s.NeedsOpening && !s.TryOpen(19, Print) && printed == 1 && s.Due == 19,
            "Surplus Value: reloading or delaying the first meeting never repeats the warning");
        var pending = JsonSerializer.Deserialize<SurplusValueState>("{\"Scene\":1,\"Due\":24}")!;
        check(pending.NeedsOpening && !pending.TryOpen(24, () => false) && !pending.Advance(1, 24) &&
            !pending.Roll(25, 0) && pending.TryOpen(25, Print) && pending.Due == 26 && printed == 2,
            "Surplus Value: an old pending visit retries a refused issue without another lottery");
        foreach (int scene in new[] { 2, 9, 20, 21, 31, 0 })
        {
            var existing = new SurplusValueState { Scene = scene, Due = 40 };
            check(!existing.NeedsOpening && !existing.TryOpen(42, Print) && existing.Due == 40 && printed == 2,
                $"Surplus Value: no retrospective news in an old save at scene {scene}");
        }

        void Step(int expected, int day, int next, int due, bool yes = false, bool arrest = false)
        {
            check(s.Scene == expected && s.Due == day && !s.Advance(expected, day - 1, yes, arrest) &&
                s.Advance(expected, day, yes, arrest) && s.Scene == next && s.Due == due && s.Valid() &&
                !s.Advance(expected, day, yes, arrest),
                $"Surplus Value: scene {expected} on day {day} advances only once to {next}, due {due}");
        }

        Step(1, 19, 2, 24);
        Step(2, 24, 3, 30);
        Step(3, 30, 4, 35);
        var noOrder = Reload(s);
        s.Order = "paid-master";
        Step(4, 35, 5, 36, yes: true);
        s = Reload(s);
        check(s.Order == "paid-master" && !s.Advance(5, 36, arrest: true) && !s.Arrested && s.Order == "paid-master",
            "Surplus Value: a pending delivery survives reload and cannot resolve as an arrest");
        Step(5, 36, 6, 42);
        check(noOrder.Advance(4, 35) && noOrder.Scene == 6 && noOrder.Due == 42 &&
            !noOrder.Advance(5, 36), "Surplus Value: refusing the deposit skips delivery without moving appraisal");

        int[] quotes = { 0, 100, 151, 152, 159, 160, 161, 168, 169, 300, int.MaxValue };
        check(quotes.Select(SurplusValueState.Reply).SequenceEqual(new[] { 0, 0, 0, 1, 1, 2, 3, 3, 4, 4, 4 }),
            "Surplus Value: appraisal replies cover the exact 160 and both sides of every boundary");

        Step(6, 42, 7, 48);
        Step(7, 48, 8, 51);
        Step(8, 51, 9, 55);
        var interrupted = Reload(s);
        interrupted.Listed = 56;
        interrupted = Reload(interrupted);
        check(interrupted.Valid() && !interrupted.RecoverListing(56) && interrupted.RecoverListing(57) &&
            interrupted.Scene == 20 && interrupted.Due == 58 && interrupted.Listed == 0 && !interrupted.RecoverListing(59),
            "Surplus Value: a listed batch interrupted before dismissal is never reissued, sister follows the actual visit");
        s.Hand = Guid.NewGuid();
        s.Torture = Guid.NewGuid();
        s.Discs.Add(s.Torture);
        s.Recognized = true;
        Step(9, 55, 20, 57);
        var evidence = Reload(s);
        check(evidence.Valid() && evidence.Recognized && evidence.Hand == s.Hand && evidence.Torture == s.Torture &&
            evidence.Discs.SetEquals(s.Discs) && evidence.Discs.Remove(s.Torture) && !evidence.Valid(),
            "Surplus Value: the hand and the recognized recording retain their IDs, a forged recording is invalid");
        Step(20, 57, 10, 58);
        var silent = Reload(s);
        Step(10, 58, 12, 61, yes: true);
        check(s.Informed && silent.Advance(10, 58) && !silent.Informed && silent.Scene == 12 && silent.Due == 61,
            "Surplus Value: revealing the supplier does not change the third visit date");
        check(silent.Advance(12, 61) && silent.Scene == 21 && !silent.Discount,
            "Surplus Value: ordinary dismissal gives no discount");

        var arrest = Reload(s);
        Step(12, 61, 21, 68, yes: true);
        s = Reload(s);
        check(s.Discount && !s.Arrested, "Surplus Value: bargaining grants one discount after reload");
        var lateArrest = Reload(s);
        Step(21, 68, 22, 77);
        check(!s.Discount && !s.Arrested, "Surplus Value: the discount expires after the first return");
        var lateSister = Reload(s);
        Step(22, 77, 23, 82);
        check(lateSister.Advance(22, 86) && lateSister.Scene == 23 && lateSister.Due == 87,
            "Surplus Value: a delayed sister visit cannot schedule a second visitor that day");
        Step(23, 82, 23, 96);
        Step(23, 96, 0, 0, arrest: true);
        check(!s.Roll(110, 0), "Surplus Value: arrest during repeat supply cannot restart the story");
        s = lateArrest;
        Step(21, 68, 22, 77, arrest: true);
        s = Reload(s);
        check(s.Arrested && !s.Discount, "Surplus Value: late arrest keeps the sister visit but ends supply");
        Step(22, 77, 0, 0);

        foreach (int scene in new[] { 8, 9 })
        {
            var early = new SurplusValueState { Scene = scene, Due = 60 };
            check(early.Advance(scene, 63, arrest: true) && early.Scene == 31 && early.Due == 70,
                $"Surplus Value: arrest in scene {scene} skips later sales, rescue follows actual capture day");
        }
        s = arrest;
        Step(12, 61, 31, 68, arrest: true);
        var noHand = Reload(s);
        check(noHand.Advance(31, 68) && noHand.Scene == 0 && noHand.Gift == Guid.Empty,
            "Surplus Value: Mia survives without the hand but no gift is scheduled");
        Step(31, 68, 32, 75, yes: true);
        var gift = s.Gift;
        var retry = Reload(s);
        s = Reload(s);
        check(gift != Guid.Empty && s.Gift == gift && !s.Advance(31, 69, true) && s.Gift == gift &&
            retry.CanVisit(76) && retry.Gift == gift && retry.Advance(32, 76, true) && retry.Scene == 0 &&
            !retry.Advance(32, 76, true),
            "Surplus Value: blocked gift retries the same ID and successful counter delivery ends the story once");
        Step(32, 75, 0, 0, yes: true);
        OriginalDisc(check);
    }

    private static void OriginalDisc(Action<bool, string> check)
    {
        var topic = new PrimaryDefinition("torture", "Black", true, 3, 1500, 0, 0, 0);
        Tape Disc() => topic.CreateFinished(Guid.NewGuid(), Guid.NewGuid(), 3, 1500)!;
        var original = Disc();
        var other = Disc();
        var blank = Tape.Blank(Guid.NewGuid());
        var saved = original.Encode();
        // Simulate a previous build which allowed both operations on the story disc.
        var copyJob = CopyJob.Start(Guid.NewGuid(), original, blank)!;
        var oldCopy = Tape.Finish(copyJob, original, blank)!;
        var editJob = EditorJob.Start(Guid.NewGuid(), original, 42, EditKind.Mosaic)!.AdvanceNight();
        var oldEdit = Tape.Edit(original, EditKind.Mosaic, editJob.OutputRevision)!;
        try
        {
            Tape.SurplusValueRecordingId = original.Recording;
            var disc = Tape.Read(saved)!;
            check(disc.IsSurplusValueOriginal && Tape.Read(oldEdit.Encode())!.IsSurplusValueOriginal &&
                !Tape.Read(oldCopy.Encode())!.IsSurplusValueOriginal && !other.IsSurplusValueOriginal &&
                disc.Encode() == saved && TapeMarketRules.Baseline(disc) == TapeMarketRules.Baseline(other),
                "Surplus Value: only Mia's physical original gets the clue, even after old edits or reload");
            check(CopyJob.Start(Guid.NewGuid(), disc, blank) == null &&
                Tape.Finish(CopyJob.Read(copyJob.Encode())!, disc, blank) == null && copyJob.CommittedTo(oldCopy) &&
                CopyJob.Start(Guid.NewGuid(), other, blank) != null,
                "Surplus Value: block new and pending copies without blocking committed output or other torture discs");
            check(Enum.GetValues<EditKind>().Where(RecordingContent.IsEditorOperation).All(op =>
                Tape.GetEditStatus(disc, op) == EditStatus.ReadOnly &&
                EditorJob.Start(Guid.NewGuid(), disc, 42, op) == null && Tape.Edit(disc, op, Guid.NewGuid()) == null) &&
                EditorJob.Read(editJob.Encode())!.Finish(disc, 42, EditKind.Mosaic, editJob.Workload, editJob.Workload) == null &&
                editJob.CommittedTo(oldEdit) && Tape.Edit(other, EditKind.Mosaic, Guid.NewGuid()) != null,
                "Surplus Value: all edits and pending jobs blocked, old completed edits preserved");
        }
        finally { Tape.SurplusValueRecordingId = Guid.Empty; }
        check(!original.IsSurplusValueOriginal && !blank.IsSurplusValueOriginal &&
            CopyJob.Start(Guid.NewGuid(), original, blank) != null, "Surplus Value: session reset clears protection");
    }
}
