using System;
using System.Collections.Generic;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace BraindanceExpansion
{
    internal static class BetterFeelClientName
    {
        internal const string Key = "braindance_expansion_betterfeel_phone_name";
        private static readonly Dictionary<StringTable, StringTableEntry> Added = new Dictionary<StringTable, StringTableEntry>();
        private static bool resolving;
        private static ModLog? log;

        internal static void Enable(ModLog? modLog)
        {
            log = modLog;
            LocalizationSettings.SelectedLocaleChanged += LocaleChanged;
        }

        internal static void Disable()
        {
            LocalizationSettings.SelectedLocaleChanged -= LocaleChanged;
            foreach (var p in Added)
                if (p.Key != null && ReferenceEquals(p.Key.GetEntry(Key), p.Value)) p.Key.RemoveEntry(p.Value.KeyId);
            Added.Clear();
            log = null;
        }

        private static void LocaleChanged(Locale ignored) => Ensure();

        internal static bool Ensure()
        {
            if (resolving) return false;
            resolving = true;
            try
            {
                var table = LocalizationSettings.StringDatabase.GetTable("ClientName");
                if (table == null) return false;
                var present = table.GetEntry(Key);
                if (present != null) return Added.TryGetValue(table, out var mine) && ReferenceEquals(mine, present);
                var name = ExpansionMod.L("betterfeel");
                if (string.IsNullOrWhiteSpace(name) || name == "betterfeel") return false;
                Added[table] = table.AddEntry(Key, name);
                return true;
            }
            catch (Exception e)
            {
                log?.Warning("BetterFeel contact name not available in current locale: " + e.GetType().Name);
                return false;
            }
            finally { resolving = false; }
        }
    }
}
