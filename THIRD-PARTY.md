# Third-party work

| What | Used for | Licence |
| --- | --- | --- |
| [Barcode & QR Codes](https://www.kaggle.com/datasets/jonathanimmanuel/barcode-and-qr) by jonathanimmanuel on Kaggle | Training and testing the model | CC BY 4.0 |
| torchvision SSDLite320 MobileNetV3, trained on COCO | Starting point for the model | BSD 3-Clause |
| ZXing.Net | Reading and creating codes | Apache 2.0 |
| ONNX Runtime | Running the model in the app | MIT |

The dataset is not part of this repository. Changes made to it for training: one label typed as `d` is read as `barcode`, and photos are resized, cropped, turned and recoloured at random.

The file names in the dataset suggest that its author combined photos from older public barcode and QR code collections. The dataset page is the only source used here, and its stated licence is the one given above.
