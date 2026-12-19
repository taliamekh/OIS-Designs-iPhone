"""Original v2.1 shelf orientation repair; retain all earlier payload revisions.

Version1 bytes stay immutable for exact saved revisions. Previews rasterize the
exported GLB attributes/maps. No network, Unity, Blender or paid assets.
"""
import copy
import hashlib
import importlib.util
import io
import json
import math
from pathlib import Path
import struct
import uuid

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'Assets/StreamingAssets/OisDecor'
DOCS=ROOT/'docs/editor-redesign/decor'
VERSION='2.1.0'
spec=importlib.util.spec_from_file_location('original_decor',Path(__file__).with_name('prepare-decor-v1.py'))
original=importlib.util.module_from_spec(spec);spec.loader.exec_module(original)
MATERIALS=original.MATERIALS
MATERIALS.update({'leaf':(.24,.38,.16),'tea-rim':(.69,.53,.28)})


class Model(original.Model):
    def lathe(self,name,profile,material,center=(0,0,0),segments=96):
        profile=[(a[0]*(1-t)+b[0]*t,a[1]*(1-t)+b[1]*t) for a,b in zip(profile,profile[1:]) for t in np.linspace(0,1,3,endpoint=False)]+[profile[-1]]
        super().lathe(name,profile,material,center,segments)

    def ellipsoid(self,name,center,radii,material,rings=18,segments=36):
        super().ellipsoid(name,center,radii,material,max(rings,14),max(segments,32))

    def torus(self,name,center,radius,tube,material,plane='xz',segments=64):
        vertices=[];faces=[];sides=16
        for i in range(segments):
            a=i*math.tau/segments
            for j in range(sides):
                b=j*math.tau/sides;r=radius+tube*math.cos(b);p=(r*math.cos(a),tube*math.sin(b),r*math.sin(a))
                if plane=='xy':p=(p[0],p[2],p[1])
                vertices.append(np.asarray(p)+center)
        for i in range(segments):
            for j in range(sides):
                a=i*sides+j;b=((i+1)%segments)*sides+j;c=((i+1)%segments)*sides+(j+1)%sides;d=i*sides+(j+1)%sides
                faces.extend([(a,c,b),(a,d,c)])
        self.mesh(name,vertices,faces,material)

    def petal(self,name,center,angle,length,width,material,tilt=0):
        vertices=[];faces=[]
        for i in range(13):
            t=i/12;span=math.sin(math.pi*t)**.7*width
            for s in (-1,0,1):
                x=length*t;y=.013*math.sin(math.pi*t)+.012*t*t+tilt*t+span*.16*s*s;z=span*s
                vertices.append(np.asarray(center)+(x*math.cos(angle)-z*math.sin(angle),y,x*math.sin(angle)+z*math.cos(angle)))
        for i in range(12):
            for j in range(2):
                a=i*3+j;faces.extend([(a,a+3,a+4),(a,a+4,a+1)])
        self.mesh(name,vertices,faces,material)

    def shelf(self):
        vertices=[];faces=[];steps=12
        # Four rounded rectangular rings form 2mm bevels and 4mm plan corners.
        for y,inset in ((0,.004),(0,.002),(.002,0),(.048,0),(.05,.002),(.05,.004)):
            for cx,cz,start in ((.446,-.121,-math.pi/2),(.446,.121,0),(-.446,.121,math.pi/2),(-.446,-.121,math.pi)):
                for j in range(steps):
                    a=start+j*math.pi/2/(steps-1);r=.004-inset;vertices.append((cx+r*math.cos(a),y,cz+r*math.sin(a)))
        ring=steps*4
        for k in range(5):
            for j in range(ring):
                # The X/Z contour runs counterclockwise; outward ring faces
                # reverse the contour/up cross product. Caps keep their winding.
                a=k*ring+j;b=k*ring+(j+1)%ring;faces.extend([(a,b+ring,b),(a,a+ring,b+ring)])
        for k,up in ((0,False),(5,True)):
            middle=len(vertices);vertices.append((0,.05 if up else 0,0))
            for j in range(ring):
                a=k*ring+j;b=k*ring+(j+1)%ring;faces.append((middle,b,a) if up else (middle,a,b))
        self.mesh('Chamfered solid oak shelf',vertices,faces,'oak')


