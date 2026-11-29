namespace WindowThumbWall;

internal sealed record NormalizedRect
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    internal static NormalizedRect? Normalize(NormalizedRect? value)
    {
        if (value is null || !double.IsFinite(value.X) || !double.IsFinite(value.Y) ||
            !double.IsFinite(value.Width) || !double.IsFinite(value.Height) ||
            value.Width <= 0 || value.Height <= 0)
            return null;

        double x = Math.Clamp(value.X, 0, 1);
        double y = Math.Clamp(value.Y, 0, 1);
        double width = Math.Min(value.Width, 1 - x);
        double height = Math.Min(value.Height, 1 - y);
        return width > 0 && height > 0 ? new NormalizedRect { X = x, Y = y, Width = width, Height = height } : null;
    }
}
