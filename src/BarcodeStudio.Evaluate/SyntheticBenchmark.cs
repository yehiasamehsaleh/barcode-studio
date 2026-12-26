namespace BarcodeStudio.Evaluate;

using System.Globalization;
using BarcodeStudio.Core;

/// <summary>
/// Measures the reader on generated codes whose text is known, so a wrong read can be told apart from a
/// correct one, which the folder mode cannot do. Each code is placed on a textured, unevenly lit
/// background and degraded like a real phone photo (gaussian blur, perspective tilt, a smaller code in
/// the frame, sensor noise), then counted as correct, wrong or missed. The draw is fixed by a seed, so
/// the result is a stable regression check for a reader change. It does not replace real photos: it
/// shows how a change moves the read rate and, above all, the wrong-read count.
/// </summary>
internal static class SyntheticBenchmark
{
    private const int Seed = 20260613;

    public static int Run()
    {
        (CodeKind Kind, string Text, int Scale)[] codes =
        [
            (CodeKind.Qr, "https://example.com/p", 6), (CodeKind.Qr, "HELLO-WORLD-2026", 6), (CodeKind.Qr, "ABC123-456-789", 6),
            (CodeKind.Ean13, "590123412345", 3), (CodeKind.Ean13, "400300203334", 3), (CodeKind.Ean13, "978014300723", 3),
            (CodeKind.UpcA, "03600029145", 3), (CodeKind.UpcA, "01234567890", 3), (CodeKind.UpcA, "12345678901", 3),
            (CodeKind.Code128, "ABC-123", 3), (CodeKind.Code128, "SHIP2026XY", 3), (CodeKind.Code128, "INV-0098761", 3),
        ];

        Random rng = new(Seed);
        (string Name, Func<PixelImage, PixelImage> Make)[] degradations =
        [
            ("scene", code => Scene(code, rng)),
            ("gblur1.0", code => Blur(Scene(code, rng), 1.0)),
            ("gblur1.8", code => Blur(Scene(code, rng), 1.8)),
            ("gblur2.6", code => Blur(Scene(code, rng), 2.6)),
            ("persp", code => Perspective(Scene(code, rng), 0.10, rng)),
            ("persp+gblur1.8", code => Blur(Perspective(Scene(code, rng), 0.10, rng), 1.8)),
            ("small", code => Scene(Shrink(code, 0.55), rng)),
            ("small+gblur1.0", code => Blur(Scene(Shrink(code, 0.55), rng), 1.0)),
            ("lowlight+gblur1.0", code => Blur(Light(Scene(code, rng), rng), 1.0)),
            ("noise+gblur1.0", code => Blur(Noise(Scene(code, rng), 14, rng), 1.0)),
        ];

        using CodeDetector detector = CodeDetector.LoadDefault();
        Dictionary<string, int[]> tally = degradations.ToDictionary(item => item.Name, _ => new int[3]);
        List<string> wrongReads = [];
        int total = 0;

        foreach ((CodeKind kind, string text, int scale) in codes)
        {
            GeneratedCode generated;
            try
            {
                generated = CodeGenerator.Create(kind, text);
            }
            catch (InvalidCodeTextException error)
            {
                Console.Error.WriteLine($"skip {kind} {text}: {error.Message}");
                continue;
            }

            string known = generated.Text;
            PixelImage clean = generated.ToImage(scale);
            foreach ((string name, Func<PixelImage, PixelImage> make) in degradations)
            {
                string[] reads = [.. new CodeReader(detector).Read(make(clean))
                    .Where(found => found.Text is not null).Select(found => found.Text!).Distinct()];
                int bucket = reads.Length == 0 ? Missed : (reads is [string only] && only == known) ? Correct : Wrong;
                if (bucket == Wrong)
                {
                    wrongReads.Add($"{kind} {name}: wanted [{known}] got [{string.Join(",", reads)}]");
                }

                tally[name][bucket]++;
                total++;
            }

            Console.Error.WriteLine($"done {kind} {text}");
        }

        Report(degradations, tally, wrongReads, total);
        return wrongReads.Count == 0 ? 0 : 1;
    }

    private const int Correct = 0;
    private const int Wrong = 1;
    private const int Missed = 2;

    private static void Report(
        (string Name, Func<PixelImage, PixelImage> Make)[] degradations,
        Dictionary<string, int[]> tally,
        List<string> wrongReads,
        int total)
    {
        Console.WriteLine();
        Console.WriteLine($"{"degradation",-18} {"n",3} {"correct",8} {"wrong",6} {"missed",7}");
        Console.WriteLine(new string('-', 48));
        int[] all = new int[3];
        int[] blurred = new int[3];
        foreach ((string name, _) in degradations)
        {
            int[] counts = tally[name];
            int n = counts[Correct] + counts[Wrong] + counts[Missed];
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name,-18} {n,3} {counts[Correct],8} {counts[Wrong],6} {counts[Missed],7}"));
            for (int i = 0; i < 3; i++)
            {
                all[i] += counts[i];
                if (name.Contains("blur", StringComparison.Ordinal))
                {
                    blurred[i] += counts[i];
                }
            }
        }

