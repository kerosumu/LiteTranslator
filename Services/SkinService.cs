using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using LiteTranslator.Models;

namespace LiteTranslator.Services;

public static class SkinService
{
    public sealed record SkinPreset(string Id, string DisplayName, string FileName, double DefaultAnchorX, double DefaultAnchorY);

    public static IReadOnlyList<SkinPreset> DefaultPresets { get; } = new[]
    {
        new SkinPreset("sample_01", "示例空白背景 · Sample（1500×2104）", "sample_wallpaper.png", 0.50, 0.50)
    };

    public const int MinAutoRotateIntervalSeconds = 3;
    public const int MaxAutoRotateIntervalSeconds = 86400; // 24 hours

    public static (int Value, int UnitMultiplier) SplitIntervalForDisplay(int totalSeconds)
    {
        int clamped = Math.Clamp(totalSeconds, MinAutoRotateIntervalSeconds, MaxAutoRotateIntervalSeconds);
        if (clamped >= 3600 && clamped % 3600 == 0) return (clamped / 3600, 3600);
        if (clamped >= 60 && clamped % 60 == 0) return (clamped / 60, 60);
        return (clamped, 1);
    }

    public static int CombineIntervalSeconds(int value, int unitMultiplier)
    {
        int safeUnit = unitMultiplier is 1 or 60 or 3600 ? unitMultiplier : 1;
        long raw = (long)Math.Max(1, value) * safeUnit;
        return (int)Math.Clamp(raw, MinAutoRotateIntervalSeconds, MaxAutoRotateIntervalSeconds);
    }

