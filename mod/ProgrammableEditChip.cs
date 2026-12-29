using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // Only catalog IDs are stored. The physical chip keeps its own price, ID, ownership
    // and job locks, and never acquires native printer tags or a source item's state.
    internal static class ProgrammableEditChip
    {
        private const string MemoryKey = "braindance_expansion.edit_memory_v1";
        private const string ActiveKey = "braindance_expansion.edit_active_v1";
        internal const string Sprite = "bd-programmable-edit-chip";
        internal const int Width = 3, Height = 1;
        internal static bool IsChip(GameItem? item) =>
            item != null && item.identifier == EditorCommerceRules.ProgramId && item.unitCount == 1;

        internal static GameItem Create()
        {
            var chip = ItemDirectory.CreateEmptyItem(EditorCommerceRules.ProgramId);
            chip.SetSpriteAndShapeFromMod(ExpansionMod.Id, Sprite);
            InventoryArt.SetNewFootprint(chip, Width, Height);
            ExpansionMod.LimitToOne(chip);
            AudioHelper.InitSmallModule(chip);
            Set(chip, MemoryKey, "");
            Set(chip, ActiveKey, "");
            ApplyCopy(chip);
            chip.mayActivateSlotItemFunc = chip.canActivateSlotItemFunc = (self, _, __) => Usable(self);
            chip.onActivateSlotItemFunc = (self, _, __) => EditChipWindow.Show(self);
            chip.maySelectSlotItemFunc = (_, __, ___) => true;
            chip.canSelectSlotItemFunc = (self, _, __) => Usable(self);
            chip.mayThisTargetItemFunc += Target;
            chip.canThisTargetItemFunc += CanScan;
            chip.onThisTargetItemFunc += (self, other) =>
            {
                if (Scan(self, other) == 0) return;
                AudioManager.Instance?.Play3("scanner_activate");
                EditChipWindow.Refresh(self);
            };
            chip.onLoaded += loaded =>
            {
                ApplyCopy(loaded);
                // Retain unknown memory entries for a future version, but never execute them.
                if (!string.IsNullOrEmpty(loaded.ReadTagString(ActiveKey)) && Active(loaded) == null)
                {
                    Set(loaded, ActiveKey, "");
                    loaded.SyncModifiedState();
                }
            };
            return chip;
        }

        private static void ApplyCopy(GameItem chip)
        {
            chip.name = ExpansionMod.L("program_chip_name");
            chip.shortDescription = ExpansionMod.L("program_chip_desc");
            EditorCommerce.ApplyPrice(chip, EditorCommerceRules.Programmable.Price);
        }

        internal static bool Usable(GameItem chip) => IsChip(chip) && GeneralHelper.IsItemEffectivelyOwned(chip);

        private static void Set(GameItem chip, string tag, string value) =>
            chip.ModifyTag(tag, state => state.Enable().SetString(value), skipValidate: true);

        internal static EditorStockProduct? Recipe(string? id) =>
            !string.IsNullOrEmpty(id) && EditorCommerceRules.TryGetChip(id!, out var p) &&
            p.Edit != EditKind.RoughCut && p.IsChip ? p : null;

        internal static List<string> Memory(GameItem chip)
        {
            var result = new List<string>();
            if (!IsChip(chip)) return result;
            string raw = chip.ReadTagString(MemoryKey);
            if (string.IsNullOrEmpty(raw)) return result;
            foreach (string id in raw.Split(';'))
                if (id.Length != 0 && !result.Contains(id)) result.Add(id);
            return result;
        }

        internal static string? LearnedId(GameItem chip, EditKind? edit)
        {
            if (!IsChip(chip)) return null;
            foreach (string id in Memory(chip))
                if (Recipe(id) is EditorStockProduct product && (!edit.HasValue || product.Edit == edit)) return id;
            return null;
        }

        internal static string SelectedId(GameItem chip) => chip.ReadTagString(ActiveKey);

        // Only the install transaction may switch a chip while the editor is processing.
        // The editor refreshes once after the whole selection commits or rolls back.
        internal static void SetPlanProgram(GameItem chip, string id)
        {
            Set(chip, ActiveKey, id);
            chip.SyncModifiedState();
        }

        // Editor display and turbo checks poll this frequently. Match an entire token
        // without splitting the memory, allocating an item or changing saved state.
        internal static EditorStockProduct? Active(GameItem chip)
        {
            if (!IsChip(chip)) return null;
            var product = Recipe(SelectedId(chip));
            if (product == null) return null;
            string raw = chip.ReadTagString(MemoryKey);
            if (string.IsNullOrEmpty(raw)) return null;
            for (int start = 0; start < raw.Length;)
            {
                int end = raw.IndexOf(';', start);
                if (end < 0) end = raw.Length;
                if (end - start == product.Id.Length && string.CompareOrdinal(raw, start, product.Id, 0, end - start) == 0)
                    return product;
                start = end + 1;
            }
            return null;
        }

        internal static bool Busy(GameItem chip) => ProgrammableChipHelper.IsBusy(chip) || OvernightEditor.ProgramLocked(chip);

        private static bool Target(GameItem chip, GameItem other) =>
            other != null && !ReferenceEquals(chip, other) && other.unitCount == 1 &&
            (IsChip(other) || Recipe(other.identifier) != null) &&
            Usable(chip) && GeneralHelper.IsItemEffectivelyOwned(other);

        internal static bool CanScan(GameItem chip, GameItem other)
        {
            if (!Target(chip, other)) return false;
            var known = Memory(chip);
            if (!IsChip(other)) return !known.Contains(other.identifier);
            foreach (string id in Memory(other))
                if (Recipe(id) != null && !known.Contains(id)) return true;
            return false;
        }

        // Collect additions once per operation, including scan-all. A second programmer
        // contributes only missing programs and never changes a prior selection.
        private static string? Collect(GameItem chip, GameItem other, List<string> known)
        {
            if (!Target(chip, other)) return null;
            if (!IsChip(other))
            {
                if (known.Contains(other.identifier)) return null;
                known.Add(other.identifier);
                return other.identifier;
            }
            int count = known.Count;
            foreach (string id in Memory(other))
                if (Recipe(id) != null && !known.Contains(id)) known.Add(id);
            return known.Count == count ? null : Active(other)?.Id ?? known[count];
        }

        internal static int Scan(GameItem chip, GameItem other)
        {
            var known = Memory(chip);
            int count = known.Count;
            string? first = Collect(chip, other, known);
            return Append(chip, known, count, first);
        }

        internal static int ScanAll(GameItem chip)
        {
            var shop = EmporiumEntry.Instance;
            if (!Usable(chip) || shop == null) return 0;
            var known = Memory(chip);
            int count = known.Count;
            string? first = null;
            foreach (var item in shop.GetAllOwnedItems())
            {
                string? candidate = Collect(chip, item, known);
                first ??= candidate;
            }
            return Append(chip, known, count, first);
        }

        private static int Append(GameItem chip, List<string> known, int before, string? first)
        {
            if (first == null || known.Count == before || !Usable(chip)) return 0;
            bool select = Active(chip) == null && !Busy(chip);
            Set(chip, MemoryKey, string.Join(";", known));
            if (select) Set(chip, ActiveKey, first);
            Changed(chip, select);
            return known.Count - before;
        }

        internal static bool Activate(GameItem chip, string id)
        {
            if (!Usable(chip) || Recipe(id) == null || Busy(chip) || !Memory(chip).Contains(id)) return false;
            Set(chip, ActiveKey, id);
            Changed(chip, true);
            return true;
        }

        internal static bool Delete(GameItem chip, string id)
        {
            if (!Usable(chip)) return false;
            bool active = chip.ReadTagString(ActiveKey) == id;
            if (active && Busy(chip)) return false;
            var known = Memory(chip);
            if (!known.Remove(id)) return false;
            if (active) Set(chip, ActiveKey, "");
            Set(chip, MemoryKey, string.Join(";", known));
            Changed(chip, active);
            return true;
        }

        private static void Changed(GameItem chip, bool selected)
        {
            chip.SyncModifiedState();
            if (selected) OvernightEditor.ProgramChanged(chip);
        }

        internal static void Tooltip(RichTextBuilder builder, GameItem chip)
        {
            var active = Active(chip);
            if (active == null) builder.AddLine(ExpansionMod.L("program_chip_idle"), true, RenderHandler.ColorPalette.LightOrange);
            else builder.AddLine(ExpansionMod.L("program_chip_active", ExpansionMod.L(active.Label)), true, RenderHandler.ColorPalette.LightGreen);
            builder.AddLine(ExpansionMod.L("program_chip_memory", Memory(chip).Count), true, RenderHandler.ColorPalette.LightCyan);
        }
    }
}
