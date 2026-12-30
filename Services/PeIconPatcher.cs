using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace LiteTranslator.Services;

public static class PeIconPatcher
{
    public static readonly int[] FixedSlotSizes =
    {
        AppIconService.FixedSlot256Size,
        AppIconService.FixedSlot48Size,
        AppIconService.FixedSlot32Size,
        AppIconService.FixedSlot16Size
    };

    private static readonly object PatchLock = new();
    private static readonly List<string> PendingOldExePaths = new();

    public static bool TryFindIconResourceSlots(Stream stream, out Dictionary<int, long> sizeToFileOffset)
    {
        sizeToFileOffset = new Dictionary<int, long>();
        if (!stream.CanRead || !stream.CanSeek || stream.Length < 128)
            return false;

        try
        {
            using var br = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

            stream.Position = 0;
            if (br.ReadUInt16() != 0x5A4D) // "MZ"
                return false;

            stream.Position = 0x3C;
            uint eLfanew = br.ReadUInt32();
            if (eLfanew + 24 >= stream.Length)
                return false;

            stream.Position = eLfanew;
            if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
                return false;

            _ = br.ReadUInt16(); // Machine
            ushort numSections = br.ReadUInt16();
            _ = br.ReadUInt32(); // TimeDateStamp
            _ = br.ReadUInt32(); // PointerToSymbolTable
            _ = br.ReadUInt32(); // NumberOfSymbols
            ushort sizeOfOptHeader = br.ReadUInt16();
            _ = br.ReadUInt16(); // Characteristics

            long secTableOff = eLfanew + 24 + sizeOfOptHeader;
            if (secTableOff + numSections * 40L > stream.Length)
                return false;

            uint rsrcVa = 0, rsrcRawPtr = 0, rsrcRawSize = 0;
            bool foundRsrc = false;
            for (int i = 0; i < numSections; i++)
            {
                stream.Position = secTableOff + i * 40L;
                var nameBytes = br.ReadBytes(8);
                var name = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
                _ = br.ReadUInt32(); // VirtualSize
                uint vAddr = br.ReadUInt32();
                uint rawSize = br.ReadUInt32();
                uint rawPtr = br.ReadUInt32();

                if (string.Equals(name, ".rsrc", StringComparison.OrdinalIgnoreCase))
                {
                    rsrcVa = vAddr;
                    rsrcRawPtr = rawPtr;
                    rsrcRawSize = rawSize;
                    foundRsrc = true;
                    break;
                }
            }

            if (!foundRsrc || rsrcRawSize < 16 || rsrcRawPtr + (long)rsrcRawSize > stream.Length)
                return false;

            var allowed = new HashSet<int>(FixedSlotSizes);
            CollectRtIconDataEntries(br, rsrcRawPtr, rsrcVa, rsrcRawSize, 0, depth: 0, currentTypeIsRtIcon: false, allowed, sizeToFileOffset);
            return sizeToFileOffset.Count == FixedSlotSizes.Length;
        }
        catch
        {
            sizeToFileOffset.Clear();
            return false;
        }
    }

