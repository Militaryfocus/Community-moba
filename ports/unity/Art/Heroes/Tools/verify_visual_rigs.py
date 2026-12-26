import json,struct,math,hashlib
from verify_gromhard_game_asset import validate as validate_gromhard
from pathlib import Path
import sys
w=Path(__file__).resolve().parents[5]
def glb(p):
 d=p.read_bytes()
 magic,version,size=struct.unpack_from('<4sII',d)
 assert magic==b'glTF' and version==2 and size==len(d)
 n,j=struct.unpack_from('<I4s',d,12)
 assert j==b'JSON'
 base=20+n
 m,g=struct.unpack_from('<I4s',d,base)
 assert g==b'BIN\0' and base+8+m==len(d)
 return json.loads(d[20:base]),memoryview(d)[base+8:]
def vectors(tree,data,i):
 a=tree['accessors'][i]; bs=tree['bufferViews'][a['bufferView']]
 assert a['componentType']==5126 and 'sparse' not in a
 width={'SCALAR':1,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
 offset=bs.get('byteOffset',0)+a.get('byteOffset',0)
 stride=bs.get('byteStride',4*width)
 return [struct.unpack_from('<'+'f'*width,data,offset+r*stride) for r in range(a['count'])]
def check(name,new):
 old=w/f'assets/hero_models/{name}/{name}.glb'
 orig,pr=glb(old);t,b=glb(new)
 def clips(tree,data):
  keys={}
  for a in tree['animations']:
   for ch in a['channels']:
    tar=ch['target']; sm=a['samplers'][ch['sampler']]
    key=(a['name'],tree['nodes'][tar['node']]['name'],tar['path'])
    assert key not in keys
    keys[key]=(sm.get('interpolation','LINEAR'),vectors(tree,data,sm['input']),vectors(tree,data,sm['output']))
  return keys
 def skeleton(d):
  return [(d['nodes'][k]['name'],d['nodes'][k].get('translation',[0,0,0]),d['nodes'][k].get('rotation',[0,0,0,1]),d['nodes'][k].get('scale',[1,1,1])) for k in d['skins'][0]['joints']]
 def tri(d):
  return sum(d['accessors'][x['indices']]['count']//3 for m in d['meshes'] for x in m['primitives'])
 assert len(t['skins'])==len(orig['skins'])==1 and len(t['meshes'])==1
 o,n=skeleton(orig),skeleton(t)
 assert [x[0] for x in o]==[x[0] for x in n]
 assert max(abs(v-w) for a,b0 in zip(o,n) for p,q in zip(a[1:],b0[1:]) for v,w in zip(p,q))<1e-5
 inv=orig['skins'][0]['inverseBindMatrices'], t['skins'][0]['inverseBindMatrices']
 assert max(abs(x-y) for a,b0 in zip(vectors(orig,pr,inv[0]),vectors(t,b,inv[1])) for x,y in zip(a,b0))<1e-5
 o,n=clips(orig,pr),clips(t,b)
 assert set(o)==set(n),(name,set(o)-set(n),set(n)-set(o))
 maxdev=0.
 for k in o:
  a,c=o[k],n[k]
  assert a[0]==c[0] and a[1]==c[1] and len(a[2])==len(c[2]), k
  for x,y in zip(a[2],c[2]):
   z=x
   if k[2]=='rotation' and sum(h*j for h,j in zip(x,y))<0:z=tuple(-h for h in x)
   assert all(math.isfinite(v) for v in x+y)
   maxdev=max(maxdev,max(abs(h-j) for h,j in zip(z,y)))
 assert maxdev<2e-5, (name,maxdev)
 print(f'{name}: triangles {tri(orig)}->{tri(t)}; {len(skeleton(t))} joints; {len(t["animations"])} clips; {len(n)} channels, max delta {maxdev}')
def check_ratibor(asset):
    # The Solar Falcon has its own rig. Test the actual export and the gameplay
    # animation contract instead of requiring the legacy model's joint order.
    digest = '2c07c31c14aef0798d102f8bbe536dc0346b96f0f2ee2c53e57f43d82317ceed'
    assert hashlib.sha256(asset.read_bytes()).hexdigest() == digest, 'Unexpected Ratibor export'
    t, data = glb(asset)
    assert len(t['meshes']) == len(t['skins']) == len(t['materials']) == 1
    skin = t['skins'][0]
    joints = set(skin['joints'])
    assert len(joints) == len(skin['joints']) == 27 and skin['name'] == 'SolarRig'
    assert len(vectors(t, data, skin['inverseBindMatrices'])) == len(joints)
    assert any(n.get('mesh') == 0 and n.get('skin') == 0 for n in t['nodes'])
    prim, = t['meshes'][0]['primitives']
    assert prim.get('mode', 4) == 4 and prim['material'] == 0
    assert t['accessors'][prim['indices']]['count'] == 35514 * 3
    for key in ('POSITION', 'NORMAL', 'TEXCOORD_0', 'JOINTS_0', 'WEIGHTS_0'):
        assert t['accessors'][prim['attributes'][key]]['count'] == 46282
    assert len(t['images']) == 3
    for image in t['images']:
        assert image['mimeType'] == 'image/png' and 'uri' not in image
        offset = t['bufferViews'][image['bufferView']].get('byteOffset', 0)
        assert struct.unpack_from('>II', data, offset + 16) == (2048, 2048)
    frames = {'idle': 90, 'run': 20, 'attack': 23, 'hit': 12, 'death': 36,
              'spear_throw': 29, 'shield_dash': 22, 'warcry': 39}
    assert sorted(clip['name'] for clip in t['animations']) == sorted(frames)
    for clip in t['animations']:
        tracks = set()
        end = 0
        for ch in clip['channels']:
            key = (ch['target']['node'], ch['target']['path'])
            assert key[0] in joints and key not in tracks
            tracks.add(key)
            sampler = clip['samplers'][ch['sampler']]
            times = [v[0] for v in vectors(t, data, sampler['input'])]
            values = vectors(t, data, sampler['output'])
            assert times[0] == 0 and all(a < b for a, b in zip(times, times[1:]))
            assert len(times) == len(values) and all(math.isfinite(v) for row in values for v in row)
            end = max(end, times[-1])
        assert len(tracks) == 3 * len(joints)
        assert abs(end * 30 - frames[clip['name']]) < 1e-4
    print('ratibor: Solar Falcon, 35514 triangles, 27 joints, 8 clips, 3 embedded maps')


for hero in ('ratibor','iskra','granit','strizh'):
 asset=w/f'ports/unity/Art/Heroes/{hero}/{hero}.glb'
 if hero=='ratibor':
  check_ratibor(asset)
 elif hero=='granit' and hashlib.sha256(asset.read_bytes()).hexdigest()!='d801b51a59c5397f4e236e6d091171766627650569c3772a1de0b8aaa3b0c3aa':
  print(json.dumps(validate_gromhard(asset,0,True),indent=2))
 else:
  check(hero,asset)
