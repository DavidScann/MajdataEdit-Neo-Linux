using MajdataEdit_Neo.Controls;

namespace MajdataEdit_Neo.Tests;

public class SimaiVisualizerControlTests
{
    [Fact]
    public void Stride_IsOne_WhenPointsFitInWidget()
    {
        Assert.Equal(1, SimaiVisualizerControl.ComputeWaveStride(1500, 1000));
        Assert.Equal(1, SimaiVisualizerControl.ComputeWaveStride(2000, 1000));
    }

    [Fact]
    public void Stride_CapsPointsAtTwoPerPixel()
    {
        const double width = 1000;
        foreach (var visible in new[] { 5000, 20000, 176000, 1000000 })
        {
            var stride = SimaiVisualizerControl.ComputeWaveStride(visible, width);
            Assert.True(stride >= 1);
            Assert.True((visible + stride - 1) / stride <= width * 2);
        }
    }

    [Fact]
    public void Stride_HandlesDegenerateInput()
    {
        Assert.Equal(1, SimaiVisualizerControl.ComputeWaveStride(0, 1000));
        Assert.Equal(1, SimaiVisualizerControl.ComputeWaveStride(-5, 1000));
        Assert.Equal(1, SimaiVisualizerControl.ComputeWaveStride(100, 0));
    }
}
