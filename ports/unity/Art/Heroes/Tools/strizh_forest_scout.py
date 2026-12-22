import bpy, math, mathutils, pathlib, json, random
from mathutils import Vector, Quaternion
from math import sin,cos,pi,exp
import os
OUT=pathlib.Path(os.environ.get('RUBEZH_ART_OUT', pathlib.Path(__file__).resolve().parent))
OUT.mkdir(parents=True,exist_ok=True)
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
B('Bow',(.435,-.25,1.245),(.45,-.38,1.245),'Hand.L')
B('Arrow',(-.438,-.218,1.295),(-.49,-.33,1.6),'Hand.R')
B('BowDraw',(.47,-.274,1.245),(.44,-.16,1.245),'Bow')
def strand(name,pts,rs,mat,bn,n=8):
    pts=[Vector(p) for p in pts]; v=[]; f=[]
    for i,(p,r) in enumerate(zip(pts,rs)):
        q=(pts[min(i+1,len(pts)-1)]-pts[max(i-1,0)]).to_track_quat('Z','Y')
        v.extend(tuple(p+q@Vector((r*cos(j*2*pi/n),r*sin(j*2*pi/n)*.74,0))) for j in range(n))
    f.extend((i*n+j,i*n+(j+1)%n,(i+1)*n+(j+1)%n,(i+1)*n+j) for i in range(len(pts)-1) for j in range(n))
    f.extend([tuple(range(n-1,-1,-1)),tuple(range(len(v)-n,len(v)))])
    return add(name,v,f,mat,bn,True)
for args in [
 ('River teal',(.058,.225,.173),.76,0),('Deep teal',(.025,.073,.064),.81,0),
 ('Sage silk',(.17,.218,.14),.82,0),('Faded jade',(.255,.39,.245),.63,0),
 ('Polished bronze',(.42,.266,.107),.31,.64),('Sooted leather',(.046,.025,.014),.78,0),
 ('Warm leather',(.17,.072,.036),.76,0),('Linen thread',(.72,.597,.373),.84,0),
 ('Slate',(.129,.151,.152),.35,.67),('Bright horn',(.35,.207,.10),.54,0),
 ('Beeswax darkwood',(.11,.054,.022),.42,0),('Ash grey fletching',(.22,.31,.236),.86,0),
 ('Fletching ivory',(.69,.64,.48),.88,0),('Skin Strizh',(.39,.195,.122),.60,0),
 ('Dark brows',(.046,.018,.009),.74,0),('Limestone eye',(.42,.39,.345),.72,0),
 ('Jade glass',(.09,.58,.54),.25,.25,.18)]:
 make_mat(*args)
make_mat('Oat mantle linen',(.59,.516,.354),.79)
make_mat('Pine oilcloth',(.036,.104,.077),.59)
make_mat('Cinnabar fletching',(.48,.091,.063),.75)
make_mat('Brushed horn',(.37,.269,.132),.41,.2)
make_mat('Warm face shadow',(.25,.095,.064),.72)
def pointed_plate(n,center,poly,m,bone,thick=.018):
    return prism(n,center,poly,thick,m,bone,bevel=.007)
def feather(name,origin,L,W,angle,m,bn,n=12):
    o=Vector(origin); q=Quaternion((0,0,1),angle)
    v=[]; f=[]
    for i in range(n):
        t=i/(n-1); w=W*(.06+.94*sin(pi*t)**.80); skew=W*.55*t*t
        v.extend(tuple(o+q@Vector(row)) for row in [(skew-w,-.007*sin(t*pi),t*L),(skew,.012*sin(pi*t),t*L),(skew+w*.82,-.006*sin(pi*t),t*L)])
    for i in range(n-1):
        for j in range(2):
            k=i*3+j;f.append((k,k+3,k+4,k+1))
    add(name,v,f,m,bn,True)
    p=[o+q@Vector((W*.55*t*t,.014*sin(t*pi),L*t)) for t in (0,.25,.5,.75,1)]
    strand(name+' rachis',p,[.0034,.0032,.0027,.0018,.0011],'Linen thread',bn,7)
