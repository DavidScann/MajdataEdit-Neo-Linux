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
        Assert.Equal(third.Time, MainWindowViewModel.FindCaretTime(timings, (long)third.FumenPos));
    }

    [Fact]
    public void CaretPastLastTiming_HoldsAtChartEnd()
    {
        using var chart = SimaiChart.Parse(Fumen);
        var timings = chart.Timings;
        Assert.True(timings.Length > 0);

        var last = timings[^1];
        // Simulate the caret after placing a few more trailing commas,
        // i.e. past the last timing's FumenPos.
        var caretPastEnd = (long)last.FumenPos + 4;
        Assert.Equal(last.Time, MainWindowViewModel.FindCaretTime(timings, caretPastEnd));
    }

    [Fact]
    public void EmptyTimings_ReturnsZero()
    {
        Assert.Equal(0d, MainWindowViewModel.FindCaretTime(default, 0));
    }
}
