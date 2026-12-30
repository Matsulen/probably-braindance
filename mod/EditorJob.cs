using System;
using System.Collections.Generic;
using System.Globalization;

namespace BraindanceExpansion
{
    internal enum EditNightStep { Invalid, AlreadySpent, Stalled, PowerNeeded, Advance, Commit }

    internal static class EditorTuning
    {
        // Independent test values, not shop prices or final production balance.
        internal static int BaseEnergy => Balance.Int("machines.editor.energy", 8, 1, 1000, "剪辑机每晚基础耗电量（未计算效率模组）。");
        internal static int BaseSpeed => Balance.Int("machines.editor.speed", 16, 1, 10000, "剪辑机每晚的基础工作进度点数（未计算模组效果）。");
        internal static int BaseWorkload => Balance.Int("machines.editor.base_workload", 6, 0, 10000, "每次编辑的基础工作量，加上复杂度折算的工作量；只影响新任务。");
        internal static int Workload(int complexity) => BaseWorkload + TapeComplexity.Workload(complexity);
        // Balance knob: multiplier for removing a tracker, not for installing/upgrading one.
        // Job targets are snapshotted when an overnight job begins.
        internal static int TrackedRemovalWorkMultiplier => Balance.Int("machines.editor.trackerRemovalMultiplier", 2, 1, 4, "移除追踪出租芯片所需剪辑工作量倍数，仅影响新任务。");
        internal static int Workload(Tape tape, EditKind operation) =>
            Workload(TapeComplexity.Score(tape) + TapeComplexity.OperationComplexity(operation)) * (operation == EditKind.RemoveRental && tape.Content.Rental == RentalMode.Tracked
                ? TrackedRemovalWorkMultiplier : 1);
        internal static int BatchWorkload(Tape tape, IReadOnlyList<EditKind> edits)
        {
            if (edits.Count == 1) return Workload(tape, edits[0]);
            // Read the original once. Preserve any tracker-removal surcharge and
            // charge at least one unit per operation even for zero-complexity edits.
            int basis = Workload(TapeComplexity.Score(tape));
            int work = basis;
            foreach (var edit in edits) work += Math.Max(1, Workload(tape, edit) - basis);
            return work;
        }
        // Mirror the approved copier rule while keeping the editor independently tunable.
        internal static int Speed(int performance, int quality) =>
            (int)Math.Min(10000L, Math.Max(0L, BaseSpeed * Balance.SpeedScale(performance, quality) / 10000L));
        internal static int EffectiveSpeed(int performance, int quality, int modules)
        {
            int speed = Speed(performance, quality);
            return modules > 0 ? Math.Min(10000, speed * 5 / 4) : speed;
        }
        internal static int Remaining(int progress, int work, int speed) =>
            speed <= 0 ? 0 : (int)((Math.Max(0L, (long)work - progress) + speed - 1) / speed);

        internal static EditNightStep Plan(int current, int target, int work, int speed,
            bool spentThisNight, bool hasPower)
        {
            if (current < 0 || target != work || work <= 0) return EditNightStep.Invalid;
            if (current >= target) return EditNightStep.Commit; // recovery after fully paid progress
            if (spentThisNight) return EditNightStep.AlreadySpent;
            if (speed <= 0) return EditNightStep.Stalled;
            return hasPower ? EditNightStep.Advance : EditNightStep.PowerNeeded;
        }
    }

    internal sealed class EditorJob
    {
        internal Guid OutputRevision { get; }
        internal Guid TapeId { get; }
        internal Guid OriginalRecording { get; }
        internal Guid OriginalRevision { get; }
        private readonly int[] chips;
        private readonly EditKind[] edits;
        internal bool FromPanel { get; }
        internal int ChipId => chips[0];
        internal EditKind Operation => edits[0];
        internal int Count => chips.Length;
        internal int ChipAt(int index) => chips[index];
        internal EditKind EditAt(int index) => edits[index];
        internal bool Uses(int id) => Array.IndexOf(chips, id) >= 0;
        internal int Complexity { get; }
        internal int Workload { get; }
        internal int PoweredNights { get; }
        internal bool IsPlan => FromPanel && PoweredNights == 0;
        // Both old direct edits on a master and old overnight rough cuts saved empty recording IDs.
        internal bool IsLegacyMaster => OriginalRecording == Guid.Empty;

