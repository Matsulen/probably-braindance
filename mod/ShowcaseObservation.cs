using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace BraindanceExpansion
{
    internal static partial class BraindanceBuyers
    {
        // A provider can load after the shop or explicitly run before the mod
        // loader's patch ID. Reserve a separate, read-only prefix at shop entry,
        // while we can still see the original request. Do not rewrite another
        // provider's arguments, result or relative order.
        private static class ShowcaseObservation
        {
            private const string Owner = ExpansionMod.Id + ".showcase.observation";
            private static Harmony? observer;
            private sealed class Registration
            {
                internal MethodInfo? Target;
                internal bool Active;
            }

            private static readonly Registration display = new Registration();
            private static readonly Registration price = new Registration();
            internal static bool WatchesDisplay => display.Active;
            internal static bool WatchesPrice => price.Active;

            internal static void Connect()
            {
                if (!enabled) return;
                try
                {
                    Attach(display, AccessTools.Method(typeof(ShowcaseHelper), nameof(ShowcaseHelper.GetDisplayCaseType)),
                        typeof(AddBraindanceToNativeRanking), nameof(AddBraindanceToNativeRanking.StartDisplay),
                        nameof(AddBraindanceToNativeRanking.FinishDisplay), nameof(AddBraindanceToNativeRanking.StopDisplay));
                    Attach(price, AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.GetTypesByValue),
                        new[] { typeof(List<GameItem>), typeof(List<string>) }),
                        typeof(ReplacementRanking), nameof(ReplacementRanking.StartPrice), null, nameof(ReplacementRanking.StopPrice));
                }
                catch (Exception error)
                {
                    Disconnect();
                    ShowcaseDisplay.WarnObservation(error);
                }
            }

            private static bool IsOurs(Patch hook) =>
                hook.owner == Owner && (hook.PatchMethod.DeclaringType == typeof(AddBraindanceToNativeRanking) ||
                    hook.PatchMethod.DeclaringType == typeof(ReplacementRanking));

            // Harmony resolves patch factories by executing them when sorting.
            // Inspect metadata only. Never trigger another mod's factory to
            // decide whether an optional observer is useful.
            private static bool Factory(Patch hook)
            {
                var method = hook.PatchMethod;
                if (!method.IsStatic || !typeof(MethodInfo).IsAssignableFrom(method.ReturnType)) return false;
                var args = method.GetParameters();
                return args.Length == 1 && args[0].ParameterType == typeof(MethodBase);
            }

            private static void Attach(Registration slot, MethodInfo method, Type fallback,
                string start, string? finish, string stop)
            {
                bool MainPrefix(MethodInfo patch) => patch.DeclaringType == fallback && patch.Name == "Prefix";

                // Check once per shop entry. A mod reload can remove any part
                // of the registration without notifying the other owners.
                var info = Harmony.GetPatchInfo(method);
                if (slot.Active)
                    slot.Active = info != null && info.Prefixes.Count(IsOurs) == 1 &&
                        info.Finalizers.Count(IsOurs) == 1 && info.Postfixes.Count(IsOurs) == (finish == null ? 0 : 1);

                if (info != null && (info.Prefixes.Any(Factory) || info.Postfixes.Any(Factory) ||
                    info.Transpilers.Any(Factory) || info.Finalizers.Any(Factory))) return;

                if (slot.Target != null)
                {
                    if (slot.Active && info != null)
                    {
                        var live = PatchProcessor.GetSortedPatchMethods(method, info.Prefixes.ToArray());
                        if (live[0].DeclaringType == fallback && live[0].Name == start && live.Any(MainPrefix)) return;
                    }
                    Detach(slot);
                    if (slot.Target != null) return;
                    info = Harmony.GetPatchInfo(method);
                }
                if (info == null || info.Prefixes.Count == 0 || info.Owners.Contains(Owner)) return;
                var entries = info.Prefixes.ToArray();
                // Respect an explicit constraint on the observer itself and avoid
                // a second installation or an ordering cycle.
                if (entries.Any(p => p.before.Contains(Owner))) return;
                var sorted = PatchProcessor.GetSortedPatchMethods(method, entries);
                if (!sorted.Any(MainPrefix)) return;
                // Gate every existing prefix together. Blocking only the earlier
                // peer lets a tied prefix overtake it in Harmony's sorter.
                var prefix = new HarmonyMethod(fallback, start)
                    { priority = int.MaxValue, before = entries.Select(p => p.owner).Distinct().ToArray() };
                var postfix = finish == null ? null : new HarmonyMethod(fallback, finish)
                    { priority = Priority.First };
                var finalizer = new HarmonyMethod(fallback, stop);
                observer ??= new Harmony(Owner);
                slot.Target = method;
                observer.Patch(method, prefix, postfix, finalizer: finalizer);
                var updated = PatchProcessor.GetSortedPatchMethods(method, Harmony.GetPatchInfo(method).Prefixes.ToArray());
                if (updated.Count != sorted.Count + 1 || updated[0] != prefix.method || !updated.Skip(1).SequenceEqual(sorted))
                    throw new InvalidOperationException("Unexpected provider order");
                slot.Active = true;
            }

            internal static void Disconnect()
            {
                Detach(price);
                Detach(display);
                if (display.Target == null && price.Target == null) observer = null;
            }

            private static void Detach(Registration slot)
            {
                // If the loader fails to rebuild a wrapper, the hooks left in
                // that wrapper must be inert. Keep the target for a later retry.
                slot.Active = false;
                var target = slot.Target;
                if (target == null || observer == null) return;
                try
                {
                    var info = Harmony.GetPatchInfo(target);
                    if (info != null)
                    {
                        // Another assembly can reuse an owner string. Remove
                        // only our own methods, keeping the state producer last.
                        foreach (var patch in info.Finalizers.Concat(info.Postfixes).Concat(info.Prefixes).Where(IsOurs))
                            observer.Unpatch(target, patch.PatchMethod);
                    }
                    slot.Target = null;
                }
                catch (Exception error) { ShowcaseDisplay.WarnObservation(error); }
            }
        }
    }
}