def assets():
    original.Model=Model
    models=original.assets();vase,flowers,tea,bowl,clock,shelf=models
    vase.parts=[]
    vase.lathe('Wheel-thrown hollow stoneware',[(0,0),(0,.045),(.004,.052),(.014,.056),(.035,.066),(.065,.076),(.10,.080),(.135,.078),(.17,.073),(.20,.060),(.223,.044),(.24,.034),(.266,.031),(.276,.033),(.280,.031),(.280,.026),(.275,.025),(.267,.026),(.243,.028),(.221,.037),(.198,.052),(.168,.065),(.132,.069),(.097,.071),(.061,.065),(.032,.052),(.018,.037),(.018,0)],'stoneware')
    flowers.parts=[p for p in flowers.parts if p[0]!='Bud vase']
    flowers.lathe('Rounded porcelain bud vase',[(0,0),(0,.043),(.004,.050),(.012,.054),(.025,.057),(.060,.060),(.100,.059),(.130,.052),(.150,.041),(.162,.032),(.175,.030),(.180,.032),(.182,.030),(.182,.024),(.176,.023),(.164,.026),(.150,.034),(.130,.045),(.100,.051),(.060,.052),(.025,.048),(.016,.035),(.016,0)],'porcelain',segments=128)
    flowers.parts=[p for p in flowers.parts if not p[0].startswith(('Petal','Leaf'))]
    blooms=[(-.08,.39,.025),(.065,.43,.015),(0,.48,-.035),(.105,.35,-.025),(-.04,.34,-.065)]
    for i,(x,y,z) in enumerate(blooms):
        for j in range(9):flowers.petal('Cupped meadow petal',(x,y,z),j*math.tau/9+i*.3,.043,.012,'petals' if i%2 else 'cream-petals',tilt=-.006)
        for j in range(2):flowers.petal('Lanceolate leaf',(x*.65,y*(.64+j*.1),z*.65),i*1.6+j*math.pi,.055,.012,'leaf',tilt=.018)
    for i,c in enumerate(((-.095,0,-.045),(.095,0,.045))):
        tea.torus('Fine gilt cup lip',(c[0],.102,c[2]),.045,.0012,'tea-rim');tea.torus('Saucer foot',(c[0],.004,c[2]),.041,.002,'porcelain')
    for i,(x,z) in enumerate(((-.05,-.035),(.043,-.04),(0,.043),(.018,.001))):
        y=(.064 if i<3 else .113)+.036;bowl.ellipsoid('Citrus calyx',(x,y,z),(.005,.002,.005),'stem')
        if i in (1,3):bowl.petal('Citrus leaf',(x,y,z),i*2.2,.030,.009,'leaf',tilt=.008)
    clock.parts=[p for p in clock.parts if p[0]!='Oak frame']
    clock.lathe('Bevelled oak clock case',[(-.022,.132),(-.022,.145),(-.018,.15),(.016,.15),(.022,.144),(.022,.134),(.018,.132),(-.022,.132)],'oak',segments=128)
    n,v,f,m=clock.parts.pop();clock.mesh(n,np.stack((v[:,0],v[:,2]+.15,v[:,1]),axis=1),f,m)
    shelf.parts=[];shelf.shelf();return models


