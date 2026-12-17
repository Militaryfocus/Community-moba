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
# Granite guardian of the oldest gate: slate stone, charred iron, mineral seams.
for spec in [
 ('Slate',(.135,.15,.19),.79,.02),('Mica',(.23,.248,.29),.72,.09),('Shale',(.061,.074,.102),.83,.01),
 ('Granite #8c8f99',(.262,.275,.318),.77,.06),('Smoky talc',(.355,.36,.38),.70,.03),
 ('Iron',(.05,.074,.09),.47,.72),('Silver',(.28,.33,.365),.42,.65),('Brass',(.31,.22,.123),.57,.51),
 ('Ash cloth',(.13,.105,.075),.94),('Woad linen',(.09,.122,.163),.93),('Mineral light',(.18,.47,.47),.36,.1,1.3),
 ('Rift',(.034,.042,.063),.89),('Ochre',(.49,.328,.15),.77),('Ground',(.021,.029,.045),.76)]:
    make_mat(*spec)
# Tiled mineral grain drives PBR roughness; the atlas is generated and packed
# into the GLB so the same shading survives import without a custom shader.
TEX=128
grain=bpy.data.images.new('Generated mineral micro-roughness',TEX,TEX,alpha=False)
grain.colorspace_settings.name='Non-Color'
samples=[]
trng=random.Random(741)
for y in range(TEX):
    for x in range(TEX):
        u,v=2*pi*x/TEX,2*pi*y/TEX
        val=.75+.06*sin(3*u+5*v)+.048*sin(13*u-11*v)+.09*(trng.random()-.5)
        samples.extend((val,val,val,1.0))
grain.pixels.foreach_set(samples)
grain.pack()
for nm in ['Slate','Mica','Shale','Granite #8c8f99','Smoky talc']:
    m=M[nm]; im=m.node_tree.nodes.new('ShaderNodeTexImage');im.image=grain
    ch=m.node_tree.nodes.new('ShaderNodeSeparateColor')
    m.node_tree.links.new(im.outputs['Color'],ch.inputs[0])
    m.node_tree.links.new(ch.outputs['Green'],m.node_tree.nodes.get('Principled BSDF').inputs['Roughness'])
bones={}
def B(n,a,b,p=None): bones[n]=(Vector(a),Vector(b),p)
B('Root',(0,0,0),(0,0,.24))
B('Hips',(0,0,.80),(0,0,1.0),'Root')
B('Chest',(0,0,1.0),(0,0,1.36),'Hips')
B('Head',(0,-.055,1.43),(0,-.055,1.72),'Chest')
B('Mantle',(0,.17,1.45),(0,.23,.96),'Chest')
B('MantleHem',(0,.23,.96),(0,.21,.49),'Mantle')
for s,t in ((1,'L'),(-1,'R')):
    a=(s*.272,.017,1.43); b=(s*.45,.072,1.17); c=(s*.55,-.15,1.02)
    B('Upper.'+t,a,b,'Chest'); B('Fore.'+t,b,c,'Upper.'+t)
    B('Hand.'+t,c,(s*.56,-.27,.99),'Fore.'+t)
    h=(s*.147,.02,.79);k=(s*.205,-.025,.40);j=(s*.229,.008,.13)
    B('Thigh.'+t,h,k,'Hips'); B('Shin.'+t,k,j,'Thigh.'+t)
    B('Foot.'+t,j,(s*.24,-.19,.06),'Shin.'+t)
B('Gateplate',(0,-.18,1.24),(0,-.25,1.40),'Chest')
B('Oathstone',(0,-.095,.69),(0,-.12,.51),'Hips')

