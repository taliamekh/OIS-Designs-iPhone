#!/usr/bin/env python3
"""Add your static furniture from the Unity project root (Python 3.12, numpy, Pillow).

    python docs/examples/add_object.py my-chair
    python docs/examples/add_object.py my-chair --register
    python docs/examples/add_object.py my-chair --check

Offline environment alternative: uv run --offline --python 3.12 --with numpy
--with pillow python docs/examples/add_object.py my-chair [--register | --check]

my-chair contains model.glb, preview.png (512 x 512) and object.json, for example:
{"id":"ois.decor.my-chair", "name":"My chair", "version":"1.0.0", "category":"chairs",
 "subtype":"chair", "licence":"CC0-1.0", "source":"https://example.org/chair"}

Export metres, Y up, floor at Y=0, origin centred in X/Z. Bake all transforms.
Supported subset: GLB 2, one scene, flat identity mesh nodes, TRIANGLES, float
POSITION/NORMAL/TEXCOORD_0/TANGENT, optional unsigned indices, standard materials,
embedded PNG/JPEG textures. No external URIs, extensions, sparse accessors,
animation, skins, morph targets, cameras or lights. Re-export unsupported assets.
This intentionally small importer is not a complete glTF conformance validator.

Optional object.json fields: theme, rooms, aliases, materials, colours, slots,
designId, familyId, variantOf, bedSize, bedType, countEligible, wallMounted,
mountElevation, mountHeightReference, mountHeightRequired, supportSurfaces, solids.
slots are exact unique GLB material names (default [] means no tint choices).
Authored supportSurfaces use minX/maxX/minZ/maxZ/height. solids use
minX/maxX/minZ/maxZ/bottom/top. Both use OIS local metres AFTER X reflection.
Supports default to [], solids to null. Author these deliberately, never infer
load-bearing surfaces from the bounding box. Null solids leaves runtime geometry
in charge. No collision, visual quality or Unity import test is performed here.

Preview writes only entry.json, refusing a differing existing entry. Remove that
preview explicitly after changing inputs. --register requires the reviewed entry,
adds a NEW ID only and refuses existing payloads or catalogue disagreement.
Use a different ID for this example's variants. --check is read-only and requires
the preview, registered entry, both payloads and both catalogues to match.
Registration preserves existing source metadata and archived entries, updates the
manifest version to 2.2.0 and mirrors it to Resources. Close other catalogue writers
while registering. A lock excludes this script, rollback covers ordinary failures,
but a machine crash during multiple file writes needs manual recovery from Git.
"""

import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import struct
import sys

import numpy as np
from PIL import Image


def require(condition, message):
    if not condition:
        raise ValueError(message)


def load_json(data):
    def pairs(items):
        result = {}
        for key, value in items:
            require(key not in result, f"Duplicate JSON key: {key}")
            result[key] = value
        return result
    return json.loads(data, object_pairs_hook=pairs,
                      parse_constant=lambda s: require(False, f"Invalid number: {s}"))


def payload(value):
    return (json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False) + "\n").encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def integer(value, low=0):
    return type(value) is int and value >= low


def item(items, index):
    require(integer(index) and index < len(items), "GLB index out of range")
    return items[index]


def png(data):
    with Image.open(io.BytesIO(data)) as image:
        require(image.format == "PNG" and image.size == (512, 512),
                "preview.png must be a 512 x 512 PNG")
        require(getattr(image, "n_frames", 1) == 1, "Preview must be static")
        image.verify()