def textures(name):
    size=256;y,x=np.mgrid[0:size,0:size]/size;rng=np.random.default_rng(int(hashlib.sha256(name.encode()).hexdigest()[:8],16))
    grain=rng.normal(0,1,(size,size));height=grain*.004;colour=np.zeros((size,size,3))+MATERIALS[name];rough=np.full((size,size),.65)
    if name=='oak':
        # Longitudinal fibres with irregular growth spacing and a flowing knot.
        warp=.18*np.sin(math.tau*y)+.07*np.sin(math.tau*(y*3+x))
        knot=np.exp(-((y-.53)/.12)**2)*.75*np.tanh((x-.47)/.09)
        phase=math.tau*(x*22+warp+knot+.11*np.sin(math.tau*x*3))
        g=np.sin(phase)+.24*np.sin(phase*2.07+.4*np.sin(math.tau*y*7))
        pores=np.maximum(0,np.sin(math.tau*(x*117+.13*np.sin(math.tau*y*3))))**18
        colour+=g[...,None]*np.array([.032,.022,.012])-pores[...,None]*.019+grain[...,None]*.004
        height=g*.017-pores*.014;rough=.52+g*.025+pores*.06
    elif name in ('stoneware','porcelain'):
        rings=np.sin(math.tau*y*84);height+=rings*(.012 if name=='stoneware' else .002);colour+=grain[...,None]*(.007 if name=='stoneware' else .002)
        rough=np.clip(.43+grain*.035 if name=='stoneware' else .19+grain*.008,0,1)
    elif name in ('orange','lemon'):
        pores=(np.sin(math.tau*x*77)*np.cos(math.tau*y*71))**4;height-=pores*.06;colour-=pores[...,None]*.05;rough=.46+pores*.15
    elif name in ('petals','cream-petals','leaf','stem'):
        veins=np.sin(math.tau*x*24+.5*np.sin(math.tau*y*2));height+=veins*.016;colour+=veins[...,None]*.015;rough[:]=.77
    elif name=='tea':rough[:]=.10;height[:]=0
    elif name=='clock-face':
        img=Image.fromarray(np.uint8(np.clip(colour*255,0,255)));draw=ImageDraw.Draw(img);font=ImageFont.truetype('C:/Windows/Fonts/arial.ttf',size=19)
        for i in range(1,13):
            a=i*math.tau/12;cx=128+98*math.sin(a);cy=128-98*math.cos(a);draw.text((cx,cy),str(i),fill='#34403a',anchor='mm',font=font)
        colour=np.asarray(img)/255;rough[:]=.78;height[:]=0
    elif name in ('brass','tea-rim'):rough[:]=.24;height[:]=0
    dx=(np.roll(height,-1,axis=1)-np.roll(height,1,axis=1))*2;dy=(np.roll(height,-1,axis=0)-np.roll(height,1,axis=0))*2
    normal=np.stack((-dx,-dy,np.ones_like(dx)),axis=-1);normal/=np.linalg.norm(normal,axis=-1,keepdims=True)
    mr=np.zeros((size,size,3),dtype='u1');mr[:,:,1]=np.uint8(np.clip(rough*255,1,254));mr[:,:,2]=200 if name in ('brass','tea-rim') else 0
    return {'colour':np.uint8(np.clip(colour*255,0,255)),'normal':np.uint8((normal*.5+.5)*255),'metallicRoughness':mr}


def attributes(vertices,faces,name,material):
    fn=np.cross(vertices[faces[:,1]]-vertices[faces[:,0]],vertices[faces[:,2]]-vertices[faces[:,0]]);fn/=np.maximum(np.linalg.norm(fn,axis=1,keepdims=True),1e-12)
    smooth=np.zeros_like(vertices)
    for corner in range(3):
        a=vertices[faces[:,(corner+1)%3]]-vertices[faces[:,corner]];b=vertices[faces[:,(corner+2)%3]]-vertices[faces[:,corner]]
        angle=np.arccos(np.clip(np.sum(a*b,axis=1)/np.maximum(np.linalg.norm(a,axis=1)*np.linalg.norm(b,axis=1),1e-20),-1,1));np.add.at(smooth,faces[:,corner],fn*angle[:,None])
    _,inverse=np.unique(np.round(vertices,8),axis=0,return_inverse=True);merged=np.zeros((inverse.max()+1,3));np.add.at(merged,inverse,smooth);smooth=merged[inverse];smooth/=np.maximum(np.linalg.norm(smooth,axis=1,keepdims=True),1e-12)
    p=vertices[faces].reshape(-1,3);n=smooth[faces].reshape(-1,3)
    if name.startswith(('Hour','Minute')):n=np.repeat(fn,3,axis=0)
    # glTF image V starts at the top. The clock's viewing front faces -Z.
    if 'Clock face' in name:uv=np.stack((.5-p[:,0]/.272,.5-(p[:,1]-.15)/.272),axis=1)
    elif material=='oak' and 'shelf' in name:uv=np.stack((p[:,2]*4,p[:,0]*3),axis=1)
    else:
        center=(vertices.min(axis=0)+vertices.max(axis=0))/2;rel=p-center;u=np.arctan2(rel[:,2],rel[:,0])/math.tau+.5
        uv=np.stack((u,(p[:,1]-vertices[:,1].min())/max(np.ptp(vertices[:,1]),.001)),axis=1)
        tri=uv.reshape(-1,3,2);cross=np.ptp(tri[:,:,0],axis=1)>.5;tri[cross,:,0]+=tri[cross,:,0]<.5
    # Derive a tangent frame from the actual UV gradients, including handedness.
    tp=p.reshape(-1,3,3);tu=uv.reshape(-1,3,2);a=tp[:,1]-tp[:,0];b=tp[:,2]-tp[:,0];c=tu[:,1]-tu[:,0];d=tu[:,2]-tu[:,0]
    det=c[:,0]*d[:,1]-c[:,1]*d[:,0];safe=np.where(abs(det)>1e-12,det,1)
    raw=np.repeat((a*d[:,1:2]-b*c[:,1:2])/safe[:,None],3,axis=0)
    bitangent=np.repeat((b*c[:,0:1]-a*d[:,0:1])/safe[:,None],3,axis=0)
    tangent=raw-n*np.sum(raw*n,axis=1,keepdims=True);bad=np.linalg.norm(tangent,axis=1)<1e-8
    fallback=np.cross(np.tile((0,1,0),(len(n),1)),n);poles=np.linalg.norm(fallback,axis=1)<.01;fallback[poles]=np.cross((1,0,0),n[poles]);tangent[bad]=fallback[bad]
    tangent/=np.maximum(np.linalg.norm(tangent,axis=1,keepdims=True),1e-12);hand=np.where(np.sum(np.cross(n,tangent)*bitangent,axis=1)<0,-1,1)
    return p.astype('<f4'),n.astype('<f4'),uv.astype('<f4'),np.column_stack((tangent,hand)).astype('<f4')