    private static void CollectRtIconDataEntries(
        BinaryReader br,
        uint rsrcRawPtr,
        uint rsrcVa,
        uint rsrcRawSize,
        uint dirRelOffset,
        int depth,
        bool currentTypeIsRtIcon,
        HashSet<int> allowedSizes,
        Dictionary<int, long> results)
    {
        if (depth > 3 || dirRelOffset + 16 > rsrcRawSize)
            return;

        var stream = br.BaseStream;
        stream.Position = rsrcRawPtr + dirRelOffset;
        _ = br.ReadUInt32(); // Characteristics
        _ = br.ReadUInt32(); // TimeDateStamp
        _ = br.ReadUInt16(); // MajorVersion
        _ = br.ReadUInt16(); // MinorVersion
        ushort numNamed = br.ReadUInt16();
        ushort numId = br.ReadUInt16();

        int totalEntries = numNamed + numId;
        long entriesStart = rsrcRawPtr + dirRelOffset + 16L;
        if (entriesStart + totalEntries * 8L > rsrcRawPtr + (long)rsrcRawSize)
            return;

        for (int i = 0; i < totalEntries; i++)
        {
            stream.Position = entriesStart + i * 8L;
            uint nameOrId = br.ReadUInt32();
            uint dataOrSubdir = br.ReadUInt32();

            bool isNamed = (nameOrId & 0x80000000u) != 0;
            uint id = nameOrId & 0x7FFFFFFFu;
            bool isSubdir = (dataOrSubdir & 0x80000000u) != 0;
            uint relOff = dataOrSubdir & 0x7FFFFFFFu;

            bool isRtIcon = depth == 0 ? (!isNamed && id == 3u) : currentTypeIsRtIcon;
            if (!isRtIcon) continue;

            if (isSubdir)
            {
                CollectRtIconDataEntries(br, rsrcRawPtr, rsrcVa, rsrcRawSize, relOff, depth + 1, isRtIcon, allowedSizes, results);
            }
            else if (relOff + 16 <= rsrcRawSize)
            {
                stream.Position = rsrcRawPtr + relOff;
                uint dataRva = br.ReadUInt32();
                uint dataSize = br.ReadUInt32();
                _ = br.ReadUInt32(); // CodePage
                _ = br.ReadUInt32(); // Reserved

                if (dataSize > 0 && dataSize <= int.MaxValue && allowedSizes.Contains((int)dataSize))
                {
                    if (dataRva >= rsrcVa)
                    {
                        long fileOffset = rsrcRawPtr + (long)(dataRva - rsrcVa);
                        if (fileOffset >= rsrcRawPtr && fileOffset + dataSize <= rsrcRawPtr + (long)rsrcRawSize &&
                            fileOffset + dataSize <= stream.Length)
                        {
                            results[(int)dataSize] = fileOffset;
                        }
                    }
                }
            }
        }
    }

