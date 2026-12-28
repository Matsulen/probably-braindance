using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    // Genre is derived from the stable primary theme ID; no per-disc save fields.
    internal static class ThemeClassification
    {
        internal const int Color = 0xBD9AF2;

        private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ByTheme = Build();
        private static readonly HashSet<string> Known = new HashSet<string>(
            ByTheme.Values.SelectMany(groups => groups), StringComparer.Ordinal);

        internal static IReadOnlyList<string> ForTheme(string id) =>
            id != null && ByTheme.TryGetValue(id, out var list) ? list : Array.Empty<string>();

        internal static IEnumerable<string> Categories => Known;
        internal static bool IsKnown(string id) => Known.Contains(id);

        internal static string Key(string id) => "tape_classification_" + id;
        internal static string Label(string id) => ExpansionMod.L(Key(id));

        private static IReadOnlyDictionary<string, IReadOnlyList<string>> Build()
        {
            var groups = new (string Id, string Themes)[]
            {
                ("life", "sex real-meat-feast barefoot-snow vacation romance star-date sky-banquet dynasty-wedding food shopping celebrity-social party interview emergency-rescue medical courier-run"),
                ("luxury", "luxury-life star-date sky-banquet dynasty-wedding space-yacht zero-g-pool penthouse private-beach supercar-test-drive royal-banquet first-class-flight private-concert paradise-resort premium-cyberware celebrity-social"),
                ("performance", "arena-headliner private-concert performance"),
                ("competition", "racing combat-sports space-racing pit-fight courier-run"),
                ("thrill", "extreme-sports racing combat-sports space-racing orbital-drop supercar-test-drive tower-cleaning train-surfing pit-fight pressure-loss-test loan-shark-chase cyberware-rampage prison-break robbery assault kidnapping explosive-damage blast-survivor mine-blast live-grid courier-run"),
                ("exploration", "diving space-exploration space-racing spaceship-piloting orbital-drop whale-swim tower-cleaning scrap-eva flooded-tunnels space-yacht zero-g-pool first-class-flight"),
                ("sensation", "cyberflight dual-body lucid-dream prosthetic-trial tear-gas paid-drug-trial gravity-test premium-cyberware cyberware-rampage brain-in-a-vat black-market-body neural-overclock eye-hijack memory-intrusion animal-senses near-death-experience drug-use cyberware-modification scientific-experiment dream sight-restored illegal-human-experiment furnace-shift"),
                ("horror", "pressure-loss-test awake-surgery murder cyberware-rampage buried-alive torture brain-in-a-vat black-market-body horror near-death-experience taboo-sexual-experience kidnapping illegal-human-experiment blast-survivor"),
                ("crime", "murder torture prison-break drug-use robbery high-rise-infiltration arson eye-hijack memory-intrusion assault kidnapping illegal-human-experiment smuggling drug-trade organ-trade theft explosive-damage covert-filming identity-theft"),
                ("lower", "tower-cleaning train-surfing scrap-eva flooded-tunnels pit-fight prosthetic-trial pressure-loss-test tear-gas awake-surgery loan-shark-chase paid-drug-trial gravity-test mine-blast furnace-shift live-grid courier-run"),
                ("upper", "space-yacht zero-g-pool penthouse private-beach supercar-test-drive royal-banquet first-class-flight private-concert paradise-resort premium-cyberware luxury-life star-date sky-banquet dynasty-wedding"),
            };
            var themes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var group in groups)
                foreach (var theme in group.Themes.Split(' '))
                {
                    if (!themes.TryGetValue(theme, out var list))
                        themes.Add(theme, list = new List<string>());
                    list.Add(group.Id);
                }
            return themes.ToDictionary(x => x.Key, x => (IReadOnlyList<string>)x.Value.AsReadOnly(), StringComparer.Ordinal);
        }
    }
}
