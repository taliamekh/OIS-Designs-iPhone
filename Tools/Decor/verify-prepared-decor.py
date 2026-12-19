"""Verify only the six additive prepared assets and their exact source binding."""
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import struct
import numpy as np
from PIL import Image

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'Assets/StreamingAssets/OisDecor'


def shelf_orientation(data):
    length=struct.unpack_from('<I',data,12)[0];gltf=json.loads(data[20:20+length]);binary=data[28+length:]
    def values(index):
        a=gltf['accessors'][index];v=gltf['bufferViews'][a['bufferView']]
        return np.frombuffer(binary,dtype='<f4',count=a['count']*3,offset=v['byteOffset']).reshape(-1,3)
    attributes=gltf['meshes'][0]['primitives'][0]['attributes']
    p=values(attributes['POSITION']).reshape(-1,3,3);n=values(attributes['NORMAL']).reshape(-1,3,3)
    face=np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0]);face/=np.linalg.norm(face,axis=1,keepdims=True)
    center=(p.reshape(-1,3).min(axis=0)+p.reshape(-1,3).max(axis=0))/2
    outward=np.sum(face*(p.mean(axis=1)-center),axis=1)
    alignment=np.sum(face*n.mean(axis=1),axis=1)
    top=np.all(abs(p[:,:,1]-.05)<1e-7,axis=1);bottom=np.all(abs(p[:,:,1])<1e-7,axis=1)
    volume=np.sum(p[:,0]*np.cross(p[:,1],p[:,2]))/6
    return dict(triangles=len(p),minOutwardDistance=float(outward.min()),minFaceToVertexNormalDot=float(alignment.min()),
                signedVolumeMetresCubed=float(volume),topTriangles=int(sum(top)),upwardTopTriangles=int(sum(top&(face[:,1]>.99))),
                bottomTriangles=int(sum(bottom)),downwardBottomTriangles=int(sum(bottom&(face[:,1]<-.99))))


