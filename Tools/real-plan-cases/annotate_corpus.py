"""Independent, manually inspected public-plan truth and lossless test crops.

Pixel reference coordinates below are observations of the frozen previews,
not values recovered from or used by production recognition. No original or
derived copyrighted raster is committed. Coordinates are normalized into the
exact crop exported for test replay. Physical rooms, open-plan named zones,
circulation, storage and outdoor areas are explicitly distinguished.
"""
import copy
import hashlib
import json
from pathlib import Path
from PIL import Image
import pymupdf

ROOT = Path(__file__).resolve().parents[2] / 'inputs' / 'internet-floor-plans'

def rect_norm(rect, frame):
    w,h=frame
    return [rect[0]/w,rect[1]/h,rect[2]/w,rect[3]/h]

def build_floor(case, fid, name, file_index, page, frame, crop, spans, rooms, turns=0, caveats=None):
    source=case['files'][file_index]['relativePath']
    path=ROOT/source
    if path.suffix=='.pdf':
        doc=pymupdf.open(path); p=doc[page]
        r=rect_norm(crop, frame)
        clip=pymupdf.Rect(r[0]*p.rect.width,r[1]*p.rect.height,r[2]*p.rect.width,r[3]*p.rect.height)
        scale=min(3,2400/max(clip.width,clip.height))
        pix=p.get_pixmap(matrix=pymupdf.Matrix(scale,scale),clip=clip)
        im=Image.frombytes('RGB',(pix.width,pix.height),pix.samples)
    else:
        original=Image.open(path).convert('RGBA')
        im=Image.new('RGBA',original.size,'white'); im.alpha_composite(original); im=im.convert('RGB')
        r=rect_norm(crop,frame)
        im=im.crop((round(r[0]*im.width),round(r[1]*im.height),round(r[2]*im.width),round(r[3]*im.height)))
    if turns:
        im=im.rotate(-90*turns,expand=True)
    out=f'floors/{case["id"]}-{fid}.png'
    (ROOT/'floors').mkdir(exist_ok=True)
    im.save(ROOT/out)
    # span/label observations are in the final oriented reference crop frame.
    cw,ch=crop[2]-crop[0],crop[3]-crop[1]
    if turns%2: cw,ch=ch,cw
    def xy(pt):return [(pt[0]- (0 if turns else crop[0]))/cw,(pt[1]-(0 if turns else crop[1]))/ch]
    result={'id':fid,'name':name,'file':source,'fileIndex':file_index,'pageIndex0':page,
            'sourceRectNormalized':r,'clockwiseQuarterTurns':turns,
            'rasterPath':out,'widthPx':im.width,'heightPx':im.height,
            'rasterSha256':hashlib.sha256((ROOT/out).read_bytes()).hexdigest(),
            'calibrationSpans':[],'rooms':[],'caveats':caveats or []}
    for a,b,length,evidence in spans:
        result['calibrationSpans'].append({'p1Normalized':xy(a),'p2Normalized':xy(b),
          'lengthMetres':length,'evidenceText':evidence,'confidence':'visually-verified','independentOfProduction':True})
    for room_name,box,kind in rooms:
        a=xy(box[:2]); b=xy(box[2:]);result['rooms'].append({'name':room_name,'labelBoxNormalized':a+b,'spatialKind':kind})
    result['expectedNamedSpaceCount']=len(result['rooms'])
    result['expectedEnclosedLabelledRoomCount']=sum(x['spatialKind']=='room' for x in result['rooms'])
    result['expectedScaleReview']=len(spans)<2
    return result

