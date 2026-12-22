using System;

namespace BraindanceExpansion
{
    internal enum TapeRole { Raw, Blank, Finished }

    internal sealed class Tape
    {
        internal Guid Instance { get; }
        internal TapeRole Role { get; }
        internal int Complexity { get; }
        internal Guid Recording { get; }
        internal Guid Revision { get; }
        internal Guid Source { get; }
        internal Guid LastJob { get; }
        internal RecordingContent Content { get; }

        // Restored from surplus_value_v1 before inventory decode. A copy shares
        // the recording but is not the physical disc offered by Nails.
        internal static Guid SurplusValueRecordingId { get; set; }
        internal bool IsSurplusValueOriginal => Role == TapeRole.Finished && Source == Guid.Empty &&
            Recording != Guid.Empty && Recording == SurplusValueRecordingId;

        internal bool IsCopyProtected => IsSurplusValueOriginal || Content.Release == CinemaRelease.Gold;

        // A single numbered original, using the same v7 representation as theatrical releases.
        internal static Tape GoldEdition(Guid physical, Guid recording, int complexity)
        {
            if (physical == Guid.Empty || recording == Guid.Empty || !ValidComplexity(complexity))
                throw new ArgumentException("Invalid collector original.");
            var film = CinemaRelease.Gold;
            var content = RecordingContent.Read(film.Theme, "", "", EditKind.None, false, false,
                CinemaRelease.GoldPrice, 0)!.WithRelease(film)!;
            return new Tape(physical, TapeRole.Finished, complexity, recording, recording,
                Guid.Empty, Guid.Empty, content);
        }

        private Tape(Guid id, TapeRole role, int complexity, Guid recording, Guid revision, Guid source,
            Guid lastJob, RecordingContent content)
        {
            Instance = id; Role = role; Complexity = complexity; Recording = recording; Revision = revision;
            Source = source; LastJob = lastJob; Content = content;
        }

        internal static Tape Raw(Guid id, int complexity, RecordingContent? content = null) =>
            id != Guid.Empty && ValidComplexity(complexity) && (content == null || (content.Edits == EditKind.None && !content.IsRental && content.Release == null))
                ? new Tape(id, TapeRole.Raw, complexity, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty,
                    content ?? RecordingContent.OrdinarySupplierRaw)
                : throw new ArgumentException("Invalid raw tape.");

        internal static Tape Blank(Guid id) => id != Guid.Empty
            ? new Tape(id, TapeRole.Blank, 0, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, RecordingContent.Empty)
            : throw new ArgumentException("Invalid blank.");

        // Derived scalars are tied to this immutable revision, not an inventory item or save slot.
        // A config reload replaces the revision token and recomputes these on next use.
        private (object? Revision, int Value) score;
        private (object? Revision, int Value) subtotal;
        private (object? Revision, int Value) finishedValue;

        internal int Score()
        {
            var revision = Balance.Revision;
            if (ReferenceEquals(score.Revision, revision)) return score.Value;
            int value = TapeComplexity.CalculateScore(this);
            score = (revision, value);
            return value;
        }

        internal int Subtotal()
        {
            var revision = Balance.Revision;
            if (ReferenceEquals(subtotal.Revision, revision)) return subtotal.Value;
            int value = TapeMarketRules.CalculateSubtotal(this);
            subtotal = (revision, value);
            return value;
        }

        internal int FinishedValue()
        {
            var revision = Balance.Revision;
            if (ReferenceEquals(finishedValue.Revision, revision)) return finishedValue.Value;
            int value = TapeMarketRules.CalculateFinishedValue(this);
            finishedValue = (revision, value);
            return value;
        }

        private string? encoded;
        internal string Encode() => encoded ??= TapeCodec.Encode(this);
        internal static Tape? Read(string? text) => TapeCodec.Read(text);

        // Keeps the same creation checks as the legacy decoder; no additional saved fields.
        internal static Tape RestoreFinished(Guid id, int complexity, Guid recording, Guid revision, Guid source,
            Guid lastJob, RecordingContent content) =>
            new Tape(id, TapeRole.Finished, complexity, recording, revision, source, lastJob, content);

