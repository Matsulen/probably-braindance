using System;
using System.Collections.Generic;
using System.Reflection;

namespace BraindanceExpansion
{
    // Optional compatibility with PawnshopBillboards 1.0.65's cached showcase.
    // Never alter its light/visibility rules or the native ranking. Repair only a
    // proven difference between cached physical members and the current inventory.
    internal static class ShowcaseCacheGuard
    {
        private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static bool resolved, failed, reported;
        private static FieldInfo? active, cachedInventory, nativeMembers, candidates;
        private static Action? invalidate;
        private static ModLog? log;

        internal static void Enable(ModLog? logger)
        {
            Reset();
            log = logger;
        }

        internal static void Reset()
        {
            resolved = failed = reported = false;
            active = cachedInventory = nativeMembers = candidates = null;
            invalidate = null;
            log = null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "PawnshopBillboards.Mod") continue;
                var advertising = assembly.GetType("PawnshopBillboards.HangingAdvertising", false);
                var core = assembly.GetType("PawnshopBillboards.Core", false);
                if (advertising == null || core == null) return;
                active = core.GetField("Enabled", StaticFields);
                cachedInventory = advertising.GetField("cachedInventory", StaticFields);
                nativeMembers = advertising.GetField("nativeMembers", StaticFields);
                candidates = advertising.GetField("candidates", StaticFields);
                var method = advertising.GetMethod("Invalidate", StaticFields, null, Type.EmptyTypes, null);
                if (active?.FieldType != typeof(bool) || cachedInventory?.FieldType != typeof(GameInventory) ||
                    nativeMembers?.FieldType != typeof(HashSet<GameItem>) || candidates?.FieldType != typeof(List<GameItem>) ||
                    method == null || method.ReturnType != typeof(void)) return;
                invalidate = (Action)Delegate.CreateDelegate(typeof(Action), method);
                return;
            }
        }

        internal static bool RefreshIfStale(GameInventory? inventory)
        {
            if (inventory == null || failed) return false;
            try
            {
                Resolve();
                if (invalidate == null || !(bool)active!.GetValue(null)! ||
                    !ReferenceEquals(cachedInventory!.GetValue(null), inventory) ||
                    candidates!.GetValue(null) == null ||
                    !(nativeMembers!.GetValue(null) is HashSet<GameItem> members)) return false;
                // childItems may be a fresh list; identity comparison is not meaningful.
                var live = inventory.childItems;
                if (members.Count == live.Count && members.SetEquals(live)) return false;
                invalidate();
                if (!reported)
                {
                    reported = true;
                    log?.Log("Repaired an outdated PawnshopBillboards physical showcase snapshot.");
                }
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                log?.Warning("Optional showcase cache guard disabled: " + e.Message);
                return false;
            }
        }
    }
}
