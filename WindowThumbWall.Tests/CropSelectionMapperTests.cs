using System.Windows;

namespace WindowThumbWall.Tests;

public sealed class CropSelectionMapperTests
{
    [Theory]
    [InlineData(300, 200, 100, 50, true, 100, 75, 100, 50)]
    [InlineData(300, 200, 100, 50, false, 0, 25, 300, 150)]
    [InlineData(301, 201, 600, 300, true, 0, 25, 301, 150)]
    [InlineData(300, 200, 200, 400, true, 100, 0, 100, 200)]
    public void FitsAndCentersInPhysicalPixels(int viewWidth, int viewHeight, int sourceWidth, int sourceHeight,
        bool capAtNativeSize, int left, int top, int width, int height)
    {
        Rect actual = CropSelectionMapper.GetImageBounds(new Size(viewWidth, viewHeight),
            new Size(sourceWidth, sourceHeight), capAtNativeSize);

        Assert.Equal(new Rect(left, top, width, height), actual);
    }

    [Fact]
    public void ClipsReverseDragRelativeToTheActualPreview()
    {
        Rect preview = new(-400, 150, 300, 150);
        NormalizedRect? crop = CropSelectionMapper.MapSelection(new Point(-175, 225), new Point(-450, 90), preview);

        Assert.Equal(new NormalizedRect { Width = .75, Height = .5 }, crop);
    }

    [Fact]
    public void RejectsLetterboxOnlyAndSubpixelDrags()
    {
        Rect preview = new(25, 50, 100, 50);
        Assert.Null(CropSelectionMapper.MapSelection(new Point(25, 10), new Point(75, 49), preview));
        Assert.Null(CropSelectionMapper.MapSelection(new Point(50, 50), new Point(50.5, 90), preview));
        Assert.Null(CropSelectionMapper.MapSelection(new Point(double.NaN, 60), new Point(90, 80), preview));
        Assert.Null(CropSelectionMapper.MapSelection(new Point(50, 50), new Point(90, 80), Rect.Empty));
        Assert.True(CropSelectionMapper.GetImageBounds(new Size(0, 1), new Size(4, 4), true).IsEmpty);
    }

    [Fact]
    public void NormalizedSelectionRoundTripsToSourcePixelsWithoutDrift()
    {
        Rect preview = new(100, 50, 100, 100);
        var crop = CropSelectionMapper.MapSelection(new Point(129, 57), new Point(159, 81), preview);
        var source = CropSelectionMapper.ToSourceRect(crop, 100, 100);

        Assert.Equal((29, 7, 59, 31), (source.Left, source.Top, source.Right, source.Bottom));
    }

    [Fact]
    public void RoundsFractionalSelectionOutwardAndStaysInsideSource()
    {
        var crop = NormalizedRect.Normalize(new NormalizedRect { X = .91, Y = .73, Width = .3, Height = .2 });
        var source = CropSelectionMapper.ToSourceRect(crop, 10, 10);

        Assert.Equal((9, 7, 10, 10), (source.Left, source.Top, source.Right, source.Bottom));
    }

    [Fact]
    public void NoCropReturnsTheEntireSourceAndBadSavedCropsAreRejected()
    {
        var source = CropSelectionMapper.ToSourceRect(null, 155, 71);

        Assert.Equal((0, 0, 155, 71), (source.Left, source.Top, source.Right, source.Bottom));
        Assert.Null(NormalizedRect.Normalize(new NormalizedRect { X = 1, Width = .3, Height = .5 }));
        Assert.Null(NormalizedRect.Normalize(new NormalizedRect { X = double.PositiveInfinity, Width = .3, Height = .5 }));
    }
}
