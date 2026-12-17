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
def tufts(center,dx,dz,bone,n,seed):
    ran=random.Random(seed)
    for i in range(n):
        t=i/n; off=(ran.random()-.5)*.045
        x,y,z=center
        p=Vector((x+dx*t+off,y+ran.uniform(-.031,.031),z+dz*t+off))
        l=ran.uniform(.063,.125); w=ran.uniform(.013,.029)
        strand('Carved fur tuft',[p,p+Vector((off,-.018,-l*.35)),p+Vector((off*1.6,-.005,-l*.73)),p+Vector((off*2,.011,-l))],[w*.67,w,w*.56,.0017],['Wolf fur dark','Wolf fur mid','Wolf fur tip'][i%3],bone,7)

# Layered fitted wool shirt and oval hide bodice; panels have their own rolled seams.
rings('Wool shirt',[(0,0,1.04,.168,.104),(0,0,1.17,.169,.114),(0,.009,1.28,.197,.123),(0,.006,1.41,.226,.139),(0,.009,1.51,.223,.118),(0,.004,1.57,.14,.088),(0,0,1.699,.074,.070)],32,'Linen cream')
rings('Russet hide corslet',[(0,0,1.09,.169,.116),(0,.005,1.17,.169,.116),(0,.006,1.28,.198,.134),(0,.001,1.41,.224,.151),(0,.01,1.52,.210,.126)],40,'Sienna suede',fn=lambda x,y,z,a,j:(x*(1+.012*cos(a*10)),y,z+.007*sin(a*5)))
for s in [-1,1]:
    chain('Leather wrap edge',[(s*.028,-.136,1.13),(s*.074,-.145,1.24),(s*.105,-.160,1.37),(s*.174,-.108,1.506)],.013,'Burnt oak leather',N=10)
    for j in range(10):
        t=j/9
        tube('Hand-bound bodice stitching',(s*(.035+t*.102),-.15-.015*sin(t*pi),1.16+.30*t),(s*(.049+t*.104),-.154-.013*sin(t*pi),1.174+.30*t),.0035,.0035,'Hemp stitch',N=5)
rings('Tooled leather belt',[(0,0,1.047,.18,.13),(0,0,1.105,.18,.13)],28,'Burnt oak leather','Hips')
for s in [-1,1]:
    for j in range(4):
        x=s*(.066+.039*j)
        prism('Embossed stamped brass belt fitting',(x,-.137+abs(x)*.25,1.077),[(-.013,-.012),(.011,-.014),(.015,.011),(-.010,.012)],.012,'Knotted brass','Hips',s*.18,bevel=.004)
sphere('Belt wolf medallion',(0,-.139,1.075),(.043,.013,.047),'Knotted brass','Hips',N=22)
for s in [-1,1]:
    poly=[(-.089,.10),(.065,.11),(.092,-.008),(.059,-.11),(0,-.14),(-.067,-.098)]
    prism('Asymmetric split leather fighting skirt',(s*.110,-.103,.935),poly,.044,'Sienna suede','Hips',s*.43,s*.08,.017)
    for j in range(6):
        z=.86+j*.024
        chain('Diamond embroidery',[(s*.108-.021,-.131,z),(s*.108,-.136,z+.014),(s*.108+.021,-.131,z),(s*.108,-.136,z-.014),(s*.108-.021,-.131,z)],.005,'Hemp stitch','Hips',6)