def rock(name, center, size, bone, seed, n=18, levels=11, palette=('Slate','Granite #8c8f99','Mica','Shale','Smoky talc'), turn=0):
    r=random.Random(seed)
    xx,yy,zz=center; dx,dy,dz=size
    rr=[r.uniform(.91,1.075) for _ in range(n)]
    v=[(xx,yy,zz-dz*.97)]
    for j in range(1,levels):
        t=pi*j/levels; height=-cos(t)
        for i in range(n):
            angle=2*pi*i/n + (j%2)*pi/n + turn
            # Broad, somewhat squared profile, with irregular sediment terraces.
            def cub(u): return math.copysign(abs(u)**.65,u)
            radius=sin(t)**.68*rr[i]*r.uniform(.977,1.023)
            v.append((xx+dx*cub(cos(angle))*radius,yy+dy*cub(sin(angle))*radius,zz+dz*(height+r.uniform(-.016,.016))))
    v.append((xx,yy,zz+dz*.99))
    ff=[(0,1+(i+1)%n,1+i) for i in range(n)]
    for j in range(levels-2):
        a=1+j*n;b=a+n
        for i in range(n):
            q=(i+1)%n
            ff.extend([(a+i,a+q,b+i),(a+q,b+q,b+i)] if j%2==0 else [(a+i,a+q,b+q),(a+i,b+q,b+i)])
    ff.extend([(len(v)-1,1+(levels-2)*n+i,1+(levels-2)*n+(i+1)%n) for i in range(n)])
    o=add(name,v,ff,palette[0],bone)
    for k in palette[1:]:o.data.materials.append(M[k])
    uv=o.data.uv_layers.new(name='UVMap')
    for loop in o.data.loops:
        x,y,z=v[loop.vertex_index]
        uv.data[loop.index].uv = (x*2.7+y*1.95,z*3.1+y*1.1)
    for f in o.data.polygons:
        c=f.center
        hz=sum(v[i][2] for i in f.vertices)/len(f.vertices)-zz
        chance=(sin(hz*45 + sum(v[i][0]+v[i][1] for i in f.vertices)*7/len(f.vertices))+1)*.34+r.random()*.32
        f.material_index=0 if chance<.52 else 1 if chance<.77 else 2 if chance<.90 else 3 if chance<.98 else 4
    return o

rock('Furnace-hewn torso',(0,.014,1.20),(.29,.194,.27),'Chest',901,28,21)
rock('Lower breast stabilizer',(0,.03,1.00),(.227,.163,.16),'Chest',62,22,17)
rock('Pelvis, dark mortar',(0,.02,.80),(.245,.148,.156),'Hips',808,22,16)
# Great horizontal shield-silhouette: asymmetrical cairn pauldrons.
for s,t in ((1,'L'),(-1,'R')):
    U='Upper.'+t;F='Fore.'+t;H='Hand.'+t;T='Thigh.'+t;S='Shin.'+t;P='Foot.'+t
    rock('Shoulder gable '+t,(s*.351,.026,1.462),(.193,.201,.137 if s==1 else .185),U,100+s,26,17,turn=.15*s)
    for i in range(3):
        rock('Overlapping slate shoulder '+t,(s*(.325+i*.083),.012+i*.024,1.49-i*.06),(.107,.189-i*.025,.083),U,105+s+i,14,9)
    rock('Upper arm '+t,(s*.414,.048,1.255),(.116,.115,.172),U,151+s,22,14)
    sphere('Arm elbow socket',(s*.457,.052,1.175),(.104,.105,.114),'Iron',F,N=20)
    rock('Forearm monolith '+t,(s*.519,-.051,1.099),(.143,.158,.138),F,222+s,24,17)
    rock('Stone fist '+t,(s*.564,-.202,1.002),(.113,.097,.097),H,189+s,20,13)
    for i in range(4):
        rock('Squared knuckle '+t,(s*(.494+i*.045),-.27,.988-i*.005),(.029,.032,.045),H,330+i+s,13,9)
    rock('Ancient cuisse '+t,(s*.181,.006,.617),(.13,.137,.214),T,404+s,22,17)
    rock('Kneecap '+t,(s*.202,-.113,.404),(.105,.080,.098),S,404+s,17,14)
    rock('Pillar shin '+t,(s*.227,.016,.276),(.106,.123,.179),S,448+s,22,15)
    rock('Block heel '+t,(s*.228,-.071,.088),(.132,.195,.086),P,522+s,25,15)
    # Bronze staples fuse living stone sections. Dark grooves stay legible top-down.
    for i in range(4):
        x=s*(.475+i*.036); z=1.126-abs(i-1)*.025
        chain('Forearm inlaid staple '+t,[(x,-.183,z-.044),(x,-.205,z),(x,-.179,z+.039)],.006,'Brass',F,9)
    for z in (.30,.225,.161):
        chain('Hammered shin guard stripes '+t,[(s*.139,-.043,z),(s*.220,-.106,z+.046),(s*.31,-.053,z)],.011,'Silver',S,8)
    for i in range(3):
        x=s*(.15+.065*i); sphere('Toe forged nail',(x,-.246,.077),(.019,.017,.017),'Iron',P,N=13)
