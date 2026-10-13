using MajdataEdit_Neo.Models.SimaiAnalyzer;

namespace MajdataEdit_Neo.Tests;

public class CheckerReuseTests
{
    [Fact]
    public void Check_WithPrecomputedFlatten_MatchesSinglePass_PlainChart()
    {
        const string src = "(170){4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\nE\n";
        var flat = SimaiFlattener.Flatten(src);
        var single = SimaiChecker.Check(src);
        var reused = SimaiChecker.Check(src, flat);
        Assert.Equal(single, reused);
    }

    [Fact]
    public void Check_WithPrecomputedFlatten_MatchesSinglePass_MarkedChart()
    {
        const string marked = "(170){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\nE\n";
        var flat = SimaiFlattener.Flatten(marked);
        var single = SimaiChecker.Check(marked);
        var reused = SimaiChecker.Check(marked, flat);
        Assert.Equal(single, reused);
    }

    [Fact]
    public void Check_WithPrecomputedFlatten_MatchesSinglePass_ChartWithErrors()
    {
        const string src = "(170){4} 1,2,3,\n{1};\n{8} 1,2,\n{4} 1,2,3,4,\nE\n";
        var flat = SimaiFlattener.Flatten(src);
        Assert.Equal(SimaiChecker.Check(src), SimaiChecker.Check(src, flat));
    }
}
