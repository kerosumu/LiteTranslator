using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiteTranslator.Models;

namespace LiteTranslator.Services;

public sealed class SelectionMonitor : IDisposable
{
    private static readonly HashSet<string> IgnoredWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "NotifyIconOverflowWindow",
        "TaskListThumbnailWnd"
    };

    private const int DragThresholdPx = 8;
    private const int ClickRadiusPx = 8;
    private const long RightClickSelectionWindowMs = 6000;

    private readonly Dispatcher _dispatcher;
    private readonly AppSettings _settings;
    private readonly uint _ownPid;
    private readonly NativeMethods.LowLevelMouseProc _hookProc;

    private IntPtr _hookHandle = IntPtr.Zero;
    private NativeMethods.POINT _downPt;
    private uint _downTime;
    private NativeMethods.POINT _lastUpPt;
    private uint _lastUpTime;
    private bool _isLeftDown;

    private bool _pendingRightClickSelection;
    private long _pendingSelectionTick;
    private bool _swallowedRightDown;

    private int _captureInFlight;
    private string _lastCapturedText = string.Empty;
    private long _lastCaptureTick;
    private volatile bool _isSuspended;

    public event Action<string>? TextCaptured;
    public event Action<string>? CaptureStatusMessage;

    public bool IsHookActive => _hookHandle != IntPtr.Zero;

    public bool IsSuspended
    {
        get => _isSuspended;
        set => _isSuspended = value;
    }

    public SelectionMonitor(Dispatcher dispatcher, AppSettings settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _ownPid = (uint)Environment.ProcessId;
        _hookProc = HookCallback;
    }

    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;
        using var curProc = Process.GetCurrentProcess();
        using var curModule = curProc.MainModule;
        var hMod = curModule != null ? NativeMethods.GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
        _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _hookProc, hMod, 0);
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    public Task TriggerCaptureNowAsync()
    {
        return CaptureAsync(forceHotkey: true);
    }

    internal static bool IsPendingSelectionValid(bool pending, long selectionTick, long nowTick)
    {
        return pending && (nowTick - selectionTick) >= 0 && (nowTick - selectionTick) <= RightClickSelectionWindowMs;
    }

    private bool IsPointInOwnOrIgnoredWindow(NativeMethods.POINT pt)
    {
        var hwndAtPt = NativeMethods.WindowFromPoint(pt);
        if (hwndAtPt == IntPtr.Zero) return false;
        var rootAtPt = NativeMethods.GetAncestor(hwndAtPt, NativeMethods.GA_ROOT);
        var checkHwnd = rootAtPt != IntPtr.Zero ? rootAtPt : hwndAtPt;
        NativeMethods.GetWindowThreadProcessId(checkHwnd, out var ptPid);
        if (ptPid == _ownPid) return true;
        var ptClass = NativeMethods.GetWindowClassName(checkHwnd);
        return IgnoredWindowClasses.Contains(ptClass);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && !_isSuspended && _settings.AutoTranslateOnSelect && _settings.TriggerMode != "HotkeyOnly")
            {
                int msg = wParam.ToInt32();
                var hookStruct = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

                if (msg == NativeMethods.WM_LBUTTONDOWN)
                {
                    _isLeftDown = true;
                    _downPt = hookStruct.pt;
                    _downTime = hookStruct.time;
                }
                else if (msg == NativeMethods.WM_LBUTTONUP && _isLeftDown)
                {
                    _isLeftDown = false;
                    int dx = Math.Abs(hookStruct.pt.X - _downPt.X);
                    int dy = Math.Abs(hookStruct.pt.Y - _downPt.Y);
                    bool isDrag = dx >= DragThresholdPx || dy >= DragThresholdPx;

                    uint dblTime = NativeMethods.GetDoubleClickTime();
                    bool isDoubleClick =
                        _lastUpTime != 0 &&
                        (hookStruct.time - _lastUpTime) <= dblTime &&
                        Math.Abs(hookStruct.pt.X - _lastUpPt.X) <= ClickRadiusPx &&
                        Math.Abs(hookStruct.pt.Y - _lastUpPt.Y) <= ClickRadiusPx;

                    _lastUpPt = hookStruct.pt;
                    _lastUpTime = hookStruct.time;

                    if (_settings.TriggerMode == "AutoSelect")
                    {
                        if ((isDrag || isDoubleClick) && !NativeMethods.IsModifierHeld())
                        {
                            var pt = hookStruct.pt;
                            _ = Task.Run(async () =>
                            {
                                await Task.Delay(isDoubleClick ? 70 : 50).ConfigureAwait(false);
                                await CaptureAsync(forceHotkey: false, cursorPt: pt).ConfigureAwait(false);
                            });
                        }
                    }
                    else if (_settings.TriggerMode == "RightClick")
                    {
                        if ((isDrag || isDoubleClick) && !IsPointInOwnOrIgnoredWindow(hookStruct.pt))
                        {
                            _pendingRightClickSelection = true;
                            _pendingSelectionTick = Environment.TickCount64;
                        }
                        else
                        {
                            _pendingRightClickSelection = false;
                        }
                    }
                }
                else if (_settings.TriggerMode == "RightClick" && msg == NativeMethods.WM_RBUTTONDOWN)
                {
                    if (IsPendingSelectionValid(_pendingRightClickSelection, _pendingSelectionTick, Environment.TickCount64) &&
                        !NativeMethods.IsModifierHeld() &&
                        !IsPointInOwnOrIgnoredWindow(hookStruct.pt))
                    {
                        _pendingRightClickSelection = false;
                        _swallowedRightDown = true;
                        var pt = hookStruct.pt;
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(25).ConfigureAwait(false);
                            await CaptureAsync(forceHotkey: false, cursorPt: pt).ConfigureAwait(false);
                        });
                        // Swallow right-click down so the target app keeps focus & selection intact (no context menu).
                        return (IntPtr)1;
                    }
                }
                else if (_settings.TriggerMode == "RightClick" && msg == NativeMethods.WM_RBUTTONUP)
                {
                    if (_swallowedRightDown)
                    {
                        _swallowedRightDown = false;
                        return (IntPtr)1;
                    }

                    if (!NativeMethods.IsModifierHeld() && !IsPointInOwnOrIgnoredWindow(hookStruct.pt))
                    {
                        var pt = hookStruct.pt;
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(20).ConfigureAwait(false);
                            await CaptureUiaOnlyAsync(pt).ConfigureAwait(false);
                        });
                    }
                }
            }
        }
        catch
        {
            // Never allow exceptions to unwind across native hook boundaries.
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private async Task CaptureUiaOnlyAsync(NativeMethods.POINT cursorPt)
    {
        if (Interlocked.CompareExchange(ref _captureInFlight, 1, 0) != 0)
            return;

        try
        {
            if (_isSuspended) return;
            if (IsPointInOwnOrIgnoredWindow(cursorPt)) return;

            var fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            NativeMethods.GetWindowThreadProcessId(fg, out var fgPid);
            if (fgPid == _ownPid) return;
            var fgClass = NativeMethods.GetWindowClassName(fg);
            if (IgnoredWindowClasses.Contains(fgClass)) return;

            var captured = await TryGetSelectionViaUiaAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(captured)) return;

            var normalized = TextNormalizer.Normalize(captured, _settings.MergePdfLineBreaks);
            if (string.IsNullOrWhiteSpace(normalized)) return;

            long nowTick = Environment.TickCount64;
            if (normalized == _lastCapturedText && (nowTick - _lastCaptureTick) < 1500)
                return;

            _lastCapturedText = normalized;
            _lastCaptureTick = nowTick;
            TextCaptured?.Invoke(normalized);
        }
        catch
        {
            // Ignore transient UIA failures.
        }
        finally
        {
            Interlocked.Exchange(ref _captureInFlight, 0);
        }
    }

    private async Task CaptureAsync(bool forceHotkey, NativeMethods.POINT? cursorPt = null)
    {
        if (Interlocked.CompareExchange(ref _captureInFlight, 1, 0) != 0)
            return;

        try
        {
            if (_isSuspended) return;

            var fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero)
            {
                if (forceHotkey)
                    CaptureStatusMessage?.Invoke("未检测到选中文本（请先选中文字）");
                return;
            }

            NativeMethods.GetWindowThreadProcessId(fg, out var fgPid);
            if (fgPid == _ownPid && !forceHotkey) return;

            string targetClass = NativeMethods.GetWindowClassName(fg);
            if (!forceHotkey && cursorPt.HasValue)
            {
                if (IsPointInOwnOrIgnoredWindow(cursorPt.Value)) return;
                if (string.IsNullOrEmpty(targetClass))
                {
                    var hwndAtPt = NativeMethods.WindowFromPoint(cursorPt.Value);
                    var rootAtPt = hwndAtPt != IntPtr.Zero ? NativeMethods.GetAncestor(hwndAtPt, NativeMethods.GA_ROOT) : IntPtr.Zero;
                    targetClass = NativeMethods.GetWindowClassName(rootAtPt != IntPtr.Zero ? rootAtPt : hwndAtPt);
                }
            }

            if (!forceHotkey && IgnoredWindowClasses.Contains(targetClass))
                return;

            if (!forceHotkey && NativeMethods.IsModifierHeld())
                return;

            // When triggered by a global hotkey (e.g. Alt+Q or Ctrl+Shift+Q), wait briefly for the user to
            // release modifier keys and synthesize releases for any still-held modifiers so SendCtrlC()
            // sends a clean Ctrl+C instead of Alt+Ctrl+C / Ctrl+Shift+C.
            if (forceHotkey)
            {
                var sw = Stopwatch.StartNew();
                while (NativeMethods.IsAnyModifierHeld() && sw.ElapsedMilliseconds < 280)
                {
                    await Task.Delay(15).ConfigureAwait(false);
                }
                if (NativeMethods.IsAnyModifierHeld())
                {
                    NativeMethods.ReleaseHeldModifiers();
                }
                await Task.Delay(20).ConfigureAwait(false);
            }

            // Tier 1: non-invasive UI Automation selection query with ~120ms budget.
            string? captured = await TryGetSelectionViaUiaAsync().ConfigureAwait(false);

            // Tier 2: safe clipboard copy & restore fallback (preserves Text, Image, and FileDropList).
            if (string.IsNullOrWhiteSpace(captured))
            {
                if (!forceHotkey && targetClass.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase))
                    return;

                captured = await TryGetSelectionViaClipboardAsync(forceHotkey).ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(captured))
            {
                if (forceHotkey)
                    CaptureStatusMessage?.Invoke("未检测到选中文本（请先选中文字）");
                return;
            }

            var normalized = TextNormalizer.Normalize(captured, _settings.MergePdfLineBreaks);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                if (forceHotkey)
                    CaptureStatusMessage?.Invoke("未检测到选中文本（请先选中文字）");
                return;
            }

            long nowTick = Environment.TickCount64;
            if (!forceHotkey &&
                normalized == _lastCapturedText &&
                (nowTick - _lastCaptureTick) < 1500)
            {
                return;
            }

            _lastCapturedText = normalized;
            _lastCaptureTick = nowTick;

            TextCaptured?.Invoke(normalized);
        }
        catch
        {
            // Ignore transient UIA/clipboard access failures.
        }
        finally
        {
            Interlocked.Exchange(ref _captureInFlight, 0);
        }
    }

    private static async Task<string?> TryGetSelectionViaUiaAsync()
    {
        var uiaTask = Task.Run(() =>
        {
            try
            {
                var el = AutomationElement.FocusedElement;
                if (el == null) return null;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out var patternObj) && patternObj is TextPattern textPattern)
                {
                    var ranges = textPattern.GetSelection();
                    if (ranges != null && ranges.Length > 0)
                    {
                        var text = ranges[0].GetText(TextNormalizer.MaxLength);
                        if (!string.IsNullOrWhiteSpace(text))
                            return text;
                    }
                }
            }
            catch
            {
                // Many apps (browsers/PDF/Electron) may not expose TextPattern cleanly.
            }
            return null;
        });

        var finished = await Task.WhenAny(uiaTask, Task.Delay(120)).ConfigureAwait(false);
        return finished == uiaTask ? await uiaTask.ConfigureAwait(false) : null;
    }

    private async Task<string?> TryGetSelectionViaClipboardAsync(bool forceHotkey)
    {
        bool canTouchClipboard = true;
        string? previousText = null;
        BitmapSource? previousImage = null;
        StringCollection? previousFiles = null;

        await _dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    previousText = System.Windows.Clipboard.GetText();
                }
                else if (System.Windows.Clipboard.ContainsImage())
                {
                    previousImage = System.Windows.Clipboard.GetImage();
                }
                else if (System.Windows.Clipboard.ContainsFileDropList())
                {
                    previousFiles = System.Windows.Clipboard.GetFileDropList();
                }
            }
            catch
            {
                // Clipboard temporarily locked by another app.
                canTouchClipboard = false;
            }
        });

        if (!canTouchClipboard) return null;

        uint seqBefore = NativeMethods.GetClipboardSequenceNumber();
        await Task.Delay(25).ConfigureAwait(false);

        NativeMethods.SendCtrlC();

        bool changed = false;
        for (int i = 0; i < 18; i++)
        {
            await Task.Delay(20).ConfigureAwait(false);
            if (NativeMethods.GetClipboardSequenceNumber() != seqBefore)
            {
                changed = true;
                break;
            }
        }

        if (!changed) return null;

        string? copied = null;
        await _dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                    copied = System.Windows.Clipboard.GetText();
            }
            catch
            {
                // Ignore transient clipboard lock.
            }
            finally
            {
                try
                {
                    if (previousText != null)
                        System.Windows.Clipboard.SetText(previousText);
                    else if (previousImage != null)
                        System.Windows.Clipboard.SetImage(previousImage);
                    else if (previousFiles != null && previousFiles.Count > 0)
                        System.Windows.Clipboard.SetFileDropList(previousFiles);
                }
                catch
                {
                    // Ignore transient clipboard restore failure.
                }
            }
        });

        return copied;
    }

    public void Dispose()
    {
        Stop();
    }
}
