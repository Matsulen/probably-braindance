using System;
using System.Collections.Generic;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace BraindanceExpansion
{
    // Namespaced entries in the game's existing in-memory string table. No Harmony or disk edits.
    internal static class NativeCategory
    {
        internal const string Type = "BRAINDANCE_EXPANSION_MEDIA";
        internal const string UnfinishedType = "BRAINDANCE_EXPANSION_UNFINISHED";
        internal const string RentalType = "BRAINDANCE_EXPANSION_RENTAL";
        internal const string CopyType = "BRAINDANCE_EXPANSION_COPY";
        private const string CopyKey = "type_braindance_expansion_copy";
        private static readonly Dictionary<StringTable, StringTableEntry> OwnedCopy = new Dictionary<StringTable, StringTableEntry>();
        private const string RentalKey = "type_braindance_expansion_rental";
        private static readonly Dictionary<StringTable, StringTableEntry> OwnedRental = new Dictionary<StringTable, StringTableEntry>();
        private const string Key = "type_braindance_expansion_media";
        private const string UnfinishedKey = "type_braindance_expansion_unfinished";
        private static readonly Dictionary<StringTable, StringTableEntry> Owned = new Dictionary<StringTable, StringTableEntry>();
        private static readonly Dictionary<StringTable, StringTableEntry> OwnedUnfinished =
            new Dictionary<StringTable, StringTableEntry>();
        private static ModLog? log;
        private static bool warned;
        private static bool resolving;

        internal static void Subscribe(ModLog? modLog)
        {
            log = modLog;
            warned = false;
            LocalizationSettings.SelectedLocaleChanged += OnLocale;
            ModHook.OnGameLoadedLate += Refresh;
            ModHook.OnNewGameStarted += OnNewGame;
        }

        internal static void Unsubscribe()
        {
            LocalizationSettings.SelectedLocaleChanged -= OnLocale;
            ModHook.OnGameLoadedLate -= Refresh;
            ModHook.OnNewGameStarted -= OnNewGame;
            RemoveOwnEntries(Owned, Key);
            RemoveOwnEntries(OwnedUnfinished, UnfinishedKey);
            RemoveOwnEntries(OwnedRental, RentalKey);
            RemoveOwnEntries(OwnedCopy, CopyKey);
            log = null;
        }

        private static void RemoveOwnEntries(Dictionary<StringTable, StringTableEntry> entries, string key)
        {
            foreach (var pair in entries)
                if (pair.Key != null && ReferenceEquals(pair.Key.GetEntry(key), pair.Value))
                    pair.Key.RemoveEntry(pair.Value.KeyId);
            entries.Clear();
        }

        internal static bool Ensure() => Ensure(Key, "native_bd_type", Owned);
        internal static bool EnsureUnfinished() => Ensure(UnfinishedKey, "native_bd_unfinished", OwnedUnfinished);

        internal static void SyncCopy(GameItem item, Tape? tape)
        {
            bool present = item.IsGameItemType(CopyType);
            if (tape != null && TapeMarketRules.IsCopy(tape))
            {
                if (!present && Ensure(CopyKey, "native_bd_copy", OwnedCopy)) item.SetGameItemType(CopyType);
            }
            else if (present) item.RemoveGameItemType(CopyType);
        }

        internal static bool EnsureRental() => Ensure(RentalKey, "rental_label_rental", OwnedRental);

        private static bool Ensure(string key, string textKey, Dictionary<StringTable, StringTableEntry> entries)
        {
            if (resolving) return false;
            resolving = true;
            try
            {
                var table = LocalizationSettings.StringDatabase.GetTable("Mechanic");
                if (table == null) return false;
                var existing = table.GetEntry(key);
                if (existing != null)
                {
                    if (entries.TryGetValue(table, out var mine) && ReferenceEquals(mine, existing)) return true;
                    Warn("Native braindance label was not registered because its key is already supplied by another source.");
                    return false;
                }

                // TypeHelper's vanilla item-tag row resolves Mechanic / type_<lowercase type>.
                string label = ExpansionMod.L(textKey);
                if (string.IsNullOrWhiteSpace(label) || label == textKey) return false;
                entries[table] = table.AddEntry(key, label);
                return true;
            }
            catch (Exception error)
            {
                Warn("Native braindance label unavailable: " + error.Message);
                return false;
            }
            finally { resolving = false; }
        }

        private static void Warn(string text)
        {
            if (warned) return;
            warned = true;
            log?.Warning(text);
        }

        private static void Refresh()
        {
            Ensure();
            EnsureUnfinished();
            EnsureRental();
            Ensure(CopyKey, "native_bd_copy", OwnedCopy);
        }

        private static void OnLocale(Locale _) => Refresh();
        private static void OnNewGame(string _) => Refresh();
    }
}
