"""Blender visual inspection of authored arena and original stage10 GLBs.
This is a geometry/layout preview, NOT a Unity frame or FPS test.
Run after prepare_content.py: blender -b -t 4 --python this.py -- repo outdir
"""
import bpy, math, json, pathlib, sys, random
from mathutils import Vector

REPO=pathlib.Path(sys.argv[sys.argv.index("--")+1])
OUT=pathlib.Path(sys.argv[sys.argv.index("--")+2]);OUT.mkdir(parents=True,exist_ok=True)
MAP=json.loads((REPO/"ports/unity/Art/Map/arena_three_lane.json").read_text())
ART=REPO/"ports/unity/Art/Map";OLD=REPO/"prototypes/ratibor_sandbox/assets"
TEXTURES=REPO/"ports/unity/Assets/Rubezh/Imported/ports/unity/Art/Map"
bpy.ops.object.select_all(action="SELECT");bpy.ops.object.delete(use_global=False)
TAU=math.tau
rng=random.Random(14032)
cache={}

def material(name,color,texture=None,rough=.84,uv_scale=.45,pbr=None):
    m=bpy.data.materials.new(name);m.use_nodes=True;m.diffuse_color=(*color,1)
    n=m.node_tree.nodes;p=n.get("Principled BSDF")
    p.inputs["Base Color"].default_value=(*color,1);p.inputs["Roughness"].default_value=rough
    if texture:
        tex=n.new("ShaderNodeTexImage");tex.image=bpy.data.images.load(str(TEXTURES/texture),check_existing=True)
        uv=n.new("ShaderNodeTexCoord");m.node_tree.links.new(uv.outputs["UV"],tex.inputs["Vector"])
        if pbr:
            detail=n.new("ShaderNodeTexImage");detail.image=bpy.data.images.load(str(TEXTURES/"PBR"/(pbr+"_base.png")),check_existing=True)
            m.node_tree.links.new(uv.outputs["UV"],detail.inputs["Vector"])
            blend=n.new("ShaderNodeMixRGB");blend.inputs[0].default_value=.84
            m.node_tree.links.new(tex.outputs["Color"],blend.inputs[1]);m.node_tree.links.new(detail.outputs["Color"],blend.inputs[2])
            normal=n.new("ShaderNodeTexImage");normal.image=bpy.data.images.load(str(TEXTURES/"PBR"/(pbr+"_normal.png")),check_existing=True)
            normal.image.colorspace_settings.name="Non-Color";m.node_tree.links.new(uv.outputs["UV"],normal.inputs["Vector"])
            nm=n.new("ShaderNodeNormalMap");nm.inputs["Strength"].default_value=.48
            m.node_tree.links.new(normal.outputs["Color"],nm.inputs["Color"]);m.node_tree.links.new(nm.outputs["Normal"],p.inputs["Normal"])
        else:blend=None
        mul=n.new("ShaderNodeMixRGB");mul.blend_type="MULTIPLY";mul.inputs[0].default_value=1
        mul.inputs[2].default_value=(*color,1);m.node_tree.links.new((blend if blend else tex).outputs["Color"],mul.inputs[1]);m.node_tree.links.new(mul.outputs[0],p.inputs["Base Color"])
    return m
grass=material("Original forest ground",(.70,.82,.59),"meadow.png",pbr="forest")
lane=material("Original sandstone paving",(.88,.85,.75),"sandstone.png",pbr="pavers")
trail=material("Compact jungle path",(.73,.65,.52),"sandstone.png")
stone=material("Original basalt",(.61,.65,.62),"basalt.png",pbr="moss")
edge=material("Stone edge and ashlar",(.28,.31,.29))
gold=material("Compass bronze",(.57,.40,.19),rough=.56)
colors={0:material("Blue faction inlay",(.13,.45,.68)),1:material("Red faction inlay",(.76,.19,.12)),
        "purple":material("Purple buff seal",(.50,.21,.76)),"orange":material("Orange buff seal",(.84,.38,.09)),
        "special":material("Special seal",(.12,.58,.47)),"small":material("Small seal",(.46,.59,.22)),
        "turtle":material("Turtle jade",(.22,.62,.56))}

