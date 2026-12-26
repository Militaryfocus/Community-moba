"""Original Rubezh architecture; Blender 4.x, no outside models/textures.
Run blender -b -t 4 --python-exit-code 1 --python this.py -- <output-dir>.
XY normalized to collision radius 1; Z in authored metres.
"""
import bpy
import math
import json
import pathlib
import sys
from mathutils import Vector

OUT = pathlib.Path(sys.argv[sys.argv.index("--") + 1])
OUT.mkdir(parents=True, exist_ok=True)
TAU = math.tau
PALETTES = {
    "blue": ((.23,.43,.50), (.028,.46,.70), (.30,.81,.95)),
    "red": ((.46,.27,.25), (.77,.075,.035), (1.0,.48,.18)),
    "purple": ((.33,.22,.46), (.42,.09,.79), (.76,.43,1)),
    "orange": ((.49,.28,.09), (.85,.24,.028), (1,.67,.19)),
}

def reset():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for data in list(bpy.data.meshes):
        if data.users == 0: bpy.data.meshes.remove(data)

def mat(name, rgb, roughness, metallic=0, emission=0):
    m=bpy.data.materials.new(name)
    m.diffuse_color=(*rgb,1)
    m.use_nodes=True
    p=m.node_tree.nodes.get("Principled BSDF")
    p.inputs["Base Color"].default_value=(*rgb,1)
    p.inputs["Roughness"].default_value=roughness
    p.inputs["Metallic"].default_value=metallic
    if emission:
        p.inputs["Emission Color"].default_value=(*rgb,1)
        p.inputs["Emission Strength"].default_value=emission
    return m

def mesh(name, vs, fs, material):
    data=bpy.data.meshes.new(name)
    data.from_pydata(vs,[],fs);data.update()
    obj=bpy.data.objects.new(name,data);bpy.context.collection.objects.link(obj)
    data.materials.append(material)
    return obj

def profile(name, rings, sides, material, center=(0,0), phase=0):
    # Convex beveled profiles with capped top and bottom; exact outer ring.
    vs=[(center[0]+r*math.cos(phase+i*TAU/sides),center[1]+r*math.sin(phase+i*TAU/sides),z)
        for z,r in rings for i in range(sides)]
    fs=[tuple(reversed(range(sides)))]
    for j in range(len(rings)-1):
        for i in range(sides):
            k=(i+1)%sides
            fs.append((j*sides+i,j*sides+k,(j+1)*sides+k,(j+1)*sides+i))
    fs.append(tuple((len(rings)-1)*sides+i for i in range(sides)))
    return mesh(name,vs,fs,material)

def block(name, angle, r0,r1, width0,width1,z0,z1,material):
    # Oriented beveled stone bracket/pillar, all dimensions local to an exact radius.
    ca,sa=math.cos(angle),math.sin(angle)
    pts=[]
    for z, inset in ((z0,0),(z1,0)):
        for r,w in ((r0,-width0),(r1,-width1),(r1,width1),(r0,width0)):
            pts.append((r*ca-w*sa,r*sa+w*ca,z))
    faces=[(3,2,1,0),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)]
    return mesh(name,pts,faces,material)

def voussoir(name, angle, span, r0,r1,z0,z1,material):
    # Individually beveled voussoir with staggered mortar gap. Actual
    # relief depth, not a texture drawn on a smooth cylinder.
    verts=[]
    for z,outer in ((z0,r1-.016),(z0+.025,r1),(z1-.025,r1),(z1,r1-.016)):
        for r in (r0,outer):
            for i in range(4):
                t=angle+span*(i/3-.5)
                verts.append((r*math.cos(t),r*math.sin(t),z))
    faces=[]
    for j in range(3):
        q=j*8
        for i in range(3):
            faces.extend(((q+i,q+8+i,q+8+i+1,q+i+1),
                (q+4+i,q+4+i+1,q+12+i+1,q+12+i)))
        faces.extend(((q,q+4,q+12,q+8),(q+3,q+11,q+15,q+7)))
    for i in range(3):
        faces.extend(((i,i+1,i+5,i+4),(24+i,28+i,29+i,25+i)))
    return mesh(name,verts,faces,material)

def stone_seams(material, z, radius):
    # Separate cut joints and inset stone bands, not painted fake height.
    for i in range(16):
        a=(i+.5)*TAU/16
        block("Inset joint",a,radius-.019,radius+.002,.010,.010,z,z+.065,material)

def crystal(name, center, rings, sides, material):
    x,y,z=center
    return profile(name,[(z+h,r) for h,r in rings],sides,material,(x,y),math.pi/6)

