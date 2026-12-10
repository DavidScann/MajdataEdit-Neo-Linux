using MajdataEdit_Neo.Models;

namespace MajdataEdit_Neo.Tests;

public class TrackInfoTests
{
    private static short[] MakeRaw(int length)
    {
        var raw = new short[length];
        for (var i = 0; i < length; i++) raw[i] = (short)(i % 32767);
        return raw;
    }

    [Fact]
    public void Thumbnails_DecimateByDocumentedSteps()
    {
        const int length = 1000;
        var info = new TrackInfo(10.0, MakeRaw(length));
        Assert.Equal(TrackInfo.ThumbnailSteps.Length, info.ThumbnailLevelCount);
        for (var level = 0; level < TrackInfo.ThumbnailSteps.Length; level++)
        {
            var step = TrackInfo.ThumbnailSteps[level];
            var thumb = info.GetWaveThumbnails(level);
            Assert.Equal(length / step + 1, thumb.Length);
            for (var i = 0; i < thumb.Length - 1; i++)
                Assert.Equal((short)((i * step) % 32767), thumb[i]);
        }
    }

    [Fact]
    public void FinestLevel_KeepsZoomedInDetail()
    {
        Assert.True(TrackInfo.ThumbnailSteps[0] <= 5);
    }

    [Fact]
    public void GetWaveThumbnails_ClampsOutOfRangeLevels()
    {
        var info = new TrackInfo(10.0, MakeRaw(1000));
        Assert.Same(info.GetWaveThumbnails(0), info.GetWaveThumbnails(-1));
        Assert.Same(info.GetWaveThumbnails(info.ThumbnailLevelCount - 1),
            info.GetWaveThumbnails(info.ThumbnailLevelCount));
    }

    [Fact]
    public void RawBuffer_IsNotRetained()
    {
        const int length = 1000;
        var info = new TrackInfo(10.0, MakeRaw(length));
        foreach (var field in typeof(TrackInfo).GetFields(
                     System.Reflection.BindingFlags.Instance |
                     System.Reflection.BindingFlags.NonPublic |
                     System.Reflection.BindingFlags.Public))
        {
            if (field.GetValue(info) is short[] retained)
                Assert.True(retained.Length < length);
        }
    }
}
