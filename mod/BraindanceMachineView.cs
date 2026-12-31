using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal enum MachineUiPhase { Idle, Ready, Running, Paused, Complete, Blocked }

    // A read-only view shared by the machine window and the regular item tooltip.
    internal readonly struct MachineReadout
    {
        internal readonly MachineUiPhase Phase;
        internal readonly string Label;
        internal readonly string HoverLabel;
        internal readonly int Current;
        internal readonly int Target;

        private readonly bool showLabelInPanel;

        internal MachineReadout(MachineUiPhase phase, string label, int current = 0, int target = 0,
            string? hoverLabel = null, bool showLabelInPanel = false)
        {
            Phase = phase;
            Label = label;
            HoverLabel = hoverLabel ?? label;
            this.showLabelInPanel = showLabelInPanel;
            Current = Math.Max(0, Math.Min(current, target));
            Target = Math.Max(0, target);
        }

        // Native DNA editor only lights up for an active, powered task.
        internal bool UseWorkingSprite => Phase == MachineUiPhase.Running && Target > Current;
        internal bool HasWorkload => Target > 0;
        internal string WorkloadText => HasWorkload ? ExpansionMod.L("bd_machine_workload", Current, Target) :
            showLabelInPanel ? Label : "";

        internal float Ratio => Phase == MachineUiPhase.Complete ? 1f : Target > 0 ? (float)Current / Target : 0f;
    }

    internal static class BraindanceMachineView
    {
        // GetTooltipBasic creates a fresh builder per tooltip. Match both the bound item
        // and that builder, then consume the snapshot once. A nested tooltip may evict
        // the snapshot, in which case the late hook simply reads the live state.
        private sealed class TooltipSource
        {
            private readonly Func<MachineReadout> read;
            private RichTextBuilder? pending;
            private MachineReadout snapshot;

            internal TooltipSource(Func<MachineReadout> read) => this.read = read;

            internal MachineReadout Begin(RichTextBuilder text)
            {
                snapshot = read();
                pending = text;
                return snapshot;
            }

            internal MachineReadout Finish(RichTextBuilder text)
            {
                if (!ReferenceEquals(pending, text)) return read();
                pending = null;
                var result = snapshot;
                snapshot = default;
                return result;
            }
        }

        private static readonly ConditionalWeakTable<GameItem, TooltipSource> Readouts =
            new ConditionalWeakTable<GameItem, TooltipSource>();

        internal static void Enable()
        {
            ModHook.OnCreateTooltipLate += AddTooltip;
            ModHook.OnNewGameStarted += ResetEditor;
            ModHook.OnGameLoadedInit += EditorPanel.Close;
            ModHook.OnGoingSleepEarly += EditorPanel.Close;
            ModHook.OnLeavingStoreEarly += EditorPanel.Close;
        }

        internal static void Disable()
        {
            ModHook.OnCreateTooltipLate -= AddTooltip;
            ModHook.OnNewGameStarted -= ResetEditor;
            ModHook.OnGameLoadedInit -= EditorPanel.Close;
            ModHook.OnGoingSleepEarly -= EditorPanel.Close;
            ModHook.OnLeavingStoreEarly -= EditorPanel.Close;
            EditorPanel.Close();
        }

        private static void ResetEditor(string _) => EditorPanel.Close();
        internal static void Bind(GameItem item, Func<MachineReadout> read) => Readouts.Add(item, new TooltipSource(read));

        // The native module bay recalculates preliminary performance on insertion/removal. Our existing
        // scheduler also incorporates quality; reflect that exact calculation in the native speed row.
        // Never write from a tooltip, consume electricity, allocate item IDs, or change workload here.
        internal static void SyncEffectiveSpeed(GameItem item, int speed)
        {
            // The progress step/tooltip reads modifiedState. A skipped validation would only update state.
            if (item.ReadTagInt(MachineProgressHelper.CURRENT_PROCESSING_SPEED_TAG) == speed) return;
            item.ModifyTag(MachineProgressHelper.CURRENT_PROCESSING_SPEED_TAG,
                tag => { tag.SetEnabled(true); tag.SetInt(speed); }, skipValidate: false);
        }

        internal static void SyncSprite(GameItem machine, ref string? displayed, string sprite)
        {
            if (displayed == sprite) return;
            // The new states have identical footprints. Never regenerate a loaded shape.
            machine.SetSpriteQuick(ExpansionMod.Id, sprite);
            displayed = sprite;
        }

        internal static void BindInputs(PixelWindow window, Action refresh, params GameSlotInventory[] slots)
        {
            // The initial callbacks run before currentItem and the parent link change.
            // The end callbacks also cover direct body drops with a closed window.
            foreach (var slot in slots)
            {
                slot.onSlotAddItemEndFunc += (_, __, ___) => refresh();
                slot.onSlotRemoveItemEndFunc += (_, __, ___) => refresh();
            }
            window.openCallback += refresh;
            window.AddInventoryStateChangeAction(refresh);
        }

        internal static MachineryText CreateWorkloadLabel() =>
            new MachineryText("0/0").SetAlignment(TMPro.HorizontalAlignmentOptions.Center).SetMinHeight(10);

        internal static void UpdateWorkload(MachineryStack layout, MachineryText label, MachineReadout state)
        {
            var text = state.WorkloadText;
            if (label.GetText() == text) return;
            label.SetText(text);
            layout.Validate();
        }

        // Native MachineryHelper renders power, then operation speed. Append the
        // native DNA editor's green progress bar and figures to that machinery block.
        [HarmonyPatch(typeof(MachineryHelper), nameof(MachineryHelper.CreateMachineryTooltip))]
        private static class ProgressBelowSpeed
        {
            private static void Postfix(RichTextBuilder __0, GameItem __1)
            {
                if (!Readouts.TryGetValue(__1, out var source)) return;
                var state = source.Begin(__0);
                if (!state.HasWorkload) return;
                const RenderHandler.ColorPalette green = (RenderHandler.ColorPalette)8035658;
                const RenderHandler.ColorPalette greenDark = (RenderHandler.ColorPalette)4212545;
                __0.AddProgressBar(state.Ratio, 10, green, greenDark, null, " ", true, false);
                __0.AddLine(state.WorkloadText, true, green);
            }
        }

        private static void AddTooltip(RichTextBuilder text, GameItem item)
        {
            if (!Readouts.TryGetValue(item, out var source)) return;
            var state = source.Finish(text);
            // Keep the existing status and module coefficient rows.
            const RenderHandler.ColorPalette neutral = (RenderHandler.ColorPalette)4367018;
            const RenderHandler.ColorPalette green = (RenderHandler.ColorPalette)8035658;
            const RenderHandler.ColorPalette alert = (RenderHandler.ColorPalette)12615037;
            var color = state.Phase == MachineUiPhase.Running || state.Phase == MachineUiPhase.Complete ? green :
                state.Phase == MachineUiPhase.Paused || state.Phase == MachineUiPhase.Blocked ? alert : neutral;
            text.AddEmptyLine(4);
            text.AddLine(ExpansionMod.L("bd_machine_hover_state", state.HoverLabel), true, color);
            // Native MachineryHelper already writes signed effects (and omits zero rows).
            // Add the weighting only for effects that are present; don't repeat signed bonuses.
            var coefficients = string.Join(ExpansionMod.L("bd_machine_coefficient_separator"), Coefficients(item));
            if (coefficients.Length > 0)
                text.AddLine(ExpansionMod.L("bd_machine_coefficient", coefficients), true, neutral);
        }

        private static System.Collections.Generic.IEnumerable<string> Coefficients(GameItem item)
        {
            if (item.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_PERFORMANCE_BONUS_INT) != 0)
                yield return Weighted("mech_module_stat_performance", (item.identifier == ShellPrinter.Id ? ShellPrinter.PerformanceWeight : Balance.PerformanceWeight) / 100m);
            if (item.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_QUALITY_BONUS_INT) != 0)
                yield return Weighted("mech_module_stat_quality", (item.identifier == ShellPrinter.Id ? ShellPrinter.QualityWeight : Balance.QualityWeight) / 100m);
            if (item.ReadTagInt(ModuleHelper.TOTAL_PERCENTAGE_POWER_BONUS_INT) != 0)
                yield return Weighted("mech_module_stat_efficiency", 1m);
        }

        private static string Weighted(string key, decimal coefficient) =>
            ExpansionMod.L("bd_machine_coefficient_entry", LocHelper.GetLocalizedMechanic(key),
                coefficient.ToString("0.##", CultureInfo.CurrentCulture));
    }
}