def build(kind,team):
    reset()
    accent,gem,edge=PALETTES[team]
    stone=mat("Rubezh | pale carved limestone",(.36,.40,.37),.79)
    dark=mat("Rubezh | basalt joints",(.085,.12,.13),.86)
    bronze=mat("Rubezh | aged chased brass",(.48,.27,.097),.55,.65)
    enamel=mat("Rubezh | faction enamel",accent,.68,.12)
    quartz=mat("Rubezh | faction crystal",gem,.31,.14,.42)
    light=mat("Rubezh | narrow luminous inlay",edge,.45,.12,.65)
    # Continuous footprint at the exact authoritative radius.
    profile("Ground-contact ashlar",[(0,1),(.055,1),(.105,.955)],32,dark)
    profile("Beveled foundation",[(.105,.955),(.135,.955),(.25,.84),(.28,.83)],24,stone)
    profile("Bronze plinth seal",[(.28,.84),(.32,.84),(.345,.79)],24,bronze)
    stone_seams(dark,.14,.9)
    if kind=="tower":
        profile("Carved octagonal shaft",[(.34,.62),(.44,.67),(.52,.56),(1.54,.41),(1.73,.46),(1.84,.58)],12,dark)
        # Three staggered rows of close-cut masonry, tapered toward the capital.
        for row,(bottom,top,r) in enumerate(((.52,.87,.565),(.88,1.22,.522),(1.23,1.55,.47))):
            for i in range(10):
                a=(i+.5*(row%2))*TAU/10
                voussoir("Masonry shaft stone",a,TAU/10-.037,r-.10,r,bottom,top,stone)
        for i in range(6):
            a=i*TAU/6
            block("Buttress foot",a,.43,.83,.10,.118,.24,.45,dark)
            block("Sloped-cut buttress",a,.41,.682,.086,.097,.45,1.08,stone)
            block("Brass stile",a,.57,.60,.031,.027,1.06,1.34,bronze)
            block("Faction enamel recessed shield",a,.42,.49,.11,.07,.63,1.28,enamel)
            block("Inlaid rune",a,.487,.499,.023,.023,.84,1.13,light)
            block("Bronze inset rune frame",a,.501,.515,.052,.045,.81,.855,bronze)
            block("Bronze inset rune crown",a,.501,.515,.052,.045,1.115,1.16,bronze)
            block("Carved shoulder",a,.42,.55,.095,.075,1.30,1.43,stone)
        profile("Recessed capital",[(1.72,.46),(1.78,.57),(1.90,.69),(1.96,.68)],16,dark)
        profile("Chased copper crown",[(1.96,.68),(2.01,.70),(2.10,.59),(2.13,.53)],16,bronze)
        for i in range(6):
            a=(i+.5)*TAU/6
            block("Crown prong",a,.49,.67,.064,.073,2.06,2.30,stone)
            block("Crown gold tip",a,.52,.62,.045,.045,2.30,2.37,bronze)
        crystal("Faceted levitating focal crystal",(0,0,2.07),[(0,.11),(.22,.37),(.53,.30),(.89,.008)],6,quartz)
        crystal("Cut bright quartz tip",(0,0,2.60),[(0,.12),(.28,.034),(.36,.002)],6,light)
    elif kind=="core":
        profile("Core stepped octagonal dais",[(.34,.76),(.40,.81),(.52,.75),(.57,.67)],16,dark)
        for i in range(12):
            voussoir("Core compass ashlar",i*TAU/12,TAU/12-.025,.66,.80,.35,.55,stone)
        profile("Core compass inlay",[(.57,.67),(.62,.67),(.65,.61)],16,bronze)
        profile("Core sunken bowl",[(.65,.53),(.71,.61),(.89,.44),(1.00,.31)],12,dark)
        for i in range(4):
            a=(i+.5)*TAU/4
            block("Core carved gate pier",a,.56,.85,.105,.115,.32,1.14,stone)
            block("Core vertical enamel",a,.773,.82,.057,.052,.48,1.08,enamel)
            for z in (.52,.75,.98):
                block("Core brass key",a,.81,.85,.042,.044,z,z+.034,bronze)
            block("Core pier fillet",a,.66,.855,.09,.08,.37,.45,dark)
            block("Core shoulder bronze",a,.55,.81,.12,.095,1.14,1.24,bronze)
            block("Core inward crown",a,.45,.62,.065,.075,1.24,1.64,stone)
            block("Core crown jewel",a,.48,.57,.041,.045,1.64,1.75,light)
        crystal("Stronghold main crystal",(0,0,1.1),[(0,.13),(.36,.45),(.95,.50),(1.48,.29),(1.74,.005)],8,quartz)
        crystal("Stronghold crown glint",(0,0,2.38),[(0,.09),(.30,.044),(.46,.005)],8,light)
        for i in range(4):
            a=i*TAU/4
            crystal("Floating shard",(.48*math.cos(a),.48*math.sin(a),1.05),[(0,.03),(.24,.14),(.52,.02)],5,quartz)
    elif kind=="shrine":
        # Capturable buff site stone, not monster. Physically matches the
        # exact pre-existing map obstacle; purple and orange are distinct.
        profile("Sunken runestone dais",[(.345,.70),(.40,.74),(.50,.59),(.55,.53)],16,stone)
        for i in range(8):
            a=i*TAU/8
            voussoir("Broken shrine ashlar",a,TAU/8-.05,.55,.72,.36,.52,dark if i%2 else stone)
            block("Emblem bronze key",a,.62,.75,.035,.038,.52,.57,bronze)
        for i in range(3):
            a=i*TAU/3+.15
            block("Shrine crown finger",a,.29,.55,.08,.105,.50,.92,stone)
            block("Glow seam",a,.54,.56,.035,.036,.65,.90,enamel)
        crystal("Charged shrine crystal",(0,0,.49),[(0,.13),(.23,.36),(.53,.27),(.92,.008)],6,quartz)
        crystal("Shrine tip",(0,0,1.14),[(0,.07),(.19,.012),(.27,.003)],6,light)
    elif kind=="bastion":
        # Exterior base architecture: stone arch and two surrounding crenels.
        # This structure never enters the playable rectangle.
        for x in (-.43,.43):
            profile("Gate side pier",[(.345,.32),(.40,.34),(.55,.27),(1.70,.22),(1.85,.29)],
                    8,stone,(x,0))
            profile("Gate pier metal collar",[(1.85,.29),(1.91,.29),(2.02,.24)],8,bronze,(x,0))
            profile("Gate tower crown",[(2.02,.24),(2.08,.30),(2.28,.27),(2.31,.24)],8,dark,(x,0))
            for i in range(4):
                a=i*TAU/4
                # Four stone teeth on each original gate tower.
                profile("Crenel",[(2.31,.075),(2.48,.06)],4,stone,(x+math.cos(a)*.18,math.sin(a)*.18),math.pi/4)
            crystal("Gate crown signal",(x,0,2.25),[(0,.07),(.15,.16),(.38,.01)],6,quartz)
            crystal("Gate luminous tip",(x,0,2.55),[(0,.04),(.08,.001)],5,light)
            for i in range(4):
                a=i*TAU/4
                profile("Enamel pier niche",[(.72,.055),(1.26,.055),(1.42,.03)],4,enamel,(x+math.cos(a)*.23,math.sin(a)*.23))
        # Radial segments form actual voussoirs across the top of the arch,
        # spanning X around the raised center, thickness along Y.
        for j in range(9):
            a0=math.pi*j/9+.018;a1=math.pi*(j+1)/9-.018
            verts=[(r*math.cos(a),y,1.05+r*math.sin(a)) for y in (-.21,.21)
                   for r in (.29,.47) for a in (a0,a1)]
            mesh("Gate carved arch segment",verts,[(0,1,3,2),(4,6,7,5),(0,4,5,1),(2,3,7,6),(0,2,6,4),(1,5,7,3)],
                 stone if j%2 else dark)
        block("Faction banner seal",math.pi/2,.18,.23,.11,.11,1.52,1.65,enamel)
    # Join by material: six static meshes at most, no bones, no animation.
    objects=[o for o in bpy.context.scene.objects if o.type=="MESH"]
    for material in (stone,dark,bronze,enamel,quartz,light):
        group=[o for o in bpy.context.scene.objects if o.type=="MESH" and o.data.materials and o.data.materials[0]==material]
        if not group:continue
        bpy.ops.object.select_all(action="DESELECT")
        for o in group:o.select_set(True)
        bpy.context.view_layer.objects.active=group[0];bpy.ops.object.join()
        group[0].name=f"{kind}_{team} | {material.name.split('|')[-1].strip()}"
        bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
    objects=[o for o in bpy.context.scene.objects if o.type=="MESH"]
    verts=[o.matrix_world@v.co for o in objects for v in o.data.vertices]
    radius=max(math.hypot(v.x,v.y) for v in verts)
    height=max(v.z for v in verts)
    tris=sum(sum(len(p.vertices)-2 for p in o.data.polygons) for o in objects)
    assert abs(radius-1)<.00001 and min(v.z for v in verts)>=-.00001 and height<=3.10
    assert tris<=4000 and len(objects)<=6,(kind,team,tris,len(objects))
    bpy.ops.object.select_all(action="SELECT")
    path=OUT/f"{kind}_{team}.glb"
    bpy.ops.export_scene.gltf(filepath=str(path),export_format="GLB",use_selection=True,export_yup=True,export_animations=False)
    return {"file":path.name,"triangles":tris,"radial_extent":round(radius,6),"height":round(height,5),"meshes":len(objects)}

rows=[build(kind,side) for kind in ("tower","core","bastion") for side in ("blue","red")]
rows.extend(build("shrine",side) for side in ("purple","orange"))
(OUT/"architecture.json").write_text(json.dumps(rows,indent=2)+"\n")
print("ARENA_ARCHITECTURE_OK",json.dumps(rows))
