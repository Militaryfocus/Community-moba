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
make_mat('Satin Brass',(.47,.295,.116),.29,.79)
make_mat('Brushed Iron',(.154,.208,.253),.31,.73)
make_mat('Coal Visor',(.012,.019,.027),.57,.28)
make_mat('Midnight Enamel',(.029,.092,.140),.30,.47)
make_mat('Banner Crimson',(.27,.036,.034),.70,.03)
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
# Keep glTF colours solid and visible; use procedural finish only for the studio .blend.
# Rest stance: forward -Y and hips 1.01 m, 2.00 m to the crown.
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
B('Shield',(.435,-.25,1.245),(.45,-.38,1.245),'Hand.L')
B('Spear',(-.438,-.218,1.295),(-.49,-.33,1.6),'Hand.R')
# Human torso; taper under chest, plate lines, mail underlay and layered faulds.
rings('Tunic under armour',[(0,.02,1.02,.185,.126),(0,.02,1.13,.205,.135),(0,.03,1.31,.24,.155),(0,.022,1.48,.268,.147),(0,.012,1.575,.221,.112),(0,0,1.625,.119,.09)],24,'Mail')
rings('Chest shell',[(0,.011,1.11,.195,.143),(0,.003,1.20,.205,.161),(0,-.004,1.37,.237,.179),(0,.001,1.48,.266,.168),(0,.008,1.557,.222,.128)],26,'Blued Steel')
for i in range(4):
    z=1.145+i*.086; w=.176+i*.017; y=-.157-i*.005
    pts=[(-w,.044),(-w*.8,-.028),(0,-.062),(w*.8,-.028),(w,.044),(0,.017)]
    prism('Chest lamella', (0,y,z),pts,.040,'Blued Steel',bevel=.012)
    chain('Bright breastplate seam',[(-w*.78,y-.006,z+.032),(0,y-.025,z+.005),(w*.78,y-.006,z+.027)],.0065,'Forged Edges')
shell=[(-.213,-.032),(-.168,.068),(-.074,.095),(.10,.087),(.227,.045),(.219,-.069),(0,-.117)]
prism('Hero breastplate top',(0,-.165,1.45),shell,.082,'Blued Steel',bevel=.021)
for s in [-1,1]:
    chain('Worn cuirass border',[(s*.198,-.166,1.478),(s*.14,-.200,1.42),(s*.064,-.208,1.39)],.006,'Forged Edges',N=6)
rings('Belt',[(0,0,1.065,.205,.154),(0,0,1.127,.211,.152)],24,'Oiled Leather','Hips')
prism('Belt buckle',(0,-.159,1.096),[(-.052,-.026),(.051,-.026),(.058,.024),(-.054,.024)],.024,'Old Bronze','Hips',bevel=.008)
rings('Indigo skirt',[(0,.035,.78,.213,.148),(0,.025,.90,.208,.151),(0,.018,1.099,.19,.139)],24,'Woven Indigo','Hips')
for s in [-1,1]:
    for j in range(3):
        g=[(-.069,.040),(-.058,-.04),(.042,-.067),(.072,.037)]
        prism('Hanging tasset',(s*(.12+j*.009),-.146,.98-j*.061),g,.038,'Blued Steel','Hips',s*.19,-.12,.012)
        for k in [-1,1]:
            sphere('Flush tasset rivet',(s*(.12+j*.009)+k*.044,-.151,.99-j*.061),(.010,.009,.01),'Old Bronze','Hips',N=8)
# Sash is a ribbon mesh, not a row of cylinders.
def ribbon(n,rows,m,b):
    v=[(x+s*w,y+.003*s,z+s*.003) for x,y,z,w in rows for s in [-1,1]]
    v+= [(x,y+.016,z) for x,y,z in v]
    L=len(v)//2; f=[]
    for k in range(0,L-2,2):
        f.extend([(k,k+2,k+3,k+1),(k+1+L,k+3+L,k+2+L,k+L),(k,k+L,k+2+L,k+2),(k+1,k+3,k+3+L,k+1+L)])
    f.extend([(0,1,L+1,L),(L-2,2*L-2,2*L-1,L-1)])
    return add(n,v,f,m,b,False)