# Sculptural hood and face seen skimming the helmet, split brows and two mineral eyes.
rock('Death mask skull',(0,-.044,1.564),(.137,.139,.174),'Head',522,26,18,palette=('Granite #8c8f99','Mica','Smoky talc','Slate','Shale'))
rock('Nasal ridge',(0,-.164,1.551),(.041,.052,.049),'Head',799,14,9)
rock('Broad hewn jaw',(0,-.116,1.463),(.113,.077,.055),'Head',788,18,11)
for s in [-1,1]:
    chain('Cantilever eyelid',[(s*.034,-.175,1.585),(s*.078,-.162,1.598),(s*.120,-.13,1.591)],.017,'Granite #8c8f99','Head',9)
    sphere('Dark eye socket',(s*.062,-.17,1.573),(.041,.024,.016),'Rift','Head',N=16)
    sphere('Amber-mineral pupil',(s*.061,-.19,1.575),(.022,.008,.007),'Mineral light','Head',N=14)
    rock('Angular temple',(s*.127,-.033,1.57),(.034,.104,.104),'Head',712+s,14,10)
chain('Frown incision',[(-.067,-.168,1.488),(-.017,-.188,1.477),(.036,-.184,1.479),(.068,-.165,1.49)],.006,'Rift','Head',8)
# Inscribed iron gate breastplate; nested angular sun wheel, a prominent pass rune.
def frets(name,c,w,h,body='Gateplate',r=.006):
    x,y,z=c
    q=[(x-w,y,z),(x,y,z+h),(x+w,y,z),(x,y,z-h),(x-w,y,z)]
    chain(name,q,r,'Brass',body,8)
iron=[(-.15,.15),(-.224,.073),(-.179,-.082),(-.097,-.158),(0,-.184),(.098,-.158),(.179,-.082),(.224,.073),(.151,.15)]
prism('Forged gate-mask',(0,-.227,1.208),iron,.088,'Iron','Gateplate',bevel=.014)
frets('Silver and brass sun ring',(0,-.253,1.231),.124,.126,r=.008)
frets('Nested inscription',(0,-.261,1.231),.079,.083,r=.006)
sphere('Turquoise stone in socket',(0,-.266,1.231),(.050,.021,.051),'Mineral light','Gateplate',N=24)
for s in [-1,1]:
  for n in range(3):
    ax=s*(.125+n*.024);z=1.203+n*.041
    chain('Hinged panel inlay',[(ax,-.244,z),(ax+s*.036,-.244,z+.020),(ax+s*.018,-.244,z+.041)],.005,'Silver','Gateplate')
    sphere('Hand hammered gate pin',(s*.163,-.244,1.165+n*.067),(.012,.008,.014),'Brass','Gateplate',N=14)
# Broad layered woven stole hangs down his back, with articulated hem and embroidery.
for i in range(5):
    rows=[]
    for j in range(18):
        t=j/17
        width=.285*(1-t)+.233*t
        z=1.395-t*.79+(i-2)**2*.008
        y=.159+.086*sin(t*pi/2)+.007*cos(i*pi)
        ww=width*.19
        x=(i-2)*width*.36
        rows.append((x,y,z,ww,.014))
    rings('Five broad woven back panels',rows,12,'Woad linen' if i%2 else 'Ash cloth','Mantle')
    for s in [-1,1]:
        chain('Couching on linen panel',[(r[0]+s*r[3]*.87,r[1]+.014,r[2]) for r in rows],.004,'Ochre','Mantle',7)
for i in range(5):
    x=(i-2)*.083
    for j in range(2):
        frets('Embroidered solar hallmark',(x,.251,.681+j*.062),.025,.025,'Mantle',.004)
    tube('Cast bronze hem drop',(x,.235,.619),(x,.235,.565-.007*abs(i-2)),.019,.009,'Brass','Mantle',10)
# Mineral seams and forged relief: graphic areas on shoulders and gauntlets.
for side,t in ((1,'L'),(-1,'R')):
    u='Upper.'+t; f='Fore.'+t
    rock('Shoulder-facing socket '+t,(side*.377,-.139,1.509),(.138,.073,.105),u,399+side,24,16,
      palette=('Iron','Slate','Rift','Iron','Slate'))
    frets('Shoulder hammered sun '+t,(side*.377,-.218,1.509),.094,.068,u,.008)
    frets('Shoulder inset '+t,(side*.377,-.23,1.509),.048,.038,u,.005)
    rock('Gauntlet plaque '+t,(side*.518,-.139,1.124),(.107,.081,.090),f,406+side,22,17,
      palette=('Iron','Slate','Rift','Iron','Slate'))
    frets('Gauntlet diamond '+t,(side*.53,-.216,1.137),.063,.055,f,.006)
    for i in range(3):
        sphere('Old shoulder tally '+t,(side*(.331+i*.039),-.214,1.46+i*.018),(.015,.011,.014),'Brass',u,N=13)
    for j in range(2):
        yy=-.122+j*.047
        chain('Oblique stone rim '+t,[(side*.496,yy,1.526),(side*.516,yy+.023,1.484),(side*.514,yy+.052,1.443)],.009,'Brass',u,9)
