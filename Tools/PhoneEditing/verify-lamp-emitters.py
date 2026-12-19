"""Read-only GLB/source audit for exact-revision lamp emitters; never runs Unity.

Uses real vertex positions and complete node transforms, then glTFast's X
handedness conversion. No pixels from this tool count as a Unity render.
"""
import argparse
import hashlib
import json
import pathlib
import struct

ROOT = pathlib.Path(__file__).resolve().parents[2]
IDENTITY = ((1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 1, 0), (0, 0, 0, 1))


def multiply(a, b):
    return tuple(tuple(sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)) for i in range(4))


def matrix(node):
    if "matrix" in node:
        m = node["matrix"]
        return tuple(tuple(m[j * 4 + i] for j in range(4)) for i in range(4))
    x, y, z, w = node.get("rotation", (0, 0, 0, 1))
    s = node.get("scale", (1, 1, 1))
    t = node.get("translation", (0, 0, 0))
    r = ((1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)),
         (2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)),
         (2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)))
    return tuple(tuple(r[i][j]*s[j] for j in range(3))+(t[i],) for i in range(3))+((0, 0, 0, 1),)


def read_glb(path):
    data = path.read_bytes()
    magic, version, length = struct.unpack_from("<III", data)
    assert magic == 0x46546C67 and version == 2 and length == len(data), path
    offset = 12
    chunks = {}
    while offset < length:
        size, kind = struct.unpack_from("<II", data, offset)
        chunks[kind] = data[offset+8:offset+8+size]
        offset += 8+size
    return data, json.loads(chunks[0x4E4F534A]), chunks[0x004E4942]


