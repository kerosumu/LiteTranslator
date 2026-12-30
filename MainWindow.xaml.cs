using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteTranslator.Models;
using LiteTranslator.Services;
using LiteTranslator.Services.Translators;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace LiteTranslator;

public partial class MainWindow : Window
{
    private const int HotkeyId = 9001;

    private readonly AppSettings _settings;
    private readonly TranslationCoordinator _coordinator = new();
    private readonly SelectionMonitor _selectionMonitor;
    private readonly AudioPlayerService _audioPlayer;

    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ToolStripMenuItem? _trayAutoSelectItem;
    private WinForms.ToolStripMenuItem? _trayTopMostItem;
    private WinForms.ToolStripMenuItem? _trayDarkModeItem;
    private Drawing.Icon? _trayDrawingIcon;
    private IntPtr _hBigIcon;
    private IntPtr _hSmallIcon;
    private string _appliedTaskbarIconKey = string.Empty;
    private HwndSource? _hwndSource;
    private bool _isInitializing = true;
    private bool _isExiting;
    private bool _hotkeyRegistered = true;
    private string _hotkeyWarning = string.Empty;
    private BitmapImage? _skinBitmap;
    private string _skinLoadedPath = string.Empty;
    private bool _activeSkinEnabled;
    private double _activeSkinAnchorX = 0.5;
    private double _activeSkinAnchorY = 0.5;
    private double _activeSkinFocusX = 0.5;
    private double _activeSkinFocusY = 0.5;
    private double _activeSkinScale = 0.5;
    private double _activeSkinOverlay = 0.45;
    private string _lastTranslatedOnly = string.Empty;
    private string _lastWebFallbackUrl = string.Empty;
    private string _lastPronounceText = string.Empty;
    private string _lastUkAudioUrl = string.Empty;
    private string _lastUkFallbackUrl = string.Empty;
    private string _lastUsAudioUrl = string.Empty;
    private string _lastUsFallbackUrl = string.Empty;
    private string _lastResultStatus = string.Empty;
    private string? _playingAccent;
    private System.Windows.Threading.DispatcherTimer? _skinRotateTimer;
    private bool _wasMinimizedOrHidden;
    private bool _isSettingsDialogOpen;

    public MainWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _audioPlayer = new AudioPlayerService(Dispatcher);
        _audioPlayer.SetVolume(_settings.PronunciationVolume);
        _selectionMonitor = new SelectionMonitor(Dispatcher, _settings);
        _selectionMonitor.TextCaptured += OnSelectionCaptured;
        _selectionMonitor.CaptureStatusMessage += msg => Dispatcher.InvokeAsync(() => TxtStatus.Text = msg);

        RestoreWindowGeometry();
        if (_settings.SkinEnabled && !string.IsNullOrWhiteSpace(_settings.SkinImagePath))
        {
            var resolvedSkinPath = SkinService.ResolveExistingSkinPath(_settings.SkinImagePath);
            if (!string.IsNullOrWhiteSpace(resolvedSkinPath) &&
                !string.Equals(resolvedSkinPath, _settings.SkinImagePath, StringComparison.OrdinalIgnoreCase) &&
                System.IO.File.Exists(resolvedSkinPath))
            {
                _settings.SkinImagePath = resolvedSkinPath;
            }
            if (_settings.TryGetSkinCropMemory(_settings.SkinImagePath, out var mem))
            {
                _settings.SkinAnchorX = mem.AnchorX;
                _settings.SkinAnchorY = mem.AnchorY;
                _settings.SkinFocusX = mem.FocusX;
                _settings.SkinFocusY = mem.FocusY;
                _settings.SkinScale = mem.Scale;
            }
        }
        if (_settings.SkinEnabled && _settings.SkinAutoRotateEnabled && _settings.SkinAutoRotateMode == "OnStartup")
        {
            RotateToNextSkin(saveSettings: true);
        }
        ApplySettingsToUi();
        InitTrayIcon();

