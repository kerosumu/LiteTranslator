using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace LiteTranslator.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "LiteTranslator";

    public static string GetExecutablePath()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            try
            {
                path = Process.GetCurrentProcess().MainModule?.FileName;
            }
            catch
            {
                path = string.Empty;
            }
        }
        return (path ?? string.Empty).Trim();
    }

    public static bool IsAutoStartEnabled(string? valueName = null)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(valueName ?? DefaultValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetAutoStart(bool enabled, string? valueName = null, string? customExePath = null)
    {
        try
        {
            var name = valueName ?? DefaultValueName;
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
                return false;

            if (enabled)
            {
                var exePath = (customExePath ?? GetExecutablePath()).Trim();
                if (string.IsNullOrEmpty(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return false;

                key.SetValue(name, $"\"{exePath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
