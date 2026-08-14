using MajdataEdit_Neo.Models;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class MaidataSidecarTests
{
    [Fact]
    public void RoundTrip_PreservesChartsAndChecksum()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mne-sidecar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "maidata.mne");
            var sidecar = new MaidataSidecar
            {
                MaidataChecksum = MaidataSidecar.Sha256("flat"),
                Charts = new string?[7]
            };
            sidecar.Charts[2] = "{4} 1,2,3,4,";
            sidecar.Save(path);

            var loaded = MaidataSidecar.Load(path);
            Assert.NotNull(loaded);
            Assert.Equal(MaidataSidecar.Sha256("flat"), loaded.MaidataChecksum);
            Assert.Equal("{4} 1,2,3,4,", loaded.Charts[2]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsNull()
    {
        Assert.Null(MaidataSidecar.Load(Path.Combine(Path.GetTempPath(), "definitely-missing-" + Guid.NewGuid().ToString("N") + ".mne")));
    }
}
