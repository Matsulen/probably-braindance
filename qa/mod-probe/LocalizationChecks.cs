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
        var locales = new[] { "ja", "ru" };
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
        foreach (string key in jaStory)
            if (string.IsNullOrWhiteSpace(ja[key]) || string.IsNullOrWhiteSpace(ru[key]) ||
                !Parts(ja[key]).SequenceEqual(Parts(ru[key])))
                throw new InvalidDataException($"Missing or inconsistent story translation: {key}");
    }
}
