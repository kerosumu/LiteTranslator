using System;
using System.Text.RegularExpressions;

namespace LiteTranslator.Services;

public static class TextNormalizer
{
    public const int MaxLength = 3000;

    private static readonly Regex HyphenLineBreak = new(@"([A-Za-z])-\r?\n([A-Za-z])", RegexOptions.Compiled);
    private static readonly Regex MultiNewline = new(@"(\r?\n[ \t]*){2,}", RegexOptions.Compiled);
    private static readonly Regex SingleNewline = new(@"[ \t]*\r?\n[ \t]*", RegexOptions.Compiled);
    private static readonly Regex MultiSpace = new(@"[ \t]{2,}", RegexOptions.Compiled);
    private static readonly Regex SingleEnglishWordRegex = new(@"^[A-Za-z][A-Za-z\-']{0,35}$", RegexOptions.Compiled);
    private static readonly Regex CjkOrAsianRegex = new(@"[\u4e00-\u9fff\u3040-\u30ff\uac00-\ud7af]", RegexOptions.Compiled);
    private static readonly char[] OuterWrapperChars =
    {
        '\'', '"', '(', ')', '[', ']', '{', '}',
        '\u201c', '\u201d', '\u2018', '\u2019', '<', '>'
    };
    private static readonly char[] EdgePunctuation =
    {
        '.', ',', '!', '?', ';', ':', '\'', '"', '(', ')', '[', ']', '{', '}',
        '\u201c', '\u201d', '\u2018', '\u2019', '<', '>', '\u2014', '\u2013', '-'
    };
    private static readonly char[] SentenceEndChars = { '.', '!', '?', ';' };

    public static string Normalize(string? raw, bool mergePdfLineBreaks = true)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var s = raw.Trim();

        if (mergePdfLineBreaks)
        {
            const string paraPlaceholder = "\u0000PARA\u0000";
            s = HyphenLineBreak.Replace(s, "$1$2");
            s = MultiNewline.Replace(s, paraPlaceholder);
            s = SingleNewline.Replace(s, " ");
            s = s.Replace(paraPlaceholder, "\n\n");
            s = MultiSpace.Replace(s, " ");
        }
        else
        {
            s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        s = s.Trim();
        if (s.Length > MaxLength)
            s = s.Substring(0, MaxLength);

        return s;
    }

    public static bool IsSingleEnglishWord(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return SingleEnglishWordRegex.IsMatch(text.Trim());
    }

    public static int CountWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        return text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public static string TrimWordLookupEdges(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        return MultiSpace.Replace(text.Replace('\r', ' ').Replace('\n', ' ').Trim(), " ")
            .Trim(EdgePunctuation)
            .Trim();
    }

    public static string ExtractEnglishForPronunciation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        const int maxPronounceLength = 1500;
        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        const string paraPlaceholder = "\u0000PARA\u0000";
        text = MultiNewline.Replace(text, paraPlaceholder);
        text = SingleNewline.Replace(text, " ");
        text = MultiSpace.Replace(text, " ");
        text = text.Replace(paraPlaceholder, "\n");
        var cleaned = text.Trim().Trim(OuterWrapperChars).Trim();
        if (string.IsNullOrEmpty(cleaned))
            return string.Empty;

        if (cleaned.Length > maxPronounceLength)
        {
            var slice = cleaned.Substring(0, maxPronounceLength);
            int cut = slice.LastIndexOfAny(SentenceEndChars);
            if (cut >= maxPronounceLength / 2)
                cleaned = slice.Substring(0, cut + 1).Trim();
            else
            {
                int spaceCut = slice.LastIndexOf(' ');
                cleaned = (spaceCut > 0 ? slice.Substring(0, spaceCut) : slice).Trim();
            }
        }

        if (CjkOrAsianRegex.IsMatch(cleaned))
            return string.Empty;

        int asciiLetters = 0;
        int totalLetters = 0;
        foreach (char c in cleaned)
        {
            if (char.IsLetter(c))
            {
                totalLetters++;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                    asciiLetters++;
            }
        }

        if (asciiLetters == 0 || totalLetters == 0)
            return string.Empty;

        if (asciiLetters * 2 < totalLetters)
            return string.Empty;

        return cleaned;
    }

    public static List<string> SplitTextForTts(string? text, int maxChunkLength = 180)
    {
        var chunks = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return chunks;

        if (maxChunkLength < 20)
            maxChunkLength = 20;

        // Normalize paragraph breaks into ". " when no terminator precedes them, single newlines into spaces.
        var paragraphs = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var sb = new System.Text.StringBuilder();
        foreach (var p in paragraphs)
        {
            var trimmed = MultiSpace.Replace(p.Trim(), " ");
            if (string.IsNullOrEmpty(trimmed)) continue;

            if (sb.Length > 0)
            {
                char last = sb[sb.Length - 1];
                if (last != '.' && last != '!' && last != '?' && last != ';' && last != ':')
                    sb.Append('.');
                sb.Append(' ');
            }
            sb.Append(trimmed);
        }

        var remaining = MultiSpace.Replace(sb.ToString(), " ").Trim();
        while (!string.IsNullOrEmpty(remaining))
        {
            if (remaining.Length <= maxChunkLength)
            {
                AddIfSpeakable(chunks, remaining);
                break;
            }

            string window = remaining.Substring(0, maxChunkLength);
            int splitIdx = FindBestTtsSplitIndex(window, maxChunkLength);

            string piece;
            if (splitIdx > 0 && splitIdx <= window.Length)
            {
                piece = remaining.Substring(0, splitIdx).Trim();
                remaining = remaining.Substring(splitIdx).Trim();
            }
            else
            {
                piece = window.Trim();
                remaining = remaining.Substring(window.Length).Trim();
            }

            AddIfSpeakable(chunks, piece);
        }

        return chunks;
    }

    private static int FindBestTtsSplitIndex(string window, int maxChunkLength)
    {
        // 1. Prefer last sentence terminator followed by space (or at end of window).
        string[] sentenceDelims = { ". ", "! ", "? ", "; " };
        int bestSentence = -1;
        foreach (var d in sentenceDelims)
        {
            int idx = window.LastIndexOf(d, StringComparison.Ordinal);
            if (idx >= 0 && idx + 1 > bestSentence)
                bestSentence = idx + 1;
        }
        if (bestSentence >= maxChunkLength / 4)
            return bestSentence;

        // 2. Otherwise clause delimiter.
        string[] clauseDelims = { ", ", ": ", " - ", " \u2014 ", " \u2013 " };
        int bestClause = -1;
        foreach (var d in clauseDelims)
        {
            int idx = window.LastIndexOf(d, StringComparison.Ordinal);
            if (idx >= 0)
            {
                int end = idx + d.Length;
                if (end > bestClause)
                    bestClause = end;
            }
        }
        if (bestClause >= maxChunkLength / 3)
            return bestClause;

        // 3. Otherwise last whitespace.
        int lastSpace = window.LastIndexOf(' ');
        if (lastSpace > 0)
            return lastSpace;

        // 4. Hard split.
        return maxChunkLength;
    }

    private static void AddIfSpeakable(List<string> chunks, string rawChunk)
    {
        var c = rawChunk.Trim();
        if (string.IsNullOrEmpty(c)) return;
        foreach (char ch in c)
        {
            if (char.IsLetterOrDigit(ch))
            {
                chunks.Add(c);
                return;
            }
        }
    }

    public static string FormatIpa(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Trim().Trim('/', '[', ']').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return string.Empty;

        return "/" + trimmed + "/";
    }
}
