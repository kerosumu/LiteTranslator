using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public sealed class GeminiAppBridge
{
    public sealed record GeminiAppInfo(bool Installed, string ExePath, bool IsRunning, string MainWindowShortcut, string MinichatShortcut);
    private sealed record SidebarChatLink(string Title, string Url, AutomationElement Element);

    private static readonly Regex ChatUrlRegex = new(@"^https://gemini\.google\.com/app/[A-Za-z0-9_-]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] SidebarToggleNames =
    {
        "サイドバーを開く", "メイン メニュー", "Open sidebar", "Main menu", "打开侧边栏", "展开侧边栏", "主菜单", "開啟側邊欄"
    };

    private static readonly string[] SearchButtonNames =
    {
        "チャットを検索", "Search for chats", "Search chats", "Search", "搜索对话", "搜尋對話"
    };

    public static string DefaultExePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Gemini", "Gemini.exe");

    public static string DefaultSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gemini", "settings.json");

    public static GeminiAppInfo Inspect()
    {
        var exePath = DefaultExePath;
        bool installed = File.Exists(exePath);
        bool running = Process.GetProcessesByName("Gemini").Length > 0;
        var (mainShortcut, minichatShortcut) = ReadShortcuts();
        return new GeminiAppInfo(installed, exePath, running, mainShortcut, minichatShortcut);
    }

    public static (string MainShortcut, string MinichatShortcut) ReadShortcuts()
    {
        string main = "Alt+Shift+G";
        string mini = "Alt+G";
        try
        {
            if (File.Exists(DefaultSettingsPath))
            {
                var json = File.ReadAllText(DefaultSettingsPath);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("shortcut", out var mainProp) && mainProp.ValueKind == JsonValueKind.String)
                {
                    var val = mainProp.GetString();
                    if (!string.IsNullOrWhiteSpace(val)) main = val.Trim();
                }
                if (doc.RootElement.TryGetProperty("minichatShortcut", out var miniProp) && miniProp.ValueKind == JsonValueKind.String)
                {
                    var val = miniProp.GetString();
                    if (!string.IsNullOrWhiteSpace(val)) mini = val.Trim();
                }
            }
        }
        catch
        {
            // Fall back to default shortcuts.
        }
        return (main, mini);
    }

    public static string ReadMinichatShortcut() => ReadShortcuts().MinichatShortcut;

    public static bool IsTitleMatchForQuery(string? title, string? query)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(query))
            return false;

        var q = query.Trim();
        var t = title.Trim();
        if (q.Length < 2) return false;

        bool isAsciiOnly = q.All(ch => ch < 128);
        if (isAsciiOnly && TextNormalizer.CountWords(q) <= 4)
        {
            var pattern = @"(?<![A-Za-z0-9])" + Regex.Escape(q) + @"(?![A-Za-z0-9])";
            return Regex.IsMatch(t, pattern, RegexOptions.IgnoreCase);
        }

        return t.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Read-only UIA snapshot of Gemini desktop sidebar chat links.</summary>
    public static List<(string Title, string Url)> ReadSidebarChatsSnapshot()
    {
        var result = new List<(string Title, string Url)>();
        try
        {
            var hwnd = FindGeminiMainWindowHandle();
            if (hwnd == IntPtr.Zero) return result;
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return result;

            foreach (var link in ScanChatLinks(root))
            {
                result.Add((link.Title, link.Url));
            }
        }
        catch
        {
            // Read-only best-effort scan.
        }
        return result;
    }

    public static async Task<string> SendToGeminiAppAsync(
        string text,
        AppSettings settings,
        Dispatcher dispatcher,
        SelectionMonitor? monitor,
        bool forceNewQuery = false)
    {
        var info = Inspect();
        if (!info.Installed && !info.IsRunning)
        {
            return "未检测到本机 Gemini 桌面端。";
        }

        var history = GeminiHistoryStore.Load();
        var existingEntry = history.Find(text);

        bool wasSuspended = monitor?.IsSuspended ?? false;
        if (monitor != null) monitor.IsSuspended = true;

        try
        {
            // Ensure Gemini is running first.
            if (!info.IsRunning && info.Installed)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = info.ExePath,
                    WorkingDirectory = Path.GetDirectoryName(info.ExePath) ?? string.Empty,
                    UseShellExecute = true
                });
                await Task.Delay(1800).ConfigureAwait(false);
            }

            // 1. Check existing Gemini chat & navigate directly without creating a new chat.
            if (!forceNewQuery)
            {
                var matched = await TryOpenExistingChatAsync(text, existingEntry, info, dispatcher).ConfigureAwait(false);
                if (matched != null)
                {
                    history.Upsert(text, matched.Url, matched.Title);
                    history.Save();
                    return $"已直达原对话：{matched.Title}";
                }
            }

            // 2. Capture current sidebar URLs before sending so we can record the newly created chat link.
            var beforeUrls = new HashSet<string>(
                ReadSidebarChatsSnapshot().Select(x => x.Url),
                StringComparer.OrdinalIgnoreCase);

            var prompt = GeminiTranslator.BuildPrompt(text, settings);
            await dispatcher.InvokeAsync(() =>
            {
                System.Windows.Clipboard.SetText(prompt);
            });

            NativeMethods.SendShortcut(info.MinichatShortcut);

            bool focusedGemini = false;
            var deadline = DateTime.UtcNow.AddMilliseconds(2500);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(80).ConfigureAwait(false);
                if (IsGeminiForeground())
                {
                    focusedGemini = true;
                    break;
                }
            }

            if (!focusedGemini)
            {
                return $"已复制提示词，请按 {info.MinichatShortcut} 粘贴到 Gemini";
            }

            await Task.Delay(150).ConfigureAwait(false);
            NativeMethods.SendCtrlV();

            history.Upsert(text, notebookSyncRequested: settings.GeminiSyncIeltsNotebook);
            history.Save();

            if (settings.GeminiAppAutoSubmit)
            {
                await Task.Delay(120).ConfigureAwait(false);
                NativeMethods.SendEnter();

                _ = Task.Run(() => CaptureNewChatLinkInBackgroundAsync(text, beforeUrls));

                return forceNewQuery
                    ? "已强制重查并发送到 Gemini"
                    : (settings.GeminiSyncIeltsNotebook ? "已发送到 Gemini（含雅思同步指令）" : "已发送到 Gemini 并记录历史");
            }

            return "已粘贴到 Gemini，请按 Enter 发送";
        }
        catch (Exception ex)
        {
            return $"发送到 Gemini App 失败：{ex.Message}";
        }
        finally
        {
            await Task.Delay(150).ConfigureAwait(false);
            if (monitor != null) monitor.IsSuspended = wasSuspended;
        }
    }

    private static async Task<SidebarChatLink?> TryOpenExistingChatAsync(
        string text,
        GeminiHistoryEntry? existingEntry,
        GeminiAppInfo info,
        Dispatcher dispatcher)
    {
        try
        {
            var hwnd = await EnsureGeminiMainWindowSurfacedAsync(info).ConfigureAwait(false);
            if (hwnd == IntPtr.Zero) return null;

            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;

            // Scan current sidebar links; if none found, try expanding collapsed sidebar once.
            var links = ScanChatLinks(root);
            if (links.Count == 0 && TryInvokeButtonByNames(root, SidebarToggleNames))
            {
                await Task.Delay(350).ConfigureAwait(false);
                links = ScanChatLinks(root);
            }

            var match = FindBestMatch(links, text, existingEntry?.ChatUrl);
            if (match != null)
            {
                if (InvokeChatLink(match))
                    return match;
            }

            // If we know the word was previously queried but isn't in the visible recent list, try Gemini's sidebar search.
            if (existingEntry != null)
            {
                var searchMatch = await TrySearchAndOpenInGeminiAsync(root, text, existingEntry.ChatUrl, dispatcher).ConfigureAwait(false);
                if (searchMatch != null)
                    return searchMatch;
            }
        }
        catch
        {
            // Fall through cleanly to normal send flow.
        }
        return null;
    }

    private static async Task<SidebarChatLink?> TrySearchAndOpenInGeminiAsync(
        AutomationElement root,
        string text,
        string? storedUrl,
        Dispatcher dispatcher)
    {
        try
        {
            if (!TryInvokeButtonByNames(root, SearchButtonNames))
                return null;

            await Task.Delay(300).ConfigureAwait(false);
            if (!IsGeminiForeground()) return null;

            bool setViaUia = false;
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused != null &&
                    focused.Current.ControlType == ControlType.Edit &&
                    focused.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) &&
                    vpObj is ValuePattern vp &&
                    !vp.Current.IsReadOnly)
                {
                    vp.SetValue(text);
                    setViaUia = true;
                }
            }
            catch { }

            if (!setViaUia)
            {
                await dispatcher.InvokeAsync(() => System.Windows.Clipboard.SetText(text));
                await Task.Delay(60).ConfigureAwait(false);
                NativeMethods.SendCtrlV();
            }

            await Task.Delay(800).ConfigureAwait(false);

            var results = ScanChatLinks(root);
            var match = FindBestMatch(results, text, storedUrl);
            if (match != null && InvokeChatLink(match))
                return match;
        }
        catch
        {
            // Ignore search UIA errors and fall back.
        }
        return null;
    }

    private static async Task<IntPtr> EnsureGeminiMainWindowSurfacedAsync(GeminiAppInfo info)
    {
        var hwnd = FindGeminiMainWindowHandle();
        if (hwnd == IntPtr.Zero)
        {
            NativeMethods.SendShortcut(info.MainWindowShortcut);
            var deadline = DateTime.UtcNow.AddMilliseconds(1500);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
                hwnd = FindGeminiMainWindowHandle();
                if (hwnd != IntPtr.Zero) break;
            }
        }

        if (hwnd == IntPtr.Zero) return IntPtr.Zero;

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }
        else
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        }

        NativeMethods.SetForegroundWindow(hwnd);
        await Task.Delay(120).ConfigureAwait(false);

        if (!IsGeminiForeground())
        {
            NativeMethods.SendShortcut(info.MainWindowShortcut);
            await Task.Delay(250).ConfigureAwait(false);
            hwnd = FindGeminiMainWindowHandle();
        }
        return hwnd;
    }

    private static IntPtr FindGeminiMainWindowHandle()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("Gemini"))
            {
                try
                {
                    if (proc.MainWindowHandle != IntPtr.Zero)
                        return proc.MainWindowHandle;
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { }
        return IntPtr.Zero;
    }

    private static List<SidebarChatLink> ScanChatLinks(AutomationElement root)
    {
        var list = new List<SidebarChatLink>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink);
            var links = root.FindAll(TreeScope.Descendants, cond);
            if (links == null) return list;

            for (int i = 0; i < links.Count; i++)
            {
                try
                {
                    var el = links[i];
                    if (!el.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) || vpObj is not ValuePattern vp)
                        continue;

                    var url = vp.Current.Value?.Trim() ?? string.Empty;
                    if (!ChatUrlRegex.IsMatch(url))
                        continue;

                    if (!seen.Add(url))
                        continue;

                    var title = el.Current.Name?.Trim() ?? string.Empty;
                    list.Add(new SidebarChatLink(title, url, el));
                }
                catch { }
            }
        }
        catch { }

        return list;
    }

    private static SidebarChatLink? FindBestMatch(List<SidebarChatLink> links, string query, string? storedUrl)
    {
        if (!string.IsNullOrWhiteSpace(storedUrl))
        {
            var byUrl = links.FirstOrDefault(l => string.Equals(l.Url, storedUrl.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byUrl != null) return byUrl;
        }

        // First match in sidebar order is the most recent matching chat.
        return links.FirstOrDefault(l => IsTitleMatchForQuery(l.Title, query));
    }

    private static bool InvokeChatLink(SidebarChatLink link)
    {
        try
        {
            if (link.Element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var spObj) && spObj is ScrollItemPattern sp)
            {
                try { sp.ScrollIntoView(); } catch { }
            }
            if (link.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var ipObj) && ipObj is InvokePattern ip)
            {
                ip.Invoke();
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool TryInvokeButtonByNames(AutomationElement root, string[] names)
    {
        try
        {
            var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var buttons = root.FindAll(TreeScope.Descendants, cond);
            if (buttons == null) return false;

            for (int i = 0; i < buttons.Count; i++)
            {
                try
                {
                    var btn = buttons[i];
                    var name = btn.Current.Name?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(name)) continue;

                    if (names.Any(n => name.Equals(n, StringComparison.OrdinalIgnoreCase) ||
                                       name.Contains(n, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (btn.TryGetCurrentPattern(InvokePattern.Pattern, out var ipObj) && ipObj is InvokePattern ip)
                        {
                            ip.Invoke();
                            return true;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        return false;
    }

    private static async Task CaptureNewChatLinkInBackgroundAsync(string text, HashSet<string> beforeUrls)
    {
        foreach (var delayMs in new[] { 3500, 4000, 4500 })
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            try
            {
                var snapshot = ReadSidebarChatsSnapshot();
                if (snapshot.Count == 0) continue;

                // Prefer a brand-new URL that also matches the query; otherwise any new URL at the top.
                var newMatching = snapshot.FirstOrDefault(s => !beforeUrls.Contains(s.Url) && IsTitleMatchForQuery(s.Title, text));
                var match = !string.IsNullOrEmpty(newMatching.Url)
                    ? newMatching
                    : snapshot.FirstOrDefault(s => !beforeUrls.Contains(s.Url));

                if (string.IsNullOrEmpty(match.Url))
                {
                    match = snapshot.FirstOrDefault(s => IsTitleMatchForQuery(s.Title, text));
                }

                if (!string.IsNullOrEmpty(match.Url))
                {
                    var store = GeminiHistoryStore.Load();
                    if (store.UpdateChatInfo(text, match.Url, match.Title))
                    {
                        store.Save();
                        return;
                    }
                }
            }
            catch { }
        }
    }

    private static bool IsGeminiForeground()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        NativeMethods.GetWindowThreadProcessId(fg, out var pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.StartsWith("Gemini", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
