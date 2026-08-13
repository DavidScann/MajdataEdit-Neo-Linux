using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReservationParserTests
{
    [Fact]
    public void Hole_ExactFill_CompilesToFillOnly()
    {
        const string src = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Hole_Underfill_RemainderGreedy()
    {
        const string src = "{16} 1,2,3,4,5,6,7,8,\n{1};\n{16} 1,2,3,4,\n.\n{16} 1,2,3,4,5,6,7,8,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{16} 1,2,3,4,5,6,7,8,\n{16} 1,2,3,4,{2} ,{4} ,\n{16} 1,2,3,4,5,6,7,8,\n", result.Flattened);
    }

    [Fact]
    public void Hole_StackedMixedDivisors()
    {
        const string src = "{4} 1,2,3,4,\n{4};;\n{8};\n{4} 1,\n{8} 2,3,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{4} 1,{8} 2,3,{8} ,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Hole_DivisorRestore_NextLineBare()
    {
        const string src = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_Empty_PadsToOneBar()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{1} ,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_WithHole_ThreeBars()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n{1};;;\n.\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{1} ,,,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Hole_Overfill_IssueWithExcessRange()
    {
        const string src = "{8} 1,2,3,4,\n{8};;;\n1,2,3,4,\n.\n";
        var result = SimaiReservationParser.Parse(src);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.OverfillHole, issue.Kind);
        Assert.Equal(2.0, issue.FillBeats, 3);
        Assert.Equal(1.5, issue.ReservedBeats, 3);
        // excess = the 4th eighth: underline covers "4," right after the third note
        var excessIdx = src.IndexOf("4,\n.", StringComparison.Ordinal);
        Assert.Equal(excessIdx, issue.Offset);
        Assert.Equal(2, issue.Length);
    }

    [Fact]
    public void StrayPeriod_Issue()
    {
        var result = SimaiReservationParser.Parse(".\n");
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.StrayPeriod, issue.Kind);
    }

    [Fact]
    public void UnclosedHole_IssueAtEof()
    {
        var result = SimaiReservationParser.Parse("{4} 1,\n{2};;\n");
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.UnclosedHole, issue.Kind);
    }

    [Fact]
    public void RegionInsideHole_Issue()
    {
        var result = SimaiReservationParser.Parse("{4};;\n<1>\n<>\n.\n");
        Assert.Contains(result.Issues, x => x.Kind == ReservationIssueKind.RegionInHole);
    }

    [Fact]
    public void CommentsAndMetadata_Preserved()
    {
        const string src = "|| intro\n&title=Foo\n{4} 1,2,3,4, || bar\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Equal(src, result.Flattened);
    }

    [Fact]
    public void GreedyRemainder_Table()
    {
        static string Remainder(string reservation)
        {
            var src = "{4} 1,2,3,4,\n" + reservation + "\n.\n{4} 1,2,3,4,\n";
            return SimaiReservationParser.Parse(src).Flattened;
        }
        Assert.Contains("{1} ,,\n", Remainder("{1};;"));                 // 8 beats
        Assert.Contains("{2} ,{4} ,\n", Remainder("{4};;;"));          // 3 beats
        Assert.Contains("{2} ,\n", Remainder("{4};;"));                // 2 beats
        Assert.Contains("{4} ,\n", Remainder("{4};"));                 // 1 beat
        Assert.Contains("{2} ,{8} ,{16} ,\n", Remainder("{16};;;;;;;;;;;")); // 2.75 beats
        Assert.Contains("{4} ,{8} ,\n", Remainder("{8};;;"));          // 1.5 beats
    }

    [Fact]
    public void Region_Overfill_GrowsNoError()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n{8} 1,2,3,4,5,6,7,8,{8} 1,2,3,4,5,6,7,8,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Contains("{8} 1,2,3,4,5,6,7,8,{8} 1,2,3,4,5,6,7,8,", result.Flattened);
    }
}