def mesh(name,verts,faces,mat):
    data=bpy.data.meshes.new(name);data.from_pydata(verts,[],faces);data.update()
    uv=data.uv_layers.new(name="Ground world UV")
    for p in data.polygons:
        for i in p.loop_indices:
            v=data.vertices[data.loops[i].vertex_index].co;uv.data[i].uv=(v.x*.45,v.y*.45)
    o=bpy.data.objects.new(name,data);bpy.context.collection.objects.link(o);data.materials.append(mat);return o

def imported(file):
    if file in cache:return cache[file]
    before=set(bpy.data.objects);bpy.ops.import_scene.gltf(filepath=str(file))
    added=set(bpy.data.objects)-before
    coll=bpy.data.collections.new(file.stem+" geometry")
    for o in added:
        if o.type=="ARMATURE" and o.animation_data:
            for t in o.animation_data.nla_tracks:t.mute=True
        for c in list(o.users_collection):c.objects.unlink(o)
        coll.objects.link(o)
    cache[file]=coll;return coll

def inst(file,pos,scale=(1,1,1),yaw=0):
    if any(part in file.parts for part in ("Creatures","Heroes","Creeps","hero_models")):
        before=set(bpy.data.objects);bpy.ops.import_scene.gltf(filepath=str(file));added=set(bpy.data.objects)-before
        o=bpy.data.objects.new(file.stem,None);bpy.context.collection.objects.link(o)
        for obj in added:
            if obj.type=="ARMATURE" and obj.animation_data:
                for t in obj.animation_data.nla_tracks:t.mute=True
            if obj.parent not in added:obj.parent=o
        o.location=pos;o.scale=scale;o.rotation_euler.z=yaw;return o
    c=imported(file);o=bpy.data.objects.new(file.stem,None);o.instance_type="COLLECTION";o.instance_collection=c
    o.location=pos;o.scale=scale;o.rotation_euler.z=yaw;bpy.context.collection.objects.link(o)
    return o

def ribbon(name,points,width,z,mat):
    pts=[Vector(p) for p in points]; left=[];right=[]
    for i,at in enumerate(pts):
        before=(at-pts[i-1]).normalized() if i else (pts[1]-at).normalized()
        after=(pts[i+1]-at).normalized() if i<len(pts)-1 else before
        pn=lambda v:Vector((-v.y,v.x))
        m=(pn(before)+pn(after)).normalized();s=width*.5/max(.55,m.dot(pn(after)))
        l=at+m*s;r=at-m*s;left.append((l.x,l.y,z));right.append((r.x,r.y,z))
    verts=[p for pair in zip(left,right) for p in pair]
    faces=[(2*i,2*i+1,2*i+3,2*i+2) for i in range(len(pts)-1)]
    mesh(name,verts,faces,mat)

def disk(name,xy,r,z,mat):
    verts=[(xy[0],xy[1],z)]+[(xy[0]+r*math.cos(TAU*i/48),xy[1]+r*math.sin(TAU*i/48),z) for i in range(48)]
    mesh(name,verts,[(0,i+1,(i+1)%48+1) for i in range(48)],mat)

def arc(name,xy,r,w,z,mat,a=0,b=TAU,n=48):
    vs=[]
    for i in range(n+1):
        t=a+(b-a)*i/n
        for radius in (r-w*.5,r+w*.5):
            vs.append((xy[0]+radius*math.cos(t),xy[1]+radius*math.sin(t),z))
    mesh(name,vs,[(2*i,2*i+1,2*i+3,2*i+2) for i in range(n)],mat)

