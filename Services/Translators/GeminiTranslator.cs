using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class GeminiTranslator : ITranslatorEngine
{
    private readonly HttpClient _http;
    public string Name => "Gemini";

    public GeminiTranslator(HttpClient http)
    {
        _http = http;
    }

    public async Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        const string webUrl = "https://gemini.google.com/app";

        var apiKey = !string.IsNullOrWhiteSpace(settings.GeminiApiKey)
            ? settings.GeminiApiKey.Trim()
            : (Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(apiKey))
        {
            return TranslationResult.Fail(
                Name,
                text,
                "未配置 Gemini API Key：您可以直接点击右上角「✨」免 Key 联动本机 Gemini 桌面端（已查过自动直达原对话），或在 ⚙ 设置中填写 Gemini API Key。",
                sw.ElapsedMilliseconds,
                needsConfig: true,
                webUrl: webUrl);
        }

        try
        {
            var model = string.IsNullOrWhiteSpace(settings.GeminiModel) ? "gemini-2.5-flash" : settings.GeminiModel.Trim();
            var prompt = BuildPrompt(text, settings.GeminiPromptTemplate);

            var payload = JsonSerializer.Serialize(new
            {
                contents = new[]
                {
                    new
                    {
                        parts = new[] { new { text = prompt } }
                    }
                }
            });

            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey)}";
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                return TranslationResult.Fail(Name, text, $"Gemini API 错误 ({(int)resp.StatusCode}): {Truncate(json, 220)}", sw.ElapsedMilliseconds, webUrl: webUrl);
            }

            using var doc = JsonDocument.Parse(json);
            var sb = new StringBuilder();
            if (doc.RootElement.TryGetProperty("candidates", out var cands) && cands.ValueKind == JsonValueKind.Array && cands.GetArrayLength() > 0)
            {
                var c0 = cands[0];
                if (c0.TryGetProperty("content", out var cnt) &&
                    cnt.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in parts.EnumerateArray())
                    {
                        if (p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                            sb.Append(t.GetString());
                    }
                }
            }

            var output = sb.ToString().Trim();
            if (string.IsNullOrEmpty(output))
                return TranslationResult.Fail(Name, text, "Gemini API 未返回译文内容。", sw.ElapsedMilliseconds, webUrl: webUrl);

            return new TranslationResult
            {
                EngineName = Name,
                SourceText = text,
                TranslatedText = output,
                SourceLang = "auto",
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
            return TranslationResult.Fail(Name, text, $"Gemini 请求失败：{ex.Message}", sw.ElapsedMilliseconds, webUrl: webUrl);
        }
    }

    public static string BuildPrompt(string text, string? template)
    {
        var tpl = string.IsNullOrWhiteSpace(template) ? AppSettings.DefaultGeminiPrompt : template;
        return tpl.Contains("{text}", StringComparison.Ordinal)
            ? tpl.Replace("{text}", text, StringComparison.Ordinal)
            : $"{tpl}\n\n{text}";
    }

    public static string BuildPrompt(string text, AppSettings settings)
    {
        var tpl = string.IsNullOrWhiteSpace(settings.GeminiPromptTemplate)
            ? AppSettings.DefaultGeminiPrompt
            : settings.GeminiPromptTemplate;

        if (settings.GeminiSyncIeltsNotebook)
        {
            var notebookName = string.IsNullOrWhiteSpace(settings.GeminiIeltsNotebookName)
                ? "IELTS learning"
                : settings.GeminiIeltsNotebookName.Trim();

            var syncInstruction =
                $"如果该内容是单词且在 IELTS（雅思）词汇中出现过，请同时调用 @Gemini Notebook 将该单词及上述完整中文解析同步录入到名为“{notebookName}”的 notebook 中；如果不是雅思词汇或为普通句子段落，则不要写入 notebook。";

            var placeholderIdx = tpl.IndexOf("{text}", StringComparison.Ordinal);
            if (placeholderIdx >= 0)
            {
                var before = tpl.Substring(0, placeholderIdx).TrimEnd();
                var after = tpl.Substring(placeholderIdx + "{text}".Length);
                return $"{before}\n{syncInstruction}\n\n{text}{after}";
            }
            return $"{tpl.TrimEnd()}\n{syncInstruction}\n\n{text}";
        }

        return BuildPrompt(text, tpl);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";
}
