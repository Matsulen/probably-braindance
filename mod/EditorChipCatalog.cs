using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    // One card per edit. Owned copies are visible even when they cannot leave storage.
    internal sealed class EditorChipCatalog
    {
        internal sealed class Sources
        {
            internal int Ordinary, Programs;
            internal List<GameItem> Candidates = new List<GameItem>();
        }

        private readonly Dictionary<EditKind, Sources> entries = EditorCommerceRules.RegisteredChips
            .Where(p => p.Edit != EditKind.RoughCut).ToDictionary(p => p.Edit, _ => new Sources());

        internal Sources this[EditKind edit] => entries[edit];

        internal EditorChipCatalog(GameItem[] available, IEnumerable<GameItem> owned, EditorJob? plan)
        {
            var usable = new HashSet<GameItem>(available);
            foreach (var chip in available.Concat(owned).Distinct())
            {
                if (chip == null || !OwnedEditChipCount.IsEditChip(chip.identifier) || chip.unitCount < 1 ||
                    !GeneralHelper.IsItemEffectivelyOwned(chip)) continue;
                if (ProgrammableEditChip.IsChip(chip))
                {
                    foreach (var id in ProgrammableEditChip.Memory(chip))
                        if (ProgrammableEditChip.Recipe(id) is EditorStockProduct recipe)
                        {
                            var sources = entries[recipe.Edit];
                            sources.Programs++;
                            if (usable.Contains(chip)) sources.Candidates.Add(chip);
                        }
                }
                else if (entries.TryGetValue(ExpansionMod.GetEditKind(chip), out var sources))
                {
                    sources.Ordinary += chip.unitCount;
                    if (usable.Contains(chip)) sources.Candidates.Add(chip);
                }
            }

            // Preserve exact pending selections. Stable ordering keeps installed chips first
            // within each group, then follows native inventory order without allocating IDs.
            foreach (var pair in entries)
            {
                var chips = pair.Value.Candidates;
                if (chips.Count < 2) continue;
                int Priority(GameItem chip)
                {
                    bool active = ExpansionMod.GetEditKind(chip) == pair.Key;
                    if (active && plan != null && plan.Uses(chip.uniqueId)) return 0;
                    if (!ProgrammableEditChip.IsChip(chip)) return 1;
                    return active ? 2 : 3;
                }
                pair.Value.Candidates = chips.OrderBy(Priority).ToList();
            }
        }

        // At most three edits. Reassign an earlier choice if a later edit needs that chip.
        internal GameItem[]? Resolve(EditKind[] edits, Func<GameItem[], bool>? fits = null)
        {
            if (!EditorJob.Compatible(edits)) return null;
            var result = new GameItem[edits.Length];
            bool Assign(int index)
            {
                if (index == edits.Length) return fits == null || fits(result);
                // All stock copies need the same space. At most N-1 can be needed by other
                // edits, so keep N alternatives plus every possible installed occupant.
                int stock = 0;
                foreach (var chip in entries[edits[index]].Candidates)
                {
                    if (!(chip.parentInventory is GameSlotInventory) && ++stock > edits.Length) continue;
                    if (Array.IndexOf(result, chip, 0, index) >= 0) continue;
                    result[index] = chip;
                    if (Assign(index + 1)) return true;
                }
                return false;
            }
            return Assign(0) ? result : null;
        }
    }
}
