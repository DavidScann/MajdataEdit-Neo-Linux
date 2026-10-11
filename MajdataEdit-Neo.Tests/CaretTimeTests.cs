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
        Assert.Equal(third.Time, MainWindowViewModel.FindCaretTime(timings, (long)third.FumenPos, Fumen.AsSpan()));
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
