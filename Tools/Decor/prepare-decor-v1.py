"""Author small original decor assets. No network, Unity, Blender or GPU required.

Y-up metres, bottom at zero, centred X/Z, +Z against mounting wall. GLB and
PNG bytes use the existing offline .model/.preview conventions in a separate
additive source. The validated 439-entry catalogue is never opened for writing.
"""
import hashlib
import io
import json
import math
from pathlib import Path
import struct

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Assets/StreamingAssets/OisDecor"
EVIDENCE = ROOT / "docs/editor-redesign/decor"
VERSION = "1.0.0"
MATERIALS = {
    "stoneware": (0.81, 0.77, 0.65), "porcelain": (0.94, 0.91, 0.83),
    "tea": (0.29, 0.14, 0.06), "petals": (0.78, 0.58, 0.51),
    "cream-petals": (0.94, 0.88, 0.66), "flower-center": (0.83, 0.62, 0.20),
    "stem": (0.26, 0.39, 0.22), "oak": (0.65, 0.47, 0.29),
    "orange": (0.92, 0.40, 0.08), "lemon": (0.91, 0.75, 0.15),
    "clock-face": (0.93, 0.91, 0.83), "clock-hands": (0.16, 0.20, 0.17),
    "brass": (0.62, 0.48, 0.25),
}


class Model:
    def __init__(self, slug, title, subtype):
        self.slug, self.title, self.subtype = slug, title, subtype
        self.parts = []
        self.mount = False
        self.elevation = 0.0
        self.reference = 0.0
        self.surfaces = []
        self.solids = None

    def mesh(self, name, vertices, faces, material):
        self.parts.append((name, np.asarray(vertices, dtype=np.float64), np.asarray(faces, dtype=np.int32), material))

    def lathe(self, name, profile, material, center=(0, 0, 0), segments=32):
        vertices = [(r * math.cos(j * 2 * math.pi / segments) + center[0], y + center[1],
                     r * math.sin(j * 2 * math.pi / segments) + center[2]) for y, r in profile for j in range(segments)]
        faces = []
        for k in range(len(profile) - 1):
            for j in range(segments):
                a, b = k * segments + j, k * segments + (j + 1) % segments
                c, d = b + segments, a + segments
                faces.extend([(a, c, b), (a, d, c)])
        self.mesh(name, vertices, faces, material)

    def ellipsoid(self, name, center, radii, material, rings=8, segments=16):
        vertices = []
        for k in range(rings + 1):
            phi = math.pi * k / rings
            for j in range(segments):
                theta = 2 * math.pi * j / segments
                vertices.append(np.asarray(center) + np.asarray(radii) *
                                (math.sin(phi) * math.cos(theta), math.cos(phi), math.sin(phi) * math.sin(theta)))
        faces = []
        for k in range(rings):
            for j in range(segments):
                a, b = k * segments + j, k * segments + (j + 1) % segments
                faces.extend([(a, b, b + segments), (a, b + segments, a + segments)])
        self.mesh(name, vertices, faces, material)

    def box(self, name, center, size, material, angle=0):
        vertices = np.asarray([(x, y, z) for x in (-.5, .5) for y in (-.5, .5) for z in (-.5, .5)]) * size
        c, s = math.cos(angle), math.sin(angle)
        rotation = np.asarray([[c, -s, 0], [s, c, 0], [0, 0, 1]])
        vertices = vertices @ rotation.T + center
        faces = [(0, 3, 1), (0, 2, 3), (4, 5, 7), (4, 7, 6), (0, 1, 5), (0, 5, 4),
                 (2, 6, 7), (2, 7, 3), (0, 4, 6), (0, 6, 2), (1, 3, 7), (1, 7, 5)]
        self.mesh(name, vertices, faces, material)

    def torus(self, name, center, radius, tube, material, plane="xz", segments=28):
        vertices, faces = [], []
        for i in range(segments):
            a = i * 2 * math.pi / segments
            for j in range(8):
                b = j * 2 * math.pi / 8
                r = radius + tube * math.cos(b)
                point = (r * math.cos(a), tube * math.sin(b), r * math.sin(a))
                if plane == "xy": point = (point[0], point[2], point[1])
                vertices.append(np.asarray(point) + center)
        for i in range(segments):
            for j in range(8):
                a, b = i * 8 + j, ((i + 1) % segments) * 8 + j
                c, d = ((i + 1) % segments) * 8 + (j + 1) % 8, i * 8 + (j + 1) % 8
                faces.extend([(a, b, c), (a, c, d)])
        self.mesh(name, vertices, faces, material)


