# -*- coding: utf-8 -*-
"""视觉检测 —— 监督式 DeepCrack 分割（新增）

与 Frangi（传统、免训练、可解释）和 PatchCore（无监督、只需正常样本）互补：
DeepCrack 是**有监督**裂纹分割网络（VGG 编码器 + 多尺度侧输出融合），
在 DeepCrack 数据集（537 训练 / 237 测试）上训练后可给出像素级裂纹概率图。

权重查找顺序：
    models/deepcrack.pth  →  runs/deepcrack/deepcrack.pth  →  vendor/deepcrack/pretrained_net_G.pth

用法::

    from ManufacturingVision.services_supervised import segment_crack
    result = segment_crack("test.jpg")     # 无权重时抛 RuntimeError（含训练命令）
"""
from __future__ import annotations

import os
from math import ceil
from pickle import UnpicklingError
from threading import Lock

PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WEIGHT_CANDIDATES = (
    os.path.join(PROJECT_ROOT, "models", "deepcrack.pth"),
    os.path.join(PROJECT_ROOT, "runs", "deepcrack", "deepcrack.pth"),
    os.path.join(PROJECT_ROOT, "vendor", "deepcrack", "pretrained_net_G.pth"),
)

DEEPCRACK_DEFAULTS = {
    "algorithm": "deepcrack",
    # 阈值 0.84：mt 157 张（57 裂纹 + 100 正常）实测的平台区中心。
    # 0.82~0.86 这一段 F1 都在 0.92~0.92 之间、正常图误报 6%~7%，不是刀尖上的值。
    # 见 agv_fix/视觉阈值评估报告.md。
    "threshold": 0.84,
    "min_area": 8,
    # min_coverage 保持 0.0002：配合上面这份权重时，提到 0.01 反而把召回压到 0.25、
    # F1 掉到 0.38。它只在使用 2026-11-23 那份额外权重（deepcrack_retrain_20261123.pth）
    # 时才需要放大，那份权重在本域已不可用。
    "min_coverage": 0.0002,
    "max_side": 512,
    "device": "cpu",
}

_model = None
_model_key = None
_model_lock = Lock()
_LOCALIZATION_THRESHOLD_MARGIN = 0.22
_VERTICAL_EDGE_BAND = 16


def torch_available() -> bool:
    try:
        import torch  # noqa: F401
        return True
    except Exception:
        return False


def find_weights() -> str | None:
    for p in WEIGHT_CANDIDATES:
        if os.path.isfile(p):
            return p
    return None


def status() -> dict:
    w = find_weights()
    return {
        "torch": torch_available(),
        "weights": w,
        "weights_found": bool(w),
        "loaded_weights": _model.weights_path if _model is not None else None,
        "dataset": _dataset_stat(),
        "train_command": "python scripts/train_deepcrack.py --epochs 200",
    }


def _dataset_stat() -> dict:
    base = os.path.join(PROJECT_ROOT, "datasets", "vision", "deepcrack")
    out = {}
    for d in ("train_img", "train_lab", "test_img", "test_lab"):
        p = os.path.join(base, d)
        out[d] = len(os.listdir(p)) if os.path.isdir(p) else 0
    return out


def get_model(device: str = "cpu"):
    """懒加载 DeepCrack（有权重则加载）。"""
    global _model, _model_key
    with _model_lock:
        weights = find_weights()
        if weights is None:
            raise RuntimeError("未找到 DeepCrack 权重，请检查 models/deepcrack.pth 和 runs/deepcrack/deepcrack.pth。")
        try:
            file_info = os.stat(weights)
            key = (weights, file_info.st_size, file_info.st_mtime_ns, device)
            if _model is None or _model_key != key:
                from .deepcrack_model import CrackSegmenter

                _model = CrackSegmenter(weights_path=weights, device=device)
                _model_key = key
        except (ImportError, OSError, RuntimeError, TypeError, ValueError, UnpicklingError, EOFError) as exc:
            raise RuntimeError(f"DeepCrack 权重加载失败（{os.path.basename(weights)}）：{exc}") from exc
        return _model


def supervised_available() -> bool:
    """DeepCrack 是否可直接使用（torch 可用且存在权重）。"""
    return torch_available() and find_weights() is not None


def _merged_supervised(overrides) -> dict:
    """合并 DeepCrack 默认参数，只接受已知键并做范围校验。"""
    params = dict(DEEPCRACK_DEFAULTS)
    if isinstance(overrides, dict):
        for key, value in overrides.items():
            if key not in params:
                continue
            try:
                if isinstance(params[key], str):
                    params[key] = str(value).strip()
                elif isinstance(params[key], bool):
                    params[key] = str(value).strip().lower() not in {"0", "false", "no", ""}
                elif isinstance(params[key], int):
                    params[key] = int(round(float(value)))
                else:
                    params[key] = float(value)
            except (TypeError, ValueError):
                continue
    params["threshold"] = min(max(float(params["threshold"]), 0.05), 0.95)
    params["min_area"] = max(0, int(params["min_area"]))
    params["min_coverage"] = min(max(float(params["min_coverage"]), 0.0), 1.0)
    params["max_side"] = max(128, int(params["max_side"]))
    params["device"] = str(params["device"]).strip() or "cpu"
    return params


