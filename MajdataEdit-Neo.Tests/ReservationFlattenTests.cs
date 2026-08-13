using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReservationFlattenTests
{
    [Fact]
    public void Flatten_ReturnsPlainSimai_NoMarkers()
    {
        const string marked = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiFlattener.Flatten(marked);
        Assert.DoesNotContain(";", result.Flattened);
        Assert.DoesNotContain("<", result.Flattened);
        Assert.Empty(result.Issues);
    }
}
