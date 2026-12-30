using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using LiteTranslator.Models;
using LiteTranslator.Services;

namespace LiteTranslator;

public partial class UninstallWindow : Window
{
    public UninstallWindow(AppSettings settings)
    {
        InitializeComponent();

        bool dark = settings.DarkMode;
        ApplyTheme(dark);

        try
        {
            var bmp = AppIconService.CreateWpfBitmap(settings.AppIconMainColor, settings.AppIconBadgeColor);
            Icon = bmp;
            ImgLogo.Source = bmp;
        }
        catch { }

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, dark);
        };

        var settingsPath = UninstallService.SettingsFilePath;
        if (File.Exists(settingsPath))
        {
            var kb = Math.Max(0.1, new FileInfo(settingsPath).Length / 1024.0);
            TxtSettingsInfo.Text = $"检测到 settings.json（{kb:F1} KB）。勾选后重装软件可自动读取原设置与 API 密钥。";
        }
        else
        {
            TxtSettingsInfo.Text = "未检测到 settings.json（无设置文件需要保留）。";
            ChkKeepSettings.IsEnabled = false;
        }

        var historyPath = UninstallService.GeminiHistoryFilePath;
        if (File.Exists(historyPath))
        {
            var kb = Math.Max(0.1, new FileInfo(historyPath).Length / 1024.0);
            TxtHistoryInfo.Text = $"检测到 gemini_history.json（{kb:F1} KB）。勾选后重装可保留查词去重记录。";
        }
        else
        {
            TxtHistoryInfo.Text = "未检测到 gemini_history.json（无查词历史需要保留）。";
            ChkKeepHistory.IsEnabled = false;
        }

        var exePath = StartupManager.GetExecutablePath();
        var appDir = !string.IsNullOrWhiteSpace(exePath)
            ? (Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory)
            : AppContext.BaseDirectory;
        TxtAppDirInfo.Text = $"仅移除 LiteTranslator 自身文件（{appDir}），不会删除你的其他无关文件。";
    }

    private void SetBrush(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private void ApplyTheme(bool dark)
    {
        SetBrush("SurfaceBg", dark ? "#131313" : "#F8FAFC");
        SetBrush("SurfaceCard", dark ? "#1A1A1A" : "#FFFFFF");
        SetBrush("BorderHairline", dark ? "#2A2A2A" : "#E2E8F0");
        SetBrush("BorderInput", dark ? "#333333" : "#CBD5E1");
        SetBrush("TextHeading", dark ? "#F2F2F2" : "#0F172A");
        SetBrush("TextLabel", dark ? "#D4D4D8" : "#1E293B");
        SetBrush("TextMuted", dark ? "#9CA3AF" : "#64748B");
        SetBrush("BtnSecondaryBg", dark ? "#242424" : "#FFFFFF");
        SetBrush("BtnSecondaryHover", dark ? "#303030" : "#E2E8F0");
        SetBrush("BtnSecondaryFg", dark ? "#E8E8E8" : "#334155");
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BtnUninstall_Click(object sender, RoutedEventArgs e)
    {
        var opts = new UninstallOptions(
            KeepSettings: ChkKeepSettings.IsChecked == true,
            KeepGeminiHistory: ChkKeepHistory.IsChecked == true,
            RemoveAppFiles: ChkRemoveAppFiles.IsChecked == true);

        var summary = UninstallService.ExecuteUninstall(opts);

        var sb = new StringBuilder();
        sb.AppendLine("LiteTranslator 卸载已完成。");
        if (summary.Removed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("已清理：");
            foreach (var item in summary.Removed)
                sb.AppendLine($"• {item}");
        }
        if (summary.Preserved.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("已保留（重装后自动读取）：");
            foreach (var item in summary.Preserved)
                sb.AppendLine($"• {item}");
        }

        System.Windows.MessageBox.Show(this, sb.ToString().TrimEnd(), "卸载完成", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
        Close();
    }
}