# Fitted hunting coat, asymmetric stitched closures, diagonal bow sling.
rings('Waxed river hunting coat',[(0,0,.996,.177,.125),(0,.008,1.12,.166,.126),(0,.015,1.26,.205,.135),(0,.018,1.43,.232,.145),(0,.014,1.53,.219,.12),(0,.011,1.61,.111,.094),(0,.009,1.67,.072,.062)],35,'Deep teal')
for s in [-1,1]:
    poly=[(-.132,.115),(-.109,-.106),(-.015,-.163),(.108,-.106),(.133,.111),(.038,.142)]
    pointed_plate('Layered teal padded front',(s*.085,-.138,1.333),poly,'River teal','Chest',.049)
    for j in range(8):
        x=s*(.038+j*.015); z=1.228+j*.029
        tube('Hand-sewn padded coat seam',(x,-.151,z),(x+s*.008,-.153,z+.009),.0035,.0035,'Linen thread',N=6)
for i in range(9):
    t=i/8; x=-.17+.34*t; y=-.157-.018*sin(pi*t); z=1.53-.40*t
    pointed_plate('Diagonal questing sling hardware',(x,y,z),[(-.030,-.016),(-.022,-.025),(.032,.016),(.021,.026)],'Sooted leather','Chest',.013)
    if i%2==0:
        sphere('Sling brass pinhead',(x,y-.010,z),(.011,.005,.009),'Polished bronze',N=12)
rings('Quilted suede belt',[(0,0,1.042,.190,.141),(0,0,1.118,.191,.144)],35,'Sooted leather','Hips')
pointed_plate('Twin-gull bronze buckle',(0,-.153,1.079),[(-.061,-.024),(-.055,.024),(0,.014),(.055,.024),(.062,-.023),(0,-.015)],'Polished bronze','Hips')
sphere('Sea glass buckle keeper',(0,-.165,1.082),(.018,.012,.014),'Jade glass','Hips',N=16)
for s in [-1,1]:
    for j in range(3):
        x=s*(.12+j*.026); z=1.01-j*.073
        prism('Tail of hunting coat',(x,-.115+j*.018,z),[(-.059,.038),(.066,.043),(.074,-.028),(.03,-.104),(-.061,-.070)],.029,'River teal' if j!=1 else 'Deep teal','Hips',s*(.22+.12*j),.18,.012)
        chain('Hunting coat rolled border',[(x-.042,-.13+j*.023,z+.026),(x-.033,-.126+j*.024,z-.025),(x+.012,-.122+j*.023,z-.064)],.005,'Faded jade','Hips',7)
for s,t in [(1,'L'),(-1,'R')]:
    p0,p1,_=bones['Upper.'+t];_,p2,_=bones['Fore.'+t];_,p3,_=bones['Hand.'+t]
    tube('Gambeson sleeve',p0,p1,.087,.064,'River teal','Upper.'+t,25)
    sphere('Padded elbow articulation',p1,(.066,.068,.071),'Deep teal','Upper.'+t,N=20)
    tube('Falconry glove',p1,p2,.064,.046,'Warm leather','Fore.'+t,25)
    for j in range(4):
        pos=p1.lerp(p2,.24+j*.16);vec=p2-p1
        tube('Leather wrapped bracer',pos,pos+vec*.13,.071-.004*j,.070-.004*j,'Sooted leather' if j!=0 else 'Polished bronze','Fore.'+t,14)
    sphere('Hand grip',p2.lerp(p3,.38),(.053,.081,.052),'Warm leather','Hand.'+t,N=20)
    for j in range(4):
        sphere('Finger curl',(p3.x-.040+j*.027,p3.y+.042,p3.z+.004),(.015,.031,.023),'Skin Strizh','Hand.'+t,N=13)
    h,k,_=bones['Thigh.'+t];_,a,_=bones['Shin.'+t]
    tube('Wool tactical trousers',h,k,.099,.076,'Sage silk','Thigh.'+t,24)
    sphere('Pressed knee articulation',k,(.074,.070,.076),'Deep teal','Shin.'+t,N=19)
    tube('Tall soft hunting boot',k,a,.078,.057,'Sooted leather','Shin.'+t,23)
    for j in range(3):
        u=(j+1)*.24; p=k.lerp(a,u)
        tube('Buckskin wrappings',p,p+(a-k)*.07,.081-.009*j,.079-.009*j,'Warm leather','Shin.'+t,16)
    rings('Soft boot',[(a.x,a.y-.079,0,.086,.165),(a.x,a.y-.078,.024,.091,.171),(a.x,a.y-.087,.061,.084,.162),(a.x,a.y-.039,.103,.071,.128),(a.x,a.y-.014,.156,.06,.080)],24,'Sooted leather','Foot.'+t)
    chain('Raised moccasin welt',[(a.x-.064,a.y-.16,.053),(a.x-.04,a.y-.21,.063),(a.x+.035,a.y-.213,.063),(a.x+.067,a.y-.16,.055)],.0056,'Warm leather','Foot.'+t,7)