def main():
    manifest_data=(OUT/'manifest.json').read_bytes();manifest=json.loads(manifest_data)
    assert hashlib.sha256((ROOT/manifest['source']).read_text().encode()).hexdigest()==manifest['sourceSha256']
    assert len(manifest['entries'])==6 and manifest['version']=='2.1.0'
    assert manifest_data==(ROOT/'Assets/Resources/OisDecorCatalogue.json').read_bytes()
    frozen=json.loads((OUT/'manifest-1.0.0.json').read_bytes())
    frozen_v2=json.loads((OUT/'manifest-2.0.0.json').read_bytes())
    frozen_v2_by_id={entry['id']:entry for entry in frozen_v2['entries']}
    old_shelf=frozen_v2_by_id['ois.decor.floating-shelf']
    assert manifest['archivedEntries']==frozen['entries']+[old_shelf]
    assert hashlib.sha256((ROOT/manifest['frozenSource']).read_text().encode()).hexdigest()==frozen['sourceSha256']==manifest['frozenSourceSha256']
    assert hashlib.sha256((ROOT/manifest['frozenV2Source']).read_text().encode()).hexdigest()==frozen_v2['sourceSha256']==manifest['frozenV2SourceSha256']
    old_by_id={e['id']:e for e in frozen['entries']}
    for entry in manifest['archivedEntries']:
        for suffix,size,key in (('.model','modelBytes','sha256'),('.preview','thumbnailBytes','thumbnailSha256')):
            data=(OUT/(entry['file']+suffix)).read_bytes()
            assert len(data)==entry[size] and hashlib.sha256(data).hexdigest()==entry[key]
    spec=importlib.util.spec_from_file_location('decor_v2',ROOT/manifest['source'])
    generator=importlib.util.module_from_spec(spec);spec.loader.exec_module(generator)
    spec=importlib.util.spec_from_file_location('decor_frozen_v2',ROOT/manifest['frozenV2Source'])
    previous_generator=importlib.util.module_from_spec(spec);spec.loader.exec_module(previous_generator)
    evidence=[]
    for entry in manifest['entries']:
        data=(OUT/(entry['file']+'.model')).read_bytes();preview=(OUT/(entry['file']+'.preview')).read_bytes()
        previous=old_by_id[entry['id']]
        changed={'version','file','triangles','modelBytes','thumbnailBytes','sha256','thumbnailSha256','materials','slots'}
        assert {k:v for k,v in entry.items() if k not in changed}=={k:v for k,v in previous.items() if k not in changed}
        shelf=entry['id']=='ois.decor.floating-shelf'
        assert entry['version']==('2.1.0' if shelf else '2.0.0') and entry['file']!=previous['file']
        if not shelf:assert entry==frozen_v2_by_id[entry['id']], 'Other five v2 entries must remain exact'
        assert len(data)==entry['modelBytes'] and hashlib.sha256(data).hexdigest()==entry['sha256']
        assert len(preview)==entry['thumbnailBytes'] and hashlib.sha256(preview).hexdigest()==entry['thumbnailSha256']
        magic,version,total=struct.unpack_from('<III',data);assert (magic,version,total)==(0x46546c67,2,len(data))
        length,kind=struct.unpack_from('<II',data,12);assert kind==0x4e4f534a
        gltf=json.loads(data[20:20+length]);binary=data[28+length:]
        def accessor(index):
            a=gltf['accessors'][index];v=gltf['bufferViews'][a['bufferView']]
            assert a['componentType']==5126 and a['type'] in ('VEC2','VEC3','VEC4')
            width={'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
            values=np.frombuffer(binary,dtype='<f4',count=a['count']*width,offset=v.get('byteOffset',0)+a.get('byteOffset',0)).reshape(-1,width)
            assert np.all(np.isfinite(values));return values
        positions=[];count=0
        for mesh in gltf['meshes']:
            for primitive in mesh['primitives']:
                p=accessor(primitive['attributes']['POSITION']);n=accessor(primitive['attributes']['NORMAL'])
                uv=accessor(primitive['attributes']['TEXCOORD_0']);t=accessor(primitive['attributes']['TANGENT'])
                assert len(p)==len(uv)==len(t)
                assert np.all(abs(np.linalg.norm(t[:,:3],axis=1)-1)<2e-5)
                assert np.all(abs(np.sum(n*t[:,:3],axis=1))<2e-5)
                assert np.all(abs(t[:,3])==1)
                assert len(p)%3==0 and len(p)==len(n)
                assert np.all(np.abs(np.linalg.norm(n,axis=1)-1)<2e-5)
                assert np.all(np.linalg.norm(np.cross(p[1::3]-p[0::3],p[2::3]-p[0::3]),axis=1)>1e-12)
                positions.append(p);count+=len(p)//3
        points=np.concatenate(positions);low,high=points.min(axis=0),points.max(axis=0)
        assert count==entry['triangles'] and abs(float(low[1]))<1e-7
        assert abs(entry['width']-float(high[0]-low[0]))<1e-7
        assert abs(entry['depth']-float(high[2]-low[2]))<1e-7
        assert abs(entry['height']-float(high[1]))<1e-7
        assert set(entry['slots'])=={m['name'] for m in gltf['materials']}
        assert len(gltf['images'])==len(gltf['materials'])*3 and all('uri' not in img for img in gltf['images'])
        map_variance=[]
        for material in gltf['materials']:
            pbr=material['pbrMetallicRoughness']
            for role,texture in (('colour',pbr['baseColorTexture']),('normal',material['normalTexture']),('roughness',pbr['metallicRoughnessTexture'])):
                image=gltf['images'][gltf['textures'][texture['index']]['source']];v=gltf['bufferViews'][image['bufferView']]
                tex=Image.open(io.BytesIO(binary[v['byteOffset']:v['byteOffset']+v['byteLength']]))
                assert tex.size==(256,256) and tex.format=='PNG'
                if role=='normal':map_variance.append(float(np.std(np.asarray(tex)[:,:,:2])))
        assert max(map_variance)>.1
        preview_generator=generator if shelf else previous_generator
        assert preview_generator.preview(data)==preview, 'Preview must derive exactly from shipped GLB attributes/maps'
        if shelf:
            orientation=shelf_orientation(data)
            assert orientation['minOutwardDistance']>0 and orientation['minFaceToVertexNormalDot']>.5
            assert orientation['signedVolumeMetresCubed']>0
            assert orientation['topTriangles']==orientation['upwardTopTriangles']
            assert orientation['bottomTriangles']==orientation['downwardBottomTriangles']
            prior=shelf_orientation((OUT/(old_shelf['file']+'.model')).read_bytes())
            assert prior['minOutwardDistance']<0 and prior['minFaceToVertexNormalDot']<0
            (ROOT/'docs/editor-redesign/decor/shelf-orientation-verification.json').write_text(json.dumps(dict(previous=prior,current=orientation,
                oldPayloadPreserved=True,canonicalPlacementExact=True,triangleFacingPreview=True,gpuAccepted=False),indent=2)+'\n')
        for solid in entry['solids'] or []:
            assert entry['minX']<=solid['minX']<solid['maxX']<=entry['maxX']
            assert entry['minZ']<=solid['minZ']<solid['maxZ']<=entry['maxZ']
            assert 0<=solid['bottom']<solid['top']<=entry['height']
        for surface in entry['supportSurfaces']:
            assert entry['minX']<surface['minX']<surface['maxX']<entry['maxX']
            assert entry['minZ']<surface['minZ']<surface['maxZ']<entry['maxZ']
            assert 0<surface['height']<=entry['height']
        image=Image.open(io.BytesIO(preview));assert image.format=='PNG' and image.size==(512,512)
        pixels=np.asarray(image.convert('RGB'));assert np.mean(np.any(pixels!=(248,246,240),axis=2))>.03
        evidence.append(dict(id=entry['id'],sha256=entry['sha256'],thumbnailSha256=entry['thumbnailSha256'],
                             triangles=count,boundsAndNormals=True,uvAndTangentFrames=True,embeddedPBR=True,derivedPreviewExact=True,previewPNG=True,supportMetadata=True))
    result=dict(pass_=True,manifestSha256=hashlib.sha256(manifest_data).hexdigest(),entries=evidence,
        archivedRevisionsVerified=7,placementMetadataExact=True,sourceOnly=True,unityImported=False,nativeOrDeviceAccepted=False)
    (ROOT/'docs/editor-redesign/decor/verification-v2.1.json').write_text(json.dumps(result,indent=2)+'\n')
    print('PASS: six PBR GLBs, seven archived revisions, exact placement metadata, outward shelf winding, signed normals/tangents, UVs, embedded maps and reproducible previews')


if __name__=='__main__':main()