h=MAP["half_width"]+7
mesh("Flat playable meadow",[(-h,-h,-.12),(h,-h,-.12),(h,h,-.12),(-h,h,-.12)],[(0,1,2,3)],grass)
for r in MAP["routes"]:
    points=[(p["x"],p["y"]) for p in r["points"]];ribbon(r["id"],points,r["width"],-.04,lane)
    # Flat edge bands approximate the editor's masonry detail.
    for sign in (-1,1):
        edgepts=[]
        for i,p in enumerate(points):
            a=Vector(points[max(0,i-1)]);b=Vector(points[min(i+1,len(points)-1)])
            d=(b-a).normalized();p=Vector(p)+Vector((-d.y,d.x))*(r["width"]*.5-.20)*sign
            edgepts.append(tuple(p))
        ribbon(r["id"]+" edge",edgepts,.09,-.029,edge)
for p in MAP["side_paths"]:ribbon(p["id"],p["points"],p["width"],-.062,trail)
for team in (0,1):
    sign=-1 if team==0 else 1;name="blue" if team==0 else "red";center=(sign*MAP["core_x"],sign*MAP["core_z"])
    disk(name+" base",center,4.7,.005,stone)
    arc("fountain",center,4.5,.10,.025,colors[team])
    arc("core seal",center,2.16,.12,.026,gold)
    for i in range(24):
        a=TAU*i/24
        arc("outer stone mosaic",center,4.18,.40,.014,edge,a+.013,a+.249,3)
        arc("inner faction mosaic",center,2.665,.33,.014,colors[team],a+.016,a+.247,3)
    for i in range(12):
        a=TAU*i/12;arc("base seal",center,3.765,.13,.025,gold,a+.08,a+.43,3)
    inst(ART/"Architecture"/f"core_{name}.glb",(*center,-.035),(MAP["core_radius"],MAP["core_radius"],1))
    x=MAP["half_width"]+2.45
    for px,py,height,yaw in ((x,x,1,45),(x,x-5,.72,90),(x-5,x,.72,0)):
        inst(ART/"Architecture"/f"bastion_{name}.glb",(sign*px,sign*py,-.035),(1.9,1.9,height),math.radians(yaw+(180 if team else 0)))
for t in MAP["towers"]:
    f="tower_blue.glb" if t["team"]==0 else "tower_red.glb"
    inst(ART/"Architecture"/f,(*t["pos"],-.035),(t["radius"],t["radius"],1))
for s in MAP["stones"]:
    key="purple" if s["kind"]=="heal" else "orange"
    inst(ART/"Architecture"/f"shrine_{key}.glb",(*s["pos"],-.035),(s["radius"],s["radius"],1))
for i,site in enumerate(MAP["side_camps"]["sites"]):
    center=site["center"];reward=site["reward"];r=2.75 if reward in ("purple","orange") else 1.75
    disk("camp ground",center,r,-.025,trail)
    for j in range(8):
        a=TAU*j/8
        arc("camp seal",center,r-.14,.16,-.011,colors[reward],a+.08,a+.65,4)
    for p in site["members"]:
        inst(ART/"Creatures"/f"camp_{reward}.glb",(*p,.1),(1,1,1),rng.uniform(0,TAU))
for i,o in enumerate(MAP["obstacles"]):
    p=o["pos"];r=o["radius"];disk("collision-matched rock foot",p,r,.07,edge)
    # Representative vertical natural stone relief from authored radius,
    # matching the editor's MatchedIsland envelope.
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2,radius=1,location=(*p,.45))
    rock=bpy.context.object;rock.scale=(r*.88,r*.88,.8+(i%3)*.10);rock.data.materials.append(stone)
    typ="oak" if i%2==0 else "amber";yaw=rng.uniform(0,TAU)
    for part in ("wood","leaf"):inst(ART/"Foliage"/f"arena_{typ}_{part}.glb",(*p,.33),(.72,.72,.72),yaw)
for b in MAP["brushes"]:
    for part in ("wood","leaf"):
        inst(ART/"Foliage"/f"arena_brush_{part}.glb",(*b["pos"],-.1),(*b["radii"],1.05),math.pi)
