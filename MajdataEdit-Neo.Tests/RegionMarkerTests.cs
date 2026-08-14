using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class RegionMarkerTests
{
    [Fact]
    public void Region_OpenWithInnerSpaces_OpensAndCloses()
    {
        const string src = "(120){4} 1,2,3,4,\n< 2 >\n{4} 5,6,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.DoesNotContain("<", result.Flattened);
        Assert.Contains("5,6,", result.Flattened);
    }

    [Fact]
    public void Region_OpenWithTrailingSpace_OpensAndCloses()
    {
        const string src = "(120){4} 1,2,3,4,\n<2 >\n{4} 5,6,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.DoesNotContain("<", result.Flattened);
    }

    [Fact]
    public void Region_CloseWithInnerSpace_Closes()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{4} 5,6,\n< >\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.DoesNotContain("<", result.Flattened);
    }

    [Fact]
    public void Region_Underfilled_PadsToBarMinimum()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{4} 5,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Contains("{2} ,{4} ,", result.Flattened);
    }

    [Fact]
    public void Region_WithHsSpeed_NoBadMarker()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n<HS*1.5>{4} 5,6,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.DoesNotContain(result.Issues, i => i.Kind == ReservationIssueKind.BadRegionMarker);
    }

    [Fact]
    public void Region_ExactOneBar_NoPadding()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{4} 1,2,3,4,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("(120){4} 1,2,3,4,\n{4} 1,2,3,4,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_SpillIntoNextBar_ReservesWholeBar()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{4} 1,2,3,4,5,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        // The 5th note spills into bar 3, so the rest of bar 3 (3 beats) is
        // reserved as silence on the following line: {2} , + {4} ,
        Assert.Equal("(120){4} 1,2,3,4,\n{4} 1,2,3,4,5,\n{2} ,{4} ,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_TwoBarsOfContent_NoPadding()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{4} 1,2,3,4,5,6,7,8,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("(120){4} 1,2,3,4,\n{4} 1,2,3,4,5,6,7,8,\n{4} 1,2,3,4,\n", result.Flattened);
    }
}
