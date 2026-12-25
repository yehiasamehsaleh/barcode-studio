using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace BarcodeStudio.Core;

/// <summary>A place in an image that looks like a code. It has not been read yet.</summary>
public readonly record struct Detection(Box Box, bool IsQr, double Score);

/// <summary>Finds barcodes and QR codes with a YOLOv8 model.</summary>
public sealed class CodeDetector : IDisposable
{
    public const string ModelFileName = "yolov8-codes.onnx";

    /// <summary>From this score on, a place is shown to the user even when it cannot be read.</summary>
    public const double DefaultMinimumScore = 0.4;

    private const int InputSize = 640;
    private const byte PaddingGray = 114;
    private const double SameCodeOverlap = 0.6;

    // The order of the classes in the model: 1d, aztec, datamatrix, pdf417, qrcode.
    private const int BarcodeClass = 0;
    private const int ClassCount = 5;
    private readonly InferenceSession session;

    public CodeDetector(string modelPath)
    {
        session = new InferenceSession(modelPath);
        int[] output = session.OutputMetadata.Values.Single().Dimensions;
        if (output.Length != 3 || output[1] != 4 + ClassCount)
        {
            session.Dispose();
            throw new InvalidDataException($"{modelPath} is not the expected YOLOv8 model.");
        }
    }

    /// <summary>Loads the model that is installed next to the program.</summary>
    public static CodeDetector LoadDefault() => new(Path.Combine(AppContext.BaseDirectory, ModelFileName));

    public IReadOnlyList<Detection> Detect(PixelImage image, double minimumScore = DefaultMinimumScore)
    {
        ArgumentNullException.ThrowIfNull(image);

        // The model expects a square. The photo keeps its proportions and is centred on gray.
        double scale = (double)InputSize / Math.Max(image.Width, image.Height);
        int width = Math.Clamp((int)Math.Round(image.Width * scale), 1, InputSize);
        int height = Math.Clamp((int)Math.Round(image.Height * scale), 1, InputSize);
        int left = (InputSize - width) / 2, top = (InputSize - height) / 2;
        byte[] pixels = image.Resize(width, height).Rgb;
        float[] input = new float[3 * InputSize * InputSize];
        Array.Fill(input, PaddingGray / 255f);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    input[(((channel * InputSize) + y + top) * InputSize) + x + left] = pixels[(((y * width) + x) * 3) + channel] / 255f;
                }
            }
        }

        var tensor = new DenseTensor<float>(input, [1, 3, InputSize, InputSize]);
        using var output = session.Run([NamedOnnxValue.CreateFromTensor(session.InputNames[0], tensor)]);
        Tensor<float> values = output[0].AsTensor<float>();

        var candidates = new List<Detection>();
        for (int i = 0; i < values.Dimensions[2]; i++)
        {
            int best = 0;
            for (int kind = 1; kind < ClassCount; kind++)
            {
                best = values[0, 4 + kind, i] > values[0, 4 + best, i] ? kind : best;
            }
            float score = values[0, 4 + best, i];
            if (score >= minimumScore)
            {
                double x = values[0, 0, i] - left, y = values[0, 1, i] - top;
                double halfWidth = values[0, 2, i] / 2, halfHeight = values[0, 3, i] / 2;
                var box = new Box(x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight).Divide(scale);
                candidates.Add(new Detection(box, best != BarcodeClass, score));
            }
        }
        return KeepBestOfOverlapping(candidates);
    }

    /// <summary>The model reports each code several times. Only the most certain report of each is kept.</summary>
    private static List<Detection> KeepBestOfOverlapping(List<Detection> candidates)
    {
        var kept = new List<Detection>();
        foreach (Detection candidate in candidates.OrderByDescending(candidate => candidate.Score))
        {
            if (!kept.Any(other => other.Box.OverlapShare(candidate.Box) > SameCodeOverlap))
            {
                kept.Add(candidate);
            }
        }
        return kept;
    }

    public void Dispose() => session.Dispose();
}
