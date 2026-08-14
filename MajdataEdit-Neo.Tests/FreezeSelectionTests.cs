using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class FreezeSelectionTests
{
    [Fact]
    public void Silence_Section_BecomesHole()
    {
        const string src = "(120){4} 1,2,3,4,\n{4} ,,,,\n{4} 5,6,7,8,\n";
        var selStart = src.IndexOf("{4} ,,,,", System.StringComparison.Ordinal);
        var selEnd = selStart + "{4} ,,,,\n".Length;

        var replacement = SimaiBeatMap.FreezeSelection(src, selStart, selEnd, out _, out _);

        Assert.Contains("{4};;;;,", replacement);
        Assert.Contains(".", replacement);
        // Round-trip: the replacement must parse with no stray-period issue.
        var reparsed = SimaiReservationParser.Parse(replacement);
        Assert.DoesNotContain(reparsed.Issues, i => i.Kind == ReservationIssueKind.StrayPeriod);
    }

    [Fact]
    public void Silence_MixedDivisors_CommaJoinedHole()
    {
        const string src = "(120){4} 1,2,3,4,\n{4} ,,\n{8} ,,,,\n{4} 5,6,7,8,\n";
        var selStart = src.IndexOf("{4} ,,", System.StringComparison.Ordinal);
        var selEnd = selStart + "{4} ,,\n{8} ,,,,\n".Length;

        var replacement = SimaiBeatMap.FreezeSelection(src, selStart, selEnd, out _, out _);

        // Each {N};...; is its own comma field so the parser opens/extends one hole.
        Assert.Contains("{4};;,{8};;;;,", replacement);
        var reparsed = SimaiReservationParser.Parse(replacement);
        Assert.DoesNotContain(reparsed.Issues, i => i.Kind == ReservationIssueKind.StrayPeriod);
        Assert.DoesNotContain(reparsed.Issues, i => i.Kind == ReservationIssueKind.UnclosedHole);
    }

    [Fact]
    public void BarAligned_Notes_BecomesRegion()
    {
        const string src = "(120){4} 1,2,3,4,\n{4} 5,6,7,8,\n{4} 9,10,11,12,\n";
        var selStart = src.IndexOf("{4} 5,6,7,8,", System.StringComparison.Ordinal);
        var selEnd = src.IndexOf("{4} 9,10,11,12,", System.StringComparison.Ordinal);

        var replacement = SimaiBeatMap.FreezeSelection(src, selStart, selEnd, out _, out _);

        Assert.Contains("<2>", replacement);
        Assert.Contains("<>", replacement);
        Assert.Contains("{4} 5,6,7,8,", replacement);
    }

    [Fact]
    public void PartialBar_Notes_BecomesPrefilledHole()
    {
        const string src = "(120){4} 1,2,3,4,\n{4} 5,6,\n{4} 7,8,9,10,\n";
        var selStart = src.IndexOf("{4} 5,6,", System.StringComparison.Ordinal);
        var selEnd = selStart + "{4} 5,6,\n".Length;

        var replacement = SimaiBeatMap.FreezeSelection(src, selStart, selEnd, out _, out _);

        Assert.Contains("{4};;", replacement); // 2 segments reserved
        Assert.Contains("{4} 5,6,", replacement);
        Assert.Contains(".", replacement);
    }

    [Fact]
    public void PartialBar_PreservesTrailingDivisor()
    {
        const string src = "(120){24} 1,2,3,4,5,6,\n{16} 7,8,9,10,\n{16} 11,12,13,14,\n";
        var selStart = src.IndexOf("{16} 7,8,9,10,", System.StringComparison.Ordinal);
        var selEnd = selStart + "{16} 7,8,9,10,\n".Length;

        var replacement = SimaiBeatMap.FreezeSelection(src, selStart, selEnd, out _, out _);

        // After the hole closes, the {16} divisor must be re-declared so the
        // following bare content keeps its timing.
        Assert.Contains("{16}\n", replacement);
    }

    [Fact]
    public void BeatMap_WalksPlainChart()
    {
        const string src = "(120){4} 1,2,3,4,\n{8} 5,6,7,8,\n";
        var segments = SimaiBeatMap.Walk(src);

        // 8 note segments + 0 empty (trailing comma groups excluded)
        Assert.Equal(8, segments.Count);
        Assert.All(segments, s => Assert.False(s.IsEmpty));
        Assert.Equal(1.0, segments[0].Beats, 3);  // {4} = 1 beat
        Assert.Equal(0.5, segments[4].Beats, 3);  // {8} = 0.5 beat
    }

    [Fact]
    public void BeatMap_TracksEmptySegments()
    {
        const string src = "(120){4} 1,,,2,\n";
        var segments = SimaiBeatMap.Walk(src);

        Assert.Equal(4, segments.Count);
        Assert.True(segments[1].IsEmpty);
        Assert.True(segments[2].IsEmpty);
        Assert.Equal(1.0, segments[1].Beats, 3);
    }
}