for s,tag in [(1,'L'),(-1,'R')]:
    p0,p1,_=bones['Upper.'+tag];_,p2,_=bones['Fore.'+tag];_,p3,_=bones['Hand.'+tag]
    tube('Wool shoulder sleeve',p0,p1,.087,.063,'Linen cream','Upper.'+tag,24)
    sphere('Rounded sleeve articulation',p1,(.062,.066,.059),'Linen cream','Upper.'+tag,N=20)
    tube('Sleeve cuff',p1,p2,.064,.047,'Skin Lada','Fore.'+tag,24)
    vec=p2-p1
    tube('Claw bracer base',p1+vec*.25,p2,.074,.057,'Burnt oak leather','Fore.'+tag,24)
    for j in range(4):
        t=.30+j*.16
        tube('Overlapping iron binding',p1+vec*t,p1+vec*(t+.069),.074-j*.004,.075-j*.004,'Smoke iron','Fore.'+tag,23)
        sphere('Claw bracer buckle',p1+vec*t+Vector((s*.069,-.01,0)),(.008,.015,.013),'Knotted brass','Fore.'+tag,N=14)
    sphere('Glove palm',p2.lerp(p3,.32),(.053,.072,.052),'Burnt oak leather','Hand.'+tag,N=20)
    for j in range(4):
        sphere('Knuckle piece',p3+Vector((-.04+j*.027,.021,.014)),(.016,.03,.021),'Skin Lada','Hand.'+tag,N=14)
    h,k,_=bones['Thigh.'+tag];_,a,_=bones['Shin.'+tag]
    tube('Dark wool trouser leg',h,k,.099,.071,'Burnt oak leather','Thigh.'+tag,25)
    sphere('Soft knee wrap',k,(.074,.070,.075),'Burnt oak leather','Shin.'+tag,N=20)
    vec=a-k
    tube('Sienna leather boot calf',k,a,.078,.059,'Sienna suede','Shin.'+tag,24)
    for j in range(5):
        t=.09+j*.15
        tube('Split boot wraps',k+vec*t+Vector((0,.005,0)),k+vec*(t+.093),.081-j*.004,.079-j*.003,'Burnt oak leather','Shin.'+tag,14)
    rings('Stitched moccasin',[(a.x,a.y-.086,0,.088,.156),(a.x,a.y-.085,.023,.091,.156),(a.x,a.y-.096,.07,.092,.146),(a.x,a.y-.026,.145,.066,.095)],24,'Burnt oak leather','Foot.'+tag)
    chain('Toe embroidery',[(a.x-.055,a.y-.169,.066),(a.x,a.y-.208,.071),(a.x+.055,a.y-.169,.066)],.005,'Hemp stitch','Foot.'+tag,8)
    # Three broad but distinct inward curved steel talons follow the hand.
    c=Vector((p3.x,p3.y,p3.z)); bn='Claw.'+tag
    for j in range(3):
        q=c+Vector((s*(-.043+j*.044),.015,.043))
        p=[q,q+Vector((0,-.092,.024)),q+Vector((s*.018,-.217,.018)),q+Vector((s*.035,-.297,-.040-j*.018))]
        strand('Talon broad forged spine',p,[.022,.025,.018,.0018],'Smoke iron',bn,12)
        chain('Honed claw cutting edge',[z+Vector((0,-.004,.012)) for z in p[1:]],.0055,'Claw edge',bn,8)

# Reworked CC0 human head topology, woman with narrow jaw and larger sharp features.
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'lada_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
HEADF=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point; x*=1-.14*exp(-((h-6.64)/.43)**2)
    return (x*.123,-(f-.62)*.122,1.981+(h-8.491)*.126)
HV=[headpos(v) for v in body]
head=add('Re-sculpted Lada head',HV,HEADF,'Skin Lada','Head',True)
head.data.materials.append(M['War pigment'])
for j,f in enumerate(HEADF):
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
    if .34<abs(x)<.68 and d>.80 and abs(h-(7.08+abs(x)*.16))<.055:
        head.data.polygons[j].material_index=1
for s in [-1,1]:
    eye=Vector(headpos((s*.3077,7.2842,1.2453)))
    sphere('Bright eyes',eye+Vector((0,.009,0)),(.016,.011,.014),'Linen cream','Head',N=18)
    sphere('Hazel iris',eye+Vector((0,-.003,.001)),(.0075,.0029,.008),'Citrine','Head',N=14)
    sphere('Dark pupil',eye+Vector((0,-.0052,.001)),(.0033,.0018,.005),'War pigment','Head',N=10)
    chain('Arched brow',[headpos((s*x,h,d)) for x,h,d in [(.14,7.443,1.343),(.25,7.502,1.326),(.36,7.485,1.257),(.50,7.414,1.196)]],.0042,'Copper braid','Head',8)
    sphere('Copper ear ring',(s*.108,.004,1.79),(.012,.012,.024),'Knotted brass','Head',N=15)
scalp=[]
for f in HEADF:
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
    if h>(7.1 if d<.65 else 7.79-.19*abs(x)):scalp.append(f)
