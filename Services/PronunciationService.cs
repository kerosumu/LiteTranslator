using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiteTranslator.Services;

public sealed record PronunciationInfo(
    string UkPhonetic,
    string UsPhonetic,
    string UkAudioUrl,
    string UsAudioUrl);

public sealed class PronunciationService
{
    private const int MaxCacheEntries = 300;
    public const int TtsChunkMaxLength = 180;

    private readonly HttpClient _http;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, LinkedListNode<CacheItem>> _cacheMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheItem> _cacheOrder = new();

    private sealed record CacheItem(string Key, PronunciationInfo Info);

    public PronunciationService(HttpClient http)
    {
        _http = http;
    }

    public static string BuildYoudaoAudioUrl(string englishText, bool isUs)
    {
        var q = (englishText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
            return string.Empty;

        return "https://dict.youdao.com/dictvoice?audio=" +
               Uri.EscapeDataString(q) +
               (isUs ? "&type=2" : "&type=1");
    }

    public static string BuildGoogleTtsUrl(string text, bool isUs)
    {
        var q = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
            return string.Empty;

        return "https://translate.googleapis.com/translate_tts?ie=UTF-8&client=gtx&tl=" +
               (isUs ? "en-US" : "en-GB") +
               "&q=" + Uri.EscapeDataString(q);
    }

    public static string BuildBaiduTtsUrl(string text, bool isUs)
    {
        var q = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
            return string.Empty;

        return "https://fanyi.baidu.com/gettts?lan=" +
               (isUs ? "en" : "uk") +
               "&text=" + Uri.EscapeDataString(q) +
               "&spd=3&source=web";
    }

    public static List<List<string>> BuildPlaybackSegments(
        string? pronounceText,
        string? primaryUrl,
        string? fallbackUrl,
        bool isUs)
    {
        var segments = new List<List<string>>();
        var chunks = TextNormalizer.SplitTextForTts(pronounceText, TtsChunkMaxLength);

        if (chunks.Count > 1)
        {
            foreach (var chunk in chunks)
            {
                var cands = new List<string>();
                AddUniqueUrl(cands, BuildGoogleTtsUrl(chunk, isUs));
                AddUniqueUrl(cands, BuildBaiduTtsUrl(chunk, isUs));
                if (cands.Count > 0)
                    segments.Add(cands);
            }
            return segments;
        }

        var singleCandidates = new List<string>();
        AddUniqueUrl(singleCandidates, primaryUrl);
        AddUniqueUrl(singleCandidates, fallbackUrl);
        if (chunks.Count == 1)
        {
            AddUniqueUrl(singleCandidates, BuildGoogleTtsUrl(chunks[0], isUs));
            AddUniqueUrl(singleCandidates, BuildBaiduTtsUrl(chunks[0], isUs));
        }

        if (singleCandidates.Count > 0)
            segments.Add(singleCandidates);

        return segments;
    }

    private static void AddUniqueUrl(List<string> list, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var trimmed = url.Trim();
        foreach (var existing in list)
        {
            if (string.Equals(existing, trimmed, StringComparison.OrdinalIgnoreCase))
                return;
        }
        list.Add(trimmed);
    }

    public static PronunciationInfo ExtractYoudaoPhonetics(JsonElement root, string fallbackQuery)
    {
        string ukPhone = string.Empty;
        string usPhone = string.Empty;
        string ukSpeech = string.Empty;
        string usSpeech = string.Empty;

        void ReadWordEntry(JsonElement word)
        {
            if (word.ValueKind != JsonValueKind.Object) return;
            if (string.IsNullOrWhiteSpace(ukPhone)) ukPhone = GetString(word, "ukphone");
            if (string.IsNullOrWhiteSpace(usPhone)) usPhone = GetString(word, "usphone");
            if (string.IsNullOrWhiteSpace(ukSpeech)) ukSpeech = GetString(word, "ukspeech");
            if (string.IsNullOrWhiteSpace(usSpeech)) usSpeech = GetString(word, "usspeech");
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("ec", out var ec) &&
                ec.ValueKind == JsonValueKind.Object &&
                ec.TryGetProperty("word", out var ecWord))
            {
                if (ecWord.ValueKind == JsonValueKind.Array && ecWord.GetArrayLength() > 0)
                    ReadWordEntry(ecWord[0]);
                else if (ecWord.ValueKind == JsonValueKind.Object)
                    ReadWordEntry(ecWord);
            }

            if ((string.IsNullOrWhiteSpace(ukPhone) || string.IsNullOrWhiteSpace(usPhone) ||
                 string.IsNullOrWhiteSpace(ukSpeech) || string.IsNullOrWhiteSpace(usSpeech)) &&
                root.TryGetProperty("simple", out var simple) &&
                simple.ValueKind == JsonValueKind.Object &&
                simple.TryGetProperty("word", out var simpleWord))
            {
                if (simpleWord.ValueKind == JsonValueKind.Array && simpleWord.GetArrayLength() > 0)
                    ReadWordEntry(simpleWord[0]);
                else if (simpleWord.ValueKind == JsonValueKind.Object)
                    ReadWordEntry(simpleWord);
            }
        }

        // Only use Youdao dictvoice when Youdao actually returned a dictionary entry or speech token,
        // avoiding HTTP 500 ("returned null audio") on arbitrary phrases/sentences.
        string ukAudio = !string.IsNullOrWhiteSpace(ukSpeech)
            ? "https://dict.youdao.com/dictvoice?audio=" + ukSpeech
            : (!string.IsNullOrWhiteSpace(ukPhone) ? BuildYoudaoAudioUrl(fallbackQuery, false) : string.Empty);

        string usAudio = !string.IsNullOrWhiteSpace(usSpeech)
            ? "https://dict.youdao.com/dictvoice?audio=" + usSpeech
            : (!string.IsNullOrWhiteSpace(usPhone) ? BuildYoudaoAudioUrl(fallbackQuery, true) : string.Empty);

        return new PronunciationInfo(
            TextNormalizer.FormatIpa(ukPhone),
            TextNormalizer.FormatIpa(usPhone),
            ukAudio,
            usAudio);
    }

