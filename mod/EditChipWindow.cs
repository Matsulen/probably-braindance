using System;
using UnityEngine;
using UnityEngine.UI;

namespace BraindanceExpansion
{
    // A separate native paper window keeps printer recipes and editing functions disjoint.
    internal static class EditChipWindow
    {
        private const string Id = "braindance_expansion.edit_chip";
        private static GameItem? current;
        private static RectTransform? list;
        private static bool replacing;
        private static int generation;

        internal static void Close()
        {
            if (current != null) CustomUIManager.Instance?.GetWindow(Id)?.Close();
            current = null;
            list = null;
            generation++;
        }

        internal static void Reset(string unused) => Close();
        internal static void Show(GameItem item) => Draw(item, true);
        internal static void Refresh(GameItem item)
        {
            if (ReferenceEquals(item, current)) Draw(item, false);
        }

        private static void Draw(GameItem chip, bool toggle)
        {
            var manager = CustomUIManager.Instance;
            if (manager == null || !ProgrammableEditChip.Usable(chip)) return;
            var old = manager.GetWindow(Id);
            bool alive = old?.IsAlive == true;
            bool same = alive && ReferenceEquals(chip, current);
            if (toggle && same) { Close(); return; }
            var pos = NativeBuilderWindowFocus.ScreenPosition(old);
            Vector2? offset = same && list != null ? list.anchoredPosition : (Vector2?)null;
            CustomUIBuilder ui;
            replacing = alive;
            try { ui = manager.CreateWindow(Id, chip.GetDisplayName(), "paper"); }
            finally { replacing = false; }
            current = chip;
            int token = ++generation;
            ui.SetSize(640f, 375f).SetDraggable(true).SetCloseOnEscape(false).OnClose(() =>
            {
                if (token != generation || replacing) return;
                list = null;
                current = null;
                generation++;
                EmporiumAudioPlayer.Instance?.PlayUnMatched();
            });
            var ids = ProgrammableEditChip.Memory(chip);
            var active = ProgrammableEditChip.Active(chip);
            bool busy = ProgrammableEditChip.Busy(chip);
            ui.AddLabel("<b>" + ExpansionMod.L("program_chip_memory", ids.Count) + "</b>");
            ui.BeginScrollFlexible(190f);
            list = ui.CurrentContainer;
            if (ids.Count == 0) ui.AddLabel(ExpansionMod.L("program_chip_empty"));
            foreach (string id in ids)
            {
                var product = ProgrammableEditChip.Recipe(id);
                bool selected = active != null && active.Id == id;
                string name = ExpansionMod.L(product?.Label ?? "program_chip_missing");
                ui.BeginRow(6f, TextAnchor.MiddleLeft);
                ui.AddLabel(selected ? "<b>" + name + "</b>" : name);
                ui.AddFlexibleSpace();
                if (selected) ui.AddLabel("<b>" + LocHelper.GetLocalizedUIOrDefault("ui_programmable_chip_active", "Active") + "</b>");
                else
                {
                    ui.AddButton(LocHelper.GetLocalizedMechanic("handler_btn_activate"),
                        () => Run(() => ProgrammableEditChip.Activate(chip, id), "module_insert"));
                    ui.Last?.SetInteractable(!busy && product != null);
                }
                ui.AddButton(LocHelper.GetLocalizedUIOrDefault("ui_programmable_chip_btn_delete", "Delete"),
                    () => Run(() => ProgrammableEditChip.Delete(chip, id), "module_remove"));
                ui.Last?.SetInteractable(!selected || !busy);
                ui.End();
            }
            ui.End();
            ui.BeginRow(6f, TextAnchor.MiddleLeft);
            ui.AddButton(ExpansionMod.L("program_chip_all"), () => Run(() => ProgrammableEditChip.ScanAll(chip) > 0, "scanner_activate"));
            ui.End();
            ui.Center().Show();
            NativeBuilderWindowFocus.RestorePosition(ui.Handle, pos);
            NativeBuilderWindowFocus.Attach(ui.Handle);
            // Finish this window's native layout before restoring the scroll position.
            if (offset.HasValue && list != null)
            {
                var reopened = manager.GetWindow(Id);
                if (reopened != null && reopened.IsAlive) LayoutRebuilder.ForceRebuildLayoutImmediate(reopened.Rect);
                list.anchoredPosition = offset.Value;
                var scroll = list.GetComponentInParent<ScrollRect>();
                if (scroll != null) scroll.velocity = Vector2.zero;
            }
            if (toggle) EmporiumAudioPlayer.Instance?.PlayMatched();

            void Run(Func<bool> operation, string sound)
            {
                if (token != generation || !ReferenceEquals(current, chip)) return;
                if (!ProgrammableEditChip.Usable(chip)) { Close(); return; }
                if (operation()) AudioManager.Instance?.Play3(sound);
                else AudioManager.Instance?.Play("interface_click");
                Refresh(chip);
            }
        }

    }
}
