using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class BuybackStockPlan
    {
        private const int Attempts = 64;

        internal readonly struct Plan
        {
            internal readonly int Count, Minimum, Maximum;
            internal Plan(int count, int minimum, int maximum) { Count = count; Minimum = minimum; Maximum = maximum; }
        }

        internal readonly struct Sample
        {
            internal readonly int Base;
            internal readonly SuppliedTraits Traits;
            internal Sample(int price, SuppliedTraits traits) { Base = price; Traits = traits; }
        }

        internal static Plan ForDay(int day, Func<int, int> roll)
        {
            if (day < 15) return default;
            if (day < 40) return new Plan(roll(100) < 50 ? 1 : 0, 100, 250);
            if (day < 75) return new Plan(1, 150, 350);
            return new Plan(roll(100) < 50 ? 2 : 1, 200, 450);
        }

        // Test real recording value before discounts or market features, never override it.
        // A bounded search allows unusual custom settings to produce no eligible supplement.
        internal static bool TrySupplement(IReadOnlyList<PrimaryDefinition> catalog, ISet<string> used,
            Plan plan, Func<int, int> roll, out PrimaryDefinition? theme, out Sample sample, int day = 1)
        {
            var options = new List<PrimaryDefinition>();
            foreach (var candidate in catalog)
                if (candidate.LegalOrdinary && candidate.Valid() && !used.Contains(candidate.Id))
                    options.Add(candidate);
            for (int i = 0; i < Attempts && options.Count > 0; i++)
            {
                var candidate = options[roll(options.Count)];
                int price = candidate.SampleBase(roll(candidate.SamplingCount));
                var traits = SupplyBalance.RollTraits(FinishedSupplier.BuybackSign, roll, day);
                var tape = candidate.CreateLegalFinished(Guid.NewGuid(), Guid.NewGuid(), 2, price, traits);
                if (tape == null) continue;
                int value = TapeMarketRules.Baseline(tape);
                if (value < plan.Minimum || value > plan.Maximum) continue;
                theme = candidate;
                sample = new Sample(price, traits);
                return true;
            }
            theme = null;
            sample = default;
            return false;
        }
    }
}
