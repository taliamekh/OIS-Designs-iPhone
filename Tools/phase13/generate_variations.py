"""Build separate synthetic perturbation cases without modifying the frozen suite."""

import argparse
import json
import math
from pathlib import Path
from tempfile import gettempdir

from PIL import Image, ImageDraw, ImageFilter


def draw_floor(output, name, size, branch, scale, angle, thickness, paired, marks):
    """Draw a divided rectangular floor; wall endpoints and holes are in metres."""
    width, height = size
    doubled = 2
    radians = math.radians(angle)
    c, s = math.cos(radians), math.sin(radians)
    origin = (int(scale * .6) + 45, int(scale * .6) + 45)
    dimensions = (math.ceil(scale * width + 2 * origin[0]), math.ceil(scale * height + 2 * origin[1]))
    img = Image.new("L", tuple(v * doubled for v in dimensions), 245)
    draw = ImageDraw.Draw(img)

    def pixel(point):
        x, y = point
        return (origin[0] + scale * (c * x - s * y), origin[1] + scale * (s * x + c * y))

    def plot(point):
        return tuple(doubled * value for value in pixel(point))

    def line(a, b, pen, gray=33):
        draw.line([plot(a), plot(b)], fill=gray, width=max(1, round(pen * scale * doubled)))

    segments = [
        ((0, 0), (width, 0)), ((width, 0), (width, height)), ((0, height), (width, height)),
        ((0, 0), (0, height)), ((branch, 0), (branch, height)),
    ]
    openings = []
    for index, (a, b) in enumerate(segments):
        dx, dy = b[0] - a[0], b[1] - a[1]
        distance = math.hypot(dx, dy)
        ux, uy = dx / distance, dy / distance
        half = thickness * (.46 if index == 4 else .5)

        def at(along, cross=0):
            return (a[0] + ux * along - uy * cross, a[1] + uy * along + ux * cross)

        def wall(begin, end):
            points = [at(begin, -half), at(end, -half), at(end, half), at(begin, half)]
            if paired:
                for i in range(4):
                    line(points[i], points[(i + 1) % 4], .019)
            else:
                draw.polygon([plot(p) for p in points], fill=38)

        cursor = 0.0
        for _, start, end, kind in sorted(mark for mark in marks if mark[0] == index):
            wall(cursor, start)
            openings.append({"kind": kind, "start": at(start), "end": at(end)})
            if kind == "door":
                # The leaf is hinged from the far end without an arc.
                line(at(end), at(end, start - end), .021, 48)
            else:
                line(at(start, -half * .42), at(end, -half * .42), .015, 54)
                line(at(start, half * .48), at(end, half * .48), .019, 41)
            cursor = end
        wall(cursor, distance)

    # Off-wall thin furniture, with different aspect ratio from the frozen corpus.
    box = [(0.68, .72), (2.04, .72), (2.04, 1.55), (.68, 1.55)]
    for i in range(4):
        line(box[i], box[(i + 1) % 4], .015, 124)
    line((.75, .87), (1.86, .87), .012, 145)
    line((-.04, height + .38), (width + .08, height + .38), .013, 127)
    line((width + .53, -.1), (width + .53, height + .06), .017, 155)
    img = img.resize(dimensions, Image.Resampling.LANCZOS).filter(ImageFilter.GaussianBlur(.35))
    img.save(output / f"{name}.pgm", "PPM")

    def span(start, end, metres):
        return {"start": pixel(start), "end": pixel(end), "metres": metres}

    page = {
        "index": 0, "role": "floor", "width": dimensions[0], "height": dimensions[1],
        "normalizedImage": f"{name}.pgm", "metricOrigin": origin, "expectedRooms": 2,
        "calibration": {"primary": span((0, 0), (width, 0), width),
                        "check": span((width, 0), (width, height), height)},
        "walls": [{"start": a, "end": b} for a, b in segments], "openings": openings,
    }
    return {"id": name, "path": page["normalizedImage"], "group": "independent raster variation", "pages": [page]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frozen_manifest", type=Path, help="Read only its existing scoring tolerances.")
    parser.add_argument("--output", type=Path, default=Path(gettempdir()) / "ois-phase13-variations")
    args = parser.parse_args()
    output = args.output.resolve()
    if output == args.frozen_manifest.resolve().parent:
        parser.error("Choose a separate directory from the frozen manifest.")
    tolerances = json.loads(args.frozen_manifest.read_bytes())["tolerances"]
    output.mkdir(parents=True, exist_ok=True)
    documents = [
        draw_floor(output, "filled-rotated", (8.55, 5.26), 3.25, 92, 3.4, .17, False,
                   [(0, 5.2, 6.42, "window"), (3, 2.45, 4.02, "window"),
                    (2, 5.5, 6.36, "door"), (4, 2.10, 3.18, "door")]),
        draw_floor(output, "paired-low-resolution", (9.43, 5.83), 6.21, 57, -1.2, .205, True,
                   [(0, 2.17, 3.56, "window"), (1, 1.45, 2.53, "window"),
                    (2, 4.11, 5.01, "door"), (4, 3.54, 4.38, "door")]),
        draw_floor(output, "paired-large-preview", (7.1, 4.72), 2.45, 193, .8, .213, True,
                   [(0, 3.12, 4.18, "window"), (3, .68, 1.54, "door"),
                    (2, 1.05, 1.87, "window"), (4, 2.25, 3.12, "door")]),
    ]
    manifest = output / "manifest.json"
    manifest.write_text(json.dumps({"version": 1, "tolerances": tolerances, "documents": documents}, indent=2),
                        encoding="utf-8")
    print(manifest)


if __name__ == "__main__":
    main()