def annotate(manifest):
    cases={c['id']:c for c in manifest['cases']}
    def add(cid,*args,**kwargs):
        cases[cid]['floors'].append(build_floor(cases[cid],*args,**kwargs));cases[cid]['inspectionStatus']='visually-inspected'

    add('norwich-h','ground','Ground floor',0,0,(1800,1272),(70,620,403,1153),
        [((132,724),(367,724),5.5,'5500 mm overall width (dimension above ground-floor plan)'),
         ((132,724),(132,1109),9.0,'9000 mm main footprint depth (left dimension; excludes rear bay projection)')],
        [('Living/Dining',(182,766,281,797),'room'),('Shower Room',(180,882,284,918),'room'),
         ('Hall',(282,943,321,974),'circulation'),('Kitchen',(241,1000,300,1036),'room'),('Store',(319,894,359,927),'storage')],
        caveats=['Colour-filled architect plan with red dashed end-terrace window annotations. Overall main footprint excludes rear living/dining bay. One source drawing has three floors; counted as one distinct house.'])
    add('stroud-bronte-240','ground','Ground floor',1,0,(3518,2038),(0,0,3518,2038),
        [((550,330),(3188,330),22.35,'22350 OVERALL mm, top dimension line, porch post to rear wall'),
         ((550,330),(550,1795),12.4,'12400 OVERALL mm, left dimension line, garage wall to opposite house wall')],
        [('GARAGE',(980,655,1176,751),'room'),('MEDIA',(1667,727,1862,826),'room'),('BATH',(1972,661,2097,711),'room'),
         ('LAUNDRY',(2183,547,2239,826),'room'),('WC',(1913,895,1987,947),'room'),
         ('BED 2',(2402,760,2573,858),'room'),('BED 3',(2867,759,3053,857),'room'),
         ('BED 4',(2841,1011,3063,1110),'room'),('WIR',(2967,938,3093,988),'storage'),
         ('STUDY NOOK',(2350,1042,2619,1095),'zone'),('BED 1',(816,1410,1030,1511),'room'),
         ('HER WIR',(707,1194,852,1306),'storage'),('HIS WIR',(1018,1193,1108,1306),'storage'),
         ('ENSUITE',(1199,1580,1404,1635),'room'),('WC',(1267,1229,1358,1283),'room'),
         ('BUTLERS PANTRY',(1574,1586,1731,1684),'room'),('KITCHEN',(1563,1211,1619,1397),'zone'),
         ('DINING',(1943,1216,2118,1315),'zone'),('FAMILY',(2378,1547,2584,1653),'zone'),
         ('ALFRESCO',(2951,1370,3187,1464),'outdoor'),('PORCH',(604,1032,782,1082),'outdoor')],
        caveats=['Landscape metric raster; fixed furniture, tiled hatching and neon green beds are original. Kitchen/dining/family/study nook are named zones in one connected open interior. Built-in robes/linen cupboards are additional storage, not bedrooms.'])
    add('redrow-oxford','ground','Ground floor cutaway',0,0,(1800,1013),(40,175,635,790),
        [((82,662),(276,662),3.23,'Legend 1 Lounge 4.85 x 3.23 m; white width arrows inside lounge'),
         ((152,462),(152,745),4.85,'Legend 1 Lounge 4.85 x 3.23 m; white length arrows, bay included')],
        [('Lounge',(182,527,208,554),'room'),('Kitchen/Dining',(377,310,405,337),'room'),
         ('Utility',(495,280,523,308),'room'),('Cloaks',(525,359,554,387),'room'),('Garage',(471,546,500,575),'room')],
        caveats=['Intentionally difficult/review case: 3D furnished cutaway, numeric room markers, room names/dimensions are in legend outside floor crop. Stylized wall perspective makes dimension endpoints approximate; automatic label recovery is not expected from cropped numeric markers.'])
    add('benton-sample','ground','Scanned ground floor',0,5,(918,1188),(0,0,918,1188),
        [((374,185),(711,185),7.0104,'23 ft 0 in top dimension between kitchen/dining segment ends'),
         ((117,185),(117,604),7.3152,'24 ft 0 in left dwelling depth dimension')],
        [('BEDROOM #2',(153,227,228,263),'room'),('BATH',(270,280,305,309),'room'),
         ('KITCHEN',(484,247,551,282),'zone'),('DINING',(619,251,666,284),'zone'),
         ('GARAGE',(875,343,931,373),'room'),('LIVING ROOM',(520,503,606,541),'zone'),
         ('BEDROOM #1',(151,504,227,542),'room'),('BEDROOM #3',(286,507,362,544),'room'),
         ('CLOSET',(139,356,201,378),'storage'),('CLOSET',(138,393,201,414),'storage'),('CLOSET',(284,438,336,459),'storage')],turns=1,
        caveats=['Image-only scanned PDF page 6 requires 90-degree clockwise rotation. Heavy annotations and dimension strings. Horizontal and vertical pixel scales differ in the scan; preserve the two perpendicular calibrations independently. Kitchen/dining/living are open zones.'])
    add('clark-sample','ground','Annotated ground floor',0,2,(1800,1165),(235,86,1412,950),
        [((393,235),(1283,235),20.4724,'67 ft 2 in overall width, top and bottom dimension strings'),
         ((1283,235),(1283,817),13.4112,'44 ft 0 in overall main depth, right exterior dimension')],
        [('M. BEDROOM',(463,319,554,339),'room'),('BATH',(433,438,470,456),'room'),
         ('CLOSET',(498,418,544,437),'storage'),('BEDROOM #2',(450,645,548,665),'room'),
         ('BATH',(598,642,628,657),'room'),('BEDROOM #3',(670,646,760,666),'room'),
         ('FAMILY ROOM',(689,347,788,368),'zone'),('DINING AREA',(860,310,952,330),'zone'),
         ('KITCHEN',(1066,300,1133,320),'zone'),('OFFICE',(870,478,921,498),'room'),
         ('LAUNDRY',(1080,424,1133,441),'room'),('GARAGE',(1166,628,1225,649),'room'),('PORCH',(864,612,914,634),'outdoor')],
        caveats=['Dense permit-example PDF, room labels intermixed with construction/electrical notes and large diagonal information-only watermark. Family/dining/kitchen form an open zone. Linen and pantry labels are storage.'])

    add('norwich-h','first','First floor',0,0,(1800,1272),(414,685,713,1153),
        [((445,724),(680,724),5.5,'5500 mm main width shared with dimensioned ground-floor footprint'),
         ((445,724),(445,1109),9.0,'9000 mm main depth shared with dimensioned ground-floor footprint')],
        [('Principal Bedroom',(475,799,552,855),'room'),('Ensuite',(611,789,674,823),'room'),
         ('Store',(620,891,667,922),'storage'),('Bedroom',(500,1015,571,1048),'room'),('Bathroom',(594,993,671,1030),'room')],
        caveats=['Two bedrooms and two washrooms; unlabelled landing/stairs are circulation. Same-house shared main perimeter dimensions are printed at ground-floor view.'])
    add('norwich-h','second','Second floor',0,0,(1800,1272),(726,685,1015,1153),
        [((754,724),(989,724),5.5,'5500 mm main width shared with dimensioned ground-floor footprint'),
         ((754,724),(754,1109),9.0,'9000 mm main depth shared with dimensioned ground-floor footprint')],
        [('Bedroom',(831,817,914,852),'room'),('Store',(914,923,957,955),'storage'),('Study',(848,1021,904,1055),'room')],
        caveats=['Bedroom/study plus storage; landing/stair void is not a bedroom. Same-house shared main perimeter dimensions.'])
    add('stroud-lennox-325','ground','Ground floor',1,0,(1500,1307),(40,40,1460,650),
        [((1004,400),(1318,400),6.0,'GARAGE 6000x6000 mm, interior clear horizontal span'),
         ((1200,260),(1200,570),6.0,'GARAGE 6000x6000 mm, interior clear vertical span')],
        [('KITCHEN',(540,207,628,236),'zone'),('DINING',(363,235,434,272),'zone'),('LIVING',(440,465,490,511),'zone'),
         ("BUTLER'S PANTRY",(666,199,725,232),'room'),('STORE',(753,257,790,282),'storage'),
         ('STUDY',(962,107,1042,149),'zone'),('ENTRY',(989,193,1057,220),'circulation'),
         ('PWD',(900,325,951,355),'room'),("L'DRY",(882,444,935,470),'room'),
         ('MEDIA ROOM',(733,446,808,515),'room'),('GARAGE',(1110,394,1199,441),'room'),
         ('PORCH',(1120,150,1190,174),'outdoor'),('ALFRESCO',(177,148,286,190),'outdoor')],
        caveats=['Matched house floors from a single frozen publisher JPEG and PDF. Grey dashed LINE OF FLOOR ABOVE is annotation, not a wall. Study is an open entry-side nook. Living/dining/kitchen share one open interior.'])
    add('stroud-lennox-325','first','First floor',1,0,(1500,1307),(390,700,1445,1210),
        [((450,1045),(634,1045),3.6,'BED 3 3400x3600 mm, horizontal interior span is 3600 mm'),
         ((480,998),(480,1174),3.4,'BED 3 3400x3600 mm, vertical interior span is 3400 mm')],
        [('BED 4',(494,862,570,912),'room'),("CHILD'S RETREAT",(634,776,714,841),'zone'),
         ('BED 3',(508,1025,573,1067),'room'),('BATH',(711,1068,761,1102),'room'),('WC',(645,1112,681,1145),'room'),
         ('BED 2',(846,1018,919,1066),'room'),('W.I.R.',(955,1024,1004,1056),'storage'),
         ("PARENTS' RETREAT",(937,920,1090,964),'zone'),('BED 1',(1180,978,1254,1021),'room'),
         ('ENS',(1032,1080,1079,1109),'room'),('W.I.R.',(1183,1101,1251,1139),'storage'),
         ('BALCONY',(1323,977,1420,1022),'outdoor'),('LINEN',(722,965,773,991),'storage')],
        caveats=['VOID is a floor opening, not a room. Child retreat shares landing; parent retreat connects openly to Bedroom 1. Separate toilet in ensuite is a physically enclosed unlabelled compartment.'])
    add('stroud-alfred-190','ground','Ground floor',1,0,(1500,911),(0,0,1500,911),
        [((114,185),(1310,185),20.99,'20,990 OVERALL mm, left wall to rightmost Bedroom 4 wall'),
         ((1310,185),(1310,822),11.16,'11,160 OVERALL mm, garage top to main-suite rear wall')],
        [('LAUNDRY',(196,290,284,317),'room'),('BATH',(191,401,244,428),'room'),('BED. 2',(433,378,497,419),'room'),
         ('BED. 3',(188,510,262,556),'room'),('LIVING',(403,430,474,472),'zone'),('KITCHEN',(695,249,770,274),'zone'),
         ('DINING',(676,376,751,416),'zone'),('DOUBLE GARAGE',(928,337,1076,382),'room'),
         ('ENTRY',(976,573,1049,611),'circulation'),('MASTER BEDROOM',(801,620,958,665),'room'),
         ('WIR',(1012,644,1052,671),'storage'),('ENSUITE',(974,738,1048,766),'room'),('BED. 4',(1180,619,1253,664),'room'),
         ('ALFRESCO',(592,657,699,701),'outdoor'),('PORCH',(1170,563,1239,588),'outdoor')],
        caveats=['Four bedrooms in an irregular footprint. Metric dimensions and fixed furnishings printed in original. Living/dining/kitchen are open zones; bathroom toilet is in same room.'])
    add('stroud-azalea-252','ground','Ground floor',1,0,(1500,1393),(30,20,1480,700),
        [((99,112),(1336,112),19.55,'19,550 OVERALL mm, far left line to porch far right'),
         ((1336,112),(1336,644),8.39,'8,390 OVERALL mm, top house wall to garage bottom')],
        [('FAMILY ROOM',(383,142,528,187),'zone'),('STUDY',(882,162,953,208),'zone'),
         ('GARDEN STORAGE',(1060,136,1159,184),'storage'),('ENTRY',(1004,215,1077,243),'circulation'),
         ('DOUBLE GARAGE',(951,433,1116,474),'room'),('PWD',(650,395,695,418),'room'),
         ('LAUNDRY',(727,501,818,524),'room'),('PANTRY',(620,501,704,524),'room'),('KITCHEN',(429,501,520,525),'zone'),
         ('DINING',(217,534,283,574),'zone'),('AL FRESCO',(155,118,272,169),'outdoor'),('PORCH',(1217,195,1289,220),'outdoor')],
        caveats=['Two-storey plan: this crop contains ground floor only, no bedrooms. Stairs, dashed outline of floor above, laundry chute and exterior clothesline retained.'])
    add('stroud-banksia-257','ground','Ground floor',1,0,(1500,932),(0,0,1500,932),
        [((78,160),(1353,160),26.62,'26,620 OVERALL mm, garage left to ensuite right'),
         ((1353,160),(1353,834),14.09,'14,090 OVERALL mm, alfresco top to porch/Bedroom 2 rear')],
        [('DOUBLE GARAGE',(160,447,298,481),'room'),('LAUNDRY',(387,444,413,524),'room'),('BATH',(490,473,535,496),'room'),
         ('WC',(566,446,594,468),'room'),("BUTLER'S PANTRY",(642,399,683,466),'room'),('KITCHEN',(733,550,804,570),'zone'),
         ('DINING',(848,338,904,370),'zone'),('FAMILY',(998,338,1057,370),'zone'),
         ('MASTER BEDROOM',(1131,399,1279,431),'room'),('WIR',(1144,673,1177,695),'storage'),
         ('ENSUITE',(1240,681,1311,702),'room'),('MEDIA',(947,752,1003,786),'room'),('ENTRY',(861,648,918,684),'circulation'),
         ('BED 2',(709,747,762,783),'room'),('BED. 3',(559,717,611,752),'room'),('BED. 4',(435,717,493,752),'room'),
         ('ALFRESCO',(1033,260,1130,298),'outdoor'),('PATIO',(1190,322,1247,355),'outdoor'),('PORCH',(859,771,917,806),'outdoor')],
        caveats=['Dimensions are the CLASSIC image version actually frozen here; page marketing summary may differ by facade. Four bedrooms; built-in robes are storage. Broad open kitchen/dining/family area.'])
    add('stroud-studio-two-50','ground','Studio ground floor',1,0,(1123,1500),(130,95,1050,1400),
        [((306,309),(974,309),5.71,'5,710 OVERALL mm, exterior width'),
         ((306,309),(306,1335),8.755,'8,755 OVERALL mm, exterior depth including alfresco')],
        [('MASTER BEDROOM',(617,349,886,411),'zone'),('BATH',(433,526,520,556),'room'),
         ('KITCHEN',(430,900,568,975),'zone'),('LIVING',(638,960,775,1028),'zone'),('ALFRESCO',(585,1240,747,1316),'outdoor')],
        caveats=['Small studio: bedroom is divided by feature timber slats, not an enclosed conventional bedroom; kitchen and living are open. Alfresco included in depth dimension.'])

    for cid, crop, spans, rooms in [
        ('redrow-kensington',(65,110,430,800),[((110,264),(395,264),5.06,'Kitchen/Dining 5.06 x 3.67 m, white horizontal arrows'),((260,150),(260,357),3.67,'Kitchen/Dining 5.06 x 3.67 m, white vertical arrows')],[('Kitchen/Dining',(311,257,338,284),'room'),('Cloaks',(353,452,379,479),'room'),('Garage',(174,553,201,580),'room')]),
        ('redrow-highgate',(160,422,626,855),[((195,700),(353,700),3.62,'Lounge 5.03 x 3.62 m, white horizontal arrows'),((275,610),(275,817),5.03,'Lounge 5.03 x 3.62 m, white vertical arrows')],[('Lounge',(274,728,299,754),'room'),('Family',(491,687,519,714),'zone'),('Kitchen',(507,512,533,540),'zone'),('Dining',(344,522,370,548),'zone'),('Utility',(225,492,251,518),'room'),('Cloaks',(225,560,251,588),'room')]),
        ('redrow-lincoln3',(55,215,430,770),[((223,583),(398,583),3.23,'Lounge 4.58 x 3.23 m, horizontal white arrows'),((302,462),(302,710),4.58,'Lounge 4.58 x 3.23 m, vertical white arrows')],[('Kitchen/Dining',(157,347,183,373),'room'),('Lounge',(289,604,315,630),'room'),('Cloaks',(107,647,133,673),'room')]),
    ]:
        add(cid,'ground','Ground floor cutaway',0,0,(1800,1013),crop,spans,rooms,
            caveats=['Furnished 3D cutaway with numeric markers: room names and dimensions are in separate printed legend outside floor crop. Arrows identify approximate measured spans; perspective/illustrative rendering can require review.'])

    add('sonoma-sample','ground','Permit example ground floor',0,0,(918,1188),(115,215,805,850),
        [((237,403),(695,403),14.6304,'48 ft 0 in overall top dimension'),
         ((695,403),(695,746),10.9728,'36 ft 0 in overall right depth dimension, garage included')],
        [('BEDROOM #2',(332,360,405,383),'room'),('BEDROOM #1',(266,566,336,588),'room'),
         ('WALK IN CLOSET',(257,414,307,445),'storage'),('ENTRY',(365,539,407,559),'circulation'),
         ('LIVING ROOM',(461,497,532,516),'room'),('KITCHEN',(596,484,645,504),'room'),
         ('GARAGE',(610,671,654,690),'room'),('DECK',(537,347,570,369),'outdoor')],
        caveats=['Scan/image-based 4-page county sample. Unlabelled bathroom is a physical enclosed room; not counted as a matched text label. Source was published by Permit Sonoma; blocked Lake County copy was not substituted or counted.'])

    for cid,rooms in [
        ('dwh-wilford',[('LOUNGE',(468,232,594,264),'zone'),('DINING',(605,472,709,508),'zone'),('ST',(345,464,390,499),'storage'),
          ('HALL',(442,700,517,734),'circulation'),('WC',(340,803,393,837),'room'),('KITCHEN',(546,786,644,821),'room')]),
        ('dwh-hollinwood',[('LOUNGE',(156,463,266,491),'room'),('UTILITY',(430,273,520,302),'room'),('ST',(440,438,478,466),'storage'),
          ('KITCHEN',(625,281,742,309),'zone'),('DINING',(663,557,755,585),'zone'),('FAMILY',(818,572,912,598),'zone'),
          ('WC',(507,554,554,584),'room'),('HALL',(432,674,501,704),'circulation'),('ST',(356,764,400,797),'storage')]),
        ('dwh-holden',[('LOUNGE',(270,729,348,750),'room'),('STUDY',(685,752,748,775),'room'),('HALL',(544,728,591,751),'circulation'),
          ('ST',(773,576,805,601),'storage'),('WC',(718,484,752,508),'room'),('UTILITY',(725,373,797,395),'room'),
          ('KITCHEN',(268,307,349,331),'zone'),('DINING',(488,241,553,265),'zone'),('FAMILY',(598,316,663,338),'zone')]),
        ('dwh-avondale',[('LOUNGE',(230,294,336,325),'room'),('UTILITY',(500,441,594,472),'room'),('BREAKFAST',(637,453,777,485),'zone'),
          ('KITCHEN',(713,569,821,599),'zone'),('DINING',(705,772,797,804),'zone'),('HALL',(464,772,530,805),'circulation'),
          ('STUDY',(196,773,279,806),'room'),('WC',(153,608,200,640),'room'),('ST',(246,520,281,551),'storage')]),
    ]:
        add(cid,'ground','Ground floor',0,0,(1024,1024),(0,0,1024,1024),[],rooms,
            caveats=['Publisher JPEG contains room labels and dimension-location triangles but NO numeric dimensions. Do not infer scale from furniture or fetch dimensions from an unmatched development/version. Correct outcome is explicit user calibration/review.'])
    add('dwh-wilford','first','First floor',1,0,(1024,1024),(0,0,1024,1024),[],
        [('BED 1',(568,217,669,256),'room'),('LANDING',(404,426,546,465),'circulation'),('BATH',(590,521,683,560),'room'),
         ('BH ST',(310,672,408,713),'storage'),('BED 2',(562,794,664,835),'room')],
        caveats=['Same-house separate original first-floor JPEG. Two bedrooms; no numeric scale values present in either original.'])
    add('morrison-johnson-chien','ground','First floor / ground level',0,2,(1800,1165),(165,390,690,1090),
        [((219,699),(315,699),2.413,'7 ft 11 in horizontal interior dimension at Family south wall'),
         ((365,745),(365,788),1.0668,'3 ft 6 in vertical Hall dimension beside stairs')],
        [('Family',(295,614,328,636),'room'),('Kitchen',(485,629,524,650),'room'),('Dining',(494,769,529,790),'room'),
         ('Living',(500,907,538,931),'room'),('Study',(261,914,293,936),'room'),('Bath #1',(272,828,310,848),'room'),
         ('Hall',(354,751,380,773),'circulation'),('Entry',(368,921,403,943),'circulation'),('Comm. Clos.',(313,707,341,741),'storage')],
        caveats=['Authentic 2012 architect sample; drawing title is Smith Residence Alterations (100 Anystreet Way), despite the web search title Johnson-Chien Sample. Hand-lettered labels, clouds, note leaders and material hatching retained. Calibrated from visible dimension strings, not paper scale.'])
    cases['morrison-johnson-chien']['sourceTitle']='Smith Residence Alterations - publisher Sample-CDs.pdf (2012)'
    add('transforming-architecture-cd','ground','Ground floor renovation/demolition plan',0,1,(1800,1200),(70,300,1540,1120),[],
        [('SUNROOM',(507,432,552,450),'room'),('W.I.C.',(222,563,246,580),'storage'),('MASTER BATH',(335,563,367,587),'room'),
         ('MASTER BED',(249,696,299,715),'room'),('STUDY',(258,813,291,833),'room'),('KITCHEN',(644,564,679,582),'zone'),
         ('CRAFT ROOM',(824,586,885,606),'zone'),('PANTRY',(1003,520,1038,540),'room'),
         ('LAUNDRY/MUDROOM',(1155,542,1204,570),'room'),('GARAGE',(1074,652,1113,671),'room'),
         ('LIVING ROOM',(596,757,651,780),'zone'),('DINING ROOM',(427,788,486,809),'zone'),('PORCH',(497,889,532,909),'outdoor')],
        caveats=['9-page authentic architect renovation set contains ground and basement floor plans on different sheets. This view mixes existing/new/demo line types and numbered details. No linear numeric dimension strings on this floor view; require calibration, do not treat annotation/door numbers as dimensions.'])
    add('persimmon-souter','ground','Unlabelled ground floor',0,0,(470,541),(0,0,470,541),[],[],
        caveats=['Authentic publisher PNG with transparency, low resolution, walls/doors/stairs only. NO room labels or numeric scale cues. The empty room-label truth is intentional; invented names or confident automatic scale would be wrong. Geometry supports manual review.'])

    add('stroud-sunbird-280','ground','Ground floor',1,0,(1500,938),(45,30,1445,905),
        [((109,157),(1288,157),24.2,'24,200 OVERALL mm, left master-suite side to far right child-bedroom side'),
         ((1288,157),(1288,866),14.57,'14,570 OVERALL mm, top bedroom wing to garage rear')],
        [('MASTER BEDROOM',(157,636,309,675),'room'),('WC',(150,724,183,751),'room'),('ENSUITE',(210,736,287,767),'room'),
         ('WIR',(415,741,455,768),'storage'),('WIL',(531,743,566,772),'storage'),('LAUNDRY',(608,682,635,766),'room'),
         ('KITCHEN',(548,587,624,613),'zone'),('WIP',(709,568,747,594),'room'),('MEDIA',(811,616,875,659),'room'),
         ('LIVING',(338,465,402,509),'zone'),('DINING',(545,306,607,352),'zone'),('FAMILY',(781,460,848,501),'zone'),
         ('CHILDS RETREAT',(928,315,1074,358),'room'),('BED 2',(707,265,779,307),'room'),('PWD',(871,200,915,228),'room'),
         ('BATH',(967,200,1018,228),'room'),('BED 3',(1167,263,1231,304),'room'),('BED 4',(1187,341,1243,382),'room'),
         ('ENTRY',(1014,499,1081,542),'circulation'),('DOUBLE GARAGE',(971,693,1116,737),'room'),
         ('PORCH',(1190,507,1255,547),'outdoor'),('AL FRESCO',(376,250,474,294),'outdoor')],
        caveats=['Reserved holdout, not used to select recognition fixes. Publisher SCANDI low-resolution image version is frozen; facade and summary dimensions may differ from CLASSIC. Four bedrooms; open living/kitchen/dining/family are one interior region.'])
    add('redrow-cambridge','ground','Ground floor cutaway',0,0,(1800,1013),(40,145,635,805),
        [((355,665),(590,665),3.57,'Lounge 4.95 x 3.57 m, white horizontal arrows'),
         ((474,447),(474,768),4.95,'Lounge 4.95 x 3.57 m, white vertical arrows')],
        [('Kitchen/Dining/Family',(326,330,352,357),'room'),('Lounge',(467,620,494,648),'room'),
         ('Utility',(146,466,173,492),'room'),('Cloaks',(133,594,160,621),'room')],
        caveats=['Reserved holdout. Furnished cutaway with numeric markers, names/dimensions in external printed legend, perspective approximations; explicit review expected where semantic evidence is absent from crop.'])
    add('norwich-d','ground','Ground floor',0,0,(1800,1272),(24,700,480,1090),
        [((67,796),(465,796),9.3,'9300 mm horizontal overall footprint width above floor plan'),
         ((67,796),(67,1054),6.01,'6010 mm vertical overall main footprint depth at left')],
        [('Kitchen/Dining',(109,877,174,931),'room'),('WC',(268,822,303,857),'room'),
         ('Storage',(251,941,311,979),'storage'),('Living',(383,924,436,960),'room')],
        caveats=['Reserved holdout. Coloured architect three-storey house type; single sheet, counted once. Hall/stairs are unlabelled circulation. Red dashed fenestration note boxes are not walls.'])

    # Counts are physical regions after virtually closing actual door openings;
    # open archways remain connected. Furniture/counters are not walls. Some
    # publisher plans do not unambiguously distinguish joinery from partitions.
    exact_counts={('norwich-h','ground'):5,('norwich-h','first'):6,('norwich-h','second'):4,
      ('benton-sample','ground'):9,('dwh-wilford','ground'):5,('dwh-wilford','first'):5,
      ('dwh-hollinwood','ground'):7,('dwh-holden','ground'):7,('dwh-avondale','ground'):7,
      ('stroud-studio-two-50','ground'):2,('norwich-d','ground'):5}
    ambiguous_ranges={('stroud-bronte-240','ground'):[16,21],('clark-sample','ground'):[12,14],
      ('stroud-lennox-325','ground'):[6,8],('stroud-lennox-325','first'):[12,15],
      ('stroud-alfred-190','ground'):[11,17],('stroud-azalea-252','ground'):[4,7],
      ('stroud-banksia-257','ground'):[12,18],('sonoma-sample','ground'):[6,8],
      ('morrison-johnson-chien','ground'):[7,12],('transforming-architecture-cd','ground'):[10,16],
      ('persimmon-souter','ground'):[4,5],('stroud-sunbird-280','ground'):[14,20]}
    shared_groups={
      'stroud-bronte-240':[['KITCHEN','DINING','FAMILY','STUDY NOOK']],
      'stroud-lennox-325':[['KITCHEN','DINING','LIVING','ENTRY','STUDY'],["CHILD'S RETREAT"],["PARENTS' RETREAT",'BED 1']],
      'stroud-alfred-190':[['LIVING','DINING','KITCHEN','ENTRY']],
      'stroud-azalea-252':[['FAMILY ROOM','DINING','KITCHEN','STUDY','ENTRY']],
      'stroud-banksia-257':[['KITCHEN','DINING','FAMILY']],
      'stroud-studio-two-50':[['MASTER BEDROOM','KITCHEN','LIVING']],
      'benton-sample':[['KITCHEN','DINING','LIVING ROOM']],
      'clark-sample':[['FAMILY ROOM','DINING AREA','KITCHEN']],
      'dwh-wilford':[['LOUNGE','DINING']],
      'dwh-hollinwood':[['KITCHEN','DINING','FAMILY']],
      'dwh-holden':[['KITCHEN','DINING','FAMILY']],
      'dwh-avondale':[['BREAKFAST','KITCHEN','DINING']],
      'stroud-sunbird-280':[['KITCHEN','LIVING','DINING','FAMILY']],
    }
    for case in cases.values():
      for floor in case['floors']:
        key=(case['id'],floor['id'])
        floor['expectedEnclosedRooms']=exact_counts.get(key)
        if key in ambiguous_ranges:
          floor['expectedEnclosedRoomsRange']=ambiguous_ranges[key]
          floor['topologyReviewReason']='Joinery/partition and doorless transition ambiguity: independent count range; do not score an exact topology count or silently treat every named zone as a room.'
        elif key not in exact_counts:
          floor['topologyReviewReason']='Stylized 3D cutaway: exact wall-centerline region count is not independently reliable from this projection.'
        floor['topologyGroups']=[g for group in shared_groups.get(case['id'],[]) if (g:=[n for n in group if any(r['name']==n for r in floor['rooms'])])]
        for room in floor['rooms']:
          if room['spatialKind']=='zone':room['spatialKind']='open-zone'
        floor['expectedNamedSpaceCount']=len(floor['rooms'])
        floor['countConvention']='Enclosed rooms include circulation and actual enclosed closets; actual door openings virtually closed. Connected open zones count once. Outdoor areas and stair voids excluded. Named label zones are a separate metric.'

    benton_floor=cases['benton-sample']['floors'][0]
    benton_floor['correctAnisotropyFromSpans']=True
    benton_floor['anisotropyEvidence']='Original scan has 337 pixels / 7.0104 m horizontally and 419 pixels / 7.3152 m vertically in the upright reference; different pixels-per-metre verified independently before app replay.'
    benton_floor['caveats'].append('Replay explicitly exercises the user-facing Correct drawing proportions action using the frozen independent perpendicular spans. Preserve/report the initial check-span error before the action.')

    manifest['root']=str(ROOT)
    manifest['cases']=[c for c in manifest['cases'] if c['floors']]
    manifest['groundTruthMethod']='Independent visual interpretation of the publisher drawing, authored before production replay; dimensions transcribed from visible dimension strings or identified legend arrows.'
    return manifest

if __name__=='__main__':
    manifest=json.loads((ROOT/'acquisition-manifest.json').read_text(encoding='utf-8'))
    annotated=annotate(copy.deepcopy(manifest))
    holdout=copy.deepcopy(annotated);holdout['cases']=[c for c in holdout['cases'] if c['split']=='holdout']
    holdout['evaluationPolicy']='Freeze before production replay. Run only after development fixes; do not feed expected labels or spans into production recognition.'
    (ROOT/'holdout-manifest.json').write_text(json.dumps(holdout,indent=2),encoding='utf-8')
    annotated['cases']=[c for c in annotated['cases'] if c['split']=='development']
    pending=ROOT/'replay-manifest.json.tmp';pending.write_text(json.dumps(annotated,indent=2),encoding='utf-8');pending.replace(ROOT/'replay-manifest.json')
    print(ROOT/'replay-manifest.json',len(annotated['cases']),'cases',sum(len(c['floors']) for c in annotated['cases']),'floors')
