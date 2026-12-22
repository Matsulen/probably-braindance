using System;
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
        // Mirror the approved copier rule while keeping the editor independently tunable.
        internal static int Speed(int performance, int quality) =>
            (int)Math.Min(10000L, Math.Max(0L, BaseSpeed * Balance.SpeedScale(performance, quality) / 10000L));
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
        internal int ChipId { get; }
        internal EditKind Operation { get; }
        internal int Complexity { get; }
        internal int Workload { get; }
        internal int PoweredNights { get; }
        // Both old direct edits on a master and old overnight rough cuts saved empty recording IDs.
        internal bool IsLegacyMaster => OriginalRecording == Guid.Empty;

        private EditorJob(Guid outputRevision, Guid tapeId, Guid recording, Guid revision, int chipId,
            EditKind operation, int complexity, int work, int nights)
        {
            OutputRevision = outputRevision; TapeId = tapeId; OriginalRecording = recording;
            OriginalRevision = revision; ChipId = chipId; Operation = operation;
            Complexity = complexity; Workload = work; PoweredNights = nights;
        }

        internal static EditorJob? Start(Guid revision, Tape? tape, int chipId, EditKind edit)
        {
            if (revision == Guid.Empty || tape?.Role != TapeRole.Finished || edit == EditKind.RoughCut ||
                revision == tape.Recording || revision == tape.Revision ||
                chipId <= 0 || Tape.GetEditStatus(tape, edit) != EditStatus.Ready) return null;
            return new EditorJob(revision, tape.Instance, tape.Recording, tape.Revision, chipId, edit,
                tape.Complexity, EditorTuning.Workload(tape, edit), 0);
        }

        internal bool Matches(Tape? tape, int chip, EditKind edit) =>
            tape?.Role == TapeRole.Finished && edit != EditKind.RoughCut &&
            tape.Instance == TapeId && tape.Recording == OriginalRecording &&
            tape.Revision == OriginalRevision && tape.Complexity == Complexity &&
            chip == ChipId && edit == Operation && Tape.GetEditStatus(tape, edit) == EditStatus.Ready;

        internal bool CommittedTo(Tape? tape) =>
            tape?.Role == TapeRole.Finished && tape.Instance == TapeId &&
            tape.Recording == (OriginalRecording == Guid.Empty ? OutputRevision : OriginalRecording) &&
            tape.Revision == OutputRevision && tape.Complexity == Complexity &&
            (Operation == EditKind.RoughCut ? OriginalRecording == Guid.Empty && tape.Content.Edits == EditKind.None :
                Operation == EditKind.Rental ? tape.Content.Rental == RentalMode.Standard :
                Operation == EditKind.TrackedRental ? tape.Content.Rental == RentalMode.Tracked :
                Operation == EditKind.RemoveRental ? tape.Content.Rental == RentalMode.None :
                tape.Content.HasEdit(Operation));

        internal EditorJob AdvanceNight() => new EditorJob(OutputRevision, TapeId, OriginalRecording,
            OriginalRevision, ChipId, Operation, Complexity, Workload, Math.Min(Workload, PoweredNights + 1));

        internal Tape? Finish(Tape? tape, int chip, EditKind edit, int current, int target) =>
            PoweredNights > 0 && current >= target && target == Workload && Matches(tape, chip, edit)
                ? Tape.Edit(tape, Operation, OutputRevision) : null;

        internal string Encode() => string.Join("|", "1", OutputRevision.ToString("N"), TapeId.ToString("N"),
            OriginalRecording.ToString("N"), OriginalRevision.ToString("N"), ChipId.ToString(CultureInfo.InvariantCulture),
            ((uint)Operation).ToString(CultureInfo.InvariantCulture),
            Complexity.ToString(CultureInfo.InvariantCulture), Workload.ToString(CultureInfo.InvariantCulture),
            PoweredNights.ToString(CultureInfo.InvariantCulture));

        internal static EditorJob? Read(string? text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 200) return null;
            var p = text.Split('|');
            if (p.Length != 10 || p[0] != "1" ||
                !Guid.TryParseExact(p[1], "N", out var output) || output == Guid.Empty ||
                !Guid.TryParseExact(p[2], "N", out var tape) || tape == Guid.Empty ||
                !Guid.TryParseExact(p[3], "N", out var recording) ||
                !Guid.TryParseExact(p[4], "N", out var revision) ||
                (recording == Guid.Empty) != (revision == Guid.Empty) || output == recording || output == revision ||
                !ParseInt(p[5], out var chip) || chip <= 0 ||
                !uint.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out var operation) || !RecordingContent.IsEditorOperation((EditKind)operation) ||
                ((EditKind)operation == EditKind.RoughCut && recording != Guid.Empty) ||
                !ParseInt(p[7], out var complexity) || !Tape.ValidComplexity(complexity) ||
                !ParseInt(p[8], out var work) || work <= 0 || work > TapeComplexity.MaxJobWorkload ||
                !ParseInt(p[9], out var nights) || nights < 1 || nights > work)
                return null;
            return new EditorJob(output, tape, recording, revision, chip, (EditKind)operation, complexity, work, nights);
        }

        private static bool ParseInt(string value, out int result) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
}