def mesh_bounds(path):
    raw, gltf, binary = read_glb(path)
    result = []

    def visit(index, parent):
        node = gltf["nodes"][index]
        pose = multiply(parent, matrix(node))
        if "mesh" in node:
            mesh = gltf["meshes"][node["mesh"]]
            for primitive in mesh["primitives"]:
                accessor = gltf["accessors"][primitive["attributes"]["POSITION"]]
                assert accessor["componentType"] == 5126 and accessor["type"] == "VEC3"
                view = gltf["bufferViews"][accessor["bufferView"]]
                base = view.get("byteOffset", 0)+accessor.get("byteOffset", 0)
                stride = view.get("byteStride", 12)
                points = []
                for n in range(accessor["count"]):
                    p = struct.unpack_from("<fff", binary, base+n*stride)+(1,)
                    v = [sum(pose[i][j]*p[j] for j in range(4)) for i in range(3)]
                    points.append((-v[0], v[1], v[2]))
                material = gltf["materials"][primitive["material"]]["name"]
                # Joined source meshes retain separate shade/bulb islands. Merge
                # seam copies by position, then walk triangle connectivity.
                keys = [tuple(round(v, 5) for v in p) for p in points]
                parents = {p: p for p in keys}
                def find(p):
                    while parents[p] != p:
                        parents[p] = parents[parents[p]]
                        p = parents[p]
                    return p
                indices = gltf["accessors"][primitive["indices"]]
                iv = gltf["bufferViews"][indices["bufferView"]]
                fmt = {5121: "B", 5123: "H", 5125: "I"}[indices["componentType"]]
                count = indices["count"]
                ids = struct.unpack_from("<"+fmt*count, binary, iv.get("byteOffset", 0)+indices.get("byteOffset", 0))
                for n in range(0, count, 3):
                    a, b, c = (find(keys[ids[n+i]]) for i in range(3))
                    parents[b] = a
                    parents[c] = a
                islands = {}
                for key, p in zip(keys, points):
                    islands.setdefault(find(key), []).append(p)
                components = [dict(minimum=[round(min(p[i] for p in group), 6) for i in range(3)],
                                   maximum=[round(max(p[i] for p in group), 6) for i in range(3)])
                              for group in islands.values() if len(group) >= 24]
                result.append(dict(node=node.get("name"), mesh=mesh.get("name"), material=material,
                                   minimum=[round(min(p[i] for p in points), 6) for i in range(3)],
                                   maximum=[round(max(p[i] for p in points), 6) for i in range(3)], components=components))
        for child in node.get("children", []):
            visit(child, pose)

    for node in gltf["scenes"][gltf.get("scene", 0)]["nodes"]:
        visit(node, IDENTITY)
    return hashlib.sha256(raw).hexdigest(), result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--payload-root", required=True, type=pathlib.Path)
    parser.add_argument("--catalogue", required=True, type=pathlib.Path)
    parser.add_argument("--inspect", action="store_true", help="Print actual mesh bounds before metadata authoring")
    parser.add_argument("--report", type=pathlib.Path)
    args = parser.parse_args()
    catalogue = json.loads(args.catalogue.read_text(encoding="utf-8-sig"))
    entries = catalogue["entries"] + catalogue.get("archivedEntries", [])
    lamps = [e for e in entries if e["category"] == "lighting"]
    definitions = json.loads((ROOT/"Assets/Resources/OisLampEmitters.json").read_text())["emitters"] if not args.inspect else []
    by_revision = {d["revision"]: d for d in definitions}
    report = []
    for entry in lamps:
        revision = entry["id"]+"@"+entry["version"]+"#"+entry["sha256"]
        sha, bounds = mesh_bounds(args.payload_root/(entry["file"]+".model"))
        assert sha == entry["sha256"], revision+" payload digest mismatch"
        item = dict(revision=revision, parts=bounds)
        if not args.inspect:
            d = by_revision[revision]
            assert d["lightType"] in ("Point", "Spot")
            assert 0 < d["intensity"] <= .5 and 0 < d["range"] <= 2.8
            assert 1800 <= d["temperatureKelvin"] <= 6500
            assert .001 <= d["glowRadius"] <= .04
            assert abs(sum(x*x for x in d["direction"])-1) < .001
            assert len(d["colour"]) == 3 and all(0 <= x <= 1 for x in d["colour"])
            matched = [p for p in bounds if p["material"] == d["sourceMaterial"] and
                       (not d.get("sourceMesh") or p["mesh"] == d["sourceMesh"])]
            assert matched, revision+" source shade/bulb absent"
            # Source-relative alignment is meaningful even for asymmetric/off-centre lamps.
            component = matched[0]["components"][d["sourceComponentIndex"]]
            assert component == d["sourceBounds"], revision+" source shade/bulb geometry changed"
            assert all(component["minimum"][i]-.002 <= d["position"][i] <= component["maximum"][i]+.002 for i in range(3)), revision+" emitter outside audited shade/bulb island"
            glow_components = d.get("glowSourceComponentIndices", [d["sourceComponentIndex"]])
            assert len(glow_components) == len(d["glowPositions"])
            for point, index in zip(d["glowPositions"], glow_components):
                c = matched[0]["components"][index]
                assert all(c["minimum"][i]-.002 <= point[i] <= c["maximum"][i]+.002 for i in range(3)), revision+" visual glow outside its bulb/shade island"
            item["emitter"] = d
            if entry["id"] == "ois.design.arc-shade-floor":
                previous = [0, entry["height"]*.78, 0]
                assert not all(component["minimum"][i] <= previous[i] <= component["maximum"][i] for i in range(3)), "Baseline source reproduction no longer demonstrates the arc defect"
                item["baselineGenericPosition"] = previous
                item["baselineMissMetres"] = round(sum((previous[i]-d["position"][i])**2 for i in range(3))**.5, 6)
        report.append(item)
    if not args.inspect:
        assert {r["revision"] for r in report} <= set(by_revision), "Missing exact lamp revision"
        factory = (ROOT/"Assets/OIS/Runtime/FurnitureLampEmitters.cs").read_text()
        component = (ROOT/"Assets/OIS/Runtime/FurnitureLampEmitter.cs").read_text()
        styles = (ROOT/"Assets/OIS/Runtime/OpeningStyleVisuals.cs").read_text()
        assert 'if (isPreview || !TryGet(asset, out var definition))' in factory
        assert 'LightShadows.None' in component and 'BudgetAllowed = false' in component
        assert all(term not in factory+component+styles for term in ['RenderSettings.', 'QualitySettings.', 'GraphicsSettings.', 'VolumeProfile', 'ambientIntensity'])
        for style in ['window.fixed', 'window.casement', 'window.sliding', 'door.plain', 'door.panel', 'door.glazed']:
            assert style in styles
        assert (ROOT/"Assets/Resources/OisLampBulbGlow.shader").exists()
        print(f"PASS: {len(report)} exact lamp payloads hashed, vertex-transformed, aligned and output-bounded. Run the lifecycle tests separately in Unity.")
    else:
        print(json.dumps(report, indent=2))
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(json.dumps(report, indent=2)+"\n", encoding="utf-8")


if __name__ == "__main__":
    main()