ribbon('Linen hanging sword sash',[(.075,-.17,1.12,.066),(.098,-.191,1.04,.061),(.128,-.195,.91,.057),(.16,-.185,.795,.057),(.17,-.177,.753,.055)],'Linen','Hips')
sphere('Folded sash knot',(.066,-.171,1.107),(.081,.036,.034),'Linen','Hips',(.24,.18,-.34))
for k in range(5):
    u=.129+.017*k
    chain('Sash woven chevron',[(u,-.19,.816),(u+.009,-.19,.804),(u,-.19,.786)],.0045,'Oiled Leather','Hips',6)
# Boots and wrapped vambraces weighted to the distinct rigid sections.
for s,tag in [(1,'L'),(-1,'R')]:
    p0,p1,_=bones['Upper.'+tag];_,p2,_=bones['Fore.'+tag];_,p3,_=bones['Hand.'+tag]
    tube('Quilted upper sleeve',p0,p1,.108,.073,'Woven Indigo','Upper.'+tag,14)
    sphere('Mail at elbow',p1,(.079,.077,.081),'Mail','Upper.'+tag)
    tube('Sleeve cuff',p1,p2,.079,.062,'Oiled Leather','Fore.'+tag,14)
    vec=p2-p1
    tube('Forearm articulation shell',p1+vec*.13,p1+vec*.91,.080,.064,'Blued Steel','Fore.'+tag,12)
    for k in [.28,.56,.81]:
        tube('Vambrace rolled binding',p1+vec*k,p1+vec*(k+.045),.088-k*.024,.088-k*.024,'Forged Edges','Fore.'+tag,12)
    sphere('Leather gauntlet',p2.lerp(p3,.36),(.061,.083,.061),'Oiled Leather','Hand.'+tag,(-.23,.12,-s*.2))
    for k in range(4):
        sphere('Finger knuckle',(p3.x-.047+.025*k,p3.y+.042,p3.z+.011),(.019,.035,.026),'Blued Steel','Hand.'+tag,N=10)
    sphere('Thumb',(p3.x+s*.039,p3.y-.001,p3.z-.016),(.027,.042,.024),'Oiled Leather','Hand.'+tag,N=12)
    h,k,_=bones['Thigh.'+tag];_,a,_=bones['Shin.'+tag]
    tube('Padded trousers',h,k,.112,.084,'Shadow','Thigh.'+tag,14)
    sphere('Knee cup',(k.x,k.y-.047,k.z),(.089,.052,.096),'Blued Steel','Shin.'+tag,(-.02,s*.12,0))
    tube('Calf boot',k,a,.078,.070,'Oiled Leather','Shin.'+tag,14)
    poly=[(-.060,.147),(-.073,-.064),(-.038,-.153),(.040,-.153),(.067,-.059),(.058,.143),(0,.164)]
    prism('Bright greave',(a.x,k.y-.106,.345),poly,.045,'Blued Steel','Shin.'+tag, s*.07,-.10,.012)
    chain('Greave central ridge',[(a.x,k.y-.12,.478),(a.x,k.y-.128,.343),(a.x,k.y-.116,.218)],.007,'Forged Edges','Shin.'+tag,6)
    for j in range(3):
        t=.19+j*.24; pos=k.lerp(a,t)
        tube('Leg tie',pos,pos+Vector((0,.005,-.025)),.085-j*.004,.085-j*.004,'Oiled Leather','Shin.'+tag,12)
    rings('Leather boot shoe',[(a.x,a.y-.086,.024,.103,.188),(a.x,a.y-.085,.053,.106,.183),(a.x,a.y-.099,.087,.094,.162),(a.x,a.y-.030,.134,.075,.106),(a.x,a.y-.004,.176,.065,.082)],18,'Oiled Leather','Foot.'+tag)
    rings('Boot sole',[(a.x,a.y-.08,.009,.108,.19),(a.x,a.y-.082,.04,.108,.19)],18,'Shadow','Foot.'+tag)
    sphere('Forged toe cap',(a.x,a.y-.204,.072),(.09,.065,.042),'Blued Steel','Foot.'+tag)
# One prominent layered pauldron; cloth gathers on opposite shoulder.
for j in range(3):
    x=.244+j*.033;s=1
    poly=[(-.116,.053),(-.087,-.048),(.043,-.104),(.14,-.052),(.137,.027),(.046,.089)]
    prism('Left scalloped pauldron',(x,-.068,1.605-j*.058),poly,.155,'Old Bronze' if j==0 else 'Blued Steel','Upper.L',.20,.18,.019)
    for k in [-1,1]:
        sphere('Shoulder edge rivet',(x+k*.078,-.067,1.592-j*.055),(.013,.012,.013),'Forged Edges','Upper.L',N=8)