    public static bool IsExeIconUpToDate(string exePath, IReadOnlyDictionary<int, byte[]> targetSlots)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) || targetSlots.Count != FixedSlotSizes.Length)
            return false;

        try
        {
            using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!TryFindIconResourceSlots(fs, out var offsets))
                return false;

            foreach (var (slotSize, expectedBytes) in targetSlots)
            {
                if (!offsets.TryGetValue(slotSize, out long fileOff) || expectedBytes.Length != slotSize)
                    return false;

                fs.Position = fileOff;
                var buf = new byte[slotSize];
                int readTotal = 0;
                while (readTotal < slotSize)
                {
                    int n = fs.Read(buf, readTotal, slotSize - readTotal);
                    if (n <= 0) return false;
                    readTotal += n;
                }

                if (!buf.AsSpan().SequenceEqual(expectedBytes))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool PatchExeFileInPlace(string targetExePath, IReadOnlyDictionary<int, byte[]> targetSlots)
    {
        if (string.IsNullOrWhiteSpace(targetExePath) || !File.Exists(targetExePath) || targetSlots.Count != FixedSlotSizes.Length)
            return false;

        try
        {
            using var fs = new FileStream(targetExePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (!TryFindIconResourceSlots(fs, out var offsets))
                return false;

            foreach (var (slotSize, bytes) in targetSlots)
            {
                if (!offsets.TryGetValue(slotSize, out long fileOff) || bytes.Length != slotSize)
                    return false;

                fs.Position = fileOff;
                fs.Write(bytes, 0, bytes.Length);
            }
            fs.Flush(flushToDisk: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string GetShadowTempDirectory(string appDir)
        => Path.Combine(appDir, "Assets", "Skins", "icon");

    public static bool SyncRunningExecutableIcon(string? mainColorId, string? badgeColorId, string? exePath = null)
    {
        lock (PatchLock)
        {
            try
            {
                var targetExe = string.IsNullOrWhiteSpace(exePath) ? StartupManager.GetExecutablePath() : exePath;
                if (string.IsNullOrWhiteSpace(targetExe) ||
                    !targetExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(targetExe))
                {
                    return false;
                }

                var dir = Path.GetDirectoryName(targetExe);
                if (string.IsNullOrWhiteSpace(dir)) return false;

                var targetSlots = AppIconService.BuildFixedSizeIconSlots(mainColorId, badgeColorId);
                if (IsExeIconUpToDate(targetExe, targetSlots))
                    return false;

                // 1st attempt: direct in-place patch (succeeds on 2nd/3rd/... icon change within same run -> ZERO new .tmp files!)
                if (PatchExeFileInPlace(targetExe, targetSlots))
                {
                    try { File.SetLastWriteTimeUtc(targetExe, DateTime.UtcNow); } catch { }
                    NativeMethods.NotifyShellExecutableIconUpdated(targetExe, dir);
                    return true;
                }

                // 2nd attempt (only on 1st change while running kernel holds image lock): shadow swap inside Assets\Skins\icon\
                var shadowDir = GetShadowTempDirectory(dir);
                Directory.CreateDirectory(shadowDir);

                int pid = Environment.ProcessId;
                long ticks = DateTime.UtcNow.Ticks;
                var tmpPath = Path.Combine(shadowDir, $".LiteTranslator_patch_{pid}_{ticks}.tmp");
                var oldHiddenPath = Path.Combine(shadowDir, $".LiteTranslator_old_{pid}_{ticks}.tmp");

                try
                {
                    // Stream-copy with 1 MB buffer so even 73 MB single-file EXE copies smoothly.
                    using (var src = new FileStream(targetExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024))
                    using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024))
                    {
                        src.CopyTo(dst, 1024 * 1024);
                        dst.Flush(flushToDisk: true);
                    }
                    try { File.SetAttributes(tmpPath, FileAttributes.Hidden); } catch { }

                    if (!PatchExeFileInPlace(tmpPath, targetSlots))
                    {
                        TryDeleteHiddenFile(tmpPath);
                        TryRemoveIfEmpty(shadowDir);
                        return false;
                    }

                    try { File.SetAttributes(tmpPath, FileAttributes.Normal); } catch { }
                    try { File.SetLastWriteTimeUtc(tmpPath, DateTime.UtcNow); } catch { }

                    // Atomic same-volume NTFS swap while current process keeps executing from renamed image.
                    File.Move(targetExe, oldHiddenPath);
                    try { File.SetAttributes(oldHiddenPath, FileAttributes.Hidden); } catch { }

                    try
                    {
                        File.Move(tmpPath, targetExe);
                    }
                    catch
                    {
                        try { File.SetAttributes(oldHiddenPath, FileAttributes.Normal); } catch { }
                        File.Move(oldHiddenPath, targetExe);
                        TryDeleteHiddenFile(tmpPath);
                        TryRemoveIfEmpty(shadowDir);
                        throw;
                    }

                    PendingOldExePaths.Add(oldHiddenPath);
                    NativeMethods.NotifyShellExecutableIconUpdated(targetExe, dir);
                    return true;
                }
                catch
                {
                    TryDeleteHiddenFile(tmpPath);
                    TryRemoveIfEmpty(shadowDir);
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    public static void CleanupStaleTempFiles(string? appDir = null)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(appDir)
                ? Path.GetDirectoryName(StartupManager.GetExecutablePath())
                : appDir;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

            var shadowDir = GetShadowTempDirectory(dir);
            foreach (var scanDir in new[] { dir, shadowDir })
            {
                if (!Directory.Exists(scanDir)) continue;
                foreach (var pattern in new[] { ".LiteTranslator_old_*.tmp", ".LiteTranslator_patch_*.tmp" })
                {
                    foreach (var file in Directory.EnumerateFiles(scanDir, pattern))
                    {
                        TryDeleteHiddenFile(file);
                    }
                }
            }
            TryRemoveIfEmpty(shadowDir);
        }
        catch { }
    }

    public static void ScheduleExitCleanup()
    {
        List<string> paths;
        lock (PatchLock)
        {
            if (PendingOldExePaths.Count == 0) return;
            paths = new List<string>(PendingOldExePaths);
            PendingOldExePaths.Clear();
        }

        try
        {
            var shadowDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder("/C timeout /t 2 /nobreak >nul");
            foreach (var p in paths)
            {
                var clean = p.Replace("\"", string.Empty);
                sb.Append($" & del /f /a /q \"{clean}\"");
                var pd = Path.GetDirectoryName(clean);
                if (!string.IsNullOrWhiteSpace(pd))
                    shadowDirs.Add(pd);
            }
            foreach (var sd in shadowDirs)
            {
                // rd /q (WITHOUT /s) only removes Assets\Skins\icon if completely empty.
                sb.Append($" & rd /q \"{sd}\"");
            }
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = sb.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
        catch { }
    }

    private static void TryRemoveIfEmpty(string dirPath)
    {
        try
        {
            if (!Directory.Exists(dirPath)) return;
            using var en = Directory.EnumerateFileSystemEntries(dirPath).GetEnumerator();
            if (!en.MoveNext())
                Directory.Delete(dirPath, recursive: false);
        }
        catch { }
    }

    private static void TryDeleteHiddenFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch { }
    }
}
