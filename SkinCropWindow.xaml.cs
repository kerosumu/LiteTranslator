using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteTranslator.Services;

namespace LiteTranslator;

public partial class SkinCropWindow : Window
{
    private const double MinWindowWidth = 210;
    private const double MinWindowHeight = 150;

    private readonly BitmapImage _image;
    private readonly double _refWinW;
    private readonly double _refWinH;
    private readonly double _minScale;
    private readonly double _maxScale;

    private double _imgLeft;
    private double _imgTop;
    private double _imgDispW;
    private double _imgDispH;
    private double _previewScale = 1.0;

    private bool _isDraggingBox;
    private bool _isDraggingMinBox;
    private UIElement? _minBoxDragElement;
    private double _dragStartFocusX;
    private double _dragStartFocusY;
    private double _dragBoxLeftImg;
    private double _dragBoxTopImg;
    private double _dragBoxWImg;
    private double _dragBoxHImg;
    private bool _isResizingCorner;
    private double _cornerSignX;
    private double _cornerSignY;
    private double _cornerFixedImgX;
    private double _cornerFixedImgY;
    private double _cornerGrabOffsetImgX;
    private double _cornerGrabOffsetImgY;
    private System.Windows.Point _dragStartPt;
    private double _dragStartAnchorX;
    private double _dragStartAnchorY;
    private bool _isInitializing = true;
    private bool _syncingZoom;
    private bool _zoomTextDirty;

    public double SelectedAnchorX { get; private set; }
    public double SelectedAnchorY { get; private set; }
    public double SelectedFocusX { get; private set; }
    public double SelectedFocusY { get; private set; }
    public double SelectedScale { get; private set; }

    public SkinCropWindow(
        BitmapImage image,
        double refWinW,
        double refWinH,
        double initialAnchorX,
        double initialAnchorY,
        double initialScale,
        bool darkMode,
        double initialFocusX = 0.5,
        double initialFocusY = 0.5)
    {
        InitializeComponent();

        _image = image;
        _refWinW = Math.Max(MinWindowWidth, refWinW);
        _refWinH = Math.Max(MinWindowHeight, refWinH);
        _minScale = Math.Max(0.05, SkinService.ComputeCoverScale(image.PixelWidth, image.PixelHeight, _refWinW, _refWinH));
        _maxScale = Math.Max(3.00, _minScale * 2.0);

        SldZoom.Minimum = _minScale;
        SldZoom.Maximum = _maxScale;
        int minPct = (int)Math.Ceiling(_minScale * 100);
        int maxPct = (int)Math.Floor(_maxScale * 100);
        TxtZoomVal.ToolTip = $"可手动输入 {minPct}~{maxPct} 的整数";

        SelectedFocusX = double.IsNaN(initialFocusX) ? 0.5 : Math.Clamp(initialFocusX, 0.0, 1.0);
        SelectedFocusY = double.IsNaN(initialFocusY) ? 0.5 : Math.Clamp(initialFocusY, 0.0, 1.0);
        SelectedScale = double.IsNaN(initialScale) ? _minScale : Math.Clamp(initialScale, _minScale, _maxScale);
        (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
            _image.PixelWidth,
            _image.PixelHeight,
            initialAnchorX,
            initialAnchorY,
            SelectedScale,
            _refWinW,
            _refWinH,
            SelectedFocusX,
            SelectedFocusY);

        ImgPreview.Source = _image;
        TxtRefSize.Text = $"参考窗口: {Math.Round(_refWinW)}×{Math.Round(_refWinH)} · 原图: {_image.PixelWidth}×{_image.PixelHeight}";

        ApplyTheme(darkMode);
        SyncZoomControls(SelectedScale);
        _isInitializing = false;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyImmersiveDarkTitleBar(hwnd, darkMode);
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
        SetBrush("SurfaceBg", dark ? "#131313" : "#F8FAFC");
        SetBrush("SurfaceCard", dark ? "#1A1A1A" : "#FFFFFF");
        SetBrush("SurfaceInput", dark ? "#131313" : "#FFFFFF");
        SetBrush("BorderHairline", dark ? "#2A2A2A" : "#E2E8F0");
        SetBrush("BorderInput", dark ? "#333333" : "#CBD5E1");
        SetBrush("TextHeading", dark ? "#F2F2F2" : "#0F172A");
        SetBrush("TextLabel", dark ? "#C8C8C8" : "#334155");
        SetBrush("TextInput", dark ? "#F2F2F2" : "#0F172A");
        SetBrush("BtnSecondaryBg", dark ? "#242424" : "#FFFFFF");
        SetBrush("BtnSecondaryHover", dark ? "#303030" : "#E2E8F0");
        SetBrush("BtnSecondaryFg", dark ? "#E8E8E8" : "#334155");
        SetBrush("AccentBrush", dark ? "#2F80ED" : "#2563EB");
        SetBrush("AccentHoverBrush", dark ? "#2D74D7" : "#1D4ED8");
    }

