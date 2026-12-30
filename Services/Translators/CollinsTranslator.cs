using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class CollinsTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    private readonly GoogleTranslator _google;
    private const int MaxSenses = 6;

    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex CjkSplitRegex = new(@"\s*(?=(?:\([^\)]*[\u4e00-\u9fff]|[\u4e00-\u9fff]))", RegexOptions.Compiled);
    private static readonly Regex HasCjkRegex = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    public string Name => "Collins";

    public CollinsTranslator(HttpClient http, GoogleTranslator google)
    {
        _http = http;
        _google = google;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var webUrl = "https://www.collinsdictionary.com/dictionary/english/" + Uri.EscapeDataString(text.Trim().ToLowerInvariant());

        if (TextNormalizer.CountWords(text) > 5)
        {
            return TranslationResult.Fail(
                Name,
                text,
                "柯林斯词典适用于单词或短语查词；整句翻译请切换 Google / DeepL / Gemini。",
                sw.ElapsedMilliseconds,
                webUrl: webUrl);
        }

        try
        {
            var apiUrl = "https://dict.youdao.com/jsonapi?q=" + Uri.EscapeDataString(text.Trim());
            using var resp = await _http.GetAsync(apiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return TranslationResult.Fail(Name, text, $"柯林斯词典请求失败 (HTTP {(int)resp.StatusCode})。", sw.ElapsedMilliseconds, webUrl: webUrl);
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("collins", out var collinsObj) ||
                !collinsObj.TryGetProperty("collins_entries", out var entriesArr) ||
                entriesArr.ValueKind != JsonValueKind.Array ||
                entriesArr.GetArrayLength() == 0)
            {
                return TranslationResult.Fail(
                    Name,
                    text,
                    "柯林斯词典未收录该词条，可切换牛津词典、Google 或 Gemini 查询。",
                    sw.ElapsedMilliseconds,
                    webUrl: webUrl);
            }

            var ce = entriesArr[0];
            var headword = GetString(ce, "headword");
            var phonetic = GetString(ce, "phonetic");
            var starStr = FormatStars(GetStringOrNumber(ce, "star"));

            var senses = new List<CollinsSense>();
            if (ce.TryGetProperty("entries", out var entriesObj) &&
                entriesObj.TryGetProperty("entry", out var entryArr) &&
                entryArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entryArr.EnumerateArray())
                {
                    if (!entry.TryGetProperty("tran_entry", out var tranArr) || tranArr.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var te in tranArr.EnumerateArray())
                    {
                        string posLabel = string.Empty;
                        if (te.TryGetProperty("pos_entry", out var posObj) && posObj.ValueKind == JsonValueKind.Object)
                        {
                            var p = GetString(posObj, "pos");
                            var tips = GetString(posObj, "pos_tips");
                            posLabel = $"{p} {tips}".Trim();
                        }

                        var rawTran = CleanHtml(GetString(te, "tran"));
                        if (string.IsNullOrWhiteSpace(rawTran)) continue;

                        var (engDef, zhGloss) = SplitEnglishAndChinese(rawTran);

                        string engEx = string.Empty;
                        string zhEx = string.Empty;
                        if (te.TryGetProperty("exam_sents", out var esObj) &&
                            esObj.ValueKind == JsonValueKind.Object &&
                            esObj.TryGetProperty("sent", out var sentArr) &&
                            sentArr.ValueKind == JsonValueKind.Array &&
                            sentArr.GetArrayLength() > 0)
                        {
                            var s0 = sentArr[0];
                            engEx = CleanHtml(GetString(s0, "eng_sent"));
                            zhEx = CleanHtml(GetString(s0, "chn_sent"));
                        }

                        senses.Add(new CollinsSense(posLabel, engDef, zhGloss, engEx, zhEx));
                        if (senses.Count >= MaxSenses) break;
                    }
                    if (senses.Count >= MaxSenses) break;
                }
            }

            if (senses.Count == 0)
            {
                return TranslationResult.Fail(
                    Name,
                    text,
                    "柯林斯词典未收录该词条，可切换牛津词典、Google 或 Gemini 查询。",
                    sw.ElapsedMilliseconds,
                    webUrl: webUrl);
            }

            // Translate every English COBUILD definition into Chinese right below it.
            var engIndices = new List<int>();
            var engDefsToTranslate = new List<string>();
            for (int i = 0; i < senses.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(senses[i].EnglishDef))
                {
                    engIndices.Add(i);
                    engDefsToTranslate.Add(senses[i].EnglishDef);
                }
            }

            var translatedDefs = engDefsToTranslate.Count > 0
                ? await OxfordTranslator.TranslateDefinitionsBatchAsync(_google, engDefsToTranslate, settings, ct).ConfigureAwait(false)
                : new List<string>();

            var zhDefMap = new Dictionary<int, string>();
            for (int k = 0; k < engIndices.Count && k < translatedDefs.Count; k++)
            {
                zhDefMap[engIndices[k]] = translatedDefs[k];
            }

            var sb = new StringBuilder();
            for (int i = 0; i < senses.Count; i++)
            {
                var s = senses[i];
                if (i > 0) sb.AppendLine();

                var header = new StringBuilder($"{i + 1}. ");
                if (!string.IsNullOrWhiteSpace(s.PosLabel))
                    header.Append($"[{s.PosLabel}] ");
                if (!string.IsNullOrWhiteSpace(s.ZhGloss))
                    header.Append(s.ZhGloss);
                sb.AppendLine(header.ToString().TrimEnd());

                if (!string.IsNullOrWhiteSpace(s.EnglishDef))
                {
                    sb.AppendLine($"   {s.EnglishDef}");
                    if (zhDefMap.TryGetValue(i, out var zhLine) && !string.IsNullOrWhiteSpace(zhLine))
                    {
                        sb.AppendLine($"   ↳ {zhLine}");
                    }
                }

                if (!string.IsNullOrWhiteSpace(s.EngExample))
                {
                    sb.AppendLine($"   例：{s.EngExample}");
                    if (!string.IsNullOrWhiteSpace(s.ZhExample))
                        sb.AppendLine($"   译：{s.ZhExample}");
                }
            }

            var ydPron = PronunciationService.ExtractYoudaoPhonetics(root, text.Trim());
            var ukPhonetic = ydPron.UkPhonetic;
            var usPhonetic = ydPron.UsPhonetic;
            if (string.IsNullOrWhiteSpace(ukPhonetic) && string.IsNullOrWhiteSpace(usPhonetic) &&
                !string.IsNullOrWhiteSpace(phonetic))
            {
                var formatted = TextNormalizer.FormatIpa(phonetic);
                ukPhonetic = formatted;
                usPhonetic = formatted;
            }

            var topParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(headword)) topParts.Add(headword);
            if (string.IsNullOrWhiteSpace(ukPhonetic) && string.IsNullOrWhiteSpace(usPhonetic) &&
                !string.IsNullOrWhiteSpace(phonetic))
            {
                topParts.Add($"/{phonetic}/");
            }
            if (!string.IsNullOrWhiteSpace(starStr)) topParts.Add(starStr);

            return new TranslationResult
            {
                EngineName = Name,
                SourceText = text,
                TranslatedText = sb.ToString().TrimEnd(),
                SourceLang = "en",
                Phonetic = string.Join("  ", topParts),
                UkPhonetic = ukPhonetic,
                UsPhonetic = usPhonetic,
                UkAudioUrl = ydPron.UkAudioUrl,
                UsAudioUrl = ydPron.UsAudioUrl,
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
            return TranslationResult.Fail(Name, text, $"柯林斯词典查询失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private sealed record CollinsSense(string PosLabel, string EnglishDef, string ZhGloss, string EngExample, string ZhExample);

    private static (string EnglishDef, string ZhGloss) SplitEnglishAndChinese(string rawTran)
    {
        if (!HasCjkRegex.IsMatch(rawTran))
            return (rawTran, string.Empty);

        var m = CjkSplitRegex.Match(rawTran);
        if (m.Success && m.Index > 0)
        {
            var eng = rawTran.Substring(0, m.Index).Trim();
            var zh = rawTran.Substring(m.Index).Trim();
            if (!string.IsNullOrWhiteSpace(eng))
                return (eng, zh);
        }

        // If the entire text starts with Chinese, treat it as Chinese gloss.
        return (string.Empty, rawTran);
    }

    private static string FormatStars(string starRaw)
    {
        if (!int.TryParse(starRaw, out int stars) || stars <= 0)
            return string.Empty;
        if (stars > 5) stars = 5;
        return new string('★', stars) + new string('☆', 5 - stars);
    }

    private static string GetString(JsonElement obj, string prop)
    {
        return obj.ValueKind == JsonValueKind.Object &&
               obj.TryGetProperty(prop, out var val) &&
               val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string GetStringOrNumber(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var val))
            return string.Empty;
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString() ?? string.Empty,
            JsonValueKind.Number => val.GetRawText(),
            _ => string.Empty
        };
    }

    private static string CleanHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var noTags = TagRegex.Replace(raw, string.Empty);
        var decoded = WebUtility.HtmlDecode(noTags);
        return MultiSpaceRegex.Replace(decoded, " ").Trim();
    }
}