    public async Task<PronunciationInfo?> LookupAsync(string englishText, CancellationToken ct)
    {
        var rawQuery = (englishText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawQuery))
            return null;

        var wordQuery = TextNormalizer.TrimWordLookupEdges(rawQuery);
        bool isSentenceLike =
            string.IsNullOrEmpty(wordQuery) ||
            TextNormalizer.CountWords(wordQuery) > 5 ||
            wordQuery.Length > 80 ||
            rawQuery.IndexOfAny(new[] { '.', '!', '?', ';', '\n' }) >= 0;

        if (isSentenceLike)
        {
            var chunks = TextNormalizer.SplitTextForTts(rawQuery, TtsChunkMaxLength);
            var firstChunk = chunks.Count > 0 ? chunks[0] : rawQuery;
            return new PronunciationInfo(
                string.Empty,
                string.Empty,
                BuildGoogleTtsUrl(firstChunk, false),
                BuildGoogleTtsUrl(firstChunk, true));
        }

        var cacheKey = wordQuery.ToLowerInvariant();
        lock (_cacheLock)
        {
            if (_cacheMap.TryGetValue(cacheKey, out var node))
            {
                _cacheOrder.Remove(node);
                _cacheOrder.AddFirst(node);
                return node.Value.Info;
            }
        }

        string ukPhone = string.Empty;
        string usPhone = string.Empty;
        string ukAudio = string.Empty;
        string usAudio = string.Empty;

