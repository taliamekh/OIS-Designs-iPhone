"""Build the synthetic, measured Phase 12 floor-plan fixtures."""

import argparse
from dataclasses import dataclass
import hashlib
from io import BytesIO
import json
import math
from pathlib import Path
import struct
import zlib

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFont, ImageOps
from pypdf import PdfReader, PdfWriter
from pypdf.annotations import Text
from pypdf.errors import PdfReadError
from reportlab.lib.colors import HexColor
from reportlab.lib.utils import ImageReader
from reportlab.pdfgen import canvas


WIDTH, HEIGHT = 1200, 800
PDF_DPI = 144
FILE_LIMIT = 25 * 1024 * 1024
PIXEL_LIMIT = 24_000_000
PASSWORD = "fixture-only"
INK = "#263341"
DIM = "#3a5c75"
PAPER = "#ffffff"


@dataclass(frozen=True)
class Floor:
    title: str
    number: str
    footprint: tuple[int, int, int, int]
    metres_per_px: float
    partition: int
    rooms: tuple[str, str, str]

    def endpoints(self, axis):
        left, top, right, bottom = self.footprint
        if axis == "horizontal":
            return (left, top - 49), (right, top - 49)
        return (left - 49, top), (left - 49, bottom)

    def measure(self, axis, point):
        start, end = self.endpoints(axis)
        metres = math.dist(start, end) * self.metres_per_px
        frame_start, frame_end = point(start), point(end)
        return {
            "startPx": frame_start,
            "endPx": frame_end,
            "lengthPx": round(math.dist(frame_start, frame_end), 3),
            "metres": round(metres, 5),
        }


def floor(title, number, bounds, scale, partition, rooms):
    return Floor(title, number, bounds, scale, partition, tuple(rooms.split("|")))


CEDAR = floor("Cedar cottage", "A101", (240, 236, 992, 654), .0125, 590, "Living|Kitchen|Bedroom")
LINDEN = floor("Linden flat", "A203", (225, 227, 1015, 631), .01, 690, "Studio|Bath|Storage")
PINE = floor("Pine annex", "A021", (282, 248, 991, 638), .015, 710, "Workshop|Office|Utility")
ASH = floor("Ash courtyard", "A108", (266, 243, 960, 641), .0125, 640, "Living|Garden room|Mudroom")
ROW_GROUND = floor("Row house - ground", "G01", (252, 246, 989, 656), .0125, 627, "Living|Kitchen|Dining")
ROW_UPPER = floor("Row house - upper", "U01", (252, 246, 989, 656), .0125, 683, "Main bedroom|Bath|Study")
ELM_GROUND = floor("Elm duplex - ground", "G11", (220, 241, 1008, 670), .01, 565, "Living|Kitchen|Den")
ELM_UPPER = floor("Elm duplex - upper", "U11", (220, 241, 1008, 670), .01, 650, "Main bedroom|Bath|Bedroom")
BIRCH = floor("Birch studio", "A302", (248, 243, 972, 644), .0125, 718, "Studio|Entry|Bath")
OAK = floor("Oak garden suite", "A202", (226, 227, 981, 642), .01, 615, "Living|Bedroom|Kitchen")
MAPLE = floor("Maple extension", "A006", (266, 241, 1010, 652), .0125, 706, "Family room|Study|Utility")
WILLOW = floor("Willow lane", "A114", (230, 250, 984, 656), .01, 631, "Living|Kitchen|Utility")
HAZEL = floor("Hazel bungalow", "A201", (240, 226, 1000, 646), .01, 622, "Dining|Kitchen|Bedroom")
SPRUCE = floor("Spruce loft", "A072", (251, 234, 980, 650), .0125, 540, "Workshop|Bath|Loft")
JUNIPER = floor("Juniper sketch", "SK01", (238, 225, 953, 643), .015, 660, "Existing?|Room A|Room B")


