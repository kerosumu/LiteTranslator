using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Media = System.Windows.Media;

namespace LiteTranslator.Services;

public static class AppIconService
{
    public sealed record IconColorPreset(
        string Id,
        string DisplayName,
        bool IsMulticolor,
        bool UseOriginalBlue,
        Drawing.Color C1,
        Drawing.Color C2,
        Drawing.Color C3,
        Drawing.Color RimColor,
        bool IsOfficialTextured = false)
    {
        private Media.Brush? _swatchBrush;

        public Media.Brush SwatchBrush
        {
            get
            {
                if (_swatchBrush != null) return _swatchBrush;
                var grad = new Media.LinearGradientBrush
                {
                    StartPoint = IsOfficialTextured ? new System.Windows.Point(0.5, 0) : new System.Windows.Point(0, 0),
                    EndPoint = IsOfficialTextured ? new System.Windows.Point(0.5, 1) : new System.Windows.Point(1, 1)
                };
                if (IsMulticolor)
                {
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(66, 133, 244), 0.00));
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(52, 168, 83), 0.35));
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(251, 188, 5), 0.68));
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(234, 67, 53), 1.00));
                }
                else
                {
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(C1.R, C1.G, C1.B), 0.0));
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(C2.R, C2.G, C2.B), 0.5));
                    grad.GradientStops.Add(new Media.GradientStop(Media.Color.FromRgb(C3.R, C3.G, C3.B), 1.0));
                }
                grad.Freeze();
                _swatchBrush = grad;
                return grad;
            }
        }
    }

    public static IReadOnlyList<IconColorPreset> MainColorPresets { get; } = new[]
    {
        new IconColorPreset("ClassicBlue",      "经典钴蓝",   false, true,  Rgb(0x3B,0x82,0xF6), Rgb(0x25,0x63,0xEB), Rgb(0x1D,0x4E,0xD8), Rgba(115,0x1E,0x3A,0x8A)),
        new IconColorPreset("Multicolor",       "流光四彩",   true,  false, Rgb(0x10,0xB9,0x81), Rgb(0x3B,0x82,0xF6), Rgb(0xF4,0x3F,0x5E), Rgba(115,0x1E,0x3A,0x8A)),
        new IconColorPreset("OfficialZenith",   "天穹冰蓝",   false, false, Rgb(0xEA,0xF5,0xFF), Rgb(0x72,0xB9,0xFF), Rgb(0x22,0x72,0xF4), Rgba(115,0x1D,0x4E,0xD8), IsOfficialTextured: true),
        new IconColorPreset("OfficialGraphite", "石墨深灰",   false, false, Rgb(0xE6,0xE8,0xEC), Rgb(0x91,0x98,0xA4), Rgb(0x46,0x4D,0x58), Rgba(125,0x33,0x41,0x55), IsOfficialTextured: true),
        new IconColorPreset("AuroraCyan",       "极光海蓝",   false, false, Rgb(0x38,0xBD,0xF8), Rgb(0x0E,0xA5,0xE9), Rgb(0x03,0x69,0xA1), Rgba(115,0x0C,0x4A,0x6E)),
        new IconColorPreset("GeminiViolet",     "星云幻紫",   false, false, Rgb(0xC0,0x84,0xFC), Rgb(0x81,0x8C,0xF8), Rgb(0x4F,0x46,0xE5), Rgba(115,0x37,0x30,0xA3)),
        new IconColorPreset("SakuraRose",       "樱绯渐变",   false, false, Rgb(0xFB,0x71,0x85), Rgb(0xEC,0x48,0x99), Rgb(0xBE,0x18,0x5D), Rgba(115,0x9D,0x17,0x4D)),
        new IconColorPreset("ScarletCrimson",   "宝石绯红",   false, false, Rgb(0xF8,0x71,0x71), Rgb(0xDC,0x26,0x26), Rgb(0x99,0x1B,0x1B), Rgba(115,0x7F,0x1D,0x1D)),
        new IconColorPreset("EmeraldMint",      "翡翠青绿",   false, false, Rgb(0x34,0xD3,0x99), Rgb(0x10,0xB9,0x81), Rgb(0x04,0x78,0x57), Rgba(115,0x06,0x5F,0x46)),
        new IconColorPreset("SunsetAmber",      "落日鎏金",   false, false, Rgb(0xFC,0xD3,0x4D), Rgb(0xF5,0x9E,0x0B), Rgb(0xEA,0x58,0x0C), Rgba(115,0xB4,0x53,0x09))
    };

    public static IReadOnlyList<IconColorPreset> BadgeColorPresets { get; } = new[]
    {
        new IconColorPreset("GlacierCyan",   "冰川青蓝",       false, false, Rgb(0x67,0xE8,0xF9), Rgb(0x38,0xBD,0xF8), Rgb(0x02,0x84,0xC7), Rgba(115,0x03,0x69,0xA1)),
        new IconColorPreset("WarmGold",      "暖金琥珀（黄）", false, false, Rgb(0xFD,0xE0,0x47), Rgb(0xF5,0x9E,0x0B), Rgb(0xEA,0x58,0x0C), Rgba(115,0xB4,0x53,0x09)),
        new IconColorPreset("FrostSilver",   "冰晶银白",       false, false, Rgb(0xFF,0xFF,0xFF), Rgb(0xE0,0xF2,0xFE), Rgb(0x94,0xA3,0xB8), Rgba(130,0x47,0x55,0x69)),
        new IconColorPreset("NebulaIndigo",  "星云紫蓝",       false, false, Rgb(0xC4,0xB5,0xFD), Rgb(0x81,0x8C,0xF8), Rgb(0x4F,0x46,0xE5), Rgba(115,0x37,0x30,0xA3)),
        new IconColorPreset("MintTeal",      "薄荷青绿",       false, false, Rgb(0x5E,0xEA,0xD4), Rgb(0x2D,0xD4,0xBF), Rgb(0x0D,0x94,0x88), Rgba(115,0x0F,0x76,0x6E)),
        new IconColorPreset("RoyalBlue",     "皇家宝蓝",       false, false, Rgb(0x60,0xA5,0xFA), Rgb(0x25,0x63,0xEB), Rgb(0x1D,0x4E,0xD8), Rgba(115,0x1E,0x3A,0x8A)),
        new IconColorPreset("SakuraPink",    "樱花粉桃",       false, false, Rgb(0xFB,0xCF,0xE8), Rgb(0xF4,0x72,0xB6), Rgb(0xDB,0x27,0x77), Rgba(115,0x9D,0x17,0x4D)),
        new IconColorPreset("CoralFlame",    "珊瑚橘红",       false, false, Rgb(0xFD,0xA4,0xAF), Rgb(0xFB,0x71,0x85), Rgb(0xE1,0x1D,0x48), Rgba(115,0x9F,0x12,0x39)),
        new IconColorPreset("ChampagneGold", "香槟玫瑰金",     false, false, Rgb(0xFE,0xF3,0xC7), Rgb(0xF3,0xC6,0x9F), Rgb(0xD9,0x77,0x57), Rgba(115,0x9A,0x34,0x12))
    };

    private static readonly object ResourceLock = new();
    private static byte[]? _blueBaseBytes;
    private static byte[]? _multiBaseBytes;

    private static Drawing.Color Rgb(byte r, byte g, byte b) => Drawing.Color.FromArgb(255, r, g, b);
    private static Drawing.Color Rgba(byte a, byte r, byte g, byte b) => Drawing.Color.FromArgb(a, r, g, b);

    public static string NormalizeMainColorId(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var match = MainColorPresets.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match.Id;
        }
        return "ClassicBlue";
    }

    public static string NormalizeBadgeColorId(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var match = BadgeColorPresets.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match.Id;
        }
        return "GlacierCyan";
    }

    private static byte[] LoadResourceBytes(string packUri, string fallbackFileName)
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri(packUri));
            if (info != null)
            {
                using var s = info.Stream;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
        catch { }

        var diskPath = Path.Combine(AppContext.BaseDirectory, "Assets", fallbackFileName);
        if (File.Exists(diskPath))
            return File.ReadAllBytes(diskPath);

        throw new FileNotFoundException($"Missing icon asset: {fallbackFileName}");
    }

    private static Bitmap LoadBaseBitmap(bool multicolor)
    {
        byte[] bytes;
        lock (ResourceLock)
        {
            if (multicolor)
            {
                _multiBaseBytes ??= LoadResourceBytes("pack://application:,,,/Assets/app_multicolor_base_256.png", "app_multicolor_base_256.png");
                bytes = _multiBaseBytes;
            }
            else
            {
                _blueBaseBytes ??= LoadResourceBytes("pack://application:,,,/Assets/app_blue_base_256.png", "app_blue_base_256.png");
                bytes = _blueBaseBytes;
            }
        }

        using var ms = new MemoryStream(bytes, writable: false);
        using var tmp = new Bitmap(ms);
        var copy = new Bitmap(256, 256, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Drawing.Color.Transparent);
        g.DrawImage(tmp, 0, 0, 256, 256);
        return copy;
    }

    private static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float r)
    {
        var gp = new GraphicsPath();
        float d = r * 2f;
        gp.AddArc(x, y, d, d, 180, 90);
        gp.AddArc(x + w - d, y, d, d, 270, 90);
        gp.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        gp.AddArc(x, y + h - d, d, d, 90, 90);
        gp.CloseFigure();
        return gp;
    }

    private static Bitmap CreateRecoloredMainBitmap(Bitmap alphaSource, IconColorPreset preset)
    {
        var result = new Bitmap(256, 256, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(result))
        using (var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
            new PointF(0, 0),
            new PointF(256, 256),
            preset.C1,
            preset.C3))
        {
            grad.WrapMode = WrapMode.TileFlipXY;
            grad.InterpolationColors = new ColorBlend
            {
                Colors = new[] { preset.C1, preset.C2, preset.C3 },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            g.FillRectangle(grad, 0, 0, 256, 256);
        }

        var rect = new Rectangle(0, 0, 256, 256);
        var srcData = alphaSource.LockBits(rect, ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
        var dstData = result.LockBits(rect, ImageLockMode.ReadWrite, Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int byteCount = Math.Abs(srcData.Stride) * 256;
            var srcBuf = new byte[byteCount];
            var dstBuf = new byte[byteCount];
            Marshal.Copy(srcData.Scan0, srcBuf, 0, byteCount);
            Marshal.Copy(dstData.Scan0, dstBuf, 0, byteCount);

            for (int i = 0; i < byteCount; i += 4)
            {
                byte alpha = srcBuf[i + 3];
                if (alpha == 0)
                {
                    dstBuf[i] = 0;
                    dstBuf[i + 1] = 0;
                    dstBuf[i + 2] = 0;
                    dstBuf[i + 3] = 0;
                }
                else
                {
                    // Subtle 3D shading transfer from original blue contour luminance (mid ~ 140)
                    double origLum = (0.114 * srcBuf[i] + 0.587 * srcBuf[i + 1] + 0.299 * srcBuf[i + 2]) / 255.0;
                    double shade = Math.Clamp(0.88 + (origLum - 0.35) * 0.48, 0.80, 1.18);
                    dstBuf[i] = (byte)Math.Clamp((int)Math.Round(dstBuf[i] * shade), 0, 255);
                    dstBuf[i + 1] = (byte)Math.Clamp((int)Math.Round(dstBuf[i + 1] * shade), 0, 255);
                    dstBuf[i + 2] = (byte)Math.Clamp((int)Math.Round(dstBuf[i + 2] * shade), 0, 255);
                    dstBuf[i + 3] = alpha;
                }
            }
            Marshal.Copy(dstBuf, 0, dstData.Scan0, byteCount);
        }
        finally
        {
            alphaSource.UnlockBits(srcData);
            result.UnlockBits(dstData);
        }
        return result;
    }

    private static Bitmap CreateOfficialTexturedMainBitmap(Bitmap alphaSource, IconColorPreset preset)
    {
        var result = new Bitmap(256, 256, Drawing.Imaging.PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, 256, 256);
        var srcData = alphaSource.LockBits(rect, ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
        var dstData = result.LockBits(rect, ImageLockMode.WriteOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(srcData.Stride);
            int byteCount = stride * 256;
            var srcBuf = new byte[byteCount];
            var dstBuf = new byte[byteCount];
            Marshal.Copy(srcData.Scan0, srcBuf, 0, byteCount);

            for (int y = 0; y < 256; y++)
            {
                double ty = Math.Clamp((y - 26.0) / 212.0, 0.0, 1.0);
                int rowOff = y * stride;
                for (int x = 0; x < 256; x++)
                {
                    int i = rowOff + x * 4;
                    byte alpha = srcBuf[i + 3];
                    if (alpha == 0) continue;

                    double dx = (x - 128.0) / 145.0;
                    double dy = (y - 68.0) / 175.0;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double t = Math.Clamp(0.45 * ty + 0.55 * Math.Min(1.0, dist), 0.0, 1.0);

                    double r, g, b;
                    if (t <= 0.52)
                    {
                        double k = t / 0.52;
                        r = preset.C1.R + (preset.C2.R - preset.C1.R) * k;
                        g = preset.C1.G + (preset.C2.G - preset.C1.G) * k;
                        b = preset.C1.B + (preset.C2.B - preset.C1.B) * k;
                    }
                    else
                    {
                        double k = (t - 0.52) / 0.48;
                        r = preset.C2.R + (preset.C3.R - preset.C2.R) * k;
                        g = preset.C2.G + (preset.C3.G - preset.C2.G) * k;
                        b = preset.C2.B + (preset.C3.B - preset.C2.B) * k;
                    }

                    // Deterministic matte frosted grain matching official Zenith / Graphite appearance
                    uint h = unchecked((uint)(x * 374761393 + y * 668265263));
                    h = unchecked((h ^ (h >> 13)) * 1274126177u);
                    double grainBase = (((h ^ (h >> 16)) & 0xFF) / 255.0) - 0.5;
                    double midWeight = 0.65 + 0.35 * Math.Sin(t * Math.PI);
                    double grain = grainBase * 22.0 * midWeight * (alpha / 255.0);

                    dstBuf[i]     = (byte)Math.Clamp((int)Math.Round(b + grain), 0, 255);
                    dstBuf[i + 1] = (byte)Math.Clamp((int)Math.Round(g + grain), 0, 255);
                    dstBuf[i + 2] = (byte)Math.Clamp((int)Math.Round(r + grain), 0, 255);
                    dstBuf[i + 3] = alpha;
                }
            }
            Marshal.Copy(dstBuf, 0, dstData.Scan0, byteCount);
        }
        finally
        {
            alphaSource.UnlockBits(srcData);
            result.UnlockBits(dstData);
        }
        return result;
    }

    public static Bitmap RenderCompositeBitmap(string? mainColorId, string? badgeColorId)
    {
        var mainPreset = MainColorPresets.FirstOrDefault(p => p.Id.Equals(NormalizeMainColorId(mainColorId), StringComparison.OrdinalIgnoreCase)) ?? MainColorPresets[0];
        var badgePreset = BadgeColorPresets.FirstOrDefault(p => p.Id.Equals(NormalizeBadgeColorId(badgeColorId), StringComparison.OrdinalIgnoreCase)) ?? BadgeColorPresets[0];

        var canvas = new Bitmap(256, 256, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Drawing.Color.Transparent);

        if (mainPreset.IsMulticolor)
        {
            using var multi = LoadBaseBitmap(multicolor: true);
            g.DrawImage(multi, 0, 0, 256, 256);
        }
        else if (mainPreset.UseOriginalBlue)
        {
            using var blue = LoadBaseBitmap(multicolor: false);
            g.DrawImage(blue, 0, 0, 256, 256);
        }
        else if (mainPreset.IsOfficialTextured)
        {
            using var blue = LoadBaseBitmap(multicolor: false);
            using var textured = CreateOfficialTexturedMainBitmap(blue, mainPreset);
            g.DrawImage(textured, 0, 0, 256, 256);
        }
        else
        {
            using var blue = LoadBaseBitmap(multicolor: false);
            using var recolored = CreateRecoloredMainBitmap(blue, mainPreset);
            g.DrawImage(recolored, 0, 0, 256, 256);
        }

        // Draw rounded uppercase T badge in open top-right negative space
        using var barPath = CreateRoundedRectPath(174, 12, 76, 22, 11);
        using var stemPath = CreateRoundedRectPath(200, 20, 24, 84, 11);
        using var shadowBarPath = CreateRoundedRectPath(173, 11, 78, 24, 12);
        using var shadowStemPath = CreateRoundedRectPath(199, 19, 26, 86, 12);
        using var shadow1 = new SolidBrush(Drawing.Color.FromArgb(40, 15, 23, 42));
        using var shadow2 = new SolidBrush(Drawing.Color.FromArgb(22, 15, 23, 42));

        g.TranslateTransform(0, 5);
        g.FillPath(shadow2, shadowBarPath);
        g.FillPath(shadow2, shadowStemPath);
        g.ResetTransform();

        g.TranslateTransform(0, 3);
        g.FillPath(shadow1, barPath);
        g.FillPath(shadow1, stemPath);
        g.ResetTransform();

        using var rimPen = new Drawing.Pen(badgePreset.RimColor, 3.0f) { LineJoin = LineJoin.Round };
        g.DrawPath(rimPen, barPath);
        g.DrawPath(rimPen, stemPath);

        using var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
            new PointF(174, 12),
            new PointF(250, 104),
            badgePreset.C1,
            badgePreset.C3);
        grad.InterpolationColors = new ColorBlend
        {
            Colors = new[] { badgePreset.C1, badgePreset.C2, badgePreset.C3 },
            Positions = new[] { 0f, 0.5f, 1f }
        };
        g.FillPath(grad, barPath);
        g.FillPath(grad, stemPath);

        return canvas;
    }

    private static BitmapImage BitmapToWpfImage(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    private static Drawing.Icon BitmapToTrayIcon(Bitmap bmp)
    {
        try
        {
            var icoBytes = BuildMultiSizeIcoBytes(bmp, new[] { 32, 16 });
            using var icoMs = new MemoryStream(icoBytes);
            return new Drawing.Icon(icoMs, new Drawing.Size(32, 32));
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    public static string IconsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteTranslator", "icons");

    public static byte[] BuildMultiSizeIcoBytes(Bitmap bmp, int[]? sizes = null)
    {
        sizes ??= new[] { 256, 48, 32, 16 };
        var blobs = new List<byte[]>(sizes.Length);
        foreach (var sz in sizes)
        {
            using var resized = new Bitmap(sz, sz, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var rg = Graphics.FromImage(resized))
            {
                rg.SmoothingMode = SmoothingMode.AntiAlias;
                rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                rg.CompositingQuality = CompositingQuality.HighQuality;
                rg.Clear(Drawing.Color.Transparent);
                rg.DrawImage(bmp, 0, 0, sz, sz);
            }
            using var pms = new MemoryStream();
            resized.Save(pms, ImageFormat.Png);
            blobs.Add(pms.ToArray());
        }

        using var icoMs = new MemoryStream();
        using (var bw = new BinaryWriter(icoMs, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                bw.Write((byte)(sz >= 256 ? 0 : sz));
                bw.Write((byte)(sz >= 256 ? 0 : sz));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)blobs[i].Length);
                bw.Write((uint)offset);
                offset += blobs[i].Length;
            }
            foreach (var b in blobs)
                bw.Write(b);
        }
        return icoMs.ToArray();
    }

    private static IntPtr CreateResizedHIcon(Bitmap src, int size)
    {
        using var resized = new Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var rg = Graphics.FromImage(resized))
        {
            rg.SmoothingMode = SmoothingMode.AntiAlias;
            rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            rg.CompositingQuality = CompositingQuality.HighQuality;
            rg.Clear(Drawing.Color.Transparent);
            rg.DrawImage(src, 0, 0, size, size);
        }
        return resized.GetHicon();
    }

    public static (IntPtr BigIcon, IntPtr SmallIcon) CreateWindowHIconHandles(Bitmap bmp)
    {
        return (CreateResizedHIcon(bmp, 48), CreateResizedHIcon(bmp, 16));
    }

    public static BitmapImage CreateWpfBitmap(string? mainColorId, string? badgeColorId)
    {
        using var bmp = RenderCompositeBitmap(mainColorId, badgeColorId);
        return BitmapToWpfImage(bmp);
    }

    public static Drawing.Icon CreateTrayIcon(string? mainColorId, string? badgeColorId)
    {
        using var bmp = RenderCompositeBitmap(mainColorId, badgeColorId);
        return BitmapToTrayIcon(bmp);
    }

    public static (BitmapImage WpfIcon, Drawing.Icon TrayIcon) CreateRuntimeIcons(string? mainColorId, string? badgeColorId)
    {
        using var bmp = RenderCompositeBitmap(mainColorId, badgeColorId);
        return (BitmapToWpfImage(bmp), BitmapToTrayIcon(bmp));
    }

    public static (BitmapImage WpfIcon, Drawing.Icon TrayIcon, IntPtr BigIcon, IntPtr SmallIcon) CreateWindowIconBundle(
        string? mainColorId,
        string? badgeColorId)
    {
        using var bmp = RenderCompositeBitmap(mainColorId, badgeColorId);
        var wpf = BitmapToWpfImage(bmp);
        var tray = BitmapToTrayIcon(bmp);
        IntPtr big = IntPtr.Zero, small = IntPtr.Zero;
        try
        {
            (big, small) = CreateWindowHIconHandles(bmp);
        }
        catch { }
        return (wpf, tray, big, small);
    }

    public const int FixedSlot256Size = 98304;
    public const int FixedSlot48Size = 9640;
    public const int FixedSlot32Size = 4264;
    public const int FixedSlot16Size = 1128;

    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private static readonly byte[] PngIendChunk = { 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

    private static uint[] BuildCrc32Table()
    {
        var tbl = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : (c >> 1);
            tbl[i] = c;
        }
        return tbl;
    }

    private static uint ComputeCrc32(byte[] data, int offset, int length)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = offset; i < offset + length; i++)
            crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static void WriteBigEndianUInt32(byte[] buf, int offset, uint val)
    {
        buf[offset] = (byte)(val >> 24);
        buf[offset + 1] = (byte)(val >> 16);
        buf[offset + 2] = (byte)(val >> 8);
        buf[offset + 3] = (byte)val;
    }

    private static byte[] BuildPaddedPng256(Bitmap src, int targetSize = FixedSlot256Size)
    {
        using var resized = new Bitmap(256, 256, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var rg = Graphics.FromImage(resized))
        {
            rg.SmoothingMode = SmoothingMode.AntiAlias;
            rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            rg.CompositingQuality = CompositingQuality.HighQuality;
            rg.Clear(Drawing.Color.Transparent);
            rg.DrawImage(src, 0, 0, 256, 256);
        }
        using var ms = new MemoryStream();
        resized.Save(ms, ImageFormat.Png);
        var raw = ms.ToArray();

        if (raw.Length < 12 || raw.Length + 12 > targetSize)
            throw new InvalidOperationException($"PNG size {raw.Length} exceeds fixed slot {targetSize}.");

        int padDataLen = targetSize - raw.Length - 12;
        var outBuf = new byte[targetSize];
        int bodyLen = raw.Length - 12;
        Buffer.BlockCopy(raw, 0, outBuf, 0, bodyLen);

        int chunkOff = bodyLen;
        WriteBigEndianUInt32(outBuf, chunkOff, (uint)padDataLen);
        outBuf[chunkOff + 4] = (byte)'l';
        outBuf[chunkOff + 5] = (byte)'t';
        outBuf[chunkOff + 6] = (byte)'P';
        outBuf[chunkOff + 7] = (byte)'d';
        uint crc = ComputeCrc32(outBuf, chunkOff + 4, 4 + padDataLen);
        WriteBigEndianUInt32(outBuf, chunkOff + 8 + padDataLen, crc);

        Buffer.BlockCopy(PngIendChunk, 0, outBuf, targetSize - 12, 12);
        return outBuf;
    }

    private static byte[] BuildDib32(Bitmap src, int sz)
    {
        using var resized = new Bitmap(sz, sz, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var rg = Graphics.FromImage(resized))
        {
            rg.SmoothingMode = SmoothingMode.AntiAlias;
            rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            rg.CompositingQuality = CompositingQuality.HighQuality;
            rg.Clear(Drawing.Color.Transparent);
            rg.DrawImage(src, 0, 0, sz, sz);
        }

        int andStride = ((sz + 31) / 32) * 4;
        int andSize = andStride * sz;
        int xorSize = sz * sz * 4;
        int totalSize = 40 + xorSize + andSize;

        var buf = new byte[totalSize];
        using (var ms = new MemoryStream(buf))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40u);                    // biSize
            bw.Write(sz);                     // biWidth
            bw.Write(sz * 2);                 // biHeight (XOR + AND)
            bw.Write((ushort)1);              // biPlanes
            bw.Write((ushort)32);             // biBitCount
            bw.Write(0u);                     // biCompression = BI_RGB
            bw.Write((uint)(xorSize + andSize)); // biSizeImage
            bw.Write(0); bw.Write(0); bw.Write(0u); bw.Write(0u);
        }

        var rect = new Rectangle(0, 0, sz, sz);
        var bd = resized.LockBits(rect, ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int xorBase = 40;
            int andBase = 40 + xorSize;
            var row = new byte[sz * 4];
            for (int y = 0; y < sz; y++)
            {
                int srcY = sz - 1 - y; // bottom-up DIB
                Marshal.Copy(IntPtr.Add(bd.Scan0, srcY * bd.Stride), row, 0, row.Length);
                Buffer.BlockCopy(row, 0, buf, xorBase + y * row.Length, row.Length);

                for (int x = 0; x < sz; x++)
                {
                    if (row[x * 4 + 3] == 0)
                        buf[andBase + y * andStride + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }
        finally
        {
            resized.UnlockBits(bd);
        }

        return buf;
    }

    public static Dictionary<int, byte[]> BuildFixedSizeIconSlots(string? mainColorId, string? badgeColorId)
    {
        using var bmp = RenderCompositeBitmap(mainColorId, badgeColorId);
        return BuildFixedSizeIconSlots(bmp);
    }

    public static Dictionary<int, byte[]> BuildFixedSizeIconSlots(Bitmap bmp)
    {
        var p256 = BuildPaddedPng256(bmp, FixedSlot256Size);
        var d48 = BuildDib32(bmp, 48);
        var d32 = BuildDib32(bmp, 32);
        var d16 = BuildDib32(bmp, 16);
        return new Dictionary<int, byte[]>
        {
            [FixedSlot256Size] = p256,
            [FixedSlot48Size] = d48,
            [FixedSlot32Size] = d32,
            [FixedSlot16Size] = d16
        };
    }

    public static byte[] BuildFixedSizeIcoBytes(Bitmap bmp)
    {
        var slots = BuildFixedSizeIconSlots(bmp);
        var ordered = new[]
        {
            (Size: 256, Bytes: slots[FixedSlot256Size]),
            (Size: 48,  Bytes: slots[FixedSlot48Size]),
            (Size: 32,  Bytes: slots[FixedSlot32Size]),
            (Size: 16,  Bytes: slots[FixedSlot16Size])
        };

        using var icoMs = new MemoryStream();
        using (var bw = new BinaryWriter(icoMs, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)ordered.Length);
            int offset = 6 + 16 * ordered.Length;
            foreach (var item in ordered)
            {
                bw.Write((byte)(item.Size >= 256 ? 0 : item.Size));
                bw.Write((byte)(item.Size >= 256 ? 0 : item.Size));
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)item.Bytes.Length);
                bw.Write((uint)offset);
                offset += item.Bytes.Length;
            }
            foreach (var item in ordered)
                bw.Write(item.Bytes);
        }
        return icoMs.ToArray();
    }

    public static string SaveIconFile(string? mainColorId, string? badgeColorId, string? iconsDir = null, bool forceOverwrite = false)
    {
        var main = NormalizeMainColorId(mainColorId);
        var badge = NormalizeBadgeColorId(badgeColorId);
        var dir = string.IsNullOrWhiteSpace(iconsDir) ? IconsDirectory : iconsDir;
        Directory.CreateDirectory(dir);

        var fileName = $"app_icon_{main}_{badge}.ico";
        var targetPath = Path.Combine(dir, fileName);

        bool needWrite = forceOverwrite || !File.Exists(targetPath);
        if (!needWrite)
        {
            try { needWrite = new FileInfo(targetPath).Length < 100; } catch { needWrite = true; }
        }

        if (needWrite)
        {
            var tmpPath = targetPath + ".tmp";
            using var bmp = RenderCompositeBitmap(main, badge);
            var bytes = BuildFixedSizeIcoBytes(bmp);
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, targetPath, overwrite: true);
        }

        try
        {
            foreach (var oldFile in Directory.EnumerateFiles(dir, "app_icon_*.ico"))
            {
                if (!string.Equals(Path.GetFullPath(oldFile), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(oldFile); } catch { }
                }
            }
        }
        catch { }

        return targetPath;
    }

    public static string BuildIconKey(string? mainColorId, string? badgeColorId)
        => $"{NormalizeMainColorId(mainColorId)}|{NormalizeBadgeColorId(badgeColorId)}";

    public static bool ApplyWindowTaskbarIconIdentity(
        IntPtr hwnd,
        string? mainColorId,
        string? badgeColorId,
        bool refreshTabButton,
        bool isWindowActive = false,
        string? targetExePath = null,
        string? iconsDir = null)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            var main = NormalizeMainColorId(mainColorId);
            var badge = NormalizeBadgeColorId(badgeColorId);
            var icoPath = SaveIconFile(main, badge, iconsDir);
            var exePath = string.IsNullOrWhiteSpace(targetExePath)
                ? StartupManager.GetExecutablePath()
                : targetExePath;

            var appId = $"LiteTranslator.AppIcon.{main}.{badge}";
            var relaunchCmd = string.IsNullOrWhiteSpace(exePath) ? string.Empty : $"\"{exePath}\"";
            var ok = NativeMethods.SetWindowTaskbarIdentity(hwnd, appId, $"{icoPath},0", relaunchCmd, "LiteTranslator");

            if (refreshTabButton)
                NativeMethods.RefreshTaskbarButton(hwnd, isWindowActive);

            return ok;
        }
        catch
        {
            return false;
        }
    }

    public static int SyncShortcutIcons(
        string? mainColorId,
        string? badgeColorId,
        string? targetExePath = null,
        string? iconsDir = null,
        IReadOnlyList<string>? shortcutPaths = null,
        bool requireLiteTranslatorTarget = true)
    {
        string icoPath;
        try
        {
            icoPath = SaveIconFile(mainColorId, badgeColorId, iconsDir);
        }
        catch
        {
            return 0;
        }

        var candidates = new List<string>();
        if (shortcutPaths != null)
        {
            candidates.AddRange(shortcutPaths);
        }
        else
        {
            try
            {
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (Directory.Exists(desktop))
                    candidates.AddRange(Directory.EnumerateFiles(desktop, "*LiteTranslator*.lnk"));
            }
            catch { }

            try
            {
                var startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (Directory.Exists(startMenu))
                    candidates.AddRange(Directory.EnumerateFiles(startMenu, "*LiteTranslator*.lnk", SearchOption.AllDirectories));
            }
            catch { }

            try
            {
                var pinned = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
                if (Directory.Exists(pinned))
                    candidates.AddRange(Directory.EnumerateFiles(pinned, "*LiteTranslator*.lnk"));
            }
            catch { }
        }

        var cleanExe = string.IsNullOrWhiteSpace(targetExePath)
            ? StartupManager.GetExecutablePath()
            : targetExePath;

        int updated = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawPath in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath)) continue;
            string fullLnk;
            try { fullLnk = Path.GetFullPath(rawPath); } catch { continue; }
            if (!seen.Add(fullLnk)) continue;

            try
            {
                var linkObj = new ShellLink();
                var link = (IShellLinkW)linkObj;
                var file = (IPersistFile)linkObj;
                file.Load(fullLnk, 2); // STGM_READWRITE

                var targetSb = new System.Text.StringBuilder(1024);
                link.GetPath(targetSb, targetSb.Capacity, IntPtr.Zero, 0);
                var existingTarget = targetSb.ToString().Trim();

                if (requireLiteTranslatorTarget)
                {
                    bool matches =
                        (!string.IsNullOrWhiteSpace(cleanExe) &&
                         string.Equals(existingTarget, cleanExe, StringComparison.OrdinalIgnoreCase)) ||
                        existingTarget.EndsWith("LiteTranslator.exe", StringComparison.OrdinalIgnoreCase);
                    if (!matches)
                    {
                        Marshal.ReleaseComObject(linkObj);
                        continue;
                    }
                }

                link.SetIconLocation(icoPath, 0);
                file.Save(fullLnk, true);
                Marshal.ReleaseComObject(linkObj);

                NativeMethods.NotifyShellIconUpdated(fullLnk);
                updated++;
            }
            catch { }
        }

        NativeMethods.NotifyShellIconUpdated(icoPath);
        return updated;
    }

    public static (string IconPath, int IconIndex) ReadShortcutIconLocation(string lnkPath)
    {
        var linkObj = new ShellLink();
        try
        {
            var link = (IShellLinkW)linkObj;
            var file = (IPersistFile)linkObj;
            file.Load(lnkPath, 0); // STGM_READ
            var sb = new System.Text.StringBuilder(1024);
            link.GetIconLocation(sb, sb.Capacity, out int idx);
            return (sb.ToString(), idx);
        }
        finally
        {
            Marshal.ReleaseComObject(linkObj);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
