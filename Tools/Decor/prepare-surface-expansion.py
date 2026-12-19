"""Deterministic original surface maps, URP materials and provenance; no network/Unity.

Colour is sRGB. Normal vectors and metallic/smoothness (R=0,A=1-roughness)
are linear data. Pattern relief is authored in height first; every new material
has a different structural recipe, never a recolour of another material.
"""
import hashlib
import json
from pathlib import Path
import re
import uuid

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
MAPS = ROOT / 'Assets/OIS/SurfaceMaps'
MATS = ROOT / 'Assets/Resources/OisSurfaces'
DOCS = ROOT / 'docs/editor-redesign/decor'
N = 512
Y, X = np.mgrid[0:N, 0:N] / N
TAU = 2 * np.pi
FLOORS = ['oak-parquet', 'ash', 'cork', 'travertine', 'limestone', 'sandstone', 'granite', 'basalt',
          'terracotta', 'saltillo', 'cement-tile', 'hex-tile', 'penny-tile', 'basketweave-tile',
          'mosaic', 'rubber', 'linoleum', 'sisal', 'jute', 'tatami']
WALLS = ['board-and-batten', 'shiplap', 'beadboard', 'wainscot-panels', 'fluted-wood', 'concrete',
         'stucco', 'sandstone', 'limestone', 'travertine', 'slate', 'stacked-stone', 'terrazzo',
         'zellige', 'mosaic', 'grasscloth', 'acoustic-felt']


def digest(data): return hashlib.sha256(data).hexdigest()
def guid(path): return uuid.uuid5(uuid.NAMESPACE_URL, 'ois-original-surface-v2/' + path).hex


def noise(seed, octaves=5):
    rng = np.random.default_rng(seed)
    field = np.zeros((N, N))
    # Integer Fourier frequencies make every edge periodic, including derivatives.
    for octave in range(octaves):
        for _ in range(9):
            fx, fy = rng.integers(-2**(octave+2), 2**(octave+2), 2)
            field += np.sin(TAU*(fx*X+fy*Y) + rng.uniform(0,TAU)) / 2**(octave*.7)
    return field / max(np.std(field), 1e-6)