use=sorted(set(i for f in scalp for i in f)); mp={k:i for i,k in enumerate(use)}
add('Copper braids scalp underlayer',[(HV[k][0]*1.05,HV[k][1]*1.04,HV[k][2]+.012) for k in use],[tuple(mp[i] for i in f) for f in scalp],'Copper braid','Head',True)
for s in [-1,1]:
    for j in range(15):
        t=j/14
        strand('Swept copper hair lock',[(s*(.003+.09*t),-.078+.061*t,1.941+.021*sin(t*pi)),(s*(.017+.102*t),-.035,1.988-.027*t),(s*(.055+.06*t),.039,1.963-.061*t),(s*(.087+.018*t),.089,1.875-.035*t)],[.005,.014,.017,.002],['Copper braid','Braid highlight'][j%4==0],'Head',9)
    for strand_i in range(3):
        pts=[]; radii=[]
        for j in range(42):
            t=j/41; theta=7*2*pi*t+strand_i*2*pi/3; w=.026-.014*t
            pts.append((s*(.102+.075*t+.049*sin(t*pi))+w*cos(theta), .08-.195*t+w*sin(theta),1.895-.408*t))
            radii.append(.016-.009*t)
        strand('Long plaited copper braid',pts,radii,['Copper braid','Braid highlight','Copper braid'][strand_i],'Head',8)
    tube('Braid ornate brass tie',(s*.176,-.116,1.49),(s*.178,-.121,1.466),.021,.020,'Knotted brass','Head',14)
# Asymmetric wolf face and pelt on the left shoulder: a visual signature at camera height.
for n,loc,scale,mat in [
 ('Wolf crown',(.265,-.082,1.58),(.126,.114,.104),'Wolf fur dark'),
 ('Long grey wolf muzzle',(.299,-.205,1.547),(.064,.103,.047),'Wolf fur mid'),
 ('Dark wolf nose',(.31,-.303,1.554),(.034,.026,.023),'War pigment'),
 ('Wolf lower jaw',(.297,-.206,1.505),(.057,.082,.030),'Wolf fur dark')]:
    sphere(n,loc,scale,mat,'Upper.L',N=28)
for i,s in enumerate([-1,1]):
    x=.264+s*.075
    prism('Tapered wolf ear',(x,-.014,1.666),[(-.052,-.015),(.043,-.021),(s*.021,.16)],.033,'Wolf fur dark','Upper.L',s*.14,-.27,.010)
    prism('Pale inner wolf ear',(x,-.021,1.680),[(-.024,-.009),(.024,-.013),(s*.015,.074)],.013,'Wolf fur tip','Upper.L',s*.14,-.27,.004)
    sphere('Wolf glass eye',(x+.015,-.195,1.593),(.021,.013,.012),'Citrine','Upper.L',N=16)
    for j in range(2):
        xx=.296+s*(.033+.022*j); y=-.257+j*.037
        strand('Wolf amber teeth',[(xx,y,1.527),(xx,y-.007,1.506),(xx,y-.014,1.493)],[.009,.008,.001],'Teeth','Upper.L',9)
for i in range(5):
    tufts((.13+i*.017,-.09+i*.051,1.625-i*.024),.272,-.09,'Upper.L',13,337+i)
# Woven cheek-high collar and shorter swept pelt off the right shoulder.
rings('High wolfskin collar',[(0,.018,1.515,.210,.145),(0,.018,1.57,.203,.133),(0,.019,1.623,.105,.083)],25,'Wolf fur dark')
for i in range(4):
    tufts((-.365+i*.02,.015+i*.025,1.53-i*.04),.26,-.04,'Chest',9,448+i)
# Pelt tail comprised of carved scalloped locks; weights articulate trailing flap.
for i in range(7):
    t=i/7
    for j in range(7):
        u=(j/6-.5)
        Z=1.48-.675*t+.056*u*cos(pi*t); X=.07+.17*t+u*(.39-.16*t); Y=.124+.27*t+.040*sin(u*pi)
        q=Vector((X,Y,Z)); p=[q,q+Vector((.015,.035,-.076)),q+Vector((.027,.058,-.126)),q+Vector((.017,.082,-.164))]
        mat=['Wolf fur dark','Wolf fur mid','Wolf fur tip','Wolf fur mid'][(i*3+j)%4]
        strand('Layered trailing pelt',p,[.045,.047,.034,.002],mat,'CapeTop' if i<4 else 'CapeHem',7)
for j in range(11):
    x=(-.18+j*.031)
    sphere('Necklace beads',(x,-.148-.032*sin(pi*j/10),1.49),(.008,.010,.008),'Knotted brass',N=12)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Lada_Wolfskin'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
