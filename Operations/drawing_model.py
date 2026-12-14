"""Dimension-region scoring shared by training and drawing review."""

import json
from functools import lru_cache
from pathlib import Path

import cv2
import numpy as np


MODEL_PATH = Path(__file__).with_name("dimension_region.json")


def region_features(image):
    """Describe the ink pattern and aspect ratio of an annotation crop."""
    height, width = image.shape
    ink = (255 - image.astype(np.float32)) / 255
    resized = cv2.resize(ink, (40, 20), interpolation=cv2.INTER_AREA)
    density = cv2.resize(resized, (20, 10), interpolation=cv2.INTER_AREA)
    dx = np.abs(np.diff(resized, axis=1)).mean(axis=0)
    dy = np.abs(np.diff(resized, axis=0)).mean(axis=1)
    return np.concatenate((
        density.ravel(), resized.mean(axis=0), resized.mean(axis=1),
        dx, dy, [np.log(width / height)],
    ))


@lru_cache(maxsize=1)
def _weights():
    if not MODEL_PATH.is_file():
        return None
    model = json.loads(MODEL_PATH.read_text(encoding="utf-8"))
    return np.asarray(model["coefficients"]), model["intercept"]


def dimension_score(gray, box):
    weights = _weights()
    if weights is None:
        return None
    coefficient, intercept = weights
    height, width = gray.shape
    left, top, right, bottom = (max(0, min(1, v)) for v in box)
    crop = gray[int(top * height):int(np.ceil(bottom * height)),
                int(left * width):int(np.ceil(right * width))]
    if crop.size == 0:
        return None
    score = float(region_features(crop) @ coefficient + intercept)
    return round(1 / (1 + np.exp(-np.clip(score, -60, 60))), 3)
