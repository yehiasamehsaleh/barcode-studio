"""Trains a small detector that finds barcodes and QR codes, then exports it to ONNX.

The best epoch is chosen on the validation photos. The test photos are used once, at the end.

Usage: python train.py DATASET_FOLDER split.json OUTPUT_FOLDER [--epochs 40]
"""
import argparse
import json
import math
import random
import sys
import time
from pathlib import Path

import numpy as np
import torch
from PIL import Image
from torch.utils.data import DataLoader, Dataset
from torchvision import tv_tensors
from torchvision.models.detection import SSDLite320_MobileNet_V3_Large_Weights, ssdlite320_mobilenet_v3_large
from torchvision.models.detection.ssdlite import SSDLiteClassificationHead
from torchvision.ops import box_iou
from torchvision.transforms import v2

SEED = 20261225
INPUT_SIZE = 320  # fixed by the model
STORED_SIZE = 640  # photos are kept at this size in memory, which leaves room for cropping
BATCH = 24
LEARNING_RATE = 2e-4
# A few test photos hold about 60 tiny codes each and would decide the result alone, so it is also given without them.
FEW_CODES = 10
SCORE_THRESHOLD = 0.4  # used for the recall and precision figures, and by the app


class Photos(Dataset):
    """Keeps the photos on the training device, so no helper processes with their own copies are needed."""

    def __init__(self, root, entries, classes, transform, device):
        self.transform = transform
        self.items = []
        for entry in entries:
            image = Image.open(root / entry["file"]).convert("RGB")
            if list(image.size) != entry["size"]:
                raise ValueError(f"{entry['file']}: size changed since the split was made")
            scale = min(1, STORED_SIZE / max(image.size))
            size = (round(image.width * scale), round(image.height * scale))
            boxes = torch.tensor([o["box"] for o in entry["objects"]], dtype=torch.float32)
            boxes *= torch.tensor([size[0] / image.width, size[1] / image.height] * 2)
            labels = torch.tensor([classes.index(o["label"]) + 1 for o in entry["objects"]])  # 0 means background
            pixels = torch.from_numpy(np.array(image.resize(size, Image.Resampling.BILINEAR))).permute(2, 0, 1)
            self.items.append((pixels.to(device), boxes, labels))

    def __len__(self):
        return len(self.items)

    def __getitem__(self, index):
        pixels, boxes, labels = self.items[index]
        target = {
            "boxes": tv_tensors.BoundingBoxes(boxes.clone(), format="XYXY", canvas_size=pixels.shape[-2:]),
            "labels": labels.clone(),
        }
        return self.transform(tv_tensors.Image(pixels), target)


def collate(batch):
    return tuple(zip(*batch))


def build_model(classes):
    model = ssdlite320_mobilenet_v3_large(weights=SSDLite320_MobileNet_V3_Large_Weights.COCO_V1)
    channels = [layer[0][0].in_channels for layer in model.head.classification_head.module_list]
    anchors = model.anchor_generator.num_anchors_per_location()
    norm = lambda width: torch.nn.BatchNorm2d(width, eps=0.001, momentum=0.03)
    model.head.classification_head = SSDLiteClassificationHead(channels, anchors, len(classes) + 1, norm)
    return model


@torch.no_grad()
def predict(model, loader):
    model.eval()
    results = []
    for images, targets in loader:
        outputs = model(list(images))
        results += [({k: v.cpu() for k, v in output.items()}, target) for output, target in zip(outputs, targets)]
    return results


def average_precision(results, label, iou=0.5):
    """Area under the precision-recall curve for one class, with every point used."""
    detections = []
    total = 0
    for output, target in results:
        truth = target["boxes"][target["labels"] == label].as_subclass(torch.Tensor)
        total += len(truth)
        chosen = output["labels"] == label
        boxes, scores = output["boxes"][chosen], output["scores"][chosen]
        used = torch.zeros(len(truth), dtype=torch.bool)
        overlaps = box_iou(boxes, truth)
        for i in scores.argsort(descending=True).tolist():
            hit = False
            if len(truth):
                best = int(overlaps[i].argmax())
                hit = bool(overlaps[i, best] >= iou) and not bool(used[best])
                used[best] |= hit
            detections.append((float(scores[i]), hit))
    detections.sort(key=lambda d: -d[0])
    hits = np.cumsum([hit for _, hit in detections])
    precision = hits / np.arange(1, len(detections) + 1)
    precision = np.maximum.accumulate(precision[::-1])[::-1]
    recall = hits / total
    area = float(np.sum(np.diff(recall, prepend=0) * precision))
    kept = [hit for score, hit in detections if score >= SCORE_THRESHOLD]
    return {
        "ap50": round(area, 4),
        "recall": round(sum(kept) / total, 4),
        "precision": round(sum(kept) / len(kept), 4) if kept else None,
        "objects": total,
    }


def evaluate(results, classes):
    report = {name: average_precision(results, i + 1) for i, name in enumerate(classes)}
    report["mean_ap50"] = round(sum(report[name]["ap50"] for name in classes) / len(classes), 4)
    return report


class Exported(torch.nn.Module):
    """Takes one 320 x 320 RGB image with values from 0 to 1, returns boxes in pixels of that image."""

    def __init__(self, model):
        super().__init__()
        self.model = model

    def forward(self, image):
        output = self.model([image])[0]
        return output["boxes"], output["labels"], output["scores"]


