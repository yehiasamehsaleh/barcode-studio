// Compares reading with and without the trained model on photos the model has never seen.
// Usage: dotnet run --project src/BarcodeStudio.Evaluate -c Release -- DATASET_FOLDER split.json [results.json]
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using BarcodeStudio.App;
using BarcodeStudio.Core;

if (args.Length is not (2 or 3))
{
    Console.Error.WriteLine("Usage: DATASET_FOLDER split.json [results.json]");
    return 2;
}

using JsonDocument split = JsonDocument.Parse(File.ReadAllText(args[1]));
var photos = split.RootElement.GetProperty("test").EnumerateArray().Select(entry => (
    File: entry.GetProperty("file").GetString()!,
    Objects: entry.GetProperty("objects").EnumerateArray().Select(o => (
        IsQr: o.GetProperty("label").GetString() == "qr",
        Box: ToBox([.. o.GetProperty("box").EnumerateArray().Select(v => v.GetDouble())]))).ToList())).ToList();

using CodeDetector detector = CodeDetector.LoadDefault();
var rows = new List<object>();
var totals = new Dictionary<string, (int Objects, int Without, int With, int Photos, int PhotosWithout, int PhotosWith)>();
double timeWithout = 0, timeWith = 0;
var outside = new List<string>();

foreach (var photo in photos)
{
    using FileStream stream = File.OpenRead(Path.Combine(args[0], photo.File));
    PixelImage image = ImageFiles.ToPixels(ImageFiles.Load(stream));
    var watch = Stopwatch.StartNew();
    IReadOnlyList<FoundCode> without = new CodeReader(null).Read(image);
    timeWithout += watch.Elapsed.TotalSeconds;
    watch.Restart();
    IReadOnlyList<FoundCode> with = new CodeReader(detector).Read(image);
    timeWith += watch.Elapsed.TotalSeconds;

    string kind = photo.Objects[0].IsQr ? "QR photos" : "barcode photos";
    int readWithout = CountRead(photo.Objects, without), readWith = CountRead(photo.Objects, with);
    var t = totals.GetValueOrDefault(kind);
    totals[kind] = (t.Objects + photo.Objects.Count, t.Without + readWithout, t.With + readWith,
        t.Photos + 1, t.PhotosWithout + (readWithout > 0 ? 1 : 0), t.PhotosWith + (readWith > 0 ? 1 : 0));
    outside.AddRange(with.Where(code => code.Text is not null && !photo.Objects.Any(o => Inside(o, code))).Select(code => $"{photo.File}: {code.Kind} {code.Text}"));
    rows.Add(new { photo.File, Labelled = photo.Objects.Count, Without = Texts(without), With = Texts(with) });
}

foreach ((string kind, var t) in totals)
{
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"{kind,-15} {t.Photos,3} photos with a code read: {t.PhotosWithout,3} -> {t.PhotosWith,3}   codes read: {t.Without,3} -> {t.With,3} of {t.Objects}"));
}
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"average time per photo: {timeWithout / photos.Count * 1000:F0} ms -> {timeWith / photos.Count * 1000:F0} ms"));
Console.WriteLine($"codes read outside every labelled box: {outside.Count}");
outside.ForEach(line => Console.WriteLine("  " + line));
if (args.Length == 3)
{
    File.WriteAllText(args[2], JsonSerializer.Serialize(rows));
}
return 0;

static Box ToBox(double[] v) => new(v[0], v[1], v[2], v[3]);

static bool Inside((bool IsQr, Box Box) labelled, FoundCode code) =>
    labelled.IsQr == (code.Kind == CodeKind.Qr)
    && labelled.Box.Grow(5).Contains((code.Box.Left + code.Box.Right) / 2, (code.Box.Top + code.Box.Bottom) / 2);

// Each labelled code counts at most once.
static int CountRead(List<(bool IsQr, Box Box)> labelled, IReadOnlyList<FoundCode> found) =>
    labelled.Count(o => found.Any(code => code.Text is not null && Inside(o, code)));

static IEnumerable<string> Texts(IReadOnlyList<FoundCode> found) => found.Where(code => code.Text is not null).Select(code => $"{code.Kind}:{code.Text}");
