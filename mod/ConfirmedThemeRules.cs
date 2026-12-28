using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal sealed class PrimaryDefinition
    {
        internal string Id { get; }
        internal string LabelZh { get; }
        internal bool IsBlack { get; }
        internal int OriginalContrabandLevel { get; }
        internal int FixedBase { get; }
        internal int Min { get; }
        internal int Max { get; }
        internal int Step { get; }
        internal int SamplingCount => Step == 0 ? 1 : (Max - Min) / Step + 1;

        internal PrimaryDefinition(string id, string labelZh, bool isBlack, int level, int fixedBase, int min, int max, int step)
        {
            Id = id; LabelZh = labelZh; IsBlack = isBlack; OriginalContrabandLevel = level;
            FixedBase = fixedBase; Min = min; Max = max; Step = step;
        }

        internal bool Valid()
        {
            if (Id.Length == 0 || Id.Length > 48 || string.IsNullOrWhiteSpace(LabelZh) ||
                OriginalContrabandLevel < 0 || OriginalContrabandLevel > 3) return false;
            foreach (char ch in Id)
                if (!(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '-')) return false;
            if (Id == "vacation")
                return FixedBase == 0 && Min >= 100 && Max >= Min && Max <= 1000000 && Step > 0 && (Max - Min) % Step == 0;
            return FixedBase >= 100 && FixedBase <= 1000000 && Min == 0 && Max == 0 && Step == 0;
        }

        internal bool LegalOrdinary => !IsBlack && OriginalContrabandLevel == 0;
        internal int SampleBase(int index)
        {
            if (!Valid() || index < 0 || index >= SamplingCount) throw new ArgumentOutOfRangeException(nameof(index));
            return Step == 0 ? FixedBase : Min + Step * index;
        }

        internal bool MatchesBase(int value) => Valid() && (Step == 0 ? value == FixedBase :
            value >= Min && value <= Max && (value - Min) % Step == 0);

        internal Tape? CreateRaw(Guid physical, int complexity, int originalBase, string extraIds = "", bool special = false, bool previouslyRecorded = false) =>
            CreateRawWithFaults(physical, complexity, originalBase, extraIds, special, previouslyRecorded, RecordingContent.Noise);

        internal Tape? CreateCleanActorRaw(Guid physical, int complexity, int originalBase, string extraIds, bool special) =>
            LegalOrdinary ? CreateRawWithFaults(physical, complexity, originalBase, extraIds, special, true, "") : null;

        private Tape? CreateRawWithFaults(Guid physical, int complexity, int originalBase, string extraIds,
            bool special, bool previouslyRecorded, string faults)
        {
            if (previouslyRecorded ? originalBase < 100 || originalBase > 1000000 : !MatchesBase(originalBase)) return null;
            var data = RecordingContent.Read(Id, extraIds, faults, EditKind.None, IsBlack, special,
                originalBase, OriginalContrabandLevel);
            return data == null ? null : Tape.Raw(physical, complexity, data);
        }

        internal Tape? CreateLegalFinished(Guid physical, Guid recording, int complexity, int originalBase,
            SuppliedTraits? traits = null, bool previouslyRecorded = false)
        {
            if (!LegalOrdinary) return null;
            return CreateFinished(physical, recording, complexity, originalBase, traits, previouslyRecorded);
        }

        internal Tape? CreateFinished(Guid physical, Guid recording, int complexity, int originalBase,
            SuppliedTraits? traits = null, bool previouslyRecorded = false)
        {
            return Tape.FromRecordedSupplier(CreateRaw(physical, complexity, originalBase, previouslyRecorded: previouslyRecorded), recording, traits);
        }
    }

    internal static class ConfirmedThemeRules
    {
        // Budget stock is made from real legal topics and normal price rules. It never
        // carries a special price override, so the estimate also survives copying.
        internal static (PrimaryDefinition Theme, int Base)[] RollBudgetCompanyTapes(
            IReadOnlyList<PrimaryDefinition> themes, int count, int lowest, int highest, Func<int, int> roll)
        {
            if (count <= 0 || highest < lowest || highest < TapeMarketRules.MinimumPrice)
                return Array.Empty<(PrimaryDefinition, int)>();
            var options = new List<(PrimaryDefinition Theme, int First, int Count)>();
            int floor = TapeMarketRules.MinimumPrice >= lowest ? 0 : lowest;
            foreach (var theme in themes)
            {
                if (!theme.LegalOrdinary || !theme.Valid()) continue;
                if (theme.Step == 0)
                {
                    if (theme.FixedBase >= floor && theme.FixedBase <= highest)
                        options.Add((theme, 0, 1));
                }
                else
                {
                    int first = Math.Max(0, (floor - theme.Min + theme.Step - 1) / theme.Step);
                    int last = Math.Min(theme.SamplingCount - 1, (highest - theme.Min) / theme.Step);
                    if (highest >= theme.Min && last >= first) options.Add((theme, first, last - first + 1));
                }
            }
            var result = new List<(PrimaryDefinition, int)>();
            for (int i = 0; i < count && options.Count > 0; i++)
            {
                int index = roll(options.Count);
                var (theme, first, size) = options[index];
                options.RemoveAt(index);
                result.Add((theme, theme.SampleBase(first + roll(size))));
            }
            return result.ToArray();
        }

        internal static bool TrySelectDistinct(IReadOnlyList<PrimaryDefinition> source, int count,
            Func<int, int> chooseIndex, out PrimaryDefinition[] result)
        {
            result = Array.Empty<PrimaryDefinition>();
            if (count < 1 || source.Count < count || source.Any(p => !p.Valid()) ||
                source.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != source.Count) return false;
            var open = source.ToList();
            var selected = new PrimaryDefinition[count];
            for (int i = 0; i < count; i++)
            {
                int index = chooseIndex(open.Count);
                if (index < 0 || index >= open.Count) return false;
                selected[i] = open[index];
                open.RemoveAt(index);
            }
            result = selected;
            return true;
        }

        internal static int StandardActorQuotePercent => Balance.Int("actors.quote_percent", 75, 1, 1000,
            "暗网演员和旧上层区订单的片酬占粗剪估值的百分比（%）。");
        internal static int UpperActorQuotePercent => Balance.Int("actors.upper_quote_percent", 60, 1, 1000,
            "新上层区订单的片酬占按带噪音估算的粗剪估值的百分比（%）；预约时锁定。");

        internal static int ActorQuote(int finishedValue) => ActorQuoteAtPercent(finishedValue, StandardActorQuotePercent);

        // Currency is whole credits. A positive half-credit rounds away from zero.
        internal static int ActorQuoteAtPercent(int finishedValue, int percent)
        {
            if (finishedValue < 0) throw new ArgumentOutOfRangeException(nameof(finishedValue));
            return checked((int)(((long)finishedValue * percent + 50) / 100));
        }
    }
}
