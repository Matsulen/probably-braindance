using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BraindanceExpansion
{
    // The native panel search can reach the editor or copier output before the disc input.
    // Let vanilla and other routing patches finish their search before narrowing that choice.
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.TryFindOneValidInventorySlot), new[] { typeof(GameItem) })]
    internal static class EditorBodyDrop
    {
        private sealed class Slots
        {
            internal readonly GameInventory Input;
            internal readonly GameGridInventory Output;
            internal Slots(GameInventory input, GameGridInventory output) { Input = input; Output = output; }

            internal SlotMarker? PreferInput(GameItem item, SlotMarker fallback) =>
                Choose(() => Input.TryFindOneValidInventorySlot(item), () => fallback);
        }

        private static readonly ConditionalWeakTable<GameItem, Slots> MachineSlots = new ConditionalWeakTable<GameItem, Slots>();

        internal static void Bind(GameItem machine, GameInventory input, GameGridInventory output) =>
            MachineSlots.Add(machine, new Slots(input, output));

        internal static SlotMarker? Choose(Func<SlotMarker?> input, Func<SlotMarker?> output)
        {
            var candidate = input();
            return candidate != null && candidate.numTransfer > 0 ? candidate : output();
        }

        // Only the actual original body marks entry. A prefix can still be skipped or
        // followed by a veto from another mod. Null means our prefix never ran.
        [ThreadStatic] private static bool entered;

        private static void Prefix(out bool? __state)
        {
            __state = entered;
            entered = false;
        }

        private static void MarkEntered() => entered = true;

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            yield return new CodeInstruction(OpCodes.Call, ((Action)MarkEntered).Method);
            foreach (var instruction in instructions) yield return instruction;
        }

        private static void Finalizer(bool? __state)
        {
            if (__state.HasValue) entered = __state.Value;
        }

        private static void Postfix(GameItem __instance, GameItem __0, bool? __state, ref SlotMarker? __result)
        {
            if (!__state.HasValue || !entered || __result == null || __result.numTransfer <= 0 || __result.targetItem != null ||
                (__instance.identifier != ExpansionMod.OvernightEditorId && __instance.identifier != ExpansionMod.MachineId && __instance.identifier != ShellPrinter.Id) ||
                __0 == null ||
                (__0.identifier != ExpansionMod.MasterId && __0.identifier != ExpansionMod.CarrierId) ||
                !MachineSlots.TryGetValue(__instance, out var slots) ||
                !ReferenceEquals(__result.inventory, slots.Output) || !GeneralHelper.IsItemOwned(__0) ||
                (__instance.identifier == ExpansionMod.MachineId && slots.Input.childItems.Count != 0)) return;
            var preferred = slots.PreferInput(__0, __result);
            if (preferred != null && ReferenceEquals(preferred.inventory, slots.Input)) __result = preferred;
        }
    }
}
