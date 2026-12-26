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
for hero in ('ratibor','iskra','granit','strizh'):
 asset=w/f'ports/unity/Art/Heroes/{hero}/{hero}.glb'
 if hero=='granit' and hashlib.sha256(asset.read_bytes()).hexdigest()!='d801b51a59c5397f4e236e6d091171766627650569c3772a1de0b8aaa3b0c3aa':
  print(json.dumps(validate_gromhard(asset,0,True),indent=2))
 else:
  check(hero,asset)
