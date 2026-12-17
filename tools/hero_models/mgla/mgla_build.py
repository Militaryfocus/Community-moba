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
B('Claw.L',(.435,-.25,1.245),(.45,-.38,1.245),'Hand.L')
B('Claw.R',(-.438,-.218,1.295),(-.49,-.33,1.6),'Hand.R')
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
def strand(name,pts,rs,mat,bn,n=8):
    pts=[Vector(p) for p in pts]; v=[]; f=[]
    for i,(p,r) in enumerate(zip(pts,rs)):
        q=(pts[min(i+1,len(pts)-1)]-pts[max(i-1,0)]).to_track_quat('Z','Y')
        v.extend(tuple(p+q@Vector((r*cos(j*2*pi/n),r*sin(j*2*pi/n)*.74,0))) for j in range(n))
    f.extend((i*n+j,i*n+(j+1)%n,(i+1)*n+(j+1)%n,(i+1)*n+j) for i in range(len(pts)-1) for j in range(n))
    f.extend([tuple(range(n-1,-1,-1)),tuple(range(len(v)-n,len(v)))])
    return add(name,v,f,mat,bn,True)
for args in [
 ('Plum wool',(.135,.068,.25),.88),('Twilight silk',(.065,.027,.12),.76),
 ('Aubergine hide',(.053,.028,.076),.52),('Violet piping',(.245,.127,.398),.74),
 ('Oxidized silver',(.27,.29,.36),.39,.72),('Obsidian',(.048,.045,.080),.31,.68),
 ('Edge',(.28,.28,.40),.28,.72),('Ritual silver',(.60,.54,.69),.51,.43),
 ('Pallor',(.40,.245,.21),.73),('Sight',(.51,.27,.87),.34,.0,.20)
]: make_mat(*args)
def torso(name,rs,mat,b='Chest'):
 return rings(name,[(0,.02,z,rx,ry) for z,rx,ry in rs],40,mat,b,fn=lambda x,y,z,t,j:(x*(1+.025*cos(t*8)),y,z+.005*sin(t*5)))