    public static SkinItem? SelectNextSkin(IReadOnlyList<SkinItem> skins, string? currentSkinPath)
    {
        if (skins == null || skins.Count == 0) return null;
        var valid = skins.Where(s => s != null && !string.IsNullOrWhiteSpace(s.FilePath)).ToList();
        if (valid.Count == 0) return null;
        if (valid.Count == 1) return valid[0];

        int curIdx = -1;
        if (!string.IsNullOrWhiteSpace(currentSkinPath))
        {
            string normCur = currentSkinPath;
            try { normCur = Path.GetFullPath(currentSkinPath); } catch { }
            string curFileName = Path.GetFileName(currentSkinPath);

            for (int i = 0; i < valid.Count; i++)
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(valid[i].FilePath), normCur, StringComparison.OrdinalIgnoreCase))
                    {
                        curIdx = i;
                        break;
                    }
                }
                catch { }
            }
            if (curIdx < 0)
            {
                for (int i = 0; i < valid.Count; i++)
                {
                    if (string.Equals(valid[i].FileName, curFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        curIdx = i;
                        break;
                    }
                }
            }
        }

        return curIdx >= 0 ? valid[(curIdx + 1) % valid.Count] : valid[0];
    }

    public static string ResolveExistingSkinPath(string? configuredPath, string? primaryDir = null, string? fallbackDir = null)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            return string.Empty;

        var trimmed = configuredPath.Trim();
        if (File.Exists(trimmed))
            return Path.GetFullPath(trimmed);

        var fileName = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(fileName))
        {
            var pPath = Path.Combine(primaryDir ?? BundledSkinsDirectory, fileName);
            if (File.Exists(pPath))
                return Path.GetFullPath(pPath);

            var fPath = Path.Combine(fallbackDir ?? SkinsDirectory, fileName);
            if (File.Exists(fPath))
                return Path.GetFullPath(fPath);
        }

        return trimmed;
    }

    public static (double AnchorX, double AnchorY, double FocusX, double FocusY, double Scale) ResolveSkinTransform(
        AppSettings? settings,
        SkinItem item,
        double imgPixelW,
        double imgPixelH,
        double viewW,
        double viewH)
    {
        if (settings != null &&
            (settings.TryGetSkinCropMemory(item.FilePath, out var mem) ||
             settings.TryGetSkinCropMemory(item.FileName, out mem)))
        {
            return (mem.AnchorX, mem.AnchorY, mem.FocusX, mem.FocusY, mem.Scale);
        }

        return ComputeDefaultSkinTransform(item, imgPixelW, imgPixelH, viewW, viewH);
    }

    public static (double AnchorX, double AnchorY, double FocusX, double FocusY, double Scale) ComputeDefaultSkinTransform(
        SkinItem item,
        double imgPixelW,
        double imgPixelH,
        double viewW,
        double viewH)
    {
        double ax = item.DefaultAnchorX;
        double ay = item.DefaultAnchorY;
        double scale = item.IsBuiltInPreset
            ? ComputeAnchoredCoverScale(imgPixelW, imgPixelH, ax, ay, viewW, viewH)
            : ComputeCoverScale(imgPixelW, imgPixelH, viewW, viewH);
        return (ax, ay, 0.50, 0.50, scale);
    }

    public static readonly string[] SupportedImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public sealed class SkinItem
    {
        public string Id { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public bool IsBuiltInPreset { get; set; }
        public bool CanDelete { get; set; }
        public double DefaultAnchorX { get; set; } = 0.50;
        public double DefaultAnchorY { get; set; } = 0.50;
        public System.Windows.Visibility DeleteButtonVisibility =>
            CanDelete ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

        public override string ToString() => DisplayName;
    }

    public static string BundledSkinsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Skins");

    public static List<SkinItem> GetAvailableSkins(string? primaryDir = null, string? fallbackDir = null)
    {
        var pDir = primaryDir ?? BundledSkinsDirectory;
        var fDir = fallbackDir ?? SkinsDirectory;
        var items = new List<SkinItem>();
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var preset in DefaultPresets)
        {
            var pPath = Path.Combine(pDir, preset.FileName);
            var fPath = Path.Combine(fDir, preset.FileName);
            string? resolved = File.Exists(pPath) ? pPath : (File.Exists(fPath) ? fPath : null);
            if (resolved == null) continue;

            seenFileNames.Add(preset.FileName);
            items.Add(new SkinItem
            {
                Id = preset.Id,
                DisplayName = preset.DisplayName,
                FileName = preset.FileName,
                FilePath = Path.GetFullPath(resolved),
                IsBuiltInPreset = true,
                CanDelete = true,
                DefaultAnchorX = preset.DefaultAnchorX,
                DefaultAnchorY = preset.DefaultAnchorY
            });
        }

        var customFiles = new List<string>();
        foreach (var dir in new[] { pDir, fDir })
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file);
                    if (!SupportedImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        continue;
                    var fileName = Path.GetFileName(file);
                    if (seenFileNames.Add(fileName))
                    {
                        customFiles.Add(Path.GetFullPath(file));
                    }
                }
            }
            catch { }
        }

        customFiles.Sort((a, b) =>
        {
            DateTime ta = DateTime.MinValue, tb = DateTime.MinValue;
            try { ta = File.GetLastWriteTimeUtc(a); } catch { }
            try { tb = File.GetLastWriteTimeUtc(b); } catch { }
            int cmp = tb.CompareTo(ta);
            return cmp != 0 ? cmp : string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
        });

        foreach (var fullPath in customFiles)
        {
            items.Add(new SkinItem
            {
                Id = fullPath,
                DisplayName = Path.GetFileNameWithoutExtension(fullPath),
                FileName = Path.GetFileName(fullPath),
                FilePath = fullPath,
                IsBuiltInPreset = false,
                CanDelete = true,
                DefaultAnchorX = 0.50,
                DefaultAnchorY = 0.50
            });
        }

        return items;
    }

    public static bool ValidateSkinName(string? rawName, out string cleanName, out string errorMessage)
    {
        cleanName = string.Empty;
        var trimmed = (rawName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            errorMessage = "背景名称不能为空。";
            return false;
        }
        if (trimmed.Length > 80)
        {
            errorMessage = "背景名称不能超过 80 个字符。";
            return false;
        }
        if (trimmed.StartsWith('.') || trimmed.EndsWith('.'))
        {
            errorMessage = "背景名称不能以点号开头或结尾。";
            return false;
        }
        var invalidChars = Path.GetInvalidFileNameChars();
        if (trimmed.IndexOfAny(invalidChars) >= 0 || trimmed.Contains('/') || trimmed.Contains('\\'))
        {
            errorMessage = "名称不能包含 \\ / : * ? \" < > | 等非法字符。";
            return false;
        }
        if (ReservedDeviceNames.Contains(trimmed))
        {
            errorMessage = "不能使用系统保留名称。";
            return false;
        }

        cleanName = trimmed;
        errorMessage = string.Empty;
        return true;
    }

    public static string? FindExistingSkinByName(string customName, string? primaryDir = null, string? fallbackDir = null)
    {
        var trimmed = (customName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        var dirs = new[] { primaryDir ?? BundledSkinsDirectory, fallbackDir ?? SkinsDirectory }
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file);
                    if (!SupportedImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(Path.GetFileNameWithoutExtension(file), trimmed, StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(file);
                }
            }
            catch { }
        }
        return null;
    }

    private static string ResolveWritableSkinsDirectory(string primaryDir, string fallbackDir)
    {
        try
        {
            Directory.CreateDirectory(primaryDir);
            var probe = Path.Combine(primaryDir, $".write_test_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return primaryDir;
        }
        catch
        {
            Directory.CreateDirectory(fallbackDir);
            return fallbackDir;
        }
    }

    private static string SanitizeFallbackBaseName(string raw)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var chars = (raw ?? string.Empty)
            .Select(c => (invalidChars.Contains(c) || c == '/' || c == '\\') ? '_' : c)
            .ToArray();
        var cleaned = new string(chars).Trim().Trim('.');
        if (cleaned.Length > 80) cleaned = cleaned[..80].Trim().Trim('.');
        if (string.IsNullOrEmpty(cleaned) || ReservedDeviceNames.Contains(cleaned))
            cleaned = $"skin_{DateTime.Now:yyyyMMdd_HHmmss}";
        return cleaned;
    }

    public static bool DeleteSkin(SkinItem item, string? primaryDir = null, string? fallbackDir = null)
    {
        if (item == null) return false;
        var pDir = primaryDir ?? BundledSkinsDirectory;
        var fDir = fallbackDir ?? SkinsDirectory;
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.FilePath))
            candidates.Add(item.FilePath);
        if (!string.IsNullOrWhiteSpace(item.FileName))
        {
            if (!string.IsNullOrWhiteSpace(pDir)) candidates.Add(Path.Combine(pDir, item.FileName));
            if (!string.IsNullOrWhiteSpace(fDir)) candidates.Add(Path.Combine(fDir, item.FileName));
        }

        bool deletedAny = false;
        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            deletedAny = true;
        }
        return deletedAny || string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath);
    }

    public static string? ResolvePresetPath(SkinPreset preset)
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "Assets", "Skins", preset.FileName);
        if (File.Exists(bundled)) return bundled;

        var appData = Path.Combine(SkinsDirectory, preset.FileName);
        if (File.Exists(appData)) return appData;

        return null;
    }

    public static SkinPreset? MatchPresetByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var fileName = Path.GetFileName(path);
        return DefaultPresets.FirstOrDefault(p => p.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
    }

    public static double ComputeAnchoredCoverScale(
        double imgPixelW,
        double imgPixelH,
        double anchorX,
        double anchorY,
        double viewW,
        double viewH)
    {
        if (imgPixelW <= 0 || imgPixelH <= 0 || viewW <= 0 || viewH <= 0)
            return 1.0;

        double clampedX = double.IsNaN(anchorX) ? 0.5 : Math.Clamp(anchorX, 0.0, 1.0);
        double clampedY = double.IsNaN(anchorY) ? 0.5 : Math.Clamp(anchorY, 0.0, 1.0);
        double minSpanX = Math.Max(0.25, Math.Min(clampedX, 1.0 - clampedX));
        double minSpanY = Math.Max(0.25, Math.Min(clampedY, 1.0 - clampedY));
        double sx = (viewW / 2.0) / (imgPixelW * minSpanX);
        double sy = (viewH / 2.0) / (imgPixelH * minSpanY);
        return Math.Clamp(Math.Max(sx, sy), 0.05, 5.00);
    }

    public static string SkinsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteTranslator", "skins");

    public sealed record SkinLayout(double Left, double Top, double Width, double Height);

    public sealed record WindowSnapRect(double Left, double Top, double Width, double Height);

    public static WindowSnapRect ComputeEdgeDoubleClickSnap(
        string direction,
        double imgPixelW,
        double imgPixelH,
        double anchorX,
        double anchorY,
        double scale,
        double curLeft,
        double curTop,
        double curWidth,
        double curHeight,
        double minWidth,
        double minHeight,
        double borderH,
        double borderV,
        double workLeft,
        double workTop,
        double workWidth,
        double workHeight,
        double focusX = 0.5,
        double focusY = 0.5)
    {
        bool changeW = direction.Contains('L') || direction.Contains('R');
        bool changeH = direction.Contains('T') || direction.Contains('B');
        if ((!changeW && !changeH) || imgPixelW <= 0 || imgPixelH <= 0)
            return new WindowSnapRect(curLeft, curTop, curWidth, curHeight);

        double curViewW = Math.Max(1.0, curWidth - borderH);
        double curViewH = Math.Max(1.0, curHeight - borderV);
        var curLayout = ComputeLayout(imgPixelW, imgPixelH, anchorX, anchorY, scale, curViewW, curViewH, focusX, focusY);

        double baseScale = double.IsNaN(scale) ? 0.5 : Math.Clamp(scale, 0.05, 5.00);
        double baseW = imgPixelW * baseScale;
        double baseH = imgPixelH * baseScale;

        double targetInnerW = curLayout.Width;
        double targetInnerH = curLayout.Height;

        // When double-clicking a corner on an already-snapped upscaled window, toggle back to base image size.
        if (changeW && changeH &&
            Math.Abs(curWidth - (curLayout.Width + borderH)) <= 2.0 &&
            Math.Abs(curHeight - (curLayout.Height + borderV)) <= 2.0 &&
            (curLayout.Width > baseW + 1.5 || curLayout.Height > baseH + 1.5))
        {
            targetInnerW = baseW;
            targetInnerH = baseH;
        }

        double maxInnerW = Math.Max(minWidth - borderH, workWidth - borderH);
        double maxInnerH = Math.Max(minHeight - borderV, workHeight - borderV);
        if (changeW && changeH && (targetInnerW > maxInnerW || targetInnerH > maxInnerH))
        {
            double fit = Math.Min(maxInnerW / targetInnerW, maxInnerH / targetInnerH);
            targetInnerW *= fit;
            targetInnerH *= fit;
        }

        double newW = changeW ? Math.Clamp(targetInnerW + borderH, minWidth, Math.Max(minWidth, workWidth)) : curWidth;
        double newH = changeH ? Math.Clamp(targetInnerH + borderV, minHeight, Math.Max(minHeight, workHeight)) : curHeight;

        double newLeft = direction.Contains('L') ? (curLeft + curWidth - newW) : curLeft;
        double newTop = direction.Contains('T') ? (curTop + curHeight - newH) : curTop;

        double maxLeft = workLeft + workWidth - newW;
        double maxTop = workTop + workHeight - newH;
        newLeft = maxLeft >= workLeft ? Math.Clamp(newLeft, workLeft, maxLeft) : workLeft;
        newTop = maxTop >= workTop ? Math.Clamp(newTop, workTop, maxTop) : workTop;

        return new WindowSnapRect(newLeft, newTop, newW, newH);
    }

    public sealed record CropResizeResult(double AnchorX, double AnchorY, double Scale);

    public static (double AnchorX, double AnchorY) ClampAnchorToImage(
        double imgPixelW,
        double imgPixelH,
        double anchorX,
        double anchorY,
        double scale,
        double viewW,
        double viewH,
        double focusX = 0.5,
        double focusY = 0.5)
    {
        double ax = double.IsNaN(anchorX) ? 0.5 : Math.Clamp(anchorX, 0.0, 1.0);
        double ay = double.IsNaN(anchorY) ? 0.5 : Math.Clamp(anchorY, 0.0, 1.0);
        if (imgPixelW <= 0 || imgPixelH <= 0 || viewW <= 0 || viewH <= 0 || double.IsNaN(scale) || scale <= 0)
            return (ax, ay);

        double fx = double.IsNaN(focusX) ? 0.5 : Math.Clamp(focusX, 0.0, 1.0);
        double fy = double.IsNaN(focusY) ? 0.5 : Math.Clamp(focusY, 0.0, 1.0);
        double boxFracW = Math.Min(1.0, viewW / (imgPixelW * scale));
        double boxFracH = Math.Min(1.0, viewH / (imgPixelH * scale));
        double minAx = fx * boxFracW;
        double maxAx = 1.0 - (1.0 - fx) * boxFracW;
        double minAy = fy * boxFracH;
        double maxAy = 1.0 - (1.0 - fy) * boxFracH;
        return (minAx <= maxAx ? Math.Clamp(ax, minAx, maxAx) : fx,
                minAy <= maxAy ? Math.Clamp(ay, minAy, maxAy) : fy);
    }

    public static CropResizeResult ComputeCornerResize(
        double imgPixelW,
        double imgPixelH,
        double viewW,
        double viewH,
        double fixedImgX,
        double fixedImgY,
        double signX,
        double signY,
        double targetImgX,
        double targetImgY,
        double minScale,
        double maxScale,
        double focusX = 0.5,
        double focusY = 0.5)
    {
        double safeMinScale = Math.Max(0.05, Math.Min(minScale, maxScale));
        double safeMaxScale = Math.Max(safeMinScale, maxScale);
        if (imgPixelW <= 0 || imgPixelH <= 0 || viewW <= 0 || viewH <= 0)
            return new CropResizeResult(0.5, 0.5, safeMinScale);

        double fx = double.IsNaN(focusX) ? 0.5 : Math.Clamp(focusX, 0.0, 1.0);
        double fy = double.IsNaN(focusY) ? 0.5 : Math.Clamp(focusY, 0.0, 1.0);
        double aspect = viewW / viewH;
        double rawW = (targetImgX - fixedImgX) * signX;
        double rawH = (targetImgY - fixedImgY) * signY;
        double desiredH = (rawW * aspect + rawH) / (aspect * aspect + 1.0);

        double availW = signX > 0 ? (imgPixelW - fixedImgX) : fixedImgX;
        double availH = signY > 0 ? (imgPixelH - fixedImgY) : fixedImgY;
        double maxH = Math.Min(viewH / safeMinScale, Math.Min(availH, availW / aspect));
        double minH = Math.Max(1.0, Math.Min(viewH / safeMaxScale, maxH));
        double finalH = Math.Clamp(desiredH, minH, Math.Max(minH, maxH));

        double finalScale = Math.Clamp(viewH / finalH, safeMinScale, safeMaxScale);
        double edgeMinScale = Math.Max(viewW / Math.Max(1.0, availW), viewH / Math.Max(1.0, availH));
        if (edgeMinScale <= safeMaxScale)
            finalScale = Math.Max(finalScale, edgeMinScale);

        double boxW = viewW / finalScale;
        double boxH = viewH / finalScale;
        double newLeft = signX > 0 ? fixedImgX : (fixedImgX - boxW);
        double newTop = signY > 0 ? fixedImgY : (fixedImgY - boxH);

        return new CropResizeResult(
            Math.Clamp((newLeft + fx * boxW) / imgPixelW, 0.0, 1.0),
            Math.Clamp((newTop + fy * boxH) / imgPixelH, 0.0, 1.0),
            finalScale);
    }

    public static SkinLayout ComputeLayout(
        double imgPixelW,
        double imgPixelH,
        double anchorX,
        double anchorY,
        double scale,
        double viewW,
        double viewH,
        double focusX = 0.5,
        double focusY = 0.5)
    {
        if (imgPixelW <= 0 || imgPixelH <= 0 || viewW <= 0 || viewH <= 0)
            return new SkinLayout(0, 0, Math.Max(0, viewW), Math.Max(0, viewH));

        double clampedAnchorX = double.IsNaN(anchorX) ? 0.5 : Math.Clamp(anchorX, 0.0, 1.0);
        double clampedAnchorY = double.IsNaN(anchorY) ? 0.5 : Math.Clamp(anchorY, 0.0, 1.0);
        double fx = double.IsNaN(focusX) ? 0.5 : Math.Clamp(focusX, 0.0, 1.0);
        double fy = double.IsNaN(focusY) ? 0.5 : Math.Clamp(focusY, 0.0, 1.0);
        double baseScale = double.IsNaN(scale) ? 0.5 : Math.Clamp(scale, 0.05, 5.00);
        double minCoverScale = Math.Max(viewW / imgPixelW, viewH / imgPixelH);
        double effectiveScale = Math.Max(baseScale, minCoverScale);

        double w = imgPixelW * effectiveScale;
        double h = imgPixelH * effectiveScale;
        double rawLeft = (fx * viewW) - (clampedAnchorX * w);
        double rawTop = (fy * viewH) - (clampedAnchorY * h);
        double left = Math.Clamp(rawLeft, Math.Min(0.0, viewW - w), 0.0);
        double top = Math.Clamp(rawTop, Math.Min(0.0, viewH - h), 0.0);
        return new SkinLayout(left, top, w, h);
    }

    public static double ComputeCoverScale(double imgPixelW, double imgPixelH, double viewW, double viewH)
    {
        if (imgPixelW <= 0 || imgPixelH <= 0 || viewW <= 0 || viewH <= 0)
            return 1.0;

        return Math.Clamp(Math.Max(viewW / imgPixelW, viewH / imgPixelH), 0.05, 5.00);
    }

    public static BitmapImage? LoadBitmapUnlocked(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static string ImportSkinImage(string sourcePath) =>
        ImportSkinImage(sourcePath, customName: null, overwrite: true, primaryDir: null, fallbackDir: null);

    public static string ImportSkinImage(
        string sourcePath,
        string? customName = null,
        bool overwrite = true,
        string? primaryDir = null,
        string? fallbackDir = null)
    {
        var targetDir = ResolveWritableSkinsDirectory(primaryDir ?? BundledSkinsDirectory, fallbackDir ?? SkinsDirectory);

        var fullSource = Path.GetFullPath(sourcePath);
        var ext = Path.GetExtension(fullSource).ToLowerInvariant();
        if (!SupportedImageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            ext = ".png";

        string baseName;
        if (!string.IsNullOrWhiteSpace(customName) && ValidateSkinName(customName, out var cleanName, out _))
        {
            baseName = cleanName;
        }
        else
        {
            baseName = SanitizeFallbackBaseName(Path.GetFileNameWithoutExtension(fullSource));
        }

        if (!overwrite && FindExistingSkinByName(baseName, targetDir, targetDir) != null)
            throw new IOException("已存在同名背景。");

        var destPath = Path.Combine(targetDir, baseName + ext);
        var fullDest = Path.GetFullPath(destPath);

        if (!string.Equals(fullSource, fullDest, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var otherExt in SupportedImageExtensions)
            {
                if (string.Equals(otherExt, ext, StringComparison.OrdinalIgnoreCase)) continue;
                var dupPath = Path.Combine(targetDir, baseName + otherExt);
                if (File.Exists(dupPath) && !string.Equals(Path.GetFullPath(dupPath), fullSource, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.SetAttributes(dupPath, FileAttributes.Normal);
                        File.Delete(dupPath);
                    }
                    catch { }
                }
            }
            File.Copy(fullSource, fullDest, overwrite: true);
        }

        try { File.SetLastWriteTimeUtc(fullDest, DateTime.UtcNow); } catch { }
        return fullDest;
    }
}
