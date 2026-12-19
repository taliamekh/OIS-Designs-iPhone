"""Prepare additive support metadata from two exact pinned shelf GLBs.

Inputs are read-only. Weld disconnected mesh parts, conservatively box each
solid panel, and use verified horizontal top faces for support heights.
"""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
SHELVES = {
    'ois.design.bath-open-towel-shelf': ('ae032600cd9cdd8b088408a36774ef5db7845858629317e537626467ced411cc',
        [.166, .4375, .6975, .9575, 1.25], .225, .11),
    'ois.design.ladder-reference-shelf': ('1841c1fbbfc6d7c11b57503f6b77bc06a2f90a183ce876596015a90ebdfb2027',
        [.16951, .49901, .81701, 1.13501, 1.45301, 1.80351], .35, .12),
}


def inspect(entry, data, heights, half_x, half_z):
    json_length = struct.unpack_from('<I', data, 12)[0]
    document = json.loads(data[20:20+json_length]); binary = data[28+json_length:]
    def accessor(index):
        a = document['accessors'][index]; view = document['bufferViews'][a['bufferView']]
        dtype = {5126:'<f4',5125:'<u4',5123:'<u2',5121:'u1'}[a['componentType']]
        components = {'VEC3':3,'VEC2':2,'SCALAR':1}[a['type']]
        return np.frombuffer(binary,dtype=dtype,count=a['count']*components,
            offset=view.get('byteOffset',0)+a.get('byteOffset',0)).reshape(a['count'],components)
    solids, tops = [], []
    for node in document['nodes']:
        if 'mesh' not in node: continue
        assert not node.get('children') and 'matrix' not in node, 'Unexpected shelf hierarchy'
        x,y,z,w = node.get('rotation',[0,0,0,1])
        rotation = np.asarray([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],
            [2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],
            [2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
        for primitive in document['meshes'][node['mesh']]['primitives']:
            positions = (accessor(primitive['attributes']['POSITION']).astype(float)*node.get('scale',[1,1,1]))@rotation.T+node.get('translation',[0,0,0])
            faces = accessor(primitive['indices']).reshape(-1,3)
            triangles = positions[faces]; normal = np.cross(triangles[:,1]-triangles[:,0],triangles[:,2]-triangles[:,0])
            length = np.linalg.norm(normal,axis=1)
            up = (length>1e-10)&(normal[:,1]/np.maximum(length,1e-10)>.9999)
            for approximate in sorted(set(np.round(triangles[up].mean(axis=1)[:,1],5))):
                selected = triangles[up][np.abs(triangles[up].mean(axis=1)[:,1]-approximate)<2e-5]
                points = selected.reshape(-1,3); low,high = points.min(axis=0),points.max(axis=0)
                area = sum(np.linalg.norm(np.cross(selected[:,1]-selected[:,0],selected[:,2]-selected[:,0]),axis=1))/2
                if area > .95*(high[0]-low[0])*(high[2]-low[2]): tops.append(float(high[1]))
            # Original joined meshes contain separate beveled boards and uprights.
            keys, parent = {}, list(range(len(positions)))
            def find(index):
                while parent[index]!=index: parent[index]=parent[parent[index]]; index=parent[index]
                return index
            for i,p in enumerate(positions): parent[find(i)] = find(keys.setdefault(tuple(np.round(p,5)),i))
            for face in faces:
                for i in face[1:]: parent[find(int(i))] = find(int(face[0]))
            groups = {}
            for i in range(len(positions)): groups.setdefault(find(i),[]).append(i)
            for indices in groups.values():
                points = positions[indices]; low,high = points.min(axis=0),points.max(axis=0)
                if np.any(high-low<=1e-6): continue
                assert low[0]>=entry['minX']-1e-5 and high[0]<=entry['maxX']+1e-5
                assert low[2]>=entry['minZ']-1e-5 and high[2]<=entry['maxZ']+1e-5
                assert low[1]>=-1e-5 and high[1]<=entry['height']+1e-5
                solids.append(dict(minX=max(float(low[0]),entry['minX']),maxX=min(float(high[0]),entry['maxX']),
                    minZ=max(float(low[2]),entry['minZ']),maxZ=min(float(high[2]),entry['maxZ']),
                    bottom=max(0,float(low[1])),top=min(float(high[1]),entry['height'])))
    surfaces = []
    for h in heights:
        actual = min(tops,key=lambda value:abs(h-value)); assert abs(actual-h)<1e-4
        surfaces.append(dict(minX=-half_x,maxX=half_x,minZ=-half_z,maxZ=half_z,height=actual))
    return dict(id=entry['id'],version=entry['version'],sha256=entry['sha256'],
        supportSurfaces=surfaces,solids=solids,
        evidence='Horizontal triangles and disconnected beveled-board bounds from the exact GLB; symmetric X/Z support regions with safe inset.')


def main():
    parser=argparse.ArgumentParser(); parser.add_argument('--catalogue',type=Path,required=True);parser.add_argument('--payload',type=Path,required=True)
    args=parser.parse_args(); index=json.loads(args.catalogue.read_text()); entries=[]
    assert index['sourceCommit']=='8608f9c94039874ba1cd6fe99f26af7fc1580b5c'
    for entry in index['entries']:
        if entry['id'] not in SHELVES: continue
        expected,heights,x,z=SHELVES[entry['id']]
        data=(args.payload/(entry['file']+'.model')).read_bytes()
        assert entry['sha256']==expected==hashlib.sha256(data).hexdigest() and len(data)==entry['modelBytes']
        entries.append(inspect(entry,data,heights,x,z))
    assert len(entries)==len(SHELVES)
    output=dict(sourceCommit=index['sourceCommit'],catalogueManifestSha256=index['manifestSha256'],
        applyOnlyWhenRevisionMatches=True,entries=entries)
    path=ROOT/'Assets/StreamingAssets/OisDecor/existing-shelf-support.json'
    path.write_text(json.dumps(output,indent=2)+'\n')
    print(json.dumps(dict(verifiedShelves=len(entries),surfaces=sum(len(e['supportSurfaces']) for e in entries),solids=sum(len(e['solids']) for e in entries))))


if __name__=='__main__':main()
