"""Reproducible content recipe; geometry always comes from production recognition."""
import copy
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
manifest = json.loads((ROOT / 'inputs/internet-floor-plans/wilford-proportions-images-manifest.json').read_text())
case = manifest['cases'][0]
case['id'] = 'wilford-light-oak-showcase'
case['files'] = [f for f in case['files'] if f['relativePath'].endswith('.png')]
for i, floor in enumerate(case['floors']):
    floor['fileIndex'] = i
recipe = dict(title='Wilford Light - Oak and Linen', style='Warm contemporary: pale oak, smooth cream plaster-toned paint, ivory linen, warm stone and quiet blue accents.',
              roomEdits=[], openings=[], finishes=[], furniture=[], captures=[])
case['showcase'] = recipe
recipe['roomEdits'] = [dict(level='Ground floor', room='Kitchen', name='Kitchen', width=1.780, depth=3.083, height=2.6,
    connected=False, basis='Printed Kitchen table: 1780 x 3083 mm. Ceiling 2.60 m is an editable design assumption; not stated by the drawing. Preserve shared joins using the normal individual-room edit.')]
recipe['openings'] = [dict(level='Ground floor', room='Dining/Lounge', edge=6, id='wilford-rear-french-doors',
    kind='DoubleSwing', offset=1.285, width=1.29, height=2.1, intoRoom=False,
    basis='Source shows rear outward-opening French leaves between the two side lights. Approximate inferred sidelights retained; clear door span conservatively fitted between their frames. Height 2.10 m is an authoring assumption.'),
    dict(level='Ground floor', room='Hall', edge=0, id='wilford-hall-lounge-passage', kind='Doorway',
         offset=.20, width=.72, height=2.1,
         basis='Source hall door leads directly to Lounge/Dining at the top-right of Hall. Production opening authoring corrects missing access. Open doorway presentation; no stair geometry inferred.')]

rooms = {'Ground floor': ['WC', 'Hall', 'Kitchen', 'Dining/Lounge', 'ST'],
         'First floor': ['Bedroom 1', 'Landing', 'Bathroom', 'Bedroom 2', 'ST']}
for level, names in rooms.items():
    for room in names:
        wet = room in ['WC', 'Bathroom']
        recipe['finishes'].append(dict(level=level, room=room, floor='Marble' if wet else 'WhiteOak',
            wallMaterial='Tile' if wet else 'SmoothPaint', wallColour='F2EEE5', repeat=2, angle=0,
            trim='None' if room in ['Hall', 'Dining/Lounge', 'Landing', 'Bedroom 2'] else 'Flat'))

def place(level, room, ident, asset, x=0, z=0, yaw=0, colours=None, mount=None):
    entry = dict(level=level, room=room, id=ident, asset='ois.design.'+asset, position=[x,z], world=True, yaw=yaw)
    if colours: entry['colours'] = colours
    if mount: entry['mount'] = mount
    recipe['furniture'].append(entry)

G='Ground floor'; F='First floor'; L='Dining/Lounge'; K='Kitchen'
oak='C7AF86'; cream='E8E1D2'; linen='E8E2D8'; blue='9EAFB3'; metal='817568'
place(G,L,'living-sofa','rail-frame-sofa',.78,-1.56,270,dict(wood=oak,fabric=cream,linen='F0EBE0'))
place(G,L,'living-stone-table','stone-bridge-coffee',1.9,-1.56,90,dict(stone='D7D1C3'))
place(G,L,'living-media','tv-media-pedestal',4.01,-1.60,90,dict(wood=oak,metal=metal))
place(G,L,'living-paper-light','paper-rib-floor',1.48,-.65,0,dict(wood=oak,linen='F1E8D5',metal=metal))
place(G,L,'dining-table','round-cone-dining',3.25,-3.21,0,dict(wood=oak))
place(G,L,'dining-chair-north','shell-dining',3.25,-2.30,0,dict(wood=oak,fabric=cream))
place(G,L,'dining-chair-south','shell-dining',3.25,-4.10,180,dict(wood=oak,fabric=cream))
place(G,L,'dining-chair-west','shell-dining',2.28,-3.21,270,dict(wood=oak,fabric=blue))

place(G,K,'kitchen-fridge','french-door-fridge',3.94,-5.06,90,dict(metal='C9CBC6'))
place(G,K,'kitchen-range','six-burner-range',3.94,-6.0,90,dict(metal='BDBCB5'))
place(G,K,'kitchen-drawers','deep-drawer-base',3.94,-6.89,90,dict(wood='DED6C3',metal=metal,dark='D4C9B8'))
place(G,K,'kitchen-sink','farmhouse-sink-base',3.05,-7.24,180,dict(wood=oak,stone='DED8CA',ceramic='F2EEE4',metal=metal))
place(G,K,'kitchen-hood','chimney-rangehood',colours=dict(metal='C6C4BB',dark='B5ADA0'),mount=dict(edge=3,offset=1.594,elevation=1.50))
place(G,K,'kitchen-wall-cupboard','glass-wall-cupboard',colours=dict(wood='DED6C3',metal=metal),mount=dict(edge=3,offset=.64,elevation=1.45))

