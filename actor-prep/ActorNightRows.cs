using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace BraindanceExpansion
{
    // The native settlement panel lays out and prices these two rows normally.
    // They exist in the game's list only for the duration of UI drawing; native overnight
    // services never see them, and the save never stores these temporary row objects.
    internal static class ActorNightRows
    {
        private const string UpperRow = "braindance_expansion.actor_nightly_upper";
        private const string DarkRow = "braindance_expansion.actor_nightly_dark";
        private static ConditionalWeakTable<EndOfDayUIManager, Screen> screens =
            new ConditionalWeakTable<EndOfDayUIManager, Screen>();
        private static Confirmation? confirmation;
        private static bool enabled;

        internal static void Enable()
        {
            enabled = true;
            ModHook.OnGoingSleepEarly += PayOnRealNight;
            ModHook.OnGameLoadedInit += Reset;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGoingSleepEarly -= PayOnRealNight;
            ModHook.OnGameLoadedInit -= Reset;
            Reset();
        }

        private static void Reset()
        {
            confirmation = null;
            screens = new ConditionalWeakTable<EndOfDayUIManager, Screen>();
        }

        private static TemporaryRows<StoreService>? Bind(EndOfDayUIManager window, bool newScreen)
        {
            if (!enabled || !ActorAppointments.Active || PlayerStore.Instance.storeService == null) return null;
            if (newScreen)
            {
                screens.Remove(window);
                confirmation = null;
                var day = StoreStation.GetDayCounter();
                var created = new Screen(PlayerStore.Instance, day);
                var upper = ActorAppointments.NightAvailability(ActorTier.Upper);
                if (upper.Visible) created.Upper = Row(ActorTier.Upper, UpperRow, upper);
                created.UpperBlocked = upper.DisabledWithoutCountdown;
                var dark = ActorAppointments.NightAvailability(ActorTier.Dark);
                if (dark.Visible) created.Dark = Row(ActorTier.Dark, DarkRow, dark);
                created.DarkBlocked = dark.DisabledWithoutCountdown;
                screens.Add(window, created);
            }
            if (!screens.TryGetValue(window, out var screen) ||
                screen.Day != StoreStation.GetDayCounter() || !ReferenceEquals(screen.Store, PlayerStore.Instance)) return null;
            return new TemporaryRows<StoreService>(screen.Store.storeService, row => row.id, screen.Upper, screen.Dark);
        }

        private static StoreService Row(ActorTier tier, string id, ActorNightAvailability availability)
        {
            string title = ExpansionMod.L(tier == ActorTier.Upper ? "actor_night_upper" : "actor_night_dark");
            string statusKey = availability.Status == ActorNightStatus.Pending ? "actor_night_pending" :
                availability.Status == ActorNightStatus.Unavailable ? "actor_night_unavailable" : "";
            return new StoreService
            {
                id = id,
                displayName = statusKey.Length == 0 ? title : ExpansionMod.L(statusKey, title),
                tooltip = "",
                cost = ActorContract.BookingCost(tier),
                unlocked = true,
                introduced = true,
                isUsing = false,
                isMandatory = false,
                totalCooldown = ActorContract.BookingInterval(tier),
                currentCooldown = availability.RemainingDays
            };
        }

        private static bool IsBlockedRow(EndOfDayUIManager window, StoreService row) =>
            screens.TryGetValue(window, out var screen) &&
                ((screen.UpperBlocked && ReferenceEquals(screen.Upper, row)) ||
                 (screen.DarkBlocked && ReferenceEquals(screen.Dark, row)));

        // Native cooling-down rows already dim and cannot toggle. An unfinished order after the
        // real interval is a different status: dim only its real native checkbox without inventing days.
        [HarmonyPatch(typeof(EndOfDayUIManager), "BuildServiceRow")]
        private static class BlockPendingRow
        {
            private static void Prefix(EndOfDayUIManager __instance, StoreService __0,
                EndOfDayTabletFrame ___frame, out int __state) =>
                __state = IsBlockedRow(__instance, __0) && ___frame != null && ___frame.content != null
                    ? ___frame.content.childCount : -1;

            private static void Postfix(StoreService __0, EndOfDayTabletFrame ___frame, int __state)
            {
                if (__state < 0 || ___frame == null || ___frame.content == null) return;
                // Identify the row created by this call, not a fixed position in the services pane.
                for (int i = ___frame.content.childCount - 1; i >= __state; i--)
                {
                    var root = ___frame.content.GetChild(i);
                    if (root.name != "Service") continue;
                    var visuals = root.Find("Visuals");
                    var title = visuals?.Find("Name")?.GetComponent<TMPro.TMP_Text>();
                    if (title == null || title.text != __0.displayName || visuals == null) continue;
                    visuals.Find("Checkbox")?.GetComponent<TabletCheckbox>()?.SetInteractable(false);
                    var group = visuals.GetComponent<CanvasGroup>() ?? visuals.gameObject.AddComponent<CanvasGroup>();
                    group.alpha = 0.3f;
                    return;
                }
            }
        }

        [HarmonyPatch(typeof(EndOfDayUIManager), "OnToggled")]
        private static class RejectBlockedToggle
        {
            private static bool Prefix(EndOfDayUIManager __instance, StoreService __0) => !IsBlockedRow(__instance, __0);
        }

        [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.InitUI))]
        private static class InitNativeRows
        {
            private static void Prefix(EndOfDayUIManager __instance, out TemporaryRows<StoreService>? __state) =>
                __state = Bind(__instance, newScreen: true);

            private static Exception? Finalizer(Exception? __exception, TemporaryRows<StoreService>? __state)
            {
                __state?.Dispose();
                return __exception;
            }
        }

        [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.RefreshUI))]
        private static class IncludeInBillPreview
        {
            private static void Prefix(EndOfDayUIManager __instance, out TemporaryRows<StoreService>? __state) =>
                __state = Bind(__instance, newScreen: false);

            private static Exception? Finalizer(Exception? __exception, TemporaryRows<StoreService>? __state)
            {
                __state?.Dispose();
                return __exception;
            }
        }

        [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.OnEndDayButtonClick))]
        private static class RealNightConfirm
        {
            private static void Prefix(EndOfDayUIManager __instance)
            {
                if (!ActorAppointments.Active || !screens.TryGetValue(__instance, out var view) ||
                    !ReferenceEquals(view.Store, PlayerStore.Instance) || view.Day != StoreStation.GetDayCounter()) return;
                confirmation = new Confirmation(view.Store, view.Day,
                    view.Upper?.isUsing == true && ActorAppointments.NightAvailability(ActorTier.Upper).IsReady,
                    view.Dark?.isUsing == true && ActorAppointments.NightAvailability(ActorTier.Dark).IsReady);
            }
        }

        [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.CloseUI))]
        private static class ManualCancel
        {
            private static void Postfix(EndOfDayUIManager __instance)
            {
                screens.Remove(__instance);
            }
        }

        private static void PayOnRealNight()
        {
            var request = confirmation;
            confirmation = null;
            if (!enabled || request == null || !ActorAppointments.Active ||
                !ReferenceEquals(request.Store, PlayerStore.Instance) ||
                request.Day != StoreStation.GetDayCounter()) return;
            if (request.Upper) ActorAppointments.BookConfirmedNight(ActorTier.Upper);
            if (request.Dark) ActorAppointments.BookConfirmedNight(ActorTier.Dark);
        }

        private sealed class Screen
        {
            internal PlayerStore Store { get; }
            internal int Day { get; }
            internal StoreService? Upper { get; set; }
            internal StoreService? Dark { get; set; }
            internal bool UpperBlocked { get; set; }
            internal bool DarkBlocked { get; set; }
            internal Screen(PlayerStore store, int day) { Store = store; Day = day; }
        }

        private sealed class Confirmation
        {
            internal PlayerStore Store { get; }
            internal int Day { get; }
            internal bool Upper { get; }
            internal bool Dark { get; }
            internal Confirmation(PlayerStore store, int day, bool upper, bool dark)
            { Store = store; Day = day; Upper = upper; Dark = dark; }
        }
    }
}