class VectorDrawing:
    def __init__(self, page):
        self.page = page

    @staticmethod
    def pdf_point(point):
        return point[0] / 2, (HEIGHT - point[1]) / 2

    def line(self, start, end, color=INK, width=1):
        self.page.setStrokeColor(HexColor(color))
        self.page.setLineWidth(width / 2)
        self.page.line(*self.pdf_point(start), *self.pdf_point(end))

    def text(self, point, value, size, color=INK):
        self.page.setFillColor(HexColor(color))
        self.page.setFont("Helvetica", size / 2)
        x, y = self.pdf_point((point[0], point[1] + size))
        self.page.drawString(x, y, value)


class RasterDrawing:
    def __init__(self, image, scale):
        self.draw = ImageDraw.Draw(image)
        self.scale = scale

    def pixel(self, point):
        return tuple(round(value * self.scale) for value in point)

    def line(self, start, end, color=INK, width=1):
        self.draw.line([self.pixel(start), self.pixel(end)], fill=color, width=max(1, round(width * self.scale)))

    def text(self, point, value, size, color=INK):
        font = ImageFont.load_default(size=round(size * self.scale))
        self.draw.text(self.pixel(point), value, fill=color, font=font, anchor="lt")


def floor_header(draw, title, number, subtitle):
    draw.text((100, 113), title, 32)
    draw.text((100, 152), subtitle, 15, DIM)
    draw.text((1013, 126), number, 23)
    draw.line((100, 706), (1100, 706), DIM)
    draw.text((100, 718), "SYNTHETIC PLAN  /  OIS IMPORT TEST", 13, DIM)
    draw.text((938, 718), "DISTANCES IN METRES", 13, DIM)


def draw_dimension(draw, plan, axis):
    start, end = plan.endpoints(axis)
    metric = plan.measure(axis, list)["metres"]
    draw.line(start, end, DIM, 2)
    for x, y in (start, end):
        draw.line((x - 7, y + 7), (x + 7, y - 7), DIM, 2)
    left, top, right, bottom = plan.footprint
    if axis == "horizontal":
        for x in (left, right):
            draw.line((x, top - 54), (x, top - 8), DIM)
        label = ((left + right) / 2 - 32, top - 75)
    else:
        for y in (top, bottom):
            draw.line((left - 54, y), (left - 8, y), DIM)
        label = (left - 131, (top + bottom) / 2 - 11)
    draw.text(label, f"{metric:g} m", 17, DIM)


def draw_plan(draw, plan, measured=True):
    subtitle = "As-built dimensions" if measured else "Field mark-up / dimensions pending"
    floor_header(draw, plan.title, plan.number, subtitle)
    left, top, right, bottom = plan.footprint
    x = plan.partition
    middle = (top + bottom) // 2 + (x % 49) - 24
    draw.line((left, top), (right, top), INK, 9)
    draw.line((right, top), (right, bottom), INK, 9)
    draw.line((right, bottom), (left + 156, bottom), INK, 9)
    draw.line((left + 82, bottom), (left, bottom), INK, 9)
    draw.line((left, bottom), (left, top), INK, 9)
    draw.line((x, top), (x, middle - 62), INK, 6)
    draw.line((x, middle), (x, middle + 38), INK, 6)
    draw.line((x, middle + 102), (x, bottom), INK, 6)
    draw.line((x, middle), (right, middle), INK, 6)
    draw.line((left + 82, bottom), (left + 126, bottom - 56), DIM, 2)
    draw.line((x, middle - 62), (x + 45, middle - 41), DIM, 2)
    draw.line((x, middle + 102), (x + 45, middle + 70), DIM, 2)
    for start, end in (((left + 104, top), (left + 229, top)), ((right, top + 55), (right, top + 132))):
        draw.line(start, end, PAPER, 7)
        draw.line(start, end, DIM, 2)
    draw.text((left + 41, (top + bottom) / 2), plan.rooms[0], 22)
    draw.text((x + 50, top + 64), plan.rooms[1], 22)
    draw.text((x + 50, bottom - 121), plan.rooms[2], 22)
    if measured:
        draw_dimension(draw, plan, "horizontal")
        draw_dimension(draw, plan, "vertical")


def raster(plan, scale=1, measured=True):
    size = round(WIDTH * scale), round(HEIGHT * scale)
    image = Image.new("RGB", size, PAPER)
    draw_plan(RasterDrawing(image, scale), plan, measured)
    return image


