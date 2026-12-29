using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    internal static class EditorPreviewChanges
    {
        internal static string Text(RecordingContent before, RecordingContent after, int lane, Func<string, string> localize)
        {
            if (ReferenceEquals(before, after)) return "";
            var changes = new List<string>();
            void Removed(string key) => changes.Add($"<color=#F0B56F><s>[{localize(key)}]</s></color>");

            foreach (var chip in EditorCommerceRules.RegisteredChips)
            {
                var edit = chip.Edit;
                if (EditorWaveView.PreviewLane(edit) != lane) continue;

                // A repair can remove several faults even when its edit is already present.
                foreach (var id in FaultCatalog.RepairedBy(edit))
                    if (before.Faults.Contains(id) && !after.Faults.Contains(id)) Removed("content_" + id);
                if (ExpandedTraits.RequiredExtra(edit) is string source &&
                    before.ExtraContent.Contains(source) && !after.ExtraContent.Contains(source))
                    Removed("content_" + source);

                bool was = Has(before, edit), now = Has(after, edit);
                if (was && !now) Removed(chip.TraitLabel);
                if (!was && now) changes.Add($"<color=#9CDB73>+[{localize(chip.TraitLabel)}]</color>");
            }
            return string.Join(" ", changes);
        }

        // Rental mode is stored separately. Removing it adds no new trait.
        private static bool Has(RecordingContent content, EditKind edit) => edit switch
        {
            EditKind.Rental => content.Rental == RentalMode.Standard,
            EditKind.TrackedRental => content.Rental == RentalMode.Tracked,
            _ => content.HasEdit(edit)
        };
    }
}
