using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LiteTranslator.Models;

public sealed class SkinCropMemoryEntry
{
    public double AnchorX { get; set; } = 0.50;
    public double AnchorY { get; set; } = 0.50;
    public double FocusX { get; set; } = 0.50;
    public double FocusY { get; set; } = 0.50;
    public double Scale { get; set; } = 0.50;

    public void Normalize()
    {
        if (double.IsNaN(AnchorX) || AnchorX < 0.00) AnchorX = 0.00;
        if (AnchorX > 1.00) AnchorX = 1.00;
        if (double.IsNaN(AnchorY) || AnchorY < 0.00) AnchorY = 0.00;
        if (AnchorY > 1.00) AnchorY = 1.00;
        if (double.IsNaN(FocusX) || FocusX < 0.00) FocusX = 0.50;
        if (FocusX > 1.00) FocusX = 1.00;
        if (double.IsNaN(FocusY) || FocusY < 0.00) FocusY = 0.50;
        if (FocusY > 1.00) FocusY = 1.00;
        if (double.IsNaN(Scale) || Scale < 0.05) Scale = 0.05;
        if (Scale > 5.00) Scale = 5.00;

        AnchorX = Math.Round(AnchorX, 4);
        AnchorY = Math.Round(AnchorY, 4);
        FocusX = Math.Round(FocusX, 4);
        FocusY = Math.Round(FocusY, 4);
        Scale = Math.Round(Scale, 4);
    }

    public SkinCropMemoryEntry Clone()
    {
        var copy = new SkinCropMemoryEntry
        {
            AnchorX = AnchorX,
            AnchorY = AnchorY,
            FocusX = FocusX,
            FocusY = FocusY,
            Scale = Scale
        };
        copy.Normalize();
        return copy;
    }
}

public sealed class AppSettings
{
    public const string OldDefaultGeminiPrompt =
        "请将以下内容翻译为自然准确的简体中文。如果是单词，请给出音标、常见词性与中文释义及1个简短例句；如果是句子或段落，请直接给出流畅的中文译文：\n\n{text}";

    public const string DefaultGeminiPrompt =
        "请将以下内容翻译为自然准确的简体中文。如果是单词，请给出音标、常见词性、中文释义、1个简短的例句、该词在“CET4”“CET6”“IELTS”“TOEFL”中是否出现过及出现频率，并且给出词根词缀联想记忆法、派生词、近似词对比、柯林斯释义，若有则同时给出该词的常用词组；如果是句子或段落，请直接给出流畅的中文译文：\n\n{text}";

