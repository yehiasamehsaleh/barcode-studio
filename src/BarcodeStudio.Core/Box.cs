namespace BarcodeStudio.Core;

/// <summary>A rectangle in image pixels.</summary>
public readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

    public Box Grow(double amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);
}