def pdf(pages):
    buffer = BytesIO()
    output = canvas.Canvas(buffer, pagesize=(WIDTH / 2, HEIGHT / 2), invariant=True)
    output.setTitle("Synthetic OIS Floor Plan Fixture")
    for content in pages:
        if isinstance(content, Floor):
            draw_plan(VectorDrawing(output), content)
        elif isinstance(content, Image.Image):
            output.drawImage(ImageReader(content), 0, 0, width=WIDTH / 2, height=HEIGHT / 2)
        else:
            draw = VectorDrawing(output)
            floor_header(draw, content, "A000", "General information")
            draw.text((104, 265), "Drawing register and general notes", 23)
            draw.text((104, 319), "Refer to the dimensioned floor sheets for measurements.", 18)
            draw.text((104, 364), "All sheets depict synthetic buildings created for importer testing.", 18)
        output.showPage()
    output.save()
    return buffer.getvalue()


def pdf_writer(data):
    return PdfWriter(clone_from=BytesIO(data))


def write_pdf(writer):
    buffer = BytesIO()
    writer.write(buffer)
    return buffer.getvalue()


def scan(plan):
    base = raster(plan).convert("L")
    base = ImageOps.colorize(base, "#404247", "#e8e5db")
    rng = np.random.default_rng(74081)
    rows, cols = np.indices((HEIGHT, WIDTH))
    noise = rng.normal(0, 3.0, rows.shape) + (cols / WIDTH - .5) * 11
    return Image.fromarray(np.uint8(np.clip(np.asarray(base) + noise[:, :, None], 0, 255)))


def homography(source, target):
    rows = []
    values = []
    for (x, y), (u, v) in zip(source, target):
        rows.extend(((x, y, 1, 0, 0, 0, -u * x, -u * y), (0, 0, 0, x, y, 1, -v * x, -v * y)))
        values.extend((u, v))
    return np.linalg.solve(rows, values)


def project(transform, point):
    a, b, c, d, e, f, g, h = transform
    x, y = point
    divisor = g * x + h * y + 1
    return [round((a * x + b * y + c) / divisor, 3), round((d * x + e * y + f) / divisor, 3)]


def photo(plan, corners, size, seed):
    sheet = ((0, 0), (WIDTH, 0), (WIDTH, HEIGHT), (0, HEIGHT))
    transform = homography(corners, sheet)
    base = ImageOps.colorize(raster(plan).convert("L"), "#273344", "#f6f1df").convert("RGBA")
    paper = base.transform(size, Image.Transform.PERSPECTIVE, transform, Image.Resampling.BICUBIC)
    rows, cols = np.indices((size[1], size[0]))
    rng = np.random.default_rng(seed)
    grain = rng.normal(0, 2.5, rows.shape) + (3 * np.sin(rows / 7))
    wood = np.array([121, 100, 81]) + grain[:, :, None]
    backdrop = Image.fromarray(np.uint8(np.clip(wood, 0, 255))).convert("RGBA")
    outline = ImageChops.offset(paper.getchannel("A"), 6, 9)
    backdrop.paste((76, 63, 51), mask=outline)
    result = Image.alpha_composite(backdrop, paper).convert("RGB")
    shade = rng.normal(0, 1.1, rows.shape) + 25 * (cols / size[0]) - 18 * (rows / size[1])
    result = Image.fromarray(np.uint8(np.clip(np.asarray(result) + shade[:, :, None], 0, 255)))
    return result, homography(sheet, corners)


def encode_image(image, kind, **options):
    buffer = BytesIO()
    image.save(buffer, format=kind, **options)
    return buffer.getvalue()


def measure_page(plan, number=1, frame="oriented-image", size=(WIDTH, HEIGHT), point=list, measured=True):
    return {
        "page": number,
        "label": plan.title,
        "role": "floor" if measured else "unverified-floor",
        "frame": frame,
        "sizePx": list(size),
        "calibration": plan.measure("horizontal", point) if measured else None,
        "independent": plan.measure("vertical", point) if measured else None,
    }