    private void SyncZoomControls(double scale)
    {
        _syncingZoom = true;
        try
        {
            SldZoom.Value = Math.Clamp(scale, SldZoom.Minimum, SldZoom.Maximum);
            TxtZoomVal.Text = $"{Math.Round(SldZoom.Value * 100)}";
            _zoomTextDirty = false;
        }
        finally
        {
            _syncingZoom = false;
        }
    }

    private void PreviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePreviewLayout();

    private void UpdatePreviewLayout()
    {
        if (_image == null || PreviewCanvas == null || CropBox == null)
            return;

        double cw = PreviewCanvas.ActualWidth;
        double ch = PreviewCanvas.ActualHeight;
        if (cw <= 20 || ch <= 20 || _image.PixelWidth <= 0 || _image.PixelHeight <= 0)
            return;

        // Fit full image inside preview canvas with margin
        double pad = 24.0;
        _previewScale = Math.Min((cw - pad) / _image.PixelWidth, (ch - pad) / _image.PixelHeight);
        if (_previewScale <= 0) _previewScale = 0.1;

        _imgDispW = _image.PixelWidth * _previewScale;
        _imgDispH = _image.PixelHeight * _previewScale;
        _imgLeft = (cw - _imgDispW) / 2.0;
        _imgTop = (ch - _imgDispH) / 2.0;

        ImgPreview.Width = _imgDispW;
        ImgPreview.Height = _imgDispH;
        Canvas.SetLeft(ImgPreview, _imgLeft);
        Canvas.SetTop(ImgPreview, _imgTop);

        UpdateCropOverlay();
    }

    private void UpdateCropOverlay()
    {
        if (_image == null || PreviewCanvas == null || CropBox == null)
            return;
        if (_imgDispW <= 0 || _imgDispH <= 0) return;

        double cw = PreviewCanvas.ActualWidth;
        double ch = PreviewCanvas.ActualHeight;

        // CropBox represents the exact slice of the image visible in the (refWinW x refWinH) window at SelectedScale.
        double cropImgPxW = _refWinW / SelectedScale;
        double cropImgPxH = _refWinH / SelectedScale;
        double boxW = cropImgPxW * _previewScale;
        double boxH = cropImgPxH * _previewScale;

        double anchorCanvasX = _imgLeft + SelectedAnchorX * _imgDispW;
        double anchorCanvasY = _imgTop + SelectedAnchorY * _imgDispH;
        double boxLeft = anchorCanvasX - SelectedFocusX * boxW;
        double boxTop = anchorCanvasY - SelectedFocusY * boxH;

        double dispBoxW = Math.Max(12, boxW);
        double dispBoxH = Math.Max(12, boxH);
        CropBox.Width = dispBoxW;
        CropBox.Height = dispBoxH;
        Canvas.SetLeft(CropBox, boxLeft);
        Canvas.SetTop(CropBox, boxTop);

        // Movable yellow dashed box (210 x 150) & focus crosshair inside the CropBox interior
        double innerW = Math.Max(1, dispBoxW - 4);
        double innerH = Math.Max(1, dispBoxH - 4);
        double minBoxW = Math.Clamp((MinWindowWidth / SelectedScale) * _previewScale, 8, innerW);
        double minBoxH = Math.Clamp((MinWindowHeight / SelectedScale) * _previewScale, 8, innerH);
        MinWinBox.Width = minBoxW;
        MinWinBox.Height = minBoxH;
        MinWinIndicator.Width = minBoxW;
        MinWinIndicator.Height = minBoxH;
        Canvas.SetLeft(MinWinBox, SelectedFocusX * Math.Max(0, innerW - minBoxW));
        Canvas.SetTop(MinWinBox, SelectedFocusY * Math.Max(0, innerH - minBoxH));
        TxtMinWinBadge.Visibility = (minBoxW >= 54 && minBoxH >= 24) ? Visibility.Visible : Visibility.Collapsed;

        Canvas.SetLeft(FocusCrosshair, SelectedFocusX * innerW - 10);
        Canvas.SetTop(FocusCrosshair, SelectedFocusY * innerH - 10);

        // Update 4 dim masks over the preview area outside the CropBox
        double mLeft = Math.Max(0, boxLeft);
        double mTop = Math.Max(0, boxTop);
        double mRight = Math.Min(cw, boxLeft + boxW);
        double mBottom = Math.Min(ch, boxTop + boxH);

        SetRect(MaskTop, 0, 0, cw, mTop);
        SetRect(MaskBottom, 0, mBottom, cw, Math.Max(0, ch - mBottom));
        SetRect(MaskLeft, 0, mTop, mLeft, Math.Max(0, mBottom - mTop));
        SetRect(MaskRight, mRight, mTop, Math.Max(0, cw - mRight), Math.Max(0, mBottom - mTop));
    }

