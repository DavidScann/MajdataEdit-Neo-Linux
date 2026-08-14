using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class SpecComplianceTests
{
    [Fact]
    public void Checker_SpecExample1_HoleExact_NoErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Checker_SpecExample5_RegionEmpty_NoErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n<>\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Checker_SpecExample5b_RegionWithHole_NoErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n<2>\n{1};;;\n.\n<>\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Checker_SpecExample3_Stacking_NoErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n{4};;\n{8};\n{4} 1,\n{8} 2,3,\n.\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Checker_SpecExample4_DivisorRestore_NoErrors()
    {
        const string src = "(120){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }
}