def pdf_page(plan, number=1, crop=(0, 0, WIDTH, HEIGHT), rotation=0):
    left, top, right, bottom = crop
    width, height = right - left, bottom - top

    def display_point(point):
        x, y = point[0] - left, point[1] - top
        if rotation == 90:
            return [height - y, x]
        if rotation == 270:
            return [y, width - x]
        return [x, y]

    size = (height, width) if rotation else (width, height)
    result = measure_page(plan, number, "displayed-pdf-at-144dpi", size, display_point)
    return {**result, "cropBoxInAuthoredPx": list(crop), "clockwiseRotationDegrees": rotation}


def photo_page(plan, corners, size, forward, rectification_required=True):
    result = measure_page(plan, frame="rectified-paper" if rectification_required else "oriented-image")
    if not rectification_required:
        result = measure_page(plan, size=size, point=lambda point: project(forward, point))
    result["photo"] = {
        "orientedImageSizePx": list(size),
        "cornersInOrientedImagePx": [list(corner) for corner in corners],
        "targetWidthToHeight": [3, 2],
        "requiresRectification": rectification_required,
        "calibrationInOrientedImage": plan.measure("horizontal", lambda point: project(forward, point)),
        "independentInOrientedImage": plan.measure("vertical", lambda point: project(forward, point)),
    }
    return result


def png_chunk(kind, content):
    checksum = zlib.crc32(content, zlib.crc32(kind))
    return struct.pack(">I", len(content)) + kind + content + struct.pack(">I", checksum)


