# -*- coding: utf-8 -*-
"""视觉检测 —— 缺陷检测（定位 + 分类）

用一个 YOLOv8n 检测器一次给出"缺陷在哪里 + 是什么缺陷"，
替代原来"工件识别（只定位、不分类）"和"缺陷类型识别（只分类、不定位）"两条分离的链路。

权重查找顺序：
    models/neu_yolo.pt  →  runs/vision/neu_yolo.pt  →  runs/neu_yolo_runs/train/weights/best.pt

训练数据：E 盘 NEU 六类标注（1800 张 200×200），按文件名前缀重写类别后训练，
脚本见 scripts 之外的独立训练流程（runs/neu_yolo/data.yaml）。
"""
from __future__ import annotations

import os
import time
from collections import Counter

import cv2
import numpy as np

PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WEIGHT_CANDIDATES = (
    os.path.join(PROJECT_ROOT, "models", "neu_yolo.pt"),
    os.path.join(PROJECT_ROOT, "runs", "vision", "neu_yolo.pt"),
    os.path.join(PROJECT_ROOT, "runs", "neu_yolo_runs", "train", "weights", "best.pt"),
)

CLASS_NAMES = ("crazing", "inclusion", "patches", "pitted_surface", "rolled-in_scale", "scratches")
CLASS_LABELS_ZH = {
    "crazing": "龟裂",
    "inclusion": "夹杂",
    "patches": "斑块",
    "pitted_surface": "麻点",
    "rolled-in_scale": "氧化皮压入",
    "scratches": "划痕",
}
CLASS_COLORS = {
    "crazing": (64, 128, 255),
    "inclusion": (96, 200, 96),
    "patches": (220, 160, 60),
    "pitted_surface": (180, 120, 240),
    "rolled-in_scale": (60, 180, 220),
    "scratches": (80, 90, 235),
}

DEFAULTS = {
    "conf": 0.25,
    "iou": 0.45,
    "imgsz": 640,
    "max_det": 30,
    "device": "auto",
    "tiled": False,
    "tile_conf": 0.40,
}

_model = None
_model_path = None
_model_device = None


def _resolve_device(device: str) -> str:
    if device and device not in ("auto", ""):
        return device
    try:
        import torch

        return "0" if torch.cuda.is_available() else "cpu"
    except Exception:  # noqa: BLE001
        return "cpu"


def find_weights() -> str | None:
    for path in WEIGHT_CANDIDATES:
        if os.path.isfile(path):
            return path
    return None


def status() -> dict:
    weights = find_weights()
    payload = {
        "available": bool(weights),
        "weights": weights,
        "classes": list(CLASS_NAMES),
        "class_labels": CLASS_LABELS_ZH,
        "model": "YOLOv8n（NEU 六类缺陷，输入 640）",
    }
    return payload


def _merged(params: dict | None) -> dict:
    merged = dict(DEFAULTS)
    for key, value in (params or {}).items():
        if value is None or value == "":
            continue
        if key in {"conf", "iou", "tile_conf"}:
            merged[key] = max(0.01, min(float(value), 0.99))
        elif key in {"imgsz", "max_det"}:
            merged[key] = max(64, min(int(float(value)), 1280))
        elif key == "device":
            merged[key] = str(value)
        elif key == "tiled":
            merged[key] = value is True or str(value).strip().lower() in {"true", "1"}
    return merged


def _get_model(params: dict):
    global _model, _model_path, _model_device
    weights = find_weights()
    if not weights:
        raise RuntimeError(
            "未找到缺陷检测权重。先训练：\n"
            "  python -c \"from ultralytics import YOLO; YOLO('yolov8n.pt').train(data=runs/neu_yolo/data.yaml, imgsz=320, epochs=60)\"\n"
            "或把 best.pt 放到 models/neu_yolo.pt"
        )
    device = _resolve_device(params.get("device", "auto"))
    if _model is not None and _model_path == weights and _model_device == device:
        return _model
    try:
        from ultralytics import YOLO
    except Exception as exc:  # noqa: BLE001
        raise RuntimeError(f"ultralytics 不可用：{type(exc).__name__}: {exc}") from exc

    model = YOLO(weights)
    try:
        model.to("cuda" if device not in ("cpu", "") else "cpu")
    except Exception:  # noqa: BLE001
        device = "cpu"
    _model, _model_path, _model_device = model, weights, device
    return _model


