using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace BraindanceExpansion
{
    internal static class ConfirmedThemeCatalog
    {
        private static IReadOnlyDictionary<string, PrimaryDefinition> themes = new Dictionary<string, PrimaryDefinition>();
        // Retired IDs remain resolvable for old discs, quotes and pending deliveries only.
        private static IReadOnlyDictionary<string, PrimaryDefinition> legacy = new Dictionary<string, PrimaryDefinition>();
        // These masters can be commissioned only from the lower district. Keep wholesale,
        // starter, story, overnight and existing demand pools independent of this catalog.
        private static IReadOnlyDictionary<string, PrimaryDefinition> street = new Dictionary<string, PrimaryDefinition>();
        // Keep professional commissions out of starter discs, suppliers and general demand.
        private static IReadOnlyDictionary<string, PrimaryDefinition> upperExclusive = new Dictionary<string, PrimaryDefinition>();
        // Buyers can still ask for a discontinued commission when its disc is on display.
        private static IReadOnlyDictionary<string, PrimaryDefinition> streetForDisplay = new Dictionary<string, PrimaryDefinition>();
        private static IReadOnlyDictionary<string, string[]> streetExtras = new Dictionary<string, string[]>();
        internal static bool HasUpperTopics => upperExclusive.Count > 0;
        internal static bool IsUpperExclusive(string id) => upperExclusive.ContainsKey(id);
        internal static PrimaryDefinition[] UpperExclusive() => upperExclusive.Values.ToArray();
        internal static PrimaryDefinition[] Street() => street.Values.ToArray();
        internal static bool IsStreet(PrimaryDefinition theme) =>
            street.TryGetValue(theme.Id, out var current) && ReferenceEquals(current, theme);
        internal static string[] StreetExtras(string id) =>
            streetExtras.TryGetValue(id, out var extras) ? extras : Array.Empty<string>();
        internal static PrimaryDefinition[] Ordinary() => themes.Values.Where(row => row.LegalOrdinary).ToArray();
        internal static PrimaryDefinition[] OrdinaryDemand(IEnumerable<Tape?> display, bool includeUpper = false)
        {
            var pool = themes.Values.Where(row => row.LegalOrdinary).ToList();
            foreach (var tape in display)
            {
                if (tape?.Role == TapeRole.Finished && !tape.Content.IsBlack && !tape.Content.IsRental &&
                    (streetForDisplay.TryGetValue(tape.Content.PrimaryTheme, out var topic) ||
                     (includeUpper && upperExclusive.TryGetValue(tape.Content.PrimaryTheme, out topic))) &&
                    !pool.Contains(topic))
                    pool.Add(topic);
            }
            return pool.ToArray();
        }
        internal static PrimaryDefinition[] Black() => themes.Values.Where(row => row.IsBlack).ToArray();
        internal static Tape? SignDisc(Tape raw, PrimaryDefinition theme, Func<int, int> roll, bool forceOrdinary = false, int day = 1)
        {
            if (raw.Role != TapeRole.Raw || !theme.LegalOrdinary || upperExclusive.ContainsKey(theme.Id)) return null;
            var film = !forceOrdinary && CinemaRelease.SignOffersFilm(roll(100)) ? CinemaRelease.ForTheme(theme.Id) : null;
            var traits = film?.Traits ?? SupplyBalance.RollTraits(FinishedSupplier.BuybackSign, roll, day);
            var disc = theme.CreateLegalFinished(raw.Instance, Guid.NewGuid(), raw.Complexity,
                theme.SampleBase(roll(theme.SamplingCount)), traits);
            return film == null ? disc : disc?.Issue(film);
        }

        internal static Tape? FreshSupply(Tape raw, bool black, int day = 1)
        {
            var options = black ? Black() : Ordinary();
            if (options.Length == 0) return null;
            var theme = options[UnityEngine.Random.Range(0, options.Length)];
            return theme.CreateFinished(raw.Instance, Guid.NewGuid(), raw.Complexity,
                theme.SampleBase(UnityEngine.Random.Range(0, theme.SamplingCount)),
                SupplyBalance.RollTraits(black ? FinishedSupplier.BlackLamp : FinishedSupplier.BuybackSign,
                    n => UnityEngine.Random.Range(0, n), day));
        }

        internal static PrimaryDefinition? Find(string id) =>
            themes.TryGetValue(id, out var row) || legacy.TryGetValue(id, out row) ||
            street.TryGetValue(id, out row) || upperExclusive.TryGetValue(id, out row) ? row : null;

        internal static bool Load(ModLog? log)
        {
            themes = new Dictionary<string, PrimaryDefinition>();
            legacy = new Dictionary<string, PrimaryDefinition>();
            street = new Dictionary<string, PrimaryDefinition>();
            upperExclusive = new Dictionary<string, PrimaryDefinition>();
            streetForDisplay = new Dictionary<string, PrimaryDefinition>();
            streetExtras = new Dictionary<string, string[]>();
            try
            {
                string json = ModHelper.ReadModFileText(ExpansionMod.Id, "Data/confirmed-primary-themes.json");
                ReadCatalog(json, log);
                return true;
            }
            catch (Exception e)
            {
                log?.Warning("Braindance confirmed catalog unavailable; no catalog offer made: " + e.GetType().Name);
                return false;
            }
        }

        private static void ReadCatalog(string json, ModLog? log)
        {
            var data = JsonConvert.DeserializeObject<DefinitionFile>(json);
            if (data == null || data.SchemaVersion != 1 || data.PrimaryThemes.Length == 0)
                throw new InvalidOperationException("invalid schema");
            var active = data.PrimaryThemes.Select(ReadRow).ToDictionary(row => row.Id, StringComparer.Ordinal);
            var archived = data.LegacyPrimaryThemes.Select(ReadRow).ToDictionary(row => row.Id, StringComparer.Ordinal);
            var local = data.StreetThemes.Select(ReadRow).ToDictionary(row => row.Id, StringComparer.Ordinal);
            var upper = data.UpperActorThemes.Select(ReadRow).ToDictionary(row => row.Id, StringComparer.Ordinal);
            var display = new Dictionary<string, PrimaryDefinition>(local, StringComparer.Ordinal);
            foreach (var old in data.LegacyStreetThemes.Select(ReadRow))
            {
                if (!old.LegalOrdinary) throw new InvalidOperationException("invalid retired commission");
                archived.Add(old.Id, old);
                display.Add(old.Id, old);
            }
            var extras = data.StreetThemes.ToDictionary(row => row.Id, row => row.AllowedExtras, StringComparer.Ordinal);
            if (active.Values.Count(v => v.LegalOrdinary) < 3 || !active.ContainsKey("vacation") ||
                archived.Keys.Any(active.ContainsKey) ||
                upper.Values.Any(t => !t.LegalOrdinary || active.ContainsKey(t.Id) ||
                    archived.ContainsKey(t.Id) || local.ContainsKey(t.Id)) ||
                local.Values.Any(t => !t.LegalOrdinary || active.ContainsKey(t.Id) || archived.ContainsKey(t.Id) ||
                    extras[t.Id].Any(id => !TapeMarketRules.IsKnownTrait(id))))
                throw new InvalidOperationException("invalid theme catalog");
            themes = active;
            legacy = archived;
            street = local;
            upperExclusive = upper;
            streetForDisplay = display;
            streetExtras = extras;

            PrimaryDefinition ReadRow(ThemeRow r)
            {
                if (r.Edition != "ordinary" && r.Edition != "black") throw new InvalidOperationException("invalid theme scope");
                bool black = r.Edition == "black";
                var key = "theme." + r.Id + ".";
                var original = new PrimaryDefinition(r.Id, r.LabelZh, black, r.Level, r.FixedBase,
                    r.Min ?? 0, r.Max ?? 0, r.Step ?? 0);
                var row = r.Step.HasValue
                    ? new PrimaryDefinition(r.Id, r.LabelZh, black, r.Level, 0,
                        Balance.Int(key + "min", r.Min ?? 100, 100, 1000000, "题材浮动底价下限"),
                        Balance.Int(key + "max", r.Max ?? 500, 100, 1000000, "题材浮动底价上限"),
                        Balance.Int(key + "step", r.Step.Value, 1, 1000000, "题材浮动价格步进"))
                    : new PrimaryDefinition(r.Id, r.LabelZh, black,
                        black ? Balance.Int(key + "contraband_level", r.Level, 1, 3, "新生成黑超梦的违禁品等级") : r.Level,
                        Balance.Int(key + "base_price", r.FixedBase, 100, 1000000, "新录制或进货超梦的题材底价"),
                        0, 0, 0);
                if (!row.Valid())
                {
                    log?.Warning("Balance.cfg: inconsistent theme values for " + r.Id + "; using catalog defaults.");
                    row = original;
                }
                if (!row.Valid()) throw new InvalidOperationException("invalid theme row");
                return row;
            }
        }

        private sealed class DefinitionFile
        {
            public int SchemaVersion { get; set; }
            public ThemeRow[] PrimaryThemes { get; set; } = Array.Empty<ThemeRow>();
            public ThemeRow[] LegacyPrimaryThemes { get; set; } = Array.Empty<ThemeRow>();
            public ThemeRow[] StreetThemes { get; set; } = Array.Empty<ThemeRow>();
            public ThemeRow[] UpperActorThemes { get; set; } = Array.Empty<ThemeRow>();
            public ThemeRow[] LegacyStreetThemes { get; set; } = Array.Empty<ThemeRow>();
        }

        private sealed class ThemeRow
        {
            public string Id { get; set; } = "";
            public string LabelZh { get; set; } = "";
            public string Edition { get; set; } = "";
            public string[] AllowedExtras { get; set; } = Array.Empty<string>();
            public int Level { get; set; }
            public int FixedBase { get; set; }
            public int? Min { get; set; }
            public int? Max { get; set; }
            public int? Step { get; set; }
        }
    }
}
