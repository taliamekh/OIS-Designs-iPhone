"""Recreate pinned original OIS wall maps. Floor maps use import-wood-maps.py."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess

from PIL import Image, ImageOps
from io import BytesIO

PIN = "8608f9c94039874ba1cd6fe99f26af7fc1580b5c"
WALLS = ("plaster", "limewash", "brick", "slats", "wallpaper", "tile")
SURFACES = "docs/coordination/material-candidates/maps"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def git(source, *args):
    return subprocess.check_output(["git", "-C", str(source), *args])


def read(source, name, expected=None):
    payload = (source / name).read_bytes()
    pointer = git(source, "show", f"{PIN}:{name}").decode("ascii")
    if not pointer.startswith("version https://git-lfs.github.com/spec/v1\n"):
        raise ValueError(f"Missing pinned LFS identity for {name}")
    pinned = pointer.splitlines()
    digest = sha(payload)
    if pinned[1] != f"oid sha256:{digest}" or pinned[2] != f"size {len(payload)}" or (expected and expected != digest):
        raise ValueError(f"Digest or length mismatch for {name}")
    return payload, digest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Hydrated OIS Designs checkout at the pinned commit")
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    source = args.source.resolve()
    if git(source, "rev-parse", "HEAD").decode().strip() != PIN:
        raise ValueError(f"Expected source commit {PIN}")
    dest = args.project / "Assets/OIS/SurfaceMaps"
    dest.mkdir(parents=True, exist_ok=True)
    records = []
    for name in WALLS:
        root = "mobile/assets/materials"
        for role in ("colour", "normal", "rough"):
            path = f"{root}/{name}-{role}.png"
            payload, digest = read(source, path)
            entry = {"path": path, "sha256": digest}
            with Image.open(BytesIO(payload)) as picture:
                if picture.size != (512, 512):
                    raise ValueError(f"Unexpected surface map size for {path}")
                if role == "rough":
                    output = dest / f"{name}-smoothness.png"
                    image = Image.new("RGBA", picture.size, (0, 0, 0, 255))
                    image.putalpha(ImageOps.invert(picture.convert("L")))
                    image.save(output)
                    entry["conversion"] = "URP metallic channel 0, smoothness alpha 1 - roughness"
                else:
                    output = dest / f"{name}-{role}.png"
                    output.write_bytes(payload)
            entry.update(output=output.name, outputSha256=sha(output.read_bytes()))
            records.append(entry)
    (dest / "source.json").write_text(json.dumps({
        "sourceCommit": PIN, "licence": "LicenseRef-OIS-Original-Project",
        "scope": "Original OIS wall maps only. Floor replacements are pinned in wood-source.json and mineral-source.json.", "maps": records,
    }, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(records)} verified maps for {len(WALLS)} textured walls")


if __name__ == "__main__":
    main()