sphere('Right shoulder half-shell',(-.252,.006,1.538),(.138,.125,.076),'Blued Steel','Upper.R',(0,-.37,0))
# Head topology adapted from MakeHuman CC0 (see credits).
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'ratibor_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
F=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point
    # Broader jaw, sculpted cheekbones and less perfectly symmetric features.
    x*=1.+.085*exp(-((h-6.78)/.34)**2)
    if f>.92:x+=.014*sin(h*5.2)*exp(-((h-7.15)/.57)**2)
    return (x*.136,-(f-.62)*.132,2.008+(h-8.491)*.130)
HV=[headpos(v) for v in body]
head=add('Anatomical head, base mesh CC0',HV,F,'Warm Skin','Head',True)
face_mats=['Dark Hair','Oiled Leather','Warm Skin']
for m in face_mats[:2]:head.data.materials.append(M[m])
for z,f in enumerate(F):
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3)); x=abs(x)
    beard=(d>.76 and 6.42<h<6.61+.56*min(1,(x/.70)**2.4) and x<.72)
    moust=(d>1.49 and .06<x<.36 and 6.70+.16*(.34-x)<h<6.79+.16*(.34-x))
    if beard or moust:
        head.data.polygons[z].material_index=1 if h>6.62+.04*sin(x*22) else 2
for si in [-1,1]:
    eye=headpos((si*.3077,7.2842,1.2453))
    sphere('Eyes',(eye[0],eye[1]+.001,eye[2]),(.020,.022,.021),'Eye','Head',N=20)
    sphere('Dark limbal iris',(eye[0]+si*.001,eye[1]-.024,eye[2]+.002),(.0071,.005,.0071),'Shadow','Head',N=14)
    # Brows follow lid curvature. Narrower eyes than the original stylised pass.
    chain('Weathered eyebrow',[headpos((si*.135,7.453,1.343)),headpos((si*.244,7.49,1.326)),headpos((si*.36,7.48,1.257)),headpos((si*.50,7.43,1.196))],.0032,'Dark Hair','Head',7)
# Closed sallet with a bevelled brow and nested plates. The authored CC0 head remains underneath.
rings('Steel helmet crown',[(0,.018,1.746,.106,.114),(0,.021,1.823,.134,.141),
    (0,.021,1.920,.136,.146),(0,.023,1.986,.114,.130),
    (0,.023,2.033,.070,.085),(0,.025,2.052,.018,.024)],32,'Brushed Iron','Head')
rings('Helmet brow band',[(0,.019,1.885,.137,.151),(0,.019,1.908,.139,.151),
    (0,.019,1.924,.136,.147)],32,'Satin Brass','Head')
rings('Dark inset neck guard',[(0,.022,1.679,.112,.101),(0,.023,1.743,.122,.126),
    (0,.022,1.794,.127,.133)],24,'Coal Visor','Head')
jaw=[(-.120,.045),(-.118,-.010),(-.088,-.079),(0,-.106),(.088,-.079),(.118,-.010),(.120,.045),(0,.027)]
prism('Engraved lower visor',(0,-.139,1.807),jaw,.043,'Brushed Iron','Head',bevel=.012)
visor=[(-.113,.016),(-.072,.026),(.072,.026),(.113,.016),(.094,-.015),
    (.034,-.012),(0,-.022),(-.034,-.012),(-.094,-.015)]
prism('Recessed visor slit',(0,-.144,1.865),visor,.020,'Coal Visor','Head',bevel=.004)
chain('Visor upper binding',[(-.123,-.141,1.878),(-.074,-.162,1.892),(0,-.166,1.890),
    (.074,-.162,1.892),(.123,-.141,1.878)],.0065,'Satin Brass','Head',9)
chain('Forged crest',[(0,-.129,1.937),(0,-.084,1.998),(0,.002,2.052),(0,.092,2.025),
    (0,.146,1.970)],.009,'Satin Brass','Head',10)