def geometry(data):
    require(len(data) >= 28, "Truncated GLB")
    magic, version, size = struct.unpack_from("<III", data)
    require(magic == 0x46546C67 and version == 2 and size == len(data), "Expected GLB 2")
    chunks = []
    offset = 12
    while offset < size:
        require(offset + 8 <= size, "Truncated GLB chunk")
        length, kind = struct.unpack_from("<II", data, offset)
        offset += 8
        require(length % 4 == 0 and offset + length <= size, "Invalid GLB chunk")
        chunks.append((kind, data[offset:offset + length]))
        offset += length
    require([c[0] for c in chunks] == [0x4E4F534A, 0x004E4942], "Need JSON and BIN chunks")
    g, binary = load_json(chunks[0][1]), chunks[1][1]
    require(g.get("asset", {}).get("version") == "2.0", "Expected glTF 2.0")
    require(g.get("asset", {}).get("minVersion", "2.0") == "2.0", "Unsupported minimum version")

    def static(value):
        if isinstance(value, dict):
            require(not any(k in value for k in ("extensions", "uri", "sparse", "targets")),
                    "External resources, extensions, sparse data and morph targets are unsupported")
            for v in value.values():
                static(v)
        elif isinstance(value, list):
            for v in value:
                static(v)
    static(g)
    require(not any(g.get(k) for k in ("extensionsUsed", "extensionsRequired", "animations", "skins", "cameras")),
            "Only static standard GLB supported")
    buffers = g.get("buffers", [])
    require(len(buffers) == 1 and integer(buffers[0].get("byteLength"), 1), "Need one embedded buffer")
    limit = buffers[0]["byteLength"]
    require(0 <= len(binary) - limit <= 3, "BIN size mismatch")
    views = g.get("bufferViews", [])
    for view in views:
        start, length = view.get("byteOffset", 0), view.get("byteLength")
        require(view.get("buffer") == 0 and integer(start) and integer(length, 1)
                and start + length <= limit, "Invalid buffer view")

    def accessor(index):
        a = item(g.get("accessors", []), index)
        view = item(views, a.get("bufferView"))
        dtype = {5121: "u1", 5123: "<u2", 5125: "<u4", 5126: "<f4"}.get(a.get("componentType"))
        width = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}.get(a.get("type"))
        require(dtype and width and not a.get("normalized", False), "Unsupported accessor format")
        count, start = a.get("count"), a.get("byteOffset", 0)
        unit = np.dtype(dtype).itemsize
        stride = view.get("byteStride", width * unit)
        require(integer(count, 1) and integer(start) and integer(stride, width * unit)
                and ("byteStride" not in view or 4 <= stride <= 252 and stride % 4 == 0)
                and start % unit == 0 and (view.get("byteOffset", 0) + start) % unit == 0
                and start + (count - 1) * stride + width * unit <= view["byteLength"],
                "Accessor exceeds its view or is misaligned")
        result = np.ndarray((count, width), dtype=dtype, buffer=binary,
                            offset=view.get("byteOffset", 0) + start, strides=(stride, unit))
        require(np.isfinite(result).all(), "Non-finite accessor")
        return result, a

    scenes, nodes = g.get("scenes", []), g.get("nodes", [])
    require(len(scenes) == 1 and g.get("scene", 0) == 0, "Export exactly one scene")
    roots = scenes[0].get("nodes", [])
    require(len(roots) == len(nodes) and len(set(roots)) == len(roots), "Export flat mesh nodes only")
    meshes, points, triangles, used_materials = g.get("meshes", []), [], 0, set()
    for index in roots:
        node = item(nodes, index)
        require(not any(k in node for k in ("children", "skin", "weights", "camera")), "Bake mesh hierarchy")
        for key, identity in (("translation", [0, 0, 0]), ("rotation", [0, 0, 0, 1]),
                              ("scale", [1, 1, 1]), ("matrix", np.eye(4).ravel().tolist())):
            require(node.get(key, identity) == identity, "Bake all node transforms before export")
        mesh = item(meshes, node.get("mesh"))
        require(not mesh.get("weights") and mesh.get("primitives"), "Need static triangle meshes")
        for primitive in mesh["primitives"]:
            require(primitive.get("mode", 4) == 4, "Only TRIANGLES supported")
            attrs = primitive.get("attributes", {})
            require("POSITION" in attrs and set(attrs) <= {"POSITION", "NORMAL", "TEXCOORD_0", "TANGENT"},
                    "Unsupported vertex attributes")
            p, a = accessor(attrs["POSITION"])
            require(a["componentType"] == 5126 and a["type"] == "VEC3", "POSITION must be float VEC3")
            for key in attrs.keys() - {"POSITION"}:
                values, meta = accessor(attrs[key])
                require(meta["componentType"] == 5126 and len(values) == len(p)
                        and meta["type"] == {"NORMAL": "VEC3", "TEXCOORD_0": "VEC2", "TANGENT": "VEC4"}[key],
                        "Invalid vertex attribute")
            if "indices" in primitive:
                indices, meta = accessor(primitive["indices"])
                require(meta["type"] == "SCALAR" and meta["componentType"] in (5121, 5123, 5125)
                        and int(indices.max()) < len(p), "Invalid triangle indices")
                selected = p[indices[:, 0]]
            else:
                selected = p
            require(len(selected) % 3 == 0, "Incomplete triangle")
            points.append(selected)
            triangles += len(selected) // 3
            if "material" in primitive:
                item(g.get("materials", []), primitive["material"])
                used_materials.add(primitive["material"])
    require(points and triangles > 0, "No triangles in scene")
    for image in g.get("images", []):
        view = item(views, image.get("bufferView"))
        require(image.get("mimeType") in ("image/png", "image/jpeg") and "byteStride" not in view,
                "Embed PNG/JPEG images")
        start = view.get("byteOffset", 0)
        with Image.open(io.BytesIO(binary[start:start + view["byteLength"]])) as decoded:
            require(decoded.format == {"image/png": "PNG", "image/jpeg": "JPEG"}[image["mimeType"]],
                    "Texture MIME mismatch")
            decoded.verify()
    for texture in g.get("textures", []):
        item(g.get("images", []), texture.get("source"))
        if "sampler" in texture:
            item(g.get("samplers", []), texture["sampler"])
    def texture_refs(value):
        if isinstance(value, dict):
            for key, v in value.items():
                if key.endswith("Texture"):
                    item(g.get("textures", []), v.get("index"))
                    require(v.get("texCoord", 0) == 0, "Only TEXCOORD_0 supported")
                texture_refs(v)
        elif isinstance(value, list):
            for v in value:
                texture_refs(v)
    texture_refs(g.get("materials", []))
    names = [g["materials"][i].get("name", "") for i in sorted(used_materials)]
    vertices = np.concatenate(points).astype(float)
    vertices[:, 0] *= -1  # glTFast's handedness conversion, once only
    low, high = vertices.min(axis=0), vertices.max(axis=0)
    require(np.all(high > low) and abs(low[1]) <= 1e-5
            and abs(high[0] + low[0]) <= 1e-5 and abs(high[2] + low[2]) <= 1e-5,
            "Centre X/Z and place lowest Y at zero, with positive size on every axis")
    return dict(width=float(high[0] - low[0]), depth=float(high[2] - low[2]),
                height=float(high[1] - low[1]), minX=float(low[0]), maxX=float(high[0]),
                minZ=float(low[2]), maxZ=float(high[2]), triangles=triangles), names


