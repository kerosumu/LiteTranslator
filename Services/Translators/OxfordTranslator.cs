using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class OxfordTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    private readonly GoogleTranslator _google;
    private const int MaxSenses = 6;

    private static readonly Regex HeadwordRegex = new(@"<h1[^>]*class=""[^""]*\bheadword\b[^""]*""[^>]*>(.*?)</h1>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex PosRegex = new(@"<span[^>]*class=""[^""]*\bpos\b[^""]*""[^>]*>(.*?)</span>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex PhonRegex = new(@"<span[^>]*class=""[^""]*\bphon\b[^""]*""[^>]*>(.*?)</span>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex Mp3SrcRegex = new(@"data-src-mp3=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CefrRegex = new(@"data-cefr=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OxLevelRegex = new(@"\b(ox3000|ox5000)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SenseBlockRegex = new(@"<li[^>]*class=""[^""]*\bsense\b[^""]*""[^>]*>(.*?)</li>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex DefRegex = new(@"<span[^>]*class=""[^""]*\bdef\b[^""]*""[^>]*>(.*?)</span>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex ExampleRegex = new(@"<span[^>]*class=""[^""]*\bx\b[^""]*""[^>]*>(.*?)</span>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);

    public string Name => "Oxford";

    public OxfordTranslator(HttpClient http, GoogleTranslator google)
    {
        _http = http;
        _google = google;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var slug = Regex.Replace(text.Trim().ToLowerInvariant(), @"\s+", "-");
        var webUrl = "https://www.oxfordlearnersdictionaries.com/definition/english/" + Uri.EscapeDataString(slug);

        if (TextNormalizer.CountWords(text) > 5)
        {
            return TranslationResult.Fail(
                Name,
                text,
                "牛津词典适用于单词或短语查词；整句翻译请切换 Google / DeepL / Gemini。",
                sw.ElapsedMilliseconds,
                webUrl: "https://www.oxfordlearnersdictionaries.com/search/english/?q=" + Uri.EscapeDataString(text));
        }

        try
        {
            string? html = await TryFetchHtmlAsync(webUrl, ct).ConfigureAwait(false);
            var parsed = html != null ? ParseOxfordHtml(html) : null;

            if (parsed == null || parsed.Senses.Count == 0)
            {
                var searchUrl = "https://www.oxfordlearnersdictionaries.com/search/english/?q=" + Uri.EscapeDataString(text.Trim());
                var searchHtml = await TryFetchHtmlAsync(searchUrl, ct).ConfigureAwait(false);
                if (searchHtml != null)
                {
                    parsed = ParseOxfordHtml(searchHtml);
                    webUrl = searchUrl;
                }
            }

            if (parsed == null || parsed.Senses.Count == 0)
            {
                return TranslationResult.Fail(
                    Name,
                    text,
                    "牛津词典未收录该词条，可尝试切换柯林斯词典、Google 或 Gemini 查询。",
                    sw.ElapsedMilliseconds,
                    webUrl: "https://www.oxfordlearnersdictionaries.com/search/english/?q=" + Uri.EscapeDataString(text.Trim()));
            }

            var englishDefs = parsed.Senses.Select(s => s.Definition).ToList();
            var zhDefs = await TranslateDefinitionsBatchAsync(_google, englishDefs, settings, ct).ConfigureAwait(false);

            var sb = new StringBuilder();
            for (int i = 0; i < parsed.Senses.Count; i++)
            {
                var sense = parsed.Senses[i];
                if (i > 0) sb.AppendLine();
                sb.AppendLine($"{i + 1}. {sense.Definition}");
                if (i < zhDefs.Count && !string.IsNullOrWhiteSpace(zhDefs[i]))
                {
                    sb.AppendLine($"   ↳ {zhDefs[i]}");
                }
                if (!string.IsNullOrWhiteSpace(sense.Example))
                {
                    sb.AppendLine($"   例：{sense.Example}");
                }
            }

            var headerParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(parsed.Headword))
                headerParts.Add(parsed.Headword);
            if (!string.IsNullOrWhiteSpace(parsed.Pos))
                headerParts.Add($"[{parsed.Pos}]");
            if (!string.IsNullOrWhiteSpace(parsed.LevelTag))
                headerParts.Add($"({parsed.LevelTag})");

            var ukPhonetic = TextNormalizer.FormatIpa(parsed.UkPhonetic);
            var usPhonetic = TextNormalizer.FormatIpa(parsed.UsPhonetic);
            if (string.IsNullOrWhiteSpace(ukPhonetic) && string.IsNullOrWhiteSpace(usPhonetic) &&
                !string.IsNullOrWhiteSpace(parsed.Phonetics))
            {
                headerParts.Add(parsed.Phonetics);
            }

            return new TranslationResult
            {
                EngineName = Name,
                SourceText = text,
                TranslatedText = sb.ToString().TrimEnd(),
                SourceLang = "en",
                Phonetic = string.Join("  ", headerParts),
                UkPhonetic = ukPhonetic,
                UsPhonetic = usPhonetic,
                UkAudioUrl = parsed.UkAudioUrl,
                UsAudioUrl = parsed.UsAudioUrl,
                ElapsedMs = sw.ElapsedMilliseconds,
                Success = true,
                WebFallbackUrl = webUrl
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return TranslationResult.Fail(Name, text, $"牛津词典查询失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private async Task<string?> TryFetchHtmlAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private sealed record OxfordSense(string Definition, string Example);
    private sealed record OxfordEntry(
        string Headword,
        string Pos,
        string Phonetics,
        string UkPhonetic,
        string UsPhonetic,
        string UkAudioUrl,
        string UsAudioUrl,
        string LevelTag,
        List<OxfordSense> Senses);

    private static OxfordEntry ParseOxfordHtml(string html)
    {
        var headword = CleanHtml(MatchGroup1(HeadwordRegex, html));
        var pos = CleanHtml(MatchGroup1(PosRegex, html));

        string ukPhonetic = string.Empty;
        string usPhonetic = string.Empty;
        string ukAudioUrl = string.Empty;
        string usAudioUrl = string.Empty;

        int brIdx = html.IndexOf("phons_br", StringComparison.OrdinalIgnoreCase);
        int naIdx = html.IndexOf("phons_n_am", StringComparison.OrdinalIgnoreCase);

        if (brIdx >= 0)
        {
            int brEnd = (naIdx > brIdx) ? Math.Min(naIdx, brIdx + 1200) : Math.Min(html.Length, brIdx + 1200);
            var brBlock = html.Substring(brIdx, brEnd - brIdx);
            ukAudioUrl = WebUtility.HtmlDecode(MatchGroup1(Mp3SrcRegex, brBlock)).Trim();
            ukPhonetic = CleanHtml(MatchGroup1(PhonRegex, brBlock));
        }

        if (naIdx >= 0)
        {
            int naEnd = Math.Min(html.Length, naIdx + 1200);
            var naBlock = html.Substring(naIdx, naEnd - naIdx);
            usAudioUrl = WebUtility.HtmlDecode(MatchGroup1(Mp3SrcRegex, naBlock)).Trim();
            usPhonetic = CleanHtml(MatchGroup1(PhonRegex, naBlock));
        }

        var phons = new List<string>();
        if (brIdx < 0 && naIdx < 0)
        {
            foreach (Match m in PhonRegex.Matches(html))
            {
                var p = CleanHtml(m.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(p) && !phons.Contains(p))
                {
                    phons.Add(p);
                    if (phons.Count >= 2) break;
                }
            }
        }

        string levelTag = string.Empty;
        var cefr = MatchGroup1(CefrRegex, html);
        if (!string.IsNullOrWhiteSpace(cefr))
        {
            levelTag = cefr.ToUpperInvariant();
        }
        else
        {
            var ox = OxLevelRegex.Match(html);
            if (ox.Success)
                levelTag = ox.Groups[1].Value.Equals("ox3000", StringComparison.OrdinalIgnoreCase) ? "Oxford 3000" : "Oxford 5000";
        }

        var senses = new List<OxfordSense>();
        foreach (Match sm in SenseBlockRegex.Matches(html))
        {
            var block = sm.Groups[1].Value;
            var def = CleanHtml(MatchGroup1(DefRegex, block));
            if (string.IsNullOrWhiteSpace(def)) continue;
            var ex = CleanHtml(MatchGroup1(ExampleRegex, block));
            senses.Add(new OxfordSense(def, ex));
            if (senses.Count >= MaxSenses) break;
        }

        if (senses.Count == 0)
        {
            foreach (Match dm in DefRegex.Matches(html))
            {
                var def = CleanHtml(dm.Groups[1].Value);
                if (string.IsNullOrWhiteSpace(def)) continue;
                senses.Add(new OxfordSense(def, string.Empty));
                if (senses.Count >= MaxSenses) break;
            }
        }

        return new OxfordEntry(headword, pos, string.Join(" / ", phons), ukPhonetic, usPhonetic, ukAudioUrl, usAudioUrl, levelTag, senses);
    }

    internal static async Task<List<string>> TranslateDefinitionsBatchAsync(
        GoogleTranslator google,
        List<string> englishDefs,
        AppSettings settings,
        CancellationToken ct)
    {
        var results = new List<string>(englishDefs.Count);
        if (englishDefs.Count == 0) return results;

        var cleanDefs = englishDefs
            .Select(d => MultiSpaceRegex.Replace(d.Replace('\r', ' ').Replace('\n', ' '), " ").Trim())
            .ToList();

        try
        {
            var joined = string.Join("\n", cleanDefs);
            var batchRes = await google.TranslateAsync(joined, settings, ct).ConfigureAwait(false);
            if (batchRes.Success && !string.IsNullOrWhiteSpace(batchRes.TranslatedText))
            {
                var lines = batchRes.TranslatedText
                    .Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => !string.IsNullOrEmpty(l))
                    .ToList();

                if (lines.Count == cleanDefs.Count)
                {
                    return lines;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall back to individual requests below.
        }

        foreach (var def in cleanDefs)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(def))
                {
                    results.Add(string.Empty);
                    continue;
                }
                var single = await google.TranslateAsync(def, settings, ct).ConfigureAwait(false);
                results.Add(single.Success ? single.TranslatedText.Trim() : string.Empty);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                results.Add(string.Empty);
            }
        }

        return results;
    }

    private static string MatchGroup1(Regex rx, string input)
    {
        var m = rx.Match(input);
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    private static string CleanHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var noTags = TagRegex.Replace(raw, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return MultiSpaceRegex.Replace(decoded, " ").Trim();
    }
}
