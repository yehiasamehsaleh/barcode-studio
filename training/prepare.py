"""Checks the Kaggle dataset and splits it into training, validation and test images.

Many photos show the same object. If one of them were in the training set and
another in the test set, the test result would look better than it really is.
Photos are therefore grouped first, and a whole group goes to one set:

1. Photos whose codes decode to the same content belong together.
2. Photos that look alike belong together, because many codes are too blurred
   or tilted to decode. Likeness comes from a network trained on ImageNet, with
   each photo seen in four rotations.

Usage: python prepare.py DATASET_FOLDER split.json
"""
import argparse
import json
import random
import sys
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import cv2
import numpy as np
import torch
from torchvision.models import MobileNet_V3_Large_Weights, mobilenet_v3_large

CLASSES = ["barcode", "qr"]
# One label in the dataset is a typing mistake. The photo shows a 1D barcode.
LABEL_FIXES = {"d": "barcode"}
SHARES = {"train": 0.70, "val": 0.15, "test": 0.15}
SEED = 20261225
# Chosen by looking at pairs of photos: above this value most pairs show the same scene.
SAME_SCENE = 0.6


def read_labels(path):
    objects = []
    for item in ET.parse(path).getroot().iter("object"):
        name = item.findtext("name")
        name = LABEL_FIXES.get(name, name)
        if name not in CLASSES:
            sys.exit(f"{path}: unknown label {name!r}")
        box = [float(item.findtext(f"bndbox/{edge}")) for edge in ("xmin", "ymin", "xmax", "ymax")]
        if not (box[0] < box[2] and box[1] < box[3]):
            sys.exit(f"{path}: empty box {box}")
        objects.append({"label": name, "box": box})
    if not objects:
        sys.exit(f"{path}: no objects")
    return objects


def inspect(path):
    """Returns the decoded contents, a small copy and the size of one photo."""
    image = cv2.imread(str(path))
    if image is None:
        sys.exit(f"Cannot read {path}")
    height, width = image.shape[:2]
    scale = 1400 / max(height, width)
    versions = [image] if scale >= 1 else [cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)]
    if max(height, width) < 900:
        versions.append(cv2.resize(image, None, fx=2, fy=2, interpolation=cv2.INTER_CUBIC))
    contents = set()
    for version in versions:
        contents.update(("qr", text) for text in cv2.QRCodeDetector().detectAndDecodeMulti(version)[1] if text)
        contents.update(("barcode", text) for text in cv2.barcode.BarcodeDetector().detectAndDecodeMulti(version)[1] if text)
    small = cv2.cvtColor(cv2.resize(image, (224, 224), interpolation=cv2.INTER_AREA), cv2.COLOR_BGR2RGB)
    return contents, small, (width, height)


@torch.no_grad()
def likeness(photos):
    """Returns a table with a value from -1 to 1 for every pair of photos."""
    device = "cuda" if torch.cuda.is_available() else "cpu"
    network = mobilenet_v3_large(weights=MobileNet_V3_Large_Weights.IMAGENET1K_V2).features.to(device).eval()
    mean = torch.tensor([0.485, 0.456, 0.406], device=device).view(3, 1, 1)
    spread = torch.tensor([0.229, 0.224, 0.225], device=device).view(3, 1, 1)
    features = []
    for start in range(0, len(photos), 64):
        batch = torch.from_numpy(np.stack(photos[start:start + 64])).to(device).permute(0, 3, 1, 2) / 255
        batch = (batch - mean) / spread
        features.append(sum(network(torch.rot90(batch, turn, (2, 3))).mean((2, 3)) for turn in range(4)))
    features = torch.cat(features)
    features = torch.nn.functional.normalize(features - features.mean(0), dim=1)
    return (features @ features.T).cpu().numpy()


def group_photos(paths, details):
    parent = {path: path for path in paths}

    def find(path):
        while parent[path] != path:
            parent[path] = parent[parent[path]]
            path = parent[path]
        return path

    first_with = {}
    for path in paths:
        for content in details[path][0]:
            parent[find(path)] = find(first_with.setdefault(content, path))

    table = likeness([details[path][1] for path in paths])
    for i, j in np.argwhere(np.triu(table, 1) > SAME_SCENE):
        parent[find(paths[i])] = find(paths[j])

    groups = defaultdict(list)
    for path in paths:
        groups[find(path)].append(path)
    return list(groups.values())


def split_groups(groups, kind_of):
    """Fills each set to its share, separately for barcode and QR photos, largest groups first."""
    result = {name: [] for name in SHARES}
    shuffle = random.Random(SEED)
    for kind in CLASSES:
        chosen = [group for group in groups if kind_of(group) == kind]
        shuffle.shuffle(chosen)
        chosen.sort(key=len, reverse=True)
        total = sum(map(len, chosen))
        filled = Counter()
        for group in chosen:
            target = max(SHARES, key=lambda name: SHARES[name] - filled[name] / total)
            result[target].append(group)
            filled[target] += len(group)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("dataset", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    paths = sorted(path for path in args.dataset.rglob("*") if path.suffix.lower() == ".jpg")
    if not paths:
        sys.exit(f"No .jpg files in {args.dataset}")
    if len({path.name for path in paths}) != len(paths):
        sys.exit("Two photos have the same file name")
    labels = {path: read_labels(path.with_suffix(".xml")) for path in paths}
    with ThreadPoolExecutor(6) as pool:
        details = dict(zip(paths, pool.map(inspect, paths)))

    groups = group_photos(paths, details)
    split = split_groups(groups, lambda group: Counter(o["label"] for p in group for o in labels[p]).most_common(1)[0][0])
    output = {}
    for name, members in split.items():
        images = sorted((path for group in members for path in group), key=lambda path: path.name)
        output[name] = [
            {"file": path.relative_to(args.dataset).as_posix(), "size": details[path][2], "objects": labels[path]} for path in images
        ]
        counts = Counter(o["label"] for path in images for o in labels[path])
        print(f"{name:5} {len(images):4} photos in {len(members):3} groups, boxes {dict(counts)}")
    if sum(map(len, output.values())) != len(paths):
        sys.exit("Some photos were lost while splitting")
    contents = {name: {c for g in members for p in g for c in details[p][0]} for name, members in split.items()}
    if contents["train"] & (contents["val"] | contents["test"]) or contents["val"] & contents["test"]:
        sys.exit("The same code is in two sets")
    args.output.write_text(json.dumps({"classes": CLASSES, **output}), encoding="utf-8")


if __name__ == "__main__":
    main()
