using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class DeepLTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    public string Name => "DeepL";

    public DeepLTranslator(HttpClient http)
    {
        _http = http;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var webUrl = "https://www.deepl.com/translator#en/zh-hans/" + Uri.EscapeDataString(text);

        var apiKey = settings.DeepLApiKey?.Trim() ?? string.Empty;
        var deepLxUrl = settings.DeepLXUrl?.Trim() ?? string.Empty;

        try
        {
            if (!string.IsNullOrEmpty(apiKey))
            {
                return await CallOfficialApiAsync(text, apiKey, sw, webUrl, ct).ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(deepLxUrl))
            {
                return await CallDeepLxAsync(text, deepLxUrl, sw, webUrl, ct).ConfigureAwait(false);
            }

            return TranslationResult.Fail(
                Name,
                text,
                "DeepL 官方已限制匿名接口直连，请在 ⚙ 设置中填写 DeepL Free API Key（每月免费 50 万字符）或自建 DeepLX 地址，也可点击下方直接打开 DeepL 网页。",
                sw.ElapsedMilliseconds,
                needsConfig: true,
                webUrl: webUrl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return TranslationResult.Fail(Name, text, $"DeepL 翻译请求失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private async Task<TranslationResult> CallOfficialApiAsync(string text, string apiKey, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        var endpoint = apiKey.EndsWith(":fx", StringComparison.OrdinalIgnoreCase)
            ? "https://api-free.deepl.com/v2/translate"
            : "https://api.deepl.com/v2/translate";

        var payload = JsonSerializer.Serialize(new
        {
            text = new[] { text },
            target_lang = "ZH-HANS"
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", apiKey);
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return TranslationResult.Fail(Name, text, $"DeepL API 错误 ({(int)resp.StatusCode}): {Truncate(json, 180)}", sw.ElapsedMilliseconds, needsConfig: true, webUrl: webUrl);
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("translations", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
        {
            var first = arr[0];
            var translated = first.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            var lang = first.TryGetProperty("detected_source_language", out var l) ? l.GetString() ?? "auto" : "auto";
            return new TranslationResult
            {
                EngineName = Name,
                SourceText = text,
                TranslatedText = translated.Trim(),
                SourceLang = lang.ToLowerInvariant(),
                ElapsedMs = sw.ElapsedMilliseconds,
                Success = !string.IsNullOrWhiteSpace(translated),
                WebFallbackUrl = webUrl
            };
        }

        return TranslationResult.Fail(Name, text, "DeepL API 未返回译文。", sw.ElapsedMilliseconds, webUrl: webUrl);
    }

    private async Task<TranslationResult> CallDeepLxAsync(string text, string url, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            text,
            source_lang = "auto",
            target_lang = "ZH"
        });

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return TranslationResult.Fail(Name, text, $"DeepLX 错误 ({(int)resp.StatusCode}): {Truncate(json, 180)}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var translated = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String
            ? data.GetString() ?? string.Empty
            : string.Empty;

        var alts = new List<string>();
        if (root.TryGetProperty("alternatives", out var altArr) && altArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in altArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) alts.Add(s);
                }
                if (alts.Count >= 4) break;
            }
        }

        if (string.IsNullOrWhiteSpace(translated))
            return TranslationResult.Fail(Name, text, "DeepLX 未返回有效译文。", sw.ElapsedMilliseconds, webUrl: webUrl);

        return new TranslationResult
        {
            EngineName = Name,
            SourceText = text,
            TranslatedText = translated.Trim(),
            SourceLang = root.TryGetProperty("source_lang", out var sl) && sl.ValueKind == JsonValueKind.String ? sl.GetString()?.ToLowerInvariant() ?? "auto" : "auto",
            DictEntries = alts,
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = true,
            WebFallbackUrl = webUrl
        };
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";
}