# Head topology is a license-documented CC0 base, sculpted to slim archer proportions.
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'strizh_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
HEADF=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point; x*=1-.09*exp(-((h-6.64)/.43)**2)
    if f > 1.15:
        h = 6.675 + (h-6.675) * (1.-.56*exp(-((h-6.675)/.24)**2)*exp(-(x/.37)**4))
    return (x*.126,-(f-.62)*.119,1.977+(h-8.491)*.123)
HV=[headpos(v) for v in body]
face=add('Strizh head',HV,HEADF,'Skin Strizh','Head',True)
face.data.materials.append(M['Warm face shadow'])
for i,f in enumerate(HEADF):
    x,h,z=(sum(body[v][k] for v in f)/4 for k in range(3))
    if abs(x)<.31 and z>1.49 and 6.66<h<6.73: face.data.polygons[i].material_index=1
tube('Exposed archer neck',(0,0,1.594),(0,-.009,1.752),.077,.067,'Skin Strizh','Head',24)
for s in [-1,1]:
    E=Vector(headpos((s*.308,7.284,1.245)))
    sphere('Eyes',E+Vector((0,.009,0)),(.016,.014,.013),'Limestone eye','Head',N=20)
    sphere('Dark teal iris',E+Vector((0,-.007,.0004)),(.0075,.0035,.0072),'Deep teal','Head',N=14)
    sphere('Pupil',E+Vector((0,-.009,.0004)),(.0039,.002,.0039),'Dark brows','Head',N=10)
    chain('Angular swept brow',[headpos((s*x,h,d)) for x,h,d in [(.14,7.43,1.343),(.25,7.49,1.326),(.36,7.48,1.257),(.50,7.425,1.196)]],.0042,'Dark brows','Head',8)
# Heritage high-crowned hood: fans from the rear across the temples, open at the face.
def hoodpt(t,a,inner=0):
    width=.11+.060*sin(pi*t)**.75
    x=(width-inner)*sin(a);y=.052+(.106-inner)*cos(a)-.053*t
    z=1.685+.34*t+.025*sin(t*pi)*cos(3*a)
    return x,y,z
V=[];F=[];N=35;H=27
for side in [0,.013]:
    for j in range(H):
        t=j/(H-1)
        for i in range(N):
            a=(-1+2*i/(N-1))*(1.73+.68*sin(t*pi))+pi
            # One hood shell from left to right around back; front opening never closes.
            x,y,z=hoodpt(t,a,side)
            V.append((x,-y,z))
L=N*H
for j in range(H-1):
    for i in range(N-1):
        k=j*N+i
        F.extend([(k,k+1,k+N+1,k+N),(k+1+L,k+L,k+N+L,k+N+1+L)])
for j in range(H-1):
    for k in [j*N,j*N+N-1]:F.append((k,k+N,k+N+L,k+L))
for i in range(N-1):
    for k in [i,L-N+i]:F.append((k,k+L,k+1+L,k+1))
