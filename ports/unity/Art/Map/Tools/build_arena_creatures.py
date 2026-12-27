"""Original Rubezh arena creatures and marching guardians; Blender 4.3.
One skinned mesh and vertex-tinted material per model, four authored clips.
No external meshes, textures, rig or animations. Front = -Y, up = Z.
"""
from pathlib import Path
import math, json, sys, random
import bpy
from mathutils import Vector

OUT=Path(sys.argv[sys.argv.index("--")+1])
OUT.mkdir(parents=True,exist_ok=True)
PARTS=[]
colors={}
R=math.radians
rng=random.Random(92055)

def reset():
    bpy.ops.object.select_all(action="SELECT");bpy.ops.object.delete(use_global=False)
    PARTS.clear()
    for action in list(bpy.data.actions):bpy.data.actions.remove(action)
    for data in list(bpy.data.meshes):
        if data.users==0:bpy.data.meshes.remove(data)

def mat():
    m=bpy.data.materials.new("Rubezh Creature | painted facets")
    m.use_nodes=True;m.diffuse_color=(.4,.4,.4,1)
    p=m.node_tree.nodes.get("Principled BSDF")
    p.inputs["Roughness"].default_value=.68
    attr=m.node_tree.nodes.new("ShaderNodeVertexColor");attr.layer_name="Tint"
    m.node_tree.links.new(attr.outputs["Color"],p.inputs["Base Color"])
    return m

def fit(obj,name,color,bone,smooth=False):
    obj.name=name
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
    obj.data.materials.append(MAT)
    attr=obj.data.color_attributes.new(name="Tint",type="FLOAT_COLOR",domain="CORNER")
    obj.data.color_attributes.active_color=attr
    for p in obj.data.polygons:
        p.use_smooth=smooth
        # Coarse painted facets, subtle variation even before scene lighting.
        tint=.94+.12*rng.random()
        shade=tuple(min(1,c*tint) for c in color)+(1,)
        for i in p.loop_indices:attr.data[i].color=shade
    g=obj.vertex_groups.new(name=bone);g.add(list(range(len(obj.data.vertices))),1,"REPLACE")
    PARTS.append(obj)
    return obj

def oval(name,loc,scale,color,bone,rings=6,sides=10,smooth=False):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=sides,ring_count=rings,location=loc)
    ob=bpy.context.object;ob.scale=scale
    return fit(ob,name,color,bone,smooth)

def tube(name,a,b,r1,r2,color,bone,sides=7):
    a,b=Vector(a),Vector(b);d=b-a
    bpy.ops.mesh.primitive_cone_add(vertices=sides,radius1=r1,radius2=r2,depth=d.length,location=(a+b)/2)
    ob=bpy.context.object;ob.rotation_euler=d.to_track_quat("Z","Y").to_euler()
    return fit(ob,name,color,bone)

def gem(name,center,r,high,color,bone,tilt=(0,0),sides=6):
    x,y,z=center
    verts=[(x,y,z)]
    for h,f,s in ((high*.19,.65,0),(high*.48,1,.35),(high*.82,.6,1)):
        for i in range(sides):
            a=math.tau*i/sides
            verts.append((x+r*f*math.cos(a)+tilt[0]*s,y+r*f*math.sin(a)+tilt[1]*s,z+h))
    verts.append((x+tilt[0],y+tilt[1],z+high))
    faces=[(0,1+(i+1)%sides,1+i) for i in range(sides)]
    for row in range(2):
        for i in range(sides):
            a=1+row*sides+i;b=1+row*sides+(i+1)%sides
            faces.append((a,b,b+sides,a+sides))
    faces += [(1+2*sides+i,1+2*sides+(i+1)%sides,len(verts)-1) for i in range(sides)]
    mesh=bpy.data.meshes.new(name);mesh.from_pydata(verts,[],faces);mesh.update()
    ob=bpy.data.objects.new(name,mesh);bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active=ob;ob.select_set(True)
    return fit(ob,name,color,bone)

def bone(name,a,b,parent=None):
    e=bpy.context.object.data.edit_bones.new(name);e.head=a;e.tail=b
    if parent:e.parent=bpy.context.object.data.edit_bones[parent]

