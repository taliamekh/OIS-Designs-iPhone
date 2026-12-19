"""Compare local production-app reports with the separate public-plan annotations."""
import argparse
import json
from pathlib import Path
import re


def contains(polygon, point):
    x, y = point
    inside = False
    for a, b in zip(polygon, polygon[1:] + polygon[:1]):
        if (a[1] > y) != (b[1] > y):
            cross = a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1])
            if x < cross:
                inside = not inside
    return inside


def label_parts(name):
    text = re.sub(r"[^a-z0-9]+", " ", name.lower()).strip()
    aliases = {
        "bath": "bathroom", "shower room": "shower", "bed 1": "bedroom 1",
        "bed 2": "bedroom 2", "bed 3": "bedroom 3", "bed 4": "bedroom 4",
        "en suite": "ensuite", "st": "store", "stor": "store", "storage": "store",
        "l dry": "laundry", "ldry": "laundry", "pwd": "wc", "powder room": "wc",
        "living room": "living", "family room": "family", "media room": "media",
        "walk in robe": "wir", "butler s pantry": "pantry", "butlers pantry": "pantry",
    }
    return aliases.get(text, text)


def labels_match(actual, expected):
    if label_parts(actual) == label_parts(expected):
        return True
    # An open living/kitchen area may legitimately carry several source labels.
    combined = [label_parts(value) for value in actual.split("/")]
    return label_parts(expected) in combined


def scored_names(floor_report, truth):
    correct = []
    for room in truth.get("rooms", []):
        bounds = room["labelBoxNormalized"]
        point = ((bounds[0] + bounds[2]) / 2, (bounds[1] + bounds[3]) / 2)
        regions = [region for region in floor_report.get("proposedRegions", [])
                   if contains(region["polygon"], point)]
        if len(regions) == 1 and labels_match(regions[0]["name"], room["name"]):
            correct.append(room["name"])
    return correct


def room_target(floor):
    exact = floor.get("expectedEnclosedRooms")
    if exact is not None:
        return str(exact)
    bounds = floor.get("expectedEnclosedRoomsRange")
    return f"{bounds[0]}–{bounds[1]}" if bounds else "review"


def escape(value):
    return str(value).replace("|", "/").replace("\n", " ")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("latest", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    manifest = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
    before = {item["id"]: item for item in json.loads(args.baseline.read_text(encoding="utf-8-sig"))}
    after = {item["id"]: item for item in json.loads(args.latest.read_text(encoding="utf-8-sig"))}
    rows = []
    for case in manifest["cases"]:
        initial = before.get(case["id"], {})
        final = after.get(case["id"], {})
        initial_floors = {item["id"]: item for item in initial.get("floors", [])}
        final_floors = {item["id"]: item for item in final.get("floors", [])}
        for floor in case["floors"]:
            old = initial_floors.get(floor["id"], {})
            result = final_floors.get(floor["id"], {})
            correct = scored_names(result, floor)
            error = result.get("error") or result.get("acceptError") or final.get("error") or ""
            if len(floor.get("calibrationSpans", [])) < 2:
                status = "Missing independent scale"
            elif not final.get("savedReopened"):
                status = "Needs correction"
            else:
                status = "Editable partial layout"
            rows.append({
                "id": case["id"], "floor": floor["id"], "publisher": case["publisher"],
                "sourceUrl": case["sourcePageUrl"], "expectedRegions": room_target(floor),
                "beforeRooms": old.get("rooms", "—"), "afterRooms": result.get("rooms", "—"),
                "correctLabelCentres": len(correct), "expectedLabels": len(floor.get("rooms", [])),
                "correctLabels": correct, "created": bool(final.get("created")),
                "savedReopened": bool(final.get("savedReopened")),
                "recognizedMilliseconds": result.get("recognizeMs"),
                "scaleErrorMetres": result.get("checkErrorMetres"),
                "omittedOpenings": result.get("omittedOpenings", []),
                "error": error, "status": status,
            })
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.with_suffix(".json").write_text(json.dumps(rows, indent=2) + "\n", encoding="utf-8")
    text = [
        "# Production application results on public plans",
        "",
        "Counts describe wall-enclosed regions. The separate label score checks that an actual source-label "
        "centre lies in exactly one proposed polygon whose name agrees. This location check does not establish "
        "complete wall accuracy. The disposition requires the material layout review as well.",
        "",
        "| Source and floor | Expected regions | First run | Final run | Correct label centres | Saved/reopened | Disposition and error |",
        "| --- | ---: | ---: | ---: | ---: | --- | --- |",
    ]
    for row in rows:
        source = f"[{row['id']}]({row['sourceUrl']}) / {row['floor']}"
        disposition = row["status"] + (". " + row["error"] if row["error"] else "")
        text.append(
            f"| {source} | {row['expectedRegions']} | {row['beforeRooms']} | {row['afterRooms']} | "
            f"{row['correctLabelCentres']}/{row['expectedLabels']} | "
            f"{'Yes' if row['savedReopened'] else 'No'} | {escape(disposition)} |"
        )
    args.output.write_text("\n".join(text) + "\n", encoding="utf-8")
    print(f"Wrote {len(rows)} floor rows across {len(manifest['cases'])} distinct designs.")


if __name__ == "__main__":
    main()
