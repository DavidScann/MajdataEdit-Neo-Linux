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
        // Windows: same plugin (bassopus.dll) lives next to the editor exe.
        if (OperatingSystem.IsLinux())
        {
            try { Bass.PluginLoad("libbassopus.so"); } catch { /* plugin optional */ }
        }
        else if (OperatingSystem.IsWindows())
        {
            try { Bass.PluginLoad(MajEnv.GetPath("bassopus.dll")); } catch { /* plugin optional */ }
        }
        if (File.Exists(MajEnv.MajdataViewBassDllFile))
            NativeLibrary.Load(MajEnv.MajdataViewBassDllFile);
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
    public short[] RawWave { get; } = Array.Empty<short>();
    private short[][] waveThumbnails = new short[3][];
    public short[] GetWaveThumbnails(int thumbLevel = 0)
    {
        if (thumbLevel < 0) return waveThumbnails[0];
        if (thumbLevel > 2) return waveThumbnails[2];
        return waveThumbnails[thumbLevel];
    }
    public TrackInfo(double length, short[] rawWave)
    {
        if (length == 0 || rawWave.Length == 0) throw new Exception("Music Wave Load Error");
        Length = length;
        RawWave = rawWave;

        var sampleCount = rawWave.Length;

        waveThumbnails[0] = new short[sampleCount / 20 + 1];
        for (var i = 0; i < sampleCount; i = i + 20) waveThumbnails[0][i / 20] = RawWave[i];
        waveThumbnails[1] = new short[sampleCount / 50 + 1];
        for (var i = 0; i < sampleCount; i = i + 50) waveThumbnails[1][i / 50] = RawWave[i];
        waveThumbnails[2] = new short[sampleCount / 100 + 1];
        for (var i = 0; i < sampleCount; i = i + 100) waveThumbnails[2][i / 100] = RawWave[i];
    }
}
