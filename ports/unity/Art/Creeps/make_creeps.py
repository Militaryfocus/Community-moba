"""Original Arena Rubezha lane infantry | Run: blender -b -t 4 --python make_creeps.py."""
from pathlib import Path
import math
import bpy
from mathutils import Vector

OUT = Path(__file__).resolve().parent
PARTS = []
B = {}
R = math.radians

def material(name, color, metallic=0, rough=.48):
    m = bpy.data.materials.new(name)
    m.diffuse_color = (*color, 1)
    m.use_nodes = True
    p = m.node_tree.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value = (*color, 1)
    p.inputs['Metallic'].default_value = metallic
    p.inputs['Roughness'].default_value = rough
    return m

def fit(obj, name, mat, bone, bevel=0):
    obj.name = name
    obj.data.materials.append(mat)
    if bevel:
        b = obj.modifiers.new('Forged edges', 'BEVEL')
        b.width = bevel
        b.segments = 2
        n = obj.modifiers.new('Weighted normals', 'WEIGHTED_NORMAL')
        n.keep_sharp = True
    if bone:
        g = obj.vertex_groups.new(name=bone)
        g.add(list(range(len(obj.data.vertices))), 1.0, 'REPLACE')
        PARTS.append(obj)
    return obj

def oval(name, loc, s, mat, bone, rings=6, sides=12):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=sides, ring_count=rings, location=loc)
    ob = bpy.context.object
    ob.scale = s
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    for p in ob.data.polygons: p.use_smooth = True
    return fit(ob, name, mat, bone)

def tube(name, a, b, r1, r2, mat, bone, sides=10, bevel=.006):
    a,b = Vector(a),Vector(b)
    v=b-a
    bpy.ops.mesh.primitive_cone_add(vertices=sides,radius1=r1,radius2=r2,depth=v.length,location=(a+b)/2)
    ob=bpy.context.object
    ob.rotation_euler=v.to_track_quat('Z','Y').to_euler()
    return fit(ob,name,mat,bone,bevel)

def plate(name, xy, center, thickness, mat, bone, bevel=.012):
    x,y,z=center
    n=len(xy)
    v=[(u+x,y+d,w+z) for d in (-thickness*.5,thickness*.5) for u,w in xy]
    f=[tuple(range(n-1,-1,-1)),tuple(range(n,n*2))]
    f += [(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)]
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata(v,[],f)
    mesh.update()
    ob=bpy.data.objects.new(name,mesh)
    bpy.context.collection.objects.link(ob)
    return fit(ob,name,mat,bone,bevel)

def bone(name,a,b,parent=None):
    e=bpy.context.object.data.edit_bones.new(name); e.head=a;e.tail=b
    if parent: e.parent=bpy.context.object.data.edit_bones[parent]

