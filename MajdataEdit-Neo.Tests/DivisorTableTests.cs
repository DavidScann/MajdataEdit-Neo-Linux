using Cimai;
using MajdataEdit_Neo.ViewModels;

namespace MajdataEdit_Neo.Tests;

public class DivisorTableTests
{
    [Fact]
    public void BuildTable_RecordsDivisorsInOrder()
    {
        const string fumen = "(162){4}1,2,{8}3,4,";
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        Assert.Equal([(fumen.IndexOf("{4}"), 4.0), (fumen.IndexOf("{8}"), 8.0)], table);
    }

    [Fact]
    public void BuildTable_SkipsCommentsAndDurations()
    {
        const string fumen = "(162){4}1,|| {8} comment\n[3:2]{16}5,";
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        Assert.Equal([(fumen.IndexOf("{4}"), 4.0), (fumen.IndexOf("{16}"), 16.0)], table);
    }

    [Fact]
    public void DivisorAt_ReturnsLastDivisorBeforeOffset()
    {
        const string fumen = "(162){4}1,2,{8}3,4,";
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        Assert.Equal(4.0, MainWindowViewModel.DivisorAt(table, 0));
        Assert.Equal(4.0, MainWindowViewModel.DivisorAt(table, fumen.IndexOf("{8}")));
        Assert.Equal(8.0, MainWindowViewModel.DivisorAt(table, fumen.Length));
    }

    [Theory]
    [InlineData("(162){4}1,2,3,4,,,")]
    [InlineData("(162){4}1,{8},,")]
    [InlineData("(162){4}1,(200),,")]
    [InlineData("(162){4}1,|| trailing {8} comment\n,,,")]
    public void FindCaretTime_WithCachedTable_MatchesScan(string fumen)
    {
        using var chart = SimaiChart.Parse(fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        foreach (var pos in new long[] { 0, 3, (long)timings[^1].FumenPos, fumen.Length })
        {
            Assert.Equal(
                MainWindowViewModel.FindCaretTime(timings, pos, fumen.AsSpan()),
                MainWindowViewModel.FindCaretTime(timings, pos, fumen.AsSpan(), table),
                9);
        }
    }
}
