import bpy, math, mathutils, pathlib, json, random
from mathutils import Vector, Quaternion
from math import sin,cos,pi,exp
OUT=pathlib.Path(__file__).resolve().parent
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.render.fps=30
rng=random.Random(274)
parts=[]
M={}
def make_mat(n,c,rough,metal=0,emit=0):
    m=bpy.data.materials.new(n);m.use_nodes=True;m.diffuse_color=(*c,1)
    p=m.node_tree.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value=(*c,1);p.inputs['Roughness'].default_value=rough;p.inputs['Metallic'].default_value=metal
    if emit: p.inputs['Emission Color'].default_value=(*c,1);p.inputs['Emission Strength'].default_value=emit
    M[n]=m
    return m
for args in [
    ('Blued Steel',(.083,.112,.156),.38,.68),('Forged Edges',(.22,.259,.303),.35,.72),
    ('Old Bronze',(.33,.21,.115),.38,.62),('Oiled Leather',(.074,.042,.024),.68,.04),
    ('Woven Indigo',(.019,.065,.201),.86,0),('Faded Blue',(.042,.127,.319),.79,0),
    ('Mail',(.106,.133,.154),.43,.66),('Linen',(.39,.293,.177),.85,0),
    ('Ochre Stitch',(.56,.39,.166),.77,0),('Warm Skin',(.365,.166,.109),.64,0),
    ('Dark Hair',(.022,.014,.010),.66,0),('Pale Lock',(.186,.177,.155),.69,0),
    ('Shadow',(.022,.024,.024),.73,0),('Eye',(.25,.201,.151),.61,0),
    ('Ash',(.094,.052,.025),.72,0),('Shield Oak',(.064,.046,.032),.79,0),
    ('Amber Rune',(.93,.257,.012),.31,.10,2.4)]:
    make_mat(*args)
def add(n,v,f,m,b='Chest',smooth=False,grouping=None):
    data=bpy.data.meshes.new(n);data.from_pydata(v,[],f);data.update()
    o=bpy.data.objects.new(n,data);scene.collection.objects.link(o);o.data.materials.append(M[m])
    if smooth:
        for p in o.data.polygons:p.use_smooth=True
    if b:
        if grouping:
            for bn,items in grouping.items():
                g=o.vertex_groups.new(name=bn)
                for i,w in items:
                    if w>0:g.add([i],w,'REPLACE')
        else:o.vertex_groups.new(name=b).add(list(range(len(v))),1.0,'REPLACE')
        parts.append(o)
    return o
def rings(n,rows,N,m,b='Chest',fn=None):
    rows=[(0,y,z,rx,ry) for z,rx,ry,y in rows]
    verts=[]
    for j,(cx,cy,z,rx,ry) in enumerate(rows):
        for i in range(N):
            t=2*pi*i/N
            x=cx+rx*cos(t);y=cy+ry*sin(t)
            if fn: x,y,z2=fn(x,y,z,t,j)
            else:z2=z
            verts.append((x,y,z2))
    faces=[tuple(range(N-1,-1,-1))]
    for j in range(len(rows)-1):
        for i in range(N):
            k=j*N+i; ni=j*N+(i+1)%N
            faces.append((k,ni,ni+N,k+N))
    faces.append(tuple(range((len(rows)-1)*N,len(rows)*N)))
    return add(n,verts,faces,m,b,True)
def ob_from(n,m,b,smooth=False):
    o=bpy.context.object;o.name=n;o.data.materials.append(M[m])
    if smooth:
        for p in o.data.polygons:p.use_smooth=True
    if b:
        o.vertex_groups.new(name=b).add(list(range(len(o.data.vertices))),1.0,'REPLACE');parts.append(o)
    return o