        try
        {
            using var ydCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ydCts.CancelAfter(2500);
            var ydUrl = "https://dict.youdao.com/jsonapi?q=" + Uri.EscapeDataString(wordQuery);
            using var resp = await _http.GetAsync(ydUrl, ydCts.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(ydCts.Token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var extracted = ExtractYoudaoPhonetics(doc.RootElement, wordQuery);
                ukPhone = extracted.UkPhonetic;
                usPhone = extracted.UsPhonetic;
                if (!string.IsNullOrWhiteSpace(extracted.UkAudioUrl)) ukAudio = extracted.UkAudioUrl;
                if (!string.IsNullOrWhiteSpace(extracted.UsAudioUrl)) usAudio = extracted.UsAudioUrl;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Fall through to dictionaryapi.dev / Google TTS fallback.
        }

        if (string.IsNullOrWhiteSpace(ukPhone) && string.IsNullOrWhiteSpace(usPhone) &&
            TextNormalizer.CountWords(wordQuery) == 1)
        {
            try
            {
                using var dictCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                dictCts.CancelAfter(1800);
                var dictUrl = "https://api.dictionaryapi.dev/api/v2/entries/en/" + Uri.EscapeDataString(wordQuery);
                using var resp = await _http.GetAsync(dictUrl, dictCts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(dictCts.Token).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    var fallback = ParseDictionaryApiPhonetics(doc.RootElement);
                    if (!string.IsNullOrWhiteSpace(fallback.UkPhonetic)) ukPhone = fallback.UkPhonetic;
                    if (!string.IsNullOrWhiteSpace(fallback.UsPhonetic)) usPhone = fallback.UsPhonetic;
                    if (!string.IsNullOrWhiteSpace(fallback.UkAudioUrl)) ukAudio = fallback.UkAudioUrl;
                    if (!string.IsNullOrWhiteSpace(fallback.UsAudioUrl)) usAudio = fallback.UsAudioUrl;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Keep Google TTS defaults below.
            }
        }

        if (string.IsNullOrWhiteSpace(ukAudio)) ukAudio = BuildGoogleTtsUrl(rawQuery, false);
        if (string.IsNullOrWhiteSpace(usAudio)) usAudio = BuildGoogleTtsUrl(rawQuery, true);

        var info = new PronunciationInfo(ukPhone, usPhone, ukAudio, usAudio);
        if (!string.IsNullOrWhiteSpace(info.UkPhonetic) ||
            !string.IsNullOrWhiteSpace(info.UsPhonetic) ||
            !string.IsNullOrWhiteSpace(info.UkAudioUrl) ||
            !string.IsNullOrWhiteSpace(info.UsAudioUrl))
        {
            AddToCache(cacheKey, info);
        }

        return info;
    }

    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _cacheMap.Clear();
            _cacheOrder.Clear();
        }
    }

    private void AddToCache(string key, PronunciationInfo info)
    {
        lock (_cacheLock)
        {
            if (_cacheMap.TryGetValue(key, out var existing))
            {
                existing.Value = new CacheItem(key, info);
                _cacheOrder.Remove(existing);
                _cacheOrder.AddFirst(existing);
                return;
            }

            var node = _cacheOrder.AddFirst(new CacheItem(key, info));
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

    private static PronunciationInfo ParseDictionaryApiPhonetics(JsonElement root)
    {
        string ukPhone = string.Empty;
        string usPhone = string.Empty;
        string genericPhone = string.Empty;
        string ukAudio = string.Empty;
        string usAudio = string.Empty;

        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
        {
            var entry = root[0];
            genericPhone = GetString(entry, "phonetic");

            if (entry.TryGetProperty("phonetics", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in arr.EnumerateArray())
                {
                    var text = GetString(p, "text");
                    var audio = GetString(p, "audio");
                    var audioLower = audio.ToLowerInvariant();

                    if (string.IsNullOrWhiteSpace(genericPhone) && !string.IsNullOrWhiteSpace(text))
                        genericPhone = text;

                    bool isUk = audioLower.Contains("-uk") || audioLower.Contains("_gb") || audioLower.Contains("-gb");
                    bool isUs = audioLower.Contains("-us") || audioLower.Contains("_us");

                    if (isUk)
                    {
                        if (string.IsNullOrWhiteSpace(ukPhone) && !string.IsNullOrWhiteSpace(text)) ukPhone = text;
                        if (string.IsNullOrWhiteSpace(ukAudio) && !string.IsNullOrWhiteSpace(audio)) ukAudio = audio;
                    }
                    else if (isUs)
                    {
                        if (string.IsNullOrWhiteSpace(usPhone) && !string.IsNullOrWhiteSpace(text)) usPhone = text;
                        if (string.IsNullOrWhiteSpace(usAudio) && !string.IsNullOrWhiteSpace(audio)) usAudio = audio;
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(ukPhone) && !string.IsNullOrWhiteSpace(genericPhone))
            ukPhone = genericPhone;
        if (string.IsNullOrWhiteSpace(usPhone) && !string.IsNullOrWhiteSpace(genericPhone))
            usPhone = genericPhone;

        return new PronunciationInfo(
            TextNormalizer.FormatIpa(ukPhone),
            TextNormalizer.FormatIpa(usPhone),
            ukAudio,
            usAudio);
    }

    private static string GetString(JsonElement obj, string prop)
    {
        return obj.ValueKind == JsonValueKind.Object &&
               obj.TryGetProperty(prop, out var val) &&
               val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;
    }
}
