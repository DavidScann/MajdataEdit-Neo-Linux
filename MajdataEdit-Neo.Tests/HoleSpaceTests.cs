using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class HoleSpaceTests
{
    [Fact]
    public void Checker_HoleWithSpaceBeforeSemicolons_NoStrayPeriod()
    {
        const string src = "(120){16} 1b,5,2,4,\n{1} ;; \n{8} 1,2,3,4,5,6,7,8,\n{8} 1,2,3,4,5,6,7,8,\n{8} 1,2,3,4,5,6,7,8, || more than 2 bars!\n{8} 1,2,3,4,5,6,7,8,\n.\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.DoesNotContain(result.Issues, x => x.Kind == ReservationIssueKind.StrayPeriod);
        Assert.Contains(result.Issues, x => x.Kind == ReservationIssueKind.OverfillHole);
    }
}
