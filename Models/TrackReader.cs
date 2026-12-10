using MajdataEdit_Neo.Base;
using ManagedBass;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MajdataEdit_Neo.Models;

class TrackReader : IDisposable
{
    private bool _disposed;

    public TrackReader()
    {
        // Linux: load BASS plugin for Opus support before Init.
        // libbassopus.so is expected in the same directory as libbass.so.
        // ManagedBass on Linux requires the full filename including ".so".
        if (OperatingSystem.IsLinux())
        {
            try { Bass.PluginLoad("libbassopus.so"); } catch { /* plugin optional */ }
        }
        if (File.Exists(MajEnv.MajdataViewBassDllFile))
            NativeLibrary.Load(MajEnv.MajdataViewBassDllFile);
        var bassDir = Path.GetDirectoryName(MajEnv.MajdataViewBassDllFile);
        if (OperatingSystem.IsLinux())
        {
            try { Bass.PluginLoad("libbassopus.so"); } catch { /* plugin optional */ }
            var bassopusPath = bassDir != null
                ? Path.Combine(bassDir, "libbassopus.so")
                : MajEnv.GetPath("libbassopus.so");
            try { Bass.PluginLoad(bassopusPath); } catch { /* plugin optional */ }
        }
        if (OperatingSystem.IsWindows())
        {
            // The Windows Mono player lives in View/, so bass.dll is not
            // beside the editor exe; pre-load it above, then load the Opus
            // plugin from the same directory.
            var windowsBassopusPath = bassDir != null
                ? Path.Combine(bassDir, "bassopus.dll")
                : MajEnv.GetPath("bassopus.dll");
            try { Bass.PluginLoad(windowsBassopusPath); } catch { /* plugin optional */ }
        }
        Bass.Init(Bass.NoSoundDevice);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Bass.StreamFree(bgmStream);
        bgmStream = 0;
        Bass.Free();
    }

    public void Play(double time)
    {
        Bass.ChannelSetPosition(bgmStream, Bass.ChannelSeconds2Bytes(bgmStream, time));
        Bass.ChannelPlay(bgmStream);
    }
    public void Pause()
    {
        Bass.ChannelPause(bgmStream);
    }
    public void Stop()
    {
        Bass.ChannelStop(bgmStream);
    }

    public double CurrentPosition()
    {
        return Bass.ChannelBytes2Seconds(bgmStream, Bass.ChannelGetPosition(bgmStream));
    }

    public bool isPlaying { get { return Bass.ChannelIsActive(bgmStream) == PlaybackState.Playing; } }

    int bgmStream = 0;
    public TrackInfo ReadTrack(string dirpath)
    {
        var useOgg = File.Exists(dirpath + "/track.ogg");
        var filePath = dirpath + "/track" + (useOgg ? ".ogg" : ".mp3");
        if (bgmStream is not 0)
            Bass.StreamFree(bgmStream);
        var bgmDecode = Bass.CreateStream(filePath, 0L, 0L, BassFlags.Decode);
        bgmStream = Bass.CreateStream(filePath, 0, 0, BassFlags.Prescan);
        var bgmSample = Bass.SampleLoad(filePath, 0, 0, 1, BassFlags.Default);
        try
        {
            var songLength = Bass.ChannelBytes2Seconds(bgmDecode, Bass.ChannelGetLength(bgmDecode));
            var bgmInfo = Bass.SampleGetInfo(bgmSample);
            var freq = bgmInfo.Frequency;
            var sampleCount = (long)(songLength * freq * 2);
            var bgmRAW = new short[sampleCount];
            Bass.SampleGetData(bgmSample, bgmRAW);
            return new TrackInfo(songLength, bgmRAW);

        }
        catch (Exception e)
        {
            throw new Exception(
                "mp3/ogg解码失败。\nMP3/OGG Decode fail.\n" + e.Message + Bass.LastError,
                e);
        }
        finally
        {
            Bass.StreamFree(bgmDecode);
            Bass.SampleFree(bgmSample);
        }
    }
}

public class TrackInfo
{
    public double Length { get; }
    // Decimation steps per thumbnail level, finest first. Level 0 keeps enough
    // detail for the zoomed-in waveform; the full PCM buffer is NOT retained.
    public static readonly int[] ThumbnailSteps = [5, 20, 50, 100];
    private readonly short[][] waveThumbnails = new short[ThumbnailSteps.Length][];
    public short[] GetWaveThumbnails(int thumbLevel = 0)
    {
        if (thumbLevel < 0) return waveThumbnails[0];
        if (thumbLevel >= waveThumbnails.Length) return waveThumbnails[^1];
        return waveThumbnails[thumbLevel];
    }
    public int ThumbnailLevelCount => waveThumbnails.Length;
    public TrackInfo(double length, short[] rawWave)
    {
        if (length == 0 || rawWave.Length == 0) throw new Exception("Music Wave Load Error");
        Length = length;

        var sampleCount = rawWave.Length;

        for (var level = 0; level < ThumbnailSteps.Length; level++)
        {
            var step = ThumbnailSteps[level];
            var thumb = new short[sampleCount / step + 1];
            for (var i = 0; i < sampleCount; i += step) thumb[i / step] = rawWave[i];
            waveThumbnails[level] = thumb;
        }
    }
}