torso('Quilted midnight tunic',[(1.00,.171,.12),(1.2,.164,.101),(1.42,.202,.123),(1.56,.225,.107),(1.64,.132,.085),(1.73,.074,.071)],'Plum wool')
torso('Inner vest and knife belt',[(.94,.163,.119),(1.07,.176,.124),(1.17,.169,.109),(1.24,.170,.111)],'Aubergine hide','Hips')
for s,tag in [(1,'L'),(-1,'R')]:
 a,b,_=bones['Upper.'+tag]; c=bones['Hand.'+tag][0]
 strand('Padded elbow sleeve',[a,a.lerp(b,.35),a.lerp(b,.75),b,b.lerp(c,.15)],[.093,.103,.086,.073,.060],'Twilight silk','Upper.'+tag,22)
 strand('Violet gauntlet',[b,b.lerp(c,.25),b.lerp(c,.62),c],[.073,.086,.071,.047],'Aubergine hide','Fore.'+tag,24)
 sphere('Fitted glove',c+Vector((0,-.045,0)),(.057,.105,.05),'Aubergine hide','Hand.'+tag,N=24)
 for j in range(10):
  p=b.lerp(c,.13+j*.072)
  strand('Wrapped wrist guard',[p+Vector((.073*cos(t*pi/8),.025*sin(t*pi/8),.052*sin(t*pi/8))) for t in range(17)],[.006]*17,'Violet piping','Fore.'+tag,6)
 a,b,_=bones['Thigh.'+tag]; c=bones['Foot.'+tag][0]
 strand('Slim dyed trousers',[a,a.lerp(b,.33),b,b.lerp(c,.21)],[.106,.108,.073,.079],'Twilight silk','Thigh.'+tag,22)
 strand('Tall stitched boot',[b,b.lerp(c,.25),b.lerp(c,.72),c],[.068,.085,.081,.064],'Aubergine hide','Shin.'+tag,26)
 rings('Traveler boot',[(c.x,c.y-.050,z,rx,ry) for z,rx,ry in [(.005,.071,.151),(.03,.078,.152),(.07,.078,.144),(.12,.068,.11),(.18,.059,.081)]],32,'Aubergine hide','Foot.'+tag)
 for j in range(14):
  p=b.lerp(c,.06+j*.058)
  tube('Boot lacing',p+Vector((-.029,-.070,0)),p+Vector((.029,-.07,-.018)),.0036,.0036,'Violet piping','Shin.'+tag,7)
 for j in range(6):
  p=Vector((s*(.22+j*.013),-.045+j*.003,1.58-j*.030))
  prism('Swept beetle shoulder scale',p,[(-.072,-.025),(-.038,.052),(.039,.039),(.074,.006),(.031,-.040),(-.022,-.043)],.044,'Obsidian','Upper.'+tag,lean=-.55,bevel=.004)
  tube('Skarn shoulder engraving',p+Vector((-.04,-.006,.013)),p+Vector((.036,-.006,.016)),.004,.003,'Oxidized silver','Upper.'+tag,8)
 x=c.x; y0=bones['Hand.'+tag][0].y-.100; z0=bones['Hand.'+tag][0].z
 origin=(bones['Hand.'+tag][0].x,y0,z0)
 blade=[(-.026,.00),(-.045,.076),(-.024,.31),(s*.070,.49),(s*.069,.368),(.045,.15),(.030,.00)]
 h=prism('Hooked dusk knife '+tag,origin,blade,.018,'Obsidian','Claw.'+tag,lean=.94,bevel=.009)
 for j in range(1,len(blade)-1):
  u,v=blade[j];u2,v2=blade[j+1]
  tube('Forged silver knife edge',(origin[0]+u,y0-sin(.94)*v,z0+cos(.94)*v),(origin[0]+u2,y0-sin(.94)*v2,z0+cos(.94)*v2),.004,.003,'Edge','Claw.'+tag,8)
 strand('Rope knife grip',[(origin[0],y0+.115,z0-.045),origin],[.026,.023],'Plum wool','Claw.'+tag,18)
 prism('Forked knife crossguard',origin,[(-.075,-.028),(-.072,.005),(-.032,.023),(.046,.014),(.073,.035),(.064,-.017),(.03,-.034)],.046,'Oxidized silver','Claw.'+tag,lean=.94,bevel=.006)
# V-shaped woven wraps and three staggered rows of embroidery. Pattern is geometry and survives export.
for s in [-1,1]:
 for j in range(5):
  chain('Overlapping folded chest scarf',[(s*.014,-.131,1.28+j*.028),(s*.072,-.153,1.36+j*.026),(s*.142,-.124,1.45+j*.025),(s*.197,-.085,1.49+j*.025)],.014,'Violet piping' if j in (0,4) else 'Twilight silk',N=13)
 for j in range(34):
  t=j/33; x=s*(.03+.139*t); y=-.130+.053*t*t; z=1.27+.255*t
  tube('Silver arrow-thread',(x,y,z),(x+s*.009,y-.003,z+.010),.0029,.0022,'Ritual silver',N=8)
for j in range(20):
 t=j*pi/10
 h=(.175*cos(t),.02+.122*sin(t),1.032)
 prism('Stamped belt lamella',h,[(-.021,-.025),(-.022,.022),(0,.037),(.022,.022),(.021,-.025),(0,-.034)],.014,'Obsidian','Hips',yaw=t+pi/2,bevel=.004)
 if j>=9:
  sphere('Silver belt stud',(h[0],h[1]-.012,h[2]),(.007,.005,.007),'Oxidized silver','Hips',N=18)
prism('Dawnless-court clasp',(0,-.158,1.19),[(0,-.066),(.043,0),(0,.065),(-.043,0)],.018,'Oxidized silver',bevel=.008)
prism('Embedded amethyst',(0,-.168,1.19),[(0,-.026),(.018,0),(0,.026),(-.018,0)],.014,'Sight',bevel=.004)
# Broad back scarf leaves, two independently animated sections.
for s in [-1,1]:
 for j in range(11):
  t=j/10; x=s*(.060+j*.012); z=1.55-t*.154
  strand('Hemmed upper scarf leaf',[(x,.122,z),(x*.95,.18,z-.10),(x*.82,.23,z-.27),(x*.65,.261,z-.42)],[.026,.034,.027,.012],'Twilight silk' if j%3 else 'Plum wool','CapeTop',14)
 for j in range(8):
  x=s*(.015+j*.017); z=1.18-j*.016
  strand('Trailing shadow scarf',[(x,.251,z),(x+s*.051,.306,z-.154),(x+s*.079,.348,z-.36),(x+s*.06,.426,z-.50)],[.035,.035,.026,.004],'Plum wool' if j%3 else 'Violet piping','CapeHem',15)
