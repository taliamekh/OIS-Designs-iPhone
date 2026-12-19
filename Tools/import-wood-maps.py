"""Import hash-pinned CC0 veneer maps; keep colour in sRGB and data channels linear."""
import argparse
import hashlib
import json
from pathlib import Path
from io import BytesIO
from urllib.request import urlopen
from zipfile import ZipFile
from PIL import Image, ImageOps

ROOT = Path(__file__).resolve().parents[1]


def digest(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, help='Previously verified local source-candidates directory')
    parser.add_argument('--manifest', default='wood-source.json', help='Manifest filename inside Assets/OIS/SurfaceMaps')
    args = parser.parse_args()
    target = ROOT / 'Assets/OIS/SurfaceMaps'
    manifest = json.loads((target / args.manifest).read_text())
    archives = {}
    for entry in manifest['maps']:
        filename = entry.get('archiveEntry') or entry['url'].rsplit('/', 1)[1]
        source = args.source / entry['asset'] / filename if args.source else None
        if source:
            payload = source.read_bytes()
        elif 'archiveEntry' in entry:
            if entry['url'] not in archives:
                archive = urlopen(entry['url'], timeout=45).read()
                if digest(archive) != entry['archiveSha256'] or len(archive) != entry['archiveBytes']:
                    raise ValueError(f'Archive identity mismatch: {entry["asset"]}')
                archives[entry['url']] = ZipFile(BytesIO(archive))
            payload = archives[entry['url']].read(entry['archiveEntry'])
        else:
            payload = urlopen(entry['url'], timeout=45).read()
        if digest(payload) != entry['sha256'] or len(payload) != entry['bytes']:
            raise ValueError(f'Source identity mismatch: {filename}')
        with Image.open(BytesIO(payload)) as image:
            if image.size != tuple(entry.get('pixels', [1024, 1024])):
                raise ValueError(f'Unexpected map size {image.size}')
            # Decode the publisher's 16-bit PNG to 8-bit channels for the phone texture budget.
            if entry['role'] == 'Rough':
                roughness = image.point(lambda value: value / 257).convert('L') if image.mode in ('I', 'I;16') else image.convert('L')
                smoothness = ImageOps.invert(roughness)
                result = Image.new('RGBA', image.size, (0, 0, 0, 255))
                result.putalpha(smoothness)
            else:
                result = image.convert('RGB')
            destination = target / entry['output']
            result.save(destination)
            entry['outputSha256'] = digest(destination.read_bytes())
    (target / args.manifest).write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    print(f"Verified and converted {len(manifest['maps'])} CC0 maps")


if __name__ == '__main__':
    main()