for sign,tag in [(-1,'R'),(1,'L')]:
    cheek=[(-.030,.076),(.038,.054),(.048,-.056),(.006,-.089),(-.027,-.058)]
    prism('Articulated cheek guard',(sign*.103,-.063,1.785),cheek,.091,'Blued Steel','Head',sign*.82,-.10,.009)
    sphere('Visor hinge',(sign*.139,-.030,1.872),(.019,.020,.019),'Satin Brass','Head',N=16)
    chain('Cheek chased edge',[(sign*.087,-.152,1.836),(sign*.083,-.163,1.781),(sign*.048,-.171,1.736)],
        .0048,'Satin Brass','Head',8)
    for i in range(3):
        sphere('Inset breathing port',(sign*(.025+i*.018),-.153,1.795-i*.007),(.005,.004,.006),'Coal Visor','Head',N=10)
    shoulder=[(-.090,.047),(-.045,.080),(.055,.078),(.126,.025),(.100,-.054),
        (.032,-.079),(-.074,-.041)]
    prism('Chased shoulder plate',(sign*.272,-.106,1.55),shoulder,.05,'Brushed Iron','Upper.'+tag,sign*.15,.12,.012)
    chain('Shoulder gilded lip',[(sign*.175,-.117,1.582),(sign*.233,-.133,1.616),
        (sign*.31,-.133,1.626),(sign*.373,-.104,1.584)],.008,'Satin Brass','Upper.'+tag,8)
# Upper chest insignia, leather under deep blue and iron. Central point reads at combat zoom.
crest=[(0,.067),(.072,.028),(.052,-.030),(0,-.065),(-.052,-.030),(-.072,.028)]
prism('Gilt oath crest',(0,-.212,1.418),crest,.021,'Satin Brass','Chest',bevel=.005)
prism('Oath crest enamel',(0,-.222,1.418),[(x*.79,z*.78) for x,z in crest],.017,'Midnight Enamel','Chest',bevel=.004)
chain('Crest split line',[(-.033,-.227,1.409),(0,-.229,1.444),(.033,-.227,1.409)],.0045,'Satin Brass','Chest',8)
# Deep blue cloak modeled as a separate double-sided weighted fabric surface.
def cape_xy(t,u,front):
    x=u*(.232+.30*t)+.18*t*t
    y=.115+.34*t+.078*sin(u*6.4+t*2.35)*(t*.8+.28)+.033*cos(u*12)
    z=1.61-1.20*t+(.12*u+.069*sin(u*9))*t**5
    return (x,y+.016*front,z)
N=22;H=25;v=[];cc={'CapeTop':[],'CapeHem':[]}
for front in [0,1]:
    for zi in range(H):
        t=zi/(H-1)
        for xi in range(N):
            u=xi/(N-1)*2-1; q=cape_xy(t,u,front);w=max(0,min(1,(t-.28)*1.6))
            cc['CapeTop'].append((len(v),1-w));cc['CapeHem'].append((len(v),w));v.append(q)
L=N*H;f=[]
for yi in range(H-1):
    for i in range(N-1):
        k=yi*N+i;f.append((k,k+N,k+N+1,k+1));f.append((k+1+L,k+N+1+L,k+N+L,k+L))
for i in range(N-1):
    for k in [i,L-N+i]:f.append((k,k+1,k+1+L,k+L))
for i in range(H-1):
    for k in [i*N,i*N+N-1]:f.append((k,k+N,k+N+L,k+L))
add('Split-hem azure cloak',v,f,'Woven Indigo','CapeTop',True,cc)
rings('Draped navy collar',[(0,-.008,1.51,.22,.141),(0,-.02,1.571,.237,.143),(0,-.011,1.625,.128,.112),(0,.003,1.655,.098,.096)],24,'Woven Indigo','Chest')
for j in range(2):
    chain('Fold across chest',[(-.206,-.070,1.585+j*.022),(-.11,-.139,1.52+j*.019),(.035,-.171,1.547+j*.019),(.205,-.111,1.605+j*.01)],.014,'Faded Blue')
sphere('Bronze cloak brooch',(-.161,-.149,1.544),(.033,.014,.033),'Old Bronze','Chest',N=20)
# Real interleaved mail links at the exposed collar and tunic hem.
# Keep the winding modeled rather than deleting detail in the helmet redesign.
def mail_patch(name, rows, columns, z0, spacing, rx, cy, ry, bone, material):
    V=[];F=[]
    for row in range(rows):
        for col in range(columns):
            theta=-pi+.15+(pi-.30)*(col+.17*(row%2))/(columns-1)
            center=Vector((rx*cos(theta),cy+ry*sin(theta),z0+row*spacing))
            q=Quaternion((0,0,1),theta+pi*.5)@Quaternion((1,0,0),.34 if (row+col)%2 else -.34)
            offset=len(V)
            for i in range(8):
                a=2*pi*i/8
                for j in range(5):
                    b=2*pi*j/5
                    r=.0105+.0024*cos(b)
                    V.append(tuple(center+q@Vector((r*cos(a),.0024*sin(b),r*sin(a)))))
            for i in range(8):
                for j in range(5):
                    F.append((offset+i*5+j,offset+((i+1)%8)*5+j,
                              offset+((i+1)%8)*5+(j+1)%5,offset+i*5+(j+1)%5))
    add(name,V,F,material,bone,True)