    private static void SetRect(System.Windows.Shapes.Rectangle rect, double left, double top, double w, double h)
    {
        Canvas.SetLeft(rect, left);
        Canvas.SetTop(rect, top);
        rect.Width = Math.Max(0, w);
        rect.Height = Math.Max(0, h);
    }

    private static double SnapFocusAxis(double v)
    {
        v = Math.Clamp(v, 0.0, 1.0);
        if (Math.Abs(v - 0.0) <= 0.025) return 0.0;
        if (Math.Abs(v - 0.5) <= 0.025) return 0.5;
        if (Math.Abs(v - 1.0) <= 0.025) return 1.0;
        return v;
    }

    private void MinWinBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not UIElement el) return;
        double innerW = Math.Max(1, CropBox.Width - 4);
        double innerH = Math.Max(1, CropBox.Height - 4);
        double slackX = innerW - MinWinBox.Width;
        double slackY = innerH - MinWinBox.Height;
        // If yellow box covers the whole blue box, let CropBox drag handle MinWinBox clicks; crosshair still drags focus.
        if (sender == MinWinBox && slackX <= 2 && slackY <= 2)
            return;

        _isDraggingMinBox = true;
        _minBoxDragElement = el;
        _dragStartPt = e.GetPosition(PreviewCanvas);
        _dragStartFocusX = SelectedFocusX;
        _dragStartFocusY = SelectedFocusY;
        _dragBoxWImg = _refWinW / SelectedScale;
        _dragBoxHImg = _refWinH / SelectedScale;
        _dragBoxLeftImg = SelectedAnchorX * _image.PixelWidth - SelectedFocusX * _dragBoxWImg;
        _dragBoxTopImg = SelectedAnchorY * _image.PixelHeight - SelectedFocusY * _dragBoxHImg;
        _minBoxDragElement.CaptureMouse();
        e.Handled = true;
    }

    private void MinWinBox_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingMinBox || _image.PixelWidth <= 0 || _image.PixelHeight <= 0) return;
        var pt = e.GetPosition(PreviewCanvas);
        double dx = pt.X - _dragStartPt.X;
        double dy = pt.Y - _dragStartPt.Y;

        double innerW = Math.Max(1, CropBox.Width - 4);
        double innerH = Math.Max(1, CropBox.Height - 4);
        double slackX = innerW - MinWinBox.Width;
        double slackY = innerH - MinWinBox.Height;
        double rangeX = slackX > 2 ? slackX : innerW;
        double rangeY = slackY > 2 ? slackY : innerH;

        SelectedFocusX = SnapFocusAxis(_dragStartFocusX + dx / rangeX);
        SelectedFocusY = SnapFocusAxis(_dragStartFocusY + dy / rangeY);
        SelectedAnchorX = Math.Clamp((_dragBoxLeftImg + SelectedFocusX * _dragBoxWImg) / _image.PixelWidth, 0.0, 1.0);
        SelectedAnchorY = Math.Clamp((_dragBoxTopImg + SelectedFocusY * _dragBoxHImg) / _image.PixelHeight, 0.0, 1.0);
        UpdateCropOverlay();
        e.Handled = true;
    }

    private void MinWinBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingMinBox) return;
        _isDraggingMinBox = false;
        _minBoxDragElement?.ReleaseMouseCapture();
        _minBoxDragElement = null;
        e.Handled = true;
    }

    private void CropBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Thumb) return;
        _isDraggingBox = true;
        _dragStartPt = e.GetPosition(PreviewCanvas);
        _dragStartAnchorX = SelectedAnchorX;
        _dragStartAnchorY = SelectedAnchorY;
        CropBox.CaptureMouse();
        e.Handled = true;
    }

    private void CropBox_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingBox || _imgDispW <= 0 || _imgDispH <= 0) return;
        var pt = e.GetPosition(PreviewCanvas);
        double dx = pt.X - _dragStartPt.X;
        double dy = pt.Y - _dragStartPt.Y;

        (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
            _image.PixelWidth,
            _image.PixelHeight,
            _dragStartAnchorX + dx / _imgDispW,
            _dragStartAnchorY + dy / _imgDispH,
            SelectedScale,
            _refWinW,
            _refWinH,
            SelectedFocusX,
            SelectedFocusY);
        UpdateCropOverlay();
    }

    private void CropBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingBox) return;
        _isDraggingBox = false;
        CropBox.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void Handle_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is not Thumb thumb || thumb.Tag is not string tag || _previewScale <= 0)
            return;

        double curW = _refWinW / SelectedScale;
        double curH = _refWinH / SelectedScale;
        double curLeft = SelectedAnchorX * _image.PixelWidth - SelectedFocusX * curW;
        double curTop = SelectedAnchorY * _image.PixelHeight - SelectedFocusY * curH;
        double curRight = curLeft + curW;
        double curBottom = curTop + curH;

        _cornerSignX = tag.Contains('R') ? 1.0 : -1.0;
        _cornerSignY = tag.Contains('B') ? 1.0 : -1.0;
        _cornerFixedImgX = Math.Clamp(_cornerSignX > 0 ? curLeft : curRight, 0.0, _image.PixelWidth);
        _cornerFixedImgY = Math.Clamp(_cornerSignY > 0 ? curTop : curBottom, 0.0, _image.PixelHeight);

        double draggedCornerX = _cornerSignX > 0 ? curRight : curLeft;
        double draggedCornerY = _cornerSignY > 0 ? curBottom : curTop;
        var pt = Mouse.GetPosition(PreviewCanvas);
        double ptImgX = (pt.X - _imgLeft) / _previewScale;
        double ptImgY = (pt.Y - _imgTop) / _previewScale;
        _cornerGrabOffsetImgX = ptImgX - draggedCornerX;
        _cornerGrabOffsetImgY = ptImgY - draggedCornerY;
        _isResizingCorner = true;
        e.Handled = true;
    }

    private void Handle_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_isResizingCorner || _previewScale <= 0)
            return;

        var pt = Mouse.GetPosition(PreviewCanvas);
        double targetImgX = (pt.X - _imgLeft) / _previewScale - _cornerGrabOffsetImgX;
        double targetImgY = (pt.Y - _imgTop) / _previewScale - _cornerGrabOffsetImgY;

        var res = SkinService.ComputeCornerResize(
            _image.PixelWidth,
            _image.PixelHeight,
            _refWinW,
            _refWinH,
            _cornerFixedImgX,
            _cornerFixedImgY,
            _cornerSignX,
            _cornerSignY,
            targetImgX,
            targetImgY,
            _minScale,
            _maxScale,
            SelectedFocusX,
            SelectedFocusY);

        SelectedAnchorX = res.AnchorX;
        SelectedAnchorY = res.AnchorY;
        SelectedScale = res.Scale;
        SyncZoomControls(SelectedScale);
        UpdateCropOverlay();
        e.Handled = true;
    }

    private void Handle_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _isResizingCorner = false;
        e.Handled = true;
    }

    private void PreviewCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        double step = e.Delta > 0 ? 1.08 : (1.0 / 1.08);
        SelectedScale = Math.Clamp(SelectedScale * step, _minScale, _maxScale);
        (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
            _image.PixelWidth, _image.PixelHeight, SelectedAnchorX, SelectedAnchorY, SelectedScale, _refWinW, _refWinH, SelectedFocusX, SelectedFocusY);
        SyncZoomControls(SelectedScale);
        UpdateCropOverlay();
        e.Handled = true;
    }

    private void SldZoom_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || _syncingZoom || TxtZoomVal == null) return;
        SelectedScale = Math.Clamp(e.NewValue, _minScale, _maxScale);
        (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
            _image.PixelWidth, _image.PixelHeight, SelectedAnchorX, SelectedAnchorY, SelectedScale, _refWinW, _refWinH, SelectedFocusX, SelectedFocusY);
        _syncingZoom = true;
        try
        {
            TxtZoomVal.Text = $"{Math.Round(SelectedScale * 100)}";
            _zoomTextDirty = false;
        }
        finally
        {
            _syncingZoom = false;
        }
        UpdateCropOverlay();
    }

    private void TxtZoomVal_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = string.IsNullOrEmpty(e.Text) || !e.Text.All(char.IsDigit);
    }

    private void TxtZoomVal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _syncingZoom || SldZoom == null) return;
        _zoomTextDirty = true;
        var raw = TxtZoomVal.Text.Trim().TrimEnd('%');
        int minPct = (int)Math.Ceiling(_minScale * 100);
        int maxPct = (int)Math.Floor(_maxScale * 100);
        if (int.TryParse(raw, out int pct) && pct >= minPct && pct <= maxPct)
        {
            SelectedScale = Math.Clamp(pct / 100.0, _minScale, _maxScale);
            (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
                _image.PixelWidth, _image.PixelHeight, SelectedAnchorX, SelectedAnchorY, SelectedScale, _refWinW, _refWinH, SelectedFocusX, SelectedFocusY);
            _syncingZoom = true;
            try
            {
                SldZoom.Value = SelectedScale;
            }
            finally
            {
                _syncingZoom = false;
            }
            UpdateCropOverlay();
        }
    }

    private void TxtZoomVal_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitZoomText();
            e.Handled = true;
        }
    }

    private void TxtZoomVal_LostFocus(object sender, RoutedEventArgs e) => CommitZoomText();

    private void CommitZoomText()
    {
        if (_zoomTextDirty)
        {
            var raw = TxtZoomVal.Text.Trim().TrimEnd('%');
            int minPct = (int)Math.Ceiling(_minScale * 100);
            int maxPct = (int)Math.Floor(_maxScale * 100);
            int currentRoundedPct = (int)Math.Round(SelectedScale * 100);
            if (int.TryParse(raw, out int parsed))
            {
                int clampedPct = Math.Clamp(parsed, minPct, maxPct);
                if (clampedPct != currentRoundedPct)
                    SelectedScale = Math.Clamp(clampedPct / 100.0, _minScale, _maxScale);
            }
            _zoomTextDirty = false;
        }
        (SelectedAnchorX, SelectedAnchorY) = SkinService.ClampAnchorToImage(
            _image.PixelWidth, _image.PixelHeight, SelectedAnchorX, SelectedAnchorY, SelectedScale, _refWinW, _refWinH, SelectedFocusX, SelectedFocusY);
        SyncZoomControls(SelectedScale);
        UpdateCropOverlay();
    }

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        SelectedAnchorX = 0.50;
        SelectedAnchorY = 0.50;
        SelectedFocusX = 0.50;
        SelectedFocusY = 0.50;
        SelectedScale = _minScale;
        SyncZoomControls(SelectedScale);
        UpdateCropOverlay();
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        CommitZoomText();
        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
