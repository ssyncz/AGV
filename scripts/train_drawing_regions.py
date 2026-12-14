"""Train the dimension-region classifier from Cadsy annotations (Apache-2.0)."""

import argparse
import json
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.request import urlopen

import cv2
import numpy as np
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import classification_report, roc_auc_score
from sklearn.model_selection import GroupShuffleSplit
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from Operations.drawing_model import MODEL_PATH, region_features


REVISION = "01a38048c5eaf09b777d7929df8e3c8a03e36965"
DATASET = "https://huggingface.co/datasets/cadsy/cad-technical-drawings"
BASE = f"{DATASET}/resolve/{REVISION}/"


def download(cache, name):
    path = cache / name
    if not path.is_file():
        path.parent.mkdir(parents=True, exist_ok=True)
        for attempt in range(3):
            try:
                with urlopen(BASE + name, timeout=40) as stream:
                    path.write_bytes(stream.read())
                break
            except OSError:
                if attempt == 2:
                    raise
    return path.read_bytes()


def part_annotations(cache, part):
    features, labels = [], []
    for variant in ("iso", "asme"):
        image_bytes = download(cache, part[f"{variant}_image"])
        gray = cv2.imdecode(np.frombuffer(image_bytes, dtype=np.uint8), cv2.IMREAD_GRAYSCALE)
        height, width = gray.shape
        metadata = json.loads(download(cache, part[f"{variant}_labels"]))
        for item in metadata["annotations"]:
            left, top, right, bottom = (max(0., min(1., v)) for v in item["box"])
            crop = gray[int(top * height):int(np.ceil(bottom * height)),
                        int(left * width):int(np.ceil(right * width))]
            if crop.size:
                features.append(region_features(crop))
                labels.append(int(item["type"] == "dimension"))
    return features, labels, [part["part_id"]] * len(labels)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=MODEL_PATH)
    args = parser.parse_args()
    parts = [json.loads(line) for line in download(args.cache, "metadata.jsonl").splitlines()]
    features, labels, groups = [], [], []
    with ThreadPoolExecutor(max_workers=12) as pool:
        for index, (x, y, g) in enumerate(pool.map(lambda part: part_annotations(args.cache, part), parts), 1):
            features.extend(x)
            labels.extend(y)
            groups.extend(g)
            if index % 10 == 0:
                print(f"Loaded {index}/{len(parts)} parts", flush=True)
    x, y = np.asarray(features), np.asarray(labels)
    # Keep the two drawings for each CAD model in the same split.
    train, test = next(GroupShuffleSplit(n_splits=1, test_size=.2, random_state=41).split(x, y, groups))
    model = make_pipeline(StandardScaler(), LogisticRegression(
        class_weight="balanced", max_iter=1500, random_state=41,
    ))
    model.fit(x[train], y[train])
    score = model.predict_proba(x[test])[:, 1]
    metrics = classification_report(y[test], score >= .5, output_dict=True, zero_division=0)
    scaler, logistic = model.steps[0][1], model.steps[1][1]
    coefficient = logistic.coef_[0] / scaler.scale_
    intercept = logistic.intercept_[0] - coefficient @ scaler.mean_
    output = {
        "dataset": DATASET, "revision": REVISION, "license": "Apache-2.0",
        "train_parts": len({groups[i] for i in train}), "test_parts": len({groups[i] for i in test}),
        "train_regions": len(train), "test_regions": len(test),
        "roc_auc": round(roc_auc_score(y[test], score), 4),
        "dimension_precision": round(metrics["1"]["precision"], 4),
        "dimension_recall": round(metrics["1"]["recall"], 4),
        "dimension_f1": round(metrics["1"]["f1-score"], 4),
        "intercept": round(float(intercept), 9),
        "coefficients": coefficient.round(9).tolist(),
    }
    args.output.write_text(json.dumps(output, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in output.items() if k != "coefficients"}, indent=2), flush=True)


if __name__ == "__main__":
    main()
