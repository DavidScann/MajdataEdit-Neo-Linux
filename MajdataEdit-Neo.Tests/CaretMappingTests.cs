using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajSimai;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MajdataEdit_Neo.Tests;

public class CaretMappingTests
{
    [Fact]
    public async Task ReverseMap_FlatTiming_MapsToMarkedNote()
    {
        const string marked = "(120){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\nE\n";
        var result = SimaiFlattener.Flatten(marked);
        var flat = result.Flattened;

        var chart = await SimaiParser.ParseChartAsync(string.Empty, string.Empty, flat);

        // Find the flat timing for the first note after the hole (the trailing {4} 1)
        // The flat text is "(120){4} 1,2,3,4,\n{8} ...\n{4} 1,2,3,4,\nE\n",
        // so the trailing "{4} 1," is the LAST occurrence.
        var trailingFlatIndex = flat.LastIndexOf("{4} 1,", StringComparison.Ordinal);
        Assert.True(trailingFlatIndex > 0);

        // Reverse-map that flat offset back to marked source
        var markedOffset = MapFlatOffsetToMarked(result, trailingFlatIndex);
        var markedLine = marked.Substring(0, markedOffset).Count(c => c == '\n') + 1;
        Assert.Equal(5, markedLine); // trailing {4} is on line 5 of marked source

        // Forward-map should also be consistent
        Assert.True(markedOffset > 0);
    }

    private static int MapFlatOffsetToMarked(ReservationResult result, int flatOffset)
    {
        if (result.PositionMap.Count == 0) return flatOffset;
        var best = -1;
        foreach (var p in result.PositionMap)
            if (p.FlatStart <= flatOffset && p.FlatStart > best) best = p.FlatStart;
        if (best < 0) return flatOffset;
        var m = result.PositionMap.First(p => p.FlatStart == best);
        var within = Math.Clamp(flatOffset - m.FlatStart, 0, Math.Max(m.FlatLength - 1, 0));
        return m.MarkedStart + within;
    }
}
