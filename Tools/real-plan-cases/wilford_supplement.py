"""Measured Wilford supplement; never rewrites the frozen development/holdout set.

The original range JPEGs have a similar wall layout but no proven version code
equivalence. All rulers here therefore belong only to the exact official PDF
and its rendered same-page floor crops. This is the already-counted Wilford
design, not another distinct house toward the corpus requirement.
"""
from datetime import datetime, timezone
import copy
import hashlib
import json
from pathlib import Path
import urllib.request
from PIL import Image, ImageDraw
import pymupdf

REPO=Path(__file__).resolve().parents[2]
ROOT=REPO/'inputs'/'internet-floor-plans'
OUT=Path(__file__).resolve().parent
URL='https://assets.barratthomes.co.uk/pdfbrochures/dev000940.pdf'
EXPECTED_SHA='f81cdef3b03dec03a0851f511570aa5860838d1f2b08fe971d90a0bdae59c694'
FRAME=(1684,1191)
VERSION='DWH-5_P204-EC5DS00/SP433361'

def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()

def main():
    path=ROOT/'originals/dwh-wilford-measured/01.pdf'
    provenance=ROOT/'wilford-supplement-source.json'
    if not path.exists():
        with urllib.request.urlopen(urllib.request.Request(URL,headers={'User-Agent':'Mozilla/5.0 (floor-plan source verification)'}),timeout=40) as response:
            data=response.read();resolved=response.geturl();content_type=response.headers.get_content_type()
        assert hashlib.sha256(data).hexdigest()==EXPECTED_SHA,'Publisher bytes changed; inspect the new version before adopting it.'
        path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(data)
        metadata={'relativePath':'originals/dwh-wilford-measured/01.pdf','sourceUrl':URL,'resolvedUrl':resolved,
          'retrievedUtc':datetime.now(timezone.utc).isoformat(),'byteLength':len(data),'sha256':EXPECTED_SHA,
          'contentType':content_type,'format':'pdf'}
    else:
        assert sha(path)==EXPECTED_SHA,'Frozen source mismatch'
        metadata=json.loads(provenance.read_text(encoding='utf-8'))
    doc=pymupdf.open(path);assert len(doc)==25
    metadata['pages']=[{'index':i,'widthPoints':p.rect.width,'heightPoints':p.rect.height,
      'embeddedImageCount':len(p.get_images()),'textCharacterCount':len(p.get_text())} for i,p in enumerate(doc)]
    metadata['pdfMetadata']=doc.metadata
    metadata['selectedVersionCode']=VERSION;metadata['brochureVersion']='BDW003789/OCT23'
    metadata['selectedPageIndex0']=3
    provenance.write_text(json.dumps(metadata,indent=2),encoding='utf-8')
    page=doc[3]
    text=page.get_text()
    for expected in ['4362 x 3923 mm','3083 x 1780 mm','3923 x 2491 mm','3923 x 2931 mm']:
        assert expected in text,expected
    case={'id':'dwh-wilford-measured','distinctDesignKey':'dwh-wilford','countedAsNewDesign':False,'split':'supplemental',
      'publisher':'David Wilson Homes / Barratt official assets','sourcePageUrl':URL,'sourceTitle':'Nant Y Castell brochure - Wilford house type',
      'sourceVersionCode':VERSION,'brochureVersion':'BDW003789/OCT23','files':[metadata],'floors':[],
      'inspectionStatus':'visually-inspected',
      'comparisonWithFrozenJpegs':'Similar house wall topology, but changed furniture/captions (BED 1 versus BEDROOM 1; BH ST versus ST) and no explicit matching version identity. Do not transfer this supplement\'s dimensions to the earlier JPEGs.'}
    # Ruler endpoints below are exact red-marker apex vertices in native PDF
    # points. Their tips visibly contact the room inner faces. Label/evidence
    # boxes retain the independently inspected preview reference coordinates.
    specifications=[
      ('ground','Ground floor',(255,185,650,885),
       [((162.71499633789062,162.2506103515625),(284.4941101074219,162.2506103515625),3.923,'Lounge/Dining 4362 x 3923 mm: exact horizontal red-marker apex contacts at inner wall faces',(397,810,518,829)),
        ((237.90809631347656,260.78741455078125),(237.90809631347656,356.54779052734375),3.083,'Kitchen 3083 x 1780 mm: exact vertical red-marker apex contacts at inner wall faces',(397,828,518,845))],
       [('LOUNGE',(424,315,487,337),'open-zone'),('DINING',(500,435,552,457),'open-zone'),
        ('HALL',(401,583,444,608),'circulation'),('KITCHEN',(465,623,536,648),'room'),
        ('WC',(341,640,372,668),'room'),('ST',(343,455,369,480),'storage')],
       [['LOUNGE','DINING']],5),
      ('first','First floor',(1030,210,1445,885),
       [((550.9727172851562,172.06890869140625),(672.8626098632812,172.06890869140625),3.923,'Bedroom 1 3923 x 2491 mm: exact horizontal red-marker apex contacts at inner wall faces',(1173,810,1297,829)),
        ((616.0906982421875,132.21868896484375),(616.0906982421875,211.61318969726562),2.491,'Bedroom 1 3923 x 2491 mm: exact vertical red-marker apex contacts at inner wall faces',(1173,810,1297,829))],
       [('BEDROOM 1',(1240,332,1331,357),'room'),('LANDING',(1167,480,1237,507),'circulation'),
        ('BATHROOM',(1247,488,1339,514),'room'),('BEDROOM 2',(1240,613,1331,640),'room'),('ST',(1126,575,1155,600),'storage')],[],5)
    ]
    for fid,name,crop,spans,rooms,groups,count in specifications:
        norm=[crop[0]/FRAME[0],crop[1]/FRAME[1],crop[2]/FRAME[0],crop[3]/FRAME[1]]
        clip=pymupdf.Rect(norm[0]*page.rect.width,norm[1]*page.rect.height,norm[2]*page.rect.width,norm[3]*page.rect.height)
        pix=page.get_pixmap(matrix=pymupdf.Matrix(6,6),clip=clip)
        im=Image.frombytes('RGB',(pix.width,pix.height),pix.samples)
        relative=f'floors/dwh-wilford-measured-{fid}.png';image_path=ROOT/relative;im.save(image_path)
        cw,ch=crop[2]-crop[0],crop[3]-crop[1]
        def xy(point):return [(point[0]-crop[0])/cw,(point[1]-crop[1])/ch]
        def native_xy(point):return [(point[0]*6-pix.x)/pix.width,(point[1]*6-pix.y)/pix.height]
        def box(rect):return xy(rect[:2])+xy(rect[2:])
        floor={'id':fid,'name':name,'file':metadata['relativePath'],'fileIndex':0,'pageIndex0':3,
          'sourceRectNormalized':norm,'clockwiseQuarterTurns':0,'rasterPath':relative,
          'widthPx':im.width,'heightPx':im.height,'rasterSha256':sha(image_path),
          'calibrationSpans':[],'rooms':[],'topologyGroups':groups,'expectedEnclosedRooms':count,
          'expectedNamedSpaceCount':len(rooms),'expectedScaleReview':False,
          'countConvention':'Virtually close real door openings; keep doorless passages connected. Include enclosed store and landing. Exclude furniture rectangles.',
          'caveats':['Rulers apply only to this exact measured PDF variant. Dimension values are read from the printed table; red triangles identify drawing endpoints. The crop retains the applicable table below the plan.']}
        # Human-reviewed common physical corner, from the outermost filled
        # wall rectangle of each drawing; not a global ink bounding box and
        # not a proposal produced by the recognition algorithm.
        corner=([152.25750732421875,121.88751220703125] if fid=='ground'
                else [540.6405029296875,121.88848876953125])
        wall_rect=([152.25750732421875,121.88751220703125,155.5574951171875,288.0765075683594] if fid=='ground'
                   else [540.6405029296875,121.88848876953125,543.8095092773438,363.7124938964844])
        floor['alignmentPointNormalized']=native_xy(corner)
        floor['alignmentPointPixels']=[corner[0]*6-pix.x,corner[1]*6-pix.y]
        floor['alignmentPointSourcePdf']=corner
        floor['alignmentReference']={'name':'Common rear-left exterior wall corner',
          'definition':'Intersection of exterior face of the left/west long wall with exterior face of the rear/main top wall. Excludes opening door leaves, window frames and other projecting ink.',
          'sourcePageIndex0':3,'sourceFilledWallRectanglePdf':wall_rect,
          'sourceDrawingIndex':8 if fid=='ground' else 108,
          'method':'Human-reviewed source correspondence for ordinary SetOrigin alignment; not automatic floor matching.'}
        if fid=='ground':
            floor['caveats'].append('A hinged door separates Kitchen and Hall; the thin door leaf lies horizontally above the dishwasher, with a curved swing arc returning to the upper jamb. Kitchen and Hall are separate physical regions. Lounge and dining share one open room. The L-shaped Lounge/Dining 4362 mm maximum length is not used as a check ruler.')
            floor['topologyVerification']={'sourcePageIndex0':3,'nativePdfDetailRectPoints':[200,275,285,350],
              'inspectionRenderScale':12,'finding':'Quarter-circle swing arc plus horizontal open door leaf across the Kitchen/Hall partition opening unambiguously identifies a hinged door. Virtually closing this actual door creates a separate Kitchen polygon; total ground-floor physical regions = 5.'}
        for a,b,length,evidence,evidence_rect in spans:
            floor['calibrationSpans'].append({'p1Normalized':native_xy(a),'p2Normalized':native_xy(b),'lengthMetres':length,
              'evidenceText':evidence,'evidenceBoxNormalized':box(evidence_rect),'sourceVersionCode':VERSION,
              'sourcePointsPdf':[list(a),list(b)],'endpointPixels':[[a[0]*6-pix.x,a[1]*6-pix.y],[b[0]*6-pix.x,b[1]*6-pix.y]],
              'endpointBasis':'Exact source vector apex contacting room inner face; not inset triangle centre.',
              'confidence':'native-vector-tip-and-visually-verified','independentOfProduction':True})
        if fid=='first':
            floor['sourceScaleDiscrepancy']={'basis':'Independent PDF vector red tips divided by the unchanged printed dimensions.',
              'horizontalPointsPerMetre':(672.8626098632812-550.9727172851562)/3.923,
              'verticalPointsPerMetre':(211.61318969726562-132.21868896484375)/2.491,
              'relativeAxisDifference':((211.61318969726562-132.21868896484375)/2.491)/((672.8626098632812-550.9727172851562)/3.923)-1,
              'disposition':'Preserve this source discrepancy for review; no automatic aspect correction is authorized by this manifest.'}
            floor['caveats'].append('Exact inner-face red-marker tips reveal approximately 2.58 percent horizontal/vertical scale disagreement against the printed Bedroom 1 dimensions. Do not move the marks or change printed values to force an application result; require honest scale review if outside tolerance.')
        for label,rect,kind in rooms:floor['rooms'].append({'name':label,'labelBoxNormalized':box(rect),'spatialKind':kind})
        case['floors'].append(floor)
        qa=im.copy();qa.thumbnail((900,1600));draw=ImageDraw.Draw(qa)
        for room in floor['rooms']:
            b=room['labelBoxNormalized'];draw.rectangle([b[0]*qa.width,b[1]*qa.height,b[2]*qa.width,b[3]*qa.height],outline='orange',width=2)
        for span in floor['calibrationSpans']:
            a=span['p1Normalized'];b=span['p2Normalized'];draw.line([a[0]*qa.width,a[1]*qa.height,b[0]*qa.width,b[1]*qa.height],fill='#0080ff',width=3)
        qa.save(ROOT/'qa'/f'dwh-wilford-measured-{fid}.png')
    manifest={'schemaVersion':1,'root':str(ROOT),'coordinateConvention':'source crop normalized on unrotated displayed PDF page; ruler and label coordinates normalized within final crop',
      'corpusPolicy':'Supplemental source for already-counted dwh-wilford design; frozen 21/3 corpus manifests are unchanged.','cases':[case]}
    pdf_target=ROOT/'wilford-measured-pdf-manifest.json';pdf_target.write_text(json.dumps(manifest,indent=2),encoding='utf-8')
    images=copy.deepcopy(manifest);image_case=images['cases'][0]
    for floor in image_case['floors']:
        image_path=ROOT/floor['rasterPath']
        image_case['files'].append({'relativePath':floor['rasterPath'],'format':'png','contentType':'image/png',
          'byteLength':image_path.stat().st_size,'sha256':sha(image_path),'widthPx':floor['widthPx'],'heightPx':floor['heightPx'],
          'derivedFrom':{'sourceUrl':URL,'sha256':EXPECTED_SHA,'pageIndex0':3,'sourceRectNormalized':floor['sourceRectNormalized'],'renderScale':6}})
        floor['file']=floor['rasterPath'];floor['fileIndex']=len(image_case['files'])-1;floor['pageIndex0']=0;floor['sourceRectNormalized']=[0,0,1,1]
    image_target=ROOT/'wilford-measured-images-manifest.json';image_target.write_text(json.dumps(images,indent=2),encoding='utf-8')
    for name,m in [('wilford-measured-pdf.json',manifest),('wilford-measured-images.json',images)]:
        portable=copy.deepcopy(m);portable['root']='../../inputs/internet-floor-plans';(OUT/name).write_text(json.dumps(portable,indent=2),encoding='utf-8')
    for m in [manifest,images]:
        for f in m['cases'][0]['floors']:
            for s in f['calibrationSpans']:
                assert all(0<=v<=1 for key in ['p1Normalized','p2Normalized','evidenceBoxNormalized'] for v in s[key])
            assert all(0<=v<=1 for r in f['rooms'] for v in r['labelBoxNormalized'])
    print(json.dumps({'sourceSha256':EXPECTED_SHA,'sourceBytes':path.stat().st_size,'version':VERSION,
      'pdfManifest':str(pdf_target),'imageManifest':str(image_target),'floorImages':[str(ROOT/f['rasterPath']) for f in case['floors']],
      'frozenDevelopmentSha256':sha(ROOT/'replay-manifest.json'),'frozenHoldoutSha256':sha(ROOT/'holdout-manifest.json')},indent=2))

if __name__=='__main__':main()
