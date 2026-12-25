using System;
using System.Collections.Generic;
using System.Reflection;

namespace BraindanceExpansion
{
    // Legacy courtesy for vanilla categories. The billboard mod also caches the
    // stock used by GetTypeTotalValue when selecting e.g. the food buyer. Retain
    // its old, narrow invalidation on physical membership drift. BD ranking must
    // work even if this optional implementation detail is absent or fails.
    internal static class ShowcaseCacheGuard
    {
        private const BindingFlags Fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Assembly? bound;
        private static FieldInfo? cachedInventory, nativeMembers, candidates;
        private static Action? invalidate;
        private static bool reported;

        internal static void Reset()
        {
            bound = null;
            cachedInventory = nativeMembers = candidates = null;
            invalidate = null;
            reported = false;
        }

        private static void Bind(Assembly assembly)
        {
            Reset();
            bound = assembly;
            var advertising = assembly.GetType("PawnshopBillboards.HangingAdvertising", false);
            if (advertising == null) return;
            cachedInventory = advertising.GetField("cachedInventory", Fields);
            nativeMembers = advertising.GetField("nativeMembers", Fields);
            candidates = advertising.GetField("candidates", Fields);
            var method = advertising.GetMethod("Invalidate", Fields, null, Type.EmptyTypes, null);
            if (cachedInventory?.FieldType != typeof(GameInventory) ||
                nativeMembers?.FieldType != typeof(HashSet<GameItem>) || candidates?.FieldType != typeof(List<GameItem>) ||
                method == null || method.ReturnType != typeof(void)) return;
            invalidate = (Action)Delegate.CreateDelegate(typeof(Action), method);
        }

        internal static void RefreshIfStale(Assembly assembly, GameInventory inventory, List<GameItem> live, ModLog? log)
        {
            try
            {
                if (bound != assembly) Bind(assembly);
                if (invalidate == null || !ReferenceEquals(cachedInventory!.GetValue(null), inventory) ||
                    candidates!.GetValue(null) == null ||
                    !(nativeMembers!.GetValue(null) is HashSet<GameItem> members)) return;
                if (members.Count == live.Count && members.SetEquals(live)) return;
                invalidate();
                if (reported) return;
                reported = true;
                log?.Log("Repaired an outdated PawnshopBillboards physical showcase snapshot.");
            }
            catch (Exception e)
            {
                invalidate = null;
                log?.Warning("Optional showcase cache guard disabled: " + e.Message);
            }
        }
    }
}
