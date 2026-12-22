using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    public sealed partial class ExpansionMod
    {
        private static void AddTapeInfo(RichTextBuilder builder, GameItem item)
        {
            if (OwnedEditChipCount.IsEditChip(item.identifier))
            {
                if (ProgrammableEditChip.IsChip(item)) ProgrammableEditChip.Tooltip(builder, item);
                builder.AddLine(L("edit_chip_owned_count", OwnedEditChipCount.Current(item.identifier)), true, RenderHandler.ColorPalette.LightCyan);
                return;
            }
            if (item.identifier != MasterId && item.identifier != CarrierId) return;
            var tape = ReadTape(item);
            if (tape == null || tape.Role == TapeRole.Blank) return;
            builder.AddLine(L("complexity", TapeComplexity.Score(tape)));
            var content = tape.Content;
            if (content.Release == CinemaRelease.Gold)
            {
                builder.AddLine(L("cinema_gold_desc"), true, (RenderHandler.ColorPalette)0xFFD477);
                builder.AddLine(L("cinema_gold_locked"));
            }
            else if (content.Release != null)
            {
                builder.AddLine(L("cinema_locked"));
                CinemaCollectionScanner.AddHint(builder, content.Release);
            }
            if (TapeMarketRules.IsCopy(tape)) builder.AddLine(L("bd_copy_value", TapeMarketRules.CopyPercent));
            if (tape.Role == TapeRole.Raw) builder.AddLine(L("reader_master_value"));
            var row = new TraitNameRow(builder);
            if (ConfirmedThemeCatalog.Find(content.PrimaryTheme) is PrimaryDefinition topic)
            {
                foreach (var classification in ThemeClassification.ForTheme(topic.Id))
                    row.Add("tape_classification_line", ThemeClassification.Label(classification), 0, ThemeClassification.Color);
                row.Add("tape_catalog_theme", L("primary_theme_" + topic.Id), TapeMarketRules.PrimaryContribution(tape));
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string trait in content.ExtraContent)
                row.Add("tape_extra_trait", TraitLabel(trait), TapeMarketRules.TraitContribution(content, trait, seen));
            foreach (string fault in content.Faults)
                row.Add("tape_fault_trait", TraitLabel(fault), TapeMarketRules.TraitContribution(content, fault, seen));

            foreach (var chip in EditorCommerceRules.RegisteredChips)
            {
                // Covert ads deliberately have no visible player-facing trait.
                if (chip.Edit == EditKind.HiddenAdvertising || chip.Edit == EditKind.Rental ||
                    chip.Edit == EditKind.TrackedRental || chip.Edit == EditKind.RemoveRental || !content.HasEdit(chip.Edit)) continue;
                var delta = chip.Edit == EditKind.ExplicitAdvertising ? TapeMarketRules.ExplicitDiscountContribution(tape) :
                    TapeMarketRules.EditContribution(content, chip.Edit);
                row.Add("tape_edits", L(chip.TraitLabel), delta);
            }
            row.End();
            if (tape.IsSurplusValueOriginal)
                builder.AddLine(L("sv_disc_blood", L("rental_scanner_name")));
        }


        private struct TraitNameRow
        {
            private readonly RichTextBuilder builder;
            private string? group;
            private string suffix;
            internal TraitNameRow(RichTextBuilder builder) { this.builder = builder; group = null; suffix = ""; }

            internal void Add(string category, string label, int delta, int? fixedColor = null)
            {
                if (group != category)
                {
                    End();
                    group = category;
                    var heading = L(category, "{0}");
                    var slot = heading.IndexOf("{0}", StringComparison.Ordinal);
                    if (slot < 0) builder.Add(heading + " ");
                    else
                    {
                        builder.Add(heading.Substring(0, slot));
                        suffix = heading.Substring(slot + 3);
                    }
                }
                else builder.Add(" ");

                var color = (RenderHandler.ColorPalette)(fixedColor ?? ReaderReport.TraitColor(delta));
                builder.Add("[" + label + "]", color);
            }

            internal void End()
            {
                if (group == null) return;
                if (suffix.Length != 0) builder.Add(suffix);
                builder.NextLine();
                suffix = "";
                group = null;
            }
        }

        private static string TraitLabel(string id) => TapeMarketRules.IsKnownTrait(id) ? L("content_" + id) : id;
    }
}
