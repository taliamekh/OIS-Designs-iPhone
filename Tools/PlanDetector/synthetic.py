"""Original seeded raster-plan generator. All geometry and labels originate here.

Image coordinates: right +x, down +y. Direction bits R=1 D=2 L=4 U=8.
Opening channels face across the aperture: R=13 L=14 D=15 U=16.
"""
import random
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

MASKS = [2, 4, 8, 1, 12, 9, 3, 6, 7, 14, 13, 11, 15]


def sample(seed, size=192):
    r = random.Random(seed)
    n = size
    # Grid coordinates need not be uniform. Partial grid edges yield I/L/T/X.
    nx, ny = r.randint(3, 6), r.randint(3, 6)
    xs = sorted(r.sample(range(12, n - 12), nx))
    ys = sorted(r.sample(range(12, n - 12), ny))
    # Evenly spaced jittered axes avoid tiny unreadable rooms.
    xs = [round(12 + i * (n - 24) / (nx - 1) + r.uniform(-3, 3)) for i in range(nx)]
    ys = [round(12 + i * (n - 24) / (ny - 1) + r.uniform(-3, 3)) for i in range(ny)]
    edges = []
    directions = {}
    def edge(a, b):
        edges.append((a, b))
        bit = 1 if a[1] == b[1] else 2
        directions[a] = directions.get(a, 0) | bit
        directions[b] = directions.get(b, 0) | (bit << 2)
    for j, y in enumerate(ys):
        for i in range(nx - 1):
            if j in (0, ny - 1) or r.random() < .60:
                edge((xs[i], y), (xs[i + 1], y))
    for i, x in enumerate(xs):
        for j in range(ny - 1):
            if i in (0, nx - 1) or r.random() < .60:
                edge((x, ys[j]), (x, ys[j + 1]))
    paper = r.randint(225, 255)
    ink = r.randint(0, 75)
    image = Image.new('RGB', (n, n), (paper,) * 3)
    draw = ImageDraw.Draw(image)
    targets = [Image.new('L', (n, n)) for _ in range(3)]
    pens = [ImageDraw.Draw(t) for t in targets]
    thickness = r.randint(2, max(3, n // 32))
    points = []
    for (x, y), mask in directions.items():
        if mask in MASKS:
            points.append((MASKS.index(mask), x, y))
    for a, b in edges:
        draw.line((a, b), fill=(ink,) * 3, width=thickness)
        pens[0].line((a, b), fill=255, width=thickness)
        horizontal = a[1] == b[1]
        length = b[0] - a[0] if horizontal else b[1] - a[1]
        if length < 18 or r.random() > .52:
            continue
        width = r.randint(max(7, length // 5), max(8, length // 2))
        offset = r.randint(5, max(5, length - width - 5))
        p = (a[0] + offset, a[1]) if horizontal else (a[0], a[1] + offset)
        q = (p[0] + width, p[1]) if horizontal else (p[0], p[1] + width)
        draw.line((p, q), fill=(paper,) * 3, width=thickness + 2)
        pens[0].line((p, q), fill=0, width=thickness + 2)
        kind = 1 if r.random() < .60 else 2
        pens[kind].line((p, q), fill=255, width=max(3, thickness))
        points.extend(((13 if horizontal else 15, *p), (14 if horizontal else 16, *q)))
        if kind == 2:
            for off in (-max(1, thickness // 3), max(1, thickness // 3)):
                pp = (p[0], p[1] + off) if horizontal else (p[0] + off, p[1])
                qq = (q[0], q[1] + off) if horizontal else (q[0] + off, q[1])
                draw.line((pp, qq), fill=(ink,) * 3, width=1)
        else:
            sign = r.choice((-1, 1))
            if horizontal:
                leaf = (p[0], p[1] + sign * width)
                box = (p[0] - width, p[1] - width, p[0] + width, p[1] + width)
                angles = (0, 90) if sign == 1 else (270, 360)
            else:
                leaf = (p[0] + sign * width, p[1])
                box = (p[0] - width, p[1] - width, p[0] + width, p[1] + width)
                angles = (0, 90) if sign == 1 else (90, 180)
            draw.line((p, leaf), fill=(ink,) * 3, width=1)
            draw.arc(box, *angles, fill=(ink,) * 3, width=1)
    # Distractors are deliberately excluded from all target masks.
    font = ImageFont.load_default(size=r.randint(8, 13))
    for _ in range(r.randint(3, 12)):
        p = (r.randrange(n - 20), r.randrange(n - 10))
        draw.text(p, r.choice(('ROOM', 'BED', '3.20', '2400', 'A', 'WC', '12 m2')), font=font,
                  fill=(r.randint(40, 160),) * 3)
    for _ in range(r.randint(0, 4)):
        x, y = r.randrange(n), r.randrange(n)
        if r.random() < .5:
            end = (min(n - 1, x + r.randint(20, n // 2)), y)
        else:
            end = (x, min(n - 1, y + r.randint(20, n // 2)))
        draw.line(((x, y), end), fill=(r.randint(90, 180),) * 3, width=1)
        draw.line((x - 2, y - 3, x + 2, y + 3), fill=(100,) * 3)
    if r.random() < .35:
        image = image.filter(ImageFilter.GaussianBlur(r.uniform(.2, .7)))
    arr = np.asarray(image, dtype=np.float32)
    noise = np.random.default_rng(seed).normal(0, r.uniform(0, 3), arr.shape)
    arr = np.clip(arr + noise, 0, 255).astype(np.float32)
    labels = np.zeros((20, n, n), np.float32)
    # Narrow Gaussian peaks for exact oriented vertices, not wall corners.
    radius, sigma = 6, 2.0
    for ch, x, y in points:
        x0, x1 = max(0, x - radius), min(n, x + radius + 1)
        y0, y1 = max(0, y - radius), min(n, y + radius + 1)
        yy, xx = np.mgrid[y0:y1, x0:x1]
        bump = np.exp(-((xx - x)**2 + (yy - y)**2) / (2 * sigma**2))
        labels[ch, y0:y1, x0:x1] = np.maximum(labels[ch, y0:y1, x0:x1], bump)
    labels[17:] = np.stack([np.asarray(t) for t in targets]) / 255.
    return arr.transpose(2, 0, 1) / 127.5 - 1, labels