add('Double-faced tailored teal hood',V,F,'Pine oilcloth','Head',True)
rings('Soft folded wind-hood crown',[(0,.025,1.944,.119,.110),(0,.032,1.977,.129,.119),
    (0,.047,2.015,.113,.113),(-.012,.059,2.047,.078,.084),(-.024,.071,2.065,.024,.044)],
    32,'Pine oilcloth','Head')
chain('Curved crown fold',[(-.123,.013,1.990),(-.093,-.035,2.021),(-.038,-.045,2.045),
    (.034,-.020,2.036),(.096,.008,2.008)],.0065,'Faded jade','Head',9)
for s in [-1,1]:
    chain('Folded hood binding',[(s*.119,-.052,1.73),(s*.151,-.073,1.81),(s*.139,-.132,1.911),(s*.083,-.140,2.008),(0,-.091,2.038)],.013,'Oat mantle linen','Head',9)
    for j in range(8):
        t=j/7;x=s*(.147-.032*t*t); y=-.076-.061*t; z=1.795+.181*t
        tube('Contrast hood stitches',(x,y,z),(x-s*.004,y-.003,z+.009),.0036,.0036,'Linen thread','Head',5)
rings('Layered smoke scarf',[(0,.009,1.511,.202,.151),(0,-.014,1.565,.186,.139),(0,.008,1.624,.133,.119),(0,.006,1.67,.093,.092)],28,'Deep teal')
for j in range(2):
    chain('Ribbon around collar',[(-.156,-.091,1.59+j*.025),(-.078,-.151,1.574+j*.028),(0,-.163,1.563+j*.028),(.083,-.151,1.57+j*.028),(.161,-.084,1.588+j*.026)],.012,'Faded jade',N=10)
# Feathered shoulder guards convey the animal emblem without a copied shape.
for s,t in [(1,'L'),(-1,'R')]:
    for i in range(6):
        x=s*(.17+.040*i)
        pointed_plate('Layered feather shoulder sheath',(x,-.068,1.533-i*.021),[(-.037,.067),(.037,.059),(.048,-.039),(.007,-.131),(-.042,-.059)],'Faded jade' if i in (0,3) else 'Deep teal','Upper.'+t,.091)
        chain('Feather stamped central seam',[(x,-.073,1.591-i*.021),(x+s*.010,-.074,1.486-i*.021),(x+s*.016,-.075,1.43-i*.021)],.0053,'Linen thread','Upper.'+t,6)
# Recurve of ash, antique horn insets and doubled waxed flax string.
C=Vector((.47,-.301,1.245)); bn='Bow'
for s in [-1,1]:
    def arc(t):return C+Vector((.05*t,-.28*sin(t*pi/2)+.18*t**8,s*(.727*t)))
    pts=[arc(i/28) for i in range(29)]
    widths=[.034-.014*i/28+.005*sin(pi*i/28) for i in range(29)]
    strand('Hand-carved recurve limb',pts,widths,'Beeswax darkwood',bn,15)
    pts2=[p+Vector((0,-.013,0)) for p in pts]
    strand('Laminated horn bow face',pts2,[.025-.011*i/28 for i in range(29)],'Bright horn',bn,12)
    strand('Teal lacquered limb insert',pts2[5:25],[.020-.009*i/19 for i in range(20)],'River teal',bn,11)
    for j in [3,5,21,24,26]:
        A=pts[j];B=pts[j+1]
        tube('Forged recurve fitting',A,B,widths[j]*1.09,widths[j+1]*1.09,'Polished bronze',bn,14)
    tip=pts[-1]
    sphere('Weighted bow tip',tip,(.023,.024,.038),'Polished bronze',bn,N=16)
    draw_center=C+Vector((0,.027,0))
    vs=[]; fs=[]; weights={'Bow':[],'BowDraw':[]}
    quat=(draw_center-tip).to_track_quat('Z','Y')
    for section in range(7):
        t=section/6; p=tip.lerp(draw_center,t)
        for j in range(8):
            a=2*pi*j/8
            weights['Bow'].append((len(vs),1-t));weights['BowDraw'].append((len(vs),t))
            vs.append(tuple(p+quat@Vector((.0038*cos(a),.0038*sin(a),0))))
    for i in range(6):
        for j in range(8):
            u=i*8+j; w=i*8+(j+1)%8
            fs.append((u,w,w+8,u+8))
    add('Deforming waxed bowstring',vs,fs,'Linen thread','Bow',True,weights)
