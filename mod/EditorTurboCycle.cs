using System;
using HarmonyLib;

namespace BraindanceExpansion
{
    // Advanced and hypertech boosters explicitly dispatch the same callbacks as overnight.
    [HarmonyPatch(typeof(MachineTurboBoosterAdv), nameof(MachineTurboBoosterAdv.BoostMachine))]
    internal static class EditorTurboCycle
    {
        [ThreadStatic] private static GameItem? current;

        internal static bool IsBoosting(GameItem machine) => ReferenceEquals(current, machine);

        private static void Prefix(GameItem __0, out GameItem? __state)
        {
            __state = current;
            current = __0?.identifier == ExpansionMod.OvernightEditorId ? __0 : null;
        }

        private static void Finalizer(GameItem? __state) => current = __state;
    }

    [HarmonyPatch(typeof(ToolDirectory), "CreateTurboBooster")]
    internal static class DisposableEditorTurbo
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(GameItem __result)
        {
            if (__result == null) return;
            var can = __result.canThisTargetItemFunc;
            var use = __result.onThisTargetItemFunc;
            if (can == null || use == null) return;

            // Replace only the factory's own callbacks. Keep other mods' delegates in
            // order, including the game's OR reduction of separate target predicates.
            var checks = can.GetInvocationList();
            var actions = use.GetInvocationList();
            int checkIndex = Array.FindIndex(checks, FromToolDirectory);
            int actionIndex = Array.FindIndex(actions, FromToolDirectory);
            if (checkIndex < 0 || actionIndex < 0) return;
            var nativeCan = (Func<GameItem, GameItem, bool>)checks[checkIndex];
            var nativeUse = (Action<GameItem, GameItem>)actions[actionIndex];
            checks[checkIndex] = (Func<GameItem, GameItem, bool>)((source, target) =>
                nativeCan(source, target) && (target?.identifier != ExpansionMod.OvernightEditorId ||
                    OvernightEditor.CanUseTurbo(target)));

            actions[actionIndex] = (Action<GameItem, GameItem>)((source, target) =>
            {
                if (target == null) return;
                if (target.identifier != ExpansionMod.OvernightEditorId)
                {
                    nativeUse(source, target);
                    return;
                }
                // Target checks and the actual click can observe different slot contents.
                if (!nativeCan(source, target) || !OvernightEditor.TryUseTurbo(target)) return;
                AudioManager.Instance?.Play2("turbo");
                __result.Destroy();
            });
            __result.canThisTargetItemFunc = (Func<GameItem, GameItem, bool>)Delegate.Combine(checks);
            __result.onThisTargetItemFunc = (Action<GameItem, GameItem>)Delegate.Combine(actions);
        }

        private static bool FromToolDirectory(Delegate handler)
        {
            var owner = handler.Method.DeclaringType;
            return owner == typeof(ToolDirectory) || owner?.DeclaringType == typeof(ToolDirectory);
        }
    }
}