def export(model, classes, path):
    import onnx
    import onnxruntime

    model = Exported(model.cpu().eval())
    torch.onnx.export(
        model, (torch.rand(3, INPUT_SIZE, INPUT_SIZE),), str(path), opset_version=17,
        input_names=["image"], output_names=["boxes", "labels", "scores"],
        dynamic_axes={"boxes": {0: "n"}, "labels": {0: "n"}, "scores": {0: "n"}},
    )
    saved = onnx.load(str(path))
    saved.metadata_props.add(key="classes", value=json.dumps(classes))
    onnx.checker.check_model(saved)
    onnx.save(saved, str(path))
    return onnxruntime.InferenceSession(str(path), providers=["CPUExecutionProvider"])


def check_export(model, session, dataset):
    """The exported file must give the same answers as the trained model."""
    model = model.cpu().eval()
    for index in range(0, len(dataset), max(1, len(dataset) // 10)):
        image = v2.functional.resize(dataset[index][0], [INPUT_SIZE, INPUT_SIZE], antialias=True).as_subclass(torch.Tensor).cpu()
        with torch.no_grad():
            expected = model([image])[0]
        boxes, labels, scores = session.run(None, {"image": image.numpy()})
        strong = expected["scores"] > 0.3
        count = int(strong.sum())
        same = (
            np.allclose(boxes[:count], expected["boxes"][strong].numpy(), atol=0.5)
            and np.array_equal(labels[:count], expected["labels"][strong].numpy())
            and np.allclose(scores[:count], expected["scores"][strong].numpy(), atol=0.01)
        )
        if not same:
            sys.exit(f"The ONNX file does not match the model on photo {index}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("dataset", type=Path)
    parser.add_argument("split", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--epochs", type=int, default=40)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    torch.manual_seed(SEED)
    random.seed(SEED)
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    split = json.loads(args.split.read_text(encoding="utf-8"))
    classes = split["classes"]

    to_float = v2.ToDtype(torch.float32, scale=True)
    augment = v2.Compose([
        v2.RandomPhotometricDistort(p=0.7),
        v2.RandomApply([v2.GaussianBlur(5, sigma=(0.1, 2.0))], p=0.2),
        v2.RandomZoomOut(fill=127, side_range=(1.0, 2.0), p=0.3),
        v2.RandomApply([v2.RandomIoUCrop(min_scale=0.4, trials=10)], p=0.6),
        v2.RandomHorizontalFlip(),
        v2.RandomVerticalFlip(),
        v2.RandomApply([v2.RandomRotation((90, 90), expand=True)], p=0.5),
        v2.SanitizeBoundingBoxes(min_size=4),
        to_float,
    ])
    started = time.time()
    loaders = {}
    for name in ("train", "val", "test"):
        photos = Photos(args.dataset, split[name], classes, augment if name == "train" else to_float, device)
        loaders[name] = DataLoader(photos, BATCH, shuffle=name == "train", drop_last=name == "train", collate_fn=collate)
    print(f"Photos loaded in {time.time() - started:.0f} s, training on {device}", flush=True)

    model = build_model(classes).to(device)
    optimizer = torch.optim.AdamW(model.parameters(), lr=LEARNING_RATE, weight_decay=1e-4)
    steps = args.epochs * len(loaders["train"])
    warmup = min(200, steps // 10)
    schedule = torch.optim.lr_scheduler.LambdaLR(
        optimizer, lambda s: (s + 1) / warmup if s < warmup else 0.5 * (1 + math.cos(math.pi * (s - warmup) / max(1, steps - warmup)))
    )
    best = (-1.0, None, 0)
    for epoch in range(1, args.epochs + 1):
        model.train()
        total = 0.0
        for images, targets in loaders["train"]:
            targets = [{k: v.to(device) for k, v in target.items()} for target in targets]
            loss = sum(model(list(images), targets).values())
            if not torch.isfinite(loss):
                sys.exit(f"Training failed: the loss became {loss.item()}")
            optimizer.zero_grad()
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 5.0)
            optimizer.step()
            schedule.step()
            total += loss.item()
        if epoch % 4 == 0 or epoch == args.epochs:
            score = evaluate(predict(model, loaders["val"]), classes)["mean_ap50"]
            print(f"epoch {epoch:3}  loss {total / len(loaders['train']):.3f}  validation AP50 {score:.3f}  {time.time() - started:.0f} s", flush=True)
            if score > best[0]:
                best = (score, {k: v.detach().cpu().clone() for k, v in model.state_dict().items()}, epoch)

    model.load_state_dict(best[1])
    tested = predict(model, loaders["test"])
    few = [(output, target) for output, target in tested if len(target["boxes"]) <= FEW_CODES]
    report = {
        "best_epoch": best[2],
        "validation": evaluate(predict(model, loaders["val"]), classes),
        "test": evaluate(tested, classes),
        "test_with_few_codes": {"max_codes": FEW_CODES, "photos": len(few), **evaluate(few, classes)},
        "photos": {name: len(split[name]) for name in loaders},
        "score_threshold": SCORE_THRESHOLD,
    }
    session = export(model, classes, args.output / "code-detector.onnx")
    check_export(model, session, loaders["test"].dataset)
    (args.output / "metrics.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
