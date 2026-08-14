using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class CheckerDiagnosticTests
{
    [Fact]
    public void Check_Markers_ProduceNoUnknownCharErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>,\n{1};;,\n.,\n<>,\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Check_Overfill_ReportsErrorAtExcess()
    {
        const string src = "(120){8} 1,2,3,4,\n{8};;;,\n1,2,3,4,\n.,\n";
        var diags = SimaiChecker.Check(src);
        var err = Assert.Single(diags);
        Assert.Equal(Severity.Error, err.Severity);
        Assert.Equal("Hole overfilled", err.Message);
        var excess = src.IndexOf("4,\n.", StringComparison.Ordinal);
        Assert.Equal(excess, err.PositionStart.Absolute);
        Assert.Equal(2, err.Length);
    }

    [Fact]
    public void Check_StrayPeriod_ReportsError()
    {
        var diags = SimaiChecker.Check(".\n");
        Assert.Contains(diags, d => d.Message == "Period without an open hole");
    }

    [Fact]
    public void Check_PlainSimai_Unchanged()
    {
        const string src = "(120){4} 1b,1,1,1,\n{8} 1,2,3,4,5,6,7,8,\nE\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }
}
