using System;
using System.Collections.Generic;
using System.Linq;

namespace BraindanceExpansion
{
    // One run-wide list. Only the stable appearance IDs are stored. The selected
    // recording, its size, its theme, printer jobs and blueprint rights are separate.
    internal sealed class ShellFavorites
    {
        internal const string SaveKey = "shell_favorites_v1";
        internal const int PageSize = 9;
        private readonly bool black;
        private readonly PlayerStore owner;
        private readonly List<ShellAppearance> visible = new List<ShellAppearance>();
        private string snapshot = "";
        private string? removed;

        internal ShellFavorites(bool isBlack)
        {
            black = isBlack;
            owner = PlayerStore.Instance;
            Reload();
        }

        internal int Count => visible.Count;
        internal int Pages => Math.Max(1, (Count + PageSize - 1) / PageSize);
        internal int IndexOf(ShellAppearance look) => visible.IndexOf(look);
        internal int PageOf(ShellAppearance look) => Math.Max(0, IndexOf(look)) / PageSize;
        internal ShellAppearance? At(int page, int slot)
        {
            if (page < 0 || page >= Pages || slot < 0 || slot >= PageSize) return null;
            int index = page * PageSize + slot;
            return index < Count ? visible[index] : (ShellAppearance?)null;
        }

        private bool Current => PlayerStore.HasInstance && ReferenceEquals(PlayerStore.Instance, owner);
        private static string Read() => ModHelper.GetModData(ExpansionMod.Id, SaveKey, "");
        // Empty represents the native appearance. "//" keeps it distinct from no entries.
        private static string Record(ShellAppearance value) => value.Empty ? "//" : value.Encode();

        internal void Reload()
        {
            ForgetUndo();
            Rebuild(Current ? Read() : "");
        }

        private void Rebuild(string raw)
        {
            snapshot = raw;
            visible.Clear();
            if (raw.Length == 0) return;
            var seen = new HashSet<ShellAppearance>();
            foreach (var token in raw.Split(';'))
            {
                if (token.Length != 0 && ShellAppearance.TryRead(token, out var look) &&
                    seen.Add(look) && ShellCatalog.CanPrintFor(look, black))
                    visible.Add(look);
            }
        }

        // Keep hidden, unavailable and unknown records in their original order.
        // An older open panel must not overwrite a newer list or a different run.
        private bool Replace(string next)
        {
            if (!Current || Read() != snapshot) { Reload(); return false; }
            if (next.Length == 0) ModHelper.RemoveModData(ExpansionMod.Id, SaveKey);
            else ModHelper.SetModData(ExpansionMod.Id, SaveKey, next);
            var actual = Read();
            Rebuild(actual);
            return actual == next;
        }

        internal bool Toggle(ShellAppearance look)
        {
            ForgetUndo();
            if (!Current || !ShellCatalog.CanPrintFor(look, black)) return false;
            var key = Record(look);
            if (IndexOf(look) < 0)
                return Replace(snapshot.Length == 0 ? key : key + ";" + snapshot);
            var previous = snapshot;
            if (!Replace(string.Join(";", previous.Split(';').Where(s => s != key)))) return false;
            removed = previous;
            return true;
        }

        internal bool CanUndo => removed != null;
        internal void ForgetUndo() => removed = null;
        internal bool Undo()
        {
            var previous = removed;
            ForgetUndo();
            return previous != null && Replace(previous);
        }
    }
}
