using System;
using System.Collections.Generic;
using System.Globalization;

namespace BraindanceExpansion
{
    internal static class Balance
    {
        private static IReadOnlyDictionary<string, int> values = new Dictionary<string, int>(StringComparer.Ordinal);
        internal static object Revision { get; private set; } = new object();
        private static Action<string>? warn;
        private static readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);

        internal static void Load(string? text, Action<string>? warning = null)
        {
            warn = warning;
            warned.Clear();
            values = Parse(text, warning);
            Revision = new object();
        }

        internal static IReadOnlyDictionary<string, int> Parse(string? text, Action<string>? warning = null)
        {
            var parsed = new Dictionary<string, int>(StringComparer.Ordinal);
            var bad = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(text)) return parsed;
            int line = 0;
            foreach (var raw in text.Split('\n'))
            {
                line++;
                var row = raw.Trim().TrimStart('\uFEFF');
                if (row.Length == 0 || row[0] == '#') continue;
                int eq = row.IndexOf('=');
                string key = eq > 0 ? row.Substring(0, eq).Trim() : "";
                if (key.Length == 0 || !int.TryParse(row.Substring(eq + 1).Trim(),
                    NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n))
                {
                    if (key.Length != 0) { bad.Add(key); parsed.Remove(key); }
                    warning?.Invoke("Balance.cfg: invalid entry at line " + line + "; default retained.");
                    continue;
                }
                if (!bad.Contains(key) && parsed.TryAdd(key, n)) continue;
                bad.Add(key);
                parsed.Remove(key);
                warning?.Invoke("Balance.cfg: duplicate key " + key + "; default retained.");
            }
            return parsed;
        }

        internal static int PerformanceWeight => Balance.Int("machines.modules.performance_weight_percent", 100, 0, 1000, "复制机和编辑器：性能对速度的权重（%，100 = 1 倍）");
        internal static int QualityWeight => Balance.Int("machines.modules.quality_weight_percent", 50, 0, 1000, "复制机和编辑器：质量对速度的权重（%，50 = 0.5 倍）");

        internal static long SpeedScale(int performance, int quality) =>
            10000L + (long)PerformanceWeight * performance + (long)QualityWeight * quality;

        internal static int Int(string key, int fallback, int min, int max, string note)
        {
            if (!values.TryGetValue(key, out int n)) return fallback;
            if (n >= min && n <= max) return n;
            if (warned.Add(key)) warn?.Invoke("Balance.cfg: " + key + " outside " + min + ".." + max + "; default retained.");
            return fallback;
        }
    }
}