for v in hero.data.vertices:v.co*=.88
for a,b,p in bones.values():a*=.88;b*=.88
data=bpy.data.armatures.new('Lada Skeleton')
arm=bpy.data.objects.new('Lada',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Lada skin','ARMATURE');mod.object=arm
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
clip('attack',[(1,{}),(7,{'Chest':(-8,0,-36),'Upper.R':(-18,10,36),'Fore.R':(-42,0,-38),'Head':(3,-9,24)}),(13,{'Chest':(18,0,42),'Hips':(0,0,21,0,-.076,-.049),'Upper.R':(49,-10,-34),'Fore.R':(24,0,22),'Claw.R':(3,13,16),'Head':(-12,0,-20),'CapeHem':(22,-6,-25)}),(19,{'Chest':(10,0,24),'Upper.R':(20,-16,-13)}),(29,{})])
clip('wolf_leap',[(1,{}),(8,{'Chest':(28,0,-12),'Hips':(0,0,-4,0,.048,-.19),'Thigh.L':(-28,17,0),'Thigh.R':(-23,-17,0),'Shin.L':(-45,0,0),'Shin.R':(-33,0,0),'Upper.L':(-45,10,-10),'Upper.R':(-28,-20,10)}),(14,{'Chest':(31,0,0),'Hips':(0,0,0,0,-.12,.22),'Head':(-35,0,0),'Thigh.L':(-36,10,0),'Thigh.R':(56,-5,0),'Shin.L':(-50,0,0),'Shin.R':(-39,0,0),'Upper.L':(68,17,-24),'Upper.R':(79,-12,28),'CapeHem':(38,-12,0)}),(23,{'Hips':(0,0,0,0,-.07,-.12),'Chest':(27,0,8),'Shin.L':(-30,0,0),'Shin.R':(-28,0,0)}),(34,{})])
clip('bite',[(1,{}),(8,{'Chest':(-4,0,-18),'Upper.L':(-12,15,-52),'Upper.R':(-13,-12,50),'Fore.L':(-29,0,17),'Fore.R':(-32,0,-18),'Head':(-14,0,13)}),(14,{'Chest':(32,0,10),'Hips':(0,0,0,0,-.126,-.08),'Head':(18,0,-10),'Upper.L':(60,0,24),'Upper.R':(44,0,-22),'Fore.L':(16,0,16),'Fore.R':(21,0,-19),'CapeTop':(19,5,0)}),(20,{'Chest':(22,0,-13),'Head':(13,-6,16),'Fore.R':(21,0,-25),'Fore.L':(20,0,30)}),(34,{})])
clip('pack_howl',[(1,{}),(11,{'Chest':(14,0,-9),'Head':(19,0,-5),'Hips':(0,0,0,0,0,-.082),'Fore.L':(-42,4,0),'Fore.R':(-36,-3,0)}),(23,{'Chest':(-25,0,0),'Head':(-34,0,4),'Upper.L':(22,17,-45),'Upper.R':(18,-12,44),'Fore.L':(21,0,-3),'Fore.R':(27,0,10),'CapeHem':(16,11,0)}),(35,{'Chest':(-19,0,0),'Head':(-29,2,1),'Upper.L':(17,18,-39),'Upper.R':(11,-12,39),'CapeHem':(10,-10,0)}),(52,{})])
clip('hit',[(1,{}),(5,{'Chest':(-16,3,10),'Head':(-12,-7,7),'Upper.L':(-12,10,9),'Claw.R':(-14,-3,-6),'CapeHem':(-7,7,10)}),(16,{})])
clip('death',[(1,{}),(12,{'Hips':(0,0,0,.05,.083,-.18),'Chest':(16,-9,-11),'Head':(24,7,2),'Thigh.L':(30,-3,-10),'Thigh.R':(-13,3,20),'Shin.R':(-46,0,0),'Shin.L':(-31,0,0),'Upper.L':(24,-11,-4),'Upper.R':(-18,12,16)}),(32,{'Root':(-81,-18,14,.01,.05,.348),'Chest':(-6,4,-10),'Head':(-13,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Claw.R':(-54,8,26),'Claw.L':(-12,4,10),'CapeHem':(-28,10,7)}),(49,{'Root':(-83,-19,15,.01,.052,.35),'Chest':(-6,4,-10),'Head':(-14,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Claw.R':(-54,8,26),'Claw.L':(-12,4,10),'CapeHem':(-28,10,7)})])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'lada.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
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
scene.render.filepath=str(OUT/'Lada-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Lada.blend'),compress=True)
print('LADA_READY',len(data.bones),[(p.name,p.stat().st_size) for p in OUT.glob('Lada.*')])
bpy.ops.render.render(write_still=True)
print('LADA_RENDER', (OUT/'Lada-3D.jpg').stat().st_size)