def make_entry(folder):
    model, preview = (folder / "model.glb").read_bytes(), (folder / "preview.png").read_bytes()
    png(preview)
    bounds, names = geometry(model)
    entry = load_json((folder / "object.json").read_bytes())
    require(isinstance(entry, dict), "object.json must be an object")
    required = {"id", "name", "version", "category", "subtype", "licence", "source"}
    strings = {"theme", "designId", "familyId", "variantOf", "bedSize", "bedType"}
    lists = {"rooms", "aliases", "materials", "colours", "slots"}
    booleans = {"countEligible", "wallMounted", "mountHeightRequired"}
    numbers = {"mountElevation", "mountHeightReference"}
    require(required <= entry.keys() and entry.keys() <= required | strings | lists | booleans | numbers | {"supportSurfaces", "solids"},
            "Missing required or unknown object.json fields (do not supply derived fields)")
    for key in required | strings:
        if key in entry:
            require(isinstance(entry[key], str) and entry[key].strip() and len(entry[key]) <= 2048,
                    f"{key} must be a nonempty string")
    require(entry["id"].startswith("ois.decor."), "Use an ID beginning with ois.decor. so Unity loads OisDecor")
    require(re.fullmatch(r"[a-z][a-z0-9]*(?:[.-][a-z0-9]+)*", entry["id"]) and len(entry["id"]) <= 64,
            "ID must be <=64 lowercase letters/digits separated by dots or hyphens")
    require(re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", entry["version"])
            and len(entry["version"]) <= 32, "Use numeric major.minor.patch without leading zeros")
    for key in lists:
        value = entry.setdefault(key, [])
        require(isinstance(value, list) and all(isinstance(v, str) and v.strip() for v in value)
                and len(value) == len(set(value)), f"{key} must be unique nonempty strings")
    require(all(names.count(slot) == 1 for slot in entry["slots"]), "Each tint slot must match one unique used material name")
    for key in booleans:
        require(type(entry.setdefault(key, False)) is bool, f"{key} must be boolean")
    require(not entry["countEligible"], "Keep countEligible false for custom objects")
    for key in numbers:
        v = entry.setdefault(key, 0)
        require(type(v) in (int, float) and np.isfinite(v) and v >= 0, f"{key} must be finite and nonnegative")
    entry.update(bounds)
    for key, vertical in (("supportSurfaces", {"height"}), ("solids", {"bottom", "top"})):
        boxes = entry.setdefault(key, [] if key == "supportSurfaces" else None)
        if boxes is None:
            require(key == "solids", "Supports must be an explicit list")
            continue
        require(isinstance(boxes, list) and (key != "solids" or 1 <= len(boxes) <= 64), "Invalid geometry list")
        for box in boxes:
            require(isinstance(box, dict) and box.keys() == {"minX", "maxX", "minZ", "maxZ"} | vertical,
                    f"Invalid {key} fields")
            require(all(type(v) in (int, float) and np.isfinite(v) for v in box.values()), "Invalid geometry number")
            require(all(entry[lo] - 1e-6 <= box[lo] < box[hi] <= entry[hi] + 1e-6
                        for lo, hi in (("minX", "maxX"), ("minZ", "maxZ"))), "Geometry exceeds model bounds")
            bottom, top = (box["bottom"], box["top"]) if key == "solids" else (0, box["height"])
            require(0 <= bottom < top <= entry["height"] + 1e-6, "Geometry exceeds model height")
    entry.update(file=entry["id"] + "@" + entry["version"], modelBytes=len(model),
                 thumbnailBytes=len(preview), sha256=digest(model), thumbnailSha256=digest(preview))
    return entry, model, preview