def glb(model):
    binary=bytearray();views=[];accessors=[];meshes=[];nodes=[];images=[];texture_defs=[];names=list(dict.fromkeys(p[3] for p in model.parts));materials=[]
    def blob(data):
        binary.extend(b'\0'*(-len(binary)%4));offset=len(binary);binary.extend(data);views.append(dict(buffer=0,byteOffset=offset,byteLength=len(data)));return len(views)-1
    def array(v,kind,extrema=False):
        entry=dict(bufferView=blob(v.tobytes()),componentType=5126,count=len(v),type=kind)
        if extrema:entry.update(min=v.min(axis=0).tolist(),max=v.max(axis=0).tolist())
        accessors.append(entry);return len(accessors)-1
    for name in names:
        maps={}
        for role,tex in textures(name).items():
            stream=io.BytesIO();Image.fromarray(tex).save(stream,format='PNG');images.append(dict(name=name+' '+role,bufferView=blob(stream.getvalue()),mimeType='image/png'));texture_defs.append(dict(source=len(images)-1,sampler=0));maps[role]=dict(index=len(texture_defs)-1)
        materials.append(dict(name=name,doubleSided=True,pbrMetallicRoughness=dict(baseColorFactor=[1,1,1,1],baseColorTexture=maps['colour'],metallicFactor=1,roughnessFactor=1,metallicRoughnessTexture=maps['metallicRoughness']),normalTexture={**maps['normal'],'scale':.6}))
    for name,vertices,faces,material in model.parts:
        p,n,uv,t=attributes(vertices,faces,name,material);attrs=dict(POSITION=array(p,'VEC3',True),NORMAL=array(n,'VEC3'),TEXCOORD_0=array(uv,'VEC2'),TANGENT=array(t,'VEC4'))
        meshes.append(dict(name=name,primitives=[dict(attributes=attrs,material=names.index(material))]));nodes.append(dict(name=name,mesh=len(meshes)-1))
    document=dict(asset=dict(version='2.0',generator='OIS original decor '+VERSION),scene=0,scenes=[dict(nodes=list(range(len(nodes))))],nodes=nodes,meshes=meshes,materials=materials,images=images,textures=texture_defs,samplers=[dict(magFilter=9729,minFilter=9987,wrapS=10497,wrapT=10497)],buffers=[dict(byteLength=len(binary))],bufferViews=views,accessors=accessors)
    payload=json.dumps(document,separators=(',',':')).encode();payload+=b' '*(-len(payload)%4);binary+=b'\0'*(-len(binary)%4)
    return struct.pack('<III',0x46546c67,2,28+len(payload)+len(binary))+struct.pack('<II',len(payload),0x4e4f534a)+payload+struct.pack('<II',len(binary),0x004e4942)+binary


