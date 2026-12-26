# Barcode Studio

A Windows app that reads and creates barcodes and QR codes. It reads image files and pictures from the clipboard.

![Three codes found in one picture](docs/read.png)

## What it does

- **Read:** open, paste or drop an image. Every code found is outlined and listed, and its text can be copied. Codes that are visible but not readable are marked too.
- **Create:** make a QR code, EAN-13, UPC-A or Code 128, choose a size, and save a PNG or SVG. Check digits are added or checked for you, and every new code is read back before you can save it.

It reads QR Code (also Micro QR and rMQR), Aztec, Data Matrix, PDF417, MaxiCode, EAN-13, EAN-8, UPC-A, Code 128, Code 39, Code 93, Codabar, ITF and GS1 DataBar.

Everything runs on your computer. Images are not uploaded, and web addresses in codes are never opened. Invisible characters in a code's text are shown, because they can disguise an address.

![Creating a barcode](docs/create.png)

## Run it

You need 64-bit Windows 10 or 11 and the .NET 10 SDK.

```
dotnet run --project src/BarcodeStudio.App -c Release
```

## How it reads

1. zxing-cpp searches the whole image in two sizes.
2. A YOLOv8 model finds every place that looks like a code.
3. Each place that is still unread is cut out and tried in several sizes and angles, with evened light, and stretched.
4. OpenCV is asked last, as a second reader.

**It prefers no answer to a wrong one.** A barcode counts only when at least five scan lines give the same number, or when OpenCV reads the same number in two sizes. In a test with tilted barcodes, 10 of 22 results with fewer than four agreeing lines were wrong, and none of 462 results with four or more.

## How well it works

A photo counts as read when at least one code in it was read. The app gets one still photo, unlike a phone, which tries many video pictures until one works.

| Photos | Read |
| --- | --- |
| 625 photos from [Barcode and QR Code Image Dataset](https://www.kaggle.com/datasets/mo7amed/barcode-and-qr-code-image-dataset) | 545 (87.2%) |

What it misses in these photos includes postal barcodes and Code 11, which it does not support, and blurred photos from old cameras.

On 348 of these photos, OpenCV on its own also gave a result. It matched the app's on 343. None of the other five was found to be a mistake of the app. The remaining results were not checked against a second source.

These photos were also used to find and fix mistakes in the app, so other photos can give a different result.

To repeat the count, unpack the dataset and run this. The number 6 leaves out every sixth photo, which was used during development.

```
dotnet run --project src/BarcodeStudio.Evaluate -c Release -- DATASET_FOLDER 6
```

A photo that cannot be read takes several seconds, because everything is tried.

## Tests

```
dotnet run --project tests/BarcodeStudio.Tests
```

## Limits

- No live camera.
- UPC-E is not read, because too many of its results were wrong numbers.
- Very dark, crumpled or strongly tilted codes often stay unread.

## Licence

AGPL-3.0, because the YOLOv8 model is under that licence. See [LICENSE](LICENSE) and [THIRD-PARTY.md](THIRD-PARTY.md).
