using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using LiteTranslator.Services;

namespace LiteTranslator;

public partial class SkinNameDialog : Window
{
    public string EnteredName { get; private set; } = string.Empty;

    public SkinNameDialog(string defaultName, int imgWidth, int imgHeight, string extension, bool darkMode)
    {
        InitializeComponent();

        var ext = string.IsNullOrWhiteSpace(extension) ? ".png" : extension.ToLowerInvariant();
        TxtSubInfo.Text = $"将保存到 Skins 文件夹并加入下拉列表 · {imgWidth}×{imgHeight} ({ext})";
        TxtSkinName.Text = defaultName ?? string.Empty;

        ApplyTheme(darkMode);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, darkMode);
        };
        Loaded += (_, _) =>
        {
            TxtSkinName.Focus();
            TxtSkinName.SelectAll();
        };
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
        SetBrush("SurfaceBg",         dark ? "#131313" : "#F8FAFC");
        SetBrush("SurfaceCard",       dark ? "#1A1A1A" : "#FFFFFF");
        SetBrush("SurfaceInput",      dark ? "#131313" : "#FFFFFF");
        SetBrush("BorderHairline",    dark ? "#2A2A2A" : "#E2E8F0");
        SetBrush("BorderInput",       dark ? "#333333" : "#CBD5E1");
        SetBrush("TextHeading",       dark ? "#F2F2F2" : "#0F172A");
        SetBrush("TextLabel",         dark ? "#C8C8C8" : "#334155");
        SetBrush("TextInput",         dark ? "#F2F2F2" : "#0F172A");
        SetBrush("DangerFg",          dark ? "#F87171" : "#DC2626");
        SetBrush("BtnSecondaryBg",    dark ? "#242424" : "#FFFFFF");
        SetBrush("BtnSecondaryHover", dark ? "#303030" : "#E2E8F0");
        SetBrush("BtnSecondaryFg",    dark ? "#E8E8E8" : "#334155");
        SetBrush("AccentBrush",       dark ? "#2F80ED" : "#2563EB");
        SetBrush("AccentHoverBrush",  dark ? "#2D74D7" : "#1D4ED8");
    }

    private void TxtSkinName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TxtError != null && TxtError.Visibility == Visibility.Visible)
        {
            TxtError.Text = string.Empty;
            TxtError.Visibility = Visibility.Collapsed;
        }
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        if (!SkinService.ValidateSkinName(TxtSkinName.Text, out var cleanName, out var err))
        {
            TxtError.Text = err;
            TxtError.Visibility = Visibility.Visible;
            TxtSkinName.Focus();
            return;
        }

        if (SkinService.FindExistingSkinByName(cleanName) != null)
        {
            var res = System.Windows.MessageBox.Show(
                this,
                $"Skins 文件夹中已存在名为「{cleanName}」的背景，是否覆盖替换？",
                "背景已存在",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes)
            {
                TxtSkinName.Focus();
                TxtSkinName.SelectAll();
                return;
            }
        }

        EnteredName = cleanName;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
