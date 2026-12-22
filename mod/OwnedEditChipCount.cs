using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class OwnedEditChipCount
    {
        internal static bool IsEditChip(string id) =>
            id == EditorCommerceRules.ProgramId || EditorCommerceRules.TryGetChip(id, out _);

        // Use the native owned inventory snapshot, including nested containers, machine slots,
        // display cases, and parked items. Do not count the seller's unpaid inventory.
        internal static int Current(string id)
        {
            if (!PlayerStore.HasInstance || EmporiumEntry.Instance == null) return 0;
            return Count(id, EmporiumEntry.Instance.GetAllOwnedItems(false, true), HiddenStashHelper.GetParkedItems());
        }

        internal static int Count(string id, IEnumerable<GameItem> owned, IEnumerable<GameItem> parked)
        {
            var seen = new HashSet<GameItem>();
            long total = 0;
            void Include(IEnumerable<GameItem> items)
            {
                foreach (var item in items)
                    if (item != null && item.identifier == id && item.unitCount > 0 &&
                        GeneralHelper.IsItemEffectivelyOwned(item) && seen.Add(item))
                        total += item.unitCount;
            }
            Include(owned);
            Include(parked);
            return (int)Math.Min(int.MaxValue, total);
        }
    }
}