def _tile_origins(length: int, tile_size: int) -> list[int]:
    end = max(0, length - tile_size)
    stride = max(1, 3 * tile_size // 4)
    return [*range(0, end, stride), end]


def _predict_region(model, image: np.ndarray, resolved: dict, offset_x: int, offset_y: int) -> list[dict]:
    results = model.predict(
        source=image,
        imgsz=int(resolved["imgsz"]),
        conf=float(resolved["conf"]),
        iou=float(resolved["iou"]),
        max_det=int(resolved["max_det"]),
        device=resolved.get("device") if resolved.get("device") not in (None, "", "auto") else None,
        verbose=False,
    )
    if not results or results[0].boxes is None:
        return []
    height, width = image.shape[:2]
    names = results[0].names or {}
    objects = []
    for box in results[0].boxes:
        x1, y1, x2, y2 = (round(v) for v in box.xyxy[0].tolist())
        x1, x2 = max(0, min(width, x1)), max(0, min(width, x2))
        y1, y2 = max(0, min(height, y1)), max(0, min(height, y2))
        w, h = x2 - x1, y2 - y1
        if w <= 0 or h <= 0:
            continue
        cls_id = int(box.cls[0].item()) if box.cls is not None else -1
        name = str(names.get(cls_id, cls_id))
        objects.append({
            "class": name,
            "label": CLASS_LABELS_ZH.get(name, name),
            "confidence": float(box.conf[0].item()) if box.conf is not None else 0.0,
            "bbox": [x1 + offset_x, y1 + offset_y, w, h],
            "area": float(w * h),
        })
    return objects


def _merge_regions(objects: list[dict], iou: float) -> list[dict]:
    by_class: dict[str, list[dict]] = {}
    for item in objects:
        by_class.setdefault(item["class"], []).append(item)
    merged = []
    for items in by_class.values():
        kept = cv2.dnn.NMSBoxes(
            [item["bbox"] for item in items],
            [item["confidence"] for item in items],
            0.0, iou,
        )
        merged.extend(items[index] for index in np.asarray(kept, dtype=int).ravel())
    return merged


def detect_defects(image_bgr: np.ndarray, params: dict | None = None) -> dict:
    """整图推理，可选重叠分块，统一返回原图坐标。"""
    resolved = _merged(params)
    model = _get_model(resolved)
    height, width = image_bgr.shape[:2]
    started = time.perf_counter()
    objects = _predict_region(model, image_bgr, resolved, 0, 0)
    tiles = 0
    if resolved["tiled"] and max(height, width) > 2 * resolved["imgsz"]:
        # Refine large images while bounding additional work to at most 16 regions.
        tile_size = max(resolved["imgsz"], (max(height, width) + 2) // 3)
        tile_params = {**resolved, "conf": max(resolved["conf"], resolved["tile_conf"])}
        for y in _tile_origins(height, tile_size):
            for x in _tile_origins(width, tile_size):
                tile = image_bgr[y:y + tile_size, x:x + tile_size]
                objects.extend(_predict_region(model, tile, tile_params, x, y))
                tiles += 1
        objects = _merge_regions(objects, resolved["iou"])
    objects.sort(key=lambda item: item["confidence"], reverse=True)
    objects = objects[:resolved["max_det"]]
    for index, item in enumerate(objects, start=1):
        item["index"] = index
        item["confidence"] = round(item["confidence"], 4)

    return {
        "objects": objects,
        "count": len(objects),
        "class_counts": dict(Counter(item["class"] for item in objects)),
        "elapsed_ms": round((time.perf_counter() - started) * 1000, 2),
        "tile_count": tiles,
        "params": resolved,
        "width": width,
        "height": height,
        "model": status()["model"],
        "weights": find_weights(),
    }


def _cjk_font(size: int):
    """首选系统中文字体；找不到就返回 None（退回英文标签）。"""
    try:
        from PIL import ImageFont
    except Exception:  # noqa: BLE001
        return None
    for path in (
        r"C:\Windows\Fonts\msyh.ttc",
        r"C:\Windows\Fonts\msyhbd.ttc",
        r"C:\Windows\Fonts\simhei.ttf",
        "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
    ):
        if os.path.isfile(path):
            try:
                return ImageFont.truetype(path, size)
            except Exception:  # noqa: BLE001
                continue
    return None


def annotate_defects(image_bgr: np.ndarray, analysis: dict) -> np.ndarray:
    """把检测框和"中文类别 置信度"标签画到图上，不再加顶部英文信息栏。"""
    image = image_bgr.copy()
    height, width = image.shape[:2]
    thickness = max(1, int(round(max(width, height) / 320)))
    items = []
    for item in analysis["objects"]:
        x, y, w, h = item["bbox"]
        color = CLASS_COLORS.get(item["class"], (200, 200, 200))
        cv2.rectangle(image, (x, y), (x + w, y + h), color, thickness)
        items.append((item, color))

    font = _cjk_font(max(12, int(round(min(width, height) * 0.032))))
    if font is not None:
        try:
            from PIL import Image, ImageDraw
            pil = Image.fromarray(cv2.cvtColor(image, cv2.COLOR_BGR2RGB))
            draw = ImageDraw.Draw(pil)
            for item, color in items:
                x, y, _w, _h = item["bbox"]
                label = item.get("label") or CLASS_LABELS_ZH.get(item["class"], item["class"])
                text = f"{label} {item['confidence'] * 100:.0f}%"
                left, top, right, bottom = draw.textbbox((0, 0), text, font=font)
                tw, th = right - left, bottom - top
                ty = y - th - 8
                if ty < 0:
                    ty = min(max(0, height - th - 6), y + 2)
                tx = max(0, min(x, width - tw - 8))
                draw.rectangle([tx, ty, tx + tw + 8, ty + th + 6], fill=tuple(reversed(color)))
                draw.text((tx + 4 - left, ty + 3 - top), text, font=font, fill=(16, 24, 20))
            return cv2.cvtColor(np.asarray(pil), cv2.COLOR_RGB2BGR)
        except Exception:  # noqa: BLE001
            pass

    # cv2 的 Hershey 字体画不了中文，没有中文字体时退回英文标签。
    for item, color in items:
        x, y, _w, _h = item["bbox"]
        text = f"{item['class']} {item['confidence'] * 100:.0f}%"
        scale = 0.42 if width >= 240 else 0.32
        (tw, th), _ = cv2.getTextSize(text, cv2.FONT_HERSHEY_SIMPLEX, scale, 1)
        ty = y - th - 6 if y - th - 6 >= 0 else min(max(0, height - th - 6), y + 2)
        cv2.rectangle(image, (x, ty), (x + tw + 6, ty + th + 4), color, -1)
        cv2.putText(
            image, text, (x + 3, ty + th),
            cv2.FONT_HERSHEY_SIMPLEX, scale, (16, 24, 20), 1, cv2.LINE_AA,
        )
    return image
