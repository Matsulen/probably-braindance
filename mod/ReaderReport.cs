using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class ReaderReport
    {
        internal static string RentalKey(RentalMode mode) =>
            mode == RentalMode.Tracked ? "reader_rental_tracked" :
            mode == RentalMode.Standard ? "reader_rental_standard" : "reader_rental_none";

        internal static int TraitColor(int delta) => delta > 0 ? 0x8FCC9A : delta < 0 ? 0xE7A087 : 0x9BAFC1;

        internal static string FormatTrait(string label, int delta)
        {
            string safe = SafeLabel(label);
            return $"<color=#{TraitColor(delta):X6}>[{safe}]</color>";
        }

        internal static string[] DetailLines(Tape tape, Func<string, string> localize, Func<string, int, string> creditLabel)
        {
            var content = tape.Content;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var lines = new List<string>();
            if (content.RentalThirdParty)
                lines.Add("<b><color=#E7A087>" + SafeLabel(localize("reader_rental_third_party")) + "</color></b>");
            string Valued(string label, int delta) =>
                FormatTrait(label, delta) + " <color=#42A28B>(" + SafeLabel(creditLabel(label, delta)) + ")</color>";
            // Expose primary contribution only for a known theme (older anonymous stock has no title).
            if (ConfirmedThemeCatalog.Find(content.PrimaryTheme) is PrimaryDefinition primary)
            {
                var groups = ThemeClassification.ForTheme(primary.Id);
                if (groups.Count != 0)
                {
                    lines.Add("<b>" + SafeLabel(localize("reader_group_classification")) + "</b>");
                    var labels = new List<string>();
                    foreach (var group in groups)
                        labels.Add($"<color=#{ThemeClassification.Color:X6}>[{SafeLabel(localize(ThemeClassification.Key(group)))}]</color>");
                    lines.Add(string.Join(" ", labels));
                }
                lines.Add("<b>" + SafeLabel(localize("reader_group_primary")) + "</b>");
                lines.Add(Valued(localize("primary_theme_" + primary.Id), TapeMarketRules.PrimaryContribution(tape)));
            }
            void AppendGroup(string heading, string empty, List<string> entries)
            {
                lines.Add("<b>" + SafeLabel(localize(heading)) + "</b>");
                if (entries.Count == 0) lines.Add(SafeLabel(localize(empty)));
                else lines.AddRange(entries);
            }
            List<string> Traits(IEnumerable<string> traits)
            {
                var result = new List<string>();
                foreach (string trait in traits)
                    result.Add(Valued(TapeMarketRules.IsKnownTrait(trait) ? localize("content_" + trait) : trait,
                        TapeMarketRules.TraitContribution(content, trait, seen)));
                return result;
            }
            AppendGroup("reader_group_extra", "reader_no_extra", Traits(content.ExtraContent));
            AppendGroup("reader_group_faults", "reader_no_faults", Traits(content.Faults));
            var edits = new List<string>();
            foreach (var chip in EditorCommerceRules.RegisteredChips)
            {
                if (!content.HasEdit(chip.Edit)) continue;
                int delta = chip.Edit == EditKind.ExplicitAdvertising ? TapeMarketRules.ExplicitDiscountContribution(tape) :
                    TapeMarketRules.EditContribution(content, chip.Edit);
                edits.Add(Valued(localize(chip.TraitLabel), delta));
            }
            AppendGroup("reader_group_edits", "reader_no_edits", edits);
            if (TapeMarketRules.IsCopy(tape))
            {
                lines.Add("<b>" + SafeLabel(localize("reader_copy_group")) + "</b>");
                lines.Add(Valued(localize("native_bd_copy"), TapeMarketRules.CopyContribution(tape)));
            }
            return lines.ToArray();
        }

        private static string SafeLabel(string label) =>
            label.Replace("<", "‹").Replace(">", "›").Replace("\r", "").Replace("\n", " ");
    }
}