place(G,'WC','wc-toilet','close-coupled-toilet',.75,-7.265,180,dict(ceramic='F3F0E8',metal=metal))
place(G,'WC','wc-basin','ceramic-pedestal-basin',.75,-6.29,0,dict(ceramic='F3F0E8',metal=metal))
place(G,'ST','ground-store-basket','woven-linen-basket',.65,-3.35,0,dict(cane='CAB99A'))

for room, z in [('Bedroom 1',-1.57),('Bedroom 2',-6.11)]:
    prefix='bed1' if room=='Bedroom 1' else 'bed2'
    place(F,room,prefix+'-bed','cane-head-bed.size.full' if room=='Bedroom 1' else 'floating-platform-bed.size.full',
          3.2,z,90,dict(wood=oak,linen='EFE9DD',fabric=blue) | (dict(cane='CFBB91') if room=='Bedroom 1' else {}))
    for suffix, zz in [('north',z+.99),('south',z-.99)]:
        place(F,room,prefix+'-bedside-'+suffix,'cane-bedside',3.99,zz,90,dict(wood=oak,cane='CFBB91',metal=metal))
    place(F,room,prefix+'-wardrobe','shaker-wardrobe',.69, -1.57 if room=='Bedroom 1' else -6.62,270,dict(wood='E3DDCE',metal=metal))

place(F,'Bedroom 1','bed1-desk','waterfall-workdesk',1.43,-.67,0,dict(wood=oak))
place(F,'Bedroom 1','bed1-desk-chair','shell-dining',1.45,-1.37,180,dict(wood=oak,fabric=blue))
place(F,'Bedroom 1','bed1-floor-lamp','paper-rib-floor',.66,-2.52,0,dict(wood=oak,linen='F1E8D5',metal=metal))
place(F,'Bedroom 2','bed2-dressing-console','triangle-cantilever-console',1.64,-7.13,180,dict(wood=oak,metal=metal))
place(F,'Bedroom 2','bed2-dressing-chair','shell-dining',1.64,-6.47,0,dict(wood=oak,fabric=cream))
place(F,'ST','upstairs-linen-basket','woven-linen-basket',.75,-5.36,0,dict(cane='CAB99A'))
place(F,'Bathroom','bath-tub','oval-floor-tub',3.385,-3.352,0,dict(ceramic='F3F0E8',metal=metal))
place(F,'Bathroom','bath-toilet','close-coupled-toilet',3.905,-4.07,90,dict(ceramic='F3F0E8',metal=metal))
place(F,'Bathroom','bath-basin','ceramic-pedestal-basin',2.86,-4.45,180,dict(ceramic='F3F0E8',metal=metal))

def capture(name, level, room, view, eye=None, look=None, fov=58, **kw):
    item=dict(name=name,level=level,room=room,view=view,**kw)
    if eye: item.update(eye=eye,look=look,fov=fov)
    recipe['captures'].append(item)

capture('01-ground-2d',G,L,'Plan',wholeFloor=True,width=1200,height=1600)
capture('02-first-2d',F,'Bedroom 1','Plan',wholeFloor=True,width=1200,height=1600)
capture('03-ground-furnished',G,L,'Orbit',[9.3,10,-12.5],[2.25,.4,-3.9],48)
capture('04-first-furnished',F,'Bedroom 1','Orbit',[9.3,12,-12.5],[2.25,3.0,-3.8],48)
capture('05-whole-house-cutaway',G,L,'House',[10.3,8.7,-14],[2.25,2.5,-3.8],48)
capture('06-living-interior',G,L,'Walk',[3.70,1.48,-.70],[.90,.77,-1.55],65)
capture('07-dining-interior',G,L,'Walk',[1.55,1.62,-2.66],[3.25,.85,-3.30],66)
capture('08-kitchen-interior',G,K,'Walk',[2.80,1.62,-5.55],[3.70,.95,-6.85],76)
capture('09-bedroom-one-interior',F,'Bedroom 1','Walk',[1.35,4.27,-2.46],[3.30,3.42,-1.55],67)
capture('10-bedroom-two-interior',F,'Bedroom 2','Walk',[1.82,4.27,-5.20],[3.35,3.42,-6.25],67)
capture('11-bathroom-interior',F,'Bathroom','Walk',[2.80,4.17,-4.0],[3.62,3.35,-3.38],75)
capture('12-ground-editor-ui',G,L,'Orbit',ui=True)
capture('13-first-editor-ui',F,'Bedroom 1','Orbit',ui=True)
capture('14-ground-walk-ui',G,L,'Walk',ui=True)
capture('15-first-walk-ui',F,'Bedroom 1','Walk',ui=True)
capture('16-kitchen-dimensions-ui',G,K,'Orbit',ui=True,uiPage='Dimensions')
capture('17-all-rooms-ui',G,L,'Orbit',ui=True,uiPage='Levels')

output=ROOT/'Logs/wilford-showcase-manifest.json'
output.write_text(json.dumps(manifest,indent=2),encoding='utf-8')
print(output)
print(f"{len(recipe['furniture'])} requested placements, 10 rooms, 2 real source images")
