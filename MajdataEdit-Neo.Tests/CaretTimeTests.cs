using Cimai;
using MajdataEdit_Neo.ViewModels;

namespace MajdataEdit_Neo.Tests;

public class CaretTimeTests
{
    private const string Fumen = "(162){4}1,2,3,4,";

    [Fact]
    public void CaretOnNote_MapsToThatNoteTime()
    {
        using var chart = SimaiChart.Parse(Fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        var third = timings[2];
        Assert.Equal(third.Time, MainWindowViewModel.FindCaretTime(timings, Fumen.IndexOf('3'), Fumen.AsSpan()));
    }

    [Theory]
    [InlineData("(120){4}1|,", 0.0)]
    [InlineData("(120){4}1,|", 0.5)]
    [InlineData("(120){4}1, |", 0.5)]
    [InlineData("(120){4}1,|2,", 0.5)]
    [InlineData("(120){4}1,\r\n|2,", 0.5)]
    [InlineData("(120){4}1,|,,2,", 0.5)]
    [InlineData("(120){4}1,,|,2,", 1.0)]
    [InlineData("(120){4}|,,1,", 0.0)]
    [InlineData("(120){4},|,1,", 0.5)]
    [InlineData("(120){4}1,{8},|,2,", 0.75)]
    [InlineData("(120){4}1,(240),|,2,", 0.75)]
    [InlineData("(120){4},(240),|1,", 0.75)]
    [InlineData("(128)\n{1},{4},,,8x-5[8:1]/1x-4[8:1],8b/1b/Cf,|", 4.21875)]
    public void CaretAtCommaBoundary_MapsToCurrentBeatWithoutEditing(string marked, double expected)
    {
        var position = marked.IndexOf('|');
        var fumen = marked.Remove(position, 1);
        using var chart = SimaiChart.Parse(fumen);

        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(chart.Timings, position, fumen.AsSpan()), 9);
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(chart.Timings, position, fumen.AsSpan(), table), 9);
    }

    [Fact]
    public void CaretMovingAcrossUnchangedText_TracksBeatsInBothDirections()
    {
        const string fumen = "(120){4}1,|| , (240){8}\n,2h[4:1]/3,4,";
        using var chart = SimaiChart.Parse(fumen);
        var table = MainWindowViewModel.BuildDivisorTable(fumen.AsSpan());
        var positions = new[]
        {
            (Offset: fumen.IndexOf('1'), Time: 0.0),
            (Offset: fumen.IndexOf("||"), Time: 0.5),
            (Offset: fumen.IndexOf("2h"), Time: 1.0),
            (Offset: fumen.IndexOf("/3") + 1, Time: 1.0),
            (Offset: fumen.LastIndexOf("4,"), Time: 1.5),
            (Offset: fumen.Length, Time: 2.0),
        };

        foreach (var (offset, expected) in positions.Concat(positions.Reverse()))
        {
            Assert.Equal(expected, MainWindowViewModel.FindCaretTime(chart.Timings, offset, fumen.AsSpan()), 9);
            Assert.Equal(expected, MainWindowViewModel.FindCaretTime(chart.Timings, offset, fumen.AsSpan(), table), 9);
        }
    }

    [Fact]
    public void CaretPastLastTiming_AdvancesWithTrailingCommas()
    {
        const string fumen = "(162){4}1,2,3,4,,,";
        using var chart = SimaiChart.Parse(fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        // The walk resumes on the last timing's own comma, then each trailing
        // comma advances one beat at 162bpm {4}: 3 slots past the last note.
        var last = timings[^1];
        var expected = last.Time + 3 * (60.0 / 162.0 * 4.0 / 4.0);
        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(timings, fumen.Length, fumen.AsSpan()), 6);
    }

    [Fact]
    public void CaretPastLastTiming_RespectsDivisorChange()
    {
        const string fumen = "(162){4}1,{8},,";
        using var chart = SimaiChart.Parse(fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        // Seed comma runs at {4}, then {8} halves the following slots.
        var last = timings[^1];
        var expected = last.Time + (60.0 / 162.0 * 4.0 / 4.0) + 2 * (60.0 / 162.0 * 4.0 / 8.0);
        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(timings, fumen.Length, fumen.AsSpan()), 6);
    }

    [Fact]
    public void CaretPastLastTiming_RespectsBpmChange()
    {
        const string fumen = "(162){4}1,(200),,";
        using var chart = SimaiChart.Parse(fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        var last = timings[^1];
        var expected = last.Time + (60.0 / 162.0 * 4.0 / 4.0) + 2 * (60.0 / 200.0 * 4.0 / 4.0);
        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(timings, fumen.Length, fumen.AsSpan()), 6);
    }

    [Fact]
    public void CaretPastLastTiming_WhitespaceAdvancesNoSlots()
    {
        using var chart = SimaiChart.Parse(Fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        // Only the resumed seed comma moves the clock; the space adds nothing.
        const string extended = Fumen + " ";
        var last = timings[^1];
        var expected = last.Time + (60.0 / 162.0 * 4.0 / 4.0);
        Assert.Equal(expected, MainWindowViewModel.FindCaretTime(timings, extended.Length, extended.AsSpan()), 9);
    }

    [Fact]
    public void CaretPastLastTiming_MatchesParserClock()
    {
        // Ground truth from the parser itself: a sentinel note placed where
        // the caret is must land exactly on the extrapolated time.
        const string prefix = "(162){4}1,2,3,4,,,";
        using var chart = SimaiChart.Parse(prefix);
        using var withSentinel = SimaiChart.Parse(prefix + "1,");
        var timings = chart.Timings;
        var sentinelTimings = withSentinel.Timings;
        Assert.True(timings.Length > 0 && sentinelTimings.Length > timings.Length);

        var extrapolated = MainWindowViewModel.FindCaretTime(timings, prefix.Length, prefix.AsSpan());
        Assert.Equal(sentinelTimings[^1].Time, extrapolated, 9);
    }

    [Fact]
    public void EmptyTimings_ReturnsZero()
    {
        Assert.Equal(0d, MainWindowViewModel.FindCaretTime(default, 0, Fumen.AsSpan()));
    }
}
