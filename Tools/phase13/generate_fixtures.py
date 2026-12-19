"""Generate offline synthetic floor plans and scoring annotations.

Only Python and Pillow are needed. PGM files are upright grayscale input for
the desktop recognition runner. Production decoders should open sources/.
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass, field
from hashlib import md5
from io import BytesIO
import json
import math
from pathlib import Path
import random
import struct
from tempfile import gettempdir
import zlib

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageOps


Point = tuple[float, float]
Segment = tuple[Point, Point]
TOLERANCES = {
    "calibrationRelative": 0.02,
    "calibrationMetres": 0.05,
    "wallAngleDegrees": 5,
    "wallOffsetMetres": 0.15,
    "wallMinimumOverlapFraction": 0.8,
    "openingAngleDegrees": 5,
    "openingCenterMetres": 0.20,
    "openingLengthMetres": 0.20,
    "openingLengthRelative": 0.25,
}


@dataclass(frozen=True)
class Opening:
    wall: int
    offset: float
    length: float
    kind: str


@dataclass(frozen=True)
class Plan:
    outline: tuple[Point, ...]
    partitions: tuple[Segment, ...]
    openings: tuple[Opening, ...]
    rooms: int

    @property
    def walls(self) -> tuple[Segment, ...]:
        return tuple(zip(self.outline, self.outline[1:] + self.outline[:1])) + self.partitions

    def opening_span(self, opening: Opening) -> Segment:
        start, end = self.walls[opening.wall]
        distance = math.dist(start, end)
        assert 0 < opening.offset < opening.offset + opening.length < distance
        return tuple(
            tuple(round(a + (b - a) * along / distance, 4) for a, b in zip(start, end))
            for along in (opening.offset, opening.offset + opening.length)
        )

    @property
    def dimensions(self) -> Point:
        return max(x for x, _ in self.outline), max(y for _, y in self.outline)


def rectangle(width: float, height: float) -> tuple[Point, ...]:
    return (0, 0), (width, 0), (width, height), (0, height)


def door(wall: int, offset: float, length: float = 0.9) -> Opening:
    return Opening(wall, offset, length, "door")


def window(wall: int, offset: float, length: float = 1.25) -> Opening:
    return Opening(wall, offset, length, "window")


STUDIO = Plan(rectangle(6.6, 5.15), (), (door(2, 1.4), window(0, 2.15), window(1, 2.75)), 1)
TWO_ROOMS = Plan(
    rectangle(8.4, 5.6), (((3.75, 0), (3.75, 5.6)),),
    (door(4, 1.4), door(2, 2.15), window(0, 1.25), window(1, 1.8, 1.55)), 2,
)
THREE_ROOMS = Plan(
    rectangle(9.1, 6.1), (((4, 0), (4, 6.1)), ((4, 3.15), (9.1, 3.15))),
    (door(4, 1.45), door(5, 2.05), door(2, 6.1, 0.82), window(0, 5.05), window(3, 1.45)), 3,
)
FOUR_ROOMS = Plan(
    rectangle(9.6, 6.5), (((4.45, 0), (4.45, 6.5)), ((0, 2.75), (4.45, 2.75)),
                          ((4.45, 3.9), (9.6, 3.9))),
    (door(4, 1.22), door(4, 4.45), door(5, 2.1), door(6, 1.6),
     window(0, 1.6), window(1, 4.72, 1.21), window(2, 5.82)), 4,
)
L_SHAPE = Plan(
    ((0, 0), (8.7, 0), (8.7, 3.5), (5.8, 3.5), (5.8, 6.1), (0, 6.1)),
    (((3.35, 0), (3.35, 6.1)), ((3.35, 3.5), (5.8, 3.5))),
    (door(6, 1.25), door(7, 0.82), door(4, 3.1), window(1, 0.95), window(5, 2.4, 1.7)), 3,
)
STAIR_STEP = Plan(
    ((0, 0), (7.25, 0), (7.25, 2.0), (9.45, 2.0), (9.45, 5.85), (0, 5.85)),
    (((3.55, 0), (3.55, 5.85)), ((3.55, 2), (7.25, 2))),
    (door(6, 0.58, 0.82), door(6, 3.35), door(7, 1.38), window(3, 1.05), window(0, 4.7)), 3,
)
COURTYARD = Plan(
    ((0, 0), (10.2, 0), (10.2, 6.8), (7.25, 6.8),
     (7.25, 3.6), (3.5, 3.6), (3.5, 6.8), (0, 6.8)),
    (((3.5, 0), (3.5, 3.6)), ((7.25, 0), (7.25, 3.6))),
    (door(8, 1.5), door(9, 1.38), door(2, 0.95, 0.82),
     window(0, 4.7, 1.7), window(7, 1.1), window(1, 3.45)), 3,
)
CORRIDOR = Plan(
    rectangle(10.45, 6.25), (((0, 2.35), (10.45, 2.35)), ((0, 3.75), (10.45, 3.75)),
                             ((3.1, 0), (3.1, 2.35)), ((6.4, 3.75), (6.4, 6.25))),
    (door(1, 2.62), door(4, 1.12, 0.82), door(4, 4.7), door(5, 2.63), door(5, 8.12),
     window(0, 0.8), window(2, 1.8, 1.4), window(2, 7.25)), 5,
)


@dataclass
class Sheet:
    width: int
    height: int
    marks: list[tuple] = field(default_factory=list)

    def line(self, start: Point, end: Point, width: float = 1.0, gray: int = 30) -> None:
        self.marks.append(("line", gray, start, end, width))

    def fill(self, contour: tuple[Point, ...], gray: int) -> None:
        self.marks.append(("fill", gray, contour))

    def label(self, left: float, top: float, value: str, size: int, gray: int = 30) -> None:
        self.marks.append(("label", gray, left, top, value, size))

    def box(self, x: float, y: float, width: float, height: float, gray: int) -> None:
        contour = ((x, y), (x + width, y), (x + width, y + height), (x, y + height))
        for start, end in zip(contour, contour[1:] + contour[:1]):
            self.line(start, end, 1, gray)

    def raster(self) -> Image.Image:
        # Oversampling preserves the fine independent dimensions and swing strokes.
        resolution = 2
        image = Image.new("L", (self.width * resolution, self.height * resolution), 255)
        draw = ImageDraw.Draw(image)
        for kind, gray, *geometry in self.marks:
            if kind == "line":
                start, end, width = geometry
                points = [tuple(value * resolution for value in point) for point in (start, end)]
                draw.line(points, fill=gray, width=max(1, round(width * resolution)))
            elif kind == "fill":
                draw.polygon([(x * resolution, y * resolution) for x, y in geometry[0]], fill=gray)
            else:
                x, y, value, size = geometry
                draw.text((x * resolution, y * resolution), value, fill=gray, font_size=size * resolution)
        return image.resize((self.width, self.height), Image.Resampling.LANCZOS)

    def pdf_marks(self) -> bytes:
        lines = []
        for kind, gray, *geometry in self.marks:
            tone = gray / 255
            if kind == "line":
                (x0, y0), (x1, y1), width = geometry
                lines.append(f"{tone:.4f} G {width:.2f} w {x0:.3f} {y0:.3f} m {x1:.3f} {y1:.3f} l S")
            elif kind == "fill":
                (x0, y0), *rest = geometry[0]
                following = " ".join(f"{x:.3f} {y:.3f} l" for x, y in rest)
                lines.append(f"{tone:.4f} g {x0:.3f} {y0:.3f} m {following} h f")
            else:
                x, y, value, size = geometry
                escaped = value.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")
                lines.append(f"{tone:.4f} g BT /F1 {size} Tf 1 0 0 -1 {x:.3f} {y + size:.3f} Tm ({escaped}) Tj ET")
        return ("\n".join(lines) + "\n").encode("ascii")

    def geometric_marks(self) -> dict:
        strokes, fills = [], []
        for kind, gray, *geometry in self.marks:
            if kind == "line":
                start, end, width = geometry
                strokes.append({"start": start, "end": end, "widthPixels": width, "gray": gray})
            elif kind == "fill":
                fills.append({"contour": geometry[0], "gray": gray})
        return {"strokes": strokes, "fills": fills}


def perpendicular(a: Point, b: Point) -> Point:
    length = math.dist(a, b)
    return (b[1] - a[1]) / length, (a[0] - b[0]) / length


def moved(point: Point, direction: Point, distance: float) -> Point:
    return tuple(a + distance * b for a, b in zip(point, direction))


def wall_ink(sheet: Sheet, a: Point, b: Point, width: float, style: str, gray: int) -> None:
    normal = perpendicular(a, b)
    contour = (
        moved(a, normal, width / 2), moved(b, normal, width / 2),
        moved(b, normal, -width / 2), moved(a, normal, -width / 2),
    )
    if style == "filled":
        sheet.fill(contour, gray)
    else:
        edge = 2.2 if width > 13 else 1.75
        for start, end in zip(contour, contour[1:] + contour[:1]):
            sheet.line(start, end, edge, gray)


def opening_ink(
    sheet: Sheet, jamb: Point, other: Point, kind: str,
    wall_width: float, swing_direction: int, gray: int,
) -> None:
    normal = perpendicular(jamb, other)
    if kind == "window":
        for offset in (-wall_width / 4, wall_width / 4):
            sheet.line(moved(jamb, normal, offset), moved(other, normal, offset), 1.6, gray)
        return
    leaf_length = math.dist(jamb, other)
    corner = moved(jamb, normal, leaf_length * swing_direction)
    sheet.line(jamb, corner, 2.05, gray)
    for index in range(1, 15):
        before = math.pi * (index - 1) / 28
        after = math.pi * index / 28
        # The cosine component follows the wall from jamb to the other edge.
        first = tuple(j + (o - j) * math.cos(before) + (c - j) * math.sin(before)
                      for j, o, c in zip(jamb, other, corner))
        second = tuple(j + (o - j) * math.cos(after) + (c - j) * math.sin(after)
                       for j, o, c in zip(jamb, other, corner))
        sheet.line(first, second, 1.22, min(135, gray + 16))


def dimension_mark(sheet: Sheet, start: Point, end: Point, metres: float) -> dict:
    sheet.line(start, end, 1, 131)
    for x, y in (start, end):
        sheet.line((x - 5, y + 5), (x + 5, y - 5), 1.35, 103)
    mid = tuple((a + b) / 2 for a, b in zip(start, end))
    sheet.label(mid[0] + 7, mid[1] - 16, f"{metres:.2f} m", 11, 93)
    return {"start": start, "end": end, "metres": metres}


def floor_sheet(
    plan: Plan, label: str, scale: float, origin: Point, style: str, thickness: float, clutter: int,
    floor_level: int, gray: int = 23, duplicate: bool = False,
) -> tuple[Sheet, dict]:
    def pixel(point: Point) -> Point:
        return tuple(round(base + coordinate * scale, 3) for base, coordinate in zip(origin, point))

    width, height = plan.dimensions
    sheet = Sheet(math.ceil(pixel((width + 1.5, height))[0]), math.ceil(pixel((width, height + 1.5))[1]))
    sheet.label(36, 22, label, 20)
    sheet.label(37, 50, "SYNTHETIC MEASURED FLOOR PLAN", 12, 105)
    if duplicate:
        sheet.label(36, 70, "ARCHIVE COPY", 11, 113)
    for index, (a, b) in enumerate(plan.walls):
        wall_width = thickness * scale * (0.81 if index >= len(plan.outline) else 1)
        start = pixel(a)
        for opening in sorted((item for item in plan.openings if item.wall == index), key=lambda item: item.offset):
            jamb, other = map(pixel, plan.opening_span(opening))
            wall_ink(sheet, start, jamb, wall_width, style, gray)
            opening_ink(sheet, jamb, other, opening.kind, wall_width, -1 if index % 2 else 1, gray)
            start = other
        wall_ink(sheet, start, pixel(b), wall_width, style, gray)

    if clutter:
        sheet.label(*pixel((0.43, 0.65)), "STORAGE", 11, 140)
        sheet.label(*pixel((width * 0.65, 0.6)), "ROOM 02", 12, 132)
        x, y = pixel((0.58, 1.1))
        sheet.box(x, y, scale * 0.78, scale * 1.04, 144)
        sheet.box(x + scale * 0.09, y + scale * 0.14, scale * 0.58, scale * 0.23, 159)
    if clutter > 1:
        x, y = pixel((width * 0.57, 1.03))
        sheet.box(x, y, scale * 0.98, scale * 0.65, 127)
        sheet.box(x + scale * 0.24, y - scale * 0.28, scale * 0.36, scale * 0.28, 153)
        for index in range(5):
            x0, y0 = pixel((0.55 + index * 0.15, height - 0.8))
            sheet.line((x0, y0), (x0, y0 + scale * 0.47), 0.8, 148)

    # These perpendicular dimension chains remain distinct from the geometry to be scored.
    primary = dimension_mark(sheet, pixel((0, height + 0.51)), pixel((width, height + 0.51)), width)
    check = dimension_mark(sheet, pixel((width + 0.52, 0)), pixel((width + 0.52, height)), height)
    sheet.label(38, sheet.height - 22, "MILLIMETRE FIELD MEASUREMENTS CONVERTED TO METRES", 9, 121)
    annotation = {
        "label": label, "role": "duplicate" if duplicate else "floor", "floorLevel": floor_level,
        "metricOrigin": origin, "calibration": {"primary": primary, "check": check},
        "walls": [{"start": a, "end": b} for a, b in plan.walls],
        "openings": [
            {"kind": item.kind, "start": a, "end": b}
            for item in plan.openings for a, b in [plan.opening_span(item)]
        ],
        "expectedRooms": plan.rooms,
    }
    return sheet, annotation


def cover_sheet(label: str, lines: tuple[str, ...]) -> tuple[Sheet, dict]:
    sheet = Sheet(740, 580)
    sheet.label(40, 32, label, 23)
    for index, line in enumerate(lines):
        sheet.label(42, 90 + 32 * index, line, 14, 82)
    sheet.line((42, 72), (530, 72), 1, 121)
    return sheet, {"label": label, "role": "cover"}


def approximate_camera_projection(
    source: Point, output: Point, angle: float,
) -> tuple[Point, ...]:
    source_w, source_h = source
    output_w, output_h = output
    angle = math.radians(angle)
    return tuple(
        (output_w / 2 + x * math.cos(angle) - y * math.sin(angle),
         output_h / 2 + x * math.sin(angle) + y * math.cos(angle))
        for x, y in ((-source_w / 2, -source_h / 2), (source_w / 2, -source_h / 2),
                     (source_w / 2, source_h / 2), (-source_w / 2, source_h / 2))
    )


def corners(size: tuple[int, int]) -> tuple[Point, ...]:
    return ((0, 0), (size[0], 0), size, (0, size[1]))


def perspective(from_points: tuple[Point, ...], to_points: tuple[Point, ...]) -> list[float]:
    # Solve for Pillow's output-to-input coordinate mapping with pivoted elimination.
    rows = []
    for (x, y), (u, v) in zip(from_points, to_points):
        rows.extend(([x, y, 1, 0, 0, 0, -x * u, -y * u, u],
                     [0, 0, 0, x, y, 1, -x * v, -y * v, v]))
    for column in range(8):
        pivot = max(range(column, 8), key=lambda i: abs(rows[i][column]))
        rows[column], rows[pivot] = rows[pivot], rows[column]
        rows[column] = [value / rows[column][column] for value in rows[column]]
        for index, row in enumerate(rows):
            if index != column:
                factor = row[column]
                rows[index] = [a - factor * b for a, b in zip(row, rows[column])]
    return [row[-1] for row in rows]


def project_paper(image: Image.Image, size: tuple[int, int], quad: tuple[Point, ...], color: bool) -> Image.Image:
    coefficients = perspective(quad, corners(image.size))
    mask = Image.new("L", image.size, 255).transform(size, Image.Transform.PERSPECTIVE, coefficients)
    projected = image.transform(size, Image.Transform.PERSPECTIVE, coefficients, Image.Resampling.BICUBIC)
    if color:
        background = Image.linear_gradient("L").rotate(90).resize(size).point(lambda x: 39 + x // 6)
        desk = Image.merge("RGB", tuple(background.point(lambda x, bias=bias: x + bias) for bias in (18, 9, 0)))
        shadow = mask.filter(ImageFilter.GaussianBlur(16)).point(lambda x: x // 2)
        desk = Image.composite(Image.new("RGB", size, (21, 17, 15)), desk, shadow)
        return Image.composite(projected, desk, mask)
    return Image.composite(projected, Image.new("L", size, 239), mask)


def camera_tones(image: Image.Image, seed: int) -> Image.Image:
    gradient = Image.linear_gradient("L").rotate(90).resize(image.size).point(lambda x: 176 + x * 69 // 255)
    noise = Image.frombytes("L", image.size, random.Random(seed).randbytes(image.width * image.height))
    exposure = ImageChops.subtract(gradient, noise.point(lambda x: x // 32))
    gray = ImageChops.multiply(image, exposure).point(lambda x: 10 + x * 245 // 255)
    return Image.merge("RGB", (gray, gray.point(lambda x: max(0, x - 2)), gray.point(lambda x: max(0, x - 9))))


def straighten(image: Image.Image, size: tuple[int, int], quad: tuple[Point, ...]) -> Image.Image:
    return image.convert("L").transform(
        size, Image.Transform.PERSPECTIVE, perspective(corners(size), quad), Image.Resampling.BICUBIC
    )


@dataclass(frozen=True)
class PdfPage:
    width: int
    height: int
    commands: bytes
    jpeg: bytes | None = None
    jpeg_size: tuple[int, int] | None = None
    rotation: int = 0
    crop_origin: tuple[int, int] = (0, 0)

    @property
    def crop_box(self) -> tuple[int, int, int, int]:
        x, y = self.crop_origin
        if self.rotation == 90:
            return x, y, x + self.height, y + self.width
        return x, y, x + self.width, y + self.height


# Standard revision 2 encryption creates a real locked input with no external tooling.
# It is used only for the unsupported-encrypted-input fixture.
PASSWORD_PAD = bytes.fromhex("28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A")


def rc4(data: bytes, key: bytes) -> bytes:
    state = list(range(256))
    j = 0
    for i, value in enumerate(state):
        j = (j + value + key[i % len(key)]) % 256
        state[i], state[j] = state[j], value
    i = j = 0
    output = bytearray()
    for value in data:
        i = (i + 1) % 256
        j = (j + state[i]) % 256
        state[i], state[j] = state[j], state[i]
        output.append(value ^ state[(state[i] + state[j]) % 256])
    return bytes(output)


def pdf_hash(data: bytes) -> bytes:
    return md5(data, usedforsecurity=False).digest()


def write_pdf(
    path: Path, pages: list[PdfPage], password: str | None = None, *, page_labels: tuple[str, ...] = (),
) -> None:
    labels = ""
    if page_labels:
        assert len(page_labels) == len(pages)
        prefixes = " ".join(f"{i} << /P ({name}) >>" for i, name in enumerate(page_labels))
        labels = f" /PageLabels << /Nums [{prefixes}] >>"
    catalog = f"<< /Type /Catalog /Pages 2 0 R{labels} >>".encode("ascii")
    objects = [catalog, b"", b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    encrypt_ref = ""
    key = None
    if password is not None:
        user = (password.encode("ascii") + PASSWORD_PAD)[:32]
        owner = pdf_hash((b"phase13 fixture owner" + PASSWORD_PAD)[:32])[:5]
        owner_entry = rc4(user, owner)
        document_id = pdf_hash(path.name.encode("ascii"))
        key = pdf_hash(user + owner_entry + struct.pack("<i", -4) + document_id)[:5]
        user_entry = rc4(PASSWORD_PAD, key)
        objects.append(
            f"<< /Filter /Standard /V 1 /R 2 /Length 40 /O <{owner_entry.hex()}> /U <{user_entry.hex()}> /P -4 >>".encode()
        )
        encrypt_ref = f" /Encrypt 4 0 R /ID [<{document_id.hex()}><{document_id.hex()}>]"

    def add_stream(data: bytes, metadata: str) -> int:
        ref = len(objects) + 1
        if key:
            object_key = pdf_hash(key + ref.to_bytes(3, "little") + b"\x00\x00")[:len(key) + 5]
            data = rc4(data, object_key)
        objects.append(f"<< /Length {len(data)} {metadata} >>\nstream\n".encode() + data + b"\nendstream")
        return ref

    page_refs = []
    for page in pages:
        x0, y0, x1, y1 = page.crop_box
        if page.rotation == 90:
            transform = f"0 1 1 0 {x0} {y0} cm\n"
        else:
            transform = f"1 0 0 -1 {x0} {y1} cm\n"
        resources = "/Font << /F1 3 0 R >>"
        commands = page.commands
        if page.jpeg is not None:
            width, height = page.jpeg_size
            image_ref = add_stream(
                page.jpeg, f"/Type /XObject /Subtype /Image /Width {width} /Height {height} "
                "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /DCTDecode",
            )
            resources += f" /XObject << /Scan {image_ref} 0 R >>"
            commands = f"q {page.width} 0 0 {-page.height} 0 {page.height} cm /Scan Do Q\n".encode()
        content = add_stream(zlib.compress(b"q\n" + transform.encode() + commands + b"Q\n"), "/Filter /FlateDecode")
        media = f"0 0 {x1 + x0} {y1 + y0}"
        box = f"{x0} {y0} {x1} {y1}"
        page_refs.append(f"{len(objects) + 1} 0 R")
        objects.append(
            (f"<< /Type /Page /Parent 2 0 R /MediaBox [{media}] /CropBox [{box}] /Rotate {page.rotation} "
             f"/Resources << {resources} >> /Contents {content} 0 R >>").encode()
        )
    objects[1] = f"<< /Type /Pages /Kids [{' '.join(page_refs)}] /Count {len(pages)} >>".encode()
    pdf = bytearray(b"%PDF-1.4\n%\xf1\xeb\xfc\xdf\n")
    offsets = [0]
    for index, body in enumerate(objects, start=1):
        offsets.append(len(pdf))
        pdf.extend(f"{index} 0 obj\n".encode() + body + b"\nendobj\n")
    xref = len(pdf)
    pdf.extend(f"xref\n0 {len(offsets)}\n0000000000 65535 f \n".encode())
    for offset in offsets[1:]:
        pdf.extend(f"{offset:010d} 00000 n \n".encode())
    pdf.extend(f"trailer\n<< /Size {len(offsets)} /Root 1 0 R{encrypt_ref} >>\nstartxref\n{xref}\n%%EOF\n".encode())
    path.write_bytes(pdf)


def output_jpeg(image: Image.Image, quality: int, exif: Image.Exif | None = None) -> bytes:
    buffer = BytesIO()
    metadata = {"exif": exif} if exif is not None else {}
    image.save(buffer, "JPEG", quality=quality, subsampling=0, **metadata)
    return buffer.getvalue()


def decoded_jpeg(data: bytes) -> Image.Image:
    with Image.open(BytesIO(data)) as image:
        return ImageOps.exif_transpose(image).copy()


def write_json(path: Path, content: dict) -> None:
    with path.open("w", encoding="utf-8", newline="\n") as stream:
        json.dump(content, stream, indent=2, ensure_ascii=True, allow_nan=False)
        stream.write("\n")


def annotate_page(
    output: Path, doc_id: str, index: int, annotation: dict, normalized: Image.Image,
    normalization: dict, sidecar: dict | None = None,
) -> dict:
    stem = f"{doc_id}-page-{index + 1:02d}"
    raster_path = f"normalized/{stem}.pgm"
    normalized.convert("L").save(output / raster_path, "PPM")
    manifest_page = {
        "index": index, **annotation, "width": normalized.width, "height": normalized.height,
        "normalizedImage": raster_path, "normalization": normalization,
    }
    if sidecar is not None:
        sidecar_path = f"normalized/{stem}.vectors.json"
        write_json(output / sidecar_path, sidecar)
        manifest_page["vectorStrokes"] = sidecar_path
    return manifest_page


def import_document(
    output: Path, doc_id: str, group: str, extension: str, *, outcome: str = "propose", **extras,
) -> tuple[Path, dict]:
    relative_path = f"sources/{doc_id}.{extension}"
    return output / relative_path, {
        "id": doc_id, "path": relative_path, "format": extension, "group": group,
        "expectedOutcome": outcome, "pages": [], **extras,
    }


def build_pdf(
    output: Path, doc_id: str, source: list[tuple[Sheet, dict]], *,
    scanned: bool = False, rotation: int = 0, crop_origin: tuple[int, int] = (0, 0),
    scan_angle: float = 0, **extras,
) -> dict:
    path, document = import_document(output, doc_id, "raster" if scanned else "vector", "pdf", **extras)
    pdf_pages = []
    for index, (sheet, annotation) in enumerate(source):
        raster = sheet.raster()
        geometry = sheet.geometric_marks()
        details = {"mode": "pdfCropRotation", "pdfRotationDegrees": rotation}
        if scanned:
            geometry = None
            scan = raster
            if scan_angle:
                canvas = (raster.width + 84, raster.height + 84)
                quad = approximate_camera_projection(raster.size, canvas, scan_angle)
                scan = project_paper(raster, canvas, quad, False)
                details["quad"] = quad
                details["mode"] = "pdfCropRotationAndFourCorners"
            jpeg = output_jpeg(scan, 74 if scan_angle else 86)
            raster = decoded_jpeg(jpeg)
            if scan_angle:
                raster = straighten(raster, (sheet.width, sheet.height), quad)
            pdf_page = PdfPage(*scan.size, b"", jpeg, scan.size, rotation, crop_origin)
        else:
            pdf_page = PdfPage(sheet.width, sheet.height, sheet.pdf_marks(), rotation=rotation, crop_origin=crop_origin)
        details["pdfCropBox"] = pdf_page.crop_box
        details["uprightSourceSize"] = (pdf_page.width, pdf_page.height)
        pdf_pages.append(pdf_page)
        document["pages"].append(annotate_page(output, doc_id, index, annotation, raster, details, geometry))
    write_pdf(path, pdf_pages)
    return document


def build_image(
    output: Path, doc_id: str, source: tuple[Sheet, dict], extension: str, *,
    quality: int = 90, exif_rotation: bool = False, scan_angle: float = 0,
    camera_quad: tuple[Point, ...] | None = None, seed: int = 0, **extras,
) -> dict:
    path, document = import_document(output, doc_id, "photo" if camera_quad else "raster", extension, **extras)
    sheet, annotation = source
    raster = sheet.raster()
    source_image = raster
    details = {"mode": "identity"}
    calibration_quad = None
    if camera_quad is not None:
        canvas = raster.width + 220, raster.height + 190
        calibration_quad = tuple((x * canvas[0], y * canvas[1]) for x, y in camera_quad)
        source_image = project_paper(camera_tones(raster, seed), canvas, calibration_quad, True)
        details["mode"] = "fourCorners"
    elif scan_angle:
        # For this skewed capture, the two extra margins were measured in the original image.
        canvas = raster.width + 90, raster.height + 90
        calibration_quad = approximate_camera_projection(raster.size, canvas, scan_angle)
        source_image = project_paper(raster, canvas, calibration_quad, False)
        details["mode"] = "fourCorners"

    details["uprightSourceSize"] = source_image.size
    exif = None
    if exif_rotation:
        exif = Image.Exif()
        exif[274] = 6
        source_image = source_image.transpose(Image.Transpose.ROTATE_90)
        details["exifOrientation"] = 6
        details["mode"] = "exifAndFourCorners" if calibration_quad else "exif"
    if extension == "jpeg":
        path.write_bytes(output_jpeg(source_image, quality, exif))
    else:
        source_image.save(path, "PNG", compress_level=7)
    with Image.open(path) as source_file:
        normalized = ImageOps.exif_transpose(source_file)
        if calibration_quad:
            details["quad"] = calibration_quad
            normalized = straighten(normalized, raster.size, calibration_quad)
        document["pages"].append(annotate_page(output, doc_id, 0, annotation, normalized, details))
    return document


def ambiguous_sheet() -> tuple[Sheet, dict]:
    # It is intentionally unclear whether the gaps belong to a plan or to sketched boxes.
    sheet = Sheet(760, 570)
    sheet.label(36, 23, "PRELIMINARY - VERIFY ON SITE", 18, 107)
    sheet.label(38, 49, "SCALE NOT RECORDED", 13, 155)
    sheet.box(155, 120, 440, 270, 197)
    sheet.box(229, 185, 278, 159, 206)
    white = ((257, 365), (311, 365), (311, 417), (257, 417))
    sheet.fill(white, 255)
    sheet.line((305, 141), (437, 371), 1.6, 165)
    sheet.line((322, 145), (446, 361), 0.9, 202)
    sheet.line((150, 419), (437, 456), 0.9, 181)
    return sheet, {
        "label": "PRELIMINARY - VERIFY ON SITE", "role": "ambiguity",
        "walls": [], "openings": [],
        "reviewReason": "No known dimension, low-contrast overlapping lines, no reliable junctions",
    }


def rejection_cases(output: Path, pdf_source: Sheet) -> list[dict]:
    path, malformed = import_document(
        output, "18-malformed", "invalid", "pdf", outcome="reject", rejectionReason="malformedPdf",
    )
    path.write_bytes(b"%PDF-1.4\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>")
    path, oversized = import_document(
        output, "19-over-pixel-budget", "invalid", "png", outcome="reject", rejectionReason="pixelLimit",
    )
    Image.new("L", (6100, 4000), 248).save(path, "PNG", compress_level=6)
    path, locked = import_document(
        output, "20-locked", "invalid", "pdf", outcome="reject", rejectionReason="encryptedPdf",
    )
    write_pdf(path, [PdfPage(pdf_source.width, pdf_source.height, pdf_source.pdf_marks())], password="synthetic-locked")
    return [malformed, oversized, locked]


def generate(output: Path) -> None:
    (output / "sources").mkdir(parents=True, exist_ok=True)
    (output / "normalized").mkdir(parents=True, exist_ok=True)
    lower = floor_sheet(THREE_ROOMS, "LEVEL 01 - GROUND", 72, (84, 109), "filled", 0.23, 1, 1)
    upper = floor_sheet(L_SHAPE, "LEVEL 02 - UPPER", 66, (99, 115), "paired", 0.21, 1, 2)
    archive = floor_sheet(L_SHAPE, "LEVEL 02 - UPPER", 66, (99, 115), "paired", 0.21, 1, 2, duplicate=True)
    archive[1]["duplicateOf"] = 1
    cover = cover_sheet("RIVER ROW - DRAWING INDEX", ("01  GROUND FLOOR", "02  UPPER FLOOR", "ISSUE 03  MEASURED"))
    schedule = cover_sheet("WINDOW SCHEDULE", ("TYPE W1  1200 WIDE", "TYPE W2  1550 WIDE", "PLAN FOLLOWS ON NEXT SHEET"))
    # Keep the labeled PlayMode fixture outside the scored matrix, using the exact same drawing commands.
    acceptance = output / "acceptance"
    acceptance.mkdir(parents=True, exist_ok=True)
    write_pdf(acceptance / "river-row-labeled.pdf",
              [PdfPage(sheet.width, sheet.height, sheet.pdf_marks()) for sheet, _ in (cover, upper, lower)],
              page_labels=("Cover Sheet", "Upper Floor Plan", "Ground Floor Plan"))
    documents = [
        build_pdf(output, "01-vector-terrace", [
            floor_sheet(COURTYARD, "TERRACE LEVEL", 63, (96, 107), "filled", 0.205, 1, 1),
        ]),
        build_pdf(output, "02-vector-offices", [
            floor_sheet(CORRIDOR, "OFFICE LEVEL 01", 69, (110, 104), "paired", 0.225, 2, 1),
        ]),
        build_pdf(output, "03-vector-cropped-rotated", [
            floor_sheet(FOUR_ROOMS, "LEVEL 00 - GARDEN", 65, (83, 105), "filled", 0.20, 1, 0),
        ], rotation=90, crop_origin=(19, 26)),
        build_pdf(output, "04-vector-multipage", [cover, upper, lower, archive], collectionId="river-row"),
        build_pdf(output, "05-vector-split-basement", [
            floor_sheet(TWO_ROOMS, "LEVEL B1 - BASEMENT", 79, (87, 116), "paired", 0.26, 0, -1),
        ], collectionId="split-cottage"),
        build_pdf(output, "06-scan-split-upper", [
            floor_sheet(STAIR_STEP, "LEVEL 01 - GROUND", 68, (97, 108), "filled", 0.195, 1, 1),
        ], scanned=True, collectionId="split-cottage"),
        build_pdf(output, "07-scan-studio", [
            floor_sheet(STUDIO, "LEVEL 12 - STUDIO", 84, (108, 107), "filled", 0.19, 2, 12, gray=45),
        ], scanned=True),
        build_pdf(output, "08-scan-rotated", [
            floor_sheet(TWO_ROOMS, "LEVEL 04 - EAST WING", 64, (79, 109), "paired", 0.22, 1, 4, gray=37),
        ], scanned=True, rotation=90, crop_origin=(13, 23), scan_angle=-2.3),
        build_pdf(output, "09-scan-schedule", [
            schedule,
            floor_sheet(THREE_ROOMS, "LEVEL 07 - ANNEX", 75, (93, 108), "filled", 0.185, 2, 7, gray=36),
        ], scanned=True),
        build_image(output, "10-png-filled", floor_sheet(
            STAIR_STEP, "LEVEL 02 - SOUTH SUITE", 73, (111, 109), "filled", 0.22, 0, 2), "png"),
        build_image(output, "11-jpeg-double-line", floor_sheet(
            L_SHAPE, "LEVEL 10 - CORNER SUITE", 77, (81, 114), "paired", 0.21, 1, 10), "jpeg", quality=88),
        build_image(output, "12-png-partitions", floor_sheet(
            FOUR_ROOMS, "LEVEL 01 - CLASSROOMS", 82, (95, 105), "paired", 0.235, 2, 1, gray=26), "png"),
        build_image(output, "13-jpeg-rotated", floor_sheet(
            THREE_ROOMS, "LEVEL B2 - LOWER", 66, (101, 115), "filled", 0.205, 1, -2), "jpeg",
            exif_rotation=True, scan_angle=3.7, quality=81),
        build_image(output, "14-photo-straight", floor_sheet(
            TWO_ROOMS, "LEVEL 01 - FLAT A", 74, (91, 117), "filled", 0.22, 1, 1), "jpeg",
            camera_quad=((0.092, 0.106), (0.905, 0.106), (0.905, 0.894), (0.092, 0.894)), quality=86, seed=1314),
        build_image(output, "15-photo-skewed", floor_sheet(
            CORRIDOR, "LEVEL 03 - CLINIC", 71, (98, 114), "paired", 0.245, 2, 3, gray=28), "jpeg",
            camera_quad=((0.079, 0.13), (0.925, 0.04), (0.832, 0.89), (0.15, 0.914)), quality=78, seed=1315),
        build_image(output, "16-photo-perspective", floor_sheet(
            COURTYARD, "LEVEL 03 - COURTYARD", 62, (92, 110), "filled", 0.20, 2, 3, gray=47), "jpeg",
            camera_quad=((0.249, 0.103), (0.836, 0.228), (0.956, 0.939), (0.067, 0.746)), quality=74, seed=1316),
        build_image(output, "17-ambiguity", ambiguous_sheet(), "png", outcome="review"),
        *rejection_cases(output, lower[0]),
    ]
    assert len(documents) == len({document["id"] for document in documents}) == 20
    write_json(output / "manifest.json", {
        "version": 1,
        "coordinateConvention": "Normalized pixels and calibrated metres use x-right and y-down axes. "
                                "Metric origin is a normalized-pixel scoring datum.",
        "pdfPageIndexConvention": "Zero-based physical source order, regardless of floorLevel and role.",
        "tolerances": TOLERANCES,
        "documents": documents,
    })


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path(gettempdir()) / "ois-phase13-fixtures")
    args = parser.parse_args()
    generate(args.output.resolve())
    print(args.output.resolve() / "manifest.json")


if __name__ == "__main__":
    main()
