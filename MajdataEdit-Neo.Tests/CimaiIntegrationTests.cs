using Cimai;
using MajdataEdit_Neo.Types;

namespace MajdataEdit_Neo.Tests;

public class CimaiIntegrationTests
{
    [Fact]
    public void EmptyFumen_ParsesToEmptyChart()
    {
        using var chart = SimaiChart.Parse(string.Empty);
        Assert.False(chart.IsDisposed);
        Assert.Equal(0, chart.Timings.Length);
    }

    [Fact]
    public void Deparse_WithFumenOverride_WritesOverrideInsteadOfMarkedSource()
    {
        using var file = MaidataFile.Parse("&title=T\n&artist=A\n&des=D\n&first=0\n");
        file.Fumens[0] = "<1> 1,2,3,4, <>";

        var text = MaidataFile.Deparse(file, ["FLAT"]);

        Assert.Contains("&inote_1=FLAT", text);
        Assert.DoesNotContain("<>", text);
    }

    [Fact]
    public void Deparse_WithoutOverride_KeepsFumens()
    {
        using var file = MaidataFile.Parse("&title=T\n&artist=A\n&des=D\n&first=0\n");
        file.Fumens[0] = "1,2,3,4,";

        var text = MaidataFile.Deparse(file);

        Assert.Contains("&inote_1=1,2,3,4,", text);
    }
}