rock('Chiselled crown inset',(0,-.076,1.665),(.096,.097,.068),'Head',725,20,13,
    palette=('Iron','Slate','Rift','Iron','Slate'))
frets('Mineral glyph on brow',(0,-.176,1.652),.040,.04,'Head',.006)
# Cast joint pivots are more legible than exposed nubs on the side profile.
for side,t in ((1,'L'),(-1,'R')):
    sphere('Forged elbow pivot '+t,(side*.517,.058,1.175),(.043,.082,.084),'Iron','Fore.'+t,N=20)
    sphere('Bronze elbow core '+t,(side*.556,.058,1.175),(.015,.043,.046),'Brass','Fore.'+t,N=16)
# Suspended guardian seal, riveted key, oath tabs.
rock('Waist oath plaque',(0,-.177,.762),(.108,.043,.074),'Hips',619,20,11)
frets('Keeper mark',(0,-.224,.76),.08,.044,'Hips',.007)
for s in [-1,1]:
    for j in range(3):
        x=s*(.066+j*.047); z=.701+j*.014
        prism('Embossed bronze belt drop',(x,-.174,z),[(-.019,0),(.018,0),(.016,-.11),(0,-.13),(-.015,-.113)],.020,'Brass','Oathstone',bevel=.003)
        frets('Mark upon belt drop',(x,-.181,z-.076),.009,.020,'Oathstone',.003)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Granit_Stonework'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
