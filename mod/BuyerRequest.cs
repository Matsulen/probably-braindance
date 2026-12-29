using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal enum BuyerMatch { None, Partial, Full }

    internal static class BuyerRequest
    {
        // Only preview missing modifiers on display. On the sales counter they are already
        // item features. In either case use live events, even before vanilla stamps them.
        internal static long CounterPrice(GameItem item, bool forceMarkup = false, long extraMarketMod = 0L) =>
            item.GetCurrentValue(false, true, true, forceMarkup, extraMarketMod);

        // The caller supplies display discs after validating ownership, purchase eligibility and budget.
        internal static (string Classification, string Theme, string Extra) Draw(IReadOnlyList<Tape> display, bool upper, Func<int, int> roll)
        {
            var discs = display.Where(t => TapeMarketRules.MayBuy(t, false, false)).ToArray();
            var themePool = ConfirmedThemeCatalog.OrdinaryDemand(discs, includeUpper: upper).Select(t => t.Id).ToArray();
            var visible = discs.Select(t => t.Content.PrimaryTheme).SelectMany(ThemeClassification.ForTheme)
                .Distinct(StringComparer.Ordinal).ToArray();
            var fallback = themePool.SelectMany(ThemeClassification.ForTheme).Distinct(StringComparer.Ordinal).ToArray();
            var classifications = visible.Length > 0 ? visible : fallback;
            string classification = classifications.Length == 0 ? "" : classifications[roll(classifications.Length)];
            // Prefer a subject outside the chosen classification when possible, so the two
            // preferences widen the player's options instead of one subsuming the other.
            var otherThemes = themePool.Where(id => !ThemeClassification.ForTheme(id).Contains(classification)).ToArray();
            var subjects = otherThemes.Length > 0 ? otherThemes : themePool;
            string theme = subjects.Length == 0 ? "" : subjects[roll(subjects.Length)];
            string extra = "";
            if (visible.Length > 0)
            {
                int chance = Balance.Int("buyers.ordinary.display_extra_chance", 25, 0, 100,
                    "从符合分类需求的展示超梦中抽取额外词条的概率（%）。");
                if (roll(100) < chance)
                {
                    var tags = discs.Where(t => ThemeClassification.ForTheme(t.Content.PrimaryTheme).Contains(classification))
                        .SelectMany(t => t.Content.ExtraContent).Where(SupplyBalance.IsOrdinaryRequestExtra)
                        .Distinct(StringComparer.Ordinal).ToArray();
                    if (tags.Length != 0) extra = tags[roll(tags.Length)];
                }
            }
            return (classification, theme, extra.Length > 0 ? extra : SupplyBalance.RequestExtra(false, roll));
        }

        internal static bool Matches(Tape? tape, string classification, string theme) =>
            tape?.Role == TapeRole.Finished &&
            ((theme.Length > 0 && theme == tape.Content.PrimaryTheme) ||
             (classification.Length > 0 && ThemeClassification.ForTheme(tape.Content.PrimaryTheme).Contains(classification)));

        // A bonus alone never satisfies the main request. Black buyers ask only for the bonus.
        internal static BuyerMatch Match(Tape? tape, bool black, string classification, string theme,
            string extra, bool contraband)
        {
            if (tape == null || !TapeMarketRules.MayBuy(tape, black, contraband)) return BuyerMatch.None;
            bool bonus = extra.Length != 0 && tape.Content.ExtraContent.Contains(extra);
            if (black) return bonus ? BuyerMatch.Full : BuyerMatch.None;
            if (!Matches(tape, classification, theme)) return BuyerMatch.None;
            return bonus || extra.Length == 0 ? BuyerMatch.Full : BuyerMatch.Partial;
        }

        internal static int Delta(Tape? tape, bool black, string classification, string theme, string extra)
        {
            if (black) return TapeMarketRules.BuyerDelta(tape, true, Array.Empty<string>(), extra);
            if (tape?.Role != TapeRole.Finished || tape.Content.Release == CinemaRelease.Gold ||
                (classification.Length == 0 && theme.Length == 0)) return 0;
            if (!Matches(tape, classification, theme)) return TapeMarketRules.OffThemePercent - 100;
            return (extra.Length != 0 && tape.Content.ExtraContent.Contains(extra)
                ? TapeMarketRules.ThemeExtraPercent : TapeMarketRules.ThemePercent) - 100;
        }
        internal static string GreetingSuffix(Func<int, int> roll) => roll(4) switch
        {
            1 => "_shift",
            2 => "_repeat",
            3 => "_payday",
            _ => ""
        };

    }
}
