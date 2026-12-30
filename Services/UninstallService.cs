using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace LiteTranslator.Services;

public sealed record UninstallOptions(bool KeepSettings, bool KeepGeminiHistory, bool RemoveAppFiles);

public sealed record UninstallSummary(List<string> Removed, List<string> Preserved, bool ScheduledSelfDelete);

public static class UninstallService
{
    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteTranslator");

    public static string AudioCacheDirectory =>
        Path.Combine(Path.GetTempPath(), "LiteTranslator_Audio");

    public static string SettingsFilePath => Path.Combine(AppDataDirectory, "settings.json");

    public static string GeminiHistoryFilePath => Path.Combine(AppDataDirectory, "gemini_history.json");

    public static (List<string> Removed, List<string> Preserved) CleanUserData(
        string appDataDir,
        bool keepSettings,
        bool keepGeminiHistory,
        string? audioCacheDir = null)
    {
        var removed = new List<string>();
        var preserved = new List<string>();

        if (!string.IsNullOrWhiteSpace(audioCacheDir) && Directory.Exists(audioCacheDir))
        {
            try
            {
                Directory.Delete(audioCacheDir, recursive: true);
                removed.Add("音频朗读缓存");
            }
            catch { }
        }

        if (!Directory.Exists(appDataDir))
            return (removed, preserved);

        var settingsFile = Path.Combine(appDataDir, "settings.json");
        var settingsTmp = settingsFile + ".tmp";
        var skinsDir = Path.Combine(appDataDir, "skins");
        var iconsDir = Path.Combine(appDataDir, "icons");
        if (keepSettings)
        {
            if (File.Exists(settingsFile)) preserved.Add("settings.json（设置与 API 密钥）");
            if (Directory.Exists(skinsDir) && Directory.EnumerateFileSystemEntries(skinsDir).Any())
                preserved.Add("skins\\（已导入的自定义皮肤）");
            if (Directory.Exists(iconsDir) && Directory.EnumerateFileSystemEntries(iconsDir).Any())
                preserved.Add("icons\\（应用图标缓存）");
        }
        else
        {
            bool deletedAny = false;
            deletedAny |= TryDeleteFile(settingsFile);
            deletedAny |= TryDeleteFile(settingsTmp);
            if (deletedAny) removed.Add("settings.json（设置与 API 密钥）");
            if (TryDeleteDirectory(skinsDir, recursive: true))
                removed.Add("skins\\（自定义皮肤目录）");
            if (TryDeleteDirectory(iconsDir, recursive: true))
                removed.Add("icons\\（应用图标缓存）");
        }

        var historyFile = Path.Combine(appDataDir, "gemini_history.json");
        var historyTmp = historyFile + ".tmp";
        if (keepGeminiHistory)
        {
            if (File.Exists(historyFile)) preserved.Add("gemini_history.json（Gemini 查词历史）");
        }
        else
        {
            bool deletedHist = false;
            deletedHist |= TryDeleteFile(historyFile);
            deletedHist |= TryDeleteFile(historyTmp);
            if (deletedHist) removed.Add("gemini_history.json（Gemini 查词历史）");
        }

        try
        {
            if (Directory.Exists(appDataDir) && !Directory.EnumerateFileSystemEntries(appDataDir).Any())
            {
                Directory.Delete(appDataDir, recursive: false);
                removed.Add("空的 AppData\\LiteTranslator 目录");
            }
        }
        catch { }

        return (removed, preserved);
    }

