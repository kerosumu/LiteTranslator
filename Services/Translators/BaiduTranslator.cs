using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class BaiduTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    public string Name => "Baidu";

    public BaiduTranslator(HttpClient http)
    {
        _http = http;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var webUrl = "https://fanyi.baidu.com/#auto/zh/" + Uri.EscapeDataString(text);
        bool hasKey = !string.IsNullOrWhiteSpace(settings.BaiduAppId) && !string.IsNullOrWhiteSpace(settings.BaiduSecretKey);

        try
        {
            if (hasKey)
            {
                var vip = await CallVipApiAsync(text, settings.BaiduAppId.Trim(), settings.BaiduSecretKey.Trim(), sw, webUrl, ct).ConfigureAwait(false);
                if (vip.Success && TextNormalizer.CountWords(text) <= 3)
                {
                    var sugEntries = await TryFetchSugEntriesAsync(text, ct).ConfigureAwait(false);
                    if (sugEntries.Count > 0)
                        vip.DictEntries.AddRange(sugEntries);
                }
                vip.ElapsedMs = sw.ElapsedMilliseconds;
                return vip;
            }

            // Zero-config mode: use fanyi.baidu.com/sug for words and short phrases.
            var items = await FetchSugAsync(text, ct).ConfigureAwait(false);
            if (items.Count > 0)
            {
                var primary = items[0];
                var extras = new List<string>();
                for (int i = 1; i < items.Count && i < 6; i++)
                {
                    extras.Add($"{items[i].Key}: {items[i].Value}");
                }

                return new TranslationResult
                {
                    EngineName = Name,
                    SourceText = text,
                    TranslatedText = primary.Value,
                    SourceLang = "auto",
                    DictEntries = extras,
                    ElapsedMs = sw.ElapsedMilliseconds,
                    Success = true,
                    WebFallbackUrl = webUrl
                };
            }

            return TranslationResult.Fail(
                Name,
                text,
                "百度免 Key 接口仅支持单词/短语查词；翻译整句请在 ⚙ 设置中填写免费百度翻译 AppID/密钥，或点击上方切换 Google 翻译。",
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
            return TranslationResult.Fail(Name, text, $"百度翻译请求失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private async Task<TranslationResult> CallVipApiAsync(string text, string appId, string secretKey, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        var salt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var sign = ComputeMd5Lower(appId + text + salt + secretKey);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["q"] = text,
            ["from"] = "auto",
            ["to"] = "zh",
            ["appid"] = appId,
            ["salt"] = salt,
            ["sign"] = sign
        });

        using var resp = await _http.PostAsync("https://fanyi-api.baidu.com/api/trans/vip/translate", form, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("error_code", out var errCode))
        {
            var msg = root.TryGetProperty("error_msg", out var em) ? em.GetString() : "未知错误";
            return TranslationResult.Fail(Name, text, $"百度翻译 API 错误 ({errCode.GetString()}): {msg}", sw.ElapsedMilliseconds, needsConfig: true, webUrl: webUrl);
        }

        var sb = new StringBuilder();
        if (root.TryGetProperty("trans_result", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.TryGetProperty("dst", out var dst) && dst.ValueKind == JsonValueKind.String)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(dst.GetString());
                }
            }
        }

        string from = root.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() ?? "auto" : "auto";
        return new TranslationResult
        {
            EngineName = Name,
            SourceText = text,
            TranslatedText = sb.ToString().Trim(),
            SourceLang = from,
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = sb.Length > 0,
            ErrorMessage = sb.Length == 0 ? "百度翻译 API 未返回译文。" : string.Empty,
            WebFallbackUrl = webUrl
        };
    }

    private async Task<List<(string Key, string Value)>> FetchSugAsync(string text, CancellationToken ct)
    {
        var result = new List<(string, string)>();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["kw"] = text });
        using var resp = await _http.PostAsync("https://fanyi.baidu.com/sug", form, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return result;

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("errno", out var errno) || errno.GetInt32() != 0)
            return result;

        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                var k = item.TryGetProperty("k", out var kp) ? kp.GetString() ?? string.Empty : string.Empty;
                var v = item.TryGetProperty("v", out var vp) ? vp.GetString() ?? string.Empty : string.Empty;
                if (!string.IsNullOrWhiteSpace(v))
                    result.Add((k, v));
            }
        }
        return result;
    }

    private async Task<List<string>> TryFetchSugEntriesAsync(string text, CancellationToken ct)
    {
        var entries = new List<string>();
        try
        {
            var items = await FetchSugAsync(text, ct).ConfigureAwait(false);
            foreach (var item in items)
            {
                entries.Add($"{item.Key}: {item.Value}");
                if (entries.Count >= 4) break;
            }
        }
        catch
        {
            // Ignore dictionary enhancement errors when VIP API already succeeded.
        }
        return entries;
    }

    private static string ComputeMd5Lower(string input)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
