import bpy, math, struct, json, pathlib, sys
from mathutils import Vector
p=pathlib.Path(sys.argv[sys.argv.index('--')+1])
b=p.read_bytes()
magic,ver,size,json_size,tag=struct.unpack_from('<4sIIII',b)
assert (magic,ver,size,tag)==(b'glTF',2,len(b),0x4e4f534a)
doc=json.loads(b[20:20+json_size])
assert len(doc['meshes'])==len(doc['materials'])==6
assert not any(k in doc for k in ('skins','animations','images','cameras'))
assert all(m.get('alphaMode','OPAQUE')=='OPAQUE' for m in doc['materials'])
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
bpy.ops.import_scene.gltf(filepath=str(p))
objs=[o for o in bpy.context.scene.objects if o.type=='MESH']
pts=[o.matrix_world@v.co for o in objs for v in o.data.vertices]
batches=[(o.name,len(o.data.polygons)) for o in objs]
assert len(objs)==6 and all(n>0 for name,n in batches)
assert sum(n for name,n in batches)==2496
mxmin=min(math.hypot(v.x,v.y) for v in pts)
mxmax=max(math.hypot(v.x,v.y) for v in pts)
hmax=max(v.z for v in pts)
assert mxmin > 4.90 and mxmax < 6.42 and hmax < .57
assert all(math.isfinite(v.x+v.y+v.z) for v in pts)
q=lambda x:round(x,4)
positions={(q(v.x),q(v.y),q(v.z)) for v in pts}
assert all((q(-v.x),q(-v.y),q(v.z)) in positions for v in pts if abs(v.z-.071)<.0005)
print(f'COURT ROUNDTRIP PASS: {len(objs)} meshes, 2496 triangles, radial bounds {mxmin:.2f}–{mxmax:.2f}m, height {hmax:.3f}m')