def plume(name,a,b,width,bend,color,edge,bone):
    # Closed, creased leaf or scale. Four curved sections around a raised
    # spine. Keep a single colour layer, one joint and no transparent cards.
    a,b=Vector(a),Vector(b)
    span=(b-a).normalized()
    side=span.cross(Vector((0,0,1)))
    if side.length<.05:side=span.cross(Vector((0,1,0)))
    side.normalize()
    top=side.cross(span).normalized()
    verts=[a]
    faces=[]
    for i,(t,w) in enumerate(((.22,.72),(.46,1),(.78,.54))):
        c=a.lerp(b,t)+top*(bend*4*t*(1-t))
        x=side*width*w
        y=top*width*w
        verts.extend((c+x,c+y*.56,c-x,c-y*.28))
        for k in range(4):
            q=1+i*4+k
            r=1+i*4+(k+1)%4
            if i==0:faces.append((0,r,q))
            else:faces.append((q-4,r-4,r,q))
    verts.append(b)
    faces.extend((9+k,9+(k+1)%4,13) for k in range(4))
    data=bpy.data.meshes.new(name)
    data.from_pydata(verts,[],[f[::-1] for f in faces])
    data.update()
    ob=bpy.data.objects.new(name,data)
    bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active=ob
    ob.select_set(True)
    fit(ob,name,color,bone)
    paint=data.color_attributes["Tint"]
    for i,loop in enumerate(data.loops):
        v=loop.vertex_index
        h=1 if v==13 else 0 if v==0 else (.22,.46,.78)[(v-1)//4]
        t=min(1,h*h+.25*(v in (2,6,10)))
        paint.data[i].color=tuple(c*(1-t)+e*t for c,e in zip(color,edge))+(1,)

def rig_quad(name,s):
    bpy.ops.object.armature_add(enter_editmode=True,location=(0,0,0))
    arm=bpy.context.object;arm.name=name+" Rig"
    arm.data.edit_bones.remove(arm.data.edit_bones[0])
    bone("Root",(0,0,0),(0,0,.18*s))
    bone("Body",(0,0,.28*s),(0,0,.63*s),"Root")
    bone("Head",(0,-.20*s,.40*s),(0,-.42*s,.42*s),"Body")
    bone("Tail",(0,.19*s,.33*s),(0,.43*s,.36*s),"Body")
    for x,side in ((-1,"L"),(1,"R")):
        for y,front in ((-1,"F"),(1,"B")):
            bone("Leg"+front+side,(x*.19*s,y*.18*s,.34*s),(x*.255*s,y*.235*s,.08*s),"Body")
    bpy.ops.object.mode_set(mode="OBJECT");return arm

def rig_lord(name):
    bpy.ops.object.armature_add(enter_editmode=True,location=(0,0,0))
    arm=bpy.context.object;arm.name=name+" Rig";arm.data.edit_bones.remove(arm.data.edit_bones[0])
    bone("Root",(0,0,0),(0,0,.26))
    bone("Body",(0,0,.76),(0,0,1.63),"Root")
    bone("Head",(0,0,1.63),(0,0,2.1),"Body")
    for x,k in ((-1,"L"),(1,"R")):
        bone("Arm"+k,(x*.32,0,1.48),(x*.52,-.03,.96),"Body")
        bone("Leg"+k,(x*.18,0,.77),(x*.23,0,.22),"Root")
    bpy.ops.object.mode_set(mode="OBJECT");return arm

def scaled(v,s):return tuple(x*s for x in v)

def quad(kind):
    s=1.21 if kind=="turtle" else .95 if kind=="camp_orange" else 1.0
    arm=rig_quad(kind,s)
    sc=lambda v:scaled(v,s)
    def O(name,pos,size,c,b="Body",rings=6,sides=10,smooth=False):
        return oval(name,sc(pos),sc(size),c,b,rings,sides,smooth)
    def T(name,a,b,r1,r2,c,g="Body",sides=7):
        return tube(name,sc(a),sc(b),r1*s,r2*s,c,g,sides)
    def G(name,p,r,h,c,b="Body",tilt=(0,0)):
        return gem(name,sc(p),r*s,h*s,c,b,(tilt[0]*s,tilt[1]*s))
    palette={
        "camp_purple":((.041,.034,.095),(.176,.115,.31),(.37,.042,.86),(.76,.38,1)),
        "camp_orange":((.071,.032,.039),(.325,.096,.037),(.96,.105,.008),(1,.57,.047)),
        "camp_small":((.026,.082,.05),(.086,.29,.097),(.38,.66,.054),(.86,.95,.25)),
        "camp_special":((.015,.057,.12),(.04,.20,.27),(.016,.54,.51),(.46,1,.75)),
        "turtle":((.021,.067,.077),(.05,.20,.17),(.11,.46,.32),(.86,.54,.19)),
    }
    dark,skin,mark,bright=palette[kind]
    eye=(1,.76,.14) if kind!="camp_small" else (.99,.46,.03)
    # Layered silhouette: joints and feet are separate articulated bone groups.
    torso={
        "camp_purple":((.28,.30,.255),(.27,.26,.23)),
        "camp_orange":((.23,.33,.23),(.22,.31,.16)),
        "camp_small":((.19,.25,.19),(.17,.22,.12)),
        "camp_special":((.22,.28,.21),(.225,.28,.15)),
        "turtle":((.265,.315,.21),(.24,.25,.15))
    }[kind]
    O("Chest and abdomen",(0,0,.32),torso[0],skin,rings=7,sides=12)
    O("Armored back",(0,.018,.49),torso[1],dark,rings=7,sides=12)
    for x,k in ((-1,"L"),(1,"R")):
        for y,f in ((-1,"F"),(1,"B")):
            b="Leg"+f+k
            T("Thick forelimb or haunch",(x*.18,y*.17,.36),(x*.245,y*.22,.15),.103,.073,skin,b)
            O("Joint shell",(x*.22,y*.205,.28),(.11,.12,.1),dark,b)
            O("Broad grounded foot",(x*.235,y*.23-.025,.083),(.102,.117,.075),skin,b,rings=5,sides=9)
            for toe in (-1,1):
                T("Ivory claw",(x*.235+toe*.031,y*.23-.094,.075),(x*.235+toe*.031,y*.23-.143,.045),.024,.006,bright,b,5)
    O("Lower jaw",(0,-.318,.275),(.148,.133,.071),dark,"Head",5,12)
    headsize={"camp_purple":(.18,.16,.15),"camp_orange":(.16,.18,.12),
        "camp_small":(.125,.13,.13),"camp_special":(.14,.155,.14),"turtle":(.14,.18,.12)}[kind]
    O("Snout and skull",(0,-.297,.385),headsize,skin,"Head",7,12)
    O("Nasal ridge",(0,-.429,.35),(.078,.052,.045),dark,"Head",5,8)
    for x in (-1,1):
        O("Eye socket",(x*.117,-.398,.411),(.055,.041,.046),dark,"Head",5,8)
        O("Amber eye",(x*.122,-.424,.411),(.036,.021,.032),eye,"Head",5,8)
        O("Brow lamella",(x*.113,-.38,.449),(.071,.077,.029),mark,"Head",5,8)
    T("Tail base",(0,.215,.32),(0,.39,.32),.072,.043,skin,"Tail")
    if kind=="camp_purple":
        # Quartz-backed cave grazer: bulky armor plates and purple facets.
        for x in (-1,1):
            O("Stone shoulder plate",(x*.195,-.14,.49),(.118,.16,.13),dark)
            G("Emerging amethyst",(x*.105,.05,.57),.085,.32,mark,tilt=(x*.035,.025))
            G("Shoulder mineral",(x*.21,-.08,.46),.055,.15,mark,tilt=(x*.025,0))
            G("Brow geode",(x*.10,-.27,.49),.054,.13,bright,"Head",(x*.025,-.03))
        G("Crown geode",(0,.12,.55),.105,.27,bright,tilt=(0,.06))
        G("Tail crystal",(0,.35,.30),.058,.15,mark,"Tail")
    elif kind=="camp_orange":
        # Ashback boar: warm mineral plates, tusks, ember seams.
        for j in range(4):
            y=-.14+j*.095
            O("Layered volcanic dorsal plate",(0,y,.50),(.23,.092,.11),dark,"Body",5,10)
            G("Ember spine",(0,y,.565),.063,.23 if j%2==0 else .16,mark,tilt=(0,.065))
        for x in (-1,1):
            T("Curved tusk root",(x*.133,-.38,.30),(x*.175,-.44,.32),.048,.033,bright,"Head")
            T("Tusk point",(x*.175,-.44,.32),(x*.165,-.47,.40),.033,.003,bright,"Head")
            O("Shoulder ember",(x*.21,-.14,.38),(.084,.12,.08),mark)
    elif kind=="camp_small":
        # Moss-deer: long leaf ears, small horn buds and a curled green tail.
        for x in (-1,1):
            T("Tall leaf ears",(x*.083,-.24,.47),(x*.17,-.18,.82),.068,.006,mark,"Head")
            T("Ear bright vein",(x*.091,-.285,.53),(x*.166,-.205,.79),.022,.003,bright,"Head")
        for j in range(3):O("Moss blossom",(0,-.10+j*.10,.54),(.14,.11,.07),mark,"Body",5,10)
        O("Leaf tail",(0,.36,.45),(.095,.12,.075),mark,"Tail")
    elif kind=="camp_special":
        # Water opal crawler: segmented cyan shield and faceted crown.
        for x in (-1,1):
            for j in range(3):O("Opal scale",(x*.15,-.12+j*.12,.49),(.11,.106,.10),mark,"Body",5,9)
            T("Opal crown antler",(x*.12,-.25,.47),(x*.21,-.18,.69),.045,.007,bright,"Head")
            T("Branch of crown",(x*.18,-.20,.61),(x*.235,-.25,.68),.024,.004,mark,"Head")
        G("Jade ridge",(0,.06,.60),.10,.19,bright)
        G("Tail opal",(0,.35,.34),.062,.15,mark,"Tail")
    else:
        # Turtle proper: wider domed armored shell, scutes and gold seams.
        O("Turtle jade shell",(0,.035,.50),(.35,.34,.30),skin,rings=9,sides=16)
        O("Shell dark rim",(0,.035,.36),(.365,.355,.072),dark,rings=5,sides=16)
        for i in range(8):
            a=i*math.tau/8
            x=.24*math.cos(a);y=.035+.24*math.sin(a)
            O("Ring of beveled scutes",(x,y,.69),(.103,.105,.052),mark,rings=5,sides=6)
        O("Central raised shell shield",(0,.035,.78),(.145,.158,.046),bright,rings=5,sides=6)
        for i in range(6):
            a=i*math.tau/6
            T("Warm shell vein",(.09*math.cos(a),.035+.09*math.sin(a),.77),
              (.22*math.cos(a),.035+.22*math.sin(a),.66),.016,.009,bright,sides=5)
        for x in (-1,1):O("Turtle cheek plates",(x*.14,-.34,.34),(.061,.08,.056),bright,"Head",5,8)
    # Independent random stream so new details cannot recolour another rig.
    prior=rng.getstate()
    rng.seed(3721)
    def F(name,a,b,w,bend,c,e,joint="Body"):
        plume(name,sc(a),sc(b),w*s,bend*s,c,e,joint)
    for x in (-1,1):
        # The eye itself is amber. The dark slit and highlight stay on the skull.
        T("Eye slit",(x*.124,-.442,.389),(x*.124,-.445,.429),.008,.009,(.012,.013,.028),"Head",5)
        # Mark the muzzle and forehead with opposing dark and light planes.
        T("Nostril",(x*.03,-.461,.349),(x*.039,-.466,.367),.010,.009,(.009,.008,.021),"Head",4)
        F("Forehead blaze",(x*.009,-.44,.408),(x*.047,-.291,.548 if kind=="camp_purple" else .516),
          .031,.019,mark,bright,"Head")
        if kind=="camp_purple":
            for j in range(3):
                F("Nightglass mantle",(x*.137,-.163+j*.117,.50),(x*(.388-.03*j),.01+j*.13,.60+.08*j),
                  .084,.027,skin,(.75,.54,1))
            for j in range(2):
                F("Quartz jaw fan",(x*.116,-.338,.363+j*.066),(x*(.232+j*.05),-.212,.421+j*.123),
                  .047,.017,mark,(.92,.76,1),"Head")
            G("Sapphire flank",(x*.238,.027,.29),.048,.23,(.27,.17,.89),tilt=(x*.06,.097))
            T("Gold mask trim",(x*.042,-.438,.443),(x*.168,-.37,.468),.012,.02,(.94,.60,.21),"Head",5)
        elif kind=="camp_orange":
            for j in range(4):
                F("Basalt mane",(x*.092,-.20+j*.104,.49),(x*.29,-.10+j*.115,.659-.063*j),
                  .067,.034,(.19,.054,.03),(1,.40,.047))
            F("Ear",(x*.10,-.27,.453),(x*.244,-.137,.673),.061,.014,skin,bright,"Head")
            F("Cheek shield",(x*.091,-.387,.32),(x*.269,-.249,.435),.073,.022,dark,mark,"Head")
            T("Ember brow",(x*.039,-.441,.449),(x*.17,-.374,.483),.014,.021,bright,"Head",5)
        elif kind=="camp_small":
            for j in range(4):
                F("Fern ruff",(x*.062,-.193+j*.095,.46),(x*(.285+.037*(j%2)),-.085+j*.12,.535+.12*(j%2)),
                  .075,.065,(.047,.25,.13),(.67,.95,.27))
            for j in range(2):
                F("Ear blade",(x*.08,-.24,.49),(x*(.17+.098*j),-.17,.826-.112*j),
                  .047,.025,(.14,.36,.076),(.99,.88,.36),"Head")
            F("Petal whisker",(x*.074,-.39,.347),(x*.224,-.25,.408),.04,.024,skin,bright,"Head")
            for j in range(2):
                G("Honey bud",(x*.062,-.14+j*.154,.56),.052,.134,(.96,.4,.063))
        elif kind=="camp_special":
            for j in range(4):
                F("River fin",(x*.124,-.165+j*.094,.451),(x*(.378-j*.02),-.016+.10*j,.528+.139*(j%2)),
                  .074,.046,(.026,.22,.33),(.27,.96,.78))
            for j in range(2):
                F("Opal fringe",(x*.08,-.34,.33+.097*j),(x*(.24+.041*j),-.19,.43+.178*j),
                  .051,.021,(.07,.42,.49),bright,"Head")
            T("Antler band",(x*.176,-.20,.595),(x*.188,-.196,.624),.030,.029,(.98,.65,.20),"Head",6)
            G("Pearl",(x*.149,-.1,.56),.034,.095,(.98,.84,.42))
        else:
            for j in range(3):
                F("Gilded shell fin",(x*.233,-.133+j*.119,.55),(x*.36,-.03+j*.12,.668),
                  .056,.025,(.094,.33,.31),(.98,.77,.34))
    rng.setstate(prior)
    return arm

def lord(team):
    arm=rig_lord("Lord "+team)
    stone=(.28,.34,.36);dark=(.09,.13,.16);bronze=(.52,.32,.12)
    accent=(.03,.48,.75) if team=="blue" else (.78,.09,.04)
    bright=(.38,.82,.98) if team=="blue" else (1,.48,.15)
    oval("Ancient rock torso",(0,0,1.13),(.345,.245,.47),stone,"Body",7,12)
    oval("Armored rib cage",(0,-.11,1.25),(.32,.19,.30),dark,"Body",5,10)
    oval("Heartstone",(0,-.263,1.29),(.141,.084,.17),accent,"Body",5,8)
    gem("Breast rune",(0,-.295,1.15),.079,.22,bright,"Body")
    oval("Waist guard",(0,0,.80),(.29,.20,.16),bronze,"Root",5,10)
    for x,k in ((-1,"L"),(1,"R")):
        b="Leg"+k
        tube("Stone thigh",(x*.18,0,.85),(x*.23,0,.37),.14,.115,stone,b)
        oval("Knee cap",(x*.23,-.09,.40),(.14,.105,.12),dark,b,5,8)
        tube("Layered shank",(x*.23,0,.40),(x*.235,0,.15),.13,.11,stone,b)
        oval("Broad armored foot",(x*.235,-.097,.12),(.155,.20,.113),dark,b,5,10)
        b="Arm"+k
        oval("Oversized granite shoulder",(x*.36,0,1.49),(.22,.235,.22),stone,b,6,9)
        for j in range(3):
            oval("Interlocked brass pauldron plate",(x*(.39+j*.015),-.12,1.51-j*.064),
                (.14,.085,.043),bronze if j==0 else dark,b,4,8)
        tube("Massive arm",(x*.39,0,1.45),(x*.50,-.025,1.03),.182,.13,stone,b)
        oval("Bronze gauntlet cuff",(x*.50,-.03,1.04),(.16,.16,.09),bronze,b,5,10)
        oval("Carved rock fist",(x*.53,-.07,.90),(.175,.18,.17),dark,b,6,10)
        for knuckle in (-1,0,1):
            oval("Bronze-faceted knuckle",(x*.53+knuckle*.07,-.195,.91),(.043,.047,.061),bronze,b,4,8)
        gem("Shoulder signal crystal",(x*.39,0,1.63),.077,.23,accent,b,(x*.04,0))
        for j in range(2):oval("Armour inset",(x*.50,-.16,1.03+j*.072),(.091,.027,.025),accent,b,4,8)
    oval("Guardian helmet",(0,-.01,1.844),(.208,.185,.225),stone,"Head",7,12)
    oval("Sunken bronze visor",(0,-.155,1.844),(.162,.057,.086),dark,"Head",5,10)
    for x in (-1,1):
        oval("Fierce eyes",(x*.068,-.203,1.861),(.044,.018,.021),bright,"Head",4,8)
        tube("Ancient crest horn",(x*.13,0,1.91),(x*.205,.035,2.13),.06,.006,bronze,"Head")
    gem("Helmet signal",(0,0,2.00),.078,.17,accent,"Head")
    return arm

def clips(arm,mesh,kind):
    is_lord=kind=="lord"
    scene=bpy.context.scene;scene.render.fps=30
    for p in arm.pose.bones:p.rotation_mode="XYZ"
    ad=arm.animation_data_create()
    def clip(name,keys):
        act=bpy.data.actions.new(name);ad.action=act
        for frame,body in keys:
            for p in arm.pose.bones:
                turn,loc=body.get(p.name,((0,0,0),(0,0,0)))
                p.rotation_euler=tuple(R(v) for v in turn);p.location=loc
                p.keyframe_insert("rotation_euler",frame=frame,group=p.name);p.keyframe_insert("location",frame=frame,group=p.name)
        if not is_lord and name in ("attack","death"):
            # Measure the deformed body. Correct the root along world up
            # after sampling all poses, so earlier corrections cannot feed
            # back into a later frame. Keep the centre on the camp pivot.
            graph=bpy.context.evaluated_depsgraph_get()
            track_y=[]
            for frame in range(keys[0][0],keys[-1][0]+1):
                scene.frame_set(frame)
                obj=mesh.evaluated_get(graph)
                low=min(v.co.z for v in obj.data.vertices)
                track_y.append((frame,.006-low))
            root=arm.pose.bones["Root"]
            for frame,up in track_y:
                root.location.y=up
                root.keyframe_insert("location",index=1,frame=frame,group=root.name)
            scene.frame_set(1)
        ad.action=None;track=ad.nla_tracks.new();track.name=name
        strip=track.strips.new(name,1,act);strip.extrapolation="NOTHING"
    def p(**kw):return {k:((v,0,0),(0,0,0)) for k,v in kw.items()}
    idle=p(Head=3);breath={**p(Head=-4,Body=2),"Body":((2,0,0),(0,.012,0))}
    if is_lord:
        clip("idle",[(1,idle),(16,breath),(32,idle)])
    else:
        # Distinct cadence and overlapping secondary motion. The limbs do
        # not change their stance as the animal looks around the clearing.
        period={"camp_orange":54,"camp_special":66,"camp_small":48,"camp_purple":72,"turtle":84}[kind]
        alert={"Head":((-6,0,13),(0,0,0)),"Tail":((9,0,-12),(0,0,0))}
        clip("idle",[(1,idle),(period//3,{**breath,**alert}),
                     (period//2,p(Head=-1,Tail=11)),(period*3//4,{**breath,**p(Head=5,Tail=-7)}),(period+1,idle)])
    if is_lord:
        stride=p(LegL=20,LegR=-20,ArmL=-13,ArmR=14,Body=5);other=p(LegL=-20,LegR=20,ArmL=14,ArmR=-13,Body=5)
        wind=p(ArmR=-65,ArmL=18,Body=-10,Head=-8);impact=p(ArmR=58,ArmL=-10,Body=19,Head=9)
    else:
        stride=p(LegFL=23,LegBR=23,LegFR=-23,LegBL=-23,Head=5,Tail=-8)
        other=p(LegFL=-23,LegBR=-23,LegFR=23,LegBL=23,Head=-5,Tail=8)
    clip("run",[(1,stride),(6,p(Body=3)),(11,other),(16,p(Body=3)),(21,stride)])
    if is_lord:
        clip("attack",[(1,idle),(8,wind),(14,impact),(27,idle)])
        clip("death",[(1,idle),(9,p(Head=-18,Body=-12)),(27,{"Root":((72,0,0),(0,-.06,0))})])
    else:
        # Strike on frame 14 of 1..27. Keep the anticipation separate from
        # the bite, then let the tail lead the return to a guarded stance.
        force={"camp_orange":1.12,"camp_small":.75,"turtle":.63}.get(kind,1)
        wind=p(Body=-9*force,Head=19*force,LegFL=-14,LegFR=-14,Tail=16)
        impact=p(Body=10*force,Head=-21*force,LegFL=8,LegFR=8,Tail=-11)
        clip("attack",[(1,idle),(6,p(Body=4,Head=-6)),(10,wind),(14,impact),
                       (16,p(Body=8,Head=-15,Tail=-18)),(21,p(Head=6,Tail=7)),(27,idle)])
        fold=p(LegFL=52,LegFR=52,LegBL=-55,LegBR=-55,Head=-21,Tail=-13)
        def fallen(angle):
            return {**fold,"Root":((0,0,angle),(.31*math.sin(R(angle)),0,0))}
        clip("death",[(1,idle),(6,p(Head=14,Body=-6,Tail=12)),
                      (13,fallen(13)),(20,fallen(99)),(24,fallen(86)),(30,fallen(92))])
    for track in ad.nla_tracks:track.mute=True
    for pbone in arm.pose.bones:pbone.rotation_euler=(0,0,0);pbone.location=(0,0,0)

def export(kind,team=None):
    global MAT
    reset();MAT=mat()
    name=kind+("_"+team if team else "")
    arm=lord(team) if kind=="lord" else quad(kind)
    bpy.ops.object.select_all(action="DESELECT")
    for ob in PARTS:ob.select_set(True)
    mesh=PARTS[0];bpy.context.view_layer.objects.active=mesh;bpy.ops.object.join()
    mesh.name=name+" | single skinned body";mesh.parent=arm
    mod=mesh.modifiers.new("Original articulated rig","ARMATURE");mod.object=arm
    verts=[mesh.matrix_world@v.co for v in mesh.data.vertices]
    tris=sum(len(p.vertices)-2 for p in mesh.data.polygons)
    radius=max(math.hypot(v.x,v.y) for v in verts);height=max(v.z for v in verts)
    assert tris<=3200 and len(mesh.data.materials)==1
    assert min(v.z for v in verts)>=-.015
    limit=.7202 if kind=="lord" else .5802 if kind=="turtle" else .4802
    assert radius<=limit,(kind,radius)
    clips(arm,mesh,kind)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True);mesh.select_set(True)
    for tr in arm.animation_data.nla_tracks:tr.mute=False
    bpy.ops.export_scene.gltf(filepath=str(OUT/(name+".glb")),export_format="GLB",
        use_selection=True,export_yup=True,export_animations=True,export_animation_mode="NLA_TRACKS",
        export_apply=True,export_force_sampling=True)
    return {"file":name+".glb","triangles":tris,"rest_radius":round(radius,5),"height":round(height,5),"bones":len(arm.data.bones),"materials":1}

rows=[export(k) for k in ("camp_purple","camp_orange","camp_small","camp_special","turtle")]
rows.extend(export("lord",t) for t in ("blue","red"))
(OUT/"creatures.json").write_text(json.dumps(rows,indent=2)+"\n")
print("ARENA_CREATURES_OK",json.dumps(rows))