def recipe(slug):
    seed = int(digest(slug.encode())[:8],16)
    rng = np.random.default_rng(seed)
    n, fine = noise(seed), noise(seed+1,7)
    h = .025*n
    base = np.array([.68,.63,.53]); rough = np.full((N,N),.72)
    shade = .025*n
    if slug == 'ash':
        grain = np.sin(TAU*(X*34 + .12*np.sin(TAU*Y*2)+.025*n))
        pores = np.maximum(0,np.sin(TAU*(X*114+.07*np.sin(TAU*Y*3))))**16
        base=np.array([.73,.65,.48]);shade=.035*grain-.045*pores+.012*n;h=.018*grain-.03*pores;rough=.62+.05*grain
    elif slug == 'oak-parquet':
        ix,iy=np.floor(X*4),np.floor(Y*4);turn=(ix+iy)%2==0
        u=np.where(turn,X,Y);v=np.where(turn,Y,X)
        seam=np.minimum((u*16)%1,1-(u*16)%1)<.025
        seam |= np.minimum((v*4)%1,1-(v*4)%1)<.012
        grain=np.sin(TAU*(u*130+.15*np.sin(TAU*v*2)))
        base=np.array([.61,.43,.24]);shade=.035*grain-.19*seam+.025*np.sin(ix*7+iy*3);h=.01*grain-.2*seam;rough=.58+.07*grain
    elif slug == 'cork':
        cells=np.zeros((N,N))
        for _ in range(240):
            cx,cy=rng.random(2);r=rng.uniform(.009,.04)
            d=np.minimum(abs(X-cx),1-abs(X-cx))**2+np.minimum(abs(Y-cy),1-abs(Y-cy))**2
            cells += (d<r*r)*rng.uniform(-.12,.10)
        base=np.array([.58,.39,.22]);shade=cells+.022*fine;h=cells*.6+.015*fine;rough=.82+.06*n
    elif slug in ('travertine','wall-travertine'):
        band=np.sin(TAU*(Y*9+.1*n));pits=np.maximum(0,-fine-1.5)**2
        base=np.array([.74,.66,.49]);shade=.035*band-.10*pits;h=.025*band-.12*pits;rough=.64+.1*pits
    elif slug in ('limestone','wall-limestone'):
        fossils=np.maximum(0,np.sin(TAU*(X*21+Y*17)+n)-.97)*10
        base=np.array([.76,.73,.63]);shade=.022*n+.022*fossils;h=.03*n+.04*fossils;rough=.71+.035*fine
    elif slug in ('sandstone','wall-sandstone'):
        strata=np.sin(TAU*(Y*23+.16*np.sin(TAU*X*3)+.03*n))
        base=np.array([.68,.49,.31]);shade=.047*strata+.015*fine;h=.06*strata+.012*fine;rough=.84+.03*fine
    elif slug == 'granite':
        crystals=np.floor((fine+3)*4)/4
        sparkle=np.maximum(0,n-1.4)
        base=np.array([.52,.49,.45]);shade=.085*crystals+.08*sparkle;h=.012*crystals;rough=.30+.07*crystals
    elif slug == 'basalt':
        pores=np.maximum(0,-fine-1.2)
        base=np.array([.23,.25,.24]);shade=.018*n-.05*pores;h=-.07*pores+.014*n;rough=.81+.06*pores
    elif slug in ('terracotta','saltillo'):
        scale=4 if slug=='terracotta' else 3
        warp=.018*n if slug=='saltillo' else 0
        dx=np.minimum((X*scale+warp)%1,1-(X*scale+warp)%1)
        dy=np.minimum((Y*scale+warp)%1,1-(Y*scale+warp)%1)
        seam=np.minimum(dx,dy)<(.024 if slug=='saltillo' else .016)
        base=np.array([.68,.31,.17]) if slug=='terracotta' else np.array([.72,.44,.22])
        shade=.035*n-.18*seam+.025*np.sin(np.floor(X*scale)*13+np.floor(Y*scale)*7)
        h=.02*fine-.20*seam+(.04*n if slug=='saltillo' else 0);rough=.86+.045*n
    elif slug == 'cement-tile':
        u,v=(X*4)%1-.5,(Y*4)%1-.5
        flower=np.cos(np.arctan2(v,u)*4)*.12+.25
        motif=np.sqrt(u*u+v*v)<flower
        seam=(abs(u)>.485)|(abs(v)>.485)
        colour=np.where(motif[...,None],np.array([.24,.37,.40]),np.array([.77,.72,.59]))
        shade=.01*n-.13*seam;h=.014*fine-.13*seam;rough=.73+.02*n
        return colour+shade[...,None],h,rough
    elif slug in ('hex-tile','penny-tile'):
        distance=np.full((N,N),10.0)
        for row in range(-1,15):
            for col in range(-1,15):
                cx=(col+(row%2)*.5)/12;cy=row/14
                dx,dy=X-cx,Y-cy
                d=np.maximum(abs(dx),abs(dx)*.5+abs(dy)*.8660254) if slug=='hex-tile' else np.sqrt(dx*dx+dy*dy)
                distance=np.minimum(distance,d)
        seam=distance>(.0402 if slug=='hex-tile' else .035)
        base=np.array([.77,.80,.78]) if slug=='hex-tile' else np.array([.75,.66,.46])
        shade=.012*n-.28*seam;h=np.clip(1-distance/.039,0,1)*.04-.18*seam;rough=.29+.18*seam+.02*n
    elif slug == 'basketweave-tile':
        u,v=(X*8)%1,(Y*8)%1;turn=(np.floor(X*8)+np.floor(Y*8))%2==0
        cross=np.where(turn,u,v);along=np.where(turn,v,u)
        seam=(abs(cross-.5)<.022)|(cross<.018)|(cross>.982)|(along<.025)|(along>.975)
        dot=(abs(u-.5)<.10)&(abs(v-.5)<.10)
        base=np.array([.80,.78,.69]);shade=.012*n-.3*seam-.35*dot;h=-.13*seam-.02*dot;rough=.34+.22*seam
    elif slug in ('mosaic','wall-mosaic','wall-zellige'):
        scale=14 if 'mosaic' in slug else 6
        warp=.02*n if 'zellige' in slug else 0
        u,v=(X*scale+warp)%1,(Y*scale+warp)%1
        seam=(u<.035)|(u>.965)|(v<.035)|(v>.965)
        tone=np.sin(np.floor(X*scale)*41+np.floor(Y*scale)*97)
        base=np.array([.42,.57,.52]) if 'zellige' in slug else np.array([.66,.70,.67])
        shade=.06*tone-.21*seam+.015*n;h=.025*n-.18*seam;rough=.23+.09*tone+.26*seam
    elif slug == 'rubber':
        stud=np.maximum(0,1-np.sqrt(((X*18)%1-.5)**2+((Y*18)%1-.5)**2)/.31)
        base=np.array([.28,.31,.30]);shade=.02*stud+.012*fine;h=.09*stud+.012*fine;rough=.90+.025*n
    elif slug == 'linoleum':
        swirl=np.sin(TAU*(X*7+Y*6)+n*3)*np.sin(TAU*(X*9-Y*8)+n)
        base=np.array([.58,.63,.48]);shade=.055*swirl+.015*n;h=.006*fine;rough=.56+.06*swirl
    elif slug in ('sisal','jute','tatami','wall-grasscloth'):
        a,b=(56,18) if slug=='sisal' else (32,30) if slug=='jute' else (160,8) if slug=='tatami' else (11,90)
        weft=np.sin(TAU*X*a);warp=np.sin(TAU*Y*b)
        weave=weft*warp+.4*np.sin(TAU*(X*a*3+Y*b))
        base=np.array([.65,.54,.35]) if slug!='tatami' else np.array([.62,.64,.40])
        edge=(X<.018)|(X>.982) if slug=='tatami' else np.zeros_like(X,dtype=bool)
        shade=.045*weave+.016*n-.32*edge;h=.075*weave-.08*edge;rough=.95+.02*n
    elif slug in ('wall-board-and-batten','wall-shiplap','wall-beadboard','wall-wainscot-panels','wall-fluted-wood'):
        base=np.array([.74,.69,.58]);grain=.014*np.sin(TAU*(X*160+.09*n))
        if slug=='wall-board-and-batten':
            batten=((X*4)%1<.10);h=.32*batten+.008*fine;shade=.05*batten+grain
        elif slug=='wall-shiplap':
            seam=(Y*7)%1<.035;h=-.20*seam+.008*n;shade=-.18*seam+grain
        elif slug=='wall-beadboard':
            bead=np.minimum((X*16)%1,1-(X*16)%1);h=-.18*np.exp(-bead*55);shade=h*.6+grain
        elif slug=='wall-wainscot-panels':
            u,v=(X*2)%1,(Y*2)%1;edge=np.minimum.reduce([u,1-u,v,1-v]);h=np.clip((edge-.06)*5,0,.3)
            shade=.04*h+grain-.10*((edge>.06)&(edge<.08))
        else:
            flute=np.cos(TAU*X*18);h=.22*flute;shade=.05*flute+grain;base=np.array([.54,.36,.20])
        rough=.70+.02*n
    elif slug=='wall-concrete':
        pores=np.maximum(0,-fine-1.8);joint=((X*2)%1<.006)|((Y*2)%1<.006)
        holes=np.zeros_like(X,dtype=bool)
        for cx in (.08,.42,.58,.92):
            for cy in (.09,.41,.59,.91): holes|=((X-cx)**2+(Y-cy)**2)<.00005
        base=np.array([.58,.59,.56]);shade=.025*n-.08*pores-.20*holes-.06*joint;h=.02*n-.10*pores-.20*holes-.12*joint;rough=.82+.04*n
    elif slug=='wall-stucco':
        ridges=np.abs(fine);base=np.array([.80,.76,.65]);shade=.025*ridges;h=.12*ridges;rough=.93+.025*n
    elif slug in ('wall-slate','wall-stacked-stone'):
        row=np.floor(Y*10);u=(X*(4 if slug=='wall-slate' else 7)+(row%2)*.5)%1;v=(Y*10)%1
        seam=(u<.024)|(u>.976)|(v<.04)|(v>.96)
        strata=np.sin(TAU*(Y*53+.15*n))
        base=np.array([.36,.39,.39]) if slug=='wall-slate' else np.array([.58,.55,.46])
        shade=.035*strata+.025*np.sin(row*7+np.floor(X*7)*13)-.16*seam
        h=.07*strata-.25*seam+.06*np.sin(row*7+np.floor(X*7)*13);rough=.85+.04*n
    elif slug=='wall-terrazzo':
        colour=np.zeros((N,N,3))+np.array([.76,.72,.65]);h=np.zeros_like(X)+.006*fine
        for _ in range(700):
            cx,cy=rng.random(2);r=rng.uniform(.002,.014)
            d=(abs(X-cx)/r+abs(Y-cy)/(r*.7))
            colour[d<1]=rng.choice([[.25,.32,.31],[.54,.34,.24],[.89,.85,.73],[.54,.57,.49]])
        return colour+.008*fine[...,None],h,np.full_like(X,.38)+.03*n
    elif slug=='wall-acoustic-felt':
        u,v=(X*4)%1,(Y*4)%1;bevel=np.minimum.reduce([u,1-u,v,1-v]);seam=bevel<.012
        fibers=np.sin(TAU*(X*181+Y*113))*.5+fine*.3
        base=np.array([.47,.49,.45]);shade=.014*fibers-.14*seam;h=.03*fibers-.18*seam+np.clip(bevel,0,.06);rough=.98+.01*n
    else: raise ValueError(slug)
    return base+shade[...,None],h,np.broadcast_to(rough,(N,N))


