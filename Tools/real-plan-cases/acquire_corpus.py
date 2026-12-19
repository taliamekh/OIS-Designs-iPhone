"""Acquire public publisher originals for a LOCAL floor-plan evaluation corpus.

Original bytes and rendered derivatives belong in inputs/internet-floor-plans,
never in Git. A rerun refuses to replace a file with different bytes. Ground
truth is written independently after visual inspection; this script supplies
provenance and readable-page/image validation only.
"""
from __future__ import annotations
import concurrent.futures
from datetime import datetime, timezone
import hashlib
import html
import json
from pathlib import Path
import re
import urllib.request

ROOT = Path(__file__).resolve().parents[2] / 'inputs' / 'internet-floor-plans'
CATALOGUE = [
    ('norwich-h', 'development', 'Norwich City Council / Stolon Studio', 'https://www.norwich.gov.uk/planning/planning-applications/major-planning-applications-norwich/deal-ground-planning-application-2300774rm/house-types', 'https://www.norwich.gov.uk/download/downloads/id/9185/house_type_h.pdf'),
    ('stroud-bronte-240', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/bronte-240/', 'discover:stroud'),
    ('redrow-oxford', 'development', 'Redrow', 'https://www.redrow.co.uk/collections/heritage/four-bedroom-homes/the-oxford/', 'discover:redrow'),
    ('benton-sample', 'development', 'Benton County Oregon', 'https://cd.bentoncountyor.gov/wp-content/uploads/2024/08/2024-Sample-Plans.pdf', 'https://cd.bentoncountyor.gov/wp-content/uploads/2024/08/2024-Sample-Plans.pdf'),
    ('clark-sample', 'development', 'Clark County Washington', 'https://clark.wa.gov/sites/default/files/media/document/2022-05/residential-sample-plan.pdf', 'https://clark.wa.gov/sites/default/files/media/document/2022-05/residential-sample-plan.pdf'),
    ('stroud-lennox-325', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/lennox-325/', 'discover:stroud'),
    ('stroud-alfred-190', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/alfred-190/', 'discover:stroud'),
    ('stroud-azalea-252', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/azalea-252/', 'discover:stroud'),
    ('stroud-banksia-257', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/banksia-257/', 'discover:stroud'),
    ('stroud-studio-two-50', 'development', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/studio-two-50/', 'discover:stroud'),
    ('redrow-kensington', 'development', 'Redrow', 'https://www.redrow.co.uk/collections/heritage/four-bedroom-homes/the-kensington/', 'discover:redrow'),
    ('redrow-highgate', 'development', 'Redrow', 'https://www.redrow.co.uk/collections/heritage/five-bedroom-homes/the-highgate/', 'discover:redrow'),
    ('redrow-lincoln3', 'development', 'Redrow', 'https://www.redrow.co.uk/collections/heritage/three-bedroom-homes/the-lincoln-3/', 'discover:redrow'),
    ('dwh-wilford', 'development', 'David Wilson Homes', 'https://www.dwh.co.uk/range/the-wilford/', 'discover:dwh'),
    ('dwh-hollinwood', 'development', 'David Wilson Homes', 'https://www.dwh.co.uk/range/the-hollinwood/', 'discover:dwh'),
    ('dwh-holden', 'development', 'David Wilson Homes', 'https://www.dwh.co.uk/range/the-holden/', 'discover:dwh'),
    ('dwh-avondale', 'development', 'David Wilson Homes', 'https://www.dwh.co.uk/range/the-avondale/', 'discover:dwh'),
    ('sonoma-sample', 'development', 'Permit Sonoma / County of Sonoma', 'https://permitsonoma.org/Microsites/Permit%20Sonoma/Documents/Instructions%20and%20Forms/_BPC%20Building%20Plan%20Check/BPC-022-Sample-House-Plans.pdf', 'https://permitsonoma.org/Microsites/Permit%20Sonoma/Documents/Instructions%20and%20Forms/_BPC%20Building%20Plan%20Check/BPC-022-Sample-House-Plans.pdf'),
    ('transforming-architecture-cd', 'development', 'Transforming Architecture', 'https://transformingarchitecture.com/wp-content/uploads/2022/10/CD-Sample.pdf', 'https://transformingarchitecture.com/wp-content/uploads/2022/10/CD-Sample.pdf'),
    ('morrison-johnson-chien', 'development', 'Richard Morrison Architect', 'https://www.richardmorrison.com/wp-content/uploads/2012/02/Sample-CDs.pdf', 'https://www.richardmorrison.com/wp-content/uploads/2012/02/Sample-CDs.pdf'),
    ('persimmon-souter', 'development', 'Persimmon Homes / Revolution Viewing', 'https://www.revolutionviewing.co.uk/persimmon-homes/south-west/agusta-park/souter/v1b/rv-virtual-tour/local/images/floorplans/', 'https://www.revolutionviewing.co.uk/persimmon-homes/south-west/agusta-park/souter/v1b/rv-virtual-tour/local/images/floorplans/floorplan-0.png'),
    ('stroud-sunbird-280', 'holdout', 'Stroud Homes', 'https://www.stroudhomes.com.au/home-builder-designs/sunbird-280/', 'discover:stroud'),
    ('redrow-cambridge', 'holdout', 'Redrow', 'https://www.redrow.co.uk/collections/heritage/four-bedroom-homes/the-cambridge/', 'discover:redrow'),
    ('norwich-d', 'holdout', 'Norwich City Council / Stolon Studio', 'https://www.norwich.gov.uk/planning/planning-applications/major-planning-applications-norwich/deal-ground-planning-application-2300774rm/house-types', 'https://www.norwich.gov.uk/download/downloads/id/9183/house_type_d.pdf'),
]

def get(url):
    request = urllib.request.Request(url, headers={'User-Agent': 'Mozilla/5.0 (floor-plan source verification)'})
    with urllib.request.urlopen(request, timeout=40) as response:
        return response.read(), response.geturl(), response.headers.get_content_type()

def freeze(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists() and path.read_bytes() != data:
        raise ValueError(f'Refusing to overwrite differing frozen bytes: {path}')
    if not path.exists():
        path.write_bytes(data)

def discover(page_url, kind):
    data, final_url, _ = get(page_url)
    markup = data.decode('utf-8', 'replace')
    if kind == 'stroud':
        candidates = list(dict.fromkeys(html.unescape(s) for s in re.findall(r'https?[^\s\"\x27<>]+(?:\.pdf|\.jpg|\.png)', markup)))
        pdfs = [s for s in candidates if s.endswith('.pdf') and '/media/pdfs/' in s]
        images = [s for s in candidates if '/media/images/' in s and 'floor-plan' in s.lower()]
        if not pdfs or not images:
            raise ValueError(f'No published brochure and floor-plan image at {page_url}')
        return [pdfs[0], images[0]]
    if kind == 'redrow':
        pdfs = list(dict.fromkeys(html.unescape(s) for s in re.findall(r'https?[^\s\"\x27<>]+\.pdf', markup) if 'floor-plan' in s.lower()))
        if len(pdfs) != 1:
            raise ValueError(f'Expected one published floor-plan PDF, got {pdfs}')
        return pdfs
    if kind == 'dwh':
        urls = re.findall(r'(?:src|data-src)=[\"\x27]([^\"\x27]+)', markup)
        images = list(dict.fromkeys(html.unescape(s.split('?')[0]) for s in urls if ('floor' in s.lower() and '.jpg' in s.lower())))
        if len(images) < 2:
            raise ValueError(f'No separate published floors at {page_url}: {images}')
        return images
    raise ValueError(kind)

def acquire(row):
    case_id, split, publisher, source_page, target = row
    from PIL import Image
    import pymupdf
    urls = discover(source_page, target.split(':')[1]) if target.startswith('discover:') else [target]
    files = []
    for index, url in enumerate(urls):
        data, final_url, content_type = get(url)
        suffix = '.pdf' if data.startswith(b'%PDF') else ('.png' if data.startswith(b'\x89PNG') else '.jpg')
        relative = f'originals/{case_id}/{index + 1:02d}{suffix}'
        path = ROOT / relative
        freeze(path, data)
        info = {'relativePath': relative, 'sourceUrl': url, 'resolvedUrl': final_url,
                'retrievedUtc': datetime.now(timezone.utc).isoformat(), 'byteLength': len(data),
                'sha256': hashlib.sha256(data).hexdigest(), 'contentType': content_type,
                'format': suffix[1:]}
        if suffix == '.pdf':
            doc = pymupdf.open(path)
            info['pages'] = [{'index': n, 'widthPoints': p.rect.width, 'heightPoints': p.rect.height,
                              'embeddedImageCount': len(p.get_images()), 'textCharacterCount': len(p.get_text())}
                             for n, p in enumerate(doc)]
            out = ROOT / 'previews' / case_id
            out.mkdir(parents=True, exist_ok=True)
            for n, page in enumerate(doc):
                # Page preview is for inspection only; test floor rasters are explicit crops.
                if n < 15:
                    scale = min(1.5, 1800 / max(page.rect.width, page.rect.height))
                    page.get_pixmap(matrix=pymupdf.Matrix(scale, scale)).save(out / f'page-{n+1}.png')
            (out / 'text.txt').write_text('\n\n'.join(f'PAGE {n+1}\n'+p.get_text() for n,p in enumerate(doc)), encoding='utf-8')
        else:
            with Image.open(path) as im:
                im.load()
                info.update(widthPx=im.width, heightPx=im.height, mode=im.mode)
        files.append(info)
    return {'id':case_id, 'split':split, 'publisher':publisher, 'sourcePageUrl':source_page,
            'files':files, 'floors':[], 'inspectionStatus':'pending'}

if __name__ == '__main__':
    ROOT.mkdir(parents=True, exist_ok=True)
    cases, errors = [], []
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
        future_to_row = {pool.submit(acquire, row): row for row in CATALOGUE}
        for future in concurrent.futures.as_completed(future_to_row):
            row = future_to_row[future]
            try:
                case = future.result()
                cases.append(case)
                print(case['id'], [(f['relativePath'], f['byteLength']) for f in case['files']], flush=True)
            except Exception as ex:
                errors.append({'id':row[0], 'error':str(ex)})
                print('FAILED', row[0], repr(ex), flush=True)
    cases.sort(key=lambda c: next(i for i,r in enumerate(CATALOGUE) if r[0] == c['id']))
    manifest = {'schemaVersion':1, 'coordinateConvention':'top-left normalized [0,1]; floor spans and room boxes are relative to exact floor raster after sourceRect crop; sourceRect is page/image normalized',
                'createdUtc':datetime.now(timezone.utc).isoformat(), 'cases':cases, 'acquisitionErrors':errors}
    (ROOT / 'acquisition-manifest.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')
    print('ACQUIRED',len(cases),'ERRORS',len(errors),flush=True)
