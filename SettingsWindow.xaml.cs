using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using LiteTranslator.Models;
using LiteTranslator.Services;

namespace LiteTranslator;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly double _mainWinWidth;
    private readonly double _mainWinHeight;
    private readonly Action<double>? _onOpacityPreview;
    private readonly Action<double>? _onVolumePreview;
    private readonly Action<double>? _onTestVolume;
    private readonly Action<bool, string, double, double, double, double, double, double>? _onSkinPreview;
    private readonly Action<string, string>? _onAppIconPreview;

    private string _skinPath = string.Empty;
    private double _skinAnchorX = 0.50;
    private double _skinAnchorY = 0.50;
    private double _skinFocusX = 0.50;
    private double _skinFocusY = 0.50;
    private double _skinScale = 0.50;
    private string _iconMainColor = "ClassicBlue";
    private string _iconBadgeColor = "GlacierCyan";

    private bool _isInitializing = true;
    private bool _syncingOpacity;
    private bool _syncingVolume;
    private bool _syncingSkinOverlay;
    private bool _syncingSkinPreset;
    private bool _syncingIconPreset;

    public SettingsWindow(
        AppSettings settings,
        double mainWinWidth = 320,
        double mainWinHeight = 225,
        Action<double>? onOpacityPreview = null,
        Action<double>? onVolumePreview = null,
        Action<double>? onTestVolume = null,
        Action<bool, string, double, double, double, double, double, double>? onSkinPreview = null,
        Action<string, string>? onAppIconPreview = null)
    {
        InitializeComponent();
        _settings = settings;
        _mainWinWidth = Math.Max(210, mainWinWidth);
        _mainWinHeight = Math.Max(150, mainWinHeight);
        _onOpacityPreview = onOpacityPreview;
        _onVolumePreview = onVolumePreview;
        _onTestVolume = onTestVolume;
        _onSkinPreview = onSkinPreview;
        _onAppIconPreview = onAppIconPreview;

        SelectComboByTag(CmbTriggerMode, _settings.TriggerMode);
        SelectComboByTag(CmbHotkeyMode, _settings.HotkeyMode);

        ChkMergePdf.IsChecked = _settings.MergePdfLineBreaks;
        ChkDarkMode.IsChecked = _settings.DarkMode;
        ChkLaunchAtStartup.IsChecked = StartupManager.IsAutoStartEnabled();
        SldOpacity.Value = _settings.WindowOpacity;
        TxtOpacityVal.Text = $"{Math.Round(_settings.WindowOpacity * 100)}";
        SldVolume.Value = _settings.PronunciationVolume;
        TxtVolumeVal.Text = $"{Math.Round(_settings.PronunciationVolume * 100)}";

        _iconMainColor = AppIconService.NormalizeMainColorId(_settings.AppIconMainColor);
        _iconBadgeColor = AppIconService.NormalizeBadgeColorId(_settings.AppIconBadgeColor);
        PopulateAppIconPresets();
        UpdateAppIconPreview(pushToMain: false);

        _skinPath = SkinService.ResolveExistingSkinPath(_settings.SkinImagePath);
        if (_settings.TryGetSkinCropMemory(_skinPath, out var initCropMem))
        {
            _skinAnchorX = initCropMem.AnchorX;
            _skinAnchorY = initCropMem.AnchorY;
            _skinFocusX = initCropMem.FocusX;
            _skinFocusY = initCropMem.FocusY;
            _skinScale = initCropMem.Scale;
        }
        else
        {
            _skinAnchorX = _settings.SkinAnchorX;
            _skinAnchorY = _settings.SkinAnchorY;
            _skinFocusX = _settings.SkinFocusX;
            _skinFocusY = _settings.SkinFocusY;
            _skinScale = _settings.SkinScale;
        }
        ChkSkinEnabled.IsChecked = _settings.SkinEnabled && !string.IsNullOrWhiteSpace(_skinPath) && File.Exists(_skinPath);
        SldSkinOverlay.Value = _settings.SkinOverlayOpacity;
        TxtSkinOverlayVal.Text = $"{Math.Round(_settings.SkinOverlayOpacity * 100)}";
        PopulateSkinPresets();
        UpdateSkinInfoUi();

        ChkSkinAutoRotate.IsChecked = _settings.SkinAutoRotateEnabled;
        SelectComboByTag(CmbSkinAutoRotateMode, _settings.SkinAutoRotateMode);
        var (ivVal, ivUnit) = SkinService.SplitIntervalForDisplay(_settings.SkinAutoRotateIntervalSeconds);
        TxtSkinRotateInterval.Text = ivVal.ToString();
        SelectComboByTag(CmbSkinRotateUnit, ivUnit.ToString());
        UpdateSkinAutoRotateUiState();

        TxtBaiduAppId.Text = _settings.BaiduAppId;
        PwdBaiduSecret.Password = _settings.BaiduSecretKey;

        PwdDeepLKey.Password = _settings.DeepLApiKey;
        TxtDeepLXUrl.Text = _settings.DeepLXUrl;

        PwdGeminiKey.Password = _settings.GeminiApiKey;
        TxtGeminiModel.Text = _settings.GeminiModel;
        ChkGeminiAutoSubmit.IsChecked = _settings.GeminiAppAutoSubmit;
        ChkGeminiSyncIelts.IsChecked = _settings.GeminiSyncIeltsNotebook;
        TxtIeltsNotebookName.Text = _settings.GeminiIeltsNotebookName;
        TxtGeminiPrompt.Text = _settings.GeminiPromptTemplate;

        ApplyTheme(_settings.DarkMode);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, ChkDarkMode.IsChecked == true);
        };
        _isInitializing = false;
    }

    public static (double Left, double Top) ComputeBesideOwnerPosition(
        double ownerLeft,
        double ownerTop,
        double ownerWidth,
        double ownerHeight,
        double dialogWidth,
        double dialogHeight,
        Rect workArea,
        double gap = 12.0)
    {
        double spaceRight = workArea.Right - (ownerLeft + ownerWidth + gap);
        double spaceLeft = (ownerLeft - gap) - workArea.Left;

        double rawLeft;
        if (spaceLeft >= dialogWidth && spaceRight < dialogWidth)
            rawLeft = ownerLeft - gap - dialogWidth;
        else if (spaceRight >= dialogWidth && spaceLeft < dialogWidth)
            rawLeft = ownerLeft + ownerWidth + gap;
        else
            rawLeft = spaceRight >= spaceLeft
                ? ownerLeft + ownerWidth + gap
                : ownerLeft - gap - dialogWidth;

        double maxLeft = Math.Max(workArea.Left, workArea.Right - dialogWidth);
        double left = Math.Clamp(rawLeft, workArea.Left, maxLeft);

        double rawTop = ownerTop + (ownerHeight - dialogHeight) / 2.0;
        double maxTop = Math.Max(workArea.Top, workArea.Bottom - dialogHeight);
        double top = Math.Clamp(rawTop, workArea.Top, maxTop);

        return (left, top);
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
        SetBrush("BtnSecondaryBg",    dark ? "#242424" : "#FFFFFF");
        SetBrush("BtnSecondaryHover", dark ? "#303030" : "#E2E8F0");
        SetBrush("BtnSecondaryFg",    dark ? "#E8E8E8" : "#334155");
        SetBrush("AccentBrush",       dark ? "#2F80ED" : "#2563EB");
        SetBrush("AccentHoverBrush",  dark ? "#2D74D7" : "#1D4ED8");
        SetBrush("ScrollThumb",       dark ? "#3A3A3A" : "#CBD5E1");
        SetBrush("ScrollThumbHover",  dark ? "#525252" : "#94A3B8");

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, dark);
        }
    }

    private void ChkDarkMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        ApplyTheme(ChkDarkMode.IsChecked == true);
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Tag is string t && t.Equals(tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void NumericTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = string.IsNullOrEmpty(e.Text) || !e.Text.All(char.IsDigit);
    }

    private void SldOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncingOpacity && TxtOpacityVal != null)
        {
            _syncingOpacity = true;
            try
            {
                TxtOpacityVal.Text = $"{Math.Round(e.NewValue * 100)}";
            }
            finally
            {
                _syncingOpacity = false;
            }
        }
        if (!_isInitializing)
            _onOpacityPreview?.Invoke(e.NewValue);
    }

    private void TxtOpacityVal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _syncingOpacity) return;
        var raw = TxtOpacityVal.Text.Trim().TrimEnd('%');
        if (int.TryParse(raw, out int pct) && pct >= 20 && pct <= 100)
        {
            double val = pct / 100.0;
            _syncingOpacity = true;
            try
            {
                SldOpacity.Value = val;
            }
            finally
            {
                _syncingOpacity = false;
            }
            _onOpacityPreview?.Invoke(val);
        }
    }

    private void TxtOpacityVal_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitOpacityText();
            e.Handled = true;
        }
    }

    private void TxtOpacityVal_LostFocus(object sender, RoutedEventArgs e) => CommitOpacityText();

    private void CommitOpacityText()
    {
        var raw = TxtOpacityVal.Text.Trim().TrimEnd('%');
        int pct = int.TryParse(raw, out int parsed) ? Math.Clamp(parsed, 20, 100) : (int)Math.Round(SldOpacity.Value * 100);
        double val = pct / 100.0;
        _syncingOpacity = true;
        try
        {
            TxtOpacityVal.Text = pct.ToString();
            SldOpacity.Value = val;
        }
        finally
        {
            _syncingOpacity = false;
        }
        if (!_isInitializing)
            _onOpacityPreview?.Invoke(val);
    }

    private void SldVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncingVolume && TxtVolumeVal != null)
        {
            _syncingVolume = true;
            try
            {
                TxtVolumeVal.Text = $"{Math.Round(e.NewValue * 100)}";
            }
            finally
            {
                _syncingVolume = false;
            }
        }
        if (!_isInitializing)
            _onVolumePreview?.Invoke(e.NewValue);
    }

    private void TxtVolumeVal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _syncingVolume) return;
        var raw = TxtVolumeVal.Text.Trim().TrimEnd('%');
        if (int.TryParse(raw, out int pct) && pct >= 0 && pct <= 1000)
        {
            double val = pct / 100.0;
            _syncingVolume = true;
            try
            {
                SldVolume.Value = val;
            }
            finally
            {
                _syncingVolume = false;
            }
            _onVolumePreview?.Invoke(val);
        }
    }

    private void TxtVolumeVal_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitVolumeText();
            e.Handled = true;
        }
    }

    private void TxtVolumeVal_LostFocus(object sender, RoutedEventArgs e) => CommitVolumeText();

    private void CommitVolumeText()
    {
        var raw = TxtVolumeVal.Text.Trim().TrimEnd('%');
        int pct = int.TryParse(raw, out int parsed) ? Math.Clamp(parsed, 0, 1000) : (int)Math.Round(SldVolume.Value * 100);
        double val = pct / 100.0;
        _syncingVolume = true;
        try
        {
            TxtVolumeVal.Text = pct.ToString();
            SldVolume.Value = val;
        }
        finally
        {
            _syncingVolume = false;
        }
        if (!_isInitializing)
            _onVolumePreview?.Invoke(val);
    }

    private void BtnTestVolume_Click(object sender, RoutedEventArgs e)
    {
        CommitVolumeText();
        _onTestVolume?.Invoke(Math.Round(SldVolume.Value, 2));
    }

    private void PopulateAppIconPresets()
    {
        _syncingIconPreset = true;
        try
        {
            CmbAppIconMain.ItemsSource = AppIconService.MainColorPresets;
            CmbAppIconBadge.ItemsSource = AppIconService.BadgeColorPresets;
            CmbAppIconMain.SelectedItem = AppIconService.MainColorPresets.FirstOrDefault(p => p.Id == _iconMainColor) ?? AppIconService.MainColorPresets[0];
            CmbAppIconBadge.SelectedItem = AppIconService.BadgeColorPresets.FirstOrDefault(p => p.Id == _iconBadgeColor) ?? AppIconService.BadgeColorPresets[0];
        }
        finally
        {
            _syncingIconPreset = false;
        }
    }

    private void UpdateAppIconPreview(bool pushToMain)
    {
        try
        {
            var bmp = AppIconService.CreateWpfBitmap(_iconMainColor, _iconBadgeColor);
            ImgIconPreview.Source = bmp;
            Icon = bmp;
        }
        catch { }

        if (pushToMain && !_isInitializing)
            _onAppIconPreview?.Invoke(_iconMainColor, _iconBadgeColor);
    }

    private void CmbAppIcon_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _syncingIconPreset) return;
        if (CmbAppIconMain.SelectedItem is AppIconService.IconColorPreset mainPreset)
            _iconMainColor = mainPreset.Id;
        if (CmbAppIconBadge.SelectedItem is AppIconService.IconColorPreset badgePreset)
            _iconBadgeColor = badgePreset.Id;
        UpdateAppIconPreview(pushToMain: true);
    }

    private static readonly SkinService.SkinItem NoneSkinItem = new()
    {
        Id = string.Empty,
        DisplayName = "（不使用背景 / 纯色）",
        FileName = string.Empty,
        FilePath = string.Empty,
        IsBuiltInPreset = false,
        CanDelete = false
    };

    private void PopulateSkinPresets()
    {
        _syncingSkinPreset = true;
        try
        {
            CmbSkinPreset.Items.Clear();
            CmbSkinPreset.Items.Add(NoneSkinItem);
            foreach (var skinItem in SkinService.GetAvailableSkins())
            {
                CmbSkinPreset.Items.Add(skinItem);
            }
            SelectSkinPresetForPath(_skinPath);
        }
        finally
        {
            _syncingSkinPreset = false;
        }
    }

    private void SelectSkinPresetForPath(string? path)
    {
        _syncingSkinPreset = true;
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (CmbSkinPreset.Items.Count > 0) CmbSkinPreset.SelectedIndex = 0;
                return;
            }

            string normalized = path;
            try { normalized = Path.GetFullPath(path); } catch { }
            var fileName = Path.GetFileName(path);

            SkinService.SkinItem? byPath = null;
            SkinService.SkinItem? byName = null;
            foreach (var obj in CmbSkinPreset.Items)
            {
                if (obj is not SkinService.SkinItem item || string.IsNullOrEmpty(item.FilePath))
                    continue;
                if (string.Equals(item.FilePath, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    byPath = item;
                    break;
                }
                if (byName == null && string.Equals(item.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    byName = item;
                }
            }

            if (byPath != null)
                CmbSkinPreset.SelectedItem = byPath;
            else if (byName != null)
                CmbSkinPreset.SelectedItem = byName;
            else if (CmbSkinPreset.Items.Count > 0)
                CmbSkinPreset.SelectedIndex = 0;
        }
        finally
        {
            _syncingSkinPreset = false;
        }
    }

    private void CmbSkinPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _syncingSkinPreset) return;
        if (CmbSkinPreset.SelectedItem is not SkinService.SkinItem item)
            return;

        if (string.IsNullOrEmpty(item.FilePath))
        {
            ChkSkinEnabled.IsChecked = false;
            _skinPath = string.Empty;
            _skinAnchorX = 0.50;
            _skinAnchorY = 0.50;
            _skinFocusX = 0.50;
            _skinFocusY = 0.50;
            _skinScale = 0.50;
            UpdateSkinInfoUi();
            PushSkinPreview();
            return;
        }

        var bmp = SkinService.LoadBitmapUnlocked(item.FilePath);
        if (bmp == null)
        {
            System.Windows.MessageBox.Show(this, $"找不到背景文件：{item.FileName}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            PopulateSkinPresets();
            return;
        }

        _skinPath = item.FilePath;
        var tr = SkinService.ResolveSkinTransform(_settings, item, bmp.PixelWidth, bmp.PixelHeight, _mainWinWidth, _mainWinHeight);
        _skinAnchorX = tr.AnchorX;
        _skinAnchorY = tr.AnchorY;
        _skinFocusX = tr.FocusX;
        _skinFocusY = tr.FocusY;
        _skinScale = tr.Scale;
        ChkSkinEnabled.IsChecked = true;
        UpdateSkinInfoUi();
        PushSkinPreview();
    }

    private void BtnDeleteSkinItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is SkinService.SkinItem item && item.CanDelete)
        {
            e.Handled = true;
            CmbSkinPreset.IsDropDownOpen = false;
            Dispatcher.BeginInvoke(new Action(() => ConfirmAndDeleteSkinItem(item)));
        }
    }

    private void BtnDeleteSkinItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is SkinService.SkinItem item && item.CanDelete)
        {
            e.Handled = true;
            CmbSkinPreset.IsDropDownOpen = false;
            Dispatcher.BeginInvoke(new Action(() => ConfirmAndDeleteSkinItem(item)));
        }
    }

    private static bool IsSameSkinPathOrFile(string? a, SkinService.SkinItem item)
    {
        if (string.IsNullOrWhiteSpace(a)) return false;
        try
        {
            if (!string.IsNullOrWhiteSpace(item.FilePath) &&
                string.Equals(Path.GetFullPath(a), Path.GetFullPath(item.FilePath), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }
        return !string.IsNullOrWhiteSpace(item.FileName) &&
               string.Equals(Path.GetFileName(a), item.FileName, StringComparison.OrdinalIgnoreCase);
    }

    private void ConfirmAndDeleteSkinItem(SkinService.SkinItem item)
    {
        var res = System.Windows.MessageBox.Show(
            this,
            $"确定要删除背景「{item.DisplayName}」吗？\n\n此操作将从 Skins 文件夹中删除文件（{item.FileName}），删除后无法恢复。",
            "确认删除背景",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            SkinService.DeleteSkin(item);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"删除背景失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (IsSameSkinPathOrFile(_skinPath, item))
        {
            _skinPath = string.Empty;
            ChkSkinEnabled.IsChecked = false;
            _skinAnchorX = 0.50;
            _skinAnchorY = 0.50;
            _skinFocusX = 0.50;
            _skinFocusY = 0.50;
            _skinScale = 0.50;
        }

        bool memRemoved = _settings.RemoveSkinCropMemory(item.FilePath) | _settings.RemoveSkinCropMemory(item.FileName);
        if (IsSameSkinPathOrFile(_settings.SkinImagePath, item))
        {
            _settings.SkinEnabled = false;
            _settings.SkinImagePath = string.Empty;
            _settings.Save();
        }
        else if (memRemoved)
        {
            _settings.Save();
        }

        PopulateSkinPresets();
        UpdateSkinInfoUi();
        PushSkinPreview();
    }

    private void UpdateSkinInfoUi()
    {
        bool hasFile = !string.IsNullOrWhiteSpace(_skinPath) && File.Exists(_skinPath);
        BtnCropSkin.IsEnabled = hasFile;
        if (hasFile)
        {
            var matched = SkinService.MatchPresetByPath(_skinPath);
            var displayName = matched?.DisplayName ?? Path.GetFileNameWithoutExtension(_skinPath);
            var bmp = SkinService.LoadBitmapUnlocked(_skinPath);
            var dim = bmp != null ? $"{bmp.PixelWidth}×{bmp.PixelHeight}" : "未知尺寸";
            TxtSkinInfo.Text = $"当前：{displayName} ({dim}) · 缩放 {Math.Round(_skinScale * 100)}% · 锚点 ({Math.Round(_skinFocusX * 100)}%, {Math.Round(_skinFocusY * 100)}%)";
        }
        else
        {
            TxtSkinInfo.Text = "未选择背景图片";
        }
    }

    private void PushSkinPreview()
    {
        if (_isInitializing) return;
        _onSkinPreview?.Invoke(
            ChkSkinEnabled.IsChecked == true,
            _skinPath,
            _skinAnchorX,
            _skinAnchorY,
            _skinScale,
            SldSkinOverlay.Value,
            _skinFocusX,
            _skinFocusY);
    }

    private void ChkSkinEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        PushSkinPreview();
    }

    private void UpdateSkinAutoRotateUiState()
    {
        bool enabled = ChkSkinAutoRotate.IsChecked == true;
        string mode = (CmbSkinAutoRotateMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Interval";
        SkinAutoRotateModeGrid.IsEnabled = enabled;
        SkinAutoRotateIntervalGrid.IsEnabled = enabled;
        SkinAutoRotateIntervalGrid.Visibility = mode == "Interval" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChkSkinAutoRotate_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        if (ChkSkinAutoRotate.IsChecked == true && ChkSkinEnabled.IsChecked != true)
        {
            if (string.IsNullOrWhiteSpace(_skinPath) || !File.Exists(_skinPath))
            {
                var first = SkinService.GetAvailableSkins().FirstOrDefault();
                if (first != null)
                {
                    var bmp = SkinService.LoadBitmapUnlocked(first.FilePath);
                    if (bmp != null)
                    {
                        var tr = SkinService.ResolveSkinTransform(_settings, first, bmp.PixelWidth, bmp.PixelHeight, _mainWinWidth, _mainWinHeight);
                        _skinPath = first.FilePath;
                        _skinAnchorX = tr.AnchorX;
                        _skinAnchorY = tr.AnchorY;
                        _skinFocusX = tr.FocusX;
                        _skinFocusY = tr.FocusY;
                        _skinScale = tr.Scale;
                        SelectSkinPresetForPath(_skinPath);
                        UpdateSkinInfoUi();
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(_skinPath) && File.Exists(_skinPath))
            {
                ChkSkinEnabled.IsChecked = true;
                PushSkinPreview();
            }
        }
        UpdateSkinAutoRotateUiState();
    }

    private void CmbSkinAutoRotateMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        UpdateSkinAutoRotateUiState();
    }

    private void CmbSkinRotateUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        CommitSkinRotateInterval();
    }

    private void TxtSkinRotateInterval_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitSkinRotateInterval();
            e.Handled = true;
        }
    }

    private void TxtSkinRotateInterval_LostFocus(object sender, RoutedEventArgs e) => CommitSkinRotateInterval();

    private int CommitSkinRotateInterval()
    {
        int unit = 1;
        if (CmbSkinRotateUnit.SelectedItem is ComboBoxItem ui && ui.Tag is string uStr && int.TryParse(uStr, out int parsedUnit))
            unit = parsedUnit;

        int rawVal = int.TryParse(TxtSkinRotateInterval.Text.Trim(), out int parsedVal) ? parsedVal : 1;
        int totalSec = SkinService.CombineIntervalSeconds(rawVal, unit);
        int displayVal = unit switch
        {
            3600 => Math.Max(1, (int)Math.Round(totalSec / 3600.0)),
            60 => Math.Max(1, (int)Math.Round(totalSec / 60.0)),
            _ => totalSec
        };
        if (TxtSkinRotateInterval != null)
            TxtSkinRotateInterval.Text = displayVal.ToString();
        return totalSec;
    }

    public static void PersistConfirmedSkinCrop(
        AppSettings settings,
        string skinPath,
        double anchorX,
        double anchorY,
        double focusX,
        double focusY,
        double scale,
        double? overlayOpacity = null,
        string? savePath = null)
    {
        settings.SkinEnabled = true;
        settings.SkinImagePath = (skinPath ?? string.Empty).Trim();
        settings.SkinAnchorX = Math.Round(Math.Clamp(double.IsNaN(anchorX) ? 0.5 : anchorX, 0.0, 1.0), 4);
        settings.SkinAnchorY = Math.Round(Math.Clamp(double.IsNaN(anchorY) ? 0.5 : anchorY, 0.0, 1.0), 4);
        settings.SkinFocusX = Math.Round(Math.Clamp(double.IsNaN(focusX) ? 0.5 : focusX, 0.0, 1.0), 4);
        settings.SkinFocusY = Math.Round(Math.Clamp(double.IsNaN(focusY) ? 0.5 : focusY, 0.0, 1.0), 4);
        settings.SkinScale = Math.Round(Math.Clamp(double.IsNaN(scale) ? 0.5 : scale, 0.05, 5.00), 4);
        if (overlayOpacity.HasValue)
        {
            settings.SkinOverlayOpacity = Math.Round(Math.Clamp(double.IsNaN(overlayOpacity.Value) ? 0.45 : overlayOpacity.Value, 0.00, 0.90), 2);
        }
        settings.SetSkinCropMemory(
            settings.SkinImagePath,
            settings.SkinAnchorX,
            settings.SkinAnchorY,
            settings.SkinFocusX,
            settings.SkinFocusY,
            settings.SkinScale);
        settings.Save(savePath);
    }

    private void BtnPickSkin_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择背景图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有文件|*.*"
        };

        if (ofd.ShowDialog(this) != true)
            return;

        try
        {
            var srcBmp = SkinService.LoadBitmapUnlocked(ofd.FileName);
            if (srcBmp == null)
            {
                System.Windows.MessageBox.Show(this, "无法读取该图片文件，请更换其他图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var defaultName = Path.GetFileNameWithoutExtension(ofd.FileName);
            var ext = Path.GetExtension(ofd.FileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
            var nameDlg = new SkinNameDialog(defaultName, srcBmp.PixelWidth, srcBmp.PixelHeight, ext, ChkDarkMode.IsChecked == true)
            {
                Owner = this,
                Icon = Icon
            };
            if (nameDlg.ShowDialog() != true)
                return;

            var imported = SkinService.ImportSkinImage(ofd.FileName, nameDlg.EnteredName, overwrite: true);
            var bmp = SkinService.LoadBitmapUnlocked(imported);
            if (bmp == null)
            {
                System.Windows.MessageBox.Show(this, "无法读取导入后的图片文件，请重试。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _skinPath = imported;
            _skinAnchorX = 0.50;
            _skinAnchorY = 0.50;
            _skinFocusX = 0.50;
            _skinFocusY = 0.50;
            _skinScale = SkinService.ComputeCoverScale(bmp.PixelWidth, bmp.PixelHeight, _mainWinWidth, _mainWinHeight);
            ChkSkinEnabled.IsChecked = true;

            var cropDlg = new SkinCropWindow(bmp, _mainWinWidth, _mainWinHeight, _skinAnchorX, _skinAnchorY, _skinScale, ChkDarkMode.IsChecked == true, _skinFocusX, _skinFocusY)
            {
                Owner = this,
                Icon = Icon
            };
            if (cropDlg.ShowDialog() == true)
            {
                _skinAnchorX = cropDlg.SelectedAnchorX;
                _skinAnchorY = cropDlg.SelectedAnchorY;
                _skinFocusX = cropDlg.SelectedFocusX;
                _skinFocusY = cropDlg.SelectedFocusY;
                _skinScale = cropDlg.SelectedScale;
                ChkSkinEnabled.IsChecked = true;
                PersistConfirmedSkinCrop(
                    _settings,
                    _skinPath,
                    _skinAnchorX,
                    _skinAnchorY,
                    _skinFocusX,
                    _skinFocusY,
                    _skinScale,
                    overlayOpacity: null);
            }

            PopulateSkinPresets();
            UpdateSkinInfoUi();
            PushSkinPreview();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"导入图片失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnCropSkin_Click(object sender, RoutedEventArgs e)
    {
        var bmp = SkinService.LoadBitmapUnlocked(_skinPath);
        if (bmp == null)
        {
            System.Windows.MessageBox.Show(this, "当前背景图片不存在，请重新选择图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cropDlg = new SkinCropWindow(bmp, _mainWinWidth, _mainWinHeight, _skinAnchorX, _skinAnchorY, _skinScale, ChkDarkMode.IsChecked == true, _skinFocusX, _skinFocusY)
        {
            Owner = this,
            Icon = Icon
        };
        if (cropDlg.ShowDialog() == true)
        {
            _skinAnchorX = cropDlg.SelectedAnchorX;
            _skinAnchorY = cropDlg.SelectedAnchorY;
            _skinFocusX = cropDlg.SelectedFocusX;
            _skinFocusY = cropDlg.SelectedFocusY;
            _skinScale = cropDlg.SelectedScale;
            ChkSkinEnabled.IsChecked = true;
            PersistConfirmedSkinCrop(
                _settings,
                _skinPath,
                _skinAnchorX,
                _skinAnchorY,
                _skinFocusX,
                _skinFocusY,
                _skinScale,
                overlayOpacity: null);
            UpdateSkinInfoUi();
            PushSkinPreview();
        }
    }

    private void BtnClearSkin_Click(object sender, RoutedEventArgs e)
    {
        ChkSkinEnabled.IsChecked = false;
        _skinPath = string.Empty;
        _skinAnchorX = 0.50;
        _skinAnchorY = 0.50;
        _skinFocusX = 0.50;
        _skinFocusY = 0.50;
        _skinScale = 0.50;
        SelectSkinPresetForPath(_skinPath);
        UpdateSkinInfoUi();
        PushSkinPreview();
    }

    private void SldSkinOverlay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncingSkinOverlay && TxtSkinOverlayVal != null)
        {
            _syncingSkinOverlay = true;
            try
            {
                TxtSkinOverlayVal.Text = $"{Math.Round(e.NewValue * 100)}";
            }
            finally
            {
                _syncingSkinOverlay = false;
            }
        }
        if (!_isInitializing)
            PushSkinPreview();
    }

    private void TxtSkinOverlayVal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _syncingSkinOverlay) return;
        var raw = TxtSkinOverlayVal.Text.Trim().TrimEnd('%');
        if (int.TryParse(raw, out int pct) && pct >= 0 && pct <= 90)
        {
            double val = pct / 100.0;
            _syncingSkinOverlay = true;
            try
            {
                SldSkinOverlay.Value = val;
            }
            finally
            {
                _syncingSkinOverlay = false;
            }
            PushSkinPreview();
        }
    }

    private void TxtSkinOverlayVal_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitSkinOverlayText();
            e.Handled = true;
        }
    }

    private void TxtSkinOverlayVal_LostFocus(object sender, RoutedEventArgs e) => CommitSkinOverlayText();

    private void CommitSkinOverlayText()
    {
        var raw = TxtSkinOverlayVal.Text.Trim().TrimEnd('%');
        int pct = int.TryParse(raw, out int parsed) ? Math.Clamp(parsed, 0, 90) : (int)Math.Round(SldSkinOverlay.Value * 100);
        double val = pct / 100.0;
        _syncingSkinOverlay = true;
        try
        {
            TxtSkinOverlayVal.Text = pct.ToString();
            SldSkinOverlay.Value = val;
        }
        finally
        {
            _syncingSkinOverlay = false;
        }
        if (!_isInitializing)
            PushSkinPreview();
    }

    private void BtnResetGeminiPrompt_Click(object sender, RoutedEventArgs e)
    {
        TxtGeminiPrompt.Text = AppSettings.DefaultGeminiPrompt;
    }

    private void BtnOpenGeminiHistory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = GeminiHistoryStore.DefaultFilePath;
            var target = File.Exists(path) ? path : (Path.GetDirectoryName(path) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch { }
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string prevTriggerMode = _settings.TriggerMode;
        if (CmbTriggerMode.SelectedItem is ComboBoxItem tm && tm.Tag is string tmTag)
        {
            _settings.TriggerMode = tmTag;
            if (!string.Equals(prevTriggerMode, tmTag, StringComparison.OrdinalIgnoreCase) &&
                (tmTag == "AutoSelect" || tmTag == "RightClick"))
            {
                _settings.AutoTranslateOnSelect = true;
            }
        }
        if (CmbHotkeyMode.SelectedItem is ComboBoxItem hk && hk.Tag is string hkTag)
            _settings.HotkeyMode = hkTag;

        CommitOpacityText();
        CommitVolumeText();
        CommitSkinOverlayText();

        _settings.AppIconMainColor = AppIconService.NormalizeMainColorId(_iconMainColor);
        _settings.AppIconBadgeColor = AppIconService.NormalizeBadgeColorId(_iconBadgeColor);

        _settings.SkinEnabled = ChkSkinEnabled.IsChecked == true && !string.IsNullOrWhiteSpace(_skinPath);
        _settings.SkinImagePath = _skinPath;
        _settings.SkinAnchorX = Math.Round(_skinAnchorX, 4);
        _settings.SkinAnchorY = Math.Round(_skinAnchorY, 4);
        _settings.SkinFocusX = Math.Round(_skinFocusX, 4);
        _settings.SkinFocusY = Math.Round(_skinFocusY, 4);
        _settings.SkinScale = Math.Round(_skinScale, 4);
        if (_settings.SkinEnabled && !string.IsNullOrWhiteSpace(_skinPath) && _settings.TryGetSkinCropMemory(_skinPath, out _))
        {
            _settings.SetSkinCropMemory(_skinPath, _skinAnchorX, _skinAnchorY, _skinFocusX, _skinFocusY, _skinScale);
        }
        _settings.SkinOverlayOpacity = Math.Round(SldSkinOverlay.Value, 2);
        _settings.SkinAutoRotateEnabled = ChkSkinAutoRotate.IsChecked == true;
        _settings.SkinAutoRotateMode = (CmbSkinAutoRotateMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Interval";
        _settings.SkinAutoRotateIntervalSeconds = CommitSkinRotateInterval();

        _settings.MergePdfLineBreaks = ChkMergePdf.IsChecked == true;
        _settings.DarkMode = ChkDarkMode.IsChecked == true;
        bool wantStartup = ChkLaunchAtStartup.IsChecked == true;
        bool startupApplied = StartupManager.SetAutoStart(wantStartup);
        _settings.LaunchAtStartup = startupApplied ? wantStartup : StartupManager.IsAutoStartEnabled();
        if (!startupApplied)
        {
            System.Windows.MessageBox.Show(
                this,
                "写入 Windows 开机自启注册表项失败，其他设置已保存。",
                "提示",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        _settings.WindowOpacity = Math.Round(SldOpacity.Value, 2);
        _settings.PronunciationVolume = Math.Round(SldVolume.Value, 2);

        _settings.BaiduAppId = TxtBaiduAppId.Text.Trim();
        _settings.BaiduSecretKey = PwdBaiduSecret.Password.Trim();

        _settings.DeepLApiKey = PwdDeepLKey.Password.Trim();
        _settings.DeepLXUrl = TxtDeepLXUrl.Text.Trim();

        _settings.GeminiApiKey = PwdGeminiKey.Password.Trim();
        _settings.GeminiModel = string.IsNullOrWhiteSpace(TxtGeminiModel.Text) ? "gemini-2.5-flash" : TxtGeminiModel.Text.Trim();
        _settings.GeminiAppAutoSubmit = ChkGeminiAutoSubmit.IsChecked == true;
        _settings.GeminiSyncIeltsNotebook = ChkGeminiSyncIelts.IsChecked == true;
        _settings.GeminiIeltsNotebookName = string.IsNullOrWhiteSpace(TxtIeltsNotebookName.Text)
            ? "IELTS learning"
            : TxtIeltsNotebookName.Text.Trim();
        _settings.GeminiPromptTemplate = string.IsNullOrWhiteSpace(TxtGeminiPrompt.Text)
            ? AppSettings.DefaultGeminiPrompt
            : TxtGeminiPrompt.Text;

        _settings.Save();
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
