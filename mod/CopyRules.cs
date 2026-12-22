using System;
using System.Globalization;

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

        // Versions 1-4 implicitly have no rental implant. Retain their canonical output when possible.
        // Version 5 appends physical implant type, never an open agreement, renter, due day or paid amount.
        // Version 6 appends supplier provenance; unmarked version-5 recordings remain shop implants.
        // Version 7 is a read-only cinema release: v4 fields plus the immutable film ID.
        internal string Encode() => string.Join("|", Content.Release != null ? "7" : Content.RentalThirdParty ? "6" :
            Content.IsRental ? "5" : Content.RecordedPrimaryBase.HasValue ? "4" : "3", Instance.ToString("N"),
            Role == TapeRole.Raw ? "r" : Role == TapeRole.Finished ? "f" : "b",
            Complexity.ToString(CultureInfo.InvariantCulture), Recording.ToString("N"), Source.ToString("N"),
            LastJob.ToString("N"), Revision.ToString("N"), Content.PrimaryTheme, string.Join(",", Content.ExtraContent),
            string.Join(",", Content.Faults), ((uint)Content.Edits).ToString(CultureInfo.InvariantCulture),
            Content.IsBlack ? "1" : "0", Content.HasSpecialTag ? "1" : "0") +
            (Content.RecordedPrimaryBase.HasValue || Content.IsRental ? "|" + (Content.RecordedPrimaryBase?.ToString(CultureInfo.InvariantCulture) ?? "") +
                "|" + Content.OriginalContrabandLevel.ToString(CultureInfo.InvariantCulture) : "") +
            (Content.IsRental ? "|" + ((int)Content.Rental).ToString(CultureInfo.InvariantCulture) : "") +
            (Content.RentalThirdParty ? "|1" : "") +
            (Content.Release == null ? "" : "|" + Content.Release.Id);

        internal static Tape? Read(string? text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return null;
            var p = text.Split('|');
            bool legacy1 = p.Length == 6 && p[0] == "1";
            bool legacy2 = p.Length == 7 && p[0] == "2";
            bool withThirdParty = p.Length == 18 && p[0] == "6" && p[17] == "1";
            bool withRental = withThirdParty || (p.Length == 17 && p[0] == "5");
            bool withRelease = p.Length == 17 && p[0] == "7";
            bool withCatalog = withRelease || withRental || (p.Length == 16 && p[0] == "4");
            bool current = withCatalog || (p.Length == 14 && p[0] == "3");
            if (!legacy1 && !legacy2 && !current) return null;

            if (!Guid.TryParseExact(p[1], "N", out var id) || id == Guid.Empty ||
                !int.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out var complexity) ||
                !Guid.TryParseExact(p[legacy1 ? 4 : 5], "N", out var source) ||
                !Guid.TryParseExact(p[legacy1 ? 5 : 6], "N", out var last)) return null;
            Guid recording = source;
            if (!legacy1 && !Guid.TryParseExact(p[4], "N", out recording)) return null;
            Guid revision = recording;
            if (current && !Guid.TryParseExact(p[7], "N", out revision)) return null;

            bool raw = (p[2] == "r" && !legacy1) || (p[2] == "m" && legacy1);
            var content = raw && !current ? RecordingContent.OrdinarySupplierRaw : RecordingContent.Empty;
            if (current)
            {
                if (!uint.TryParse(p[11], NumberStyles.None, CultureInfo.InvariantCulture, out var editBits) ||
                    (p[12] != "0" && p[12] != "1") || (p[13] != "0" && p[13] != "1")) return null;
                int? primaryBase = null, contrabandLevel = null;
                RentalMode rental = RentalMode.None;
                if (withRental)
                {
                    if (p[2] != "f" || (p[16] != "1" && p[16] != "2")) return null;
                    rental = p[16] == "1" ? RentalMode.Standard : RentalMode.Tracked;
                }
                if (withCatalog)
                {
                    if (!withRental || p[14].Length != 0)
                    {
                        if (!int.TryParse(p[14], NumberStyles.None, CultureInfo.InvariantCulture, out var price)) return null;
                        primaryBase = price;
                    }
                    if (!int.TryParse(p[15], NumberStyles.None, CultureInfo.InvariantCulture, out var level)) return null;
                    contrabandLevel = level;
                }
                var loaded = RecordingContent.Read(p[8], p[9], p[10], (EditKind)editBits, p[12] == "1",
                    p[13] == "1", primaryBase, contrabandLevel, rental, withThirdParty);
                if (withRelease)
                {
                    if (p[2] != "f" || !(CinemaRelease.ForSavedId(p[16]) is CinemaRelease film)) return null;
                    if (film == CinemaRelease.Gold && (source != Guid.Empty || last != Guid.Empty ||
                        revision != recording || primaryBase != CinemaRelease.GoldPrice ||
                        p[9].Length != 0 || p[10].Length != 0)) return null;
                    loaded = loaded?.WithRelease(film);
                }
                if (loaded == null) return null;
                content = loaded;
            }

            bool noOrigin = source == Guid.Empty && last == Guid.Empty;
            bool noRecording = recording == Guid.Empty && revision == Guid.Empty;
            if (raw && ValidComplexity(complexity) && noRecording && noOrigin && content.Edits == EditKind.None)
                return Raw(id, complexity, content);
            if (p[2] == "b" && complexity == 0 && noRecording && noOrigin && !content.IsBlack &&
                !content.HasSpecialTag && content.PrimaryTheme.Length == 0 && content.ExtraContent.Count == 0 &&
                content.Faults.Count == 0 && content.Edits == EditKind.None)
                return Blank(id);

            bool finished = (p[2] == "f" && !legacy1) || (p[2] == "c" && legacy1);
            bool copyOrigin = source != Guid.Empty && source != id && last != Guid.Empty;
            if (finished && ValidComplexity(complexity) && recording != Guid.Empty && revision != Guid.Empty &&
                (copyOrigin || (!legacy1 && noOrigin)))
                return new Tape(id, TapeRole.Finished, complexity, recording, revision, source, last, content);
            return null;
        }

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

    internal sealed class CopyJob
    {
        internal Guid Id { get; }
        internal Guid SourceId { get; }
        internal Guid CarrierId { get; }
        internal Guid Recording { get; }
        internal Guid Revision { get; }
        internal int Complexity { get; }
        internal int Workload { get; }
        private CopyJob(Guid id, Guid source, Guid carrier, Guid recording, Guid revision, int complexity, int workload)
        { Id = id; SourceId = source; CarrierId = carrier; Recording = recording; Revision = revision; Complexity = complexity; Workload = workload; }

        internal static CopyJob? Start(Guid id, Tape? source, Tape? blank)
        {
            if (id == Guid.Empty || source?.Role != TapeRole.Finished || source.Source != Guid.Empty || blank?.Role != TapeRole.Blank ||
                source.IsCopyProtected || source.Instance == blank.Instance || source.Recording == Guid.Empty || source.Revision == Guid.Empty) return null;
            return new CopyJob(id, source.Instance, blank.Instance, source.Recording, source.Revision, source.Complexity,
                TrialTuning.Workload(source));
        }

        // An already-paid v2/v3 job may still have a copy as its source. Permit
        // completion against its exact saved IDs, never a new job on that disc.
        internal bool Matches(Tape? source, Tape? blank) =>
            source?.Role == TapeRole.Finished && !source.IsCopyProtected && blank?.Role == TapeRole.Blank &&
            source.Instance == SourceId && source.Recording == Recording && source.Revision == Revision &&
            source.Complexity == Complexity && blank.Instance == CarrierId;

        internal bool CommittedTo(Tape? output) =>
            output?.Role == TapeRole.Finished && output.Instance == CarrierId && output.Recording == Recording &&
            output.Revision == Revision && output.Source == SourceId &&
            output.Complexity == Complexity && output.LastJob == Id;

        internal string Encode() => string.Join("|", "3", Id.ToString("N"), SourceId.ToString("N"),
            CarrierId.ToString("N"), Recording.ToString("N"), Complexity.ToString(CultureInfo.InvariantCulture),
            Workload.ToString(CultureInfo.InvariantCulture), Revision.ToString("N"));

        internal static CopyJob? Read(string? text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 192) return null;
            var p = text.Split('|');
            bool legacy = p.Length == 7 && p[0] == "2";
            if ((!legacy && (p.Length != 8 || p[0] != "3")) ||
                !Guid.TryParseExact(p[1], "N", out var id) || id == Guid.Empty ||
                !Guid.TryParseExact(p[2], "N", out var source) || source == Guid.Empty ||
                !Guid.TryParseExact(p[3], "N", out var carrier) || carrier == Guid.Empty || carrier == source ||
                !Guid.TryParseExact(p[4], "N", out var recording) || recording == Guid.Empty ||
                !int.TryParse(p[5], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ||
                !Tape.ValidComplexity(n) ||
                !int.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out var work) ||
                work <= 0 || work > TapeComplexity.MaxJobWorkload) return null;
            Guid revision = recording;
            if (!legacy && (!Guid.TryParseExact(p[7], "N", out revision) || revision == Guid.Empty)) return null;
            return new CopyJob(id, source, carrier, recording, revision, n, work);
        }
    }

    internal static class TrialTuning
    {
        internal static int StarterComplexity => Balance.Int("tape.complexity.initial", 2, 1, 10, "未另行指定的新盘使用的旧版机器复杂度（1–10），只在没有正式题材的旧盘或测试盘上作为复杂度。");
        internal static int BaseWorkload => Balance.Int("machines.duplicator.base_workload", 12, 0, 10000, "每次复制的基础工作量，加上复杂度折算的工作量；只影响新任务。");
        internal static int Workload(Tape source)
        {
            int normal = BaseWorkload + TapeComplexity.Workload(TapeComplexity.Score(source));
            int rate = Balance.Int("machines.duplicator.value_per_work", 15, 0, 1000000,
                "每点复制工作量对应的原盘估值上限。按估值折算的最低工作量向上取整，0 表示不设下限。仅影响新任务。");
            if (rate == 0) return normal;
            long value = TapeMarketRules.CopyWorkValue(source);
            return Math.Max(normal, (int)Math.Min(TapeComplexity.MaxJobWorkload, (value + rate - 1L) / rate));
        }
        internal static int BaseSpeed => Balance.Int("machines.duplicator.speed", 12, 1, 10000, "复制机每晚的基础工作进度点数（未计算模组效果）。");
        internal static int BaseEnergy => Balance.Int("machines.duplicator.energy", 12, 1, 1000, "复制机每晚基础耗电量（未计算效率模组）。");
        internal static int MasterValue => Balance.Int("tape.price.legacyMaster", 100, 0, 1000000, "无题材基础定价的旧版母带或超梦原件价值（信用点）。");
        internal static int BlankValue => Balance.Int("tape.price.blank", 25, 0, 1000000, "空白超梦盘基准价值（信用点）。");
        internal static int FixtureSpecialPremium => Balance.Int("tape.price.legacySpecialPremium", 15, 0, 1000000, "旧版盘特殊词条加值（信用点；打码后失效）。");

        internal static int BaseValue(Tape tape) => tape.Role == TapeRole.Blank ? BlankValue :
            (tape.Content.RecordedPrimaryBase ?? MasterValue) +
            (tape.Content.HasSpecialPremium ? FixtureSpecialPremium : 0);

        internal static int Speed(int performance, int quality)
        {
            long combined = Balance.SpeedScale(performance, quality);
            return (int)Math.Min(10000L, Math.Max(0L, BaseSpeed * combined / 10000L));
        }
    }
}
