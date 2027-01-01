using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    // WriteSlotFile serializes PlayerStore synchronously (including ModData). Expose
    // vanilla-readable copies only during that call. Never write a slot ourselves.
    [HarmonyPatch(typeof(PlayerStore), "WriteSlotFile", new Type[0])]
    internal static class NativeSaveCompatibility
    {
        private const string PhoneKey = "betterfeel_phone_v1";
        private const string CrimeKey = "black_case_split_v1";
        private const string Black = BlackBraindanceCrime.CrimeId;
        private const string General = BlackBraindanceCrime.GeneralCrimeId;
        internal static ModLog? Log;

        internal static bool Owns(StorePhoneClient? contact) =>
            contact?.dialogFuncId == BetterFeelSupply.ContactId && contact.locID == BetterFeelClientName.Key;

        // Saves made before 0.10.97 may contain multiple old numbers. Keep the
        // longest remaining cooldown and the actual live object, including aliases.
        internal static StorePhoneClient? MigrateContact(Dictionary<long, StorePhoneClient> contacts, long target)
        {
            if (contacts.TryGetValue(target, out var current) && !Owns(current)) return null;
            List<long>? stale = null;
            bool dialed = false;
            foreach (var entry in contacts)
            {
                var candidate = entry.Value;
                if (!Owns(candidate)) continue;
                if (entry.Key != target) (stale ??= new List<long>()).Add(entry.Key);
                dialed |= candidate.dialedBefore;
                if (current == null || (BetterFeelSupply.IsCoolingDown(candidate) &&
                    (!BetterFeelSupply.IsCoolingDown(current) || candidate.currentCooldown > current.currentCooldown)))
                    current = candidate;
            }
            if (current == null) return null;
            if (stale != null)
            {
                contacts[target] = current;
                foreach (var key in stale) contacts.Remove(key);
            }
            current.dialedBefore = dialed;
            return current;
        }

        internal static string EncodePhone(StorePhoneClient contact, bool dialed) => JsonConvert.SerializeObject(new[] {
            (int)contact.phoneState, contact.currentCooldown, contact.cooldownDuration, dialed || contact.dialedBefore ? 1 : 0
        });

        private static int[]? Parse(string value, int size)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 160) return null;
            try
            {
                var fields = JsonConvert.DeserializeObject<int[]>(value);
                return fields?.Length == size ? fields : null;
            }
            catch (Exception e) when (e is JsonException || e is FormatException || e is OverflowException) { return null; }
        }

        internal static void ReadPhone(StorePhoneClient contact) =>
            ApplyPhone(contact, ModHelper.GetModData(ExpansionMod.Id, PhoneKey, ""));

        internal static void ApplyPhone(StorePhoneClient contact, string stored)
        {
            var v = Parse(stored, 4);
            if (v == null || v[0] < 0 || v[0] > (int)StorePhoneClient.PhoneState.Cooldown ||
                v[1] < 0 || v[1] > 365 || v[2] < 0 || v[2] > 365 || v[3] < 0 || v[3] > 1) return;
            contact.phoneState = (StorePhoneClient.PhoneState)v[0];
            contact.currentCooldown = v[1];
            contact.cooldownDuration = v[2];
            contact.dialedBefore = v[3] == 1;
        }

        // A generic entry with both counters is valid without any mod installed.
        // Record the old index so that reloading never reorders other crime rows.
        internal sealed class CrimeRows
        {
            internal readonly List<string> Names;
            internal readonly List<int> Active, Lifetime;
            internal CrimeRows(SecData data)
            {
                Names = data.crimeTypes;
                Active = data.crimeAmount;
                Lifetime = data.crimeAmountTotal;
            }
            private CrimeRows(CrimeRows other)
            {
                Names = new List<string>(other.Names);
                Active = new List<int>(other.Active);
                Lifetime = new List<int>(other.Lifetime);
            }
            internal void Set(SecData data)
            {
                data.crimeTypes = Names;
                data.crimeAmount = Active;
                data.crimeAmountTotal = Lifetime;
            }
            private bool Valid => Names != null && Active != null && Lifetime != null &&
                Names.Count == Active.Count && Active.Count == Lifetime.Count &&
                Names.IndexOf(General) == Names.LastIndexOf(General) &&
                Names.IndexOf(Black) == Names.LastIndexOf(Black);

            internal CrimeRows? Merge(out string split)
            {
                split = "";
                if (!Valid) return null;
                int b = Names.IndexOf(Black), g = Names.IndexOf(General);
                if (b < 0 || Active[b] < 0 || Lifetime[b] < 0) return null;
                int ga = g < 0 ? 0 : Active[g], gl = g < 0 ? 0 : Lifetime[g];
                if (ga < 0 || gl < 0 || ga > int.MaxValue - Active[b] || gl > int.MaxValue - Lifetime[b]) return null;
                var copy = new CrimeRows(this);
                split = JsonConvert.SerializeObject(new[] { b, g, Active[b], Lifetime[b], ga, gl });
                if (g < 0) copy.Names[b] = General;
                else
                {
                    copy.Active[g] += Active[b];
                    copy.Lifetime[g] += Lifetime[b];
                    copy.Names.RemoveAt(b);
                    copy.Active.RemoveAt(b);
                    copy.Lifetime.RemoveAt(b);
                }
                return copy;
            }

            internal CrimeRows? Split(string stored)
            {
                var v = Parse(stored, 6);
                if (v == null || !Valid || Names.Contains(Black)) return null;
                int b = v[0], g = v[1], k = Names.IndexOf(General);
                if (k < 0 || b < 0 || b > Names.Count || g < -1 || g > Names.Count || b == g ||
                    (g < 0 ? k != b || v[4] != 0 || v[5] != 0 : k != (g > b ? g - 1 : g)) ||
                    v[2] < 0 || v[3] < 0 || v[4] < 0 || v[5] < 0 ||
                    Active[k] != (long)v[2] + v[4] || Lifetime[k] != (long)v[3] + v[5]) return null;
                var copy = new CrimeRows(this);
                if (g < 0) copy.Names[k] = Black;
                else
                {
                    copy.Active[k] = v[4];
                    copy.Lifetime[k] = v[5];
                    copy.Names.Insert(b, Black);
                    copy.Active.Insert(b, v[2]);
                    copy.Lifetime.Insert(b, v[3]);
                }
                return copy;
            }
        }

        internal static void RestoreAfterLoad()
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.secData == null) return;
            var data = PlayerStore.Instance.secData;
            var stored = ModHelper.GetModData(ExpansionMod.Id, CrimeKey, "");
            if (string.IsNullOrEmpty(stored)) return;
            // Never replay evidence after vanilla has reset a case or changed its totals.
            var restored = new CrimeRows(data).Split(stored);
            if (restored != null) restored.Set(data);
            else Log?.Warning("Stored trafficking totals differ. Keeping current native case data.");
            ModHelper.RemoveModData(ExpansionMod.Id, CrimeKey);
        }

        private sealed class Scope
        {
            internal Dictionary<long, StorePhoneClient>? OriginalPhone;
            internal Dictionary<long, StorePhoneClient>? SavedPhone;
            internal SecData? Security;
            internal CrimeRows? OriginalRows, SavedRows;

            internal void Undo(PlayerStore store)
            {
                if (OriginalPhone != null && ReferenceEquals(store.PhoneClientDict, SavedPhone))
                    store.PhoneClientDict = OriginalPhone;
                if (OriginalRows != null && Security != null && ReferenceEquals(Security.crimeTypes, SavedRows?.Names))
                    OriginalRows.Set(Security);
            }
        }

        internal static void Detach()
        {
            // If a mod is disabled while a run is live, leave only native entries behind.
            if (PlayerStore.HasInstance) BeginNativeSave(PlayerStore.Instance);
            Log = null;
        }

        // Nest inside normal-priority save filters and undo in reverse order.
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(PlayerStore __instance, out Scope? __state) =>
            __state = PlayerStore.HasInstance && ReferenceEquals(__instance, PlayerStore.Instance)
                ? BeginNativeSave(__instance) : null;

        // Harmony reserves the name Prepare for its patch initialization hook.
        private static Scope? BeginNativeSave(PlayerStore store)
        {
            SaleBatch.Reset();
            var scope = new Scope();
            try
            {
                var contacts = store.PhoneClientDict;
                if (contacts != null)
                {
                    StorePhoneClient? selected = null;
                    bool dialed = false;
                    foreach (var pair in contacts)
                    {
                        if (!Owns(pair.Value)) continue;
                        (scope.SavedPhone ??= new Dictionary<long, StorePhoneClient>(contacts, contacts.Comparer)).Remove(pair.Key);
                        if (selected == null || pair.Value.currentCooldown > selected.currentCooldown) selected = pair.Value;
                        dialed |= pair.Value.dialedBefore;
                    }
                    if (selected != null && scope.SavedPhone != null)
                    {
                        var encoded = EncodePhone(selected, dialed);
                        ModHelper.SetModData(ExpansionMod.Id, PhoneKey, encoded);
                        scope.OriginalPhone = contacts;
                        store.PhoneClientDict = scope.SavedPhone;
                    }
                }
                var sec = store.secData;
                if (sec == null) return scope;
                var rows = new CrimeRows(sec);
                var merged = rows.Merge(out var split);
                if (merged == null) return scope;
                ModHelper.SetModData(ExpansionMod.Id, CrimeKey, split);
                scope.Security = sec;
                scope.OriginalRows = rows;
                scope.SavedRows = merged;
                merged.Set(sec);
                return scope;
            }
            catch (Exception ex)
            {
                scope.Undo(store);
                Log?.Warning("Using unmodified native save data: " + ex.GetType().Name);
                return null;
            }
        }

        [HarmonyPriority(Priority.First)]
        private static void Finalizer(PlayerStore __instance, Scope? __state) => __state?.Undo(__instance);
    }
}