for i in range(11):
    p=C+Vector((0,.004*sin(float(i)),(i-5)*.021))
    tube('Stitched bow hand wrapping',p,p+Vector((0,0,.013)),.043,.044,'Warm leather' if i%2 else 'Sooted leather',bn,17)
# Back quiver is distinct at 3/4 overhead view. Arrows are sculpted, not billboard textures.
Q=Vector((-.20,.239,1.60)); E=Vector((.12,.315,.92)); axis=(Q-E).normalized()
tube('Hammered leather quiver body',E,Q,.063,.083,'Warm leather','Chest',30)
tube('Teal stitched quiver liner',Q-axis*.10,Q+axis*.033,.087,.085,'River teal','Chest',29)
for j in range(3):
    p=E.lerp(Q,.12+.31*j)
    tube('Bronze quiver band',p,p+axis*.026,.073+.007*j,.074+.007*j,'Polished bronze','Chest',26)
for j in range(7):
    phase=j*2*pi/7
    a=Q+Vector((.057*cos(phase),.042*sin(phase),0))-axis*.18
    e=a+axis*(.53+.04*sin(j*2.7))
    tube('Fletched ash arrow shafts',a,e,.0052,.0042,'Bright horn','Chest',10)
    for k in range(3):
        feather('Quiver full-length fletching',e-Vector((0,0,.14)),.124,.024,phase+k*2*pi/3,'Cinnabar fletching' if k==1 else 'Fletching ivory','Chest',13)
# Nocked arrow held in the draw hand.
A=Vector((-.45,-.22,1.27)); B=Vector((.31,-.42,1.30)); d=(B-A).normalized()
tube('Draw arrow straight shaft',A,B,.008,.006,'Bright horn','Arrow',13)
strand('Bodkin arrowhead',[B-d*.036,B,B+d*.084],[.012,.025,.001],'Slate','Arrow',12)
for k in range(3):
    q=Quaternion(d,k*2*pi/3);u=q@Vector((0,0,1))
    add('Draw arrow goose feather',[tuple(A+u*.002),tuple(A+d*.038+u*.027),tuple(A+d*.12+u*.017),tuple(A+d*.14+u*.002)],[(0,1,2,3)],'Fletching ivory','Arrow')
# Wind scarf: a forked trailing banner with shaped hem and subtle embroidered ridges.
for s in [-1,1]:
    N=20;H=29;vv=[];ff=[];weights={'CapeTop':[],'CapeHem':[]}
    for side in [0,.013]:
        for j in range(H):
            t=j/(H-1)
            for i in range(N):
                u=2*i/(N-1)-1
                x=s*(.10+.21*t)+u*(.10-.033*t)
                y=.109+.44*t+.064*sin(u*3.4+t*4)+side
                z=1.61-.49*t+s*.046*t+.085*cos((t+u)*3.2)*t+.036*u*t**6
                w=max(0,min(1,(t-.28)*1.6));weights['CapeTop'].append((len(vv),1-w));weights['CapeHem'].append((len(vv),w));vv.append((x,y,z))
    L=N*H
    for j in range(H-1):
        for i in range(N-1):
            k=j*N+i
            ff.extend([(k,k+N,k+N+1,k+1),(k+1+L,k+N+1+L,k+N+L,k+L)])
    for i in range(N-1):
        for k in [i,L-N+i]:ff.append((k,k+1,k+1+L,k+L))
    for j in range(H-1):
        for k in [j*N,j*N+N-1]:ff.append((k,k+N,k+N+L,k+L))
    add('Forked wind scarf',vv,ff,'Oat mantle linen' if s>0 else 'River teal','CapeTop',True,weights)
