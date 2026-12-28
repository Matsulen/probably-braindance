using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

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
        [ThreadStatic] private static bool readingWall;

        internal static void WarnObservation(Exception error) =>
            log?.Warning("Showcase observation unavailable: " + error.GetType().Name);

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

        internal static List<GameItem>? WithBillboards(GameInventory showcase) =>
            Project(showcase, null);

        // A replacement may already have taken (and filtered) a snapshot. Append
        // advertised items to a private copy without reading the shelf a second time.
        internal static List<GameItem>? Project(GameInventory showcase, List<GameItem>? snapshot,
            Predicate<GameItem>? include = null)
        {
            // A provider may trigger a forecast while enumerating its wall items.
            // The nested read can still use physical stock, without calling the
            // same provider recursively. Release the guard even on iterator errors.
            if (readingWall) return snapshot ?? showcase.childItems;
            readingWall = true;
            try
            {
                var query = Resolve();
                if (query == null) return null;
                // The getter may return a provider's shared list. Copy only
                // when we actually need to append a visible wall item.
                var shelf = snapshot ?? showcase.childItems;
                if (snapshot == null)
                    ShowcaseCacheGuard.RefreshIfStale(provider!.Assembly, showcase, shelf, log);
                List<GameItem>? projected = null;
                HashSet<GameItem>? seen = null;
                foreach (var item in query())
                {
                    if (item == null || (include != null && !include(item))) continue;
                    seen ??= new HashSet<GameItem>(shelf, ItemIdentity.Instance);
                    if (seen.Add(item)) (projected ??= new List<GameItem>(shelf)).Add(item);
                }
                return projected ?? shelf;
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
                return snapshot ?? showcase.childItems;
            }
            finally { readingWall = false; }
        }

        // Ranking and buyer selection must value each physical item once.
        // Keep the provider's order and filters, then price a private snapshot.
        internal static List<GameItem> Items(GameInventory showcase, List<GameItem>? submitted = null)
        {
            var live = WithBillboards(showcase) ?? showcase.childItems;
            var remaining = new HashSet<GameItem>(live, ItemIdentity.Instance);
            return (submitted ?? live).FindAll(remaining.Remove);
        }

        internal sealed class ItemIdentity : IEqualityComparer<GameItem>
        {
            internal static readonly ItemIdentity Instance = new ItemIdentity();
            public bool Equals(GameItem left, GameItem right) => ReferenceEquals(left, right);
            public int GetHashCode(GameItem item) => RuntimeHelpers.GetHashCode(item);
        }
    }
}
