"""Validate frozen public-plan bytes, coordinates and independent truth.

This does not call Unity or production recognition. It writes portable textual
manifests and the source-audit report; the copyrighted inputs stay local.
"""
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
from PIL import Image, ImageDraw
import pymupdf

REPO=Path(__file__).resolve().parents[2]
ROOT=REPO/'inputs'/'internet-floor-plans'
OUT=Path(__file__).resolve().parent

def check_normalized(values, label):
    assert all(isinstance(v,(int,float)) and 0<=v<=1 for v in values), (label,values)

def main():
    acquisition=json.loads((ROOT/'acquisition-manifest.json').read_text(encoding='utf-8'))
    dev=json.loads((ROOT/'replay-manifest.json').read_text(encoding='utf-8'))
    held=json.loads((ROOT/'holdout-manifest.json').read_text(encoding='utf-8'))
    assert len(acquisition['cases'])>=23
    assert len(dev['cases'])>=20
    assert len(held['cases'])>=3
    assert not ({c['id'] for c in dev['cases']}&{c['id'] for c in held['cases']})
    seen_hashes=set(); file_count=0; formats={}; pages=0
    for case in acquisition['cases']:
        for source in case['files']:
            path=ROOT/source['relativePath'];data=path.read_bytes()
            assert len(data)==source['byteLength'], path
            digest=hashlib.sha256(data).hexdigest();assert digest==source['sha256'],path
            assert digest not in seen_hashes, ('duplicate source',path)
            seen_hashes.add(digest); file_count+=1
            formats[source['format']]=formats.get(source['format'],0)+1
            if source['format']=='pdf':
                with pymupdf.open(path) as doc:
                    assert len(doc)==len(source['pages']);pages+=len(doc)
                    for p,declared in zip(doc,source['pages']):
                        assert abs(p.rect.width-declared['widthPoints'])<.01
                        assert abs(p.rect.height-declared['heightPoints'])<.01
            else:
                with Image.open(path) as im:
                    im.load();assert (im.width,im.height)==(source['widthPx'],source['heightPx'])
    for manifest in [dev,held]:
        for case in manifest['cases']:
            assert case['inspectionStatus']=='visually-inspected'
            for floor in case['floors']:
                assert floor['file'] in {f['relativePath'] for f in case['files']}
                crop=floor['sourceRectNormalized'];check_normalized(crop,case['id'])
                assert crop[0]<crop[2] and crop[1]<crop[3]
                assert floor['clockwiseQuarterTurns'] in [0,1,2,3]
                for span in floor['calibrationSpans']:
                    for p in ['p1Normalized','p2Normalized']:check_normalized(span[p],case['id'])
                    assert span['lengthMetres']>0 and span['evidenceText']
                for room in floor['rooms']:
                    box=room['labelBoxNormalized'];check_normalized(box,room['name'])
                    assert box[0]<box[2] and box[1]<box[3]
                    assert room['spatialKind'] in ['room','storage','circulation','outdoor','open-zone']
                raster=ROOT/floor['rasterPath']
                assert hashlib.sha256(raster.read_bytes()).hexdigest()==floor['rasterSha256']
                with Image.open(raster) as im:
                    im.load();assert (im.width,im.height)==(floor['widthPx'],floor['heightPx'])
                    qa=im.convert('RGB');qa.thumbnail((1200,1200));draw=ImageDraw.Draw(qa)
                    for room in floor['rooms']:
                        b=room['labelBoxNormalized']
                        draw.rectangle([b[0]*qa.width,b[1]*qa.height,b[2]*qa.width,b[3]*qa.height],outline='#ff8000',width=2)
                    for span in floor['calibrationSpans']:
                        a=span['p1Normalized'];b=span['p2Normalized']
                        xy=[a[0]*qa.width,a[1]*qa.height,b[0]*qa.width,b[1]*qa.height]
                        draw.line(xy,fill='#0080ff',width=3);draw.text((xy[0]+4,xy[1]+3),str(span['lengthMetres'])+' m',fill='#0080ff')
                    qa_path=ROOT/'qa'/(case['id']+'-'+floor['id']+'.png');qa_path.parent.mkdir(exist_ok=True);qa.save(qa_path)
        portable=json.loads(json.dumps(manifest));portable['root']='../../inputs/internet-floor-plans'
        target='corpus-development.json' if manifest is dev else 'corpus-holdout.json'
        (OUT/target).write_text(json.dumps(portable,indent=2),encoding='utf-8')
    rows=[]
    for case in acquisition['cases']:
        annotated=next(c for c in (dev['cases']+held['cases']) if c['id']==case['id'])
        rows.append(f"| {case['id']} | {case['split']} | {case['publisher']} | {len(case['files'])} | {len(annotated['floors'])} | [Published source]({case['sourcePageUrl']}) |")
    now=datetime.now(timezone.utc).isoformat()
    report=f'''# Authentic public floor-plan source audit

Verified {now}. The local frozen corpus contains **{len(acquisition['cases'])} distinct house designs**, **{len(dev['cases'])} development designs / {sum(len(c['floors']) for c in dev['cases'])} selected floor views**, and **{len(held['cases'])} additional held-out designs / {sum(len(c['floors']) for c in held['cases'])} selected floor views**. Multiple floors, pages, brochures and alternate source files of the same design count once. No synthetic plan counts toward this set.

There are {file_count} independently readable original files ({formats}), including {pages} original PDF pages. All bytes, SHA-256 digests, retrieved UTC dates, source/resolved URLs, page dimensions and image pixel dimensions are recorded in the textual manifests. Copyrighted originals and derived rasters remain under local `inputs/internet-floor-plans/`; they are not Git artifacts.

## Source catalogue

| Distinct design | Split | Publisher | Original files | Selected floor views | Source |
| --- | --- | --- | ---: | ---: | --- |
{chr(10).join(rows)}

## Independent ground truth

`annotate_corpus.py` records manually interpreted labels, label boxes, source crops, orientation, spatial categories and independent dimension spans. It does not consult production recognition output. Orange-box/blue-span review images live in local `qa/`. The source remains unmodified; floor PNGs are lossless crops and, for Benton, a declared quarter-turn rotation. The transparent original PNG is composited on white only for the inspection raster.

Coordinates use a top-left origin in [0,1]. `sourceRectNormalized` refers to the original displayed PDF page or image BEFORE `clockwiseQuarterTurns`; label and ruler coordinates refer to the resulting oriented crop. Any application that rotates before cropping must transform the source rectangle accordingly. `floors[].file` is the exact `files[].relativePath`, rooted at the manifest's `root`.

`rooms` is the named-space evidence, not a list of independent wall polygons. `spatialKind` separates rooms, storage, circulation, open zones and outdoors. `topologyGroups` documents shared open interiors. `expectedEnclosedRooms` is an independent exact physical-region count only when the drawing supports one; null plus a stated range/review reason preserves ambiguity about joinery, doorless transitions or 3D projection. Do not use `rooms.length` as a topology target.

Where the source prints linear dimensions, two independent perpendicular rulers are transcribed in metres, with original text preserved as evidence. Metric millimetres convert by /1000; imperial feet/inches use exactly 0.3048 m/ft. Missing numeric cues remain missing: DWH range JPEGs and the Souter PNG cannot support confident automatic scale. Transforming Architecture's selected ground view has only a printed paper scale, not trustworthy linear dimension strings, so it requires calibration.

Benton's scanned page is measurably anisotropic before replay: 337 px / 7.0104 m horizontally, 419 px / 7.3152 m vertically. Its only explicit workflow flag, `correctAnisotropyFromSpans`, exercises the user-facing drawing-proportions correction, preserving the initial error. The baseline app reported a 1.4034981613556026 m check-span error. Stylized Redrow cutaways retain their independent failing/review characteristics and are not granted that correction flag.

## Same-house showcase and multi-floor PDFs

The preferred pair is `stroud-lennox-325-ground.png` and `stroud-lennox-325-first.png` under local `floors/`, derived from the exact same frozen publisher JPEG. The ground garage prints 6000 x 6000 mm; first-floor Bedroom 3 prints 3400 x 3600 mm. The original publisher PDF also contains both floor views. The separate original Wilford ground/first JPEGs provide an additional genuine matched image pair, but lack numeric scale values.

Norwich H contains three floors and elevations on a single original sheet. The architect examples are multi-page PDFs with actual floor views among other drawing types. Benton has nine PDF pages but only page 6 is a floor plan; Clark has eighteen PDF pages but its architectural floor plan is page 3. Page count must not be reported as automatically recognized floor count.

## Access and version notes

The previously supplied Norwich H copy was verified against the expected 2,472,964-byte original and SHA-256 `8d7f5226137974dd1d15be35b11f6531e9bc37f9bd390c9ae8b8f883a52ead02`. Other sources were downloaded successfully with the bundled Python urllib runtime and reopened. Lake County returned HTTP 403; no Lake source was counted. The independently downloaded Permit Sonoma example is counted under its own publisher. The Richard Morrison PDF's actual title block says **Smith Residence Alterations**, although the indexed search title says Johnson-Chien Sample; the manifest preserves this distinction. Stroud facade-specific image dimensions are used as printed on the exact frozen image, not mixed with a different facade's marketing summary.

## Reproduction and validation

1. Run `acquire_corpus.py` with the bundled Python runtime. Existing differing bytes are never silently overwritten.
2. Run `annotate_corpus.py` to produce the exact independent crops and local replay/holdout manifests.
3. Run `validate_corpus.py` to reopen all originals and rasters, recompute hashes, check coordinate bounds and export portable textual manifests.
4. Run development cases through the application independently. Only after fixes are complete, run `corpus-holdout.json`; do not tune production to its expected text or geometry.

This audit records provenance and truth, not application success. Application reports and UI evidence must state measured outcomes separately, including failure/review dispositions.
'''
    dest=REPO/'docs'/'real-plan-tests'/'sources-and-truth.md';dest.parent.mkdir(parents=True,exist_ok=True);dest.write_text(report,encoding='utf-8')
    summary={'validatedUtc':now,'distinctDesigns':len(acquisition['cases']),'developmentDesigns':len(dev['cases']),
      'holdoutDesigns':len(held['cases']),'originalFiles':file_count,'formats':formats,'originalPdfPages':pages,
      'developmentManifestSha256':hashlib.sha256((ROOT/'replay-manifest.json').read_bytes()).hexdigest(),
      'holdoutManifestSha256':hashlib.sha256((ROOT/'holdout-manifest.json').read_bytes()).hexdigest()}
    (ROOT/'validation.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    print(json.dumps(summary,indent=2))

if __name__=='__main__':main()
