using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace LiteTranslator.Services;

public sealed class AudioPlayerService : IDisposable
{
    private const int MaxCachedFiles = 160;

    private readonly Dispatcher _dispatcher;
    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private readonly object _ctsLock = new();
    private CancellationTokenSource? _downloadCts;
    private MediaPlayer? _player;
    private int _playGeneration;
    private double _volume = 1.50;
    private bool _disposed;

    public double Volume => Volatile.Read(ref _volume);

    public void SetVolume(double volume)
    {
        double clamped = double.IsNaN(volume) ? 1.50 : Math.Clamp(volume, 0.00, 10.00);
        Volatile.Write(ref _volume, clamped);

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            void ApplyLive()
            {
                if (_player != null)
                {
                    try { _player.Volume = clamped >= 1.0 ? 1.0 : clamped; } catch { }
                }
            }

            if (_dispatcher.CheckAccess())
                ApplyLive();
            else
                _ = _dispatcher.BeginInvoke(ApplyLive);
        }
    }

    public AudioPlayerService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

        _cacheDir = Path.Combine(Path.GetTempPath(), "LiteTranslator_Audio");
    }

    public static bool IsValidAudioBytes(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 512)
            return false;

        // ID3 tag header ("ID3")
        if (bytes[0] == 0x49 && bytes[1] == 0x44 && bytes[2] == 0x33)
            return true;

        // MPEG audio frame sync (11 set bits)
        if (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0)
            return true;

        // RIFF/WAV header ("RIFF")
        if (bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46)
            return true;

        return false;
    }

    public static async Task<byte[]?> DownloadValidAudioAsync(HttpClient http, string url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        try
        {
            using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return IsValidAudioBytes(bytes) ? bytes : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public Task<(bool Started, string? Error)> PlayAsync(
        string? primaryUrl,
        string? fallbackUrl,
        Action<bool>? onPlayingStateChanged = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryUrl))
            candidates.Add(primaryUrl.Trim());
        if (!string.IsNullOrWhiteSpace(fallbackUrl) &&
            !string.Equals(fallbackUrl.Trim(), primaryUrl?.Trim(), StringComparison.OrdinalIgnoreCase))
            candidates.Add(fallbackUrl.Trim());

        if (candidates.Count == 0)
        {
            InvokeState(onPlayingStateChanged, false);
            return Task.FromResult<(bool, string?)>((false, "暂无可用发音"));
        }

        return PlaySegmentsAsync(new[] { candidates }, onPlayingStateChanged);
    }

    public async Task<(bool Started, string? Error)> PlaySegmentsAsync(
        IReadOnlyList<IReadOnlyList<string>> segmentCandidates,
        Action<bool>? onPlayingStateChanged = null)
    {
        if (_disposed || segmentCandidates == null || segmentCandidates.Count == 0)
            return (false, null);

        int gen = Interlocked.Increment(ref _playGeneration);
        CancellationTokenSource cts;
        lock (_ctsLock)
        {
            if (_downloadCts != null)
            {
                try { _downloadCts.Cancel(); } catch { }
                _downloadCts.Dispose();
            }
            cts = new CancellationTokenSource();
            _downloadCts = cts;
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _ = _dispatcher.BeginInvoke(StopAndClosePlayerOnUi);
        }

        double vol = Volatile.Read(ref _volume);
        if (vol <= 0.001)
        {
            Stop();
            InvokeState(onPlayingStateChanged, false);
            return (false, "应用已静音 (0%)，可在 ⚙ 设置调大音量");
        }

        string? firstFile;
        try
        {
            firstFile = await ResolveSegmentFileAsync(segmentCandidates[0], vol, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (false, null);
        }

        if (gen != Volatile.Read(ref _playGeneration) || _disposed)
            return (false, null);

        if (string.IsNullOrEmpty(firstFile) || !File.Exists(firstFile))
        {
            InvokeState(onPlayingStateChanged, false);
            return (false, "发音加载失败，请检查网络");
        }

        // Pre-fetch subsequent chunks in background so transitions stay seamless.
        var segmentTasks = new Task<string?>[segmentCandidates.Count];
        segmentTasks[0] = Task.FromResult<string?>(firstFile);
        for (int i = 1; i < segmentCandidates.Count; i++)
        {
            var cands = segmentCandidates[i];
            segmentTasks[i] = Task.Run(async () =>
            {
                try
                {
                    double currentVol = Volatile.Read(ref _volume);
                    return await ResolveSegmentFileAsync(cands, currentVol, cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    return null;
                }
            });
        }

        var playStarted = new TaskCompletionSource<(bool Started, string? Error)>();
        _ = _dispatcher.BeginInvoke(() =>
        {
            if (gen != Volatile.Read(ref _playGeneration) || _disposed)
            {
                playStarted.TrySetResult((false, null));
                return;
            }

            try
            {
                StartSegmentOnUi(0, firstFile, segmentTasks, gen, onPlayingStateChanged);
                onPlayingStateChanged?.Invoke(true);
                playStarted.TrySetResult((true, null));
            }
            catch (Exception ex)
            {
                StopAndClosePlayerOnUi();
                onPlayingStateChanged?.Invoke(false);
                playStarted.TrySetResult((false, $"播放失败：{ex.Message}"));
            }
        });

        return await playStarted.Task.ConfigureAwait(false);
    }

    private void StartSegmentOnUi(
        int index,
        string localPath,
        Task<string?>[] segmentTasks,
        int gen,
        Action<bool>? onPlayingStateChanged)
    {
        if (gen != Volatile.Read(ref _playGeneration) || _disposed)
            return;

        StopAndClosePlayerOnUi();

        double vol = Volatile.Read(ref _volume);
        var player = new MediaPlayer
        {
            Volume = vol >= 1.0 ? 1.0 : Math.Max(0.0, vol)
        };
        _player = player;

        player.MediaEnded += (_, _) =>
        {
            if (gen != Volatile.Read(ref _playGeneration) || _disposed) return;
            StopAndClosePlayerOnUi();

            int nextIdx = index + 1;
            if (nextIdx >= segmentTasks.Length)
            {
                onPlayingStateChanged?.Invoke(false);
                return;
            }

            _ = AdvanceToNextSegmentAsync(nextIdx, segmentTasks, gen, onPlayingStateChanged);
        };

        player.MediaFailed += (_, _) =>
        {
            if (gen != Volatile.Read(ref _playGeneration) || _disposed) return;
            StopAndClosePlayerOnUi();

            int nextIdx = index + 1;
            if (nextIdx < segmentTasks.Length)
            {
                _ = AdvanceToNextSegmentAsync(nextIdx, segmentTasks, gen, onPlayingStateChanged);
            }
            else
            {
                onPlayingStateChanged?.Invoke(false);
            }
        };

        player.Open(new Uri(localPath, UriKind.Absolute));
        player.Play();
    }

    private async Task AdvanceToNextSegmentAsync(
        int startIndex,
        Task<string?>[] segmentTasks,
        int gen,
        Action<bool>? onPlayingStateChanged)
    {
        for (int i = startIndex; i < segmentTasks.Length; i++)
        {
            if (gen != Volatile.Read(ref _playGeneration) || _disposed)
                return;

            string? nextFile = null;
            try
            {
                nextFile = await segmentTasks[i].ConfigureAwait(false);
            }
            catch
            {
                nextFile = null;
            }

            if (gen != Volatile.Read(ref _playGeneration) || _disposed)
                return;

            if (!string.IsNullOrEmpty(nextFile) && File.Exists(nextFile))
            {
                int playIdx = i;
                string playPath = nextFile;
                if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
                {
                    _ = _dispatcher.BeginInvoke(() =>
                    {
                        if (gen != Volatile.Read(ref _playGeneration) || _disposed) return;
                        try
                        {
                            StartSegmentOnUi(playIdx, playPath, segmentTasks, gen, onPlayingStateChanged);
                        }
                        catch
                        {
                            StopAndClosePlayerOnUi();
                            onPlayingStateChanged?.Invoke(false);
                        }
                    });
                }
                return;
            }
        }

        InvokeState(onPlayingStateChanged, false);
    }

    private async Task<string?> ResolveSegmentFileAsync(IReadOnlyList<string> candidateUrls, double volume, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in candidateUrls)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var url = raw.Trim();
            if (!seen.Add(url)) continue;

            var cached = await EnsureCachedFileAsync(url, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(cached))
            {
                if (volume > 1.001)
                {
                    var boosted = AudioBoostService.GetOrCreateBoostedFile(cached, volume);
                    PruneCacheIfNeeded();
                    return boosted;
                }
                return cached;
            }
        }
        return null;
    }

    public void Stop()
    {
        Interlocked.Increment(ref _playGeneration);
        lock (_ctsLock)
        {
            if (_downloadCts != null)
            {
                try { _downloadCts.Cancel(); } catch { }
                _downloadCts.Dispose();
                _downloadCts = null;
            }
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            if (_dispatcher.CheckAccess())
                StopAndClosePlayerOnUi();
            else
                _ = _dispatcher.BeginInvoke(StopAndClosePlayerOnUi);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _http.Dispose();
    }

    private void StopAndClosePlayerOnUi()
    {
        if (_player == null) return;
        try { _player.Stop(); } catch { }
        try { _player.Close(); } catch { }
        _player = null;
    }

    private void InvokeState(Action<bool>? callback, bool playing)
    {
        if (callback == null || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return;

        if (_dispatcher.CheckAccess())
            callback(playing);
        else
            _ = _dispatcher.BeginInvoke(() => callback(playing));
    }

    private async Task<string?> EnsureCachedFileAsync(string url, CancellationToken ct)
    {
        Directory.CreateDirectory(_cacheDir);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        var fileName = Convert.ToHexString(hashBytes).Substring(0, 16).ToLowerInvariant() + ".mp3";
        var targetPath = Path.Combine(_cacheDir, fileName);

        try
        {
            if (File.Exists(targetPath))
            {
                var info = new FileInfo(targetPath);
                if (info.Length >= 512)
                {
                    try { File.SetLastWriteTimeUtc(targetPath, DateTime.UtcNow); } catch { }
                    return targetPath;
                }
            }
        }
        catch { }

        var bytes = await DownloadValidAudioAsync(_http, url, ct).ConfigureAwait(false);
        if (bytes == null)
            return null;

        var tempPath = targetPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
            try
            {
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                    try { File.Delete(tempPath); } catch { }
                if (File.Exists(targetPath))
                    return targetPath;
                return null;
            }

            PruneCacheIfNeeded();
            return targetPath;
        }
        catch (OperationCanceledException)
        {
            if (File.Exists(tempPath))
                try { File.Delete(tempPath); } catch { }
            throw;
        }
        catch
        {
            if (File.Exists(tempPath))
                try { File.Delete(tempPath); } catch { }
            return null;
        }
    }

    private void PruneCacheIfNeeded()
    {
        try
        {
            var dirInfo = new DirectoryInfo(_cacheDir);
            if (!dirInfo.Exists) return;
            var files = dirInfo.GetFiles("*.mp3")
                .Concat(dirInfo.GetFiles("*.wav"))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            for (int i = MaxCachedFiles; i < files.Count; i++)
            {
                try { files[i].Delete(); } catch { }
            }
        }
        catch { }
    }
}