# The face is original stylization of CC0 topology. An open-front tapered hood and tightly wrapped mask.
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'mgla_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
HEADF=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
 x,h,f=point; return (x*.123,-(f-.62)*.122,1.981+(h-8.491)*.126)
add('Re-sculpted masked human face',[headpos(v) for v in body],HEADF,'Pallor','Head',True)
# Quilted hood wraps the crown but leaves the brow visible. It has a real front lining, not a hollow cutout texture.
sphere('Close hood crown',(0,.037,1.849),(.128,.134,.161),'Twilight silk','Head',N=36)
sphere('Pointed upper hood',(0,.077,1.933),(.088,.098,.090),'Plum wool','Head',N=32)
for s in [-1,1]:
 pts=[(0,-.065,1.973),(s*.061,-.099,1.965),(s*.106,-.101,1.899),(s*.113,-.083,1.839),(s*.102,-.073,1.767),(s*.071,-.069,1.689)]
 strand('Tailored hood rim',pts,[.014,.016,.018,.02,.025,.018],'Violet piping','Head',18)
 eye=Vector(headpos((s*.3077,7.2842,1.2453)))
 sphere('Eyes in shadow',eye+Vector((0,.005,0)),(.014,.007,.010),'Ritual silver','Head',N=20)
 sphere('Lavender iris',eye+Vector((0,-.002,0)),(.006,.0028,.006),'Sight','Head',N=16)
 strand('Black brow under the hood',[eye+Vector((-.018,-.003,.014)),eye+Vector((-.005,-.004,.017)),eye+Vector((.008,-.004,.019)),eye+Vector((.017,.002,.013))],[.002,.003,.003,.0015],'Twilight silk','Head',8)
for j in range(8):
 z=1.708+j*.010
 strand('Face and neck wrap',[(-.099,-.059,z),(-.056,-.099,z+.008),(0,-.115,z+.015),(.055,-.099,z+.008),(.099,-.059,z)],[.010,.016,.015,.017,.013],'Plum wool' if j%3==0 else 'Twilight silk','Head',20)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Mgla_Veilknife'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
