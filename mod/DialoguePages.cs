using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class DialoguePages
    {
        // Authored breaks are hard boundaries. Formatted theme lists can still grow
        // beyond a bubble. Keep bracketed titles intact and retain all spaces.
        private static readonly string[] Breaks = { "\r\n", "\n", "\r" };

        internal static string[] Split(string text) => SplitCore(text, false);
        internal static string[] SplitBuyerRequest(string text) => SplitCore(text, true);

        private static string[] SplitCore(string text, bool splitClauses)
        {
            var pages = new List<string>();
            foreach (string line in text.Split(Breaks, StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                int start = 0;
                while (start < line.Length)
                {
                    int end = PageEnd(line, start, splitClauses);
                    pages.Add(line.Substring(start, end - start));
                    start = end;
                }
            }
            return pages.ToArray();
        }

        // Use the authored Chinese phrasing. Prefer breaks between complete titles
        // or at clause punctuation outside a bracketed label.
        private static int PageEnd(string line, int start, bool splitClauses)
        {
            const int ordinaryChinesePage = 41;
            int length = line.Length - start;
            if (length <= ordinaryChinesePage) return line.Length;
            for (int i = start; i < line.Length; i++)
            {
                if (line[i] < '\u3400' || line[i] > '\u9fff') continue;
                int list = line.IndexOf("]、[", start, StringComparison.Ordinal);
                if (list < 0)
                {
                    if (!splitClauses) return line.Length;
                    bool inTitle = false;
                    int split = -1;
                    for (int k = start; k < line.Length - 1 && k < start + ordinaryChinesePage; k++)
                    {
                        char c = line[k];
                        if (c == '[') inTitle = true;
                        if (c == ']') inTitle = false;
                        if (!inTitle && k >= start + 10 && (c == '，' || c == '。' || c == '？' || c == '；'))
                            split = k + 1;
                    }
                    return split < 0 ? line.Length : split;
                }
                int question = line.IndexOf('？', start, list - start);
                if (question >= start && line.Length - question - 1 <= ordinaryChinesePage)
                    return question + 1;
                return list + 2;
            }
            return EnglishPageEnd(line, start);
        }

        // Prefer a whole sentence. Keep spaces and never force a break at
        // an arbitrary word just to fit the usual page length.
        private static int EnglishPageEnd(string line, int start)
        {
            const int target = 68;
            if (line.Length - start <= target) return line.Length;
            int sentence = start, clause = start;
            bool inTitle = false;
            for (int i = start; i < line.Length - 1; i++)
            {
                char c = line[i];
                if (c == '[') inTitle = true;
                if (c == ']') inTitle = false;
                int next = i + 2;
                if (inTitle || !char.IsWhiteSpace(line[i + 1]) || next - start < 12) continue;
                if (line.Length - next < 12) break;
                if (next - start > target && (sentence > start || clause > start)) break;
                if (c == '.' || c == '?' || c == '!') sentence = next;
                else if (c == ',' || c == ';' || c == ':') clause = next;
            }
            if (sentence > start) return sentence;
            return clause > start ? clause : line.Length;
        }

        // Return the tail for choices, continuations and completion callbacks.
        // Native choice targets themselves must keep their full plainText label.
        internal static Dialogue Append(this Dialogue first, string speaker, string text) =>
            AppendCore(first, speaker, text, Split(text));

        internal static Dialogue AppendBuyerRequest(this Dialogue first, string speaker, string text) =>
            AppendCore(first, speaker, text, SplitBuyerRequest(text));

        private static Dialogue AppendCore(Dialogue first, string speaker, string text, string[] pages)
        {
            if (pages.Length == 0) return first.SetText(speaker, text);
            var current = first.SetText(speaker, pages[0]);
            for (int i = 1; i < pages.Length; i++)
                current = current.NextDialogue().SetText(speaker, pages[i]);
            return current;
        }

        internal static Dialogue Line(string speaker, string text, Action end)
        {
            var first = new Dialogue();
            first.Append(speaker, text).SetEndAction(end);
            return first;
        }

        // Stock, counter space and payment can change before the speaker reaches
        // this line. Resolve once at display time, before creating any extra pages.
        internal static void ResolveOnStart(this Dialogue first, string speaker, string initial,
            Func<string> resolve, Action<Dialogue> finish)
        {
            bool started = false;
            first.SetText(speaker, initial);
            first.SetStartAction(() =>
            {
                if (started) return;
                started = true;
                finish(first.Append(speaker, resolve()));
            });
        }
    }
}