def sphere(n,L,S,m,b='Chest',tilt=None,N=16):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=N,ring_count=max(8,N//2),location=L)
    o=ob_from(n,m,b,True);o.scale=S
    if tilt:o.rotation_euler=tilt
    return o
def tube(n,a,b,r1,r2,m,bn='Chest',N=10):
    av,bv=Vector(a),Vector(b);d=bv-av; q=d.to_track_quat('Z','Y')
    vv=[]
    for i,(p,r) in enumerate([(av,r1),(bv,r2)]):
        for j in range(N):vv.append(tuple(p+q@Vector((r*cos(2*pi*j/N),r*sin(2*pi*j/N),0))))
    ff=[tuple(range(N-1,-1,-1)),tuple(range(N,2*N))]
    ff.extend([(j,(j+1)%N,(j+1)%N+N,j+N) for j in range(N)])
    return add(n,vv,ff,m,bn,True)
def chain(n,points,r,m,b='Chest',N=7):
    for i in range(len(points)-1):tube(n,points[i],points[i+1],r,r,m,b,N)
def prism(n,c,poly,depth,m,b='Chest',yaw=0,lean=0,bevel=0):
    x,y,z=c;q=Quaternion((0,0,1),yaw)@Quaternion((1,0,0),lean);N=len(poly)
    vv=[tuple(Vector(c)+q@Vector((u,d,v)) ) for d in [0,depth] for u,v in poly]
    xx=add(n,vv,[tuple(range(N)),tuple(range(2*N-1,N-1,-1))]+[(j,j+N,(j+1)%N+N,(j+1)%N) for j in range(N)],m,b)
    if bevel:
        md=xx.modifiers.new('Forged bevel','BEVEL');md.width=bevel;md.segments=2
    return xx
def surface_weather(name,low,high,scale,stretch,bump):
    m=M[name]; ns=m.node_tree.nodes; ls=m.node_tree.links; p=ns.get('Principled BSDF')
    tc=ns.new('ShaderNodeTexCoord');vec=ns.new('ShaderNodeVectorMath');vec.operation='MULTIPLY';vec.inputs[1].default_value=stretch
    tex=ns.new('ShaderNodeTexNoise');tex.inputs['Scale'].default_value=scale;tex.inputs['Detail'].default_value=4.0
    ramp=ns.new('ShaderNodeValToRGB');ramp.color_ramp.elements[0].position=.16;ramp.color_ramp.elements[0].color=(*low,1)
    ramp.color_ramp.elements[1].position=.82;ramp.color_ramp.elements[1].color=(*high,1)
    bn=ns.new('ShaderNodeBump');bn.inputs['Strength'].default_value=bump;bn.inputs['Distance'].default_value=.010
    ls.new(tc.outputs['Object'],vec.inputs[0]);ls.new(vec.outputs['Vector'],tex.inputs['Vector']);ls.new(tex.outputs['Fac'],ramp.inputs['Fac']);ls.new(ramp.outputs['Color'],p.inputs['Base Color'])
    ls.new(tex.outputs['Fac'],bn.inputs['Height']);ls.new(bn.outputs['Normal'],p.inputs['Normal'])
bones={}
def B(n,a,b,p=None):bones[n]=(Vector(a),Vector(b),p)
B('Root',(0,0,0),(0,0,.24))
B('Hips',(0,.015,1.02),(0,.018,1.16),'Root')
B('Chest',(0,.018,1.16),(0,.01,1.57),'Hips')
B('Head',(0,0,1.62),(0,0,1.98),'Chest')
B('CapeTop',(0,.166,1.57),(0,.26,1.04),'Chest')
B('CapeHem',(0,.26,1.04),(0,.43,.45),'CapeTop')
for s,tag in [(1,'L'),(-1,'R')]:
    p0=(s*.249,.006,1.55)
    p1=(s*.385,.020,1.29)
    p2=(s*.429,-.224 if s>0 else -.159,1.24 if s>0 else 1.28)
    p3=(s*.443,p2[1]-.11,p2[2]+.01)
    B('Upper.'+tag,p0,p1,'Chest');B('Fore.'+tag,p1,p2,'Upper.'+tag);B('Hand.'+tag,p2,p3,'Fore.'+tag)
    h=(s*.133,.021,.995);k=(s*.185,-.049 if s>0 else .035,.554);a=(s*.215,-.029 if s>0 else .079,.118)
    B('Thigh.'+tag,h,k,'Hips');B('Shin.'+tag,k,a,'Thigh.'+tag);B('Foot.'+tag,a,(a[0],a[1]-.19,.06),'Shin.'+tag)
B('Lantern',(.435,-.25,1.245),(.45,-.38,1.245),'Hand.L')
B('Staff',(-.438,-.218,1.295),(-.49,-.33,1.6),'Hand.R')
for args in [
 ('Sienna suede',(.434,.195,.068),.86,0),('Burnt oak leather',(.097,.036,.014),.78,0),
 ('Hemp stitch',(.70,.455,.198),.78,0),('Smoke iron',(.14,.125,.11),.38,.67),
 ('Claw edge',(.34,.35,.32),.25,.78),('Knotted brass',(.43,.285,.13),.35,.67),
 ('Wolf fur dark',(.099,.083,.061),.92,0),('Wolf fur mid',(.163,.132,.093),.91,0),
 ('Wolf fur tip',(.35,.287,.182),.91,0),('Teeth',(.65,.535,.375),.62,0),
 ('Copper braid',(.16,.050,.020),.73,0),('Braid highlight',(.28,.11,.050),.70,0),
 ('Skin Lada',(.46,.23,.153),.72,0),('War pigment',(.085,.035,.02),.75,0),
 ('Citrine',(.72,.31,.026),.27,.12,0.12),('Linen cream',(.68,.53,.326),.88,0)]:
 make_mat(*args)
for args in [
 ('Honey silk',(.57,.38,.07),.74),('Saffron velvet',(.35,.176,.022),.81),
 ('Stained ivory',(.54,.47,.30),.74),('Deep teal',(.026,.09,.078),.80),
 ('Gilt bronze',(.66,.375,.081),.39,.60),('Old sandalwood',(.109,.041,.016),.77),
 ('Lantern amber',(.89,.454,.047),.43,.04,1.0),('Ash grey hair',(.22,.20,.16),.88),
 ('Silver locks',(.43,.39,.33),.75),('Weathered skin',(.411,.197,.119),.64)]:
 make_mat(*args)
# Quilted robe panels, embroidered neckline, carved prayer staff and grooved lantern.
rings('Long vestment',[(.36,.27,.25,-.012),(.58,.30,.253,.010),(.83,.27,.245,.023),(1.04,.245,.198,.020),(1.22,.265,.204,.014),(1.49,.31,.217,.015),(1.58,.20,.16,.012)],36,'Honey silk','Chest')
for zz,ww,y in [(.37,.273,.245),(.45,.288,.253),(.64,.296,.26),(1.04,.252,.21),(1.12,.260,.211),(1.48,.315,.222),(1.54,.26,.192)]:
 rings('Woven and rolled edge',[(zz-.013,ww*.99,y*.99,.012),(zz,ww,y,.012),(zz+.013,ww*.99,y*.99,.012)],40,'Gilt bronze' if zz>1.0 else 'Saffron velvet','Chest')
for s,tag in [(1,'L'),(-1,'R')]:
 a,b,_=bones['Upper.'+tag]; c,d,_=bones['Fore.'+tag]; h,j,_=bones['Hand.'+tag]
 tube('Ivory gathered sleeve',a,b,.132,.086,'Stained ivory','Upper.'+tag,36)
 sphere('Structured yellow shoulder',a,(.16,.145,.135),'Saffron velvet','Upper.'+tag,N=24)
 tube('Teal cuffed forearm',c,h,.084,.064,'Deep teal','Fore.'+tag,32)
 for z in range(3):
  v=h.lerp(c,z*.12); tube('Broidered cuff',v,v.lerp(c,.07),.069+z*.002,.071+z*.002,'Gilt bronze','Fore.'+tag,32)
 sphere('Knuckled glove',h.lerp(j,.37),(.061,.053,.079),'Old sandalwood','Hand.'+tag,N=22)
 aa,bb,_=bones['Thigh.'+tag]; cc,dd,_=bones['Shin.'+tag]
 tube('Dyed trousers',aa,bb,.115,.08,'Deep teal','Thigh.'+tag,24)
 tube('Tall felt boot',cc,dd,.09,.061,'Old sandalwood','Shin.'+tag,30)
 sphere('Shaped leather toe',(dd.x,dd.y-.075,.081),(.080,.164,.081),'Old sandalwood','Foot.'+tag,N=24)
 for k in range(7):
  p=cc.lerp(dd,(k+1)/10)
  tube('Boot bound bands',p,p.lerp(dd,.05),.089-k*.003,.088-k*.003,'Saffron velvet','Shin.'+tag,23)
 for k in range(10):
  z=.5+k*.095;x=s*(.098+.027*sin(k*.5));y=-.227 if z<1.17 else -.209
  chain('Diamond stem embroidery',[(x-.052,y,z),(x,y-.004,z+.023),(x+.052,y,z),(x,y-.004,z-.023),(x-.052,y,z)],.0046,'Stained ivory','Chest',8)
  sphere('Gold beadwork',(x,y-.007,z),(.009,.007,.010),'Gilt bronze','Chest',N=10)
# Unmistakable front stole, round chest brooch and folded travelling hood.
for s in [-1,1]:
 chain('Stole ridge',[(s*.13,-.126,1.587),(s*.158,-.19,1.43),(s*.145,-.223,1.11),(s*.175,-.255,.71),(s*.24,-.24,.45)],.029,'Deep teal','Chest',18)
sphere('Raised chest medallion',(0,-.224,1.37),(.069,.034,.069),'Gilt bronze','Chest',N=24)
sphere('Ivory inlaid medallion',(0,-.254,1.37),(.042,.015,.045),'Stained ivory','Chest',N=20)
sphere('Folded pilgrim hood',(0,.123,1.525),(.205,.159,.119),'Deep teal','CapeTop',N=28)
for i in range(7):
 h=.46+i*.109; w=.232+.025*sin(i*.36)
 chain('Scalloped hood cloth edging',[(-w,.18,h),(-w*.54,.221,h-.04),(0,.265,h-.064),(w*.54,.221,h-.04),(w,.18,h)],.021,'Saffron velvet','CapeHem',12)
# Resculpted human head with original beard volumes and engraved cap.
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'tikhon_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
faces=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(p):
 x,h,d=p
 return (x*.141,-(d-.62)*.122,1.967+(h-8.491)*.126)
add('Resculpted Tikhon face',[headpos(v) for v in body],faces,'Weathered skin','Head',True)
rings('Ringed felt cap',[(1.887,.127,.106,-.002),(1.911,.134,.112,0),(1.966,.127,.107,.006),(1.995,.073,.079,.010),(2.005,.014,.025,.010)],42,'Deep teal','Head')
rings('Nomad crown trim',[(1.894,.136,.115,.001),(1.908,.137,.116,.001),(1.920,.134,.113,.002)],42,'Gilt bronze','Head')
for i in range(25):
 t=i/24; x=(t-.5)*.216; f=(1-(x/.126)**2)**.5
 chain('Pointed sculpted beard lock',[(x,-.078-.061*f,1.737+.05*abs(x)/.11),(x*.87,-.08-.077*f,1.666),(x*.50,-.141,1.612+.044*abs(x)/.11)],.014,['Ash grey hair','Silver locks'][i%4==0],'Head',12)
for side in [-1,1]:
 eye=Vector(headpos((side*.3077,7.2842,1.2453)))
 sphere('Ivory eye',eye,(.016,.009,.011),'Stained ivory','Head',N=14)
 sphere('Green iris',eye+Vector((0,-.007,0)),(.008,.0035,.009),'Deep teal','Head',N=12)
 chain('Graying brows',[(side*.025,-.091,1.841),(side*.05,-.092,1.843),(side*.076,-.084,1.839)],.006,'Ash grey hair','Head',10)
 chain('Curved moustache',[(side*.011,-.127,1.762),(side*.035,-.134,1.758),(side*.072,-.113,1.743)],.011,'Silver locks','Head',13)
# Tall crooked staff with inset amber reliquary, spiral winding and visible cap.
path=[(-.46,-.26,.105),(-.462,-.265,.58),(-.451,-.27,1.25),(-.465,-.274,1.67),(-.489,-.274,1.92)]
chain('Carved ritual walking staff',path,.039,'Old sandalwood','Staff',20)
for zz in [.155,.24,.63,1.08,1.26,1.52,1.66,1.84]:
 tube('Engraved brass staff ferrule',(-.46,-.27,zz),(-.46,-.27,zz+.041),.047,.048,'Gilt bronze','Staff',24)
for s in [-1,1]:
 chain('Reliquary ogee',[( -.489,-.277,1.78),(-.489+s*.102,-.275,1.88),(-.489+s*.113,-.275,1.97),(-.489,-.276,2.035)],.023,'Gilt bronze','Staff',16)
sphere('Staff amber heart',(-.489,-.29,1.929),(.066,.032,.081),'Lantern amber','Staff',N=22)
for j in range(10):
 t=j/9;z=1.145+t*.23
 chain('Grip diagonal wraps',[(-.456+.045*cos(a*pi/8),-.269+.045*sin(a*pi/8),z+a*.0012) for a in range(17)],.005,'Stained ivory','Staff',8)
# Hanging caged lamp, independently weighted below the left hand.
chain('Lantern handle loop',[(.45,-.298,1.21),(.504,-.329,1.158),(.496,-.332,1.111),(.397,-.333,1.111),(.394,-.319,1.169),(.45,-.298,1.21)],.013,'Old sandalwood','Lantern',14)
def lamp_ring(z,r,m):
 pts=[(.45+r*cos(i*pi/4),-.334+r*sin(i*pi/4),z) for i in range(9)]
 chain('Lantern octagon rail',pts,.013,m,'Lantern',14)
for z,r in [(.86,.053),(.90,.091),(1.052,.091),(1.087,.052)]:lamp_ring(z,r,'Gilt bronze')
for i in range(8):
 t=i*pi/4
 chain('Openwork lantern strut',[(.45+r*cos(t),-.334+r*sin(t),z) for z,r in [(.86,.053),(.90,.091),(.974,.103),(1.052,.091),(1.087,.052)]],.013,'Gilt bronze','Lantern',13)
sphere('Hanging amber wick',(.45,-.334,.969),(.061,.061,.118),'Lantern amber','Lantern',N=25)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Tikhon_Wolfskin'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
for v in hero.data.vertices:v.co*=.88
for a,b,p in bones.values():a*=.88;b*=.88
data=bpy.data.armatures.new('Tikhon Skeleton')
arm=bpy.data.objects.new('Tikhon',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Tikhon skin','ARMATURE');mod.object=arm
# Bone space rotations derived from named world axes at the rest pose.
def rot(n,degs):
    q=arm.data.bones[n].matrix_local.to_quaternion()
    a,b,c=(math.radians(x) for x in degs)
    r=Quaternion((0,0,1),c)@Quaternion((0,1,0),b)@Quaternion((1,0,0),a)
    return q.inverted() @ r @ q
def pose(fr,dd):
    for bone in arm.pose.bones:
        d=dd.get(bone.name,(0,0,0))
        bone.rotation_mode='QUATERNION'
        bone.rotation_quaternion=rot(bone.name,d[:3])
        v=Vector(d[3:]) if len(d)==6 else Vector()
        bone.location=.88*arm.data.bones[bone.name].matrix_local.to_quaternion().inverted() @ v
        bone.keyframe_insert('rotation_quaternion',frame=fr,group=bone.name)
        bone.keyframe_insert('location',frame=fr,group=bone.name)
def clip(name,frames):
    arm.animation_data_create()
    action=bpy.data.actions.new(name);action.use_fake_user=True
    arm.animation_data.action=action
    for fr,d in frames:pose(fr,d)
    arm.animation_data.action=None
    track=arm.animation_data.nla_tracks.new();track.name=name
    st=track.strips.new(name,1,action);st.name=name
    track.mute=True
def walk(a):
    s=sin(a); c=cos(a); ph={'Hips':(0,0,4*s,0,0,.025*(1-cos(a*2))), 'Chest':(5,2*s,-5*s),'Head':(-3,0,3*s),'CapeTop':(7+4*c,-5*s,0),'CapeHem':(15+12*c,-10*s,0)}
    for ss,tag in [(1,'L'),(-1,'R')]:
        u=s*ss; lift=max(0,c*ss)
        ph['Thigh.'+tag]=(31*u,-2*ss,0)
        ph['Shin.'+tag]=(-47*lift,-2*ss,0)
        ph['Foot.'+tag]=(20*lift-11*u,0,0)
        ph['Upper.'+tag]=(-13*u,3*ss,-1)
        ph['Fore.'+tag]=(6*lift,0,-6*ss)
    return ph
clip('idle',[(1,{}),(31,{'Chest':(-3,1,-2),'Hips':(0,0,0,0,0,-.013),'Head':(1,2,-2),'Lantern':(3,-2,4),'CapeHem':(-4,7,-4)}),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
raised={'Chest':(-8,0,-12),'Upper.R':(49,-8,22),'Fore.R':(-27,10,12),'Staff':(13,0,9),'Head':(-12,0,8),'CapeHem':(15,4,0)}
sweep={'Chest':(18,0,33),'Upper.R':(67,2,-33),'Fore.R':(17,0,-12),'Staff':(38,-6,20),'Head':(3,0,-12),'CapeHem':(22,-6,15)}
clip('attack',[(1,{}),(9,raised),(15,sweep),(30,{})])
clip('prayer',[(1,{}),(9,{'Head':(26,0,4),'Chest':(16,0,0),'Fore.L':(-48,0,17),'Lantern':(22,0,-12)}),(21,{'Head':(-8,0,0),'Chest':(-6,0,0),'Upper.L':(45,0,-32),'Fore.L':(-29,0,16),'Lantern':(-28,0,12)}),(37,{})])
clip('ward',[(1,{}),(8,raised),(18,{'Chest':(-11,0,17),'Upper.R':(24,5,-30),'Fore.R':(-23,3,-4),'Staff':(-8,0,6),'Upper.L':(45,15,37),'Lantern':(0,-12,18)}),(37,{})])
clip('gentle_word',[(1,{}),(10,{'Head':(17,8,7),'Chest':(10,0,-12),'Fore.L':(-23,-35,-16),'Lantern':(18,7,9)}),(19,{'Head':(-7,1,-7),'Chest':(8,0,10),'Upper.L':(47,-7,11),'Fore.L':(32,0,-19),'Lantern':(-21,-4,11),'CapeHem':(6,13,-8)}),(35,{})])
clip('hit',[(1,{}),(5,{'Chest':(-16,3,10),'Head':(-12,-7,7),'Lantern':(-23,0,11),'Staff':(-11,-3,-6),'CapeHem':(-7,7,10)}),(16,{})])
fallen={'Root':(-80,-13,14,.01,.05,.345),'Chest':(-5,6,-13),'Head':(-17,-8,-16),'Thigh.R':(-20,7,8),'Shin.L':(-17,0,0),'Staff':(-52,7,17),'Lantern':(-17,4,12),'CapeHem':(-25,7,5)}
clip('death',[(1,{}),(13,{'Hips':(0,0,0,.03,.063,-.14),'Head':(26,0,5),'Chest':(14,-7,0),'Shin.L':(-36,0,0)}),(35,fallen),(51,fallen)])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'tikhon.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
# Preview with a separate studio lighting rig, not exported to GLB.
for t in arm.animation_data.nla_tracks:t.mute=True
bpy.context.view_layer.update()
make_mat('Studio ground',(.039,.061,.092),.81,.06)
bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,-.005));ob_from('Showcase floor','Studio ground',False)
def aim(o,p):o.rotation_euler=(Vector(p)-o.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,loc,w,c,size):
    d=bpy.data.lights.new(name,'AREA');d.energy=w;d.color=c;d.size=size
    o=bpy.data.objects.new(name,d);scene.collection.objects.link(o);o.location=loc;aim(o,(0,0,1.13))
lamp('Cold daylight',(-3.3,-4.1,4.7),580,(.69,.82,1),3.2)
lamp('Amber shield side',(2.6,-2.8,2.9),370,(1,.69,.38),2.6)
lamp('Azure rim',(1.0,2.5,4.0),900,(.35,.62,1),2.1)
lamp('Shadow fill',(-3,1,2.4),165,(.60,.70,.99),3)
d=bpy.data.cameras.new('Hero showcase'); cam=bpy.data.objects.new('Hero showcase',d);scene.collection.objects.link(cam);scene.camera=cam;d.type='ORTHO';d.ortho_scale=2.08
cam.location=(1.60,-5.7,2.76);aim(cam,(0,-.06,.91))
scene.render.engine='CYCLES';scene.cycles.use_denoising=False;scene.cycles.samples=22
scene.render.resolution_x=600;scene.render.resolution_y=700;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'Tikhon-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Tikhon.blend'),compress=True)
print('LADA_READY',len(data.bones),[(p.name,p.stat().st_size) for p in OUT.glob('Tikhon.*')])
bpy.ops.render.render(write_still=True)
print('LADA_RENDER', (OUT/'Tikhon-3D.jpg').stat().st_size)
