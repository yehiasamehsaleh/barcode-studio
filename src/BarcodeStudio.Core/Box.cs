namespace BarcodeStudio.Core;

/// <summary>A rectangle in image pixels.</summary>
public readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public double CenterX => (Left + Right) / 2;

    public double CenterY => (Top + Bottom) / 2;

    public bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

    public bool Overlaps(Box other) => Left <= other.Right && other.Left <= Right && Top <= other.Bottom && other.Top <= Bottom;

    /// <summary>The shared area divided by the area both cover together, from 0 to 1.</summary>
    public double OverlapShare(Box other)
    {
        double shared = Math.Max(0, Math.Min(Right, other.Right) - Math.Max(Left, other.Left))
            * Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top));
        double together = (Width * Height) + (other.Width * other.Height) - shared;
        return together > 0 ? shared / together : 0;
    }

    public Box Grow(double amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);

    public Box Divide(double scale) => new(Left / scale, Top / scale, Right / scale, Bottom / scale);
}
