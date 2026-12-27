using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Render the chip's native description line in place. Passing raw <color> markup
    // to AddLine makes the native wrapper count and split the tags as visible letters.
    [HarmonyPatch(typeof(GameItemElement), "GetTooltipBasic")]
    internal static class EditorChipTooltip
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var readDescription = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.shortDescription));
            var addLine = AccessTools.Method(typeof(RichTextBuilder), nameof(RichTextBuilder.AddLine));
            var replacement = AccessTools.Method(typeof(EditorChipTooltip), nameof(AddDescription));
            if (readDescription == null || addLine == null || replacement == null) return code;

            // The description is the only AddLine with these nine arguments directly
            // after the description getter. Leave unrecognized game builds unchanged.
            var sites = new List<int>();
            for (int i = 10; i < code.Count; i++)
                if (code[i].Calls(addLine) && code[i-10].Calls(readDescription) &&
                    code[i-9].opcode == OpCodes.Ldc_I4_1 && code[i-8].opcode == OpCodes.Ldc_I4 &&
                    Equals(code[i-8].operand, 12895408) && code[i].blocks.Count == 0)
                    sites.Add(i);
            if (sites.Count != 1) return code;
            int site = sites[0];
            var load = new CodeInstruction(code[site]) { opcode = OpCodes.Ldarg_0, operand = null };
            code[site] = new CodeInstruction(OpCodes.Call, replacement);
            code.Insert(site, load);
            return code;
        }

        private static RichTextBuilder AddDescription(RichTextBuilder builder, string text, bool skipEmpty,
            RenderHandler.ColorPalette color, bool bold, bool italic, bool underline, bool strike,
            RenderHandler.ColorPalette background, RenderHandler.ColorPalette underlineColor,
            RenderHandler.ColorPalette strikeColor, GameItem item)
        {
            if (item == null || !EditorCommerceRules.TryGetChip(item.identifier, out var chip) ||
                string.IsNullOrEmpty(text) || text.IndexOf('[') < 0)
                return builder.AddLine(text, skipEmpty, color, bold, italic, underline, strike, background, underlineColor, strikeColor);

            var labels = TraitLabels(chip.Edit);
            int delta = chip.Edit == EditKind.ExplicitAdvertising ? TapeMarketRules.ExplicitAdPercent - 100 :
                TapeMarketRules.EditValue(chip.Edit);
            foreach (var line in text.Split('\n'))
            {
                foreach (var slice in Slices(line, labels, delta))
                    builder.Add(slice.Text, slice.Color.HasValue ? (RenderHandler.ColorPalette)slice.Color.Value : color,
                        "", bold, italic, underline, strike, background, underlineColor, strikeColor);
                builder.NextLine();
            }
            return builder;
        }

        // A chip usually names zero to two other traits. Resolve them once per tooltip,
        // including noise for the denoise chip, in the currently selected language.
        private static (string Label, int Value)[] TraitLabels(EditKind edit)
        {
            var source = ExpandedTraits.RequiredExtra(edit);
            var repairs = FaultCatalog.RepairedBy(edit);
            int count = repairs.Count + (source == null ? 0 : 1);
            if (count == 0) return Array.Empty<(string, int)>();
            var labels = new (string, int)[count];
            int at = 0;
            if (source != null) labels[at++] = Resolve(source);
            for (int i = 0; i < repairs.Count; i++) labels[at++] = Resolve(repairs[i]);
            return labels;

            static (string, int) Resolve(string id) =>
                (ExpansionMod.L("content_" + id), TapeMarketRules.TraitValue(id));
        }

        internal static IEnumerable<(string Text, int? Color)> Slices(string text,
            (string Label, int Value)[] labels, int effectValue)
        {
            for (int start = 0; start < text.Length;)
            {
                int open = text.IndexOf('[', start);
                if (open < 0) { yield return (text.Substring(start), null); yield break; }
                int close = text.IndexOf(']', open + 1);
                if (close < 0) { yield return (text.Substring(start), null); yield break; }
                if (open != start) yield return (text.Substring(start, open - start), null);
                int value = effectValue;
                int length = close - open - 1;
                foreach (var trait in labels)
                    if (trait.Label.Length == length && string.CompareOrdinal(text, open + 1, trait.Label, 0, length) == 0)
                        value = trait.Value;
                yield return (text.Substring(open, length + 2), ReaderReport.TraitColor(value));
                start = close + 1;
            }
        }
    }
}
