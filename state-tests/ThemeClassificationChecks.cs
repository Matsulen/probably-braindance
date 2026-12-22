using System.Text.Json;
using BraindanceExpansion;

internal static class ThemeClassificationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "confirmed-primary-themes.json")));
        var ids = doc.RootElement.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.Array)
            .SelectMany(p => p.Value.EnumerateArray())
            .Select(row => row.GetProperty("id").GetString()!)
            .ToArray();
        check(ids.Length == 89 && ids.All(id => ThemeClassification.ForTheme(id).Count != 0),
            "all active and archived theme IDs have a classification");
        var groups = ids.SelectMany(ThemeClassification.ForTheme).Distinct().ToArray();
        check(groups.Length == 11 && ids.All(id =>
        {
            var categories = ThemeClassification.ForTheme(id);
            return categories.Distinct().Count() == categories.Count;
        }), "eleven categories with no per-theme duplicates");
        check(ThemeClassification.ForTheme("racing").SequenceEqual(new[] { "competition", "thrill" }) &&
              ThemeClassification.ForTheme("food").SequenceEqual(new[] { "life" }) &&
              ThemeClassification.ForTheme("unknown-save-id").Count == 0 &&
              ThemeClassification.ForTheme("").Count == 0,
            "category overlap, old theme, and anonymous save fallback");
        check(ThemeClassification.ForTheme("tower-cleaning").Contains("lower") && ThemeClassification.ForTheme("furnace-shift").Contains("lower") && ThemeClassification.ForTheme("space-yacht").Contains("upper") && ThemeClassification.ForTheme("sky-banquet").Contains("upper") && !ThemeClassification.ForTheme("racing").Contains("upper"), "district experiences overlap by subject, including retired lower-district discs");
        var zh = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "zh.csv"));
        check(groups.All(id => zh.Count(line => line.StartsWith(ThemeClassification.Key(id) + ",")) == 1),
            "all categories have one Chinese localized name");
    }
}
