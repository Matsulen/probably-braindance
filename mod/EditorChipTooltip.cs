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
            if (!EditorCommerceRules.TryGetChip(item.identifier, out var chip) || text.IndexOf('[') < 0)
                return builder.AddLine(text, skipEmpty, color, bold, italic, underline, strike, background, underlineColor, strikeColor);

            var source = ExpandedTraits.RequiredExtra(chip.Edit);
            if (chip.Edit == EditKind.Denoise) source = RecordingContent.Noise;
            var sourceLabel = source == null ? null : ExpansionMod.L("content_" + source);
            int delta = chip.Edit == EditKind.ExplicitAdvertising ? TapeMarketRules.ExplicitAdPercent - 100 :
                TapeMarketRules.EditValue(chip.Edit);
            var repaired = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in FaultCatalog.RepairedBy(chip.Edit))
                repaired[ExpansionMod.L("content_" + id)] = TapeMarketRules.TraitValue(id);
            foreach (var line in text.Split('\n'))
            {
                foreach (var slice in Slices(line, sourceLabel, source == null ? 0 : TapeMarketRules.TraitValue(source), delta))
                {
                    int? selected = slice.Color;
                    if (slice.Text.Length > 2 && slice.Text[0] == '[' && slice.Text[slice.Text.Length - 1] == ']' &&
                        repaired.TryGetValue(slice.Text.Substring(1, slice.Text.Length - 2), out int faultValue))
                        selected = ReaderReport.TraitColor(faultValue);
                    builder.Add(slice.Text, selected.HasValue ? (RenderHandler.ColorPalette)selected.Value : color,
                        "", bold, italic, underline, strike, background, underlineColor, strikeColor);
                }
                builder.NextLine();
            }
            return builder;
        }

        internal static IEnumerable<(string Text, int? Color)> Slices(string text, string? sourceLabel,
            int sourceValue, int effectValue)
        {
            for (int start = 0; start < text.Length;)
            {
                int open = text.IndexOf('[', start);
                if (open < 0) { yield return (text.Substring(start), null); yield break; }
                int close = text.IndexOf(']', open + 1);
                if (close < 0) { yield return (text.Substring(start), null); yield break; }
                if (open != start) yield return (text.Substring(start, open - start), null);
                string label = text.Substring(open + 1, close - open - 1);
                yield return (text.Substring(open, close - open + 1),
                    ReaderReport.TraitColor(label == sourceLabel ? sourceValue : effectValue));
                start = close + 1;
            }
        }
    }
}
