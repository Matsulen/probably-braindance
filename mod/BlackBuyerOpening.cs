using System;

namespace BraindanceExpansion
{
    internal static class BlackBuyerOpening
    {
        private const string Key = "black_buyer_opening_v1";
        private static bool enabled;
        internal static bool IsUnlocked =>
#if BRAINDANCE_ACTORS
            ActorAppointments.DarkUnlocked;
#else
            false;
#endif

        internal static void Enable()
        {
            enabled = true;
            ModHook.OnGenerateCustomerVeryLate += DuringNativeGeneration;
            ModHook.OnShutterOpenedEarly += Opened;
            ModHook.OnGameLoadedLate += RestorePending;
        }

        internal static void Disable()
        {
            enabled = false;
            ModHook.OnGenerateCustomerVeryLate -= DuringNativeGeneration;
            ModHook.OnShutterOpenedEarly -= Opened;
            ModHook.OnGameLoadedLate -= RestorePending;
        }

        private static bool TryContext(out PlayerStore store, out string runId, out int day)
        {
            store = null!;
            runId = "";
            day = 0;
            if (!enabled || !PlayerStore.HasInstance || StoreStation.Instance == null ||
                !IsUnlocked) return false;
            store = PlayerStore.Instance;
            runId = store.runID;
            day = StoreStation.GetDayCounter();
            return day > 0 && !string.IsNullOrWhiteSpace(runId);
        }

        private static bool TryRead(out BlackBuyerDay? state) => BlackBuyerDay.TryRead(
            ModHelper.GetModData(ExpansionMod.Id, Key, ""), out state);

        private static void Write(BlackBuyerDay state) => ModHelper.SetModData(ExpansionMod.Id, Key, state.Encode());

        private static void DuringNativeGeneration(StoreClientManager manager)
        {
            // Native generation precedes the actual shutter-open event. No saved day is
            // tallied here, including if an unrelated caller asks to generate customers.
            if (!TryContext(out var store, out var runId, out int day) ||
                store.storeState != PlayerStore.StoreState.MORNING || !ReferenceEquals(store.storeClientManager, manager) ||
                !TryRead(out var prior)) return;
            if (BlackBuyerOdds.ForOpening(prior, true, day) is BlackBuyerDay opening)
                EnsureQueued(store, manager, runId, opening);
        }

        private static void Opened()
        {
            if (!TryContext(out var store, out var runId, out int day) ||
                store.storeState != PlayerStore.StoreState.OPEN || !TryRead(out var prior)) return;
            var planned = BlackBuyerOdds.ForOpening(prior, true, day);
            if (!planned.HasValue) return;
            var today = planned.Value;
            if (!prior.HasValue || prior.Value.Day != today.Day) Write(today);
            EnsureQueued(store, store.storeClientManager, runId, today);
        }

        private static void RestorePending()
        {
            // Usually native saves load before opening. If a same-day open snapshot
            // exists, reconstruct only its unfulfilled winner; don't run native generation again.
            if (!TryContext(out var store, out var runId, out int day) ||
                store.storeState != PlayerStore.StoreState.OPEN || !TryRead(out var prior) ||
                !prior.HasValue || prior.Value.Day != day) return;
            EnsureQueued(store, store.storeClientManager, runId, prior.Value);
        }

        private static void EnsureQueued(PlayerStore store, StoreClientManager? manager, string runId, BlackBuyerDay day)
        {
            if (manager == null || day.Arrived ||
                store.currentClientInstance?.GetClientBlueprint()?.identifier == BraindanceBuyers.BlackId ||
                manager.GetClientStack().Exists(candidate => candidate.identifier == BraindanceBuyers.BlackId) ||
                !BlackBuyerOdds.Wins(day, BlackBuyerOdds.StableRoll(runId, day.Day))) return;

            var client = BraindanceBuyers.CreateNaturalBlack();
            if (client == null) return;
            client.OnArrival += () => Arrived(store, runId, day.Day, client);
            manager.TryAddClient(client, noDuplicate: true);
        }

        private static void Arrived(PlayerStore ticketStore, string ticketRun, int ticketDay, StoreClient client)
        {
            // This callback is attached exclusively to native scheduled instances.
            // Database factories and the forced QA customer deliberately do not have it.
            if (!TryContext(out var store, out var runId, out int day) || !ReferenceEquals(store, ticketStore) ||
                runId != ticketRun || day != ticketDay || store.storeState != PlayerStore.StoreState.OPEN ||
                !store.isClientArrived || !ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), client) ||
                !TryRead(out var prior)) return;
            var arrived = BlackBuyerOdds.AcknowledgeArrival(prior, day, BlackBuyerOdds.StableRoll(runId, day));
            if (arrived.HasValue) Write(arrived.Value);
        }

#if BRAINDANCE_BLACK_BUYER_QA
        internal static string InspectForQa()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.saveSlotId != 18) return "wrong slot";
            var store = PlayerStore.Instance;
            int day = StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
            var runId = store.runID;
            bool unlocked = IsUnlocked;
            if (!TryRead(out var prior)) return "unreadable";
            var next = BlackBuyerOdds.ForOpening(prior, unlocked, day);
            int roll = string.IsNullOrWhiteSpace(runId) || day <= 0 ? -1 : BlackBuyerOdds.StableRoll(runId, day);
            bool queued = store.storeClientManager?.GetClientStack().Exists(c => c.identifier == BraindanceBuyers.BlackId) ?? false;
            bool atCounter = store.isClientArrived &&
                store.currentClientInstance?.GetClientBlueprint()?.identifier == BraindanceBuyers.BlackId;
            return $"day={day} storeState={store.storeState} unlocked={unlocked} persisted={prior?.Encode() ?? "none"} " +
                $"chance={next?.Chance.ToString() ?? "-"} roll={roll} queued={queued} atCounter={atCounter}";
        }
#endif
    }
}
