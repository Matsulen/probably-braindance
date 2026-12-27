using System;
using System.Collections.Generic;
using System.Reflection;

namespace BraindanceExpansion
{
    // Only the public query knows which wall items are currently advertising.
    // Never reuse a display list between queries or depend on private cache state.
    internal static class ShowcaseDisplay
    {
        private const string BillboardId = "PawnshopBillboards";
        private static LoadedMod? provider;
        private static Func<IEnumerable<GameItem>>? displayedItems;
        private static ModLog? log;
        private static bool warned;

        internal static bool IsBillboardAdapter(MethodInfo method) => method.DeclaringType?.Namespace == BillboardId;

        internal static void Reset(ModLog? logger = null)
        {
            ShowcaseCacheGuard.Reset();
            provider = null;
            displayedItems = null;
            log = logger;
            warned = false;
        }

        private static Func<IEnumerable<GameItem>>? Resolve()
        {
            if (provider != null && provider.IsEnabled) return displayedItems;

            // A lookup before the loader has registered the other mod is not final.
            // The enabled setting can differ from the running instance until restart.
            var loaded = ModLoader.Mods.Find(m => m.Manifest.ID == BillboardId && m.IsEnabled);
            if (loaded?.Assembly == null) return null;
            var api = loaded.Assembly.GetType("PawnshopBillboards.HangingQueries", false);
            if (api == null) return null;
            var method = api.GetMethod("DisplayedItems", BindingFlags.Public | BindingFlags.Static,
                null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(IEnumerable<GameItem>)) return null;
            displayedItems = (Func<IEnumerable<GameItem>>)Delegate.CreateDelegate(typeof(Func<IEnumerable<GameItem>>), method);
            provider = loaded;
            return displayedItems;
        }

        internal static List<GameItem>? WithBillboards(GameInventory showcase)
        {
            try
            {
                var query = Resolve();
                if (query == null) return null;
                // childItems is a copy. Keep native order for ties. A transfer may
                // briefly expose the same object in both lists, never score it twice.
                var items = showcase.childItems;
                ShowcaseCacheGuard.RefreshIfStale(provider!.Assembly, showcase, items, log);
                HashSet<GameItem>? seen = null;
                foreach (var item in query())
                {
                    if (item == null) continue;
                    seen ??= new HashSet<GameItem>(items);
                    if (seen.Add(item)) items.Add(item);
                }
                return items;
            }
            catch (Exception error)
            {
                if (!warned)
                {
                    warned = true;
                    log?.Warning("Wall displays unavailable; using physical showcase: " + error.Message);
                }
                // A transient provider fault must not suppress physical merchandise
                // or prevent a retry on the next independent request.
                return showcase.childItems;
            }
        }

        internal static List<GameItem> Items(GameInventory showcase) =>
            WithBillboards(showcase) ?? showcase.childItems;
    }
}
