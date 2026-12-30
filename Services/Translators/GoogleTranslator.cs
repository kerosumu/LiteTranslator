using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class GoogleTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    public string Name => "Google";

    public GoogleTranslator(HttpClient http)
    {
        _http = http;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var webUrl = "https://translate.google.com/?sl=auto&tl=zh-CN&text=" + Uri.EscapeDataString(text);

        try
        {
            var result = await TryPrimaryAsync(text, sw, webUrl, ct).ConfigureAwait(false);
            if (result != null)
            {
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall through to secondary endpoint.
        }

        try
        {
            var fallback = await TryFallbackAsync(text, sw, webUrl, ct).ConfigureAwait(false);
            if (fallback != null)
            {
                fallback.ElapsedMs = sw.ElapsedMilliseconds;
                return fallback;
            }
            return TranslationResult.Fail(Name, text, "Google 翻译返回结果为空。", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return TranslationResult.Fail(Name, text, $"Google 翻译请求失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    private async Task<TranslationResult?> TryPrimaryAsync(string text, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        var url = "https://translate.googleapis.com/translate_a/single?client=dict-chrome-ex&sl=auto&tl=zh-CN&dt=t&dt=bd&dt=rm&q=" +
                  Uri.EscapeDataString(text);

        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return null;

        var sb = new StringBuilder();
        string phonetic = string.Empty;

        if (root[0].ValueKind == JsonValueKind.Array)
        {
            foreach (var elem in root[0].EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Array || elem.GetArrayLength() == 0)
                    continue;

                if (elem[0].ValueKind == JsonValueKind.String)
                {
                    sb.Append(elem[0].GetString());
                }
                else if (elem[0].ValueKind == JsonValueKind.Null && elem.GetArrayLength() >= 4 && elem[3].ValueKind == JsonValueKind.String)
                {
                    phonetic = elem[3].GetString() ?? string.Empty;
                }
            }
        }

        var dictEntries = new List<string>();
        if (root.GetArrayLength() > 1 && root[1].ValueKind == JsonValueKind.Array)
        {
            foreach (var group in root[1].EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() < 2)
                    continue;
                var pos = group[0].ValueKind == JsonValueKind.String ? group[0].GetString() : string.Empty;
                var terms = new List<string>();
                if (group[1].ValueKind == JsonValueKind.Array)
                {
                    foreach (var term in group[1].EnumerateArray())
                    {
                        if (term.ValueKind == JsonValueKind.String)
                        {
                            var t = term.GetString();
                            if (!string.IsNullOrWhiteSpace(t)) terms.Add(t);
                        }
                        if (terms.Count >= 6) break;
                    }
                }
                if (terms.Count > 0)
                {
                    dictEntries.Add(string.IsNullOrWhiteSpace(pos)
                        ? string.Join("；", terms)
                        : $"{pos}: {string.Join("；", terms)}");
                }
            }
        }

        string sourceLang = root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String
            ? root[2].GetString() ?? "auto"
            : "auto";

        var translated = sb.ToString().Trim();
        if (string.IsNullOrEmpty(translated)) return null;

        return new TranslationResult
        {
            EngineName = Name,
            SourceText = text,
            TranslatedText = translated,
            SourceLang = sourceLang,
            Phonetic = phonetic,
            DictEntries = dictEntries,
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = true,
            WebFallbackUrl = webUrl
        };
    }

    private async Task<TranslationResult?> TryFallbackAsync(string text, Stopwatch sw, string webUrl, CancellationToken ct)
    {
        var url = "https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=auto&tl=zh-CN&q=" +
                  Uri.EscapeDataString(text);

        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string translated = string.Empty;
        string sourceLang = "auto";

        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
        {
            var first = root[0];
            if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0)
            {
                var sb = new StringBuilder();
                foreach (var item in root.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0 && item[0].ValueKind == JsonValueKind.String)
                    {
                        sb.Append(item[0].GetString());
                        if (sourceLang == "auto" && item.GetArrayLength() > 1 && item[1].ValueKind == JsonValueKind.String)
                            sourceLang = item[1].GetString() ?? "auto";
                    }
                }
                translated = sb.ToString().Trim();
            }
            else if (first.ValueKind == JsonValueKind.String)
            {
                translated = first.GetString()?.Trim() ?? string.Empty;
            }
        }

        if (string.IsNullOrEmpty(translated)) return null;

        return new TranslationResult
        {
            EngineName = Name,
            SourceText = text,
            TranslatedText = translated,
            SourceLang = sourceLang,
            ElapsedMs = sw.ElapsedMilliseconds,
            Success = true,
            WebFallbackUrl = webUrl
        };
    }
}