# A pale scarf rim and a bronze field clasp hold the face in a readable silhouette.
chain('Ecru turned scarf lapel',[(-.185,-.103,1.602),(-.089,-.177,1.563),(-.009,-.182,1.548),
    (.095,-.154,1.597),(.167,-.093,1.628)],.013,'Oat mantle linen','Chest',12)
prism('Bird-head bow sling clasp',(.079,-.170,1.353),
    [(-.043,-.021),(-.020,.028),(.014,.042),(.045,.013),(.022,.003),(.017,-.032),(-.025,-.033)],
    .024,'Polished bronze','Chest',.15,-.08,.007)
sphere('Green enamel eye of the clasp',(.095,-.179,1.366),(.009,.005,.009),'Jade glass','Chest',N=14)
for side,tag in [(-1,'R'),(1,'L')]:
    for j in range(3):
        x=side*(.19+j*.049);z=1.59-j*.035
        chain('Chestnut feather shoulder trim',[(x,-.091,z+.048),(x+side*.014,-.102,z+.002),
            (x+side*.014,-.098,z-.052)],.006,'Brushed horn','Upper.'+tag,9)
for i in range(3):
    a=1.56+i*.035
    prism('Tapered horn quiver fitting',(-.18+i*.033,.289,a),
        [(-.015,.026),(.017,.027),(.026,0),(.010,-.022),(-.014,-.025),(-.027,0)],
        .021,'Brushed horn','Chest',.31,-.34,.004)
chain('Chest quiver scarlet marker',[(-.163,-.139,1.475),(-.146,-.157,1.450),
    (-.126,-.166,1.427)],.0078,'Cinnabar fletching','Chest',10)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Strizh_Windarcher'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