        internal static EditStatus GetEditStatus(Tape? tape, EditKind edit)
        {
            if (tape == null || tape.Role == TapeRole.Blank || !RecordingContent.IsEditorOperation(edit))
                return EditStatus.MissingTape;
            if (tape.IsSurplusValueOriginal || tape.Content.Release != null) return EditStatus.ReadOnly;
            if (edit == EditKind.RoughCut)
                return tape.Role == TapeRole.Raw ? EditStatus.Ready : EditStatus.RequiresRaw;
            return tape.Role == TapeRole.Finished ? tape.Content.StatusFor(edit) : EditStatus.RequiresFinished;
        }

        internal static Tape? Edit(Tape? input, EditKind edit, Guid revision)
        {
            if (input == null || input.Role == TapeRole.Blank || revision == Guid.Empty ||
                revision == input.Revision || revision == input.Recording) return null;
            if (GetEditStatus(input, edit) != EditStatus.Ready) return null;
            // Rough cutting lifts the raw valuation discount without adding an edit or changing traits.
            var edited = edit == EditKind.RoughCut ? input.Content : input.Content.Apply(edit);
            return edited == null ? null :
                new Tape(input.Instance, TapeRole.Finished, input.Complexity,
                    input.Recording == Guid.Empty ? revision : input.Recording, revision,
                    input.Source, input.LastJob, edited);
        }

        internal Tape? Issue(CinemaRelease film)
        {
            if (Role != TapeRole.Finished || Source != Guid.Empty || film == CinemaRelease.Gold) return null;
            var content = Content.WithRelease(film);
            return content == null ? null : new Tape(Instance, Role, Complexity, Recording, Revision, Source, LastJob, content);
        }

        // Use at supplier creation; normal editor/copy jobs always propagate provenance from their input.
        internal Tape? AsThirdPartyRental()
        {
            if (Role != TapeRole.Finished) return null;
            var marked = Content.AsThirdPartyRental();
            return marked == null ? null : ReferenceEquals(marked, Content) ? this :
                new Tape(Instance, Role, Complexity, Recording, Revision, Source, LastJob, marked);
        }

        internal static Tape? FromRecordedSupplier(Tape? raw, Guid recording, SuppliedTraits? traits = null)
        {
            if (raw?.Role != TapeRole.Raw || recording == Guid.Empty) return null;
            var c = raw.Content;
            if (traits.HasValue && !SupplyBalance.TraitsValid(traits.Value, c.IsBlack)) return null;
            var ready = RecordingContent.Read(c.PrimaryTheme, traits?.Extras ?? string.Join(",", c.ExtraContent),
                traits?.Faults ?? "", traits?.Edit ?? EditKind.None, c.IsBlack,
                c.HasSpecialTag || traits?.MarkSpecial == true, c.RecordedPrimaryBase, c.OriginalContrabandLevel);
            return ready == null ? null : new Tape(raw.Instance, TapeRole.Finished, raw.Complexity, recording, recording,
                Guid.Empty, Guid.Empty, ready);
        }

        internal static Tape FromOrdinarySupplier(Guid physicalId, Guid recordingId, int complexity) =>
            SuppliedRecording(physicalId, recordingId, complexity, RecordingContent.OrdinarySupplierRaw);

        internal static Tape FromBlackSupplier(Guid physicalId, Guid recordingId, int complexity) =>
            SuppliedRecording(physicalId, recordingId, complexity, RecordingContent.BlackSupplierRaw);

        // These are already finished goods. Preserve their original denoise tag and single recording ID.
        private static Tape SuppliedRecording(Guid physicalId, Guid recordingId, int complexity, RecordingContent source)
        {
            if (physicalId == Guid.Empty || recordingId == Guid.Empty || !ValidComplexity(complexity))
                throw new ArgumentException("Invalid supplied recording.");
            return new Tape(physicalId, TapeRole.Finished, complexity, recordingId, recordingId,
                Guid.Empty, Guid.Empty, source.Apply(EditKind.Denoise)!);
        }

        internal static Tape? Finish(CopyJob job, Tape? source, Tape? blank)
        {
            if (source == null || blank == null || !job.Matches(source, blank)) return null;
            return new Tape(blank.Instance, TapeRole.Finished, job.Complexity, job.Recording, job.Revision,
                job.SourceId, job.Id, source.Content);
        }

        internal static bool ValidComplexity(int value) => value >= 1 && value <= 10;
    }

}