mail_patch('Exposed collar interleaved links',2,16,1.633,.018,.105,-.003,.103,'Chest','Forged Edges')
mail_patch('Skirt edge interleaved mail',4,18,.762,.018,.205,.026,.153,'Hips','Mail')
# Shield: tall kite with planks, angled rim, and an original ember sign.
S=Vector((.56,-.305,1.235));yaw=.25;q=Quaternion((0,0,1),yaw)
def sh(x,y,z):return tuple(S+q@Vector((x,y,z)))
shield=[(-.258,.321),(-.277,.136),(-.194,-.215),(0,-.493),(.185,-.219),(.273,.115),(.25,.312),(0,.38)]
prism('Shield frame',S,shield,.079,'Forged Edges','Shield',yaw,0,.016)
face2=[(x*.88,z*.89+.018) for x,z in shield]
prism('Oak shield face',sh(.0,-.019,0),face2,.028,'Shield Oak','Shield',yaw,0,.015)
for j in range(7):
    x=-.203+j*.069
    lo=-.385+abs(x)*.98;hi=.327-abs(x)*.17
    prism('Uneven oak plank',sh(x,-.025,(hi+lo)/2),[(-.031,(lo-hi)/2),(.031,(lo-hi)/2+.008),(.031,(hi-lo)/2),(-.033,(hi-lo)/2-.006)],.011,'Ash' if j in [2,4] else 'Shield Oak','Shield',yaw,0,.006)
for i in range(8):
    a=shield[i];d=shield[(i+1)%8]
    for t in [.14,.58]:
        x=a[0]+(d[0]-a[0])*t;z=a[1]+(d[1]-a[1])*t
        sphere('Shield rivet',sh(x*.945,-.022,z*.945),(.015,.012,.013),'Old Bronze','Shield',N=10)
# Naval enamel foreground retains the original ward, now framed rather than floating on raw planks.
field=[(-.207,.263),(-.218,.123),(-.155,-.157),(0,-.382),(.155,-.157),(.218,.123),(.207,.263),(0,.305)]
prism('Shield brass escutcheon',sh(0,-.052,0),field,.029,'Satin Brass','Shield',yaw,0,.014)
prism('Midnight enamel shield field',sh(0,-.067,0),[(x*.90,z*.91) for x,z in field],.025,'Midnight Enamel','Shield',yaw,0,.009)
for side in [-1,1]:
    chain('Chased shield border',[sh(side*.174,-.075,.229),sh(side*.184,-.075,.113),
        sh(side*.128,-.078,-.142),sh(0,-.079,-.335)],.0045,'Brushed Iron','Shield',8)
for p2 in [[(0,-.154),(-.093,-.064),(0,.026),(.093,-.064),(0,-.154)],[(0,-.205),(0,.252)],
           [(-.142,.185),(0,.101),(.142,.185)],[(-.077,.247),(-.051,.20),(0,.169),(.051,.20),(.077,.247)]]:
    chain('Recessed amber ward',[sh(x*.83,-.081,z*.82) for x,z in p2],.007,'Amber Rune','Shield',8)
for sign in [-1,1]:
    sphere('Shield boss fitting',sh(sign*.113,-.074,.190),(.016,.008,.016),'Satin Brass','Shield',N=12)
# Original leaf-form fantasy spear; grip follows hand bone.
sa=Vector((-.465,-.027,.239));sb=Vector((-.505,-.374,2.092));axis=(sb-sa).normalized()
tube('Ash shaft',sa,sb,.022,.021,'Ash','Spear',12)
tube('Steel butt',sa-axis*.032,sa+axis*.075,.019,.023,'Forged Edges','Spear',11)
for j in range(9):
    p=sa.lerp(sb,.49+j*.017)
    tube('Spear leather winding',p,p+axis*.023,.025,.025,'Oiled Leather','Spear',10)
