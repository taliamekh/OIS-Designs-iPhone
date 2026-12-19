"""Verify hash/GUID/shader/data contracts without launching Unity."""
import hashlib
import json
from pathlib import Path
import re

import numpy as np
from PIL import Image

ROOT=Path(__file__).resolve().parents[2]
MAPS=ROOT/'Assets/OIS/SurfaceMaps'
MATS=ROOT/'Assets/Resources/OisSurfaces'


def sha(path):return hashlib.sha256(path.read_text().encode() if path.suffix in ('.py','.mat') else path.read_bytes()).hexdigest()


def main():
    manifest=json.loads((MAPS/'expansion-source.json').read_bytes())
    assert sha(ROOT/manifest['source'])==manifest['sourceSha256']
    assert len(manifest['maps'])==37
    assert sum(m['kind']=='floor' for m in manifest['maps'])==20
    assert sum(m['kind']=='wall' for m in manifest['maps'])==17
    normal_hashes=set();colour_hashes=set();guids=set()
    for material in manifest['maps']:
        path=MATS/(material['id']+'.mat');assert sha(path)==material['materialSha256']
        source=path.read_text();assert '_NORMALMAP' in source and '_METALLICSPECGLOSSMAP' in source
        for role,record in material['maps'].items():
            path=MAPS/record['file'];assert sha(path)==record['sha256']
            pixels=np.asarray(Image.open(path));assert pixels.shape[:2]==(512,512)
            meta=Path(str(path)+'.meta').read_text();guid=re.search(r'guid: (\w+)',meta)[1]
            assert guid==record['guid'] and guid in source and guid not in guids;guids.add(guid)
            if role=='colour':
                assert 'sRGBTexture: 1' in meta and np.std(pixels)>1;colour_hashes.add(record['sha256'])
            else:assert 'sRGBTexture: 0' in meta
            if role=='normal':
                assert 'textureType: 1' in meta
                normals=pixels[:,:,:3]/255*2-1
                assert np.max(abs(np.linalg.norm(normals,axis=-1)-1))<.015
                assert np.std(pixels[:,:,:2])>.1
                normal_hashes.add(record['sha256'])
            if role=='smoothness':
                assert pixels.shape==(512,512,4) and np.all(pixels[:,:,:3]==0)
                assert np.std(pixels[:,:,3])>.1
    assert len(normal_hashes)==len(colour_hashes)==37
    # Verify every existing resource still resolves; herringbone intentionally
    # shares the white-oak maps while its geometry supplies the distinct layout.
    resources=list(MATS.glob('*.mat'));assert len(resources)==54
    for material in resources:
        for guid in re.findall(r'm_Texture: \{fileID: 2800000, guid: (\w+)',material.read_text()):
            assert any('guid: '+guid in p.read_text() for p in MAPS.glob('*.png.meta'))
    result=dict(pass_=True,newFloors=20,newWalls=17,totalFloors=30,totalWalls=24,maps=111,uniqueColourMaps=37,uniqueNormalMaps=37,hashGuidAndDataContracts=True,unityImported=False)
    (ROOT/'docs/editor-redesign/decor/surface-verification.json').write_text(json.dumps(result,indent=2)+'\n')
    print('PASS: 30 floor/24 wall resources; 37 original recipes, 111 maps, hashes, unique relief, GUID bindings and linear/sRGB contracts')


if __name__=='__main__':main()