    public static int StopOtherLiteTranslatorInstances()
    {
        int currentId = Environment.ProcessId;
        int stopped = 0;
        try
        {
            foreach (var proc in Process.GetProcessesByName("LiteTranslator"))
            {
                try
                {
                    if (proc.Id == currentId) continue;
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                    stopped++;
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { }
        return stopped;
    }

    public static bool RemoveDesktopShortcut()
    {
        try
        {
            var lnk = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "LiteTranslator.lnk");
            return TryDeleteFile(lnk);
        }
        catch
        {
            return false;
        }
    }

    public static List<string> RemoveKnownCompanionFiles(string appDir)
    {
        var removed = new List<string>();
        if (string.IsNullOrWhiteSpace(appDir) || !Directory.Exists(appDir))
            return removed;

        string[] companionFiles =
        {
            "使用说明.pdf",
            "卸载LiteTranslator.bat",
            "self_test_report.txt"
        };
        foreach (var name in companionFiles)
        {
            var full = Path.Combine(appDir, name);
            if (TryDeleteFile(full))
                removed.Add(name);
        }

        foreach (var scanDir in new[] { appDir, PeIconPatcher.GetShadowTempDirectory(appDir) })
        {
            if (!Directory.Exists(scanDir)) continue;
            foreach (var pattern in new[] { ".LiteTranslator_old_*.tmp", ".LiteTranslator_patch_*.tmp" })
            {
                try
                {
                    foreach (var tmpFile in Directory.EnumerateFiles(scanDir, pattern))
                        TryDeleteFile(tmpFile);
                }
                catch { }
            }
        }
        TryDeleteIfEmpty(PeIconPatcher.GetShadowTempDirectory(appDir));

        var skinsDir = Path.Combine(appDir, "Assets", "Skins");
        if (Directory.Exists(skinsDir))
        {
            int skinDeleted = 0;
            foreach (var preset in SkinService.DefaultPresets)
            {
                if (TryDeleteFile(Path.Combine(skinsDir, preset.FileName)))
                    skinDeleted++;
            }
            if (skinDeleted > 0)
                removed.Add($"Assets\\Skins\\（{skinDeleted} 张内置皮肤）");

            TryDeleteIfEmpty(skinsDir);
        }
        TryDeleteIfEmpty(Path.Combine(appDir, "Assets"));
        return removed;
    }

    public static bool ScheduleSelfDelete(string exePath, string appDir)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var cleanExe = exePath.Replace("\"", string.Empty);
            var cleanDir = (appDir ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace("\"", string.Empty);
            // rd /q (WITHOUT /s) only removes appDir if completely empty so unrelated user files are always safe.
            var args = string.IsNullOrEmpty(cleanDir)
                ? $"/C timeout /t 2 /nobreak >nul & del /f /q \"{cleanExe}\""
                : $"/C timeout /t 2 /nobreak >nul & del /f /q \"{cleanExe}\" & rd /q \"{cleanDir}\"";

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static UninstallSummary ExecuteUninstall(UninstallOptions options)
    {
        var removed = new List<string>();
        var preserved = new List<string>();

        int killed = StopOtherLiteTranslatorInstances();
        if (killed > 0)
            removed.Add($"已结束正在运行的 LiteTranslator 进程（{killed} 个）");

        if (StartupManager.IsAutoStartEnabled())
        {
            if (StartupManager.SetAutoStart(false))
                removed.Add("开机自动启动注册表项");
        }

        if (RemoveDesktopShortcut())
            removed.Add("桌面快捷方式 LiteTranslator.lnk");

        var (dataRemoved, dataPreserved) = CleanUserData(
            AppDataDirectory,
            options.KeepSettings,
            options.KeepGeminiHistory,
            AudioCacheDirectory);
        removed.AddRange(dataRemoved);
        preserved.AddRange(dataPreserved);

        bool scheduledSelfDelete = false;
        if (options.RemoveAppFiles)
        {
            var exePath = StartupManager.GetExecutablePath();
            var appDir = !string.IsNullOrWhiteSpace(exePath)
                ? (Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory)
                : AppContext.BaseDirectory;

            removed.AddRange(RemoveKnownCompanionFiles(appDir));
            scheduledSelfDelete = ScheduleSelfDelete(exePath, appDir);
            if (scheduledSelfDelete)
                removed.Add("主程序 LiteTranslator.exe（退出后自动删除）");
        }

        return new UninstallSummary(removed, preserved, scheduledSelfDelete);
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteDirectory(string path, bool recursive)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            Directory.Delete(path, recursive);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteIfEmpty(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path, recursive: false);
        }
        catch { }
    }
}