tube('Spear head collar',sb-axis*.14,sb+axis*.038,.036,.027,'Old Bronze','Spear',12)
axisx=Vector((1,0,0));side=axis.cross(axisx).normalized()
blade=[(0,-.02),(-.054,.080),(-.074,.164),(-.048,.251),(0,.369),(.044,.27),(.066,.157),(.047,.079)]
V=[tuple(sb+axisx*x+axis*z) for x,z in blade];V+=[tuple(sb+axis*.153+side*.017),tuple(sb+axis*.153-side*.017)]
F=[]
for i in range(8):
    j=(i+1)%8;F+= [(i,j,8),(j,i,9)]
add('Forged leaf spearhead',V,F,'Forged Edges','Spear',False)
for j in [-1,1]:
    chain('Spear spine',[tuple(sb+axis*.083+side*.012*j),tuple(sb+axis*.171+side*.019*j),tuple(sb+axis*.31+side*.008*j)],.005,'Old Bronze','Spear')
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Ratibor_Armor'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
data=bpy.data.armatures.new('Ratibor Skeleton')
arm=bpy.data.objects.new('Ratibor',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Ratibor skin','ARMATURE');mod.object=arm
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
    s=sin(a); c=cos(a); ph={'Hips':(0,0,4*s,0,0,.025*(1-cos(a*2))), 'Chest':(5,2*s,-5*s),'Head':(-3,0,3*s),'CapeTop':(7+4*c,-5*s,0),'CapeHem':(15+12*c,-10*s,0)}
    for ss,tag in [(1,'L'),(-1,'R')]:
        u=s*ss; lift=max(0,c*ss)
        ph['Thigh.'+tag]=(31*u,-2*ss,0)
        ph['Shin.'+tag]=(-47*lift,-2*ss,0)
        ph['Foot.'+tag]=(20*lift-11*u,0,0)
        ph['Upper.'+tag]=(-13*u,3*ss,-1)
        ph['Fore.'+tag]=(6*lift,0,-6*ss)
    return ph
clip('idle',[(1,{}),(31,{'Chest':(-2,1,-2),'Hips':(0,0,0,0,0,-.017),'Head':(1,2,-2),'CapeTop':(3,3,3),'CapeHem':(-4,7,-4),'Shield':(2,0,-2)}),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(8,{'Chest':(-6,0,-23),'Upper.R':(-33,-9,-18),'Fore.R':(-9,0,32),'Spear':(37,-3,-12),'Head':(0,0,15),'CapeHem':(9,8,15)}),(14,{'Chest':(12,-5,24),'Hips':(0,0,7,0,-.071,-.059),'Upper.R':(49,-4,12),'Fore.R':(28,0,-29),'Spear':(48,-6,9),'Head':(-9,0,-17),'Upper.L':(-10,0,-9),'CapeHem':(13,-8,-18)}),(22,{'Chest':(5,0,7),'Fore.R':(4,0,-11),'Spear':(18,0,0)}),(31,{})])
clip('spear_throw',[(1,{}),(11,{'Chest':(-14,1,-30),'Upper.R':(-72,-8,-15),'Fore.R':(-16,0,34),'Spear':(62,0,-20),'Head':(2,0,24)}),(18,{'Chest':(19,-4,30),'Upper.R':(73,5,8),'Fore.R':(37,0,-35),'Spear':(68,0,10),'Head':(-13,0,-24),'CapeTop':(19,5,7),'CapeHem':(27,8,-11)}),(35,{})])
clip('shield_dash',[(1,{}),(8,{'Chest':(-7,1,-16),'Hips':(0,0,0,0,.028,-.093),'Thigh.L':(21,0,0),'Thigh.R':(-18,0,0),'Shin.L':(-27,0,0),'Shin.R':(-17,0,0),'Upper.L':(38,-13,-22),'Fore.L':(29,0,1),'Shield':(1,17,19)}),(15,{'Chest':(21,-2,-17),'Hips':(0,0,0,0,-.11,-.065),'Thigh.L':(29,0,0),'Thigh.R':(-23,0,0),'Shin.L':(-23,0,0),'Upper.L':(57,-17,-18),'Fore.L':(10,0,-12),'Shield':(-35,14,13),'CapeTop':(26,0,4),'CapeHem':(28,0,11)}),(27,{})])
clip('warcry',[(1,{}),(10,{'Chest':(12,0,-5),'Hips':(0,0,0,0,0,-.08),'Head':(10,0,-4),'Upper.L':(-11,-15,-24),'Upper.R':(-11,15,24),'CapeHem':(6,0,10)}),(20,{'Chest':(-17,0,0),'Head':(-18,0,0),'Upper.L':(18,-23,14),'Fore.L':(56,-8,0),'Shield':(-15,0,-11),'Upper.R':(11,38,-35),'Fore.R':(33,0,12),'Spear':(-28,0,10),'CapeHem':(19,12,-9)}),(40,{'Chest':(-8,0,0),'Head':(-6,0,0),'Upper.R':(8,21,-24),'Fore.L':(12,0,0)}),(51,{})])
clip('hit',[(1,{}),(5,{'Chest':(-16,3,10),'Head':(-12,-7,7),'Upper.L':(-12,10,9),'Spear':(-14,-3,-6),'CapeHem':(-7,7,10)}),(16,{})])
clip('death',[(1,{}),(12,{'Hips':(0,0,0,.05,.083,-.18),'Chest':(16,-9,-11),'Head':(24,7,2),'Thigh.L':(30,-3,-10),'Thigh.R':(-13,3,20),'Shin.R':(-46,0,0),'Shin.L':(-31,0,0),'Upper.L':(24,-11,-4),'Upper.R':(-18,12,16)}),(32,{'Root':(-81,-18,14,.01,.05,.348),'Chest':(-6,4,-10),'Head':(-13,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Spear':(-54,8,26),'Shield':(-12,4,10),'CapeHem':(-28,10,7)}),(49,{'Root':(-83,-19,15,.01,.052,.35),'Chest':(-6,4,-10),'Head':(-14,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Spear':(-54,8,26),'Shield':(-12,4,10),'CapeHem':(-28,10,7)})])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'Ratibor.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
surface_weather('Shield Oak',(.022,.014,.009),(.14,.081,.037),6.2,(12,6,.45),.43)
surface_weather('Ash',(.032,.016,.008),(.15,.077,.034),6.4,(12,8,.35),.23)
surface_weather('Blued Steel',(.032,.048,.068),(.123,.150,.178),27,(1,1,1),.18)
surface_weather('Old Bronze',(.10,.059,.028),(.39,.226,.103),35,(1,1,1),.18)
surface_weather('Woven Indigo',(.012,.029,.085),(.036,.090,.235),95,(1,1,1),.15)
surface_weather('Oiled Leather',(.038,.022,.015),(.121,.065,.037),55,(1,1,1),.20)
# Preview with a separate studio lighting rig, not exported to GLB.
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(21)
show={'Chest':(5,-3,-9),'Head':(-5,5,11),'Upper.L':(9,-8,-11),'Fore.L':(16,0,9),'Shield':(-12,10,9),'Upper.R':(6,0,7),'Fore.R':(4,0,-12),'Spear':(10,0,-9),'CapeTop':(7,-2,-5),'CapeHem':(16,-12,-12)}
for bone in arm.pose.bones:
    bone.rotation_mode='QUATERNION'
    bone.rotation_quaternion=rot(bone.name,show.get(bone.name,(0,0,0)))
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
d=bpy.data.cameras.new('Hero showcase'); cam=bpy.data.objects.new('Hero showcase',d);scene.collection.objects.link(cam);scene.camera=cam;d.type='ORTHO';d.ortho_scale=2.75
cam.location=(1.87,-6.8,2.45);aim(cam,(0,-.04,1.15))
scene.render.engine='CYCLES';scene.cycles.use_denoising=False;scene.cycles.samples=36
scene.render.resolution_x=640;scene.render.resolution_y=740;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'Ratibor-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Ratibor.blend'),compress=True)
print('RATIBOR_READY',len(data.bones),[(p.name,p.stat().st_size) for p in OUT.glob('Ratibor.*')])
bpy.ops.render.render(write_still=True)
print('RATIBOR_RENDER', (OUT/'Ratibor-3D.jpg').stat().st_size)

scene.cycles.samples=12
scene.render.resolution_x=480;scene.render.resolution_y=380
cam.location=(3.25,-5.7,6.6);d.ortho_scale=3.45;aim(cam,(0,-.02,1.02))
scene.render.filepath=str(OUT/'Ratibor-Battle.jpg')
bpy.ops.render.render(write_still=True)
