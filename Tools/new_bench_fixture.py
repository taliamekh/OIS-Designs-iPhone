"""Generate the original one-metre glTF fixture used by the Phase 4 room."""
import json
import struct
from pathlib import Path

TARGET = Path(__file__).resolve().parents[1] / "Assets/OIS/Models/Bench.glb"
POSITIONS = []
NORMALS = []
INDICES = []
BINARY = bytearray()
VIEWS = []
ACCESSORS = []
PRIMITIVES = []


def box(x, y, z, width, height, depth):
    """Add a hard-edged solid cuboid with counterclockwise glTF faces."""
    a, b = (x, y, z), (x + width, y + height, z + depth)
    v = [
        (a[0], a[1], a[2]), (b[0], a[1], a[2]),
        (b[0], b[1], a[2]), (a[0], b[1], a[2]),
        (a[0], a[1], b[2]), (b[0], a[1], b[2]),
        (b[0], b[1], b[2]), (a[0], b[1], b[2]),
    ]
    faces = [
        ([0, 3, 2, 1], (0, 0, -1)), ([4, 5, 6, 7], (0, 0, 1)),
        ([0, 4, 7, 3], (-1, 0, 0)), ([1, 2, 6, 5], (1, 0, 0)),
        ([0, 1, 5, 4], (0, -1, 0)), ([3, 7, 6, 2], (0, 1, 0)),
    ]
    for corners, normal in faces:
        base = len(POSITIONS)
        POSITIONS.extend(v[i] for i in corners)
        NORMALS.extend([normal] * 4)
        INDICES.extend(base + i for i in (0, 1, 2, 0, 2, 3))


def accessor(rows, shape, component, target, bounds=False):
    values = [value for row in rows for value in row] if shape == "VEC3" else rows
    code = "f" if component == 5126 else "H"
    payload = struct.pack(f"<{len(values)}{code}", *values)
    VIEWS.append(dict(buffer=0, byteOffset=len(BINARY), byteLength=len(payload), target=target))
    BINARY.extend(payload)
    BINARY.extend(b"\0" * (-len(BINARY) % 4))
    entry = dict(bufferView=len(VIEWS) - 1, componentType=component, count=len(rows), type=shape)
    if bounds:
        entry.update(min=list(map(min, zip(*rows))), max=list(map(max, zip(*rows))))
    ACCESSORS.append(entry)
    return len(ACCESSORS) - 1


def finish_primitive(material):
    position = accessor(POSITIONS, "VEC3", 5126, 34962, bounds=True)
    normal = accessor(NORMALS, "VEC3", 5126, 34962)
    indices = accessor(INDICES, "SCALAR", 5123, 34963)
    PRIMITIVES.append(dict(attributes=dict(POSITION=position, NORMAL=normal), indices=indices, material=material))
    POSITIONS.clear()
    NORMALS.clear()
    INDICES.clear()


def main():
    for x in (-0.44, 0.37):
        for z in (-0.185, 0.125):
            box(x, 0, z, 0.065, 0.39, 0.065)
    box(-0.47, 0.34, -0.18, 0.94, 0.08, 0.35)
    box(-0.5, 0.40, -0.23, 1, 0.055, 0.46)
    box(0.295, 0.455, -0.23, 0.205, 0.026, 0.46)
    finish_primitive(0)
    box(-0.475, 0.455, -0.201, 0.738, 0.066, 0.402)
    finish_primitive(1)
    box(0.33, 0.481, -0.149, 0.134, 0.038, 0.232)
    finish_primitive(2)
    def surface(name, rgb, roughness):
        return dict(name=name, pbrMetallicRoughness=dict(baseColorFactor=[*rgb, 1], roughnessFactor=roughness, metallicFactor=0))
    model = dict(
        asset=dict(version="2.0", generator="OIS Phase 4 original bench fixture"),
        scenes=[dict(nodes=[0])], scene=0,
        nodes=[dict(name="Bench", children=[1]), dict(name="Asymmetric bench geometry", mesh=0)],
        meshes=[dict(name="Bench", primitives=PRIMITIVES)],
        materials=[surface("Oak", (.55, .32, .16), .63), surface("Linen", (.69, .65, .54), .88), surface("Tray", (.055, .19, .16), .54)],
        buffers=[dict(byteLength=len(BINARY))], bufferViews=VIEWS, accessors=ACCESSORS,
    )
    data = json.dumps(model, separators=(",", ":")).encode()
    data += b" " * (-len(data) % 4)
    header = struct.pack("<4sII", b"glTF", 2, 28 + len(data) + len(BINARY))
    TARGET.write_bytes(header + struct.pack("<I4s", len(data), b"JSON") + data
                       + struct.pack("<I4s", len(BINARY), b"BIN\0") + BINARY)


if __name__ == "__main__":
    main()