def main():
    DOCS.mkdir(parents=True,exist_ok=True)
    template=(MATS/'white-oak.mat').read_text()
    original_guids={role:re.search(r'guid: (\w+)',(MAPS/f'white-oak-{role}.png.meta').read_text())[1] for role in ('colour','normal','smoothness')}
    records=[];sheet=Image.new('RGB',(7*220,6*260),'#f8f6f0');draw=ImageDraw.Draw(sheet)
    for i,slug in enumerate(FLOORS+['wall-'+name for name in WALLS]):
        colour,height,rough=recipe(slug)
        dx=(np.roll(height,-1,axis=1)-np.roll(height,1,axis=1))*2
        dy=(np.roll(height,-1,axis=0)-np.roll(height,1,axis=0))*2
        normal=np.stack((-dx,-dy,np.ones_like(dx)),axis=-1);normal/=np.linalg.norm(normal,axis=-1,keepdims=True)
        smooth=np.zeros((N,N,4),dtype='u1');smooth[:,:,3]=np.clip((1-rough)*255,3,250)
        images={'colour':Image.fromarray(np.uint8(np.clip(colour*255,0,255))),
                'normal':Image.fromarray(np.uint8(np.clip((normal*.5+.5)*255,0,255))), 'smoothness':Image.fromarray(smooth)}
        maps={}
        for role,img in images.items():
            path=MAPS/f'{slug}-{role}.png';img.save(path)
            meta=(MAPS/f'white-oak-{role}.png.meta').read_text()
            new_guid=guid(path.relative_to(ROOT).as_posix());meta=meta.replace(original_guids[role],new_guid)
            Path(str(path)+'.meta').write_text(meta,newline='\n')
            maps[role]=dict(file=path.name,sha256=digest(path.read_bytes()),guid=new_guid)
        material=template.replace('m_Name: white-oak','m_Name: '+slug)
        for role,old in original_guids.items(): material=material.replace(old,maps[role]['guid'])
        material=material.replace('_BumpScale: 0.35','_BumpScale: '+('0.85' if slug.startswith('wall-') else '0.35'))
        if slug.startswith('wall-'):material=material.replace('_Smoothness: 1','_Smoothness: 0.29')
        path=MATS/f'{slug}.mat';path.write_text(material,newline='\n')
        Path(str(path)+'.meta').write_text((MATS/'white-oak.mat.meta').read_text().replace(re.search(r'guid: (\w+)',(MATS/'white-oak.mat.meta').read_text())[1],guid(path.relative_to(ROOT).as_posix())),newline='\n')
        records.append(dict(id=slug,kind='wall' if slug.startswith('wall-') else 'floor',recipe=slug,pixels=[N,N],maps=maps,materialSha256=digest(path.read_bytes())))
        x,y=(i%7)*220,(i//7)*260;sheet.paste(images['colour'].resize((212,212)),(x+4,y+4));draw.text((x+6,y+222),slug,fill='#25332f',font=ImageFont.load_default(size=15))
    # Existing walls already ship roughness maps. Bind those maps too so the
    # prepare command and committed materials implement the same shader contract.
    for slug in ('plaster','limewash','brick','slats','wallpaper','tile'):
        path=MATS/f'{slug}.mat';material=path.read_text()
        map_guid=re.search(r'guid: (\w+)',(MAPS/f'{slug}-smoothness.png.meta').read_text())[1]
        material=re.sub(r'(- _MetallicGlossMap:\n        m_Texture:) [^\n]+',r'\1 {fileID: 2800000, guid: '+map_guid+', type: 3}',material)
        if '  - _METALLICSPECGLOSSMAP' not in material:material=material.replace('  m_ValidKeywords:\n','  m_ValidKeywords:\n  - _METALLICSPECGLOSSMAP\n')
        path.write_text(material,newline='\n')
    payload=dict(version='2.0.0',licence='LicenseRef-OIS-Original-Project',source='Tools/Decor/prepare-surface-expansion.py',sourceSha256=digest(Path(__file__).read_text().encode()),existingWallCount=7,existingFloorCount=10,addedWallCount=17,addedFloorCount=20,maps=records)
    (MAPS/'expansion-source.json').write_text(json.dumps(payload,indent=2)+'\n',newline='\n')
    sheet.save(DOCS/'surface-expansion.png')
    print(f'Prepared {len(records)} distinct surface recipes, {len(records)*3} maps and URP materials')


if __name__=='__main__': main()
