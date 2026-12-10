using MajdataEdit_Neo.Models;

namespace MajdataEdit_Neo.Tests;

public class ChartAnalysisRunnerTests
{
    [Fact]
    public async Task EditsDuringAnalysis_RunLatestContentAfterCompletion()
    {
        var runner = new ChartAnalysisRunner();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var analyzed = new List<string>();
        var content = "1,";

        async Task Analyze()
        {
            analyzed.Add(content);
            if (analyzed.Count == 1)
                await release.Task;
        }

        var running = runner.RunAsync(Analyze);
        content = "1,2,";
        await runner.RunAsync(Analyze);
        content = "1,2,3,";
        await runner.RunAsync(Analyze);

        Assert.Equal(["1,"], analyzed);
        release.SetResult();
        await running;
        Assert.Equal(["1,", "1,2,3,"], analyzed);
    }

    [Fact]
    public async Task NoPendingEdit_DoesNotRepeatAnalysis()
    {
        var runner = new ChartAnalysisRunner();
        var count = 0;
        await runner.RunAsync(() => { count++; return Task.CompletedTask; });
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task FailedAnalysis_DoesNotBlockLaterEdits()
    {
        var runner = new ChartAnalysisRunner();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(() => throw new InvalidOperationException()));

        var analyzed = false;
        await runner.RunAsync(() => { analyzed = true; return Task.CompletedTask; });
        Assert.True(analyzed);
    }
}
