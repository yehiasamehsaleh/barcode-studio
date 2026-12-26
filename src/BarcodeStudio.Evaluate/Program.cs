// Counts how many photos in a folder have at least one code the app can read, or with --synthetic
// measures correctness on generated codes whose text is known.
// Usage: dotnet run --project src/BarcodeStudio.Evaluate -c Release -- FOLDER [EVERY_NTH_TO_SKIP]
//    or: dotnet run --project src/BarcodeStudio.Evaluate -c Release -- --synthetic
using System.Globalization;
using System.IO;
using BarcodeStudio.App;
using BarcodeStudio.Core;
using BarcodeStudio.Evaluate;

if (args is ["--synthetic"])
{
    return SyntheticBenchmark.Run();
}

if (args.Length is not (1 or 2) || !Directory.Exists(args[0]) || (args.Length == 2 && !(int.TryParse(args[1], out int n) && n > 1)))
{
    Console.Error.WriteLine("Usage: FOLDER [EVERY_NTH_TO_SKIP]  (or --synthetic)");
    return 2;
}

int skip = args.Length == 2 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 0;
string[] kinds = [".jpg", ".jpeg", ".png"];
string[] files = [.. Directory.EnumerateFiles(args[0], "*", SearchOption.AllDirectories)
    .Where(file => kinds.Contains(Path.GetExtension(file).ToLowerInvariant()))
    .OrderBy(Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
    .Where((_, i) => skip == 0 || i % skip != 0)];
if (files.Length == 0)
{
    Console.Error.WriteLine($"No photos in {args[0]}");
    return 1;
}

using CodeDetector detector = CodeDetector.LoadDefault();
int read = 0, failed = 0;
foreach (string file in files)
{
    try
    {
        using FileStream stream = File.OpenRead(file);
        string[] texts = [.. new CodeReader(detector).Read(ImageFiles.ToPixels(ImageFiles.Load(stream)))
            .Where(code => code.Text is not null).Select(code => $"{code.Kind} {code.Text}")];
        read += texts.Length > 0 ? 1 : 0;
        Console.WriteLine($"{Path.GetFileName(file)}: {(texts.Length > 0 ? string.Join(" | ", texts).ReplaceLineEndings(" ") : "not read")}");
    }
    catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException)
    {
        failed++;
        Console.Error.WriteLine($"{file}: could not be opened. {error.Message}");
    }
}
Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{read} of {files.Length} photos read ({100.0 * read / files.Length:F1}%), {failed} could not be opened"));
return failed == 0 ? 0 : 1;
