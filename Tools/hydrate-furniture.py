"""Hydrate the verified OIS furniture snapshot for offline Unity builds."""

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
from io import BytesIO
import json
from pathlib import Path
import re
import shutil
import struct
import subprocess
import tempfile
from urllib.request import urlopen

from PIL import Image

COMMIT = "8608f9c94039874ba1cd6fe99f26af7fc1580b5c"
REPO = "taliamekh/OIS-Designs"
PINS = {
    "furniture/manifest.json": "edde7f8f2ba36c7757f555afdeed3f8da5715e886e8ae90952f40c1b20509fa0",
    "furniture/catalogue-v2/accepted-assets.json": "e4abd0b574236f47fa088d6c42e63189fe9cb82bcc8d3cc16be83dccc272b878",
    "furniture/releases/library-2026-11-10-r1/visual-decisions.json": "8fcf9dbe2b53d9307c26942efc3e6adede5b7a2605416c1805629b9e6bbcc3fc",
    "furniture/releases/library-2026-11-10-r1/completion-audit.json": "e84e082a1e0b8c4aa9915ebe11d5abd112f7ed707b3a971914c0a03b2f645165",
}
PILOT = {
    "chaise-return-sofa", "oval-trestle-coffee", "ladderback-dining",
    "glass-display-hutch", "cheval-dressing-mirror", "stair-storage-bunk",
    "kidney-hairpin-vanity", "triple-sleep-bunk", "desk-under-loft",
    "cane-head-bed", "cane-head-bed.size.king",
}
ROOT = Path(__file__).resolve().parents[1]
PAYLOAD = ROOT / "Assets/StreamingAssets/OisFurniture"
INDEX = ROOT / "Assets/Resources/OisFurnitureCatalogue.json"
LICENCE = "LicenseRef-OIS-Original-Project"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def require(condition, description):
    if not condition:
        raise ValueError(description)


def read_verified(path, expected, source=None, lfs=False):
    if source:
        data = (source / path).read_bytes()
    else:
        base = "media.githubusercontent.com/media" if lfs else "raw.githubusercontent.com"
        with urlopen(f"https://{base}/{REPO}/{COMMIT}/{path}", timeout=45) as response:
            data = response.read()
    require(digest(data) == expected, f"Digest mismatch: {path}")
    return data


