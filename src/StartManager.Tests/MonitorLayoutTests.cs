using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class MonitorLayoutTests
{
    private static readonly MonitorChoice Primary = new()
    { Name = @"\\.\DISPLAY1", X = 0, Y = 0, Width = 2560, Height = 1440 };
    private static readonly MonitorChoice Left = new()
    { Name = "", X = -1920, Y = 0, Width = 1920, Height = 1080 };

    [Fact]
    public void ASavedMonitorIsFoundByNameWhenItsResolutionChanged()
    {
        var changed = Primary with { Width = 1920, Height = 1080 };
        Assert.Equal(0, MonitorLayout.Match([changed, Left], Primary));
    }

    [Fact]
    public void AnUnnamedMonitorIsFoundByItsBounds()
    {
        var saved = Left with { Name = "" };
        Assert.Equal(1, MonitorLayout.Match([Primary, Left], saved));
    }

    [Fact]
    public void TheBoundsFindAMonitorWithAnotherEmptyName()
    {
        var saved = Left with { Name = "HDMI-1" };
        Assert.Equal(1, MonitorLayout.Match([Primary, Left], saved));
    }

    [Fact]
    public void ANameWinsOverTheBoundsOfAnotherScreen()
    {
        var renamed = Primary with { X = 2560 };
        Assert.Equal(0, MonitorLayout.Match([renamed, Primary], Primary));
    }

    [Fact]
    public void NoChoiceAndNoMatchMeanAutomatic()
    {
        Assert.Equal(-1, MonitorLayout.Match([Primary, Left], null));
        Assert.Equal(-1, MonitorLayout.Match([Primary], Left));
        Assert.Equal(-1, MonitorLayout.Match([], Primary));
    }

    [Theory]
    [InlineData(0, 0, 2560, 1440, 717, 590, 921, 425)]
    [InlineData(-1920, 0, 1920, 1080, 1000, 600, -1460, 240)]
    [InlineData(2560, 100, 1000, 800, 717, 590, 2701, 205)]
    public void TheWindowIsCentredInTheWorkingArea(int workX, int workY, int workWidth, int workHeight,
        int width, int height, int expectedX, int expectedY)
    {
        Assert.Equal((expectedX, expectedY),
            MonitorLayout.Center(workX, workY, workWidth, workHeight, width, height));
    }

    [Fact]
    public void AWindowLargerThanTheAreaKeepsItsTopLeftCorner()
    {
        Assert.Equal((-1920, 0), MonitorLayout.Center(-1920, 0, 1000, 800, 1600, 1200));
    }

    [Fact]
    public void ImpossibleSizesAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MonitorLayout.Center(0, 0, -1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MonitorLayout.Center(0, 0, 0, 0, -1, 0));
        Assert.Throws<ArgumentNullException>(() => MonitorLayout.Match(null!, null));
    }
}
