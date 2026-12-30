using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace LiteTranslator.Services;

internal static class NativeMethods
{
    public const int WH_MOUSE_LL = 14;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_SETICON = 0x0080;
    public const int ICON_SMALL = 0;
    public const int ICON_BIG = 1;
    public const int GCLP_HICON = -14;
    public const int GCLP_HICONSM = -34;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    private const int SHCNE_ATTRIBUTES = 0x00000800;
    private const int SHCNE_UPDATEDIR = 0x00001000;
    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSH = 0x1000;

    public const uint GA_ROOT = 2;
    public const int SW_SHOW = 5;
    public const int SW_RESTORE = 9;

    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12; // Alt
    public const int VK_ESCAPE = 0x1B;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;
    public const int VK_LSHIFT = 0xA0;
    public const int VK_RSHIFT = 0xA1;
    public const int VK_LCONTROL = 0xA2;
    public const int VK_RCONTROL = 0xA3;
    public const int VK_LMENU = 0xA4;
    public const int VK_RMENU = 0xA5;
    public const int VK_RETURN = 0x0D;
    public const int VK_C = 0x43;
    public const int VK_V = 0x56;
    public const int VK_Q = 0x51;
    public const int VK_F1 = 0x70;
    public const uint MAPVK_VK_TO_VSC = 0;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    public static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW", SetLastError = true)]
    private static extern IntPtr SetClassLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetClassLongW", SetLastError = true)]
    private static extern uint SetClassLong32(IntPtr hWnd, int nIndex, uint dwNewLong);

