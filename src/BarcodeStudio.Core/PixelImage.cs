namespace BarcodeStudio.Core;

/// <summary>An image as plain RGB bytes, so this library does not depend on a drawing framework.</summary>
public sealed class PixelImage
{
    public PixelImage(int width, int height, byte[] rgb)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentNullException.ThrowIfNull(rgb);
        if (rgb.LongLength != 3L * width * height)
        {
            throw new ArgumentException("The number of bytes does not match the size.", nameof(rgb));
        }
        Width = width;
        Height = height;
        Rgb = rgb;
    }

    public int Width { get; }

    public int Height { get; }

    internal byte[] Rgb { get; }

    /// <summary>Returns a copy of the pixels: red, green, blue, row by row.</summary>
    public byte[] ToRgbBytes() => (byte[])Rgb.Clone();

    /// <summary>Cuts out a rectangle. Parts outside the image are left out.</summary>
    public PixelImage Crop(Box box)
    {
        int left = Math.Clamp((int)Math.Floor(box.Left), 0, Width - 1);
        int top = Math.Clamp((int)Math.Floor(box.Top), 0, Height - 1);
        int right = Math.Clamp((int)Math.Ceiling(box.Right), left + 1, Width);
        int bottom = Math.Clamp((int)Math.Ceiling(box.Bottom), top + 1, Height);
        int stride = (right - left) * 3;
        byte[] result = new byte[stride * (bottom - top)];
        for (int y = top; y < bottom; y++)
        {
            Array.Copy(Rgb, ((y * Width) + left) * 3, result, (y - top) * stride, stride);
        }
        return new PixelImage(right - left, bottom - top, result);
    }

    /// <summary>Changes the size. When shrinking, all source pixels count, so thin bars do not vanish.</summary>
    public PixelImage Resize(int width, int height)
    {
        (int[] startsX, float[][] weightsX) = Weights(Width, width);
        (int[] startsY, float[][] weightsY) = Weights(Height, height);
        float[] rows = new float[3 * width * Height];
        Parallel.For(0, Height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                float[] weights = weightsX[x];
                int source = ((y * Width) + startsX[x]) * 3;
                float r = 0, g = 0, b = 0;
                foreach (float weight in weights)
                {
                    r += weight * Rgb[source++];
                    g += weight * Rgb[source++];
                    b += weight * Rgb[source++];
                }
                int target = ((y * width) + x) * 3;
                rows[target] = r;
                rows[target + 1] = g;
                rows[target + 2] = b;
            }
        });
        byte[] result = new byte[3 * width * height];
        Parallel.For(0, height, y =>
        {
            float[] weights = weightsY[y];
            for (int i = 0; i < width * 3; i++)
            {
                float sum = 0;
                for (int k = 0; k < weights.Length; k++)
                {
                    sum += weights[k] * rows[((startsY[y] + k) * width * 3) + i];
                }
                result[(y * width * 3) + i] = (byte)Math.Clamp(sum + 0.5f, 0, 255);
            }
        });
        return new PixelImage(width, height, result);
    }

    private static (int[] Starts, float[][] Weights) Weights(int from, int to)
    {
        double scale = (double)from / to;
        double reach = Math.Max(1, scale);
        int[] starts = new int[to];
        float[][] weights = new float[to][];
        for (int i = 0; i < to; i++)
        {
            double center = (i + 0.5) * scale;
            int first = Math.Max(0, (int)Math.Ceiling(center - reach - 0.5));
            int last = Math.Min(from - 1, (int)Math.Floor(center + reach - 0.5));
            float[] row = new float[last - first + 1];
            for (int k = 0; k < row.Length; k++)
            {
                row[k] = (float)Math.Max(0, 1 - (Math.Abs(first + k + 0.5 - center) / reach));
            }
            float sum = row.Sum();
            for (int k = 0; k < row.Length; k++)
            {
                row[k] /= sum;
            }
            starts[i] = first;
            weights[i] = row;
        }
        return (starts, weights);
    }

    /// <summary>
    /// Returns a gray copy in which every pixel is compared with the average around it. This removes
    /// shadows, glare and darkness, and makes faint codes strong.
    /// </summary>
    public PixelImage EvenLight()
    {
        const int Reach = 32;
        const double Strength = 3;
        double[] sums = new double[(Width + 1) * (Height + 1)];
        double[] gray = new double[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            double row = 0;
            for (int x = 0; x < Width; x++)
            {
                int i = (y * Width) + x;
                gray[i] = (0.299 * Rgb[i * 3]) + (0.587 * Rgb[(i * 3) + 1]) + (0.114 * Rgb[(i * 3) + 2]);
                row += gray[i];
                sums[((y + 1) * (Width + 1)) + x + 1] = sums[(y * (Width + 1)) + x + 1] + row;
            }
        }
        byte[] result = new byte[Rgb.Length];
        Parallel.For(0, Height, y =>
        {
            int top = Math.Max(0, y - Reach), bottom = Math.Min(Height, y + Reach + 1);
            for (int x = 0; x < Width; x++)
            {
                int left = Math.Max(0, x - Reach), right = Math.Min(Width, x + Reach + 1);
                double sum = sums[(bottom * (Width + 1)) + right] - sums[(top * (Width + 1)) + right]
                    - sums[(bottom * (Width + 1)) + left] + sums[(top * (Width + 1)) + left];
                double average = sum / ((right - left) * (bottom - top));
                int i = (y * Width) + x;
                byte value = (byte)Math.Clamp(((gray[i] - average) * Strength) + 127, 0, 255);
                result[i * 3] = result[(i * 3) + 1] = result[(i * 3) + 2] = value;
            }
        });
        return new PixelImage(Width, Height, result);
    }

    /// <summary>
    /// Returns a gray copy with crisper edges by an unsharp mask: every pixel is pushed away from the
    /// average of its small neighbourhood. This restores the bar edges that blur softened, so a code
    /// from a slightly out-of-focus photo can be read. Faint detail that is already gone cannot return.
    /// </summary>
    public PixelImage Sharpen()
    {
        const int Reach = 2;
        const double Amount = 1.5;
        double[] sums = new double[(Width + 1) * (Height + 1)];
        double[] gray = new double[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            double row = 0;
            for (int x = 0; x < Width; x++)
            {
                int i = (y * Width) + x;
                gray[i] = (0.299 * Rgb[i * 3]) + (0.587 * Rgb[(i * 3) + 1]) + (0.114 * Rgb[(i * 3) + 2]);
                row += gray[i];
                sums[((y + 1) * (Width + 1)) + x + 1] = sums[(y * (Width + 1)) + x + 1] + row;
            }
        }
        byte[] result = new byte[Rgb.Length];
        Parallel.For(0, Height, y =>
        {
            int top = Math.Max(0, y - Reach), bottom = Math.Min(Height, y + Reach + 1);
            for (int x = 0; x < Width; x++)
            {
                int left = Math.Max(0, x - Reach), right = Math.Min(Width, x + Reach + 1);
                double sum = sums[(bottom * (Width + 1)) + right] - sums[(top * (Width + 1)) + right]
                    - sums[(bottom * (Width + 1)) + left] + sums[(top * (Width + 1)) + left];
                double average = sum / ((right - left) * (bottom - top));
                int i = (y * Width) + x;
                byte value = (byte)Math.Clamp(gray[i] + (Amount * (gray[i] - average)), 0, 255);
                result[i * 3] = result[(i * 3) + 1] = result[(i * 3) + 2] = value;
            }
        });
        return new PixelImage(Width, Height, result);
    }

    /// <summary>Turns the image by any angle on a white background large enough to hold it.</summary>
    public PixelImage Rotate(double degrees)
    {
        double radians = degrees * Math.PI / 180;
        double cos = Math.Cos(radians), sin = Math.Sin(radians);
        int width = (int)Math.Ceiling((Width * Math.Abs(cos)) + (Height * Math.Abs(sin)) - 1e-6);
        int height = (int)Math.Ceiling((Width * Math.Abs(sin)) + (Height * Math.Abs(cos)) - 1e-6);
        byte[] result = new byte[3 * width * height];
        Array.Fill(result, (byte)255);
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                double dx = x + 0.5 - (width / 2.0), dy = y + 0.5 - (height / 2.0);
                double sourceX = (dx * cos) + (dy * sin) + (Width / 2.0) - 0.5;
                double sourceY = (dy * cos) - (dx * sin) + (Height / 2.0) - 0.5;
                if (sourceX <= -0.5 || sourceY <= -0.5 || sourceX >= Width - 0.5 || sourceY >= Height - 0.5)
                {
                    continue;
                }
                int x0 = (int)Math.Floor(sourceX), y0 = (int)Math.Floor(sourceY);
                double fx = sourceX - x0, fy = sourceY - y0;
                int left = Math.Max(x0, 0), right = Math.Min(x0 + 1, Width - 1);
                int top = Math.Max(y0, 0), bottom = Math.Min(y0 + 1, Height - 1);
                for (int c = 0; c < 3; c++)
                {
                    double upper = (Rgb[(((top * Width) + left) * 3) + c] * (1 - fx)) + (Rgb[(((top * Width) + right) * 3) + c] * fx);
                    double lower = (Rgb[(((bottom * Width) + left) * 3) + c] * (1 - fx)) + (Rgb[(((bottom * Width) + right) * 3) + c] * fx);
                    result[(((y * width) + x) * 3) + c] = (byte)((upper * (1 - fy)) + (lower * fy) + 0.5);
                }
            }
        });
        return new PixelImage(width, height, result);
    }
}
