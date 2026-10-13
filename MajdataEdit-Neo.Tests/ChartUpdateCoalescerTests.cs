using MajdataEdit_Neo.Models;

namespace MajdataEdit_Neo.Tests;

public class ChartUpdateCoalescerTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(350);

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void FirstRequest_PushesImmediately()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        Assert.True(coalescer.Request("a", Ms(0)));
        Assert.Null(coalescer.TakeDue(Ms(1000)));
    }

    [Fact]
    public void Burst_IsCoalescedIntoOneTrailingPush()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        Assert.True(coalescer.Request("a", Ms(0)));
        Assert.False(coalescer.Request("ab", Ms(50)));
        Assert.False(coalescer.Request("abc", Ms(100)));

        Assert.Null(coalescer.TakeDue(Ms(349)));
        Assert.Equal("abc", coalescer.TakeDue(Ms(350)));
        Assert.Null(coalescer.TakeDue(Ms(1000)));
    }

    [Fact]
    public void TrailingPush_SendsLatestPayloadOnlyOnce()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        coalescer.Request("a", Ms(0));
        coalescer.Request("ab", Ms(10));
        coalescer.Request("abc", Ms(20));

        Assert.Equal("abc", coalescer.TakeDue(Ms(350)));
        Assert.Null(coalescer.TakeDue(Ms(400)));
        Assert.Null(coalescer.TakeDue(Ms(1000)));
    }

    [Fact]
    public void UnchangedPayload_IsNotPushed()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        Assert.True(coalescer.Request("a", Ms(0)));
        Assert.False(coalescer.Request("a", Ms(1000)));
        Assert.Null(coalescer.TakeDue(Ms(1000)));
    }

    [Fact]
    public void IdleRequest_PushesImmediately()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        Assert.True(coalescer.Request("a", Ms(0)));
        Assert.True(coalescer.Request("ab", Ms(350)));
        Assert.True(coalescer.Request("abc", Ms(1000)));
    }

    [Fact]
    public void RevertingToLastPushed_CancelsPendingTrailingPush()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        coalescer.Request("a", Ms(0));
        coalescer.Request("ab", Ms(100));
        Assert.False(coalescer.Request("a", Ms(120)));

        Assert.Null(coalescer.TakeDue(Ms(500)));
    }

    [Fact]
    public void PendingDelay_CountsDownToDueTime()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        coalescer.Request("a", Ms(0));
        coalescer.Request("ab", Ms(100));

        Assert.Equal(Ms(250), coalescer.PendingDelay(Ms(100)));
        Assert.Equal(TimeSpan.Zero, coalescer.PendingDelay(Ms(400)));
        Assert.Equal("ab", coalescer.TakeDue(Ms(400)));
        Assert.Null(coalescer.PendingDelay(Ms(400)));
    }

    [Fact]
    public void ForcedPush_WithNewerPending_KeepsPending()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        coalescer.Request("a", Ms(0));
        coalescer.Request("ab", Ms(100));

        // A forced push that started before "ab" was requested must not swallow it.
        coalescer.MarkPushed("a", Ms(50));

        // The forced push restarts the throttle window, so "ab" is due 350 ms later.
        Assert.Null(coalescer.TakeDue(Ms(399)));
        Assert.Equal("ab", coalescer.TakeDue(Ms(400)));
    }

    [Fact]
    public void ForcedPush_SupersedesPendingRequestedBeforeIt()
    {
        var coalescer = new ChartUpdateCoalescer(Interval);

        coalescer.Request("a", Ms(0));
        coalescer.Request("ab", Ms(100));
        coalescer.MarkPushed("ab", Ms(150));

        Assert.Null(coalescer.TakeDue(Ms(1000)));
    }

    [Fact]
    public void NonPositiveInterval_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChartUpdateCoalescer(TimeSpan.Zero));
    }
}