    public static IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        if (hWnd == IntPtr.Zero) return IntPtr.Zero;
        return IntPtr.Size == 8
            ? SetClassLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(unchecked((int)SetClassLong32(hWnd, nIndex, unchecked((uint)dwNewLong.ToInt64()))));
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, string? dwItem1, string? dwItem2);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hwnd,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore propertyStore);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static readonly Guid AppUserModelGuid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private static Guid IPropertyStoreGuid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid fmtid, uint pid) { this.fmtid = fmtid; this.pid = pid; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarListClass { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("56FDF342-FD6D-11d0-958A-006097C9A090")]
    private interface ITaskbarList
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);
    }

    private static int SetPropString(IPropertyStore store, uint pid, string value)
    {
        var key = new PROPERTYKEY(AppUserModelGuid, pid);
        var pv = new PROPVARIANT { vt = 31 /* VT_LPWSTR */, ptr = Marshal.StringToCoTaskMemUni(value) };
        try
        {
            return store.SetValue(ref key, ref pv);
        }
        finally
        {
            _ = PropVariantClear(ref pv);
        }
    }

    public static bool SetWindowTaskbarIdentity(
        IntPtr hwnd,
        string appUserModelId,
        string iconResourcePath,
        string relaunchCommand,
        string displayName)
    {
        if (hwnd == IntPtr.Zero) return false;
        IPropertyStore? store = null;
        try
        {
            Guid iid = IPropertyStoreGuid;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store == null)
                return false;

            int hr = 0;
            hr |= SetPropString(store, 5, appUserModelId);        // PKEY_AppUserModel_ID
            hr |= SetPropString(store, 2, relaunchCommand);       // PKEY_AppUserModel_RelaunchCommand
            hr |= SetPropString(store, 3, iconResourcePath);      // PKEY_AppUserModel_RelaunchIconResource
            hr |= SetPropString(store, 4, displayName);           // PKEY_AppUserModel_RelaunchDisplayNameResource
            hr |= store.Commit();
            return hr == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    public static string? GetWindowTaskbarProperty(IntPtr hwnd, uint pid)
    {
        if (hwnd == IntPtr.Zero) return null;
        IPropertyStore? store = null;
        try
        {
            Guid iid = IPropertyStoreGuid;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store == null)
                return null;
            var key = new PROPERTYKEY(AppUserModelGuid, pid);
            if (store.GetValue(ref key, out var pv) != 0)
                return null;
            try
            {
                return pv.vt == 31 && pv.ptr != IntPtr.Zero
                    ? Marshal.PtrToStringUni(pv.ptr)
                    : null;
            }
            finally
            {
                _ = PropVariantClear(ref pv);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    public static void RefreshTaskbarButton(IntPtr hwnd, bool isActive)
    {
        if (hwnd == IntPtr.Zero) return;
        object? comObj = null;
        try
        {
            comObj = new TaskbarListClass();
            var tb = (ITaskbarList)comObj;
            if (tb.HrInit() != 0) return;
            _ = tb.DeleteTab(hwnd);
            _ = tb.AddTab(hwnd);
            if (isActive)
                _ = tb.ActivateTab(hwnd);
        }
        catch { }
        finally
        {
            if (comObj != null)
            {
                try { Marshal.ReleaseComObject(comObj); } catch { }
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall,
        uint nIcons);

    public static void NotifyShellExecutableIconUpdated(string exePath, string? dirPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH, exePath, null);
                SHChangeNotify(SHCNE_ATTRIBUTES, SHCNF_PATHW | SHCNF_FLUSH, exePath, null);
            }
            if (!string.IsNullOrWhiteSpace(dirPath))
            {
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, dirPath, null);
            }
        }
        catch { }
    }

    public static void NotifyShellIconUpdated(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH, path, null);
        }
        catch { }
    }

    public static void ApplyImmersiveDarkTitleBar(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero) return;
        int val = dark ? 1 : 0;
        // Windows 10 20H1+ / Windows 11 uses attribute 20; older Win10 uses 19.
        if (DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, 19, ref val, sizeof(int));
        }
    }

    public static string GetWindowClassName(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return string.Empty;
        var sb = new StringBuilder(256);
        var len = GetClassName(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public static bool IsModifierHeld()
    {
        return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0
            || (GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0
            || (GetAsyncKeyState(VK_RCONTROL) & 0x8000) != 0
            || (GetAsyncKeyState(VK_MENU) & 0x8000) != 0
            || (GetAsyncKeyState(VK_LMENU) & 0x8000) != 0
            || (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0
            || (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0
            || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
    }

    public static bool IsAnyModifierHeld()
    {
        return IsModifierHeld()
            || (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0
            || (GetAsyncKeyState(VK_LSHIFT) & 0x8000) != 0
            || (GetAsyncKeyState(VK_RSHIFT) & 0x8000) != 0;
    }

    public static void ReleaseHeldModifiers()
    {
        ushort[] mods =
        {
            VK_LMENU, VK_RMENU, VK_MENU,
            VK_LSHIFT, VK_RSHIFT, VK_SHIFT,
            VK_LCONTROL, VK_RCONTROL, VK_CONTROL,
            VK_LWIN, VK_RWIN
        };

        var releases = new List<INPUT>(mods.Length);
        foreach (var vk in mods)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                releases.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = vk,
                            wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                            dwFlags = KEYEVENTF_KEYUP
                        }
                    }
                });
            }
        }

        if (releases.Count > 0)
        {
            _ = SendInput((uint)releases.Count, releases.ToArray(), Marshal.SizeOf<INPUT>());
        }
    }

    public static void SendCtrlC() => SendKeyChord(new ushort[] { VK_LCONTROL, VK_C });

    public static void SendCtrlV() => SendKeyChord(new ushort[] { VK_CONTROL, VK_V });

    public static void SendEnter() => SendKeyChord(new ushort[] { VK_RETURN });

    public static bool TryParseShortcut(string? shortcut, out ushort[] keys)
    {
        keys = Array.Empty<ushort>();
        if (string.IsNullOrWhiteSpace(shortcut)) return false;

        var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        var list = new List<ushort>(parts.Length);
        foreach (var raw in parts)
        {
            var token = raw.ToUpperInvariant();
            ushort vk = token switch
            {
                "CTRL" or "CONTROL" => VK_CONTROL,
                "ALT" or "MENU" => VK_MENU,
                "SHIFT" => VK_SHIFT,
                "WIN" or "SUPER" or "META" => VK_LWIN,
                "SPACE" => 0x20,
                "ENTER" or "RETURN" => VK_RETURN,
                _ => ParseSingleKeyToken(token)
            };
            if (vk == 0) return false;
            list.Add(vk);
        }
        keys = list.ToArray();
        return keys.Length > 0;
    }

    private static ushort ParseSingleKeyToken(string token)
    {
        if (token.Length == 1)
        {
            char ch = token[0];
            if (ch is >= 'A' and <= 'Z') return ch;
            if (ch is >= '0' and <= '9') return ch;
        }
        if (token.StartsWith("F", StringComparison.Ordinal) &&
            int.TryParse(token.Substring(1), out var fn) &&
            fn is >= 1 and <= 24)
        {
            return (ushort)(0x70 + (fn - 1));
        }
        return 0;
    }

    public static bool SendShortcut(string shortcut)
    {
        if (!TryParseShortcut(shortcut, out var keys))
            return false;
        SendKeyChord(keys);
        return true;
    }

    private static void SendKeyChord(ushort[] keys)
    {
        if (keys.Length == 0) return;
        var inputs = new INPUT[keys.Length * 2];
        int idx = 0;
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[idx++] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = keys[i],
                        wScan = (ushort)MapVirtualKey(keys[i], MAPVK_VK_TO_VSC),
                        dwFlags = 0
                    }
                }
            };
        }
        for (int i = keys.Length - 1; i >= 0; i--)
        {
            inputs[idx++] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = keys[i],
                        wScan = (ushort)MapVirtualKey(keys[i], MAPVK_VK_TO_VSC),
                        dwFlags = KEYEVENTF_KEYUP
                    }
                }
            };
        }
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }
}