def assets():
    vase = Model("stoneware-vase", "Stoneware bud vase", "vase")
    vase.lathe("Hollow stoneware vase", [(0, 0), (0, .052), (.025, .063), (.095, .080),
        (.18, .071), (.235, .038), (.28, .031), (.28, .025), (.24, .031), (.18, .062), (.09, .069), (.018, .043), (.018, 0)], "stoneware")

    flowers = Model("meadow-flowers", "Meadow flowers in a vase", "flowers")
    flowers.lathe("Bud vase", [(0, 0), (0, .045), (.025, .058), (.13, .06), (.18, .032), (.18, .024), (.02, .031), (.02, 0)], "porcelain")
    blooms = [(-.08, .39, .025), (.065, .43, .015), (0, .48, -.035), (.105, .35, -.025), (-.04, .34, -.065)]
    for i, (x, y, z) in enumerate(blooms):
        flowers.ellipsoid("Leaf " + str(i), (x * .45 + .018, y * .67, z * .45), (.034, .007, .015), "stem", rings=4, segments=12)
        flowers.ellipsoid("Flower center " + str(i), (x, y, z), (.014, .012, .014), "flower-center", rings=5, segments=12)
        # Slender stem reaches its flower, including the splayed upper section.
        stem_start = np.asarray((x * .45, .16, z * .45)); stem_end = np.asarray((x, y, z))
        direction = stem_end - stem_start; axis = direction / np.linalg.norm(direction)
        side = np.cross(axis, np.asarray((1, 0, 0))); side /= np.linalg.norm(side)
        other = np.cross(axis, side)
        vertices = [point + .0025 * (math.cos(j * math.pi / 4) * side + math.sin(j * math.pi / 4) * other)
                    for point in (stem_start, stem_end) for j in range(8)]
        faces = [(j, (j + 1) % 8, (j + 1) % 8 + 8) for j in range(8)] + [(j, (j + 1) % 8 + 8, j + 8) for j in range(8)]
        flowers.mesh("Splayed stem " + str(i), vertices, faces, "stem")
        for j in range(7):
            a = j * 2 * math.pi / 7
            flowers.ellipsoid("Petal", (x + .026 * math.cos(a), y + .002, z + .026 * math.sin(a)),
                               (.021, .007, .019), "petals" if i % 2 else "cream-petals", rings=4, segments=10)

    tea = Model("tea-for-two", "Tea for two", "teacup-set")
    for i, center in enumerate(((-.095, 0, -.045), (.095, 0, .045))):
        tea.lathe("Saucer " + str(i), [(0, 0), (0, .045), (.008, .071), (.018, .079), (.022, .076), (.012, .048), (.010, 0)], "porcelain", center)
        tea.lathe("Teacup " + str(i), [(.012, 0), (.012, .028), (.025, .035), (.097, .049), (.102, .047),
                  (.102, .043), (.029, .030), (.022, 0)], "porcelain", center)
        tea.torus("Handle " + str(i), (center[0] + (.058 if i else -.058), .064, center[2]), .026, .006, "porcelain", plane="xy")
        tea.lathe("Tea " + str(i), [(.083, 0), (.083, .042)], "tea", center)

    bowl = Model("citrus-bowl", "Citrus fruit bowl", "fruit-bowl")
    bowl.lathe("Stoneware fruit bowl", [(0, 0), (0, .073), (.017, .087), (.07, .126), (.09, .14),
               (.095, .136), (.08, .122), (.025, .073), (.018, 0)], "stoneware")
    for i, (x, z) in enumerate(((-.05, -.035), (.043, -.04), (.0, .043), (.018, .001))):
        bowl.ellipsoid("Fruit " + str(i), (x, .064 if i < 3 else .113, z),
                       (.037, .036, .037) if i != 2 else (.044, .031, .033), "orange" if i % 2 else "lemon")

    clock = Model("wall-clock", "Oak wall clock", "wall-clock")
    clock.mount, clock.elevation = True, 1.4
    # Cylinder authored Y-up, then turned to the XY wall plane.
    clock.lathe("Oak frame", [(-.022, 0), (-.022, .15), (.022, .15), (.022, 0)], "oak", segments=64)
    n, vertices, faces, mat = clock.parts.pop()
    clock.mesh(n, np.stack((vertices[:, 0], vertices[:, 2] + .15, vertices[:, 1]), axis=1), faces, mat)
    clock.lathe("Clock face", [(-.024, 0), (-.024, .136), (-.025, .136), (-.025, 0)], "clock-face", segments=64)
    n, vertices, faces, mat = clock.parts.pop()
    clock.mesh(n, np.stack((vertices[:, 0], vertices[:, 2] + .15, vertices[:, 1]), axis=1), faces, mat)
    for i in range(12):
        a = i * math.pi / 6
        clock.box("Hour mark", (.119 * math.sin(a), .15 + .119 * math.cos(a), -.028), (.004, .014, .002), "clock-hands", -a)
    clock.box("Hour hand", (-.021, .172, -.031), (.008, .066, .002), "clock-hands", math.pi / 4)
    clock.box("Minute hand", (.025, .181, -.034), (.005, .096, .002), "clock-hands", -math.pi / 5)
    clock.ellipsoid("Clock pin", (0, .15, -.035), (.009, .009, .003), "brass", rings=6, segments=12)

    shelf = Model("floating-shelf", "Oak floating shelf", "floating-shelf")
    shelf.mount, shelf.elevation, shelf.reference = True, 1.15, .05
    shelf.box("Solid oak shelf", (0, .025, 0), (.9, .05, .25), "oak")
    shelf.surfaces = [dict(minX=-.435, maxX=.435, minZ=-.11, maxZ=.11, height=.05)]
    shelf.solids = [dict(minX=-.45, maxX=.45, minZ=-.125, maxZ=.125, bottom=0, top=.05)]
    return [vase, flowers, tea, bowl, clock, shelf]


