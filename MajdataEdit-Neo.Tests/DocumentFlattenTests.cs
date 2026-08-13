using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class DocumentFlattenTests
{
    [Fact]
    public void Flatten_IsIdentityForPlainSimai()
    {
        const string src = "(170){4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\nE\n";
        Assert.Equal(src, SimaiFlattener.Flatten(src).Flattened);
    }

    [Fact]
    public void Flatten_MarkedChart_HasSameNotesAsPlainEquivalent()
    {
        const string marked = "(170){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\nE\n";
        var flat = SimaiFlattener.Flatten(marked).Flattened;
        Assert.Contains("{8} 1,2,3,4,5,6,7,8,", flat);
        Assert.Contains("{4} 1,2,3,4,", flat);
        Assert.DoesNotContain(';', flat);
    }

    [Fact]
    public void Flatten_PreservesStandaloneBpmLines()
    {
        const string marked = "(168)\n{4} 1,2,3,4,\n{1};\n{4} 1,\n.\n(126)\n{4} 1,2,3,4,\nE\n";
        var flat = SimaiFlattener.Flatten(marked).Flattened;
        Assert.Contains("(168)\n", flat);
        Assert.Contains("(126)\n", flat);
    }

    [Fact]
    public void Flatten_RealPlainChart_IsIdentity()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var path = Path.Combine(repoRoot, "..", "MajdataEdit-test-assets", "maidata.txt");
        if (!File.Exists(path))
            return;

        var src = File.ReadAllText(path);
        Assert.Equal(src, SimaiFlattener.Flatten(src).Flattened);
    }

    [Fact]
    public void Flatten_PositionMap_MapsFillTextIntoFlatOutput()
    {
        const string marked = "(120){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiFlattener.Flatten(marked);
        Assert.NotEmpty(result.PositionMap);

        // The fill note "1" appears in the marked source inside the hole, and must
        // map into the flattened output rather than being lost.
        var fillMarkedStart = marked.IndexOf("1,2,3,4,5,6,7,8", StringComparison.Ordinal);
        var fillFlatStart = result.Flattened.IndexOf("1,2,3,4,5,6,7,8", StringComparison.Ordinal);
        Assert.True(fillMarkedStart > 0);
        Assert.True(fillFlatStart > 0);

        var point = result.PositionMap.First(p => p.MarkedStart <= fillMarkedStart && fillMarkedStart < p.MarkedStart + p.MarkedLength);
        // The map point covers the emitted segment including its divisor prefix
        // ("{8} 1,"); the note text starts a few chars into that segment.
        Assert.Equal(fillFlatStart, result.Flattened.IndexOf("1,2,3,4,5,6,7,8", point.FlatStart, StringComparison.Ordinal));
    }
}
