"""Run: blender -b -t 6 --python build_guardian_court.py -- REPO OUTPUT [--assets-only]
Blender look-dev; Unity owns its lighting and simulation. Only Court_Extra is exported.
"""
import bpy, json, math, pathlib, sys
from mathutils import Vector
repo, out = map(pathlib.Path, sys.argv[sys.argv.index('--') + 1:][:2])
out.mkdir(parents=True, exist_ok=True)
assets = repo/'prototypes/ratibor_sandbox/assets'
world = json.loads((repo/'data/balance/map.json').read_text())
bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete(use_global=False)

def import_glb(path, xy=(0,0), z=0, rotation=0, scale=1):
    old = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path))
    added = [obj for obj in bpy.data.objects if obj not in old]
    root = bpy.data.objects.new(path.stem, None)
    bpy.context.collection.objects.link(root)
    for obj in added:
        if obj.parent not in added: obj.parent = root
    root.location = (xy[0], xy[1], z)
    root.rotation_euler.z = rotation
    root.scale = (scale,)*3
    return root, added

def mat(name, rgb, roughness=.8, metallic=0, glow=0):
    m=bpy.data.materials.new(name)
    m.diffuse_color=(*rgb,1)
    m.use_nodes=True
    bs=m.node_tree.nodes.get('Principled BSDF')
    bs.inputs['Base Color'].default_value=(*rgb,1)
    bs.inputs['Roughness'].default_value=roughness
    bs.inputs['Metallic'].default_value=metallic
    if glow:
        bs.inputs['Emission Color'].default_value=(*rgb,1)
        bs.inputs['Emission Strength'].default_value=glow
    return m
basalt=mat('Court | Tempest basalt',(.073,.11,.125),.84)
stone=mat('Court | Glacial sandstone',(.21,.295,.307),.72)
oldstone=mat('Court | Lichen grey',(.12,.226,.204),.94)
bronze=mat('Court | Aged bronze',(.29,.171,.085),.62,.58)
aqua=mat('Court | Sealed runes',(.035,.35,.40),.47,.2,.55)
gems=mat('Court | Echo fragments',(.038,.34,.39),.37,.15,.85)
all_extra=[]

def mesh(name, verts, faces, material):
    data=bpy.data.meshes.new(name)
    data.from_pydata(verts,[],faces); data.update()
    obj=bpy.data.objects.new(name,data)
    bpy.context.collection.objects.link(obj)
    data.materials.append(material)
    all_extra.append(obj)
    return obj

def band(name, radius, angle, halfangle, halfwidth, bottom, top, material, chip=0):
    # Short curved voussoirs instead of an overlay decal plane.
    verts=[]
    for z in (bottom,top):
        for r in (radius-halfwidth,radius+halfwidth):
            for i in range(4):
                th=angle+halfangle*(2*i/3-1)
                delta=chip*math.sin(i*1.8+angle*17)
                verts.append(((r+delta)*math.cos(th),(r+delta)*math.sin(th),z))
    faces=[]
    for i in range(3):
        faces.extend([(i+8,i+12,i+13,i+9),(i,i+1,i+5,i+4),(i,i+8,i+9,i+1),(i+4,i+5,i+13,i+12)])
    faces.extend([(0,4,12,8),(3,11,15,7)])
    return mesh(name,verts,faces,material)

def stroke(name,a,b,width,z,material):
    d=(Vector(b)-Vector(a)).normalized()
    s=Vector((-d.y,d.x))*width/2
    return mesh(name,[(*p,z) for p in [Vector(a)-s,Vector(b)-s,Vector(b)+s,Vector(a)+s]],[(0,1,2,3)],material)

def shard(theta,r,height,width,tilt):
    c=Vector((r*math.cos(theta),r*math.sin(theta)))
    verts=[]
    for z,factor,offset in ((.056,.95,0),(.13,1,0),(.056+height,.61,tilt)):
        for i in range(5):
            angle=i*math.tau/5+theta
            p=c+Vector((math.cos(angle),math.sin(angle)))*width*factor+Vector((math.cos(theta),math.sin(theta)))*offset
            verts.append((p.x,p.y,z))
    faces=[(0,4,3,2,1),(10,11,12,13,14)]
    for j in (0,5):
        faces.extend(tuple(j+x for x in (i,(i+1)%5,(i+1)%5+5,i+5)) for i in range(5))
    mesh('Resonance shard',verts,faces,gems)

def radial(r,a): return (r*math.cos(a),r*math.sin(a))
# Keep approach gates open at the four axis crossings. Major art pairs match
# after a half-turn; the decoration stays shallow and never asks for a collider.
for side in (0,math.pi):
    for arc in (.37,1.90):
        for i in range(6):
            a=side+arc+.115*i
            band('Weathered plinth segment',5.66,a,.052,.231,.008,.14,
                 (stone,oldstone,stone,basalt,stone,oldstone)[i],.022)
            band('Old bronze keyline',5.51,a,.039,.024,.13,.146,bronze)
            if i in (0,2,4):
                t=a+.012
                edge=radial(5.05,t); tip=radial(5.32,t)
                stroke('Inscribed conduit',edge,tip,.047,.071,aqua)
                stroke('Inscribed conduit',tip,radial(5.23,t+.035),.037,.071,aqua)
                stroke('Inscribed conduit',tip,radial(5.23,t-.035),.037,.071,aqua)
        for k in range(5):
            a=side+arc+.53+.063*k
            shard(a,5.90+.14*(k%2),(.29,.51,.35,.18,.28)[k],(.10,.19,.13,.08,.12)[k],.11)
        for i in range(5):
            a=side+arc+.15+.104*i
            band('Partly buried fragments',6.18,a,.032,.10+(i%2)*.04,.005,.085,basalt,.05)
