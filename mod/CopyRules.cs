using System;
using System.Globalization;

namespace BraindanceExpansion
{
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
