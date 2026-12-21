"""Evaluate binary tool-wear detection on the Michigan SMART Lab CNC archive."""

import argparse
import json
from pathlib import Path
from zipfile import ZipFile

from lightgbm import LGBMClassifier
import numpy as np
import pandas as pd
from sklearn.base import clone
from sklearn.dummy import DummyClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import (
    accuracy_score,
    average_precision_score,
    confusion_matrix,
    f1_score,
    roc_auc_score,
)
from sklearn.model_selection import LeaveOneGroupOut
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler


SIGNALS = [
    "S1_CurrentFeedback",
    "S1_OutputCurrent",
    "S1_OutputPower",
    "X1_CurrentFeedback",
    "Y1_CurrentFeedback",
]
SAMPLE_COUNT = 64


def load_experiments(archive_path: Path):
    with ZipFile(archive_path) as archive:
        with archive.open("train.csv") as source:
            labels = pd.read_csv(source)
        target = labels["tool_condition"].map({"unworn": 0, "worn": 1})
        if target.isna().any() or labels["No"].duplicated().any():
            raise ValueError("Unexpected tool-condition labels or duplicate experiment IDs.")
        groups = labels["feedrate"].astype(str) + "/" + labels["clamp_pressure"].astype(str)
        rows = []
        for experiment_id in labels["No"]:
            with archive.open(f"experiment_{experiment_id:02d}.csv") as source:
                raw = pd.read_csv(source, usecols=[*SIGNALS, "Machining_Process"])
            cutting = raw["Machining_Process"].str.fullmatch(r"Layer [123] (Up|Down)", na=False)
            readings = raw.loc[cutting, SIGNALS].head(SAMPLE_COUNT).to_numpy()
            if len(readings) != SAMPLE_COUNT or not np.isfinite(readings).all():
                raise ValueError(f"Experiment {experiment_id} has insufficient valid cutting readings.")
            rows.append(np.concatenate([readings.mean(axis=0), readings.std(axis=0)]))
    return np.asarray(rows), target.to_numpy(dtype=int), groups.to_numpy()


def evaluate(features, target, groups):
    models = {
        "majority": DummyClassifier(strategy="most_frequent"),
        "logistic": make_pipeline(StandardScaler(), LogisticRegression(C=0.1, max_iter=1000)),
        "lightgbm": LGBMClassifier(
            n_estimators=80, learning_rate=0.05, max_depth=2, num_leaves=4,
            min_child_samples=2, reg_lambda=2.0, verbosity=-1, n_jobs=2, random_state=42,
        ),
    }
    folds = list(LeaveOneGroupOut().split(features, target, groups))
    outcomes = {}
    for name, model in models.items():
        scores = np.zeros(len(target))
        for train, test in folds:
            fitted = clone(model).fit(features[train], target[train])
            scores[test] = fitted.predict_proba(features[test])[:, 1]
        predicted = scores >= 0.5
        outcomes[name] = {
            "accuracy": float(accuracy_score(target, predicted)),
            "worn_f1": float(f1_score(target, predicted, zero_division=0)),
            "average_precision": float(average_precision_score(target, scores)),
            "roc_auc": float(roc_auc_score(target, scores)),
            "confusion": confusion_matrix(target, predicted).tolist(),
        }
    return outcomes


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, help="CNC Mill Tool Wear ZIP from Kaggle")
    parser.add_argument("--output", type=Path, help="Write a JSON evaluation report")
    args = parser.parse_args()
    features, target, groups = load_experiments(args.archive)
    report = {
        "experiments": len(target),
        "worn": int(target.sum()),
        "parameter_groups": len(np.unique(groups)),
        "features": features.shape[1],
        "metrics": evaluate(features, target, groups),
    }
    text = json.dumps(report, ensure_ascii=False, indent=2)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
