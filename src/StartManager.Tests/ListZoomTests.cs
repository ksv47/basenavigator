using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>Ctrl+wheel of the list: the steps and bounds of the original's actFontZoomUp/actFontZoomDown.</summary>
public sealed class ListZoomTests
{
    [Fact]
    public void UpStepsByOneBelowTwelveAndByTwoFromTwelve()
    {
        var size = 10.0;
        var seen = new List<double>();
        for (var i = 0; i < 5; i++) seen.Add(size = ListZoom.Next(size, 1));
        Assert.Equal(new[] { 11.0, 12, 14, 16, 18 }, seen);
        Assert.Equal(20, ListZoom.Next(18, 1));
        Assert.Equal(22, ListZoom.Next(20, 1));
        // The upper bound: no further growth.
        Assert.Equal(22, ListZoom.Next(22, 1));
    }

    [Fact]
    public void DownStepsByOneDownToTwelveAndByTwoAboveIt()
    {
        Assert.Equal(20, ListZoom.Next(22, -1));
        Assert.Equal(18, ListZoom.Next(20, -1));
        Assert.Equal(14, ListZoom.Next(16, -1));
        Assert.Equal(12, ListZoom.Next(14, -1));
        Assert.Equal(11, ListZoom.Next(12, -1));
        Assert.Equal(10, ListZoom.Next(11, -1));
        // The lower bound: the profile does not allow less than 10.
        Assert.Equal(10, ListZoom.Next(10, -1));
    }

    [Fact]
    public void AProfileSizeAboveTheZoomRangeOnlyDecreases()
    {
        // «Стиль» allows up to 24; the original's zoom stops at 22.
        Assert.Equal(24, ListZoom.Next(24, 1));
        Assert.Equal(22, ListZoom.Next(24, -1));
        Assert.Equal(22, ListZoom.Next(22, 1));
    }

    [Fact]
    public void NoDirectionChangesNothing()
    {
        Assert.Equal(15, ListZoom.Next(15, 0));
    }
}