data=bpy.data.armatures.new('Granit Skeleton')
arm=bpy.data.objects.new('Granit',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Granit skin','ARMATURE');mod.object=arm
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
        bone.location=arm.data.bones[bone.name].matrix_local.to_quaternion().inverted() @ v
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
    s=sin(a); c=cos(a); ph={'Hips':(0,0,4*s,0,0,.025*(1-cos(a*2))), 'Chest':(5,2*s,-5*s),'Head':(-3,0,3*s),'Mantle':(7+4*c,-5*s,0),'MantleHem':(15+12*c,-10*s,0)}
    for ss,tag in [(1,'L'),(-1,'R')]:
        u=s*ss; lift=max(0,c*ss)
        ph['Thigh.'+tag]=(31*u,-2*ss,0)
        ph['Shin.'+tag]=(-47*lift,-2*ss,0)
        ph['Foot.'+tag]=(20*lift-11*u,0,0)
        ph['Upper.'+tag]=(-13*u,3*ss,-1)
        ph['Fore.'+tag]=(6*lift,0,-6*ss)
    return ph
def crouch(z=-.1):
    return {'Hips':(0,0,0,0,.025,z),'Chest':(19,0,0),'Head':(-12,0,0),'Thigh.L':(21,0,-12),'Thigh.R':(21,0,12),'Shin.L':(-31,0,0),'Shin.R':(-31,0,0),'Foot.L':(10,0,0),'Foot.R':(10,0,0)}
def slam():
    p=crouch(-.15);p.update({'Chest':(37,4,0),'Head':(-26,0,0),'Upper.L':(58,8,2),'Upper.R':(60,-8,-2),'Fore.L':(40,0,-7),'Fore.R':(40,0,7),'MantleHem':(22,0,0)});return p
clip('idle',[(1,{}),(38,{'Hips':(0,0,0,0,0,-.018),'Chest':(2,-3,2),'Head':(-4,3,-4),'Fore.L':(7,3,2),'Mantle':(2,2,2)}),(73,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(9,{'Chest':(-8,-11,-30),'Upper.R':(-38,-12,-15),'Fore.R':(-35,0,9),'Head':(4,4,28)}),(16,{'Hips':(0,0,12,0,-.04,-.048),'Chest':(21,6,36),'Upper.R':(59,12,48),'Fore.R':(15,-9,11),'Mantle':(12,4,-21),'Head':(-12,-2,-27)}),(24,{'Chest':(11,0,7),'Fore.R':(-9,0,10)}),(34,{})])
clip('ram',[(1,{}),(7,crouch(-.12)),(13,{'Hips':(0,0,0,0,-.116,-.073),'Chest':(38,-13,-10),'Head':(-21,-3,10),'Upper.L':(55,-12,22),'Fore.L':(76,0,-12),'Upper.R':(7,15,-9),'Thigh.L':(34,0,0),'Thigh.R':(-26,0,0),'Shin.L':(-38,0,0),'Mantle':(32,0,-10),'Oathstone':(17,0,0)}),(23,{'Chest':(19,-6,-10),'Upper.L':(25,0,18)}),(32,{})])
clip('stone_skin',[(1,{}),(9,{'Chest':(10,0,0),'Head':(9,0,0),'Upper.L':(35,0,-28),'Upper.R':(37,0,28),'Fore.L':(76,31,-13),'Fore.R':(74,-31,13)}),(20,{'Hips':(0,0,0,0,0,-.06),'Chest':(-12,0,0),'Head':(-13,0,0),'Upper.L':(23,3,32),'Upper.R':(23,-3,-32),'Fore.L':(-12,0,14),'Fore.R':(-12,0,-14),'Gateplate':(-4,0,0)}),(43,{'Chest':(-4,0,0),'Upper.L':(7,0,7),'Upper.R':(7,0,-7)}),(54,{})])
clip('quake',[(1,{}),(11,{'Chest':(-14,0,0),'Head':(-11,0,0),'Upper.L':(128,-14,-15),'Upper.R':(126,14,15),'Fore.L':(37,0,21),'Fore.R':(37,0,-21),'Hips':(0,0,0,0,0,.035)}),(18,slam()),(24,slam()),(48,{})])
clip('hit',[(1,{}),(5,{'Chest':(-17,5,10),'Hips':(0,0,0,0,.029,-.021),'Head':(-21,-5,-9),'Upper.L':(-8,5,-12),'Upper.R':(12,-5,-14),'Mantle':(-8,0,10)}),(17,{})])
clip('death',[(1,{}),(13,{'Hips':(0,0,0,.03,0,-.23),'Chest':(26,-16,-15),'Thigh.L':(45,0,-12),'Shin.L':(-59,0,0),'Shin.R':(-55,0,0),'Head':(28,0,-10)}),(28,{'Root':(-69,-31,12,.04,.05,.22),'Chest':(-13,-3,-9),'Upper.R':(15,0,-29),'Upper.L':(11,0,29),'Shin.L':(-10,0,12),'Shin.R':(-18,10,0)}),(47,{'Root':(-79,-29,13,.08,.08,.26),'Chest':(-13,-3,-9),'Upper.R':(16,0,-29),'Upper.L':(11,0,29),'Shin.L':(-10,0,12),'Shin.R':(-18,10,0)})])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'granit.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
hero.data.calc_loop_triangles()
print('GRANIT_METRICS',len(hero.data.loop_triangles),len(data.bones),flush=True)
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(1)
def aim(o,p):o.rotation_euler=(Vector(p)-o.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,loc,w,c,size):
    d=bpy.data.lights.new(name,'AREA');d.energy=w;d.color=c;d.size=size
    o=bpy.data.objects.new(name,d);scene.collection.objects.link(o);o.location=loc;aim(o,(0,0,.98))
lamp('Sun',(-3,-4,4),490,(.85,.89,1),3.4)
lamp('Gold',(2,-3,2),195,(1,.80,.52),2.6)
lamp('River',(1,2.5,3),370,(.52,.88,1),2.2)
bpy.ops.mesh.primitive_circle_add(vertices=96,radius=1.25,fill_type='NGON',location=(0,0,-.008));ob_from('Slate studio base','Ground',False)
d=bpy.data.cameras.new('Battle study');c=bpy.data.objects.new('Battle study',d);scene.collection.objects.link(c);scene.camera=c;d.type='ORTHO';d.ortho_scale=2.28
c.location=(2.65,-6.5,4.35);aim(c,(0,0,.92))
scene.render.engine='CYCLES';scene.cycles.samples=45;scene.cycles.use_denoising=False
scene.render.threads_mode='FIXED';scene.render.threads=3
scene.render.resolution_x=660;scene.render.resolution_y=740;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'granit-preview.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Granit.blend'),compress=True)
bpy.ops.render.render(write_still=True)