def _localize_crack(rgb, model, prob, seeds, threshold, original_size):
    import cv2
    import numpy as np

    # Recheck mirrored details, but retain only regions connected to a
    # high-confidence component from the original prediction.
    flipped = np.fliplr(model.predict(np.fliplr(rgb)))
    localization_prob = np.maximum(prob, flipped)
    if seeds[:_VERTICAL_EDGE_BAND].any() or seeds[-_VERTICAL_EDGE_BAND:].any():
        # Top and bottom edges can suppress a faint continuation. Check the
        # opposite orientation only when an existing seed is near either edge.
        flipped_vertical = np.flipud(model.predict(np.flipud(rgb)))
        localization_prob = np.maximum(localization_prob, flipped_vertical)
    support_threshold = max(0.05, threshold - _LOCALIZATION_THRESHOLD_MARGIN)
    support = (localization_prob >= support_threshold).astype(np.uint8)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(support, connectivity=8)
    keep = np.zeros(count, dtype=bool)
    keep[labels[seeds]] = True
    keep[0] = False
    mask = keep[labels].astype(np.uint8) * 255

    original_w, original_h = original_size
    height, width = prob.shape
    boxes = []
    for x, y, box_w, box_h, _ in stats[keep]:
        left = ceil(int(x) * original_w / width)
        top = ceil(int(y) * original_h / height)
        right = ceil(int(x + box_w) * original_w / width)
        bottom = ceil(int(y + box_h) * original_h / height)
        boxes.append([left, top, right - left, bottom - top])
    if (width, height) != original_size:
        mask = cv2.resize(mask, original_size, interpolation=cv2.INTER_NEAREST)
    return mask, boxes


def analyze_crack_supervised(image, params=None) -> dict:
    """用 DeepCrack 对 BGR 图像做裂纹分割，返回与 analyze_crack 对齐的结果。"""
    import time

    import cv2
    import numpy as np

    started = time.perf_counter()
    resolved = _merged_supervised(params)
    device = str(resolved["device"])
    model = get_model(device=device)

    original_h, original_w = image.shape[:2]
    rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
    height, width = rgb.shape[:2]
    longest = max(height, width)
    scale = 1.0
    if longest > int(resolved["max_side"]):
        scale = float(resolved["max_side"]) / float(longest)
        new_size = (
            max(1, int(round(width * scale))),
            max(1, int(round(height * scale))),
        )
        rgb = cv2.resize(rgb, new_size, interpolation=cv2.INTER_AREA)

    prob = np.asarray(model.predict(rgb), dtype=np.float32)
    threshold = float(resolved["threshold"])
    binary = (prob >= threshold).astype(np.uint8)
    _, labels, stats, _ = cv2.connectedComponentsWithStats(binary, connectivity=8)
    seed_components = stats[:, cv2.CC_STAT_AREA] >= int(resolved["min_area"])
    seed_components[0] = False
    has_seed = bool(seed_components.any())

    coverage = float(binary.mean())
    max_prob = float(prob.max()) if prob.size else 0.0
    mean_prob = float(prob.mean()) if prob.size else 0.0
    min_coverage = float(resolved["min_coverage"])
    is_crack = has_seed and coverage >= min_coverage
    frangi_confirmed = False
    if has_seed and min_coverage / 2 <= coverage < min_coverage:
        from .services import analyze_crack

        # Require a DeepCrack component and independent image-level evidence
        # before accepting a sparse prediction.
        frangi_confirmed = analyze_crack(image)["result"] == "crack"
        is_crack = frangi_confirmed

    if is_crack:
        mask, boxes = _localize_crack(
            rgb, model, prob, seed_components[labels], threshold, (original_w, original_h),
        )
    else:
        mask = np.zeros((original_h, original_w), dtype=np.uint8)
        boxes = []

    elapsed = (time.perf_counter() - started) * 1000.0
    return {
        "task_type": "crack",
        "result": "crack" if is_crack else "normal",
        "count": len(boxes),
        "localized": bool(boxes),
        "boxes": boxes,
        "mask": mask,
        "score": round(max_prob, 4),
        "max_response": round(max_prob, 4),
        "strongest_component": round(coverage, 4),
        "coverage": round(coverage, 5),
        "max_prob": round(max_prob, 4),
        "mean_prob": round(mean_prob, 4),
        "algorithm": "deepcrack",
        "model": "DeepCrack (supervised)",
        "weights": model.weights_path,
        "frangi_confirmed": frangi_confirmed,
        "width": original_w,
        "height": original_h,
        "params": resolved,
        "elapsed_ms": round(elapsed, 2),
    }


def annotate_crack_supervised(image, analysis: dict):
    """用半透明颜色标出裂纹像素，保留底图纹理。"""
    import cv2

    canvas = image.copy()
    mask = analysis.get("mask")
    if mask is not None and mask.any():
        overlay = canvas.copy()
        overlay[mask > 0] = (0, 0, 255)
        canvas = cv2.addWeighted(overlay, 0.30, canvas, 0.70, 0)
    return canvas


def segment_crack(image, device: str = "cpu", threshold: float = 0.84) -> dict:
    """对单张图做裂纹分割，返回概率图统计 + 掩膜 + 判定。"""
    import cv2
    import numpy as np
    from PIL import Image

    if isinstance(image, (str, os.PathLike)):
        with Image.open(image) as source:
            rgb = np.asarray(source.convert("RGB"))
    elif isinstance(image, Image.Image):
        rgb = np.asarray(image.convert("RGB"))
    else:
        rgb = np.asarray(image)
    bgr = cv2.cvtColor(rgb, cv2.COLOR_GRAY2BGR if rgb.ndim == 2 else cv2.COLOR_RGB2BGR)
    analysis = analyze_crack_supervised(bgr, {"device": device, "threshold": threshold})

    return {
        **{key: analysis[key] for key in (
            "model", "weights", "coverage", "max_prob", "mean_prob", "result", "frangi_confirmed",
        )},
        "threshold": analysis["params"]["threshold"],
        "mask_png_bytes": _encode_mask(analysis["mask"]),
        "shape": list(analysis["mask"].shape),
    }


def _encode_mask(mask) -> bytes:
    import cv2

    ok, buf = cv2.imencode(".png", mask)
    return buf.tobytes() if ok else b""