def glb(model):
    binary, views, accessors, meshes, nodes = bytearray(), [], [], [], []
    names = list(dict.fromkeys(part[3] for part in model.parts))
    def array(values, component_type, kind, extrema=False):
        while len(binary) % 4: binary.append(0)
        offset = len(binary); data = np.ascontiguousarray(values).tobytes(); binary.extend(data)
        views.append(dict(buffer=0, byteOffset=offset, byteLength=len(data)))
        entry = dict(bufferView=len(views)-1, componentType=component_type, count=len(values), type=kind)
        if extrema: entry.update(min=values.min(axis=0).tolist(), max=values.max(axis=0).tolist())
        accessors.append(entry); return len(accessors)-1
    for name, vertices, faces, material in model.parts:
        # Independent triangle vertices produce a deliberate soft low-poly finish.
        positions = vertices[faces].reshape((-1, 3)).astype('<f4')
        normal = np.cross(positions[1::3]-positions[0::3], positions[2::3]-positions[0::3])
        length = np.linalg.norm(normal, axis=1); normal /= np.maximum(length[:, None], 1e-12)
        normals = np.repeat(normal, 3, axis=0).astype('<f4')
        p, n = array(positions, 5126, 'VEC3', True), array(normals, 5126, 'VEC3')
        meshes.append(dict(name=name, primitives=[dict(attributes=dict(POSITION=p, NORMAL=n), material=names.index(material))]))
        nodes.append(dict(name=name, mesh=len(meshes)-1))
    document = dict(asset=dict(version='2.0', generator='OIS original procedural decor 1.0.0'),
        scene=0, scenes=[dict(nodes=list(range(len(nodes))))], nodes=nodes, meshes=meshes,
        materials=[dict(name=name, doubleSided=True, pbrMetallicRoughness=dict(baseColorFactor=[*MATERIALS[name], 1],
                     metallicFactor=.65 if name == 'brass' else 0, roughnessFactor=.64)) for name in names],
        buffers=[dict(byteLength=len(binary))], bufferViews=views, accessors=accessors)
    payload = json.dumps(document, separators=(',', ':')).encode(); payload += b' ' * (-len(payload) % 4)
    binary += b'\0' * (-len(binary) % 4)
    return struct.pack('<III', 0x46546c67, 2, 28+len(payload)+len(binary)) + struct.pack('<II', len(payload), 0x4e4f534a) + payload + struct.pack('<II', len(binary), 0x004e4942) + binary


