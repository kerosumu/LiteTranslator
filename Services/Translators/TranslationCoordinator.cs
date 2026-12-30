using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class TranslationCoordinator : IDisposable
{
    private const int MaxCacheEntries = 200;

    private readonly HttpClient _http;
    private readonly PronunciationService _pronunciation;
    private readonly Dictionary<string, ITranslatorEngine> _engines;
    private readonly object _cacheLock = new();
    private readonly Dictionary<(string Engine, string Text), LinkedListNode<CacheEntry>> _cacheMap = new();
    private readonly LinkedList<CacheEntry> _cacheOrder = new();
    private readonly object _ctsLock = new();
    private CancellationTokenSource? _activeCts;

    private sealed record CacheEntry((string Engine, string Text) Key, TranslationResult Result);

    public TranslationCoordinator()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

        _pronunciation = new PronunciationService(_http);
        var google = new GoogleTranslator(_http);
        _engines = new Dictionary<string, ITranslatorEngine>(StringComparer.OrdinalIgnoreCase)
        {
            ["Google"] = google,
            ["Baidu"] = new BaiduTranslator(_http),
            ["Youdao"] = new YoudaoTranslator(_http),
            ["DeepL"] = new DeepLTranslator(_http),
            ["Oxford"] = new OxfordTranslator(_http, google),
            ["Collins"] = new CollinsTranslator(_http, google),
            ["Gemini"] = new GeminiTranslator(_http)
        };
    }

    public void CancelActive()
    {
        lock (_ctsLock)
        {
            if (_activeCts != null)
            {
                try { _activeCts.Cancel(); } catch { }
                _activeCts.Dispose();
                _activeCts = null;
            }
        }
    }

    public async Task<TranslationResult> TranslateAsync(string engineName, string rawText, AppSettings settings, bool bypassCache = false)
    {
        var text = TextNormalizer.Normalize(rawText, settings.MergePdfLineBreaks);
        if (string.IsNullOrWhiteSpace(text))
            return TranslationResult.Fail(engineName, string.Empty, "请输入或划选要翻译的文字。", 0);

        if (!_engines.TryGetValue(engineName, out var engine))
            engine = _engines["Google"];

        var cacheKey = (engine.Name, text);
        if (!bypassCache)
        {
            lock (_cacheLock)
            {
                if (_cacheMap.TryGetValue(cacheKey, out var node))
                {
                    _cacheOrder.Remove(node);
                    _cacheOrder.AddFirst(node);
                    return node.Value.Result;
                }
            }
        }

        CancellationTokenSource cts;
        lock (_ctsLock)
        {
            if (_activeCts != null)
            {
                try { _activeCts.Cancel(); } catch { }
                _activeCts.Dispose();
            }
            cts = new CancellationTokenSource();
            _activeCts = cts;
        }

        var engText = TextNormalizer.ExtractEnglishForPronunciation(text);
        bool isDictEngine = engine.Name.Equals("Oxford", StringComparison.OrdinalIgnoreCase) ||
                            engine.Name.Equals("Collins", StringComparison.OrdinalIgnoreCase) ||
                            engine.Name.Equals("Youdao", StringComparison.OrdinalIgnoreCase);

        Task<PronunciationInfo?>? pronTask = (!isDictEngine && !string.IsNullOrEmpty(engText))
            ? _pronunciation.LookupAsync(engText, cts.Token)
            : null;

        var result = await engine.TranslateAsync(text, settings, cts.Token).ConfigureAwait(false);
        if (result.Success)
        {
            await EnrichPronunciationAsync(result, engText, pronTask, isDictEngine, cts.Token).ConfigureAwait(false);
            AddToCache(cacheKey, result);
        }
        return result;
    }

    public async Task<TranslationResult> TranslateDirectAsync(string engineName, string rawText, AppSettings settings, CancellationToken ct)
    {
        var text = TextNormalizer.Normalize(rawText, settings.MergePdfLineBreaks);
        if (!_engines.TryGetValue(engineName, out var engine))
            engine = _engines["Google"];

        var engText = TextNormalizer.ExtractEnglishForPronunciation(text);
        bool isDictEngine = engine.Name.Equals("Oxford", StringComparison.OrdinalIgnoreCase) ||
                            engine.Name.Equals("Collins", StringComparison.OrdinalIgnoreCase) ||
                            engine.Name.Equals("Youdao", StringComparison.OrdinalIgnoreCase);

        Task<PronunciationInfo?>? pronTask = (!isDictEngine && !string.IsNullOrEmpty(engText))
            ? _pronunciation.LookupAsync(engText, ct)
            : null;

        var result = await engine.TranslateAsync(text, settings, ct).ConfigureAwait(false);
        if (result.Success)
        {
            await EnrichPronunciationAsync(result, engText, pronTask, isDictEngine, ct).ConfigureAwait(false);
        }
        return result;
    }

    private async Task EnrichPronunciationAsync(
        TranslationResult result,
        string engText,
        Task<PronunciationInfo?>? pronTask,
        bool isDictEngine,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(engText))
            return;

        PronunciationInfo? info = null;
        try
        {
            if (pronTask != null)
            {
                info = await pronTask.ConfigureAwait(false);
            }
            else if (isDictEngine &&
                     (string.IsNullOrWhiteSpace(result.UkPhonetic) || string.IsNullOrWhiteSpace(result.UsPhonetic)) &&
                     TextNormalizer.CountWords(engText) <= 5)
            {
                info = await _pronunciation.LookupAsync(engText, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Keep whatever pronunciation info we already have + fallback URLs.
        }

        if (info != null)
        {
            if (string.IsNullOrWhiteSpace(result.UkPhonetic)) result.UkPhonetic = info.UkPhonetic;
            if (string.IsNullOrWhiteSpace(result.UsPhonetic)) result.UsPhonetic = info.UsPhonetic;
            if (string.IsNullOrWhiteSpace(result.UkAudioUrl)) result.UkAudioUrl = info.UkAudioUrl;
            if (string.IsNullOrWhiteSpace(result.UsAudioUrl)) result.UsAudioUrl = info.UsAudioUrl;
        }

        result.PronounceText = engText;
        var chunks = TextNormalizer.SplitTextForTts(engText, PronunciationService.TtsChunkMaxLength);
        var firstChunk = chunks.Count > 0 ? chunks[0] : engText;

        var googleUk = PronunciationService.BuildGoogleTtsUrl(firstChunk, false);
        var googleUs = PronunciationService.BuildGoogleTtsUrl(firstChunk, true);
        var baiduUk = PronunciationService.BuildBaiduTtsUrl(firstChunk, false);
        var baiduUs = PronunciationService.BuildBaiduTtsUrl(firstChunk, true);

        if (string.IsNullOrWhiteSpace(result.UkAudioUrl))
            result.UkAudioUrl = googleUk;
        if (string.IsNullOrWhiteSpace(result.UsAudioUrl))
            result.UsAudioUrl = googleUs;

        result.UkAudioFallbackUrl = result.UkAudioUrl.Contains("translate_tts", StringComparison.OrdinalIgnoreCase)
            ? baiduUk
            : googleUk;
        result.UsAudioFallbackUrl = result.UsAudioUrl.Contains("translate_tts", StringComparison.OrdinalIgnoreCase)
            ? baiduUs
            : googleUs;

        if (result.EngineName.Equals("Google", StringComparison.OrdinalIgnoreCase) &&
            (!string.IsNullOrWhiteSpace(result.UkPhonetic) || !string.IsNullOrWhiteSpace(result.UsPhonetic)))
        {
            result.Phonetic = string.Empty;
        }
    }

    private void AddToCache((string Engine, string Text) key, TranslationResult result)
    {
        lock (_cacheLock)
        {
            if (_cacheMap.TryGetValue(key, out var existing))
            {
                existing.Value = new CacheEntry(key, result);
                _cacheOrder.Remove(existing);
                _cacheOrder.AddFirst(existing);
                return;
            }

            var node = _cacheOrder.AddFirst(new CacheEntry(key, result));
            _cacheMap[key] = node;

            while (_cacheOrder.Count > MaxCacheEntries)
            {
                var tail = _cacheOrder.Last;
                if (tail == null) break;
                _cacheOrder.RemoveLast();
                _cacheMap.Remove(tail.Value.Key);
            }
        }
    }

    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _cacheMap.Clear();
            _cacheOrder.Clear();
        }
        _pronunciation.ClearCache();
    }

    public void Dispose()
    {
        CancelActive();
        _http.Dispose();
    }
}
