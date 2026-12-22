using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace BraindanceExpansion
{
    // The native customer stack is not saved; these short, stable identities live in its
    // persisted trackers. Each contract still owns its runtime blueprint and callbacks.
    internal static class NativeVisitTracker
    {
        internal const string RentalReturn = "braindance_expansion.rental_return";
        internal const string RentalSecurity = "braindance_expansion.rental_security_return";
        internal const string AdComplaint = "braindance_expansion.ad_complaint";
        internal const string RentalComplaint = "braindance_expansion.rental_complaint";

        internal static void Enable() => ModHook.OnGameLoadedLate += Migrate;
        internal static void Disable() => ModHook.OnGameLoadedLate -= Migrate;

        private sealed class ContractKey
        {
            internal readonly string Id;
            internal ContractKey(string id) => Id = id;
        }
        private static readonly ConditionalWeakTable<StoreClient, ContractKey> Keys =
            new ConditionalWeakTable<StoreClient, ContractKey>();

        internal static HashSet<string> Pending(StoreClientManager manager)
        {
            var active = new HashSet<string>(StringComparer.Ordinal);
            void Record(StoreClient? blueprint)
            {
                if (blueprint != null && Keys.TryGetValue(blueprint, out var key)) active.Add(key.Id);
            }
            Record(PlayerStore.Instance.currentClientInstance?.GetClientBlueprint());
            foreach (var blueprint in manager.GetClientStack()) Record(blueprint);
            return active;
        }

        internal static bool TryQueue(StoreClientManager manager, StoreClient blueprint, string id)
        {
            // Duplicate native IDs are only blocked when requested. The caller has already
            // deduplicated this contract; disabling native ID dedupe preserves concurrent visits.
            Keys.Add(blueprint, new ContractKey(id));
            manager.TryAddClient(blueprint, noDuplicate: false);
            return manager.GetClientStack().Exists(candidate => ReferenceEquals(candidate, blueprint));
        }

        internal static string Key(string type, string contract) => type + "." + contract;

        private static void Migrate()
        {
            var manager = PlayerStore.Instance?.storeClientManager;
            if (manager == null) return;
            Compact(manager.clientTracker, mergeCounts: false);
            Compact(manager.permanentClientTracker, mergeCounts: true);
            Compact(manager.uniqueClientTracker, mergeCounts: true);
        }

        internal static void Compact(Dictionary<string, int>? tracker, bool mergeCounts)
        {
            if (tracker == null) return;
            foreach (var old in tracker.Keys.Where(IsHistoricalContractId).ToArray())
            {
                int i = old.LastIndexOf('.');
                string type = old.Substring(0, i);
                // Historical rental keys did not encode the returner. Preserve their count under
                // the shared customer identity; leave every foreign or malformed key untouched.
                if (mergeCounts && tracker[old] > 0)
                {
                    tracker.TryGetValue(type, out var prior);
                    tracker[type] = (int)Math.Min(int.MaxValue, Math.Max(0L, prior) + tracker[old]);
                }
                tracker.Remove(old); // Contract cooldowns no longer participate in native deduplication.
            }
        }

        private static bool IsHistoricalContractId(string key)
        {
            int separator = key.LastIndexOf('.');
            if (separator < 0 || key.Length - separator != 33) return false;
            string prefix = key.Substring(0, separator);
            string suffix = key.Substring(separator + 1);
            return (prefix == RentalReturn || prefix == AdComplaint || prefix == RentalComplaint) &&
                Guid.TryParseExact(suffix, "N", out var guid) && guid != Guid.Empty && guid.ToString("N") == suffix;
        }
    }
}