        int blurredTotal = blurred[Correct] + blurred[Wrong] + blurred[Missed];
        Console.WriteLine(new string('-', 48));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{"BLURRED subtotal",-18} {blurredTotal,3} {blurred[Correct],8} {blurred[Wrong],6} {blurred[Missed],7}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{"TOTAL",-18} {total,3} {all[Correct],8} {all[Wrong],6} {all[Missed],7}"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"read rate {100.0 * all[Correct] / total:F1}%, wrong {all[Wrong]}, blurred read rate {100.0 * blurred[Correct] / Math.Max(1, blurredTotal):F1}%"));
        if (wrongReads.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("wrong reads:");
            wrongReads.ForEach(Console.WriteLine);
        }
    }

    private static PixelImage Shrink(PixelImage image, double factor) =>
        image.Resize(Math.Max(1, (int)(image.Width * factor)), Math.Max(1, (int)(image.Height * factor)));

    // Places the code on a larger mid-gray background with a faint diagonal gradient and fine noise, so a
    // global threshold cannot trivially split code from background, as in a real photo.
    private static PixelImage Scene(PixelImage code, Random rng)
    {
        int margin = Math.Max(24, (int)(0.35 * Math.Max(code.Width, code.Height)));
        int width = code.Width + (2 * margin);
        int height = code.Height + (2 * margin);
        byte[] background = new byte[3 * width * height];
        double baseLevel = 150 + (rng.NextDouble() * 40);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double level = baseLevel + (25.0 * (x + y) / (width + height)) + (Gaussian(rng) * 6);
                byte value = (byte)Math.Clamp(level, 0, 255);
                int offset = ((y * width) + x) * 3;
                background[offset] = background[offset + 1] = background[offset + 2] = value;
            }
        }

        byte[] pixels = code.ToRgbBytes();
        for (int y = 0; y < code.Height; y++)
        {
            Array.Copy(pixels, y * code.Width * 3, background, (((y + margin) * width) + margin) * 3, code.Width * 3);
        }

        return new PixelImage(width, height, background);
    }

    // Separable gaussian blur, the soft blur of an out-of-focus lens rather than a hard box blur.
    private static PixelImage Blur(PixelImage image, double sigma)
    {
        int reach = Math.Max(1, (int)Math.Ceiling(3 * sigma));
        double[] kernel = new double[(2 * reach) + 1];
        double sum = 0;
        for (int i = -reach; i <= reach; i++)
        {
            kernel[i + reach] = Math.Exp(-(i * i) / (2 * sigma * sigma));
            sum += kernel[i + reach];
        }

        for (int i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= sum;
        }

        int width = image.Width;
        int height = image.Height;
        byte[] source = image.ToRgbBytes();
        byte[] middle = new byte[source.Length];
        byte[] result = new byte[source.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    double value = 0;
                    for (int i = -reach; i <= reach; i++)
                    {
                        int xx = Math.Clamp(x + i, 0, width - 1);
                        value += kernel[i + reach] * source[(((y * width) + xx) * 3) + channel];
                    }

                    middle[(((y * width) + x) * 3) + channel] = (byte)Math.Round(value);
                }
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    double value = 0;
                    for (int i = -reach; i <= reach; i++)
                    {
                        int yy = Math.Clamp(y + i, 0, height - 1);
                        value += kernel[i + reach] * middle[(((yy * width) + x) * 3) + channel];
                    }

                    result[(((y * width) + x) * 3) + channel] = (byte)Math.Round(value);
                }
            }
        }

        return new PixelImage(width, height, result);
    }

    private static PixelImage Noise(PixelImage image, double sigma, Random rng)
    {
        byte[] source = image.ToRgbBytes();
        byte[] result = new byte[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            result[i] = (byte)Math.Clamp(source[i] + (sigma * Gaussian(rng)), 0, 255);
        }

        return new PixelImage(image.Width, image.Height, result);
    }

    // A smooth brightness gradient plus a soft bright spot, the uneven light of a hand-held photo.
    private static PixelImage Light(PixelImage image, Random rng)
    {
        int width = image.Width;
        int height = image.Height;
        double spotX = rng.NextDouble() * width;
        double spotY = rng.NextDouble() * height;
        double radius = 0.6 * Math.Max(width, height);
        byte[] source = image.ToRgbBytes();
        byte[] result = new byte[source.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double gradient = 0.65 + (0.5 * x / width);
                double distance = Math.Sqrt(((x - spotX) * (x - spotX)) + ((y - spotY) * (y - spotY)));
                double spot = 1 + (0.4 * Math.Max(0, 1 - (distance / radius)));
                double factor = gradient * spot;
                int offset = ((y * width) + x) * 3;
                for (int channel = 0; channel < 3; channel++)
                {
                    result[offset + channel] = (byte)Math.Clamp(source[offset + channel] * factor, 0, 255);
                }
            }
        }

        return new PixelImage(width, height, result);
    }

    // Warps the image as if seen from an angle, by mapping each output pixel through a homography back to
    // the source and sampling. Pixels that fall outside the source are left near-white.
    private static PixelImage Perspective(PixelImage image, double strength, Random rng)
    {
        int width = image.Width;
        int height = image.Height;
        double dx = strength * width;
        double dy = strength * height;
        double[][] corners =
        [
            [rng.NextDouble() * dx, rng.NextDouble() * dy],
            [width - 1 - (rng.NextDouble() * dx), rng.NextDouble() * dy],
            [width - 1 - (rng.NextDouble() * dx), height - 1 - (rng.NextDouble() * dy)],
            [rng.NextDouble() * dx, height - 1 - (rng.NextDouble() * dy)],
        ];
        double[][] square = [[0, 0], [width - 1, 0], [width - 1, height - 1], [0, height - 1]];
        double[] h = Homography(corners, square);

        byte[] source = image.ToRgbBytes();
        byte[] result = new byte[source.Length];
        Array.Fill(result, (byte)245);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double w = (h[6] * x) + (h[7] * y) + 1;
                double fx = ((h[0] * x) + (h[1] * y) + h[2]) / w;
                double fy = ((h[3] * x) + (h[4] * y) + h[5]) / w;
                if (fx < 0 || fy < 0 || fx > width - 1 || fy > height - 1)
                {
                    continue;
                }

                int x0 = (int)fx;
                int y0 = (int)fy;
                int x1 = Math.Min(x0 + 1, width - 1);
                int y1 = Math.Min(y0 + 1, height - 1);
                double ax = fx - x0;
                double ay = fy - y0;
                for (int channel = 0; channel < 3; channel++)
                {
                    double top = (source[(((y0 * width) + x0) * 3) + channel] * (1 - ax)) + (source[(((y0 * width) + x1) * 3) + channel] * ax);
                    double bottom = (source[(((y1 * width) + x0) * 3) + channel] * (1 - ax)) + (source[(((y1 * width) + x1) * 3) + channel] * ax);
                    result[(((y * width) + x) * 3) + channel] = (byte)((top * (1 - ay)) + (bottom * ay));
                }
            }
        }

        return new PixelImage(width, height, result);
    }

    // Solves the 3x3 homography (with the last entry fixed at one) that maps each from[i] to to[i], by
    // Gaussian elimination on the eight-by-nine system the four point pairs define.
    private static double[] Homography(double[][] from, double[][] to)
    {
        double[,] matrix = new double[8, 9];
        for (int i = 0; i < 4; i++)
        {
            double x = from[i][0];
            double y = from[i][1];
            double u = to[i][0];
            double v = to[i][1];
            matrix[2 * i, 0] = x; matrix[2 * i, 1] = y; matrix[2 * i, 2] = 1;
            matrix[2 * i, 6] = -x * u; matrix[2 * i, 7] = -y * u; matrix[2 * i, 8] = u;
            matrix[(2 * i) + 1, 3] = x; matrix[(2 * i) + 1, 4] = y; matrix[(2 * i) + 1, 5] = 1;
            matrix[(2 * i) + 1, 6] = -x * v; matrix[(2 * i) + 1, 7] = -y * v; matrix[(2 * i) + 1, 8] = v;
        }

        for (int column = 0; column < 8; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < 8; row++)
            {
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                {
                    pivot = row;
                }
            }

            for (int c = 0; c < 9; c++)
            {
                (matrix[column, c], matrix[pivot, c]) = (matrix[pivot, c], matrix[column, c]);
            }

            for (int row = 0; row < 8; row++)
            {
                if (row == column)
                {
                    continue;
                }

                double factor = matrix[row, column] / matrix[column, column];
                for (int c = column; c < 9; c++)
                {
                    matrix[row, c] -= factor * matrix[column, c];
                }
            }
        }

        double[] result = new double[8];
        for (int i = 0; i < 8; i++)
        {
            result[i] = matrix[i, 8] / matrix[i, i];
        }

        return result;
    }

    // One sample from a standard normal distribution by the Box-Muller transform.
    private static double Gaussian(Random rng) =>
        Math.Sqrt(-2 * Math.Log(rng.NextDouble() + 1e-12)) * Math.Cos(2 * Math.PI * rng.NextDouble());
}