def bundle(source, pilot):
    documents = [json.loads(read_verified(path, sha, source)) for path, sha in PINS.items()]
    manifest, accepted, decisions, audit = documents
    manifest_sha, _, ledger_sha, _ = PINS.values()
    require(manifest["catalogueVersion"] == accepted["catalogueVersion"] == "0.7.14", "Wrong catalogue version")
    require(audit["pass"] and accepted["manifestSha256"] == audit["manifestSha256"] == manifest_sha
            and accepted["reviewLedgerSha256"] == audit["reviewLedgerSha256"] == ledger_sha, "Audit binding failed")
    selected = [a for a in manifest["assets"] if a["qualityStatus"] in ("internally-accepted", "reviewed-variant")
                and a["licence"] == LICENCE and a["provenance"]["kind"] == "original-procedural"
                and a["provenance"]["thirdPartyGeometry"] is False and a["provenance"]["thirdPartyTextures"] is False]
    designs = [a for a in selected if a["countEligible"]]
    require(len(designs) == 346 and len(selected) == 439, "Pinned design or variant count changed")
    require({(a["id"], a["version"], a["sha256"]) for a in designs}
            == {(a["id"], a["version"], a["sha256"]) for a in accepted["assets"]}, "Acceptance snapshot differs")
    for column in ("designId", "familyId", "constructionKey", "geometryHash", "normalizedMirrorGeometryHash"):
        require(len({a[column] for a in designs}) == len(designs), f"Duplicate designs by {column}")
    wall_assets = [a for a in selected if a["placement"]["anchor"] == "wall"]
    require(len(wall_assets) == 7 and all(a["placement"]["anchor"] in ("wall", "floor") for a in selected),
            "Unexpected mount coverage")
    if pilot:
        selected = [a for a in selected if a["id"].removeprefix("ois.design.") in PILOT]
        require(len(selected) == len(PILOT), "A pilot revision is missing")

    checks = {(a["id"], a["version"], a["sha256"]): a for a in audit["assets"]}

    def hydrate(asset):
        asset_id, version, sha = (asset[k] for k in ("id", "version", "sha256"))
        require(re.fullmatch(r"[a-z0-9.-]+", asset_id) and re.fullmatch(r"[0-9.]+", version), asset_id)
        reviewed = decisions["decisions"][asset_id]
        row = checks[asset_id, version, sha]
        provenance = asset["provenance"]
        require(reviewed["status"] == "pass" and reviewed["version"] == version and reviewed["sha256"] == sha
                and row["sourceModelSha256"] == provenance["sourceModelSha256"]
                and row["countEligible"] == asset["countEligible"], f"Review mismatch: {asset_id}")
        thumbnail = asset["thumbnail"]
        original_thumbnail_sha = reviewed["imageSha256"][thumbnail]
        require(reviewed["memberBinding"]["frontSha256"] == original_thumbnail_sha, f"Review image: {asset_id}")
        if source:
            read_verified("furniture/" + asset["sourceModel"], row["sourceModelSha256"], source, lfs=True)
        filename = f"{asset_id}@{version}"
        model = read_verified("furniture/" + asset["file"], sha, source, lfs=True)
        magic, format_version, length, json_length, chunk = struct.unpack_from("<5I", model)
        require((magic, format_version, length, chunk) == (0x46546C67, 2, asset["bytes"], 0x4E4F534A)
                and length == len(model), f"Invalid GLB header: {asset_id}")
        gltf = json.loads(model[20:20 + json_length])
        materials = {m.get("name") for m in gltf.get("materials", [])}
        slots = [slot["id"] for slot in asset["materialSlots"] if slot["recolourable"]]
        require(gltf.get("meshes") and set(slots) <= materials and not gltf.get("extensionsRequired")
                and not any("uri" in item for key in ("images", "buffers") for item in gltf.get(key, [])),
                f"Mesh, slot or embedded dependency check failed: {asset_id}")
        original_thumbnail = read_verified("furniture/" + thumbnail, original_thumbnail_sha, source, lfs=True)
        with Image.open(BytesIO(original_thumbnail)) as picture:
            require(picture.format == "PNG", f"Invalid thumbnail: {asset_id}")
            picture = picture.convert("RGB")
            picture.thumbnail((256, 256), Image.Resampling.LANCZOS)
            encoded = BytesIO()
            picture.save(encoded, format="JPEG", quality=87, optimize=True, subsampling=0)
        preview = encoded.getvalue()
        (staging / (filename + ".model")).write_bytes(model)
        (staging / (filename + ".preview")).write_bytes(preview)
        lo, hi = asset["bounds"]["min"], asset["bounds"]["max"]
        require(asset["units"] == "metres" and abs(lo[1]) < .001, f"Floor pivot: {asset_id}")
        category, subtype = asset["category"], asset["subtype"]
        wall = asset["placement"]["anchor"] == "wall"
        # These two pinned assets require an explicit functional height. See the source mounting audit.
        height_reference = 0.318619 if asset_id.endswith(".wall-fold-breakfast") else 0.0
        height_required = wall and asset_id.endswith((".wall-fold-breakfast", ".rope-suspended-shelves"))
        elevation = asset["placement"].get("defaultElevationMetres", 0.5) if wall and not height_required else 0.0
        bed_type = next((kind for kind in ("bunk", "loft") if kind in subtype.split("-")), "standard")
        return {
            "id": asset_id, "version": version, "sha256": sha, "file": filename,
            "name": asset["name"], "designId": asset["designId"], "familyId": asset["familyId"],
            "variantOf": asset["variantOf"], "countEligible": asset["countEligible"],
            "category": category, "subtype": subtype, "theme": asset["theme"],
            "rooms": asset["roomTags"], "aliases": asset["searchAliases"],
            "bedSize": asset.get("bedSize"), "bedType": bed_type if category == "beds" else None,
            "materials": sorted(set(asset["materials"])), "colours": sorted(set(asset["colourTags"])), "slots": slots,
            "width": hi[0] - lo[0], "height": hi[1] - lo[1], "depth": hi[2] - lo[2],
            "minX": -hi[0], "maxX": -lo[0], "minZ": lo[2], "maxZ": hi[2],
            "triangles": asset["triangles"], "modelBytes": len(model), "thumbnailBytes": len(preview),
            "thumbnailSha256": digest(preview), "originalThumbnailSha256": original_thumbnail_sha,
            "wallMounted": wall, "mountElevation": elevation, "mountHeightReference": height_reference,
            "mountHeightRequired": height_required,
            "licence": LICENCE, "source": asset["file"], "sourceModel": asset["sourceModel"],
            "sourceModelSha256": row["sourceModelSha256"],
            "sourceSnapshot": provenance["sourceSnapshot"], "sourceSha256": provenance["sourceSha256"],
        }

    with tempfile.TemporaryDirectory(prefix="ois-furniture-", dir=ROOT) as temp:
        staging = Path(temp) / "OisFurniture"
        staging.mkdir()
        with ThreadPoolExecutor(max_workers=8) as pool:
            entries = list(pool.map(hydrate, sorted(selected, key=lambda a: a["id"])))
        index = {"version": "0.7.14", "sourceCommit": COMMIT, "manifestSha256": manifest_sha,
                 "reviewLedgerSha256": ledger_sha, "pilot": pilot, "entries": entries}
        PAYLOAD.parent.mkdir(parents=True, exist_ok=True)
        INDEX.parent.mkdir(parents=True, exist_ok=True)
        require(PAYLOAD.resolve().is_relative_to(ROOT), "Generated payload must stay in the Unity checkout")
        if PAYLOAD.exists():
            shutil.rmtree(PAYLOAD)
        staging.replace(PAYLOAD)
        INDEX.write_text(json.dumps(index, ensure_ascii=False, separators=(",", ":")) + "\n",
                         encoding="utf-8", newline="\n")
    distinct = [entry for entry in entries if entry["countEligible"]]
    print(f"{len(distinct)} distinct designs, {len(entries) - len(distinct)} variants, {sum(e['wallMounted'] for e in entries)} wall attachments")
    print(f"{sum(a['modelBytes'] for a in entries):,} GLB bytes, {sum(a['thumbnailBytes'] for a in entries):,} thumbnail bytes")
    print("Rooms", dict(sorted(Counter(a["rooms"][0] for a in distinct).items())))
    print("Themes", dict(sorted(Counter(a["theme"] for a in distinct).items())))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, help="Optional hydrated local copy at the exact pinned commit")
    parser.add_argument("--pilot", action="store_true", help="Hydrate only the 11 pilot models")
    args = parser.parse_args()
    if args.source:
        head = subprocess.check_output(["git", "-C", str(args.source), "rev-parse", "HEAD"], text=True).strip()
        require(head == COMMIT, f"Source HEAD must be {COMMIT}")
    bundle(args.source, args.pilot)