# Bake into six material-batched meshes; preserves authored triangles, no decimation.
groups=[(material,[o for o in all_extra if o.data.materials[0]==material])
        for material in (basalt,stone,oldstone,bronze,aqua,gems)]
for material,group in groups:
    if not group: continue
    bpy.ops.object.select_all(action='DESELECT')
    for o in group: o.select_set(True)
    bpy.context.view_layer.objects.active=group[0]
    bpy.ops.object.join()
    group[0].name=material.name
extra=[o for o in bpy.context.scene.objects if o.type=='MESH']
bpy.ops.object.select_all(action='DESELECT')
for o in extra: o.select_set(True)
triangles=sum(len(p.vertices)-2 for o in extra for p in o.data.polygons)
bpy.ops.export_scene.gltf(filepath=str(out/'guardian_court_resonance.glb'),export_format='GLB',
                          use_selection=True,export_materials='EXPORT',export_animations=False)
print('COURT_GLTF',len(extra),triangles,flush=True)
if '--assets-only' in sys.argv: sys.exit()

terrain=import_glb(assets/'rubezh_v2/terrain.glb')
guardian=import_glb(assets/'rubezh_v2/guardian_sculpt.glb')
for side in (-1,1):
    for name,x,y,z,rot,sc in [('arch',6.7,-4.1,.02,.52+math.pi*side,.68),
            ('column',-6.2,-4.9,.04,.42*side,.78),('obelisk',5.35,4.85,.045,.4*side,.71)]:
        name={'arch':'ruin_arch_broken','column':'ruin_column_broken','obelisk':'ruin_obelisk_rune'}[name]
        import_glb(assets/'free_map_art'/f'{name}.glb',(x*side,y*side),z,rot,sc)
    for x,y,s in ((8.3,4,1.05),(9,6.0,1.18),(10.5,5.2,.85),(8.1,-4.0,1.0),(9.8,-2.6,1.27)):
        import_glb(assets/'rubezh_v2/pine.glb',(x*side,y*side),-.07,side*x,s)
for tower in world['towers']:
    if abs(tower['pos'][1]) != 12.5: continue
    import_glb(assets/'rubezh_v2'/f"tower_{'blue' if tower['team']==0 else 'red'}.glb",
               tuple(tower['pos']))
import_glb(repo/'assets/hero_models/ratibor/ratibor.glb',(.36,-4.3),.035,.64,1.25)
import_glb(repo/'assets/hero_models/iskra/iskra.glb',(-2.9,-.9),.035,.64,1.25)
import_glb(repo/'assets/hero_models/strizh/strizh.glb',(2.1,1.4),.035,-2.1,1.25)
scene=bpy.context.scene
scene.frame_set(1)
def aim(obj,at):
    obj.rotation_euler=(Vector(at)-obj.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,kind,loc,c,strength,size,target):
    data=bpy.data.lights.new(name,kind)
    data.color=c; data.energy=strength
    obj=bpy.data.objects.new(name,data);bpy.context.collection.objects.link(obj)
    obj.location=loc;aim(obj,target)
    if kind=='AREA': data.shape='DISK';data.size=size
    else: data.angle=size
    return obj
cam=bpy.data.cameras.new('Battle camera: 36 degree vertical')
camera=bpy.data.objects.new('Battle camera: 36 degree vertical',cam);bpy.context.collection.objects.link(camera)
camera.location=(.36,-4.3+1.38-13.7,14.52)
aim(camera,(.36,-4.3+1.38,.02))
cam.sensor_fit='VERTICAL';cam.angle=math.radians(36);scene.camera=camera
key=lamp('Clear dusk', 'SUN', (-7,-8,15),(.92,.96,1),2.2,.13,(0,0,0))
rim=lamp('Rim on the Guardian','AREA',(3,6,7),(.38,.80,1),1050,8,(0,0,0))
bounce=lamp('Warm lane bounce','AREA',(-6,-3,6),(1,.65,.40),560,8,(0,0,0))
scene.world.use_nodes=True
bg=scene.world.node_tree.nodes['Background']
bg.inputs['Color'].default_value=(.19,.27,.39,1)
bg.inputs['Strength'].default_value=.44
scene.render.engine='CYCLES'
scene.cycles.samples=64;scene.cycles.use_denoising=False;scene.cycles.adaptive_threshold=.06
scene.render.resolution_x=1024;scene.render.resolution_y=451
scene.render.resolution_percentage=100
scene.render.image_settings.file_format='PNG'
scene.view_settings.view_transform='AgX'
bpy.ops.wm.save_as_mainfile(filepath=str(out/'guardian_court_lookdev.blend'))
# A/B holds the same camera, lighting and original geometry; only the new art is toggled.
for enabled,label in ((False,'before'),(True,'after')):
    for obj in extra: obj.hide_render=not enabled
    scene.render.filepath=str(out/f'guardian_court_{label}.png')
    bpy.ops.render.render(write_still=True)
