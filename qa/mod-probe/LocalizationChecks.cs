using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

internal static class LocalizationChecks
{
    private static readonly Regex Tokens = new(@"\{\d+(?:,[^}:]+)?(?::[^}]+)?\}|</?[A-Za-z][^>]*>|(?:\[\{\d+\}\])");
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static void Verify(Assembly game, string root)
    {
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var method = game.GetType("ModLoader")!.GetMethod("ParseCsvValue", Flags)!;
        var parse = method.CreateDelegate<Func<string, string>>();
        Dictionary<string, string> Load(string language)
        {
            var file = Path.Combine(root, "Localization", language + ".csv");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(file, Utf8))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
                int delimiter = line.IndexOf(',');
                if (delimiter < 1) throw new InvalidDataException($"Invalid localization row in {language}: {line}");
                string key = line[..delimiter].Trim();
                string value = parse(line[(delimiter + 1)..]);
                if (key.Length == 0 || !values.TryAdd(key, value))
                    throw new InvalidDataException($"Empty or duplicate key {language}:{key}");
            }
            return values;
        }

        var en = Load("en");
        var zh = Load("zh");
        bool Story(string key) => key.StartsWith("story_sv_", StringComparison.Ordinal);
        string[] Parts(string value) => Tokens.Matches(value).Select(m => m.Value).Order(StringComparer.Ordinal).ToArray();
        // Older release packages used this same probe without Japanese or Russian.
        // Keep those packages probeable when neither new file exists.
        var locales = new[] { "ja", "ru" }.Concat(new[] { "es", "pl" }
            .Where(locale => File.Exists(Path.Combine(root, "Localization", locale + ".csv")))).ToArray();
        if (!locales.Any(loc => File.Exists(Path.Combine(root, "Localization", loc + ".csv")))) return;
        foreach (string locale in locales)
        {
            var translations = Load(locale);
            var expected = en.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            foreach (var entry in zh) expected.TryAdd(entry.Key, entry.Value);
            var missing = expected.Keys.Except(translations.Keys).ToArray();
            var stray = translations.Keys.Except(expected.Keys).Where(key => !Story(key)).ToArray();
            if (missing.Length != 0 || stray.Length != 0)
                throw new InvalidDataException($"{locale}: missing [{string.Join(", ", missing)}], extra [{string.Join(", ", stray)}]");
            foreach (var (key, source) in expected)
            {
                string translated = translations[key];
                if (source.Length != 0 && string.IsNullOrWhiteSpace(translated))
                    throw new InvalidDataException($"{locale}:{key}: blank translation");
                if (!Parts(source).SequenceEqual(Parts(translated)) && (!zh.TryGetValue(key, out var alternative) ||
                    !Parts(alternative).SequenceEqual(Parts(translated))))
                    throw new InvalidDataException($"{locale}:{key}: placeholder or markup mismatch");
                var format = CompositeFormat.Parse(translated);
                if (format.MinimumArgumentCount != 0)
                    _ = string.Format(null, format, Enumerable.Repeat<object>("TEST", format.MinimumArgumentCount).ToArray());
            }

            foreach (var key in translations.Keys.Where(Story))
                _ = CompositeFormat.Parse(translations[key]);
            Console.WriteLine($"{locale}: parsed {translations.Count} strings via the game's CSV decoder");
        }
        var ja = Load("ja");
        var ru = Load("ru");
        var jaStory = ja.Keys.Where(Story).ToHashSet();
        var ruStory = ru.Keys.Where(Story).ToHashSet();
        if (jaStory.Count == 0 || !jaStory.SetEquals(ruStory))
            throw new InvalidDataException("Japanese and Russian story keys differ");
        foreach (var locale in locales.Where(language => language is "es" or "pl"))
        {
            var translated = Load(locale);
            if (!jaStory.SetEquals(translated.Keys.Where(Story))) throw new InvalidDataException($"{locale} story keys differ");
            foreach (string key in jaStory)
                if (string.IsNullOrWhiteSpace(translated[key]) || !Parts(ja[key]).SequenceEqual(Parts(translated[key])))
                    throw new InvalidDataException($"{locale} story placeholder mismatch: {key}");
        }
        foreach (string key in jaStory)
            if (string.IsNullOrWhiteSpace(ja[key]) || string.IsNullOrWhiteSpace(ru[key]) ||
                !Parts(ja[key]).SequenceEqual(Parts(ru[key])))
                throw new InvalidDataException($"Missing or inconsistent story translation: {key}");
    }
    // Test the same resolver that L calls after reading the game's selected locale.
    internal static void VerifyStoryResolver(Assembly game, Assembly mod, string root)
    {
        if (!File.Exists(Path.Combine(root, "Localization", "es.csv"))) return;
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var parse = game.GetType("ModLoader")!.GetMethod("ParseCsvValue", Flags)!.CreateDelegate<Func<string, string>>();
        var loadedType = game.GetType("LoadedMod")!;
        var loaded = Activator.CreateInstance(loadedType)!;
        var manifest = Activator.CreateInstance(game.GetType("ModManifest")!)!;
        manifest.GetType().GetField("ID")!.SetValue(manifest, "braindance_expansion");
        loadedType.GetField("Manifest")!.SetValue(loaded, manifest);
        var tables = new Dictionary<string, Dictionary<string, string>>();
        foreach (var language in new[] { "zh", "en", "ja", "ru", "es", "pl" }.Where(language =>
            File.Exists(Path.Combine(root, "Localization", language + ".csv"))))
            tables[language] = File.ReadLines(Path.Combine(root, "Localization", language + ".csv"), Utf8)
                .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
                .Select(line => line.Split(',', 2)).ToDictionary(row => row[0].Trim(), row => parse(row[1]));
        loadedType.GetField("Localization")!.SetValue(loaded, tables);
        var modsField = game.GetType("ModLoader")!.GetField("mods", Flags)!;
        var mods = (IList)modsField.GetValue(null)!;
        mods.Add(loaded);
        try
        {
            var resolve = mod.GetType("BraindanceExpansion.SurplusValueText")!.GetMethod("ForLocale", Flags)!;
            string Get(string locale, string key, params object[] args) => (string)resolve.Invoke(null, new object[] { locale, key, args })!;
            int count = 0;
            foreach (var language in tables.Keys.Where(language => language is not ("zh" or "en")))
                foreach (var (key, value) in tables[language].Where(pair => pair.Key.StartsWith("story_sv_")))
                {
                    var args = Enumerable.Repeat<object>(123, CompositeFormat.Parse(value).MinimumArgumentCount).ToArray();
                    var expected = args.Length == 0 ? value : string.Format(value, args);
                    if (Get(language, key[9..], args) != expected) throw new InvalidDataException($"Story resolver mismatch: {language}:{key}");
                    count++;
                }
            // An arbitrary new language needs only a loaded CSV table, no DLL change.
            tables["fr"] = new() { ["story_sv_mia"] = "Mia FR", ["story_sv_sv_rec_quote"] = "{0} : {1} crédits" };
            tables["ko"] = new() { ["story_sv_mia"] = "미아" };
            if (Get("fr", "mia") != "Mia FR" || Get("fr", "sv_rec_quote", "Test", 42) != "Test : 42 crédits" || Get("ko", "mia") != "미아" || Get("fr", "resident") != Get("en", "resident") || Get("xx", "resident") != Get("en", "resident") || Get("zh", "mia") != "米娅" || Get("en", "mia") != "Mia")
                throw new InvalidDataException("Community locale or default story fallback failed");
            tables["fr"]["story_sv_sv_rec_quote"] = "{99}";
            tables["fr"]["story_sv_mia"] = " ";
            if (Get("fr", "sv_rec_quote", "Test", 42) != Get("en", "sv_rec_quote", "Test", 42) || Get("fr", "mia") != Get("en", "mia"))
                throw new InvalidDataException("Invalid community translation fallback failed");
            Console.WriteLine($"Story resolver: {count} existing text entries plus 9 community/fallback checks passed");
        }
        finally { mods.Remove(loaded); }
    }
}