for v in hero.data.vertices:v.co*=.88
for a,b,p in bones.values():a*=.88;b*=.88
data=bpy.data.armatures.new('Strizh Skeleton')
arm=bpy.data.objects.new('Strizh',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Strizh skin','ARMATURE');mod.object=arm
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
clip('idle',[(1,{}),(31,{'Chest':(-2,1,-2),'Hips':(0,0,0,0,0,-.017),'Head':(1,2,-2),'CapeTop':(3,3,3),'CapeHem':(-4,7,-4),'Bow':(2,0,-2)}),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
# Right draw to jaw, left hand presents bow, chest twists across the shot path.
draw={'BowDraw':(0,0,0,-.055,.124,0),'Chest':(2,-7,-24),'Head':(-1,5,23),'Upper.L':(48,-6,9),'Fore.L':(16,-4,4),'Bow':(-9,6,9),'Upper.R':(13,-27,34),'Fore.R':(46,8,2),'Arrow':(17,21,11),'CapeHem':(7,3,7)}
release={'Chest':(9,1,19),'Head':(-8,-2,-10),'Upper.L':(58,-5,-12),'Fore.L':(15,4,0),'Bow':(13,-3,-5),'Upper.R':(-9,15,-46),'Fore.R':(25,4,-42),'Arrow':(-18,10,5),'CapeHem':(10,4,-19)}
clip('attack',[(1,{}),(7,draw),(13,release),(22,{})])
clip('piercing_arrow',[(1,{}),(11,draw),(22,dict(draw,BowDraw=(0,0,0,-.08,.181,0),Chest=(-7,-8,-32),Head=(3,13,22),Bow=(9,1,15),Arrow=(33,10,25),CapeTop=(10,5,9),CapeHem=(17,-13,15))),(28,dict(release,Chest=(14,3,28),Head=(-9,4,-15),CapeHem=(29,16,-24))),(42,{})])
clip('roll',[(1,{}),(6,{'Hips':(0,0,14,0,.012,-.166),'Chest':(29,0,-12),'Head':(16,0,7),'Shin.L':(-31,0,0),'Shin.R':(-38,0,0)}),(11,{'Root':(66,0,-11,0,-.029,.19),'Hips':(0,0,0,0,0,-.29),'Chest':(55,0,7),'Head':(48,0,8),'Thigh.L':(-58,0,-8),'Thigh.R':(-51,0,7),'Shin.L':(-68,0,0),'Shin.R':(-70,0,0),'Upper.L':(18,0,20),'Bow':(37,13,16)}),(17,{'Root':(162,0,-11,0,-.058,1.3),'Chest':(60,0,4),'Head':(47,0,1),'Thigh.L':(-59,0,-6),'Thigh.R':(-58,0,4),'Shin.L':(-66,0,0),'Shin.R':(-68,0,0),'Bow':(24,18,19)}),(23,{'Root':(248,0,-6,0,-.044,.93),'Chest':(32,0,-7),'Head':(31,0,5),'Thigh.L':(-25,0,-9),'Thigh.R':(-27,0,9),'Shin.R':(-25,0,0)}),(30,{'Root':(324,0,0,0,0,.26),'Hips':(0,0,0,0,0,-.075),'Chest':(18,0,8)}),(36,{'Root':(360,0,0)})])
clip('tailwind',[(1,{}),(10,{'Chest':(-8,0,-17),'Head':(5,8,6),'Upper.R':(24,-14,33),'Fore.R':(-18,3,18),'Upper.L':(13,17,-23),'CapeTop':(7,9,13),'CapeHem':(24,11,8)}),(22,{'Hips':(0,0,7,0,-.037,.025),'Chest':(-11,1,17),'Head':(-17,5,-12),'Upper.R':(67,14,-41),'Fore.R':(25,7,17),'Arrow':(45,0,0),'Upper.L':(-4,16,-31),'CapeTop':(28,-9,-11),'CapeHem':(53,-15,22)}),(37,{'Chest':(-7,1,4),'Upper.R':(29,17,-25),'CapeHem':(21,9,12)}),(48,{})])
clip('hit',[(1,{}),(5,{'Chest':(-16,3,10),'Head':(-12,-7,7),'Upper.L':(-12,10,9),'Arrow':(-14,-3,-6),'CapeHem':(-7,7,10)}),(16,{})])
clip('death',[(1,{}),(12,{'Hips':(0,0,0,.05,.083,-.18),'Chest':(16,-9,-11),'Head':(24,7,2),'Thigh.L':(30,-3,-10),'Thigh.R':(-13,3,20),'Shin.R':(-46,0,0),'Shin.L':(-31,0,0),'Upper.L':(24,-11,-4),'Upper.R':(-18,12,16)}),(32,{'Root':(-81,-18,14,.01,.05,.348),'Chest':(-6,4,-10),'Head':(-13,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Arrow':(-54,8,26),'Bow':(-12,4,10),'CapeHem':(-28,10,7)}),(49,{'Root':(-83,-19,15,.01,.052,.35),'Chest':(-6,4,-10),'Head':(-14,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Arrow':(-54,8,26),'Bow':(-12,4,10),'CapeHem':(-28,10,7)})])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'strizh.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
# Preview with a separate studio lighting rig, not exported to GLB.
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(21)
show={'Hips':(0,0,-13,0,0,-.018),'Chest':(4,-5,-11),'Head':(-3,4,13),'Upper.L':(19,-4,-17),'Fore.L':(2,0,-13),'Bow':(3,-1,5),'Upper.R':(18,-12,12),'Fore.R':(11,0,8),'CapeTop':(7,-2,-5),'CapeHem':(16,-12,-12)}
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
scene.render.filepath=str(OUT/'Strizh-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Strizh.blend'),compress=True)
print('STRIZH_READY',len(data.bones),[(p.name,p.stat().st_size) for p in OUT.glob('Strizh.*')])
bpy.ops.render.render(write_still=True)
print('STRIZH_RENDER', (OUT/'Strizh-3D.jpg').stat().st_size)

scene.render.resolution_x=480;scene.render.resolution_y=380;scene.cycles.samples=30
cam.location=(3,-5,6.0);d.ortho_scale=2.9;aim(cam,(0,0,.95))
scene.render.filepath=str(OUT/'Strizh-Battle.jpg')
bpy.ops.render.render(write_still=True)