for sign in (-1,1):
    for i in range(20):
        x=sign*(MAP["half_width"]+2.2+rng.random()*2.1);y=-35+i*3.65
        typ=("oak_near","pine_near","amber_near")[i%3];s=.82+rng.random()*.43;yaw=rng.uniform(0,TAU)
        if abs(y)>22.9 and abs(x)>27:continue
        for part in ("wood","leaf"):inst(OLD/"rubezh_forest"/f"{typ}_{part}.glb",(x,y,0),(s,s,s),yaw)
    for i in range(11):
        x=-22+i*4.4;y=sign*(MAP["half_length"]+1.6+rng.random()*1.6)
        typ=("oak_near","pine_near","amber_near")[(i+1)%3];s=.95+rng.random()*.29;yaw=rng.uniform(0,TAU)
        if abs(x)>22 and abs(y)>27:continue
        for part in ("wood","leaf"):inst(OLD/"rubezh_forest"/f"{typ}_{part}.glb",(x,y,0),(s,s,s),yaw)
boss=MAP["strazh"]["pos"];disk("Guardian court",boss,4,-.016,stone)
inst(OLD/"rubezh_v2/guardian_sculpt.glb",(*boss,0))
for i in range(12):
    a=TAU*i/12;arc("Guardian court seal",boss,3.93,.12,.001,gold,a+.04,a+.40,4)
inst(ART/"Court/guardian_court_resonance.glb",(*boss,0),(.58,.58,.58))
sites=MAP["spirit_sites"];center=((sites[0][0]+sites[1][0])*.5,(sites[0][1]+sites[1][1])*.5)
disk("Turtle court",center,3.8,-.016,stone)
for p in sites:arc("Turtle site seal",p,1.065,.09,.001,colors["turtle"],n=30)
inst(ART/"Creatures/turtle.glb",(*sites[0],.1))
# Two original heroes and wave models give a real asset-scale visual comparison.
for hero,pos,yaw in (("granit",(-2,-1),.6),("iskra",(-3,-2),.6),("ratibor",(2,1),3.7),("strizh",(3,2),3.7)):
    file=REPO/"ports/unity/Art/Heroes"/hero/(hero+".glb")
    inst(file,(*pos,.02),(1.25,1.25,1.25),yaw)
for team,sign in (("blue",-1),("red",1)):
    for i in range(3):
        inst(REPO/"ports/unity/Art/Creeps"/f"creep_{team}.glb",(sign*(2.5+i*.8),sign*(3.2+i*.8),.02),(.78,.78,.78),0 if sign<0 else math.pi)
scene=bpy.context.scene
bpy.ops.object.light_add(type="SUN",location=(-9,-13,20));sun=bpy.context.object;sun.rotation_euler=(Vector((0,0,0))-sun.location).to_track_quat("-Z","Y").to_euler()
sun.data.energy=2.1;sun.data.color=(1,.91,.78);sun.data.angle=math.radians(9)
scene.world.color=(.20,.25,.27)
bpy.ops.object.camera_add();cam=bpy.context.object;scene.camera=cam
scene.render.engine="CYCLES";scene.cycles.samples=16;scene.cycles.use_denoising=False
scene.render.resolution_percentage=100;scene.view_settings.view_transform="AgX"
def render(name,position,target,ortho=None):
    cam.location=position;cam.rotation_euler=(Vector(target)-cam.location).to_track_quat("-Z","Y").to_euler()
    if ortho is not None:cam.data.type="ORTHO";cam.data.ortho_scale=ortho;scene.render.resolution_x=1400;scene.render.resolution_y=1180
    else:cam.data.type="PERSP";cam.data.lens=55;cam.data.angle=math.radians(36);scene.render.resolution_x=1200;scene.render.resolution_y=675
    scene.render.filepath=str(OUT/(name+".png"));bpy.ops.render.render(write_still=True)
render("map_full",(0,-45,60),(0,0,0),70)
render("blue_base",(-20.65,-35.65,16.4),(-20.65,-20.65,0))
render("jungle",(-14,-20,16.4),(-14,-5,0))
render("mid",(0,-15,16.4),(0,0,0))
print("ARENA_ART_PREVIEW_READY",len(cache),"original asset types")
