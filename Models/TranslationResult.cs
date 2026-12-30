using System.Collections.Generic;

namespace LiteTranslator.Models;

public sealed class TranslationResult
{
    public string EngineName { get; set; } = string.Empty;
    public string SourceText { get; set; } = string.Empty;
    public string TranslatedText { get; set; } = string.Empty;
    public string SourceLang { get; set; } = string.Empty;
    public string Phonetic { get; set; } = string.Empty;
    public string PronounceText { get; set; } = string.Empty;
    public string UkPhonetic { get; set; } = string.Empty;
    public string UsPhonetic { get; set; } = string.Empty;
    public string UkAudioUrl { get; set; } = string.Empty;
    public string UsAudioUrl { get; set; } = string.Empty;
    public string UkAudioFallbackUrl { get; set; } = string.Empty;
    public string UsAudioFallbackUrl { get; set; } = string.Empty;
    public bool HasPronunciation =>
        !string.IsNullOrWhiteSpace(PronounceText) ||
        !string.IsNullOrWhiteSpace(UkPhonetic) ||
        !string.IsNullOrWhiteSpace(UsPhonetic) ||
        !string.IsNullOrWhiteSpace(UkAudioUrl) ||
        !string.IsNullOrWhiteSpace(UsAudioUrl);
    public List<string> DictEntries { get; set; } = new();
    public long ElapsedMs { get; set; }
    public bool Success { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public bool NeedsConfiguration { get; set; }
    public string WebFallbackUrl { get; set; } = string.Empty;

    public static TranslationResult Fail(string engine, string source, string error, long elapsedMs, bool needsConfig = false, string webUrl = "") =>
        new()
        {
            EngineName = engine,
            SourceText = source,
            Success = false,
            ErrorMessage = error,
            ElapsedMs = elapsedMs,
            NeedsConfiguration = needsConfig,
            WebFallbackUrl = webUrl
        };
}
