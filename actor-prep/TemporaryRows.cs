using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    // Scoped borrowed UI rows: nested refreshes do not add twice; cleanup removes only
    // the exact references this invocation inserted and never another provider's row.
    internal sealed class TemporaryRows<T> : IDisposable where T : class
    {
        private readonly List<T> list;
        private readonly List<T> inserted = new List<T>();
        internal TemporaryRows(List<T> list, Func<T, string> key, params T?[] candidates)
        {
            this.list = list;
            foreach (var candidate in candidates)
            {
                if (candidate == null || list.Exists(item => item != null && key(item) == key(candidate))) continue;
                list.Add(candidate);
                inserted.Add(candidate);
            }
        }

        public void Dispose()
        {
            foreach (var own in inserted)
            {
                int i = list.FindIndex(item => ReferenceEquals(item, own));
                if (i >= 0) list.RemoveAt(i);
            }
            inserted.Clear();
        }
    }
}