for v in hero.data.vertices:v.co*=.88
for a,b,p in bones.values():a*=.88;b*=.88
data=bpy.data.armatures.new('Mgla Skeleton')
arm=bpy.data.objects.new('Mgla',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Mgla skin','ARMATURE');mod.object=arm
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
clip('idle',[(1,{}),(31,{'Chest':(-2,1,-2),'Hips':(0,0,0,0,0,-.017),'Head':(1,2,-2),'CapeTop':(3,3,3),'CapeHem':(-4,7,-4),'Claw.L':(2,0,-2)}),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(5,{'Chest':(-8,0,-34),'Upper.R':(-24,17,39),'Fore.R':(-39,9,-29)}),(11,{'Chest':(18,0,45),'Hips':(0,0,18,0,-.091,-.063),'Upper.R':(56,-15,-40),'Fore.R':(22,0,35),'Claw.R':(9,12,23),'CapeHem':(22,-6,-25)}),(17,{'Chest':(13,0,22),'Upper.R':(24,-11,-18)}),(23,{})])
clip('shadow_throw',[(1,{}),(6,{'Hips':(0,0,-16,0,.029,-.15),'Chest':(21,0,23),'Upper.L':(-48,-24,-41),'Fore.L':(-27,20,45),'Head':(-19,-8,-16)}),(11,{'Hips':(0,0,6,0,-.07,-.126),'Chest':(18,0,-33),'Upper.L':(62,23,29),'Fore.L':(31,-4,-27),'Claw.L':(5,15,34),'CapeHem':(31,11,30)}),(18,{'Chest':(24,0,-14),'Fore.L':(21,0,-15),'Thigh.R':(27,0,0)}),(29,{})])
clip('mist_strike',[(1,{}),(5,{'Hips':(0,0,0,0,.04,-.207),'Chest':(39,0,-8),'Thigh.L':(24,0,12),'Shin.L':(-40,0,0),'Upper.L':(-33,-9,-41),'Upper.R':(-40,22,32)}),(12,{'Hips':(0,0,0,0,-.129,-.115),'Chest':(34,0,13),'Upper.R':(64,-15,-50),'Upper.L':(61,14,50),'Fore.R':(13,-6,-22),'Fore.L':(15,9,24),'CapeHem':(23,-12,-30)}),(20,{'Chest':(16,0,20),'Upper.R':(36,0,-18),'Upper.L':(23,0,22)}),(30,{})])
clip('dissolve',[(1,{}),(8,{'Chest':(17,0,-12),'Head':(-9,0,11),'Fore.L':(-55,4,36),'Fore.R':(-49,-6,-36)}),(18,{'Hips':(0,0,-22,.067,.067,-.192),'Chest':(40,0,5),'Head':(16,8,-3),'Upper.L':(29,12,21),'Upper.R':(30,-16,-23),'Fore.L':(-7,13,16),'Fore.R':(-9,-12,-17),'CapeTop':(33,8,21),'CapeHem':(40,10,30)}),(27,{'Hips':(0,0,-8,.026,.031,-.108),'Head':(9,3,7),'CapeHem':(12,-14,6)}),(40,{})])
clip('hit',[(1,{}),(4,{'Chest':(-13,10,15),'Head':(-14,7,-11),'Hips':(0,0,7,.023,.04,-.057),'Upper.L':(-17,10,11),'Claw.R':(-17,-8,-9),'CapeHem':(-10,8,14)}),(15,{})])
clip('death',[(1,{}),(10,{'Hips':(7,-9,21,.065,.09,-.284),'Chest':(23,7,-14),'Head':(20,-8,-8),'Thigh.L':(28,-3,-14),'Thigh.R':(-16,11,16),'Shin.R':(-46,0,0),'Shin.L':(-39,0,0)}),(30,{'Root':(-73,-24,24,.04,.16,.28),'Chest':(-12,10,-16),'Head':(-17,-9,-16),'Thigh.L':(13,-10,-9),'Thigh.R':(-17,8,23),'Shin.L':(-14,0,0),'Shin.R':(-33,0,0),'Claw.R':(-47,12,21),'CapeHem':(-24,17,9)}),(46,{'Root':(-84,-23,27,.05,.17,.31),'Head':(-18,-10,-13),'Shin.R':(-35,0,0),'CapeHem':(-26,18,7)})])
# Wide, fast blade releases and a guarded, low fade connected to the inherited rig.
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'mgla.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
# Preview with a separate studio lighting rig, not exported to GLB.
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(21)
show={'Hips':(0,0,-13,0,0,-.052),'Chest':(13,-6,16),'Head':(-12,3,-12),'Upper.L':(23,9,-23),'Fore.L':(22,0,-12),'Claw.L':(-4,7,9),'Upper.R':(34,-17,31),'Fore.R':(27,0,8),'Claw.R':(7,0,-8),'CapeTop':(7,-2,-5),'CapeHem':(16,-12,-12)}
for bone in arm.pose.bones:
    bone.rotation_mode='QUATERNION'
    bone.rotation_quaternion=rot(bone.name,show.get(bone.name,(0,0,0))[:3])
    if bone.name=='Hips':bone.location=.88*arm.data.bones[bone.name].matrix_local.to_quaternion().inverted() @ Vector(show['Hips'][3:])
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
scene.render.engine='CYCLES';scene.cycles.use_denoising=False;scene.cycles.samples=40
scene.render.resolution_x=600;scene.render.resolution_y=700;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'Mgla-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Mgla.blend'),compress=True)
print('MGLA_READY',len(data.bones),[(p.name,p.stat().st_size) for p in OUT.glob('Mgla.*')])
bpy.ops.render.render(write_still=True)
print('MGLA_RENDER', (OUT/'Mgla-3D.jpg').stat().st_size)
