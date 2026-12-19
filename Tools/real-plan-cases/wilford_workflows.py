"""Keep the raw marker audit separate from explicit proportion-correction replays."""
import copy
import json
from pathlib import Path


def main():
    repository = Path(__file__).resolve().parents[2]
    inputs = repository / "inputs/internet-floor-plans"
    for route in ["images", "pdf"]:
        source = json.loads((inputs / f"wilford-measured-{route}-manifest.json").read_text(encoding="utf-8-sig"))
        variant = copy.deepcopy(source)
        variant["workflowVariant"] = (
            "Use the exact audited marker tips. Preserve the initial upstairs scale mismatch, "
            "then exercise the existing user-facing two-axis drawing-proportions correction."
        )
        for case in variant["cases"]:
            case["id"] += "-exact-markers-proportions-" + route
            for floor in case["floors"]:
                if floor["id"] == "first":
                    floor["correctAnisotropyFromSpans"] = True
        local = inputs / f"wilford-proportions-{route}-manifest.json"
        local.write_text(json.dumps(variant, indent=2), encoding="utf-8")
        variant["root"] = "../../inputs/internet-floor-plans"
        portable = repository / f"Tools/real-plan-cases/wilford-proportions-{route}.json"
        portable.write_text(json.dumps(variant, indent=2), encoding="utf-8")
        print(portable)


if __name__ == "__main__":
    main()