def soldier(red):
    PARTS.clear()
    bpy.ops.object.select_all(action='DESELECT')
    bpy.ops.object.armature_add(enter_editmode=True, location=(0,0,0))
    arm=bpy.context.object
    arm.name='Red_Druzhinnik' if red else 'Blue_Watchman'
    arm.data.edit_bones.remove(arm.data.edit_bones[0])
    bone('Root',(0,0,0),(0,0,.25))
    bone('Chest',(0,0,.57),(0,0,1.1),'Root')
    bone('Head',(0,0,1.11),(0,0,1.43),'Chest')
    for s,k in ((-1,'L'),(1,'R')):
        bone('Arm.'+k,(s*.245,0,1.0),(s*.38,-.045,.76),'Chest')
        bone('Leg.'+k,(s*.112,0,.57),(s*.143,0,.29),'Root')
        bone('Shin.'+k,(s*.143,0,.29),(s*.16,-.02,.08),'Leg.'+k)
    bpy.ops.object.mode_set(mode='OBJECT')
    # Front is -Y in Blender (+Z after glTF Y-up export).
    dyed=material('Oxblood wool' if red else 'Deep indigo wool',(.32,.021,.027) if red else (.021,.105,.27),rough=.76)
    edge=material('Vermilion enamel' if red else 'Glacier enamel',(.69,.065,.044) if red else (.035,.35,.60),.32)
    lining=material('Undyed wool',(.41,.33,.23),rough=.90)
    leather=material('Charred leather',(.052,.026,.016),rough=.72)
    metal=material('Blackened steel' if red else 'Frosted steel',(.17,.18,.20) if red else (.28,.36,.44),.76,.32)
    trim=material('Hammered bronze' if red else 'Warm tin inlay',(.54,.22,.059) if red else (.53,.46,.31),.71,.31)
    skin=material('Warm skin',(.43,.23,.139),rough=.77)
    dark=material('Visor shadow',(.018,.014,.013),rough=.70)
    for s,k in ((-1,'L'),(1,'R')):
        leg,shin='Leg.'+k,'Shin.'+k
        tube('Quilted breeches',(s*.115,0,.56),(s*.145,0,.28),.10,.065,dyed,leg)
        oval('Knee cap',(s*.145,-.057,.30),(.085,.074,.08),metal,shin)
        tube('Boot leather',(s*.16,-.008,.08),(s*.145,0,.275),.079,.07,leather,shin)
        tube('Bronze boot ring',(s*.156,-.009,.12),(s*.155,-.007,.145),.081,.080,trim,shin,10,.002)
        oval('Boot toe',(s*.16,-.063,.073),(.093,.143,.072),leather,shin)
        part='Arm.'+k
        tube('Dyed sleeve',(s*.225,0,1.017),(s*.34,-.03,.82),.114,.073,dyed,part)
        oval('Lamellar shoulder',(s*.267,.008,1.015),(.135,.139,.105),metal,part)
        for j in range(3):
            oval('Shoulder panel',(s*(.30+j*.016),-.065,.99-j*.031),(.093,.060,.038),trim if j==0 else metal,part,4,8)
        tube('Bracer',(s*.34,-.03,.83),(s*.389,-.096,.705),.074,.062,leather,part)
        oval('Guard cuff',(s*.388,-.091,.73),(.073,.073,.047),metal,part)
        oval('Glove',(s*.404,-.114,.691),(.059,.069,.061),leather,part)
    oval('Padded cuirass',(0,.016,.857),(.258,.144,.271),dyed,'Chest',8,14)
    oval('Hip wrap',(0,.014,.583),(.227,.130,.105),dyed,'Root',5,12)
    for side in (-1,1):
        kite=[(-.082,.04),(.082,.04),(.065,-.127),(0,-.153),(-.074,-.105)]
        plate('Split coat skirt',kite,(side*.102,-.106,.554),.027,edge,'Root',.008)
        plate('Quilted back flap',kite,(side*.102,.111,.561),.026,dyed,'Root',.008)
    for row in range(4):
        for col in range(-2,3):
            x=col*.073
            y=-.123+.027*abs(col)/2
            tile=[(-.035,.027),(.035,.027),(.034,-.026),(0,-.037),(-.034,-.026)]
            plate('Overlapping lamella',tile,(x,y,.975-row*.060),.026,metal,'Chest',.006)
            oval('Lamella rivet',(x,y-.019,.979-row*.060),(.010,.008,.010),trim,'Chest',4,8)
    oval('Belt',(0,.004,.646),(.241,.143,.041),leather,'Root',5,12)
    plate('Belt clasp',[(-.047,.031),(.047,.031),(.047,-.031),(-.047,-.031)],(0,-.143,.641),.020,trim,'Root')
    oval('Wool collar',(0,-.004,1.09),(.144,.126,.068),lining,'Head')
    oval('Face',(0,-.034,1.221),(.119,.100,.133),skin,'Head',7,12)
    oval('Brow shadow',(0,-.117,1.257),(.112,.034,.033),dark,'Head',5,12)
    oval('Helm bowl',(0,.008,1.311),(.163,.151,.142),metal,'Head',8,14)
    tube('Helmet rim',(0,0,1.259),(0,0,1.278),.162,.166,trim,'Head',14,.004)
    plate('Nose guard',[(-.020,.067),(.020,.067),(.015,-.055),(0,-.076),(-.014,-.055)],(0,-.152,1.258),.023,trim,'Head',.005)
    for s in (-1,1):
        plate('Cheek lamella', [(-.038,.052),(.044,.045),(.032,-.041),(-.022,-.067)],
              (s*.115,-.080,1.206),.030,metal,'Head',.008)
    if red:
        plate('Red crest',[(-.087,-.050),(-.052,.05),(0,.133),(.062,.04),(.086,-.060)],(0,.006,1.454),.091,edge,'Head')
        # Broad angular shield and compact bearded hatchet.
        shield=[(-.185,.14),(-.117,.236),(.105,.236),(.18,.151),(.156,-.119),(0,-.239),(-.153,-.119)]
        plate('Shield bronze rim',shield,(-.405,-.177,.765),.062,trim,'Arm.L',.020)
        plate('Shield oxblood face',[(x*.89,z*.89) for x,z in shield],(-.405,-.216,.765),.030,edge,'Arm.L',.012)
        for x in (-.10,.10):
            plate('Shield border inlay', [(-.011,.095),(.015,.095),(.011,-.095),(-.011,-.095)],(-.405+x,-.238,.773),.009,metal,'Arm.L',.003)
        tube('Ash hatchet handle',(.410,-.117,.525),(.421,-.135,1.145),.025,.030,leather,'Arm.R')
        axe=[(-.058,.10),(.036,.122),(.173,.084),(.196,.017),(.182,-.104),(.109,-.081),(.068,-.034),(-.044,-.029)]
        plate('Bearded hatchet',axe,(.421,-.145,1.103),.043,metal,'Arm.R')
        plate('Hatchet edge',[(.173,.083),(.190,.073),(.207,.018),(.19,-.107),(.171,-.104)],(.421,-.145,1.103),.035,trim,'Arm.R',.003)
    else:
        tube('Pointed helm crown',(0,.006,1.363),(0,.022,1.525),.119,.035,metal,'Head',12)
        oval('Blue wool knot',(0,.03,1.528),(.046,.060,.048),edge,'Head')
        shield=[(.195*math.cos(2*math.pi*i/16),.195*math.sin(2*math.pi*i/16)) for i in range(16)]
        plate('Round shield rim',shield,(-.403,-.175,.760),.055,trim,'Arm.L')
        plate('Round shield face',[(x*.88,z*.88) for x,z in shield],(-.403,-.209,.760),.026,edge,'Arm.L')
        for s in (-1,1):
            plate('Quartered shield inlay',[(-.022,.101),(.009,.117),(.031,-.094),(-.003,-.115)],
                  (-.403+s*.063,-.225,.762),.010,metal,'Arm.L',.004)
        tube('Ash spear shaft',(.409,-.115,.28),(.409,-.115,1.43),.022,.023,leather,'Arm.R')
        plate('Leaf spear head',[(0,.126),(.056,.013),(.037,-.058),(0,-.075),(-.037,-.058),(-.056,.013)],
              (.409,-.115,1.477),.026,metal,'Arm.R',.005)
        tube('Spear ferrule',(.409,-.115,1.382),(.409,-.115,1.434),.028,.028,trim,'Arm.R',bevel=.004)
    oval('Shield boss',(-.405,-.240,.764),(.066,.033,.066),metal,'Arm.L',6,10)
    for i in range(8):
        a=i*math.tau/8
        oval('Shield nail',(-.404+.133*math.cos(a),-.237,.763+.145*math.sin(a)),(.012,.009,.012),trim,'Arm.L',4,8)
    # Apply armor bevels and join before skinning. Every piece retains its bone weights.
    for ob in PARTS:
        bpy.context.view_layer.objects.active=ob
        for mod in list(ob.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in PARTS: ob.select_set(True)
    mesh=PARTS[0]; bpy.context.view_layer.objects.active=mesh; bpy.ops.object.join()
    mesh.name=arm.name+'_Armor'
    mesh.parent=arm
    mod=mesh.modifiers.new('Infantry rig','ARMATURE');mod.object=arm
    for p in arm.pose.bones: p.rotation_mode='XYZ'
    scene=bpy.context.scene
    scene.render.fps=30
    anim=arm.animation_data_create()
    def clip(name, keys):
        act=bpy.data.actions.new(name)
        anim.action=act
        for frame, body in keys:
            for p in arm.pose.bones:
                turn, loc=body.get(p.name,((0,0,0),(0,0,0)))
                p.rotation_euler=tuple(R(v) for v in turn)
                p.location=loc
                p.keyframe_insert('rotation_euler',frame=frame,group=p.name)
                p.keyframe_insert('location',frame=frame,group=p.name)
        anim.action=None
        track=anim.nla_tracks.new();track.name=name
        strip=track.strips.new(name,1,act)
        strip.extrapolation='NOTHING'
    def pose(**parts):
        return {k.replace('_','.'):((v,0,0),(0,0,0)) for k,v in parts.items()}
    idle=pose(Arm_R=-7,Arm_L=6)
    breathe={**idle,'Chest':((2,0,0),(0,.012,0))}
    clip('idle',[(1,idle),(17,breathe),(33,idle)])
    stride=pose(Leg_L=24,Leg_R=-23,Shin_R=-24,Arm_L=-11,Arm_R=10,Chest=7)
    opposite=pose(Leg_L=-23,Leg_R=24,Shin_L=-24,Arm_L=10,Arm_R=-11,Chest=7)
    passing=pose(Shin_L=-9,Shin_R=-9,Chest=6)
    clip('run',[(1,stride),(6,passing),(11,opposite),(16,passing),(21,stride)])
    ready={**pose(Arm_L=18,Arm_R=-40,Chest=-8),'Chest':((-8,0,16),(0,0,0))}
    hit={**pose(Arm_L=12,Arm_R=59,Chest=17),'Chest':((17,0,-13),(0,0,0))}
    clip('attack',[(1,idle),(8,ready),(13,hit),(24,idle)])
    clip('death',[(1,idle),(9,pose(Arm_R=-21,Chest=-12)),(27,{'Root':((79,0,12),(0,-.12,0))})])
    for track in anim.nla_tracks: track.mute=True
    for p in arm.pose.bones: p.rotation_euler=(0,0,0);p.location=(0,0,0)
    bpy.ops.object.select_all(action='DESELECT')
    arm.select_set(True);mesh.select_set(True)
    for track in anim.nla_tracks: track.mute=False
    fname='creep_red' if red else 'creep_blue'
    bpy.ops.export_scene.gltf(filepath=str(OUT/(fname+'.glb')),export_format='GLB',use_selection=True,
        export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_force_sampling=True)
    for track in anim.nla_tracks: track.mute=True
    bpy.context.scene.frame_set(1)
    return arm

def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    blue=soldier(False);red=soldier(True)
    blue.location.x=-.69;red.location.x=.69
    blue.rotation_euler.z=R(-12);red.rotation_euler.z=R(14)
    bpy.ops.mesh.primitive_plane_add(size=200, location=(0,0,-.003))
    bpy.context.object.name='Preview backdrop (not exported)'
    bpy.context.object.data.materials.append(material('Slate backdrop',(.045,.071,.084),rough=.83))
    scene=bpy.context.scene
    scene.world=bpy.data.worlds.new('Studio ambient')
    scene.world.color=(.28,.28,.28)
    def light(name,pos,power,color,size):
        data=bpy.data.lights.new(name,'AREA');data.energy=power;data.color=color;data.shape='DISK';data.size=size
        ob=bpy.data.objects.new(name,data);scene.collection.objects.link(ob);ob.location=pos
        ob.rotation_euler=(Vector((0,0,.65))-ob.location).to_track_quat('-Z','Y').to_euler()
    light('Warm studio key',(-2.2,-4.0,4.6),340,(1,.86,.69),3.0)
    light('Blue rim',(.0,2.4,3.8),460,(.48,.72,1),2.6)
    light('Broad fill',(2.4,-3.3,1.9),150,(.84,.91,1),2.4)
    cam=bpy.data.cameras.new('Preview camera'); cam.type='ORTHO';cam.ortho_scale=3.55
    ob=bpy.data.objects.new('Preview camera',cam);scene.collection.objects.link(ob);scene.camera=ob
    ob.location=(.05,-6,3.6)
    ob.rotation_euler=(Vector((0,0,.76))-ob.location).to_track_quat('-Z','Y').to_euler()
    scene.render.engine='CYCLES';scene.cycles.samples=40;scene.cycles.use_denoising=False
    scene.render.resolution_x=1300;scene.render.resolution_y=920;scene.render.resolution_percentage=100
    scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
    scene.render.filepath=str(OUT/'Arena-Rubezha-Creeps.jpg')
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Arena-Rubezha-Creeps.blend'),compress=True)
    bpy.ops.render.render(write_still=True)

if __name__=='__main__': main()
