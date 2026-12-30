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

public sealed class YoudaoTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex TranslateResultUlRegex = new(@"<ul[^>]*id=""translateResult""[^>]*>(.*?)</ul>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex LiRegex = new(@"<li[^>]*>(.*?)</li>", RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

    public string Name => "Youdao";

    public YoudaoTranslator(HttpClient http)
    {
        _http = http;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var trimmed = text.Trim();
        var webUrl = TextNormalizer.CountWords(trimmed) <= 5
            ? "https://dict.youdao.com/result?word=" + Uri.EscapeDataString(trimmed) + "&lang=en"
            : "https://fanyi.youdao.com/";

        try
        {
            var primary = await TryJsonApiAsync(trimmed, sw, webUrl, ct).ConfigureAwait(false);
            if (primary != null)
            {
                primary.ElapsedMs = sw.ElapsedMilliseconds;
                return primary;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall through to mobile web translation fallback.
        }

        try
        {
            var fallback = await TryMobileWebFallbackAsync(trimmed, sw, webUrl, ct).ConfigureAwait(false);
            if (fallback != null)
            {
                fallback.ElapsedMs = sw.ElapsedMilliseconds;
                return fallback;
            }

            return TranslationResult.Fail(Name, text, "有道未返回有效译文，可切换 Google 或百度重试。", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return TranslationResult.Fail(Name, text, $"有道翻译请求失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private async Task<TranslationResult?> TryJsonApiAsync(string text, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["q"] = text,
            ["le"] = "en",
            ["t"] = "1",
            ["client"] = "web",
            ["keyfrom"] = "webdict"
        });

        using var resp = await _http.PostAsync("https://dict.youdao.com/jsonapi_s?doctype=json&jsonversion=4", form, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        var rawBytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var json = Encoding.UTF8.GetString(rawBytes);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        string sourceLang = "auto";
        if (root.TryGetProperty("meta", out var metaObj) && metaObj.ValueKind == JsonValueKind.Object)
        {
            var metaLang = GetString(metaObj, "le");
            if (string.IsNullOrWhiteSpace(metaLang))
                metaLang = GetString(metaObj, "lang");
            if (!string.IsNullOrWhiteSpace(metaLang))
                sourceLang = metaLang;
        }

        // 1. Dictionary entry (words / short phrases)
        if (root.TryGetProperty("ec", out var ecObj) &&
            ecObj.ValueKind == JsonValueKind.Object &&
            ecObj.TryGetProperty("word", out var wordProp) &&
            ((wordProp.ValueKind == JsonValueKind.Array && wordProp.GetArrayLength() > 0) ||
             wordProp.ValueKind == JsonValueKind.Object))
        {
            var w0 = wordProp.ValueKind == JsonValueKind.Array ? wordProp[0] : wordProp;
            var pron = PronunciationService.ExtractYoudaoPhonetics(root, text);

            var defs = new List<string>();
            if (w0.TryGetProperty("trs", out var trsArr) && trsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var trWrap in trsArr.EnumerateArray())
                {
                    var line = ExtractTrLine(trWrap);
                    if (!string.IsNullOrWhiteSpace(line))
                        defs.Add(line);
                }
            }

            if (defs.Count == 0)
            {
                defs.AddRange(ExtractWebTranslations(root));
            }

            if (defs.Count > 0)
            {
                var headword = ExtractTextOrLi(w0, "return-phrase");
                if (string.IsNullOrWhiteSpace(headword)) headword = text;

                var exams = new List<string>();
                if (ecObj.TryGetProperty("exam_type", out var examArr) && examArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var exItem in examArr.EnumerateArray())
                    {
                        if (exItem.ValueKind == JsonValueKind.String)
                        {
                            var tag = exItem.GetString();
                            if (!string.IsNullOrWhiteSpace(tag))
                                exams.Add(tag.Trim());
                        }
                        if (exams.Count >= 5) break;
                    }
                }

                var headerParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(headword)) headerParts.Add(headword);
                if (exams.Count > 0) headerParts.Add($"[{string.Join("/", exams)}]");

                var dictEntries = new List<string>();

                // Word forms (复数 / 过去式 / 现在分词...)
                if (w0.TryGetProperty("wfs", out var wfsArr) && wfsArr.ValueKind == JsonValueKind.Array)
                {
                    var wfParts = new List<string>();
                    foreach (var wfWrap in wfsArr.EnumerateArray())
                    {
                        if (wfWrap.ValueKind != JsonValueKind.Object || !wfWrap.TryGetProperty("wf", out var wfObj) || wfObj.ValueKind != JsonValueKind.Object)
                            continue;
                        var n = GetString(wfObj, "name");
                        var v = GetString(wfObj, "value");
                        if (!string.IsNullOrWhiteSpace(n) && !string.IsNullOrWhiteSpace(v))
                            wfParts.Add($"{n} {v}");
                    }
                    if (wfParts.Count > 0)
                        dictEntries.Add("词形：" + string.Join(" · ", wfParts));
                }

                // Common phrases (up to 3)
                if (root.TryGetProperty("phrs", out var phrsRoot) &&
                    phrsRoot.ValueKind == JsonValueKind.Object &&
                    phrsRoot.TryGetProperty("phrs", out var phrsArr) &&
                    phrsArr.ValueKind == JsonValueKind.Array)
                {
                    int addedPhrs = 0;
                    foreach (var pItem in phrsArr.EnumerateArray())
                    {
                        if (pItem.ValueKind != JsonValueKind.Object) continue;

                        string hw;
                        string gloss = string.Empty;
                        if (pItem.TryGetProperty("phr", out var phrObj) && phrObj.ValueKind == JsonValueKind.Object)
                        {
                            hw = ExtractTextOrLi(phrObj, "headword");
                            if (phrObj.TryGetProperty("trs", out var ptrs) && ptrs.ValueKind == JsonValueKind.Array && ptrs.GetArrayLength() > 0)
                            {
                                var tr0 = ptrs[0];
                                if (tr0.ValueKind == JsonValueKind.Object && tr0.TryGetProperty("tr", out var trObj))
                                    gloss = ExtractLiObject(trObj);
                            }
                        }
                        else
                        {
                            hw = ExtractTextOrLi(pItem, "headword");
                            gloss = CleanHtml(GetString(pItem, "translation"));
                        }

                        if (!string.IsNullOrWhiteSpace(hw) && !string.IsNullOrWhiteSpace(gloss))
                        {
                            dictEntries.Add($"词组：{hw} — {gloss}");
                            addedPhrs++;
                            if (addedPhrs >= 3) break;
                        }
                    }
                }

                // One bilingual example sentence
                if (root.TryGetProperty("blng_sents_part", out var blngObj) &&
                    blngObj.ValueKind == JsonValueKind.Object &&
                    blngObj.TryGetProperty("sentence-pair", out var pairArr) &&
                    pairArr.ValueKind == JsonValueKind.Array &&
                    pairArr.GetArrayLength() > 0)
                {
                    var s0 = pairArr[0];
                    var eng = CleanHtml(GetString(s0, "sentence"));
                    var zh = CleanHtml(GetString(s0, "sentence-translation"));
                    if (!string.IsNullOrWhiteSpace(eng))
                    {
                        dictEntries.Add($"例：{eng}");
                        if (!string.IsNullOrWhiteSpace(zh))
                            dictEntries.Add($"译：{zh}");
                    }
                }

                return new TranslationResult
                {
                    EngineName = Name,
                    SourceText = text,
                    TranslatedText = string.Join("\n", defs),
                    SourceLang = sourceLang,
                    Phonetic = string.Join("  ", headerParts),
                    UkPhonetic = pron.UkPhonetic,
                    UsPhonetic = pron.UsPhonetic,
                    UkAudioUrl = pron.UkAudioUrl,
                    UsAudioUrl = pron.UsAudioUrl,
                    DictEntries = dictEntries,
                    ElapsedMs = sw.ElapsedMilliseconds,
                    Success = true,
                    WebFallbackUrl = webUrl
                };
            }
        }

        // 2. Machine translation (sentences / paragraphs)
        if (root.TryGetProperty("fanyi", out var fanyiObj) && fanyiObj.ValueKind == JsonValueKind.Object)
        {
            var tran = GetString(fanyiObj, "tran").Trim();
            if (!string.IsNullOrWhiteSpace(tran))
            {
                return new TranslationResult
                {
                    EngineName = Name,
                    SourceText = text,
                    TranslatedText = tran,
                    SourceLang = sourceLang,
                    ElapsedMs = sw.ElapsedMilliseconds,
                    Success = true,
                    WebFallbackUrl = webUrl
                };
            }
        }

        // 3. Web translations fallback for uncommon terms
        var webDefs = ExtractWebTranslations(root);
        if (webDefs.Count > 0)
        {
            return new TranslationResult
            {
                EngineName = Name,
                SourceText = text,
                TranslatedText = string.Join("；", webDefs),
                SourceLang = sourceLang,
                ElapsedMs = sw.ElapsedMilliseconds,
                Success = true,
                WebFallbackUrl = webUrl
            };
        }

        return null;
    }

    private async Task<TranslationResult?> TryMobileWebFallbackAsync(string text, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["inputtext"] = text,
            ["type"] = "AUTO"
        });

        using var resp = await _http.PostAsync("https://m.youdao.com/translate", form, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        var rawBytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var html = Encoding.UTF8.GetString(rawBytes);

        var ulMatch = TranslateResultUlRegex.Match(html);
        if (!ulMatch.Success) return null;

        var lines = new List<string>();
        foreach (Match li in LiRegex.Matches(ulMatch.Groups[1].Value))
        {
            var cleaned = CleanHtml(li.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(cleaned))
                lines.Add(cleaned);
        }

        if (lines.Count == 0) return null;

        return new TranslationResult
        {
            EngineName = Name,
            SourceText = text,
            TranslatedText = string.Join("\n", lines),
            SourceLang = "auto",
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = true,
            WebFallbackUrl = webUrl
        };
    }

    private static string ExtractTrLine(JsonElement trWrap)
    {
        if (trWrap.ValueKind != JsonValueKind.Object) return string.Empty;

        // jsonapi_s (jsonversion=4) flat shape: { "pos": "n.", "tran": "..." }
        var tran = CleanHtml(GetString(trWrap, "tran"));
        if (!string.IsNullOrWhiteSpace(tran))
        {
            var pos = CleanHtml(GetString(trWrap, "pos"));
            return string.IsNullOrWhiteSpace(pos) ? tran : $"{pos} {tran}";
        }

        // Legacy jsonapi nested shape: { "tr": [{ "l": { "i": ["..."] } }] }
        if (!trWrap.TryGetProperty("tr", out var trArr) || trArr.ValueKind != JsonValueKind.Array || trArr.GetArrayLength() == 0)
            return string.Empty;
        return ExtractLiObject(trArr[0]);
    }

    private static string ExtractTextOrLi(JsonElement parent, string propName)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(propName, out var obj))
            return string.Empty;
        if (obj.ValueKind == JsonValueKind.String)
            return CleanHtml(obj.GetString() ?? string.Empty);
        return ExtractLiObject(obj);
    }

    private static string ExtractLiObject(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("l", out var lObj) || lObj.ValueKind != JsonValueKind.Object)
            return string.Empty;
        if (!lObj.TryGetProperty("i", out var iVal))
            return string.Empty;

        if (iVal.ValueKind == JsonValueKind.String)
            return CleanHtml(iVal.GetString() ?? string.Empty);

        if (iVal.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var elem in iVal.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.String)
                {
                    var s = CleanHtml(elem.GetString() ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(s)) parts.Add(s);
                }
            }
            return string.Join(" ", parts).Trim();
        }

        return string.Empty;
    }

    private static List<string> ExtractWebTranslations(JsonElement root)
    {
        var list = new List<string>();
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("web_trans", out var wtObj) ||
            wtObj.ValueKind != JsonValueKind.Object ||
            !wtObj.TryGetProperty("web-translation", out var wtArr) ||
            wtArr.ValueKind != JsonValueKind.Array ||
            wtArr.GetArrayLength() == 0)
        {
            return list;
        }

        var first = wtArr[0];
        if (first.ValueKind == JsonValueKind.Object && first.TryGetProperty("trans", out var transArr) && transArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in transArr.EnumerateArray())
            {
                var v = CleanHtml(GetString(t, "value"));
                if (!string.IsNullOrWhiteSpace(v) && !list.Contains(v))
                {
                    list.Add(v);
                    if (list.Count >= 4) break;
                }
            }
        }
        return list;
    }

    private static string GetString(JsonElement obj, string prop)
    {
        return obj.ValueKind == JsonValueKind.Object &&
               obj.TryGetProperty(prop, out var val) &&
               val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string CleanHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var noTags = TagRegex.Replace(raw, string.Empty);
        var decoded = WebUtility.HtmlDecode(noTags);
        return MultiSpaceRegex.Replace(decoded, " ").Trim();
    }
}