        SourceInitialized += MainWindow_SourceInitialized;
        Closing += MainWindow_Closing;
        SizeChanged += MainWindow_GeometryChanged;
        LocationChanged += MainWindow_GeometryChanged;
        IsVisibleChanged += MainWindow_IsVisibleChanged;
        StateChanged += MainWindow_StateChanged;
        Loaded += (_, _) =>
        {
            _isInitializing = false;
            _selectionMonitor.Start();
            ApplyNativeOpacity(_settings.WindowOpacity);
            UpdateSkinLayout();
            UpdateSkinAutoRotateTimer();
            UpdateStatusIdle();
            try { AppIconService.SyncShortcutIcons(_settings.AppIconMainColor, _settings.AppIconBadgeColor); } catch { }
            try { PeIconPatcher.CleanupStaleTempFiles(); } catch { }
            var mainIconSnap = _settings.AppIconMainColor;
            var badgeIconSnap = _settings.AppIconBadgeColor;
            _ = Task.Run(() =>
            {
                try { PeIconPatcher.SyncRunningExecutableIcon(mainIconSnap, badgeIconSnap); } catch { }
            });
        };
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, _settings.DarkMode);
        if (_hBigIcon != IntPtr.Zero)
        {
            NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, (IntPtr)NativeMethods.ICON_BIG, _hBigIcon);
            NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICON, _hBigIcon);
        }
        if (_hSmallIcon != IntPtr.Zero)
        {
            NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, (IntPtr)NativeMethods.ICON_SMALL, _hSmallIcon);
            NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICONSM, _hSmallIcon);
        }
        AppIconService.ApplyWindowTaskbarIconIdentity(
            hwnd,
            _settings.AppIconMainColor,
            _settings.AppIconBadgeColor,
            refreshTabButton: false);
        _appliedTaskbarIconKey = AppIconService.BuildIconKey(_settings.AppIconMainColor, _settings.AppIconBadgeColor);
        NativeMethods.SetWindowPos(
            hwnd, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        RegisterConfiguredHotkey();
    }

    private void ApplyNativeOpacity(double opacity)
    {
        Opacity = double.IsNaN(opacity) ? 1.0 : Math.Clamp(opacity, 0.20, 1.00);
    }

    private Rect GetCurrentMonitorWorkArea()
    {
        Rect work = SystemParameters.WorkArea;
        var hwnd = _hwndSource?.Handle ?? IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            var wa = WinForms.Screen.FromHandle(hwnd).WorkingArea;
            var dpiInfo = VisualTreeHelper.GetDpi(this);
            if (dpiInfo.DpiScaleX > 0 && dpiInfo.DpiScaleY > 0)
            {
                work = new Rect(
                    wa.Left / dpiInfo.DpiScaleX,
                    wa.Top / dpiInfo.DpiScaleY,
                    wa.Width / dpiInfo.DpiScaleX,
                    wa.Height / dpiInfo.DpiScaleY);
            }
        }
        return work;
    }

    private void ResizeThumb_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not Thumb thumb || thumb.Tag is not string dir)
            return;
        if (!_activeSkinEnabled || _skinBitmap == null || WindowState != WindowState.Normal)
            return;

        Rect work = GetCurrentMonitorWorkArea();

        double borderH = RootBorder.BorderThickness.Left + RootBorder.BorderThickness.Right;
        double borderV = RootBorder.BorderThickness.Top + RootBorder.BorderThickness.Bottom;

        var snap = SkinService.ComputeEdgeDoubleClickSnap(
            dir,
            _skinBitmap.PixelWidth,
            _skinBitmap.PixelHeight,
            _activeSkinAnchorX,
            _activeSkinAnchorY,
            _activeSkinScale,
            Left,
            Top,
            Width,
            Height,
            MinWidth,
            MinHeight,
            borderH,
            borderV,
            work.Left,
            work.Top,
            work.Width,
            work.Height,
            _activeSkinFocusX,
            _activeSkinFocusY);

        Left = snap.Left;
        Top = snap.Top;
        Width = snap.Width;
        Height = snap.Height;
        UpdateSkinLayout();
        e.Handled = true;
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (sender is not Thumb thumb || thumb.Tag is not string dir) return;

        if (dir.Contains('R'))
        {
            Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        }
        if (dir.Contains('B'))
        {
            Height = Math.Max(MinHeight, Height + e.VerticalChange);
        }
        if (dir.Contains('L'))
        {
            double newW = Math.Max(MinWidth, Width - e.HorizontalChange);
            double deltaW = Width - newW;
            Left += deltaW;
            Width = newW;
        }
        if (dir.Contains('T'))
        {
            double newH = Math.Max(MinHeight, Height - e.VerticalChange);
            double deltaH = Height - newH;
            Top += deltaH;
            Height = newH;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _ = _selectionMonitor.TriggerCaptureNowAsync();
        }
        return IntPtr.Zero;
    }

    private void RegisterConfiguredHotkey()
    {
        if (_hwndSource == null) return;
        var hwnd = _hwndSource.Handle;
        NativeMethods.UnregisterHotKey(hwnd, HotkeyId);

        (uint mods, uint vk) = _settings.HotkeyMode switch
        {
            "CtrlShiftQ" => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, (uint)NativeMethods.VK_Q),
            "F1" => (NativeMethods.MOD_NOREPEAT, (uint)NativeMethods.VK_F1),
            _ => (NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, (uint)NativeMethods.VK_Q)
        };

        bool ok = NativeMethods.RegisterHotKey(hwnd, HotkeyId, mods, vk);
        _hotkeyRegistered = ok;
        _hotkeyWarning = ok ? string.Empty : $"热键 {FormatHotkey(_settings.HotkeyMode)} 被占用 · 请在 ⚙ 更换";
        if (!ok)
        {
            TxtStatus.Text = _hotkeyWarning;
        }
    }

    private static string FormatHotkey(string mode) => mode switch
    {
        "CtrlShiftQ" => "Ctrl+Shift+Q",
        "F1" => "F1",
        _ => "Alt+Q"
    };

    private void RestoreWindowGeometry()
    {
        Width = _settings.WindowWidth;
        Height = _settings.WindowHeight;

        var work = SystemParameters.WorkArea;
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue &&
            _settings.WindowLeft.Value >= work.Left - 50 &&
            _settings.WindowLeft.Value <= work.Right - 80 &&
            _settings.WindowTop.Value >= work.Top - 10 &&
            _settings.WindowTop.Value <= work.Bottom - 60)
        {
            Left = _settings.WindowLeft.Value;
            Top = _settings.WindowTop.Value;
        }
        else
        {
            Left = work.Right - Width - 28;
            Top = work.Bottom - Height - 48;
        }
    }

    private void MainWindow_GeometryChanged(object? sender, EventArgs e)
    {
        if (_isInitializing || WindowState != WindowState.Normal) return;
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.WindowWidth = Width;
        _settings.WindowHeight = Height;
        UpdateSkinLayout();
    }

    private void RootBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateSkinLayout();
    }

    private void ApplySkin(bool enabled, string? path, double anchorX, double anchorY, double scale, double overlayOpacity, double focusX = 0.5, double focusY = 0.5)
    {
        var cleanPath = (path ?? string.Empty).Trim();
        if (!enabled || string.IsNullOrEmpty(cleanPath) || !System.IO.File.Exists(cleanPath))
        {
            _skinBitmap = null;
            _skinLoadedPath = string.Empty;
            ImgSkin.Source = null;
        }
        else if (!string.Equals(_skinLoadedPath, cleanPath, StringComparison.OrdinalIgnoreCase) || _skinBitmap == null)
        {
            _skinBitmap = SkinService.LoadBitmapUnlocked(cleanPath);
            _skinLoadedPath = _skinBitmap != null ? cleanPath : string.Empty;
            ImgSkin.Source = _skinBitmap;
        }

        _activeSkinEnabled = enabled && _skinBitmap != null;
        _activeSkinAnchorX = Math.Clamp(double.IsNaN(anchorX) ? 0.5 : anchorX, 0.0, 1.0);
        _activeSkinAnchorY = Math.Clamp(double.IsNaN(anchorY) ? 0.5 : anchorY, 0.0, 1.0);
        _activeSkinFocusX = Math.Clamp(double.IsNaN(focusX) ? 0.5 : focusX, 0.0, 1.0);
        _activeSkinFocusY = Math.Clamp(double.IsNaN(focusY) ? 0.5 : focusY, 0.0, 1.0);
        _activeSkinScale = Math.Clamp(double.IsNaN(scale) ? 0.5 : scale, 0.05, 5.00);
        _activeSkinOverlay = Math.Clamp(double.IsNaN(overlayOpacity) ? 0.45 : overlayOpacity, 0.00, 0.90);

        SkinBackdrop.Visibility = _activeSkinEnabled ? Visibility.Visible : Visibility.Collapsed;
        ApplyTheme();
        UpdateSkinLayout();
    }

    private void UpdateSkinLayout()
    {
        if (!_activeSkinEnabled || _skinBitmap == null)
            return;

        double w = Math.Max(0, RootBorder.ActualWidth - RootBorder.BorderThickness.Left - RootBorder.BorderThickness.Right);
        double h = Math.Max(0, RootBorder.ActualHeight - RootBorder.BorderThickness.Top - RootBorder.BorderThickness.Bottom);
        if (w <= 0 || h <= 0)
            return;

        SkinBackdrop.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 7, 7);

        var layout = SkinService.ComputeLayout(
            _skinBitmap.PixelWidth,
            _skinBitmap.PixelHeight,
            _activeSkinAnchorX,
            _activeSkinAnchorY,
            _activeSkinScale,
            w,
            h,
            _activeSkinFocusX,
            _activeSkinFocusY);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Snap(double v) => dpi > 0 ? Math.Round(v * dpi) / dpi : v;

        ImgSkin.Width = Math.Max(1.0, Snap(layout.Width));
        ImgSkin.Height = Math.Max(1.0, Snap(layout.Height));
        Canvas.SetLeft(ImgSkin, Snap(layout.Left));
        Canvas.SetTop(ImgSkin, Snap(layout.Top));

        SkinScrim.Background = _settings.DarkMode
            ? System.Windows.Media.Brushes.Black
            : System.Windows.Media.Brushes.White;
        SkinScrim.Opacity = _activeSkinOverlay;
    }

    private void UpdateSkinAutoRotateTimer()
    {
        if (_skinRotateTimer != null)
        {
            _skinRotateTimer.Stop();
            _skinRotateTimer = null;
        }

        if (_settings.SkinEnabled &&
            _settings.SkinAutoRotateEnabled &&
            _settings.SkinAutoRotateMode == "Interval" &&
            !_isSettingsDialogOpen)
        {
            int sec = Math.Clamp(
                _settings.SkinAutoRotateIntervalSeconds,
                SkinService.MinAutoRotateIntervalSeconds,
                SkinService.MaxAutoRotateIntervalSeconds);
            _skinRotateTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(sec)
            };
            _skinRotateTimer.Tick += (_, _) =>
            {
                if (!_isSettingsDialogOpen)
                    RotateToNextSkin(saveSettings: true);
            };
            _skinRotateTimer.Start();
        }
    }

    private void MainWindow_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_isInitializing || _isExiting) return;
        if (!IsVisible)
        {
            _wasMinimizedOrHidden = true;
        }
        else if (_wasMinimizedOrHidden && WindowState != WindowState.Minimized)
        {
            TryRotateSkinOnRestore();
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (_isInitializing || _isExiting) return;
        if (WindowState == WindowState.Minimized)
        {
            _wasMinimizedOrHidden = true;
        }
        else if (_wasMinimizedOrHidden && IsVisible)
        {
            TryRotateSkinOnRestore();
        }
    }

    private void TryRotateSkinOnRestore()
    {
        _wasMinimizedOrHidden = false;
        if (_settings.SkinEnabled &&
            _settings.SkinAutoRotateEnabled &&
            _settings.SkinAutoRotateMode == "OnRestore" &&
            !_isSettingsDialogOpen)
        {
            RotateToNextSkin(saveSettings: true);
        }
    }

    private bool RotateToNextSkin(bool saveSettings)
    {
        var skins = SkinService.GetAvailableSkins();
        if (skins.Count == 0) return false;

        double refW = ActualWidth >= 210 ? ActualWidth : _settings.WindowWidth;
        double refH = ActualHeight >= 150 ? ActualHeight : _settings.WindowHeight;
        string? curPath = _settings.SkinImagePath;

        for (int attempt = 0; attempt < skins.Count; attempt++)
        {
            var next = SkinService.SelectNextSkin(skins, curPath);
            if (next == null) break;

            var bmp = SkinService.LoadBitmapUnlocked(next.FilePath);
            if (bmp == null)
            {
                curPath = next.FilePath;
                continue;
            }

            var tr = SkinService.ResolveSkinTransform(_settings, next, bmp.PixelWidth, bmp.PixelHeight, refW, refH);
            _settings.SkinEnabled = true;
            _settings.SkinImagePath = next.FilePath;
            _settings.SkinAnchorX = Math.Round(tr.AnchorX, 4);
            _settings.SkinAnchorY = Math.Round(tr.AnchorY, 4);
            _settings.SkinFocusX = Math.Round(tr.FocusX, 4);
            _settings.SkinFocusY = Math.Round(tr.FocusY, 4);
            _settings.SkinScale = Math.Round(tr.Scale, 4);

            if (saveSettings) _settings.Save();
            if (!_isInitializing)
            {
                ApplySkin(
                    _settings.SkinEnabled,
                    _settings.SkinImagePath,
                    _settings.SkinAnchorX,
                    _settings.SkinAnchorY,
                    _settings.SkinScale,
                    _settings.SkinOverlayOpacity,
                    _settings.SkinFocusX,
                    _settings.SkinFocusY);
            }
            return true;
        }
        return false;
    }

    private void ApplyNativeWindowIcons(IntPtr bigIcon, IntPtr smallIcon)
    {
        var oldBig = _hBigIcon;
        var oldSmall = _hSmallIcon;
        _hBigIcon = bigIcon;
        _hSmallIcon = smallIcon;

        var hwnd = _hwndSource?.Handle ?? new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (_hBigIcon != IntPtr.Zero)
            {
                NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, (IntPtr)NativeMethods.ICON_BIG, _hBigIcon);
                NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICON, _hBigIcon);
            }
            if (_hSmallIcon != IntPtr.Zero)
            {
                NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, (IntPtr)NativeMethods.ICON_SMALL, _hSmallIcon);
                NativeMethods.SetClassLongPtr(hwnd, NativeMethods.GCLP_HICONSM, _hSmallIcon);
            }
            NativeMethods.SetWindowPos(
                hwnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        }

        if (oldBig != IntPtr.Zero) NativeMethods.DestroyIcon(oldBig);
        if (oldSmall != IntPtr.Zero) NativeMethods.DestroyIcon(oldSmall);
    }

    private void ApplyAppIcon(string? mainColorId, string? badgeColorId)
    {
        try
        {
            var (wpfIcon, trayIcon, bigIcon, smallIcon) = AppIconService.CreateWindowIconBundle(mainColorId, badgeColorId);
            Icon = wpfIcon;
            if (ImgAppLogo != null)
                ImgAppLogo.Source = wpfIcon;

            ApplyNativeWindowIcons(bigIcon, smallIcon);

            if (_trayIcon != null)
            {
                var old = _trayDrawingIcon;
                _trayDrawingIcon = trayIcon;
                _trayIcon.Icon = trayIcon;
                if (old != null && !ReferenceEquals(old, Drawing.SystemIcons.Application))
                    old.Dispose();
            }
            else if (!ReferenceEquals(trayIcon, Drawing.SystemIcons.Application))
            {
                trayIcon.Dispose();
            }
        }
        catch { }
    }

    private void ApplySettingsToUi()
    {
        Topmost = _settings.TopMost;
        ApplyNativeOpacity(_settings.WindowOpacity);
        _audioPlayer.SetVolume(_settings.PronunciationVolume);
        ApplyAppIcon(_settings.AppIconMainColor, _settings.AppIconBadgeColor);

        RbGoogle.IsChecked = _settings.ActiveEngine == "Google";
        RbBaidu.IsChecked = _settings.ActiveEngine == "Baidu";
        RbYoudao.IsChecked = _settings.ActiveEngine == "Youdao";
        RbDeepL.IsChecked = _settings.ActiveEngine == "DeepL";
        RbOxford.IsChecked = _settings.ActiveEngine == "Oxford";
        RbCollins.IsChecked = _settings.ActiveEngine == "Collins";
        RbGemini.IsChecked = _settings.ActiveEngine == "Gemini";

        ApplyLayout();
        ApplySkin(
            _settings.SkinEnabled,
            _settings.SkinImagePath,
            _settings.SkinAnchorX,
            _settings.SkinAnchorY,
            _settings.SkinScale,
            _settings.SkinOverlayOpacity,
            _settings.SkinFocusX,
            _settings.SkinFocusY);
        UpdateToggleVisuals();

        if (_trayAutoSelectItem != null) _trayAutoSelectItem.Checked = _settings.AutoTranslateOnSelect;
        if (_trayTopMostItem != null) _trayTopMostItem.Checked = _settings.TopMost;
        if (_trayDarkModeItem != null) _trayDarkModeItem.Checked = _settings.DarkMode;
    }

    private void ApplyLayout()
    {
        if (_settings.HorizontalLayout)
        {
            RowSource.Height = new GridLength(1, GridUnitType.Star);
            RowDivider.Height = new GridLength(0);
            RowResult.Height = new GridLength(0);

            ColSource.Width = new GridLength(1, GridUnitType.Star);
            ColDivider.Width = new GridLength(1);
            ColResult.Width = new GridLength(1.2, GridUnitType.Star);

            Grid.SetRow(SourcePanel, 0);
            Grid.SetColumn(SourcePanel, 0);
            Grid.SetRow(SplitDivider, 0);
            Grid.SetColumn(SplitDivider, 1);
            Grid.SetRow(ResultPanel, 0);
            Grid.SetColumn(ResultPanel, 2);

            TxtSource.MaxHeight = double.PositiveInfinity;
        }
        else
        {
            RowSource.Height = GridLength.Auto;
            RowDivider.Height = new GridLength(1);
            RowResult.Height = new GridLength(1, GridUnitType.Star);

            ColSource.Width = new GridLength(1, GridUnitType.Star);
            ColDivider.Width = new GridLength(0);
            ColResult.Width = new GridLength(0);

            Grid.SetRow(SourcePanel, 0);
            Grid.SetColumn(SourcePanel, 0);
            Grid.SetRow(SplitDivider, 1);
            Grid.SetColumn(SplitDivider, 0);
            Grid.SetRow(ResultPanel, 2);
            Grid.SetColumn(ResultPanel, 0);

            TxtSource.MaxHeight = 80;
        }
    }

    private void SetBrush(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private void ApplyTheme()
    {
        bool dark = _settings.DarkMode;
        bool hasSkin = _activeSkinEnabled;

        // Modern obsidian/carbon dark palette vs clean light palette
        // When a custom skin is active, panels become translucent glass so the background artwork shines through.
        SetBrush("SurfaceOuterBorder", dark ? "#303030" : "#CBD5E1");
        SetBrush("SurfaceRail",        hasSkin ? (dark ? "#990F0F0F" : "#A6EFF3F8") : (dark ? "#0F0F0F" : "#EFF3F8"));
        SetBrush("SurfaceChrome",      hasSkin ? (dark ? "#99171717" : "#A6F4F6FA") : (dark ? "#171717" : "#F4F6FA"));
        SetBrush("SurfaceSource",      hasSkin ? (dark ? "#661A1A1A" : "#73FAFBFD") : (dark ? "#1A1A1A" : "#FAFBFD"));
        SetBrush("SurfaceResult",      hasSkin ? (dark ? "#1A131313" : "#1AFFFFFF") : (dark ? "#131313" : "#FFFFFF"));
        SetBrush("SurfaceHover",       hasSkin ? (dark ? "#99262626" : "#B3E2E8F0") : (dark ? "#262626" : "#E2E8F0"));
        SetBrush("SurfacePressed",     hasSkin ? (dark ? "#B3323232" : "#CCD4DBE6") : (dark ? "#323232" : "#D4DBE6"));
        SetBrush("SurfaceActivePill",  hasSkin ? (dark ? "#B3242424" : "#CCDBEAFE") : (dark ? "#242424" : "#DBEAFE"));
        SetBrush("BorderHairline",     hasSkin ? (dark ? "#662A2A2A" : "#80CBD5E1") : (dark ? "#2A2A2A" : "#E2E8F0"));
        SetBrush("AccentBrush",        dark ? "#2F80ED" : "#2563EB");
        SetBrush("AccentTextBrush",    dark ? "#5EA0FF" : "#2563EB");
        SetBrush("ToggleActiveBg",     dark ? "#1A2B47" : "#DBEAFE");
        SetBrush("ToggleActiveFg",     dark ? "#5EA0FF" : "#1D4ED8");
        SetBrush("TextPrimary",        dark ? "#F2F2F2" : "#0F172A");
        SetBrush("TextSource",         dark ? "#E8E8E8" : "#1E293B");
        SetBrush("TextSecondary",      dark ? "#B0B0B0" : "#475569");
        SetBrush("TextMuted",          dark ? "#888888" : "#64748B");
        SetBrush("IconNormalFg",       dark ? "#C8C8C8" : "#334155");
        SetBrush("ActionBg",           hasSkin ? (dark ? "#B31E2530" : "#CCEAF2FF") : (dark ? "#1E2530" : "#EFF4FF"));
        SetBrush("ActionHoverBg",      hasSkin ? (dark ? "#CC283345" : "#E6DBEAFE") : (dark ? "#283345" : "#DBEAFE"));
        SetBrush("ActionBorder",       dark ? "#2F3E56" : "#BFDBFE");
        SetBrush("ActionFg",           dark ? "#69A7FF" : "#1D4ED8");
        SetBrush("ScrollThumb",        dark ? "#3A3A3A" : "#CBD5E1");
        SetBrush("ScrollThumbHover",   dark ? "#525252" : "#94A3B8");

        if (_activeSkinEnabled)
        {
            SkinScrim.Background = dark
                ? System.Windows.Media.Brushes.Black
                : System.Windows.Media.Brushes.White;
            SkinScrim.Opacity = _activeSkinOverlay;
        }

        BaiduPawPath.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#5EA0FF" : "#2932E1")!;
        YoudaoBadgeRect.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#E53935" : "#D92D20")!;
        DeepLMarkPath.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#5EC6FF" : "#0F2B46")!;
        DeepLDotEllipse.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#131313" : "#FFFFFF")!;
        OxfordBadgeRect.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#1D4ED8" : "#002147")!;
        CollinsBadgeRect.Fill = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? "#DC2626" : "#C81E1E")!;

        BtnTheme.Content = dark ? "☀" : "🌙";
        BtnTheme.ToolTip = dark ? "当前：暗夜模式（点击切换浅色）" : "当前：浅色模式（点击切换暗夜）";

        if (_hwndSource != null)
        {
            NativeMethods.ApplyImmersiveDarkTitleBar(_hwndSource.Handle, dark);
        }
        if (_trayDarkModeItem != null) _trayDarkModeItem.Checked = dark;
    }

    private void UpdateToggleVisuals()
    {
        var activeBg = (System.Windows.Media.Brush)Resources["ToggleActiveBg"];
        var activeFg = (System.Windows.Media.Brush)Resources["ToggleActiveFg"];
        var inactiveFg = (System.Windows.Media.Brush)Resources["TextSecondary"];

        if (_settings.AutoTranslateOnSelect)
        {
            BtnAutoSelect.Background = activeBg;
            BtnAutoSelect.Foreground = activeFg;
            BtnAutoSelect.ToolTip = $"自动划词：已开启（{_settings.TriggerMode} / 热键 {FormatHotkey(_settings.HotkeyMode)}）";
        }
        else
        {
            BtnAutoSelect.Background = System.Windows.Media.Brushes.Transparent;
            BtnAutoSelect.Foreground = inactiveFg;
            BtnAutoSelect.ToolTip = $"自动划词：已暂停（仍可按 {FormatHotkey(_settings.HotkeyMode)} 手动触发）";
        }

        if (_settings.TopMost)
        {
            BtnPin.Background = activeBg;
            BtnPin.Foreground = activeFg;
            BtnPin.ToolTip = "窗口置顶：已固定在最前端";
        }
        else
        {
            BtnPin.Background = System.Windows.Media.Brushes.Transparent;
            BtnPin.Foreground = inactiveFg;
            BtnPin.ToolTip = "窗口置顶：未置顶";
        }

        BtnLayout.ToolTip = _settings.HorizontalLayout ? "当前：左右双语布局（点击切换上下）" : "当前：上下紧凑布局（点击切换左右）";
    }

    private void UpdateStatusIdle()
    {
        if (!_hotkeyRegistered && !string.IsNullOrEmpty(_hotkeyWarning))
        {
            TxtStatus.Text = _hotkeyWarning;
            return;
        }

        var modeText = _settings.TriggerMode switch
        {
            "RightClick" => "右键翻译",
            "HotkeyOnly" => "仅快捷键",
            _ => "划词自动"
        };
        TxtStatus.Text = _settings.AutoTranslateOnSelect
            ? $"{modeText} · {FormatHotkey(_settings.HotkeyMode)}"
            : $"暂停划词 · {FormatHotkey(_settings.HotkeyMode)}";
    }

    private void InitTrayIcon()
    {
        _trayDrawingIcon = AppIconService.CreateTrayIcon(_settings.AppIconMainColor, _settings.AppIconBadgeColor);
        var menu = new WinForms.ContextMenuStrip();

        var showItem = new WinForms.ToolStripMenuItem("显示主窗口");
        showItem.Click += (_, _) => Dispatcher.Invoke(ShowAndActivate);

        _trayAutoSelectItem = new WinForms.ToolStripMenuItem("自动划词翻译") { Checked = _settings.AutoTranslateOnSelect };
        _trayAutoSelectItem.Click += (_, _) => Dispatcher.Invoke(ToggleAutoSelect);

        _trayTopMostItem = new WinForms.ToolStripMenuItem("窗口置顶") { Checked = _settings.TopMost };
        _trayTopMostItem.Click += (_, _) => Dispatcher.Invoke(ToggleTopMost);

        _trayDarkModeItem = new WinForms.ToolStripMenuItem("暗夜模式") { Checked = _settings.DarkMode };
        _trayDarkModeItem.Click += (_, _) => Dispatcher.Invoke(ToggleDarkMode);

        var settingsItem = new WinForms.ToolStripMenuItem("设置...");
        settingsItem.Click += (_, _) => Dispatcher.Invoke(OpenSettingsDialog);

        var exitItem = new WinForms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => Dispatcher.Invoke(ExitApplication);

        menu.Items.Add(showItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_trayAutoSelectItem);
        menu.Items.Add(_trayTopMostItem);
        menu.Items.Add(_trayDarkModeItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(exitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _trayDrawingIcon,
            Text = "LiteTranslator - 轻量划词翻译",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowAndActivate);
    }

    private static Drawing.Icon LoadBlueTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app_blue.ico");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null)
            {
                using var s = streamInfo.Stream;
                return new Drawing.Icon(s, new Drawing.Size(32, 32));
            }
        }
        catch
        {
            // Fallback below if resource stream unavailable.
        }
        return Drawing.SystemIcons.Application;
    }

    private void ShowAndActivate()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = _settings.TopMost;
        ApplyNativeOpacity(_settings.WindowOpacity);
        _audioPlayer.SetVolume(_settings.PronunciationVolume);
        Activate();
    }

    private void OnSelectionCaptured(string text)
    {
        Dispatcher.InvokeAsync(async () =>
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Topmost = _settings.TopMost;

            TxtSource.Text = text;
            await TranslateCurrentAsync(text).ConfigureAwait(true);
        });
    }

    private async Task TranslateCurrentAsync(string rawText, bool bypassCache = false)
    {
        _audioPlayer.Stop();
        _playingAccent = null;

        var text = TextNormalizer.Normalize(rawText, _settings.MergePdfLineBreaks);
        if (string.IsNullOrWhiteSpace(text))
        {
            HidePronunciationPanel();
            TxtResult.Text = string.Empty;
            ConfigActionsPanel.Visibility = Visibility.Collapsed;
            _lastTranslatedOnly = string.Empty;
            _lastWebFallbackUrl = string.Empty;
            _lastResultStatus = string.Empty;
            UpdateStatusIdle();
            return;
        }

        string engine = _settings.ActiveEngine;
        ConfigActionsPanel.Visibility = Visibility.Collapsed;
        HidePronunciationPanel();
        TxtStatus.Text = $"{DisplayEngineName(engine)} 翻译中...";

        try
        {
            var result = await _coordinator.TranslateAsync(engine, text, _settings, bypassCache).ConfigureAwait(true);

            if (!string.Equals(_settings.ActiveEngine, engine, StringComparison.OrdinalIgnoreCase))
                return;

            _lastWebFallbackUrl = result.WebFallbackUrl;

            if (result.Success)
            {
                _lastTranslatedOnly = result.TranslatedText;
                ApplyPronunciationUi(result);

                var sb = new StringBuilder();
                sb.Append(result.TranslatedText);
                if (result.DictEntries.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine();
                    foreach (var entry in result.DictEntries)
                    {
                        sb.AppendLine(entry);
                    }
                }
                TxtResult.Text = sb.ToString().TrimEnd();

                var langInfo = string.IsNullOrWhiteSpace(result.SourceLang) ? "auto" : result.SourceLang;
                _lastResultStatus = $"{DisplayEngineName(engine)} · {langInfo} · {result.ElapsedMs}ms";
                TxtStatus.Text = _lastResultStatus;
            }
            else
            {
                _lastTranslatedOnly = string.Empty;
                _lastResultStatus = result.NeedsConfiguration
                    ? $"{DisplayEngineName(engine)} 待配置"
                    : $"{DisplayEngineName(engine)} 失败";
                TxtResult.Text = result.ErrorMessage;
                TxtStatus.Text = _lastResultStatus;

                if (result.NeedsConfiguration || !string.IsNullOrWhiteSpace(result.WebFallbackUrl))
                {
                    BtnActionSettings.Visibility = result.NeedsConfiguration ? Visibility.Visible : Visibility.Collapsed;
                    BtnActionGeminiApp.Visibility = Visibility.Visible;
                    BtnActionOpenWeb.Visibility = !string.IsNullOrWhiteSpace(result.WebFallbackUrl) ? Visibility.Visible : Visibility.Collapsed;
                    ConfigActionsPanel.Visibility = Visibility.Visible;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer translation request.
        }
        catch (Exception ex)
        {
            TxtResult.Text = $"发生异常：{ex.Message}";
            TxtStatus.Text = "翻译异常";
        }
    }

    private static string DisplayEngineName(string engine) => engine switch
    {
        "Baidu" => "百度",
        "Youdao" => "有道",
        "DeepL" => "DeepL",
        "Oxford" => "牛津",
        "Collins" => "柯林斯",
        "Gemini" => "Gemini",
        _ => "Google"
    };

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private async void Engine_Checked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string engine)
        {
            _settings.ActiveEngine = engine;
            _settings.Save();

            var text = TxtSource.Text;
            if (!string.IsNullOrWhiteSpace(text))
            {
                await TranslateCurrentAsync(text).ConfigureAwait(true);
            }
            else
            {
                UpdateStatusIdle();
            }
        }
    }

    private void ToggleAutoSelect()
    {
        _settings.AutoTranslateOnSelect = !_settings.AutoTranslateOnSelect;
        _settings.Save();
        UpdateToggleVisuals();
        if (_trayAutoSelectItem != null) _trayAutoSelectItem.Checked = _settings.AutoTranslateOnSelect;
        UpdateStatusIdle();
    }

    private void ToggleTopMost()
    {
        _settings.TopMost = !_settings.TopMost;
        Topmost = _settings.TopMost;
        _settings.Save();
        UpdateToggleVisuals();
        if (_trayTopMostItem != null) _trayTopMostItem.Checked = _settings.TopMost;
    }

    private void ToggleDarkMode()
    {
        _settings.DarkMode = !_settings.DarkMode;
        _settings.Save();
        ApplyTheme();
        UpdateToggleVisuals();
    }

    private void BtnAutoSelect_Click(object sender, RoutedEventArgs e) => ToggleAutoSelect();

    private void BtnPin_Click(object sender, RoutedEventArgs e) => ToggleTopMost();

    private void BtnTheme_Click(object sender, RoutedEventArgs e) => ToggleDarkMode();

    private void BtnLayout_Click(object sender, RoutedEventArgs e)
    {
        _settings.HorizontalLayout = !_settings.HorizontalLayout;
        if (_settings.HorizontalLayout && Width < 380)
        {
            Width = 460;
            Height = Math.Max(Height, 190);
        }
        else if (!_settings.HorizontalLayout && Width > 420)
        {
            Width = 320;
            Height = Math.Max(Height, 225);
        }
        ApplyLayout();
        UpdateToggleVisuals();
        _settings.Save();
    }

    private async void BtnGeminiApp_Click(object sender, RoutedEventArgs e)
    {
        bool forceNew = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        await SendCurrentToGeminiAppAsync(forceNew).ConfigureAwait(true);
    }

    private async void BtnGeminiApp_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        await SendCurrentToGeminiAppAsync(forceNewQuery: true).ConfigureAwait(true);
    }

    private async Task SendCurrentToGeminiAppAsync(bool forceNewQuery)
    {
        var text = TextNormalizer.Normalize(TxtSource.Text, _settings.MergePdfLineBreaks);
        if (string.IsNullOrWhiteSpace(text))
        {
            TxtStatus.Text = "请先划选或输入文字";
            return;
        }
        TxtStatus.Text = forceNewQuery ? "正在强制重查并发送到 Gemini..." : "正在查找或发送到 Gemini...";
        var msg = await GeminiAppBridge.SendToGeminiAppAsync(text, _settings, Dispatcher, _selectionMonitor, forceNewQuery).ConfigureAwait(true);
        TxtStatus.Text = msg;
    }

    private void BtnOpenWeb_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastWebFallbackUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _lastWebFallbackUrl, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            TxtStatus.Text = $"无法打开网页：{ex.Message}";
        }
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsDialog();

    private async void OpenSettingsDialog()
    {
        double refW = ActualWidth >= 210 ? ActualWidth : _settings.WindowWidth;
        double refH = ActualHeight >= 150 ? ActualHeight : _settings.WindowHeight;
        var dlg = new SettingsWindow(
            _settings,
            refW,
            refH,
            onOpacityPreview: val => ApplyNativeOpacity(val),
            onVolumePreview: val => _audioPlayer.SetVolume(val),
            onTestVolume: val => _ = PlayVolumeTestAsync(val),
            onSkinPreview: (enabled, path, ax, ay, scale, overlay, fx, fy) => ApplySkin(enabled, path, ax, ay, scale, overlay, fx, fy),
            onAppIconPreview: (mainId, badgeId) => ApplyAppIcon(mainId, badgeId))
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var work = GetCurrentMonitorWorkArea();
        double dlgW = dlg.Width > 0 ? dlg.Width : 430;
        double dlgH = dlg.Height > 0 ? dlg.Height : 698;
        var (dlgLeft, dlgTop) = SettingsWindow.ComputeBesideOwnerPosition(Left, Top, refW, refH, dlgW, dlgH, work);
        dlg.Left = dlgLeft;
        dlg.Top = dlgTop;

        _isSettingsDialogOpen = true;
        _skinRotateTimer?.Stop();
        try
        {
            if (dlg.ShowDialog() == true)
            {
                _coordinator.ClearCache();
                ApplySettingsToUi();
                try { AppIconService.SyncShortcutIcons(_settings.AppIconMainColor, _settings.AppIconBadgeColor); } catch { }
                var newIconKey = AppIconService.BuildIconKey(_settings.AppIconMainColor, _settings.AppIconBadgeColor);
                var hwnd = _hwndSource?.Handle ?? new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero && !string.Equals(newIconKey, _appliedTaskbarIconKey, StringComparison.Ordinal))
                {
                    AppIconService.ApplyWindowTaskbarIconIdentity(
                        hwnd,
                        _settings.AppIconMainColor,
                        _settings.AppIconBadgeColor,
                        refreshTabButton: true,
                        isWindowActive: IsActive);
                    _appliedTaskbarIconKey = newIconKey;
                    var mainSnap = _settings.AppIconMainColor;
                    var badgeSnap = _settings.AppIconBadgeColor;
                    _ = Task.Run(() =>
                    {
                        try { PeIconPatcher.SyncRunningExecutableIcon(mainSnap, badgeSnap); } catch { }
                    });
                }
                RegisterConfiguredHotkey();
                if (!string.IsNullOrWhiteSpace(TxtSource.Text))
                {
                    await TranslateCurrentAsync(TxtSource.Text, bypassCache: true).ConfigureAwait(true);
                }
                else
                {
                    UpdateStatusIdle();
                }
            }
            else
            {
                _audioPlayer.Stop();
                _playingAccent = null;
                _audioPlayer.SetVolume(_settings.PronunciationVolume);
                ApplyNativeOpacity(_settings.WindowOpacity);
                ApplyAppIcon(_settings.AppIconMainColor, _settings.AppIconBadgeColor);
                ApplySkin(
                    _settings.SkinEnabled,
                    _settings.SkinImagePath,
                    _settings.SkinAnchorX,
                    _settings.SkinAnchorY,
                    _settings.SkinScale,
                    _settings.SkinOverlayOpacity,
                    _settings.SkinFocusX,
                    _settings.SkinFocusY);
            }
        }
        finally
        {
            _isSettingsDialogOpen = false;
            UpdateSkinAutoRotateTimer();
        }
    }

    private async Task PlayVolumeTestAsync(double previewVolume)
    {
        const string sample = "Hello, this is a pronunciation volume test.";
        _audioPlayer.SetVolume(previewVolume);
        var segments = PronunciationService.BuildPlaybackSegments(sample, null, null, isUs: false);
        if (segments.Count == 0) return;
        await _audioPlayer.PlaySegmentsAsync(segments).ConfigureAwait(true);
    }

    private void BtnHide_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void TxtSource_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = TranslateCurrentAsync(TxtSource.Text, bypassCache: true);
        }
    }

    private void TxtSource_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = string.IsNullOrEmpty(TxtSource.Text);
        TxtSourcePlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        BtnClearSource.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HidePronunciationPanel()
    {
        _lastPronounceText = string.Empty;
        _lastUkAudioUrl = string.Empty;
        _lastUkFallbackUrl = string.Empty;
        _lastUsAudioUrl = string.Empty;
        _lastUsFallbackUrl = string.Empty;
        _playingAccent = null;

        ResetPillHighlights();
        TxtMetaHeader.Text = string.Empty;
        TxtMetaHeader.Visibility = Visibility.Collapsed;
        BtnSpeakUk.Visibility = Visibility.Collapsed;
        BtnSpeakUs.Visibility = Visibility.Collapsed;
        PhoneticPillsPanel.Visibility = Visibility.Collapsed;
        PronunciationPanel.Visibility = Visibility.Collapsed;
    }

    private void ResetPillHighlights()
    {
        BtnSpeakUk.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        BtnSpeakUk.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
        BtnSpeakUs.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        BtnSpeakUs.ClearValue(System.Windows.Controls.Control.BorderBrushProperty);
    }

    private void ApplyPronunciationUi(TranslationResult result)
    {
        ResetPillHighlights();

        bool hasMeta = !string.IsNullOrWhiteSpace(result.Phonetic);
        if (hasMeta)
        {
            TxtMetaHeader.Text = result.Phonetic;
            TxtMetaHeader.Visibility = Visibility.Visible;
        }
        else
        {
            TxtMetaHeader.Text = string.Empty;
            TxtMetaHeader.Visibility = Visibility.Collapsed;
        }

        _lastPronounceText = result.PronounceText;
        _lastUkAudioUrl = result.UkAudioUrl;
        _lastUkFallbackUrl = result.UkAudioFallbackUrl;
        _lastUsAudioUrl = result.UsAudioUrl;
        _lastUsFallbackUrl = result.UsAudioFallbackUrl;

        bool hasSpeakText = !string.IsNullOrWhiteSpace(_lastPronounceText);
        bool hasUk = hasSpeakText || !string.IsNullOrWhiteSpace(result.UkPhonetic) || !string.IsNullOrWhiteSpace(_lastUkAudioUrl) || !string.IsNullOrWhiteSpace(_lastUkFallbackUrl);
        bool hasUs = hasSpeakText || !string.IsNullOrWhiteSpace(result.UsPhonetic) || !string.IsNullOrWhiteSpace(_lastUsAudioUrl) || !string.IsNullOrWhiteSpace(_lastUsFallbackUrl);

        if (hasUk)
        {
            if (!string.IsNullOrWhiteSpace(result.UkPhonetic))
            {
                TxtUkPhonetic.Text = result.UkPhonetic;
                TxtUkPhonetic.Visibility = Visibility.Visible;
                BtnSpeakUk.ToolTip = $"点击播放英式发音 {result.UkPhonetic}（播放中再次点击可停止）";
            }
            else
            {
                TxtUkPhonetic.Text = string.Empty;
                TxtUkPhonetic.Visibility = Visibility.Collapsed;
                BtnSpeakUk.ToolTip = "点击朗读英式发音（播放中再次点击可停止）";
            }
            BtnSpeakUk.Visibility = Visibility.Visible;
        }
        else
        {
            BtnSpeakUk.Visibility = Visibility.Collapsed;
        }

        if (hasUs)
        {
            if (!string.IsNullOrWhiteSpace(result.UsPhonetic))
            {
                TxtUsPhonetic.Text = result.UsPhonetic;
                TxtUsPhonetic.Visibility = Visibility.Visible;
                BtnSpeakUs.ToolTip = $"点击播放美式发音 {result.UsPhonetic}（播放中再次点击可停止）";
            }
            else
            {
                TxtUsPhonetic.Text = string.Empty;
                TxtUsPhonetic.Visibility = Visibility.Collapsed;
                BtnSpeakUs.ToolTip = "点击朗读美式发音（播放中再次点击可停止）";
            }
            BtnSpeakUs.Visibility = Visibility.Visible;
        }
        else
        {
            BtnSpeakUs.Visibility = Visibility.Collapsed;
        }

        bool hasPills = hasUk || hasUs;
        PhoneticPillsPanel.Visibility = hasPills ? Visibility.Visible : Visibility.Collapsed;
        PronunciationPanel.Visibility = (hasMeta || hasPills) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnSpeakUk_Click(object sender, RoutedEventArgs e) => _ = PlayPronunciationAsync(isUs: false);

    private void BtnSpeakUs_Click(object sender, RoutedEventArgs e) => _ = PlayPronunciationAsync(isUs: true);

    private async Task PlayPronunciationAsync(bool isUs)
    {
        var accent = isUs ? "US" : "UK";
        if (_playingAccent == accent)
        {
            _audioPlayer.Stop();
            _playingAccent = null;
            ResetPillHighlights();
            if (!string.IsNullOrEmpty(_lastResultStatus))
                TxtStatus.Text = _lastResultStatus;
            else
                UpdateStatusIdle();
            return;
        }

        var primary = isUs ? _lastUsAudioUrl : _lastUkAudioUrl;
        var fallback = isUs ? _lastUsFallbackUrl : _lastUkFallbackUrl;
        var segments = PronunciationService.BuildPlaybackSegments(_lastPronounceText, primary, fallback, isUs);
        if (segments.Count == 0)
        {
            TxtStatus.Text = "暂无可用发音";
            return;
        }

        var playingMsg = isUs ? "正在朗读美音..." : "正在朗读英音...";
        var targetBtn = isUs ? BtnSpeakUs : BtnSpeakUk;
        _playingAccent = accent;
        ResetPillHighlights();
        targetBtn.Background = (System.Windows.Media.Brush)Resources["ToggleActiveBg"];
        targetBtn.BorderBrush = (System.Windows.Media.Brush)Resources["AccentBrush"];
        TxtStatus.Text = playingMsg;

        var (started, error) = await _audioPlayer.PlaySegmentsAsync(segments, isPlaying =>
        {
            if (!isPlaying && _playingAccent == accent)
            {
                _playingAccent = null;
                ResetPillHighlights();
                if (TxtStatus.Text == playingMsg && !string.IsNullOrEmpty(_lastResultStatus))
                {
                    TxtStatus.Text = _lastResultStatus;
                }
            }
        }).ConfigureAwait(true);

        if (!started && !string.IsNullOrWhiteSpace(error))
        {
            if (_playingAccent == accent) _playingAccent = null;
            ResetPillHighlights();
            TxtStatus.Text = error;
        }
    }

    private void BtnClearSource_Click(object sender, RoutedEventArgs e)
    {
        _audioPlayer.Stop();
        _playingAccent = null;
        TxtSource.Text = string.Empty;
        HidePronunciationPanel();
        TxtResult.Text = string.Empty;
        ConfigActionsPanel.Visibility = Visibility.Collapsed;
        _lastTranslatedOnly = string.Empty;
        _lastWebFallbackUrl = string.Empty;
        _lastResultStatus = string.Empty;
        UpdateStatusIdle();
    }

    private async void BtnRetranslate_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(TxtSource.Text))
            await TranslateCurrentAsync(TxtSource.Text, bypassCache: true).ConfigureAwait(true);
    }

    private void BtnCopyResult_Click(object sender, RoutedEventArgs e)
    {
        var toCopy = !string.IsNullOrWhiteSpace(_lastTranslatedOnly) ? _lastTranslatedOnly : TxtResult.Text;
        if (string.IsNullOrWhiteSpace(toCopy)) return;
        try
        {
            System.Windows.Clipboard.SetText(toCopy);
            TxtStatus.Text = "已复制译文";
        }
        catch
        {
            TxtStatus.Text = "复制失败";
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        CleanupResources();
    }

    private void ExitApplication()
    {
        _isExiting = true;
        _settings.Save();
        Close();
        System.Windows.Application.Current.Shutdown(0);
    }

    private void CleanupResources()
    {
        if (_skinRotateTimer != null)
        {
            _skinRotateTimer.Stop();
            _skinRotateTimer = null;
        }
        _audioPlayer.Dispose();
        _selectionMonitor.Dispose();
        _coordinator.Dispose();
        if (_hwndSource != null)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        if (_trayDrawingIcon != null)
        {
            _trayDrawingIcon.Dispose();
            _trayDrawingIcon = null;
        }
        if (_hBigIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hBigIcon);
            _hBigIcon = IntPtr.Zero;
        }
        if (_hSmallIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hSmallIcon);
            _hSmallIcon = IntPtr.Zero;
        }
        PeIconPatcher.ScheduleExitCleanup();
    }
}
