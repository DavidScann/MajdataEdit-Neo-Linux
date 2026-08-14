using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReviewFixTests
{
    [Fact]
    public void BareHsField_IsPreserved()
    {
        const string src = "(120){4} 1,2,3,4,\n{1};;\n<HS*1.5>,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Contains("<HS*1.5>", result.Flattened);
    }

    [Fact]
    public void HsFieldWithNote_IsPreserved()
    {
        const string src = "(120){4} 1,2,3,4,\n{1};;\n<HS*1.5>{4} 5,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Contains("<HS*1.5>{4} 5,", result.Flattened);
    }

    [Fact]
    public void LeadingBpmField_SlotUsesEmbeddedDivisor()
    {
        const string src = "(120)\n{4};;\n(180){16} 1,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.DoesNotContain(result.Issues, i => i.Kind == ReservationIssueKind.StrayPeriod);
        // {4};; reserves 2 beats; fill is (180){16} 1, = 0.25 beat.
        // Remainder 1.75 = {4} , (1) + {8} , (0.5) + {16} , (0.25).
        Assert.Contains("{4} ,{8} ,{16} ,", result.Flattened);
        // The fill must be emitted verbatim, without a duplicated divisor.
        Assert.Contains("(180){16} 1,", result.Flattened);
        Assert.DoesNotContain("{16} (180){16}", result.Flattened);
    }

    [Fact]
    public void ZeroDivisorHole_IsRejectedNotHang()
    {
        const string src = "{0};;\n.\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Contains(result.Issues, i => i.Kind == ReservationIssueKind.BadRegionMarker);
    }

    [Fact]
    public void Checker_MalformedAngleToken_OnPlainChart_ReportsError()
    {
        const string src = "(120){4} 1,2,3,4,\n<invalid>\nE\n";
        var diags = SimaiChecker.Check(src);
        Assert.Contains(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Checker_DiagnosticAfterGap_RemappedToMarked()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n<>\nX,\nE\n";
        var diags = SimaiChecker.Check(src);
        var err = Assert.Single(diags);
        var markedX = src.IndexOf('X');
        Assert.Equal(markedX, err.PositionStart.Absolute);
    }
}
