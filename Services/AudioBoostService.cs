using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LiteTranslator.Services;

public static class AudioBoostService
{
    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00aa00389b71");

    private const uint MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD;
    private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
    private const uint MF_VERSION = 0x00020070;

    private static readonly object MfInitLock = new();
    private static bool _mfStarted;

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(string pwszURL, IntPtr pAttributes, out IMFSourceReader ppSourceReader);

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
    private interface IMFAttributes
    {
        void _GetItem();
        void _GetItemType();
        void _CompareItem();
        void _Compare();
        [PreserveSig] int GetUINT32(ref Guid guidKey, out uint punValue);
        void _GetUINT64();
        void _GetDouble();
        void _GetGUID();
        void _GetStringLength();
        void _GetString();
        void _GetAllocatedString();
        void _GetBlobSize();
        void _GetBlob();
        void _GetAllocatedBlob();
        void _GetUnknown();
        void _SetItem();
        void _DeleteItem();
        void _DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid guidKey, uint unValue);
        void _SetUINT64();
        void _SetDouble();
        [PreserveSig] int SetGUID(ref Guid guidKey, ref Guid guidValue);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
    private interface IMFMediaType : IMFAttributes
    {
        new void _GetItem();
        new void _GetItemType();
        new void _CompareItem();
        new void _Compare();
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        new void _GetUINT64();
        new void _GetDouble();
        new void _GetGUID();
        new void _GetStringLength();
        new void _GetString();
        new void _GetAllocatedString();
        new void _GetBlobSize();
        new void _GetBlob();
        new void _GetAllocatedBlob();
        new void _GetUnknown();
        new void _SetItem();
        new void _DeleteItem();
        new void _DeleteAllItems();
        [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        new void _SetUINT64();
        new void _SetDouble();
        [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("045FA593-8799-42b8-BC8D-8968C6453507")]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
    private interface IMFSample : IMFAttributes
    {
        new void _GetItem(); new void _GetItemType(); new void _CompareItem(); new void _Compare();
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        new void _GetUINT64(); new void _GetDouble(); new void _GetGUID(); new void _GetStringLength();
        new void _GetString(); new void _GetAllocatedString(); new void _GetBlobSize(); new void _GetBlob();
        new void _GetAllocatedBlob(); new void _GetUnknown(); new void _SetItem(); new void _DeleteItem();
        new void _DeleteAllItems(); [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        new void _SetUINT64(); new void _SetDouble(); [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
        void _SetString(); void _SetBlob(); void _SetUnknown(); void _LockStore(); void _UnlockStore();
        void _GetCount(); void _GetItemByIndex(); void _CopyAllItems();
        // IMFSample own methods
        void _GetSampleFlags(); void _SetSampleFlags(); void _GetSampleTime(); void _SetSampleTime();
        void _GetSampleDuration(); void _SetSampleDuration(); void _GetBufferCount(); void _GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993")]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] out bool pfSelected);
        [PreserveSig] int SetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] bool fSelected);
        [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        void _SetCurrentPosition();
        [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex, out uint pdwStreamFlags, out long pllTimestamp, out IMFSample ppSample);
    }

    private static bool EnsureMfStarted()
    {
        if (_mfStarted) return true;
        lock (MfInitLock)
        {
            if (_mfStarted) return true;
            // Intentionally do NOT call MFShutdown() at runtime because WPF MediaPlayer shares Media Foundation.
            int hr = MFStartup(MF_VERSION, 0);
            _mfStarted = hr >= 0;
            return _mfStarted;
        }
    }

    public static bool TryDecodeMp3ToPcm16(string mp3Path, out byte[] pcmBytes, out int channels, out int sampleRate)
    {
        pcmBytes = Array.Empty<byte>();
        channels = 0;
        sampleRate = 0;

        if (string.IsNullOrWhiteSpace(mp3Path) || !File.Exists(mp3Path))
            return false;

        if (!EnsureMfStarted())
            return false;

        IMFSourceReader? reader = null;
        IMFMediaType? reqType = null;
        IMFMediaType? curType = null;
        try
        {
            int hr = MFCreateSourceReaderFromURL(mp3Path, IntPtr.Zero, out reader);
            if (hr < 0 || reader == null) return false;

            hr = MFCreateMediaType(out reqType);
            if (hr < 0 || reqType == null) return false;

            Guid kMajor = MF_MT_MAJOR_TYPE, vAudio = MFMediaType_Audio;
            Guid kSub = MF_MT_SUBTYPE, vPcm = MFAudioFormat_PCM;
            Guid kBits = MF_MT_AUDIO_BITS_PER_SAMPLE;
            if (reqType.SetGUID(ref kMajor, ref vAudio) < 0) return false;
            if (reqType.SetGUID(ref kSub, ref vPcm) < 0) return false;
            if (reqType.SetUINT32(ref kBits, 16) < 0) return false;

            hr = reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, reqType);
            if (hr < 0) return false;

            hr = reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, out curType);
            if (hr < 0 || curType == null) return false;

            Guid kCh = MF_MT_AUDIO_NUM_CHANNELS, kRate = MF_MT_AUDIO_SAMPLES_PER_SECOND;
            if (curType.GetUINT32(ref kCh, out uint ch) < 0 || ch == 0) return false;
            if (curType.GetUINT32(ref kRate, out uint rate) < 0 || rate == 0) return false;

            channels = (int)ch;
            sampleRate = (int)rate;

            using var ms = new MemoryStream(256 * 1024);
            while (true)
            {
                hr = reader.ReadSample(MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out _, out uint flags, out _, out IMFSample? sample);
                if (hr < 0) return false;

                if (sample != null)
                {
                    IMFMediaBuffer? buf = null;
                    try
                    {
                        hr = sample.ConvertToContiguousBuffer(out buf);
                        if (hr >= 0 && buf != null)
                        {
                            hr = buf.Lock(out IntPtr ptr, out _, out uint curLen);
                            if (hr >= 0 && curLen > 0)
                            {
                                try
                                {
                                    var chunk = new byte[curLen];
                                    Marshal.Copy(ptr, chunk, 0, (int)curLen);
                                    ms.Write(chunk, 0, chunk.Length);
                                }
                                finally
                                {
                                    buf.Unlock();
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (buf != null) Marshal.ReleaseComObject(buf);
                        Marshal.ReleaseComObject(sample);
                    }
                }

                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                    break;
            }

            pcmBytes = ms.ToArray();
            return pcmBytes.Length >= 64 && channels > 0 && sampleRate > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (curType != null) try { Marshal.ReleaseComObject(curType); } catch { }
            if (reqType != null) try { Marshal.ReleaseComObject(reqType); } catch { }
            if (reader != null) try { Marshal.ReleaseComObject(reader); } catch { }
        }
    }

    private static double SoftSat(double v, double knee, double ceil)
    {
        double av = Math.Abs(v);
        if (av <= knee) return v;
        double span = ceil - knee;
        return Math.Sign(v) * (knee + span * Math.Tanh((av - knee) / span));
    }

    public static byte[] ApplyCleanLoudnessBoost(byte[] pcm16, double gain, int channels, int sampleRate)
    {
        if (channels <= 0) channels = 1;
        if (sampleRate <= 0) sampleRate = 44100;

        int bytesPerFrame = channels * 2;
        int frameCount = pcm16.Length / bytesPerFrame;
        if (frameCount <= 0)
            return Array.Empty<byte>();

        var buf = new double[frameCount * channels];

        // 1. Decode little-endian 16-bit PCM to normalized double [-1.0, 1.0].
        for (int f = 0; f < frameCount; f++)
        {
            int frameBase = f * channels;
            int byteBase = f * bytesPerFrame;
            for (int c = 0; c < channels; c++)
            {
                int bi = byteBase + c * 2;
                short s = (short)(pcm16[bi] | (pcm16[bi + 1] << 8));
                buf[frameBase + c] = s / 32768.0;
            }
        }

        // 2. 90 Hz 1st-order High-Pass Filter per channel (removes DC offset & plosive sub-bass pops).
        double hpAlpha = Math.Exp(-2.0 * Math.PI * 90.0 / sampleRate);
        for (int c = 0; c < channels; c++)
        {
            double prevX = buf[c];
            double prevY = 0;
            for (int f = 0; f < frameCount; f++)
            {
                int idx = f * channels + c;
                double x = buf[idx];
                double y = hpAlpha * (prevY + x - prevX);
                buf[idx] = y;
                prevX = x;
                prevY = y;
            }
        }

        // 3. 30 ms centered local RMS for noise gate & upward syllable leveling.
        var powerPrefix = new double[frameCount + 1];
        for (int f = 0; f < frameCount; f++)
        {
            int frameBase = f * channels;
            double sumSq = 0;
            for (int c = 0; c < channels; c++)
            {
                double v = buf[frameBase + c];
                sumSq += v * v;
            }
            powerPrefix[f + 1] = powerPrefix[f] + (sumSq / channels);
        }

        int rmsHalfWin = Math.Max(1, (int)(sampleRate * 0.015));
        var localRms = new double[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            int lo = Math.Max(0, f - rmsHalfWin);
            int hi = Math.Min(frameCount - 1, f + rmsHalfWin);
            localRms[f] = Math.Sqrt((powerPrefix[hi + 1] - powerPrefix[lo]) / (hi - lo + 1));
        }

        // 4. Perceptual loudness curve across 100%..1000% (u in 0..1) with noise-gated upward syllable leveling.
        double u = Math.Log(Math.Max(1.0, gain)) / Math.Log(10.0);
        double drive = Math.Pow(Math.Max(1.0, gain), 0.72) * (1.0 + 1.15 * u * u);
        double ceil = 0.85 + 0.094 * u;             // 0.85 (-1.4 dBFS) -> 0.944 (-0.5 dBFS) at 1000%
        double knee = ceil * (0.82 - 0.16 * u);

        const double floorLo = 0.005;
        const double floorHi = 0.018;
        var pre = new double[frameCount * channels];

        for (int f = 0; f < frameCount; f++)
        {
            double r = localRms[f];
            double t = Math.Clamp((r - floorLo) / (floorHi - floorLo), 0.0, 1.0);
            double gate = t * t * (3.0 - 2.0 * t);

            double targetLvl = 0.18 + 0.28 * u * u;
            double upward = r > 0.010 ? Math.Clamp(Math.Pow(targetLvl / r, 0.45 * u * u), 1.0, 2.6) : 1.0;
            double effGain = 1.0 + (drive * upward - 1.0) * gate;

            int frameBase = f * channels;
            for (int c = 0; c < channels; c++)
                pre[frameBase + c] = buf[frameBase + c] * effGain;
        }

        // 5. 4x oversampled anti-aliased soft saturation (eliminates harsh aliased popping/fizz).
        for (int c = 0; c < channels; c++)
        {
            for (int f = 0; f < frameCount; f++)
            {
                int idx = f * channels + c;
                double s0 = pre[idx];
                double sm1 = (f > 0) ? pre[idx - channels] : s0;
                double s1 = (f + 1 < frameCount) ? pre[idx + channels] : s0;

                double a = SoftSat(0.5 * sm1 + 0.5 * s0, knee, ceil);
                double b = SoftSat(0.25 * sm1 + 0.75 * s0, knee, ceil);
                double d = SoftSat(s0, knee, ceil);
                double e = SoftSat(0.75 * s0 + 0.25 * s1, knee, ceil);
                double g = SoftSat(0.5 * s0 + 0.5 * s1, knee, ceil);

                buf[idx] = (a + 2.0 * b + 4.0 * d + 2.0 * e + g) / 10.0;
            }
        }

        // 6. 3ms raised-cosine edge fade-in / fade-out + strict safety ceiling clamp [-ceil, +ceil].
        int fadeFrames = Math.Min(frameCount / 4, Math.Max(1, (int)(sampleRate * 0.003)));
        var output = new byte[frameCount * bytesPerFrame];

        for (int f = 0; f < frameCount; f++)
        {
            double fEnv = 1.0;
            if (f < fadeFrames)
            {
                fEnv = 0.5 * (1.0 - Math.Cos(Math.PI * f / fadeFrames));
            }
            else if (f >= frameCount - fadeFrames)
            {
                int rem = frameCount - 1 - f;
                fEnv = 0.5 * (1.0 - Math.Cos(Math.PI * rem / fadeFrames));
            }

            int frameBase = f * channels;
            int byteBase = f * bytesPerFrame;
            for (int c = 0; c < channels; c++)
            {
                double v = buf[frameBase + c] * fEnv;
                if (v > ceil) v = ceil;
                else if (v < -ceil) v = -ceil;

                int scaled = (int)Math.Round(v * 32767.0);
                if (scaled > 32767) scaled = 32767;
                else if (scaled < -32768) scaled = -32768;

                short outSample = (short)scaled;
                int bi = byteBase + c * 2;
                output[bi] = (byte)(outSample & 0xFF);
                output[bi + 1] = (byte)((outSample >> 8) & 0xFF);
            }
        }

        return output;
    }

    public static int ComputePeakSample(byte[] pcm16)
    {
        int peak = 0;
        for (int i = 0; i + 1 < pcm16.Length; i += 2)
        {
            short sample = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            int a = Math.Abs((int)sample);
            if (a > peak) peak = a;
        }
        return peak;
    }

    public static double ComputeRmsDb(byte[] pcm16)
    {
        double sumSq = 0;
        long count = 0;
        for (int i = 0; i + 1 < pcm16.Length; i += 2)
        {
            short sample = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            double norm = sample / 32768.0;
            sumSq += norm * norm;
            count++;
        }
        if (count == 0 || sumSq <= 0) return -99.0;
        return 20.0 * Math.Log10(Math.Sqrt(sumSq / count));
    }

    public static void WriteWavFile(string path, byte[] pcm16, int channels, int sampleRate)
    {
        const short bitsPerSample = 16;
        short blockAlign = (short)(channels * (bitsPerSample / 8));
        int byteRate = sampleRate * blockAlign;
        int dataSize = pcm16.Length;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((byte)'R'); bw.Write((byte)'I'); bw.Write((byte)'F'); bw.Write((byte)'F');
                bw.Write(36 + dataSize);
                bw.Write((byte)'W'); bw.Write((byte)'A'); bw.Write((byte)'V'); bw.Write((byte)'E');
                bw.Write((byte)'f'); bw.Write((byte)'m'); bw.Write((byte)'t'); bw.Write((byte)' ');
                bw.Write(16); // PCM fmt chunk size
                bw.Write((short)1); // PCM format
                bw.Write((short)channels);
                bw.Write(sampleRate);
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write(bitsPerSample);
                bw.Write((byte)'d'); bw.Write((byte)'a'); bw.Write((byte)'t'); bw.Write((byte)'a');
                bw.Write(dataSize);
                bw.Write(pcm16);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
                try { File.Delete(tempPath); } catch { }
            throw;
        }
    }

    public static string GetOrCreateBoostedFile(string mp3Path, double gain)
    {
        if (gain <= 1.001 || string.IsNullOrWhiteSpace(mp3Path) || !File.Exists(mp3Path))
            return mp3Path;

        int gainPct = Math.Clamp((int)Math.Round(gain * 100), 101, 1000);
        var dir = Path.GetDirectoryName(mp3Path);
        if (string.IsNullOrEmpty(dir))
            return mp3Path;

        var wavPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(mp3Path) + $"_l3_g{gainPct}.wav");
        try
        {
            if (File.Exists(wavPath))
            {
                var info = new FileInfo(wavPath);
                if (info.Length > 44)
                {
                    try { File.SetLastWriteTimeUtc(wavPath, DateTime.UtcNow); } catch { }
                    return wavPath;
                }
            }
        }
        catch { }

        try
        {
            if (!TryDecodeMp3ToPcm16(mp3Path, out var pcm, out int ch, out int rate))
                return mp3Path;

            var boosted = ApplyCleanLoudnessBoost(pcm, gainPct / 100.0, ch, rate);
            WriteWavFile(wavPath, boosted, ch, rate);
            return wavPath;
        }
        catch
        {
            return mp3Path;
        }
    }
}
