using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using PriceRows = System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>>;

namespace BraindanceExpansion
{
    internal static partial class BraindanceBuyers
    {
        // A replacement can skip the entire original forecast. Participate in its
        // real pricing call, before it applies limits, tie rules and bonus guests.
        private sealed class ShowcaseQuery
        {
            [ThreadStatic] private static ShowcaseQuery? current;
            private readonly ShowcaseQuery? parent;
            private bool active = true, original, busy;
            private bool pricing, direct;
            private List<GameItem>? adapter;
            private List<PriceRows>? adapterResults;

            private ShowcaseQuery(ShowcaseQuery? previous) => parent = previous;
            internal static ShowcaseQuery Begin() => current = new ShowcaseQuery(current);
            internal static void EnterOriginal()
            {
                if (current != null) current.original = true;
            }

            internal void EndProjection() => active = false;
            internal void Leave()
            {
                if (ReferenceEquals(current, this)) current = parent;
            }

            internal static ShowcaseQuery? Active =>
                current != null && current.active && !current.busy ? current : null;

            internal void ReadShelf(GameGridInventory shelf, ref List<GameItem> items)
            {
                if (original || items == null || !ReferenceEquals(shelf, EmporiumEntry.Instance?.showcaseElement)) return;
                busy = true;
                try
                {
                    // An empty shelf can make the caller skip pricing. Supply only
                    // our active wall media, never redirect someone else's stock.
                    items = ShowcaseDisplay.Project(shelf, items, IsMedia) ?? items;
                }
                finally { busy = false; }
            }

            // Only the native call site can be identified by its stock argument.
            // A replacement needs to request the full catalog. For the native
            // ranking, filters may have dropped groups before we reach pricing.
            private static bool MajorCategories(List<string> requested, bool nativeStock = false)
            {
                var major = TypeHelper.MAJOR_TYPES_LIST;
                if (requested == null || major == null || major.Count == 0) return false;
                if (ReferenceEquals(requested, major)) return true;
                if (!nativeStock && requested.Count < major.Count) return false;

                var groups = new HashSet<string>(requested, StringComparer.Ordinal);
                if (nativeStock)
                {
                    // Never turn a single-category side call into a ranking.
                    string? first = null;
                    foreach (string group in major)
                    {
                        if (group == null || group == first || !groups.Contains(group)) continue;
                        if (first != null) return true;
                        first = group;
                    }
                }
                return requested.Count >= major.Count && groups.IsSupersetOf(major);
            }

            internal bool BeginPrice(PlayerStore store, List<GameItem> submitted, List<string> requested)
            {
                bool previous = pricing;
                bool nativeStock = original && direct && adapter != null && ReferenceEquals(adapter, submitted);
                pricing = ReferenceEquals(store, PlayerStore.Instance) && MajorCategories(requested, nativeStock);
                if (pricing) NoteDelegation(submitted);
                return previous;
            }

            private void NoteDelegation(List<GameItem> submitted)
            {
                // An adapter can request unrelated prices before its own ranking.
                if (adapter == null || submitted == null) return;
                if (ReferenceEquals(adapter, submitted) ||
                    (submitted.Count != 0 && new HashSet<GameItem>(adapter, ShowcaseDisplay.ItemIdentity.Instance).IsSupersetOf(submitted)))
                    adapter = null;
            }

            internal void EndPrice(bool? previous, PlayerStore store, List<GameItem> submitted, List<string> requested,
                PriceRows? result)
            {
                if (previous.HasValue)
                    pricing = previous.Value;
                if (direct)
                    // At a direct call site even the inventory and categories
                    // can have been replaced before a cancelling prefix returns.
                    adapter = null;
                else if (!previous.HasValue && adapter != null && ReferenceEquals(store, PlayerStore.Instance) && MajorCategories(requested))
                    // A veto can skip even our prefix. The finalizer still sees
                    // the actual call, so leave the provider's result intact.
                    NoteDelegation(submitted);

                // A static adapter can delegate an empty or single-category
                // request, even to a cancelling prefix. Capture the result of
                // every such call after the provider's postfixes, not just
                // whichever price table happened to be returned last.
                if (adapter != null && result != null && ReferenceEquals(store, PlayerStore.Instance))
                    (adapterResults ??= new List<PriceRows>()).Add(result);
            }

            // Executed inside the native price method. If another prefix cancels
            // that method, its result is authoritative, even if it is empty.
            internal static PriceRows Priced(PriceRows rows, List<GameItem> stock)
            {
                var scope = Active;
                if (scope == null || !scope.pricing) return rows;
                return scope.Rank(rows, stock);
            }