def run():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--register", action="store_true")
    mode.add_argument("--check", action="store_true")
    args = parser.parse_args()
    folder = args.folder.resolve(strict=True)
    entry, model, preview = make_entry(folder)
    entry_path = folder / "entry.json"
    if not args.register and not args.check:
        if entry_path.exists():
            require(load_json(entry_path.read_bytes()) == entry, "entry.json differs. Review changes and remove it explicitly")
        else:
            with entry_path.open("xb") as stream:
                stream.write(payload(entry))
        print(f"Preview: {entry_path} ({entry['triangles']} triangles)")
        return
    require(entry_path.exists() and load_json(entry_path.read_bytes()) == entry,
            "Generate and review a matching entry.json first")
    root = Path.cwd().resolve()
    out = root / "Assets/StreamingAssets/OisDecor"
    manifest_path = out / "manifest.json"
    resource_path = root / "Assets/Resources/OisDecorCatalogue.json"
    require((root / "ProjectSettings/ProjectVersion.txt").is_file(), "Run from the Unity project root")
    targets = [out / (entry["file"] + suffix) for suffix in (".model", ".preview")]
    for path in [manifest_path, resource_path, *targets]:
        require(path.resolve().is_relative_to(root) and not path.is_symlink(), "Project paths must stay inside project")
    lock = out / ".add-object.lock"
    # Check is read-only. Registration holds the lock throughout validation/write.
    handle = lock.open("xb") if args.register else None
    try:
        original = manifest_path.read_bytes()
        resource = resource_path.read_bytes()
        manifest = load_json(original)
        require(resource == original, "Catalogue copies disagree")
        require(manifest.get("version") in ("2.1.0", "2.2.0"), "Expected a 2.1.0 or 2.2.0 catalogue")
        require(isinstance(manifest.get("entries"), list) and isinstance(manifest.get("archivedEntries", []), list), "Invalid manifest lists")
        existing = manifest["entries"] + manifest.get("archivedEntries", [])
        if args.check:
            require(manifest.get("version") == "2.2.0" and manifest["entries"].count(entry) == 1,
                    "Matching registered 2.2.0 entry missing")
            require(sum(e.get("id", "").casefold() == entry["id"] for e in existing) == 1, "Duplicate ID")
            require(targets[0].read_bytes() == model and targets[1].read_bytes() == preview, "Registered bytes differ")
            print("Checked: entry, geometry, PNG, hashes, payloads and both catalogues match")
            return
        require(not any(e.get("id", "").casefold() == entry["id"] or e.get("file", "").casefold() == entry["file"] for e in existing),
                "ID/file already exists, including archives. Use a new ID")
        require(not any(p.exists() for p in targets), "Refusing payload overwrite")
        manifest["entries"].append(entry)
        manifest["version"] = "2.2.0"
        updated = payload(manifest)
        created = []
        try:
            for path, data in zip(targets, (model, preview)):
                with path.open("xb") as stream:
                    created.append(path)
                    stream.write(data)
            manifest_path.write_bytes(updated)
            resource_path.write_bytes(updated)
        except BaseException:
            manifest_path.write_bytes(original)
            resource_path.write_bytes(resource)
            for path in created:
                path.unlink()
            raise
        print(f"Registered {entry['file']}. Run the same command with --check")
    finally:
        if handle:
            handle.close()
            lock.unlink()


if __name__ == "__main__":
    try:
        run()
    except (ValueError, OSError, KeyError, TypeError, IndexError, AttributeError,
            OverflowError, RecursionError, struct.error) as error:
        sys.exit(f"Error: {error}")