def read_glb(data):
    length=struct.unpack_from('<I',data,12)[0];g=json.loads(data[20:20+length]);binary=data[28+length:]
    def accessor(i):
        a=g['accessors'][i];v=g['bufferViews'][a['bufferView']];width={'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
        return np.frombuffer(binary,dtype='<f4',count=a['count']*width,offset=v.get('byteOffset',0)).reshape(-1,width)
    maps=[]
    for image in g.get('images',[]):
        view=g['bufferViews'][image['bufferView']];maps.append(np.asarray(Image.open(io.BytesIO(binary[view['byteOffset']:view['byteOffset']+view['byteLength']])).convert('RGB'))/255)
    return g,accessor,maps


def preview(data,resolution=512):
    g,accessor,maps=read_glb(data);image=np.zeros((resolution,resolution,3))+(248/255,246/255,240/255);depth=np.full((resolution,resolution),-np.inf)
    points=np.concatenate([accessor(p['attributes']['POSITION']) for m in g['meshes'] for p in m['primitives']]);low,high=points.min(axis=0),points.max(axis=0);center=(low+high)/2;size=max(high-low)*.65
    azimuth,elevation=math.radians(-66),math.radians(24);eye=np.asarray((math.cos(elevation)*math.cos(azimuth),math.sin(elevation),math.cos(elevation)*math.sin(azimuth)));right=np.cross((0,1,0),eye);right/=np.linalg.norm(right);up=np.cross(eye,right);basis=np.stack((right,up,eye),axis=1)
    light=np.asarray((-.5,.8,-.65));light/=np.linalg.norm(light)
    for mesh in g['meshes']:
        for prim in mesh['primitives']:
            attrs=prim['attributes'];p=accessor(attrs['POSITION']);n=accessor(attrs['NORMAL']);uv=accessor(attrs['TEXCOORD_0']);t=accessor(attrs['TANGENT']);material=g['materials'][prim['material']];pbr=material['pbrMetallicRoughness']
            colour=maps[pbr['baseColorTexture']['index']];normap=maps[material['normalTexture']['index']];mr=maps[pbr['metallicRoughnessTexture']['index']]
            projected=(p-center)@basis;projected[:,0]=(projected[:,0]/(2*size)+.5)*resolution;projected[:,1]=(.5-projected[:,1]/(2*size))*resolution
            for j in range(0,len(p),3):
                triangle=projected[j:j+3];left,top=np.maximum(0,np.floor(triangle[:,:2].min(axis=0)).astype(int));right_edge,bottom=np.minimum(resolution-1,np.ceil(triangle[:,:2].max(axis=0)).astype(int))
                if right_edge<left or bottom<top:continue
                a,b,c=triangle;den=(b[1]-c[1])*(a[0]-c[0])+(c[0]-b[0])*(a[1]-c[1])
                if abs(den)<1e-10:continue
                xx,yy=np.meshgrid(np.arange(left,right_edge+1)+.5,np.arange(top,bottom+1)+.5);w0=((b[1]-c[1])*(xx-c[0])+(c[0]-b[0])*(yy-c[1]))/den;w1=((c[1]-a[1])*(xx-c[0])+(a[0]-c[0])*(yy-c[1]))/den;weights=np.stack((w0,w1,1-w0-w1),axis=-1)
                z=weights@triangle[:,2];target=depth[top:bottom+1,left:right_edge+1];visible=np.all(weights>=-1e-6,axis=-1)&(z>target)
                if not np.any(visible):continue
                w=weights[visible];coords=w@uv[j:j+3];tx=np.floor((coords[:,0]%1)*256).astype(int);ty=np.floor((coords[:,1]%1)*256).astype(int);albedo=colour[ty,tx]
                normal=w@n[j:j+3];normal/=np.maximum(np.linalg.norm(normal,axis=1,keepdims=True),1e-10);tangent=w@t[j:j+3,:3];tangent-=normal*np.sum(tangent*normal,axis=1,keepdims=True);tangent/=np.maximum(np.linalg.norm(tangent,axis=1,keepdims=True),1e-10);bitangent=np.cross(normal,tangent)*(w@t[j:j+3,3:4])
                sampled=normap[ty,tx]*2-1;normal=normal*sampled[:,2:3]+.6*tangent*sampled[:,:1]+.6*bitangent*sampled[:,1:2];normal/=np.maximum(np.linalg.norm(normal,axis=1,keepdims=True),1e-10)
                # glTF double-sided shading flips according to triangle facing,
                # never per interpolated normal. This preserves signed defects.
                face=np.cross(p[j+1]-p[j],p[j+2]-p[j])
                if face@eye<0:normal*=-1
                diffuse=np.maximum(0,normal@light);rough=mr[ty,tx,1];metal=mr[ty,tx,2];halfvec=light+eye;halfvec/=np.linalg.norm(halfvec);specular=np.maximum(0,normal@halfvec)**(4+100*(1-rough))*(.08+.35*metal)
                pixel=np.clip(albedo*(.43+.57*diffuse[:,None])+specular[:,None],0,1);target[visible]=z[visible];image[top:bottom+1,left:right_edge+1][visible]=pixel
    stream=io.BytesIO();Image.fromarray(np.uint8(image*255)).save(stream,format='PNG');return stream.getvalue()


def main():
    old=json.loads((OUT/'manifest-1.0.0.json').read_text());old_by_id={e['id']:e for e in old['entries']}
    prior=json.loads((OUT/'manifest-2.0.0.json').read_text());prior_by_id={e['id']:e for e in prior['entries']}
    manifest=dict(version=VERSION,licence='LicenseRef-OIS-Original-Project',source='Tools/Decor/prepare-decor.py',sourceSha256=hashlib.sha256(Path(__file__).read_text().encode()).hexdigest(),frozenSource='Tools/Decor/prepare-decor-v1.py',frozenSourceSha256=old['sourceSha256'],frozenV2Source='Tools/Decor/prepare-decor-v2.py',frozenV2SourceSha256=prior['sourceSha256'],archivedEntries=old['entries']+[prior_by_id['ois.decor.floating-shelf']],entries=[])
    sheet=Image.new('RGB',(1536,1160),'#f8f6f0');draw=ImageDraw.Draw(sheet)
    for i,model in enumerate(assets()):
        if model.slug!='floating-shelf':
            entry=copy.deepcopy(prior_by_id['ois.decor.'+model.slug]);manifest['entries'].append(entry)
            image=(OUT/(entry['file']+'.preview')).read_bytes();x,y=i%3*512,i//3*580;sheet.paste(Image.open(io.BytesIO(image)),(x,y));draw.text((x+20,y+518),model.title,fill='#25332f',font=ImageFont.load_default(size=21));draw.text((x+20,y+547),f"{entry['width']:.3f} x {entry['depth']:.3f} x {entry['height']:.3f} m",fill='#5d6868',font=ImageFont.load_default(size=17));continue
        entry=copy.deepcopy(old_by_id['ois.decor.'+model.slug]);points=np.concatenate([p[1] for p in model.parts]);low,high=points.min(axis=0),points.max(axis=0);offset=(low+high)/2;offset[1]=low[1];size=np.asarray((entry['width'],entry['height'],entry['depth']));scale=size/(high-low)
        model.parts=[(name,((v-offset)*scale).astype('<f4').astype('f8'),f,mat) for name,v,f,mat in model.parts]
        model.parts=[(name,v,f[np.linalg.norm(np.cross(v[f[:,1]]-v[f[:,0]],v[f[:,2]]-v[f[:,0]]),axis=1)>1e-12],mat) for name,v,f,mat in model.parts]
        data=glb(model);image=preview(data);basename=entry['id']+'@'+VERSION
        for suffix,blob in (('.model',data),('.preview',image)):
            path=OUT/(basename+suffix)
            if path.exists() and path.read_bytes()!=blob:raise RuntimeError('Immutable version already exists; bump VERSION before replacing '+path.name)
            path.write_bytes(blob);Path(str(path)+'.meta').write_text('fileFormatVersion: 2\nguid: '+uuid.uuid5(uuid.NAMESPACE_URL,'ois/'+path.name).hex+'\n')
        materials=list(dict.fromkeys(p[3] for p in model.parts));entry.update(version=VERSION,file=basename,triangles=sum(len(p[2]) for p in model.parts),modelBytes=len(data),thumbnailBytes=len(image),sha256=hashlib.sha256(data).hexdigest(),thumbnailSha256=hashlib.sha256(image).hexdigest(),materials=materials,slots=materials)
        manifest['entries'].append(entry);x,y=i%3*512,i//3*580;sheet.paste(Image.open(io.BytesIO(image)),(x,y));draw.text((x+20,y+518),model.title,fill='#25332f',font=ImageFont.load_default(size=21));draw.text((x+20,y+547),f"{entry['width']:.3f} x {entry['depth']:.3f} x {entry['height']:.3f} m",fill='#5d6868',font=ImageFont.load_default(size=17));print(model.slug,entry['triangles'],len(data),flush=True)
    payload=json.dumps(manifest,indent=2)+'\n';(OUT/'manifest.json').write_text(payload,newline='\n');(ROOT/'Assets/Resources/OisDecorCatalogue.json').write_text(payload,newline='\n');sheet.save(DOCS/'prepared-decor-v2.1.png');print('Prepared shelf v2.1; retained five current v2 models and seven archived revisions')


if __name__=='__main__':main()