            // Static price adapters need not call the native method at all.
            internal static void StartAdapter(List<GameItem> submitted, bool native)
            {
                if (current == null) return;
                current.direct = native;
                current.adapter = submitted;
                current.adapterResults = null;
            }

            internal static PriceRows FinishAdapter(PriceRows rows, List<GameItem> submitted)
            {
                var scope = Active;
                if (scope == null || !ReferenceEquals(scope.adapter, submitted)) return rows;
                scope.adapter = null;
                if (rows == null) return rows!;
                // A filtered result may have been copied. Preserve it, including
                // an empty result, but ignore side queries when the adapter
                // supplies its own different table.
                if (scope.adapterResults != null)
                    foreach (var returned in scope.adapterResults)
                        if (SamePrices(rows, returned)) return rows;
                return scope.Rank(rows, submitted);
            }

            private static bool SamePrices(PriceRows left, PriceRows right)
            {
                if (ReferenceEquals(left, right)) return true;
                if (left.Count != right.Count) return false;
                for (int i = 0; i < left.Count; ++i)
                    if (left[i].Value != right[i].Value || left[i].Key != right[i].Key) return false;
                return true;
            }

            private PriceRows Rank(PriceRows rows, List<GameItem> stock)
            {
                if (!enabled || rows == null || stock == null || !stock.Exists(IsMedia)) return rows!;
                busy = true;
                try
                {
                    var shelf = EmporiumEntry.Instance?.showcaseElement;
                    if (shelf == null) return rows;
                    int score = DisplayTotal(ShowcaseDisplay.Items(shelf, stock), item => item.GetNegociatedValue());
                    return ShowcaseRanking.MergeCategoryScore(rows, NativeCategory.Type, score);
                }
                finally { busy = false; }
            }
        }

        [HarmonyPatch(typeof(GameGridInventory), "get_childItems")]
        private static class ReplacementShelf
        {
            // Append wall media after providers have supplied the physical shelf.
            [HarmonyPriority(int.MinValue)]
            private static void Postfix(GameGridInventory __instance, ref List<GameItem> __result)
            {
                ShowcaseQuery.Active?.ReadShelf(__instance, ref __result);
            }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetTypesByValue),
            new[] { typeof(List<GameItem>), typeof(List<string>) })]
        private static class ReplacementRanking
        {
            internal struct PriceState
            {
                internal bool? Previous;
                internal bool Finished;
            }

            internal static void StartPrice(PlayerStore __instance, List<GameItem> __0, List<string> __1, ref PriceState __state)
            {
                if (ShowcaseObservation.WatchesPrice)
                    __state.Previous ??= ShowcaseQuery.Active?.BeginPrice(__instance, __0, __1);
            }

            internal static void StopPrice(ref PriceState __state, PlayerStore __instance, List<GameItem> __0,
                List<string> __1, PriceRows? __result)
            {
                if (ShowcaseObservation.WatchesPrice) Finalizer(ref __state, __instance, __0, __1, __result);
            }

            // Before shop entry the observer may be absent. Use the original
            // arguments to recognize a request, but keep the provider's edits.
            [HarmonyPriority(int.MaxValue)]
            private static void Prefix(PlayerStore __instance, List<GameItem> __0, List<string> __1,
                object[] __args, ref PriceState __state)
            {
                // Harmony copies __args back after this prefix, even if we only read them.
                var submitted = __args[0] as List<GameItem> ?? __0;
                var requested = __args[1] as List<string> ?? __1;
                __args[0] = __0;
                __args[1] = __1;
                __state.Previous ??= ShowcaseQuery.Active?.BeginPrice(__instance, submitted, requested);
            }

            private static void Finalizer(ref PriceState __state, PlayerStore __instance, List<GameItem> __0,
                List<string> __1, PriceRows? __result)
            {
                if (__state.Finished) return;
                __state.Finished = true;
                ShowcaseQuery.Active?.EndPrice(__state.Previous, __instance, __0, __1, __result);
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var score = AccessTools.Method(typeof(ShowcaseQuery), nameof(ShowcaseQuery.Priced));
                foreach (var instruction in instructions)
                {
                    if (instruction.opcode == OpCodes.Ret)
                    {
                        yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(instruction);
                        yield return new CodeInstruction(OpCodes.Call, score);
                    }
                    yield return instruction;
                }
            }
        }
    }
}
