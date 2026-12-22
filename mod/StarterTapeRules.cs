using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class StarterTapeRules
    {
        private static readonly string[] Faults = { "noise", "low-picture-quality", "rough-cut", "poor-quality" };
        private static readonly string[] Extras = { "single-pov", "well-known", "clear-audio", "high-picture-quality" };

        // Select a normal, unedited master. Account for its noise fault when targeting
        // a 125–150 credit first sale. A custom catalog falls back to the nearest price.
        internal static Tape? ChooseRaw(IEnumerable<PrimaryDefinition> themes, Guid physical,
            int complexity, Func<int, int> choose)
        {
            var candidates = new List<Tape>();
            int best = int.MaxValue;
            int preferred = 150 - TapeMarketRules.TraitValue(RecordingContent.Noise);
            foreach (var theme in themes)
            {
                if (!theme.LegalOrdinary || !theme.Valid()) continue;
                int index = theme.Step == 0 ? 0 : Math.Max(0, Math.Min(theme.SamplingCount - 1,
                    (preferred - theme.Min) / theme.Step));
                int price = theme.SampleBase(index);
                var raw = theme.CreateRaw(physical, complexity, price);
                if (raw == null) continue;
                int sale = TapeMarketRules.CommissionValue(price, Array.Empty<string>());
                int distance = Math.Max(0, Math.Max(125 - sale, sale - 150));
                int score = TapeComplexity.Score(raw);
                if (score >= 6) distance += 1000001 + score;
                if (distance > best) continue;
                if (distance < best) { candidates.Clear(); best = distance; }
                candidates.Add(raw);
            }
            if (candidates.Count == 0) return null;
            int pick = choose(candidates.Count);
            return pick >= 0 && pick < candidates.Count ? candidates[pick] : null;
        }

        internal static Tape? Choose(IEnumerable<PrimaryDefinition> themes, Guid physical, Guid recording,
            int complexity, Func<int, int> choose)
        {
            // For a given set of traits, the lowest allowed topic base always gives its lowest price.
            var cheapest = new List<Tape>();
            int lowest = int.MaxValue;
            foreach (var theme in themes)
            {
                if (!theme.LegalOrdinary || !theme.Valid()) continue;
                int primaryBase = theme.SampleBase(0);
                foreach (var fault in Faults)
                foreach (var extra in Extras)
                {
                    if (fault == "noise" && extra == "clear-audio" ||
                        fault == "low-picture-quality" && extra == "high-picture-quality") continue;
                    var tape = theme.CreateLegalFinished(physical, recording, complexity, primaryBase,
                        new SuppliedTraits(extra, fault, EditKind.None));
                    if (tape == null) continue;
                    int price = TapeMarketRules.Baseline(tape);
                    if (price > lowest) continue;
                    if (price < lowest)
                    {
                        cheapest.Clear();
                        lowest = price;
                    }
                    cheapest.Add(tape);
                }
            }
            if (cheapest.Count == 0) return null;
            int index = choose(cheapest.Count);
            return index >= 0 && index < cheapest.Count ? cheapest[index] : null;
        }
    }
}