def preview(model):
    # Orthographic CPU z-buffer; a painter's sort hides fruit/clock details
    # incorrectly where large shell triangles overlap small foreground parts.
    resolution = 768
    image = np.empty((resolution, resolution, 3), dtype=np.uint8); image[:] = (248, 246, 240)
    depth = np.full((resolution, resolution), -np.inf, dtype=np.float32)
    all_vertices = np.concatenate([part[1] for part in model.parts])
    low, high = all_vertices.min(axis=0), all_vertices.max(axis=0)
    center, size = (low+high)/2, max(high-low)*.62
    azimuth, elevation = math.radians(-58), math.radians(22)
    eye = np.asarray((math.cos(elevation)*math.cos(azimuth), math.sin(elevation), math.cos(elevation)*math.sin(azimuth)))
    right = np.cross((0, 1, 0), eye); right /= np.linalg.norm(right); up = np.cross(eye, right)
    basis = np.stack((right, up, eye), axis=1)
    light = np.asarray((-.5, .8, -.65)); light /= np.linalg.norm(light)
    for _, vertices, faces, material in model.parts:
        triangles = vertices[faces]
        normal = np.cross(triangles[:, 1]-triangles[:, 0], triangles[:, 2]-triangles[:, 0])
        normal /= np.maximum(np.linalg.norm(normal, axis=1)[:, None], 1e-12)
        normal[normal @ eye < 0] *= -1
        brightness = .55 + .45 * np.maximum(0, normal @ light)
        colours = np.clip(np.asarray(MATERIALS[material])[None, :] * brightness[:, None] * 255, 0, 255).astype('u1')
        projected = (triangles-center) @ basis
        projected[:, :, 0] = (projected[:, :, 0]/(2*size)+.5)*resolution
        projected[:, :, 1] = (.5-projected[:, :, 1]/(2*size))*resolution
        for triangle, colour in zip(projected, colours):
            left, top = np.maximum(0, np.floor(triangle[:, :2].min(axis=0)).astype(int))
            right_edge, bottom = np.minimum(resolution-1, np.ceil(triangle[:, :2].max(axis=0)).astype(int))
            if right_edge < left or bottom < top: continue
            a,b,c = triangle
            denominator = (b[1]-c[1])*(a[0]-c[0])+(c[0]-b[0])*(a[1]-c[1])
            if abs(denominator) < 1e-10: continue
            xx,yy = np.meshgrid(np.arange(left,right_edge+1)+.5,np.arange(top,bottom+1)+.5)
            first = ((b[1]-c[1])*(xx-c[0])+(c[0]-b[0])*(yy-c[1]))/denominator
            second = ((c[1]-a[1])*(xx-c[0])+(a[0]-c[0])*(yy-c[1]))/denominator
            third = 1-first-second
            z = first*a[2]+second*b[2]+third*c[2]
            target = depth[top:bottom+1,left:right_edge+1]
            visible = (first>=-1e-6)&(second>=-1e-6)&(third>=-1e-6)&(z>target)
            target[visible] = z[visible]; image[top:bottom+1,left:right_edge+1][visible] = colour
    output = io.BytesIO(); Image.fromarray(image).resize((512,512),Image.Resampling.LANCZOS).save(output,format='PNG')
    return output.getvalue()


