using System.Windows;

namespace WindowThumbWall;

internal static class CropSelectionMapper
{
    // Input and output are device pixels.
    internal static Rect GetImageBounds(Size view, Size source, bool capAtNativeSize)
    {
        if (!IsUsable(view) || !IsUsable(source))
            return Rect.Empty;

        double scale = Math.Min(view.Width / source.Width, view.Height / source.Height);
        if (capAtNativeSize)
            scale = Math.Min(scale, 1);

        double width = Math.Clamp(Math.Round(source.Width * scale), 1, Math.Floor(view.Width));
        double height = Math.Clamp(Math.Round(source.Height * scale), 1, Math.Floor(view.Height));
        return new Rect(Math.Floor((view.Width - width) / 2), Math.Floor((view.Height - height) / 2), width, height);
    }

    internal static NativeMethods.RECT ToSourceRect(NormalizedRect? crop, int width, int height)
    {
        if (crop is null)
            return new NativeMethods.RECT { Right = width, Bottom = height };

        int left = Math.Clamp((int)Math.Floor(SnapPixel(crop.X * width)), 0, width - 1);
        int top = Math.Clamp((int)Math.Floor(SnapPixel(crop.Y * height)), 0, height - 1);
        return new NativeMethods.RECT
        {
            Left = left,
            Top = top,
            Right = Math.Clamp((int)Math.Ceiling(SnapPixel((crop.X + crop.Width) * width)), left + 1, width),
            Bottom = Math.Clamp((int)Math.Ceiling(SnapPixel((crop.Y + crop.Height) * height)), top + 1, height)
        };
    }

    internal static NormalizedRect? MapSelection(Point start, Point end, Rect imageBounds)
    {
        if (imageBounds.IsEmpty || !IsUsable(imageBounds.Size) ||
            !double.IsFinite(start.X) || !double.IsFinite(start.Y) ||
            !double.IsFinite(end.X) || !double.IsFinite(end.Y))
            return null;

        var selected = new Rect(start, end);
        selected.Intersect(imageBounds);
        if (selected.IsEmpty || selected.Width < 1 || selected.Height < 1)
            return null;

        return NormalizedRect.Normalize(new NormalizedRect
        {
            X = (selected.Left - imageBounds.Left) / imageBounds.Width,
            Y = (selected.Top - imageBounds.Top) / imageBounds.Height,
            Width = selected.Width / imageBounds.Width,
            Height = selected.Height / imageBounds.Height
        });
    }

    private static bool IsUsable(Size size) => double.IsFinite(size.Width) && double.IsFinite(size.Height) &&
        size.Width >= 1 && size.Height >= 1;

    // Do not let floating-point roundoff expand a selection exactly on a source-pixel edge.
    private static double SnapPixel(double value)
    {
        double nearest = Math.Round(value);
        return Math.Abs(value - nearest) <= 4 * (Math.BitIncrement(value) - value) ? nearest : value;
    }
}