def generate(root):
    cases = []

    def add(name, category, data, pages=None, rejection=None, folder="fixtures", **metadata):
        relative = f"{folder}/{name}"
        record = {
            "path": relative,
            "class": category,
            "expected": "reject" if rejection else "preview",
            "bytes": len(data),
            "sha256": hashlib.sha256(data).hexdigest(),
        }
        if pages is not None:
            record["pages"] = pages
        if rejection:
            record["reason"] = rejection
        cases.append({**record, **metadata})
        path = root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)

    add("01-vector-cottage.pdf", "vector", pdf([CEDAR]), [pdf_page(CEDAR)])
    add("02-scanned-flat.pdf", "raster", pdf([scan(LINDEN)]), [pdf_page(LINDEN)])
    rotated = pdf_writer(pdf([PINE]))
    rotated.pages[0].rotate(90)
    add("03-rotated-annex.pdf", "vector", write_pdf(rotated), [pdf_page(PINE, rotation=90)])
    cropped = pdf_writer(pdf([ASH]))
    crop = (80, 100, 1156, 761)
    x0, y0, x1, y1 = crop
    cropped.pages[0].cropbox.lower_left = x0 / 2, (HEIGHT - y1) / 2
    cropped.pages[0].cropbox.upper_right = x1 / 2, (HEIGHT - y0) / 2
    cropped.pages[0].rotate(270)
    add("04-offset-crop-rotated.pdf", "vector", write_pdf(cropped), [pdf_page(ASH, crop=crop, rotation=270)])

    pack = pdf_writer(pdf(["Cover", ROW_GROUND, ROW_UPPER]))
    for page_index, label in enumerate(("Cover", "Ground", "Upper")):
        pack.set_page_label(page_index, page_index, prefix=label)
    pack.add_annotation(1, Text(rect=(518, 141, 537, 159), text="Existing survey mark outside the measured spans."))
    add("05-annotated-two-floor-pack.pdf", "vector", write_pdf(pack), [
        {"page": 1, "label": "Cover", "role": "non-floor"},
        pdf_page(ROW_GROUND, 2),
        pdf_page(ROW_UPPER, 3),
    ], pdfPageLabels=["Cover", "Ground", "Upper"])

    add("06-duplex-ground.pdf", "vector", pdf([ELM_GROUND]), [pdf_page(ELM_GROUND)])
    add("07-duplex-upper.pdf", "vector", pdf([ELM_UPPER]), [pdf_page(ELM_UPPER)])

    image = raster(ELM_UPPER, 5)
    add("08-duplex-upper-24mp.png", "raster", encode_image(image, "PNG"), [
        measure_page(ELM_UPPER, size=image.size, point=lambda point: [coord * 5 for coord in point]),
    ])
    image = raster(BIRCH, 1.25)
    add("09-clean-studio.jpg", "raster", encode_image(image, "JPEG", quality=92), [
        measure_page(BIRCH, size=image.size, point=lambda point: [coord * 1.25 for coord in point]),
    ])

    size = (1430, 1040)
    corners = ((118, 117), (1318, 117), (1318, 917), (118, 917))
    image, forward = photo(OAK, corners, size, 901)
    add("10-straight-photo.png", "photo", encode_image(image, "PNG"), [photo_page(OAK, corners, size, forward, False)])

    image, forward = photo(MAPLE, corners, size, 902)
    orientation = Image.Exif()
    orientation[274] = 6
    encoded = image.transpose(Image.Transpose.ROTATE_90)
    add("11-exif-orientation-photo.jpg", "photo", encode_image(encoded, "JPEG", quality=90, exif=orientation), [
        photo_page(MAPLE, corners, size, forward, False),
    ], exifOrientation=6, encodedImageSizePx=list(encoded.size))

    size = (1460, 1110)
    corners = ((228, 169), (1243, 69), (1335, 910), (134, 1010))
    image, forward = photo(WILLOW, corners, size, 903)
    add("12-keystone-photo.jpg", "photo", encode_image(image, "JPEG", quality=92), [photo_page(WILLOW, corners, size, forward)])

    corners = ((154, 74), (1297, 177), (1142, 1021), (231, 861))
    image, forward = photo(HAZEL, corners, size, 904)
    add("13-oblique-photo.jpg", "photo", encode_image(image, "JPEG", quality=92), [photo_page(HAZEL, corners, size, forward)])

    sketch = ImageOps.colorize(raster(JUNIPER, measured=False).convert("L"), "#78736d", "#f0ece2")
    add("14-unmeasured-sketch.png", "raster", encode_image(sketch, "PNG"), [measure_page(JUNIPER, measured=False)],
        expectedScaleState="unverified", referenceOnlyMetres={
            axis: JUNIPER.measure(axis, list)["metres"] for axis in ("horizontal", "vertical")
        })

    pages = [f"Notes {number:02d}" for number in range(1, 20)]
    pack = pdf_writer(pdf([*pages, SPRUCE]))
    for page_index, label in enumerate([*pages, "Loft"]):
        pack.set_page_label(page_index, page_index, prefix=label)
    add("15-page-limit-20.pdf", "vector", write_pdf(pack), [
        *({"page": index, "label": label, "role": "non-floor"} for index, label in enumerate(pages, 1)),
        pdf_page(SPRUCE, 20),
    ], pdfPageLabels=[*pages, "Loft"])

    malformed = pdf([CEDAR]).split(b"xref", 1)[0]
    add("16-truncated.pdf", "invalid", malformed, rejection="malformed-pdf")

    encrypted = pdf_writer(pdf([CEDAR]))
    encrypted.encrypt(PASSWORD, owner_password="fixture-owner", algorithm="RC4-128")
    add("17-password-required.pdf", "invalid", write_pdf(encrypted), rejection="password-required")

    png = encode_image(raster(CEDAR), "PNG")
    padding = FILE_LIMIT + 1 - len(png) - 12
    over_bytes = png[:-12] + png_chunk(b"oiSt", b"\0" * padding) + png[-12:]
    add("18-over-byte.png", "invalid", over_bytes, rejection="file-too-large", folder="generated", encodedImageSizePx=[WIDTH, HEIGHT])

    add("19-over-pages-21.pdf", "invalid", pdf([CEDAR] * 21), rejection="too-many-pages", pdfPageCount=21)

    over_pixels = Image.new("RGB", (6000, 4001), PAPER)
    over_pixels.paste(raster(CEDAR), (0, 0))
    add("20-over-pixels.png", "invalid", encode_image(over_pixels, "PNG"), rejection="too-many-pixels", encodedImageSizePx=list(over_pixels.size))

    manifest = {
        "schemaVersion": 1,
        "limits": {"fileBytes": FILE_LIMIT, "pdfPages": 20, "imagePixels": PIXEL_LIMIT, "floors": 2, "previewMaxSidePx": 2048},
        "pdfReferenceDpi": PDF_DPI,
        "cases": cases,
        "floorAssignments": [
            {"scenario": "Multipage with cover skipped", "lower": ["05", 2], "upper": ["05", 3]},
            {"scenario": "Two separate PDFs", "lower": ["06", 1], "upper": ["07", 1]},
            {"scenario": "Mixed PDF and PNG", "lower": ["06", 1], "upper": ["08", 1]},
        ],
    }
    (root / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8", newline="\n")


def verify(root):
    manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
    cases = manifest["cases"]
    assert len(cases) == 20
    assert sum(case["expected"] == "preview" for case in cases) == 15
    for case in cases:
        path = root / case["path"]
        data = path.read_bytes()
        reason = case.get("reason")
        assert len(data) == case["bytes"], path
        assert hashlib.sha256(data).hexdigest() == case["sha256"], path
        assert (len(data) > FILE_LIMIT) == (reason == "file-too-large"), path
        for page in case.get("pages", []):
            calibration = page.get("calibration")
            if calibration is None:
                assert page["role"] in ("non-floor", "unverified-floor"), path
                continue
            independent = page["independent"]
            for span in (calibration, independent):
                for point in (span["startPx"], span["endPx"]):
                    assert all(0 <= coord <= size for coord, size in zip(point, page["sizePx"])), path
                assert span["lengthPx"] == round(math.dist(span["startPx"], span["endPx"]), 3), path
            expected = independent["metres"]
            measured = independent["lengthPx"] * calibration["metres"] / calibration["lengthPx"]
            assert abs(measured - expected) <= max(.02 * expected, .05), path
        if path.suffix == ".pdf":
            try:
                reader = PdfReader(BytesIO(data), strict=True)
            except PdfReadError:
                assert reason == "malformed-pdf", path
                continue
            assert reason != "malformed-pdf", path
            if reader.is_encrypted:
                assert reason == "password-required" and reader.decrypt(PASSWORD), path
                assert len(reader.pages) == 1, path
                continue
            assert reason != "password-required", path
            assert len(reader.pages) == case.get("pdfPageCount", len(case.get("pages", []))), path
            assert (len(reader.pages) > 20) == (reason == "too-many-pages"), path
            if "pdfPageLabels" in case:
                assert reader.page_labels == case["pdfPageLabels"], path
            if path.name.startswith("05-"):
                assert reader.pages[1].annotations[0].get_object()["/Subtype"] == "/Text", path
            for page in case.get("pages", []):
                if "sizePx" in page:
                    raw = reader.pages[page["page"] - 1]
                    assert bool(raw.images) == (case["class"] == "raster"), path
                    width, height = round(raw.cropbox.width * 2), round(raw.cropbox.height * 2)
                    assert raw.rotation == page["clockwiseRotationDegrees"], path
                    assert page["sizePx"] == ([height, width] if raw.rotation else [width, height]), path
        else:
            with Image.open(path) as image:
                image.verify()
            with Image.open(path) as image:
                assert (image.width * image.height > PIXEL_LIMIT) == (reason == "too-many-pixels"), path
                assert image.size == tuple(case.get("encodedImageSizePx", image.size)), path
                if case["expected"] == "preview":
                    assert image.getexif().get(274, 1) == case.get("exifOrientation", 1), path
                    page = case["pages"][0]
                    size = page.get("photo", {}).get("orientedImageSizePx", page["sizePx"])
                    assert ImageOps.exif_transpose(image).size == tuple(size), path
    print(f"Verified {len(cases)} fixture files against {root / 'manifest.json'}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parent)
    parser.add_argument("--verify-only", action="store_true", help="Reopen files and verify the existing manifest.")
    arguments = parser.parse_args()
    if not arguments.verify_only:
        generate(arguments.output)
    verify(arguments.output)


if __name__ == "__main__":
    main()