def main():
    OUT.mkdir(parents=True, exist_ok=True); EVIDENCE.mkdir(parents=True, exist_ok=True)
    manifest = dict(version=VERSION, licence='LicenseRef-OIS-Original-Project',
                    source='Tools/Decor/prepare-decor.py', sourceSha256=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(), entries=[])
    sheet = Image.new('RGB', (1536, 1160), '#f8f6f0'); draw = ImageDraw.Draw(sheet)
    title_font, dimension_font = ImageFont.load_default(size=21), ImageFont.load_default(size=17)
    for i, model in enumerate(assets()):
        points = np.concatenate([part[1] for part in model.parts])
        low, high = points.min(axis=0), points.max(axis=0)
        # Exact float32 bounds match the GLB positions; recenter asymmetrical arrangements.
        offset = np.asarray(((low[0]+high[0])/2, low[1], (low[2]+high[2])/2))
        model.parts = [(name, (v-offset).astype('<f4').astype('f8'), f, mat) for name, v, f, mat in model.parts]
        model.parts = [(name, v, f[np.linalg.norm(np.cross(v[f[:,1]]-v[f[:,0]],v[f[:,2]]-v[f[:,0]]),axis=1)>1e-12], mat)
                       for name,v,f,mat in model.parts]
        points = np.concatenate([part[1] for part in model.parts]); low, high = points.min(axis=0), points.max(axis=0)
        data, image = glb(model), preview(model)
        basename = 'ois.decor.' + model.slug + '@' + VERSION
        (OUT / (basename+'.model')).write_bytes(data); (OUT / (basename+'.preview')).write_bytes(image)
        entry = dict(id='ois.decor.'+model.slug, version=VERSION, file=basename, name=model.title,
            category='decor' if not model.mount else 'storage' if model.slug=='floating-shelf' else 'decor', subtype=model.subtype,
            theme='soft-japandi', rooms=['living', 'dining', 'bedroom', 'office'], aliases=[model.subtype.replace('-', ' ')],
            materials=list(dict.fromkeys(part[3] for part in model.parts)), colours=[], slots=list(dict.fromkeys(part[3] for part in model.parts)),
            width=float(high[0]-low[0]), depth=float(high[2]-low[2]), height=float(high[1]),
            minX=float(low[0]), maxX=float(high[0]), minZ=float(low[2]), maxZ=float(high[2]),
            triangles=sum(len(part[2]) for part in model.parts), modelBytes=len(data), thumbnailBytes=len(image),
            sha256=hashlib.sha256(data).hexdigest(), thumbnailSha256=hashlib.sha256(image).hexdigest(),
            countEligible=False, wallMounted=model.mount, mountElevation=model.elevation, mountHeightReference=model.reference,
            mountHeightRequired=False, supportSurfaces=model.surfaces, solids=model.solids,
            licence='LicenseRef-OIS-Original-Project', source='Tools/Decor/prepare-decor.py')
        # Float32 geometry bounds must contain explicit solid planes exactly.
        if entry['solids']:
            for solid in entry['solids']:
                for key in ('minX','maxX','minZ','maxZ'): solid[key] = entry[key]
                solid['top'] = entry['height']
            for surface in entry['supportSurfaces']: surface['height'] = entry['height']
        manifest['entries'].append(entry)
        tile = Image.open(io.BytesIO(image)).convert('RGB'); x,y=(i%3)*512,(i//3)*580
        sheet.paste(tile,(x,y)); draw.text((x+20,y+517), model.title, fill='#252d36',font=title_font)
        draw.text((x+20,y+546), f"{entry['width']:.3f} x {entry['depth']:.3f} x {entry['height']:.3f} m", fill='#5d6868',font=dimension_font)
    (OUT/'manifest.json').write_text(json.dumps(manifest, indent=2)+'\n', encoding='utf-8')
    sheet.save(EVIDENCE/'prepared-decor.png')
    print(json.dumps(dict(assets=len(manifest['entries']), triangles=sum(e['triangles'] for e in manifest['entries']),
        modelBytes=sum(e['modelBytes'] for e in manifest['entries']), preview=str(EVIDENCE/'prepared-decor.png'))))


if __name__ == '__main__': main()
