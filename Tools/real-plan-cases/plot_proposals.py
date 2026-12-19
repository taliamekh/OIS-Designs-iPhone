"""Draw local diagnostic overlays of production proposals on their exact input raster."""
import argparse
import json
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("--case")
    parser.add_argument("--candidate", help="Candidate path to inspect instead of the selected interpretation")
    args = parser.parse_args()
    report = json.loads(args.report.read_text(encoding="utf-8-sig"))
    output = args.report.parent / (args.report.stem + "-overlays")
    output.mkdir(exist_ok=True)
    font_path = Path("C:/Windows/Fonts/arial.ttf")
    for case in report:
        if args.case and case["id"] != args.case:
            continue
        for floor in case.get("floors", []):
            if not floor.get("preparedImage"):
                continue
            image = Image.open(floor["preparedImage"]).convert("RGBA")
            wash = Image.new("RGBA", image.size)
            draw = ImageDraw.Draw(wash)
            width, height = image.size
            font = ImageFont.truetype(str(font_path), max(15, width // 65))
            regions = floor.get("proposedRegions", [])
            if args.candidate:
                candidate = next((item for item in floor.get("candidateGeometry", [])
                                  if item["path"] == args.candidate), None)
                if candidate is None:
                    continue
                regions = [{"index": i, "name": args.candidate, "polygon": polygon}
                           for i, polygon in enumerate(candidate["polygons"])]
            for region in regions:
                polygon = [(x * width, y * height) for x, y in region["polygon"]]
                draw.polygon(polygon, fill=(20, 115, 220, 25), outline=(0, 90, 230, 235), width=3)
                centre = (sum(p[0] for p in polygon) / len(polygon), sum(p[1] for p in polygon) / len(polygon))
                text = str(region["index"] + 1) + " " + region["name"]
                draw.text(centre, text, fill=(0, 40, 130), font=font,
                          stroke_width=2, stroke_fill=(255, 255, 255))
            image = Image.alpha_composite(image, wash).convert("RGB")
            safe = lambda value: "".join(c for c in value if c.isalnum())
            suffix = "-" + safe(args.candidate) if args.candidate else ""
            path = output / (safe(case["id"]) + "-" + safe(floor["id"]) + suffix + ".png")
            image.save(path)
            print(path)


if __name__ == "__main__":
    main()
