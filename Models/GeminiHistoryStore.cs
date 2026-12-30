using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LiteTranslator.Models;

public sealed class GeminiHistoryEntry
{
    public string NormalizedKey { get; set; } = string.Empty;
    public string OriginalText { get; set; } = string.Empty;
    public string ChatUrl { get; set; } = string.Empty;
    public string ChatTitle { get; set; } = string.Empty;
    public DateTime FirstQueriedUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastQueriedUtc { get; set; } = DateTime.UtcNow;
    public int QueryCount { get; set; } = 1;
    public bool NotebookSyncRequested { get; set; }
}

public sealed class GeminiHistoryStore
{
    private readonly object _lock = new();
    private List<GeminiHistoryEntry> _entries = new();
    private readonly string _filePath;

    public static string DefaultFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteTranslator", "gemini_history.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private GeminiHistoryStore(string filePath)
    {
        _filePath = filePath;
    }

    public static string NormalizeKey(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim().ToLowerInvariant();
    }

    public static GeminiHistoryStore Load(string? path = null)
    {
        var store = new GeminiHistoryStore(path ?? DefaultFilePath);
        try
        {
            if (File.Exists(store._filePath))
            {
                var json = File.ReadAllText(store._filePath);
                var list = JsonSerializer.Deserialize<List<GeminiHistoryEntry>>(json, JsonOptions);
                if (list != null)
                    store._entries = list;
            }
        }
        catch
        {
            // Fall back to empty history if file is malformed.
        }
        return store;
    }

    public void Save(string? path = null)
    {
        var target = path ?? _filePath;
        List<GeminiHistoryEntry> snapshot;
        lock (_lock)
        {
            snapshot = _entries.ToList();
        }
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        var tmp = target + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, target, overwrite: true);
    }

    public GeminiHistoryEntry? Find(string text)
    {
        var key = NormalizeKey(text);
        if (string.IsNullOrEmpty(key)) return null;
        lock (_lock)
        {
            return _entries.FirstOrDefault(e => string.Equals(e.NormalizedKey, key, StringComparison.Ordinal));
        }
    }

    public GeminiHistoryEntry Upsert(string text, string? chatUrl = null, string? chatTitle = null, bool notebookSyncRequested = false)
    {
        var key = NormalizeKey(text);
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            var existing = _entries.FirstOrDefault(e => string.Equals(e.NormalizedKey, key, StringComparison.Ordinal));
            if (existing != null)
            {
                existing.OriginalText = text.Trim();
                existing.LastQueriedUtc = now;
                existing.QueryCount++;
                if (!string.IsNullOrWhiteSpace(chatUrl)) existing.ChatUrl = chatUrl.Trim();
                if (!string.IsNullOrWhiteSpace(chatTitle)) existing.ChatTitle = chatTitle.Trim();
                if (notebookSyncRequested) existing.NotebookSyncRequested = true;
                return existing;
            }

            var created = new GeminiHistoryEntry
            {
                NormalizedKey = key,
                OriginalText = text.Trim(),
                ChatUrl = chatUrl?.Trim() ?? string.Empty,
                ChatTitle = chatTitle?.Trim() ?? string.Empty,
                FirstQueriedUtc = now,
                LastQueriedUtc = now,
                QueryCount = 1,
                NotebookSyncRequested = notebookSyncRequested
            };
            _entries.Insert(0, created);
            return created;
        }
    }

    public bool UpdateChatInfo(string text, string chatUrl, string chatTitle)
    {
        var key = NormalizeKey(text);
        if (string.IsNullOrEmpty(key) || string.IsNullOrWhiteSpace(chatUrl)) return false;
        lock (_lock)
        {
            var existing = _entries.FirstOrDefault(e => string.Equals(e.NormalizedKey, key, StringComparison.Ordinal));
            if (existing == null) return false;
            existing.ChatUrl = chatUrl.Trim();
            if (!string.IsNullOrWhiteSpace(chatTitle)) existing.ChatTitle = chatTitle.Trim();
            existing.LastQueriedUtc = DateTime.UtcNow;
            return true;
        }
    }

    public int Count
    {
        get
        {
            lock (_lock) return _entries.Count;
        }
    }
}
