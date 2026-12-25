using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace BarcodeStudio.Core;

/// <summary>A place in an image that looks like a code. It has not been read yet.</summary>
public readonly record struct Detection(Box Box, bool IsQr, double Score);

/// <summary>Finds barcodes and QR codes with the trained model.</summary>
public sealed class CodeDetector : IDisposable
{
    public const string ModelFileName = "code-detector.onnx";

    /// <summary>The same value the training report uses for its recall and precision.</summary>
    public const double DefaultMinimumScore = 0.4;

    private readonly InferenceSession session;
    private readonly string[] classes;
    private readonly int inputSize;

    public CodeDetector(string modelPath)
    {
        session = new InferenceSession(modelPath);
        classes = JsonSerializer.Deserialize<string[]>(session.ModelMetadata.CustomMetadataMap["classes"]) ?? [];
        inputSize = session.InputMetadata["image"].Dimensions[^1];
    }

    /// <summary>Loads the model that is installed next to the program.</summary>
    public static CodeDetector LoadDefault() => new(Path.Combine(AppContext.BaseDirectory, ModelFileName));

    public IReadOnlyList<Detection> Detect(PixelImage image, double minimumScore = DefaultMinimumScore)
    {
        ArgumentNullException.ThrowIfNull(image);
        byte[] pixels = image.Resize(inputSize, inputSize).Rgb;
        float[] input = new float[3 * inputSize * inputSize];
        for (int i = 0; i < inputSize * inputSize; i++)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                input[(channel * inputSize * inputSize) + i] = pixels[(i * 3) + channel] / 255f;
            }
        }

        var tensor = new DenseTensor<float>(input, [3, inputSize, inputSize]);
        using var output = session.Run([NamedOnnxValue.CreateFromTensor("image", tensor)], ["boxes", "labels", "scores"]);
        float[] boxes = [.. output[0].AsTensor<float>()];
        long[] labels = [.. output[1].AsTensor<long>()];
        float[] scores = [.. output[2].AsTensor<float>()];

        double scaleX = (double)image.Width / inputSize, scaleY = (double)image.Height / inputSize;
        var found = new List<Detection>();
        for (int i = 0; i < scores.Length; i++)
        {
            if (scores[i] >= minimumScore)
            {
                var box = new Box(boxes[i * 4] * scaleX, boxes[(i * 4) + 1] * scaleY, boxes[(i * 4) + 2] * scaleX, boxes[(i * 4) + 3] * scaleY);
                found.Add(new Detection(box, classes[labels[i] - 1] == "qr", scores[i]));
            }
        }
        return found;
    }

    public void Dispose() => session.Dispose();
}