        private EditorJob(Guid outputRevision, Guid tapeId, Guid recording, Guid revision, int[] chips,
            EditKind[] edits, int complexity, int work, int nights, bool fromPanel)
        {
            OutputRevision = outputRevision; TapeId = tapeId; OriginalRecording = recording;
            OriginalRevision = revision; this.chips = chips; this.edits = edits; FromPanel = fromPanel;
            Complexity = complexity; Workload = work; PoweredNights = nights;
        }

        internal static EditorJob? Start(Guid revision, Tape? tape, int chipId, EditKind edit)
        {
            if (revision == Guid.Empty || tape?.Role != TapeRole.Finished || edit == EditKind.RoughCut ||
                revision == tape.Recording || revision == tape.Revision ||
                chipId <= 0 || Tape.GetEditStatus(tape, edit) != EditStatus.Ready) return null;
            return new EditorJob(revision, tape.Instance, tape.Recording, tape.Revision, new[] { chipId }, new[] { edit },
                tape.Complexity, EditorTuning.Workload(tape, edit), 0, false);
        }

        internal static int SelectionLimit(int modules) => Math.Max(0, Math.Min(3, modules - 1));

        // Changing the rental mode twice in one job would bypass the implant rules.
        internal static bool Compatible(IReadOnlyList<EditKind> edits)
        {
            if (edits.Count > 3) return false;
            EditKind seen = EditKind.None;
            const EditKind rental = EditKind.Rental | EditKind.TrackedRental | EditKind.RemoveRental;
            const EditKind ads = EditKind.ExplicitAdvertising | EditKind.HiddenAdvertising;
            foreach (var edit in edits)
            {
                if (!RecordingContent.IsEditorOperation(edit) || edit == EditKind.RoughCut || (seen & edit) != 0 ||
                    ((edit & rental) != 0 && (seen & rental) != 0) || ((edit & ads) != 0 && (seen & ads) != 0))
                    return false;
                seen |= edit;
            }
            return true;
        }

        private static bool ValidChips(int[] chips)
        {
            for (int i = 0; i < chips.Length; i++)
                if (chips[i] <= 0 || Array.IndexOf(chips, chips[i], 0, i) >= 0) return false;
            return true;
        }

        internal static EditorJob? StartPanel(Tape tape, int[] ids, EditKind[] operations, int modules)
        {
            if (ids.Length == 0 || ids.Length > SelectionLimit(modules) || ids.Length != operations.Length ||
                !ValidChips(ids) || Preview(tape, operations) == null) return null;
            return new EditorJob(Guid.NewGuid(), tape.Instance, tape.Recording, tape.Revision,
                (int[])ids.Clone(), (EditKind[])operations.Clone(), tape.Complexity,
                EditorTuning.BatchWorkload(tape, operations), 0, true);
        }

        internal static Tape? Preview(Tape tape, IReadOnlyList<EditKind> operations) =>
            Compatible(operations) ? Apply(tape, operations, Guid.NewGuid()) : null;

        internal EditorJob? WithoutChip(int id, Tape? original)
        {
            int index = Array.IndexOf(chips, id);
            if (!IsPlan || index < 0) return this;
            if (Count == 1 || original == null || !MatchesTape(original)) return null;
            var remaining = new List<int>(chips);
            var operations = new List<EditKind>(edits);
            remaining.RemoveAt(index);
            operations.RemoveAt(index);
            if (Preview(original, operations) == null) return null;
            // A downgraded editor may still need modules. Keep that plan paused.
            return new EditorJob(OutputRevision, TapeId, OriginalRecording, OriginalRevision,
                remaining.ToArray(), operations.ToArray(), Complexity,
                EditorTuning.BatchWorkload(original, operations), 0, true);
        }

        private static Tape? Apply(Tape tape, IReadOnlyList<EditKind> operations, Guid finalRevision)
        {
            // Intermediate revisions are in memory only. Commit the complete disc once.
            for (int i = 0; i < operations.Count; i++)
            {
                var result = Tape.Edit(tape, operations[i], i + 1 == operations.Count ? finalRevision : Guid.NewGuid());
                if (result == null) return null;
                tape = result;
            }
            return tape;
        }

        internal bool Matches(Tape? tape, int chip, EditKind edit) =>
            Count == 1 && chip == ChipId && edit == Operation && MatchesTape(tape);