    public string ActiveEngine { get; set; } = "Google";
    public bool AutoTranslateOnSelect { get; set; } = true;
    /// <summary>AutoSelect | RightClick | HotkeyOnly</summary>
    public string TriggerMode { get; set; } = "AutoSelect";
    public bool TopMost { get; set; } = true;
    public bool HorizontalLayout { get; set; } = false;
    public bool MergePdfLineBreaks { get; set; } = true;
    public double WindowOpacity { get; set; } = 0.97;
    public double PronunciationVolume { get; set; } = 1.50;
    public bool DarkMode { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = false;

    public string AppIconMainColor { get; set; } = "ClassicBlue";
    public string AppIconBadgeColor { get; set; } = "GlacierCyan";

    public bool SkinEnabled { get; set; } = false;
    public string SkinImagePath { get; set; } = string.Empty;
    public double SkinAnchorX { get; set; } = 0.50;
    public double SkinAnchorY { get; set; } = 0.50;
    public double SkinFocusX { get; set; } = 0.50;
    public double SkinFocusY { get; set; } = 0.50;
    public double SkinScale { get; set; } = 0.50;
    public double SkinOverlayOpacity { get; set; } = 0.45;
    public bool SkinAutoRotateEnabled { get; set; } = false;
    /// <summary>Interval | OnRestore | OnStartup</summary>
    public string SkinAutoRotateMode { get; set; } = "Interval";
    public int SkinAutoRotateIntervalSeconds { get; set; } = 300;
    public Dictionary<string, SkinCropMemoryEntry> SkinCropMemory { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string GetSkinMemoryKey(string? skinPathOrFileName)
    {
        if (string.IsNullOrWhiteSpace(skinPathOrFileName))
            return string.Empty;
        return Path.GetFileName(skinPathOrFileName.Trim()).Trim();
    }

    public bool TryGetSkinCropMemory(string? skinPathOrFileName, out SkinCropMemoryEntry entry)
    {
        entry = new SkinCropMemoryEntry();
        var key = GetSkinMemoryKey(skinPathOrFileName);
        if (string.IsNullOrEmpty(key) || SkinCropMemory == null || SkinCropMemory.Count == 0)
            return false;

        if (SkinCropMemory.TryGetValue(key, out var found) && found != null)
        {
            entry = found.Clone();
            return true;
        }

        foreach (var kv in SkinCropMemory)
        {
            if (kv.Value != null && string.Equals(GetSkinMemoryKey(kv.Key), key, StringComparison.OrdinalIgnoreCase))
            {
                entry = kv.Value.Clone();
                return true;
            }
        }
        return false;
    }

    public void SetSkinCropMemory(string? skinPathOrFileName, double anchorX, double anchorY, double focusX, double focusY, double scale)
    {
        var key = GetSkinMemoryKey(skinPathOrFileName);
        if (string.IsNullOrEmpty(key))
            return;

        if (SkinCropMemory == null)
        {
            SkinCropMemory = new Dictionary<string, SkinCropMemoryEntry>(StringComparer.OrdinalIgnoreCase);
        }
        else if (!ReferenceEquals(SkinCropMemory.Comparer, StringComparer.OrdinalIgnoreCase))
        {
            var rebuilt = new Dictionary<string, SkinCropMemoryEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in SkinCropMemory)
            {
                var k = GetSkinMemoryKey(kv.Key);
                if (!string.IsNullOrEmpty(k) && kv.Value != null)
                    rebuilt[k] = kv.Value.Clone();
            }
            SkinCropMemory = rebuilt;
        }

        var entry = new SkinCropMemoryEntry
        {
            AnchorX = anchorX,
            AnchorY = anchorY,
            FocusX = focusX,
            FocusY = focusY,
            Scale = scale
        };
        entry.Normalize();
        SkinCropMemory[key] = entry;
    }

    public bool RemoveSkinCropMemory(string? skinPathOrFileName)
    {
        var key = GetSkinMemoryKey(skinPathOrFileName);
        if (string.IsNullOrEmpty(key) || SkinCropMemory == null || SkinCropMemory.Count == 0)
            return false;

        bool removed = false;
        var keysToRemove = new List<string>();
        foreach (var k in SkinCropMemory.Keys)
        {
            if (string.Equals(GetSkinMemoryKey(k), key, StringComparison.OrdinalIgnoreCase))
                keysToRemove.Add(k);
        }
        foreach (var k in keysToRemove)
        {
            removed |= SkinCropMemory.Remove(k);
        }
        return removed;
    }

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 320;
    public double WindowHeight { get; set; } = 225;

    public string BaiduAppId { get; set; } = string.Empty;
    public string BaiduSecretKey { get; set; } = string.Empty;

    public string DeepLApiKey { get; set; } = string.Empty;
    public string DeepLXUrl { get; set; } = string.Empty;

    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = "gemini-2.5-flash";
    public bool GeminiAppAutoSubmit { get; set; } = true;
    public bool GeminiSyncIeltsNotebook { get; set; } = true;
    public string GeminiIeltsNotebookName { get; set; } = "IELTS learning";
    public string GeminiPromptTemplate { get; set; } = DefaultGeminiPrompt;

    /// <summary>AltQ | CtrlShiftQ | F1</summary>
    public string HotkeyMode { get; set; } = "AltQ";

    public static string DefaultFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteTranslator", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        var filePath = path ?? DefaultFilePath;
        try
        {
            if (File.Exists(filePath))
            {
                var json = File.ReadAllText(filePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    bool migrated = loaded.MigrateLegacyDefaults();
                    loaded.Normalize();
                    if (loaded.SkinEnabled && !string.IsNullOrWhiteSpace(loaded.SkinImagePath) && loaded.SkinCropMemory.Count == 0)
                    {
                        loaded.SetSkinCropMemory(
                            loaded.SkinImagePath,
                            loaded.SkinAnchorX,
                            loaded.SkinAnchorY,
                            loaded.SkinFocusX,
                            loaded.SkinFocusY,
                            loaded.SkinScale);
                    }
                    if (migrated)
                    {
                        try { loaded.Save(filePath); } catch { }
                    }
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if corrupted.
        }
        var defaults = new AppSettings();
        defaults.Normalize();
        return defaults;
    }

    public bool MigrateLegacyDefaults()
    {
        bool changed = false;
        if (string.Equals(GeminiPromptTemplate?.Trim(), OldDefaultGeminiPrompt.Trim(), StringComparison.Ordinal))
        {
            GeminiPromptTemplate = DefaultGeminiPrompt;
            changed = true;
        }
        return changed;
    }

    public void Save(string? path = null)
    {
        Normalize();
        var filePath = path ?? DefaultFilePath;
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var tmp = filePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, filePath, overwrite: true);
    }

    public void Normalize()
    {
        if (ActiveEngine is not ("Google" or "Baidu" or "Youdao" or "DeepL" or "Oxford" or "Collins" or "Gemini"))
            ActiveEngine = "Google";
        if (TriggerMode is not ("AutoSelect" or "RightClick" or "HotkeyOnly"))
            TriggerMode = "AutoSelect";
        if (HotkeyMode is not ("AltQ" or "CtrlShiftQ" or "F1"))
            HotkeyMode = "AltQ";
        if (double.IsNaN(WindowOpacity) || WindowOpacity < 0.20) WindowOpacity = 0.20;
        if (WindowOpacity > 1.00) WindowOpacity = 1.00;
        if (double.IsNaN(PronunciationVolume) || PronunciationVolume < 0.00) PronunciationVolume = 0.00;
        if (PronunciationVolume > 10.00) PronunciationVolume = 10.00;
        AppIconMainColor = LiteTranslator.Services.AppIconService.NormalizeMainColorId(AppIconMainColor);
        AppIconBadgeColor = LiteTranslator.Services.AppIconService.NormalizeBadgeColorId(AppIconBadgeColor);
        if (double.IsNaN(SkinAnchorX) || SkinAnchorX < 0.00) SkinAnchorX = 0.00;
        if (SkinAnchorX > 1.00) SkinAnchorX = 1.00;
        if (double.IsNaN(SkinAnchorY) || SkinAnchorY < 0.00) SkinAnchorY = 0.00;
        if (SkinAnchorY > 1.00) SkinAnchorY = 1.00;
        if (double.IsNaN(SkinFocusX) || SkinFocusX < 0.00) SkinFocusX = 0.50;
        if (SkinFocusX > 1.00) SkinFocusX = 1.00;
        if (double.IsNaN(SkinFocusY) || SkinFocusY < 0.00) SkinFocusY = 0.50;
        if (SkinFocusY > 1.00) SkinFocusY = 1.00;
        if (double.IsNaN(SkinScale) || SkinScale < 0.05) SkinScale = 0.05;
        if (SkinScale > 5.00) SkinScale = 5.00;
        if (double.IsNaN(SkinOverlayOpacity) || SkinOverlayOpacity < 0.00) SkinOverlayOpacity = 0.00;
        if (SkinOverlayOpacity > 0.90) SkinOverlayOpacity = 0.90;
        if (SkinAutoRotateMode is not ("Interval" or "OnRestore" or "OnStartup"))
            SkinAutoRotateMode = "Interval";
        if (SkinAutoRotateIntervalSeconds < LiteTranslator.Services.SkinService.MinAutoRotateIntervalSeconds)
            SkinAutoRotateIntervalSeconds = LiteTranslator.Services.SkinService.MinAutoRotateIntervalSeconds;
        if (SkinAutoRotateIntervalSeconds > LiteTranslator.Services.SkinService.MaxAutoRotateIntervalSeconds)
            SkinAutoRotateIntervalSeconds = LiteTranslator.Services.SkinService.MaxAutoRotateIntervalSeconds;
        SkinImagePath ??= string.Empty;
        var normalizedMemory = new Dictionary<string, SkinCropMemoryEntry>(StringComparer.OrdinalIgnoreCase);
        if (SkinCropMemory != null)
        {
            foreach (var kv in SkinCropMemory)
            {
                var k = GetSkinMemoryKey(kv.Key);
                if (string.IsNullOrEmpty(k) || kv.Value == null)
                    continue;
                normalizedMemory[k] = kv.Value.Clone();
            }
        }
        SkinCropMemory = normalizedMemory;
        if (WindowWidth < 210 || double.IsNaN(WindowWidth)) WindowWidth = 320;
        if (WindowHeight < 150 || double.IsNaN(WindowHeight)) WindowHeight = 225;
        if (string.IsNullOrWhiteSpace(GeminiModel)) GeminiModel = "gemini-2.5-flash";
        if (string.IsNullOrWhiteSpace(GeminiIeltsNotebookName)) GeminiIeltsNotebookName = "IELTS learning";
        if (string.IsNullOrWhiteSpace(GeminiPromptTemplate)) GeminiPromptTemplate = DefaultGeminiPrompt;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
}
