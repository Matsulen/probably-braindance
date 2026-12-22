using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    // IDs belong to releases, not to recording instances, localized titles or positions in a list.
    internal sealed class CinemaRelease
    {
        internal string Id { get; }
        internal string Theme { get; }
        internal string Palette { get; }
        internal string Extra { get; }
        internal string Sprite => this == Gold ? "bd-cinema-gold" : "bd-cinema-film-" + Id;
        internal string TitleKey => "cinema_title_" + Id;
        internal SuppliedTraits Traits => new SuppliedTraits(Extra, "", EditKind.None);

        private CinemaRelease(string id, string theme, string palette, string extra)
        {
            Id = id; Theme = theme; Palette = palette; Extra = extra;
        }

        // Sold-set bonus. Do not register in the film list or the merchant's theme and ID lookups.
        internal static readonly CinemaRelease Gold = new CinemaRelease("ultimate-romance", "romance", "pulse", "");
        internal const int GoldPrice = 5000;

        private static readonly CinemaRelease[] Films =
        {
            new CinemaRelease("afterhours", "sex", "pulse", "empathic-link"),
            new CinemaRelease("wolf", "luxury-life", "amber", "well-known"),
            new CinemaRelease("steak", "real-meat-feast", "ember", "taste-data"),
            new CinemaRelease("snow", "barefoot-snow", "ice", "temperature-sensation"),
            new CinemaRelease("holiday", "vacation", "mint", "deep-relaxation"),
            new CinemaRelease("restore", "romance", "pulse", "memory-gap"),
            new CinemaRelease("encore", "arena-headliner", "ember", "crowd-cheering"),
            new CinemaRelease("star", "star-date", "ice", "celebrity-recording"),
            new CinemaRelease("party", "sky-banquet", "mint", "clear-audio"),
            new CinemaRelease("bride", "dynasty-wedding", "amber", "dual-pov"),
            new CinemaRelease("edge", "extreme-sports", "mint", "vertigo"),
            new CinemaRelease("drift", "racing", "ember", "high-speed-chase"),
            new CinemaRelease("fight", "combat-sports", "amber", "real-pain"),
            new CinemaRelease("abyss", "diving", "ice", "restricted-breathing"),
            new CinemaRelease("lost", "space-exploration", "pulse", "eva"),
            new CinemaRelease("lap", "space-racing", "mint", "adrenaline"),
            new CinemaRelease("pilot", "spaceship-piloting", "amber", "infrared-vision"),
            new CinemaRelease("drop", "orbital-drop", "ember", "free-fall"),
            new CinemaRelease("whale", "whale-swim", "ice", "echolocation"),
            new CinemaRelease("angel", "cyberflight", "pulse", "rare-cyberware"),
            new CinemaRelease("double", "dual-body", "mint", "twin-pulse"),
            new CinemaRelease("dream", "lucid-dream", "ice", "high-picture-quality"),
        };
        internal static IReadOnlyList<CinemaRelease> Catalog { get; } = Array.AsReadOnly(Films);
        private static readonly Dictionary<string, CinemaRelease> ById = Films.ToDictionary(f => f.Id, StringComparer.Ordinal);
        private static readonly Dictionary<string, CinemaRelease> ByTheme = Films.ToDictionary(f => f.Theme, StringComparer.Ordinal);

        internal static CinemaRelease? Find(string id) => ById.TryGetValue(id, out var film) ? film : null;
        internal static CinemaRelease? ForSavedId(string id) => id == Gold.Id ? Gold : Find(id);
        internal static CinemaRelease? ForTheme(string theme) => ByTheme.TryGetValue(theme, out var film) ? film : null;
        internal static bool SignOffersFilm(int roll) => roll >= 0 && roll <
            Balance.Int("supply.buyback_cinema_percent", 60, 0, 100, "灯牌现货商人每张超梦为院线版的概率（%）。");

        // Regular topics are sampled without replacement. Only these slots may become releases.
        internal static CinemaRelease?[] PlanDelivery(IEnumerable<string> themes, int count)
        {
            var plan = themes.Select(ForTheme).ToArray();
            int left = Math.Min(2, Math.Max(1, count));
            for (int i = 0; i < plan.Length; i++)
                if (plan[i] != null && left-- <= 0) plan[i] = null;
            return plan;
        }
    }
}
