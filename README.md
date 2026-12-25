# Barcode Studio

A Windows app that reads and creates QR codes, EAN-13, UPC-A and Code 128. A small model, trained on a Kaggle dataset, helps it find codes that a normal reader misses, such as tilted barcodes and small QR codes.

![Three codes found in one picture](docs/read.png)

## What it does

- **Read:** open, paste or drop an image. Every code found is outlined and listed, and its text can be copied. Codes that are visible but not readable are marked too.
- **Create:** type the text, choose a size, and save a PNG or SVG. Check digits are added or checked for you, and every new code is read back before you can save it.

Everything runs on your computer. Images are not uploaded, and web addresses in codes are never opened. Invisible characters in a code's text are shown, because they can disguise an address.

![Creating a barcode](docs/create.png)

## Run it

You need Windows 10 or 11 and the .NET 10 SDK.

```
dotnet run --project src/BarcodeStudio.App -c Release
```

## How much the model helps

The model finds where a code is. ZXing.Net then reads the enlarged and straightened part of the image. This table compares ZXing.Net alone with both together, on 142 photos that were not used for training. Both versions also try an enlarged copy of small photos.

| Photos with at least one code read | ZXing.Net alone | With the model |
| --- | --- | --- |
| 67 barcode photos | 32 | 39 |
| 75 QR code photos | 17 | 38 |

Reading took 171 ms per photo on average without the model and 368 ms with it, on one desktop computer without using the graphics card.

Many of these photos are blurred, damaged, very dark or have strong glare on purpose, so clear photos should do better.

How well the model finds codes in the same test photos:

| | Average precision (AP50) | Found | Correct when it reports one |
| --- | --- | --- | --- |
| Barcodes (79) | 0.886 | 87% | 100% |
| QR codes, photos with at most 10 codes (121) | 0.724 | 67% | 93% |
| QR codes, all test photos (540) | 0.182 | 15% | 84% |

The last row is low because seven photos hold about 60 tiny codes each, and the model misses most of them. It is not suited to sheets full of small codes.

All values are in `model/metrics.json`. This is one training run on a small dataset, so expect other results on other photos.

### Keeping the test honest

Many photos in the dataset show the same object. A simple random split puts near-copies in both the training and the test photos, which makes the result look better than it is. `training/prepare.py` therefore groups photos that contain the same code or look alike, and keeps each group in one set. A few dark photos of one scene may still be shared.

## Train the model again

Download [Barcode & QR Codes](https://www.kaggle.com/datasets/jonathanimmanuel/barcode-and-qr) (237 MB, CC BY 4.0) and unpack it. Then:

```
pip install -r training/requirements.txt
python training/prepare.py DATASET_FOLDER split.json
python training/train.py DATASET_FOLDER split.json model
dotnet run --project src/BarcodeStudio.Evaluate -c Release -- DATASET_FOLDER split.json
```

Training took 17 minutes on an NVIDIA RTX 2060.

## Tests

```
dotnet run --project tests/BarcodeStudio.Tests
```

## Limits

- No webcam. It reads image files and the clipboard.
- Other kinds of codes, such as Data Matrix, PDF417 and EAN-8, are not supported.

## Licence

The code is under the MIT licence. The dataset and libraries have their own licences, listed in [THIRD-PARTY.md](THIRD-PARTY.md).
