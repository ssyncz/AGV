"""Extract explicit millimetre tolerances and their locations on one drawing sheet."""

import re
import unicodedata
from decimal import Decimal
from functools import lru_cache
from io import BytesIO

import cv2
import numpy as np
from PIL import Image, ImageOps, UnidentifiedImageError

from .drawing_model import dimension_score


MAX_UPLOAD_BYTES = 12 * 1024 * 1024
MAX_IMAGE_PIXELS = 20_000_000
NUMBER = r"\d{1,8}(?:[.,]\d{1,6})?"
PREFIX = r"(?:\d{1,3}\s*[x×]\s*)?(?:[Øø⌀ΦφRr]\s*)?"
EXPLICIT = re.compile(
    rf"^(?P<name>{PREFIX}(?P<nominal>{NUMBER}))\s*"
    rf"(?:±\s*(?P<symmetric>{NUMBER})|"
    rf"\+\s*(?P<upper>{NUMBER})\s*/?\s*[-−]\s*(?P<lower>{NUMBER}))\s*(?:mm)?$",
    re.IGNORECASE,
)


class DrawingError(ValueError):
    pass


def parse_dimension(text):
    text = unicodedata.normalize("NFKC", text).strip()
    match = EXPLICIT.fullmatch(text)
    if not match:
        return None
    data = match.groupdict()
    nominal = Decimal(data["nominal"].replace(",", "."))
    lower_offset = Decimal((data["symmetric"] or data["lower"]).replace(",", "."))
    upper_offset = Decimal((data["symmetric"] or data["upper"]).replace(",", "."))
    return {
        "label": data["name"].strip(),
        "nominal": str(nominal),
        "lower": str(nominal - lower_offset),
        "upper": str(nominal + upper_offset),
    }


def sample_drawing():
    import pymupdf

    with pymupdf.open() as doc:
        page = doc.new_page(width=720, height=480)
        page.draw_rect(pymupdf.Rect(24, 24, 696, 456), width=1)
        page.insert_text((55, 67), "AGV FIRST ARTICLE / SHAFT A-01", fontsize=17)
        page.draw_rect(pymupdf.Rect(135, 190, 585, 290), width=1.6)
        page.draw_rect(pymupdf.Rect(135, 207, 224, 273), width=1.2)
        page.draw_line((112, 240), (604, 240), dashes="[8 4] 0")
        for a, b in [
            ((135, 181), (135, 135)), ((585, 181), (585, 135)),
            ((135, 150), (585, 150)), ((591, 190), (640, 190)),
            ((591, 290), (640, 290)), ((622, 190), (622, 290)),
            ((135, 300), (135, 338)), ((224, 300), (224, 338)),
            ((135, 325), (224, 325)),
        ]:
            page.draw_line(a, b, width=.6)
        page.insert_text((300, 141), "90.00 ±0.10", fontsize=15)
        page.insert_text((536, 178), "Ø20.00 ±0.05", fontsize=15)
        page.insert_text((138, 350), "18.00 +0.10/-0.05", fontsize=14)
        page.insert_text((55, 423), "A-01 / REV A / mm / DEMONSTRATION", fontsize=11)
        return doc.tobytes()


@lru_cache(maxsize=1)
def _ocr():
    try:
        from rapidocr_onnxruntime import RapidOCR
    except ImportError as exc:
        raise DrawingError("扫描图识别需要安装 rapidocr-onnxruntime。") from exc
    return RapidOCR(intra_op_num_threads=2, inter_op_num_threads=1)


def _pdf_image(data):
    import pymupdf

    try:
        with pymupdf.open(stream=data, filetype="pdf") as doc:
            if doc.needs_pass or len(doc) != 1:
                raise DrawingError("请使用无需密码的单页 PDF。")
            page = doc[0]
            rect = page.rect
            zoom = min(3.0, 3200 / max(rect.width, rect.height))
            pixmap = page.get_pixmap(matrix=pymupdf.Matrix(zoom, zoom), colorspace=pymupdf.csRGB)
            image = np.frombuffer(pixmap.samples, dtype=np.uint8).reshape(
                pixmap.height, pixmap.width, 3
            ).copy()
            lines = []
            for block in page.get_text("dict", flags=pymupdf.TEXTFLAGS_TEXT)["blocks"]:
                for line in block.get("lines", []):
                    text = "".join(span["text"] for span in line["spans"]).strip()
                    box = pymupdf.Rect(line["bbox"]) * page.rotation_matrix
                    lines.append((text, (box.x0 / rect.width, box.y0 / rect.height,
                                         box.x1 / rect.width, box.y1 / rect.height)))
            return image, lines
    except (pymupdf.FileDataError, RuntimeError, ZeroDivisionError) as exc:
        raise DrawingError("无法读取这份 PDF 图纸。") from exc


def _scan_image(data):
    try:
        with Image.open(BytesIO(data)) as original:
            if original.format not in {"PNG", "JPEG"} or original.width * original.height > MAX_IMAGE_PIXELS:
                raise DrawingError("请上传尺寸合理的 PNG 或 JPEG 图纸。")
            image = ImageOps.exif_transpose(original).convert("RGBA")
            canvas = Image.new("RGBA", image.size, "white")
            canvas.alpha_composite(image)
            canvas.thumbnail((3200, 3200))
            return np.asarray(canvas.convert("RGB"))
    except (OSError, UnidentifiedImageError, Image.DecompressionBombError) as exc:
        raise DrawingError("无法读取图纸图片。") from exc


def _scan_lines(image):
    height, width = image.shape[:2]
    detections, _ = _ocr()(cv2.cvtColor(image, cv2.COLOR_RGB2BGR))
    for points, text, _ in detections or []:
        xs, ys = zip(*points)
        yield text.strip(), (min(xs) / width, min(ys) / height, max(xs) / width, max(ys) / height)


def read_drawing(data):
    if not data or len(data) > MAX_UPLOAD_BYTES:
        raise DrawingError("图纸文件不能为空，大小上限为 12 MB。")
    is_pdf = data.startswith(b"%PDF-")
    image, lines = _pdf_image(data) if is_pdf else (_scan_image(data), [])
    mode = "pdf_text" if any(parse_dimension(text) for text, _ in lines) else "ocr"
    if mode == "ocr":
        lines = list(_scan_lines(image))
    gray = cv2.cvtColor(image, cv2.COLOR_RGB2GRAY)
    candidates = []
    for text, raw_box in lines:
        if not text or not any(char.isdigit() for char in text):
            continue
        box = [round(max(0., min(1., value)), 5) for value in raw_box]
        if box[2] <= box[0] or box[3] <= box[1]:
            continue
        parsed = parse_dimension(text)
        score = dimension_score(gray, box)
        if not parsed and not ((score is not None and score >= .5) or "±" in text):
            continue
        candidates.append({"text": text[:160], "box": box, "score": score, "dimension": parsed})
    candidates.sort(key=lambda row: (row["dimension"] is not None, row["score"] or 0), reverse=True)
    preview = BytesIO()
    Image.fromarray(image).save(preview, format="PNG")
    return preview.getvalue(), mode, [
        dict(item, id=index) for index, item in enumerate(candidates[:60], 1)
    ]