        internal bool MatchesTape(Tape? tape)
        {
            if (tape?.Role != TapeRole.Finished || tape.Instance != TapeId || tape.Recording != OriginalRecording ||
                tape.Revision != OriginalRevision || tape.Complexity != Complexity) return false;
            foreach (var edit in edits)
                if (Tape.GetEditStatus(tape, edit) != EditStatus.Ready) return false;
            return true;
        }

        internal bool CommittedTo(Tape? tape)
        {
            if (tape?.Role != TapeRole.Finished || tape.Instance != TapeId || tape.Complexity != Complexity ||
                tape.Recording != (IsLegacyMaster ? OutputRevision : OriginalRecording) || tape.Revision != OutputRevision)
                return false;
            foreach (var edit in edits)
            {
                bool applied = edit switch
                {
                    EditKind.RoughCut => IsLegacyMaster && tape.Content.Edits == EditKind.None,
                    EditKind.Rental => tape.Content.Rental == RentalMode.Standard,
                    EditKind.TrackedRental => tape.Content.Rental == RentalMode.Tracked,
                    EditKind.RemoveRental => tape.Content.Rental == RentalMode.None,
                    _ => tape.Content.HasEdit(edit)
                };
                if (!applied) return false;
            }
            return true;
        }

        internal EditorJob AdvanceNight() => new EditorJob(OutputRevision, TapeId, OriginalRecording,
            OriginalRevision, chips, edits, Complexity, Workload, Math.Min(Workload, PoweredNights + 1), FromPanel);

        internal Tape? Finish(Tape? tape, int chip, EditKind edit, int current, int target) =>
            Count == 1 && chip == ChipId && edit == Operation ? FinishWork(tape, current, target) : null;

        internal Tape? FinishWork(Tape? tape, int current, int target) =>
            PoweredNights > 0 && current >= target && target == Workload && MatchesTape(tape)
                ? Apply(tape!, edits, OutputRevision) : null;

        internal string Encode()
        {
            var text = string.Join("|", FromPanel ? "2" : "1", OutputRevision.ToString("N"), TapeId.ToString("N"),
                OriginalRecording.ToString("N"), OriginalRevision.ToString("N"), ChipId.ToString(CultureInfo.InvariantCulture),
                ((uint)Operation).ToString(CultureInfo.InvariantCulture),
                Complexity.ToString(CultureInfo.InvariantCulture), Workload.ToString(CultureInfo.InvariantCulture),
                PoweredNights.ToString(CultureInfo.InvariantCulture));
            for (int i = 1; i < Count; i++)
                text += "|" + chips[i].ToString(CultureInfo.InvariantCulture) + "|" + ((uint)edits[i]).ToString(CultureInfo.InvariantCulture);
            return text;
        }

        internal static EditorJob? Read(string? text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 240) return null;
            var p = text.Split('|');
            bool panel = p[0] == "2";
            if ((panel ? p.Length != 10 && p.Length != 12 && p.Length != 14 : p.Length != 10 || p[0] != "1") ||
                !Guid.TryParseExact(p[1], "N", out var output) || output == Guid.Empty ||
                !Guid.TryParseExact(p[2], "N", out var tape) || tape == Guid.Empty ||
                !Guid.TryParseExact(p[3], "N", out var recording) ||
                !Guid.TryParseExact(p[4], "N", out var revision) ||
                (recording == Guid.Empty) != (revision == Guid.Empty) || output == recording || output == revision ||
                (panel && recording == Guid.Empty) ||
                !ParseInt(p[7], out var complexity) || !Tape.ValidComplexity(complexity) ||
                !ParseInt(p[8], out var work) || work <= 0 || work > TapeComplexity.MaxJobWorkload ||
                !ParseInt(p[9], out var nights) || (!panel && nights == 0) || nights > work)
                return null;
            var ids = new int[1 + (p.Length - 10) / 2];
            var edits = new EditKind[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                int offset = i == 0 ? 5 : 8 + 2 * i;
                if (!ParseInt(p[offset], out ids[i]) ||
                    !uint.TryParse(p[offset + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var op)) return null;
                edits[i] = (EditKind)op;
            }
            if (!ValidChips(ids) || !(recording == Guid.Empty && edits[0] == EditKind.RoughCut) && !Compatible(edits))
                return null;
            return new EditorJob(output, tape, recording, revision, ids, edits, complexity, work, nights, panel);
        }

        private static bool ParseInt(string value, out int result) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
}
