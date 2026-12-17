import bpy, math, mathutils, pathlib, json, random
from mathutils import Vector, Quaternion
from math import sin,cos,pi,exp
OUT=pathlib.Path(__file__).resolve().parent
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.render.fps=30
rng=random.Random(1937)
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
for spec in [
 ('Forge soot',(.043,.027,.021),.78),('Oiled black leather',(.071,.030,.018),.72),('Scuffed hide',(.153,.063,.029),.71),
 ('Cinnabar #c4553b',(.55,.093,.044),.81),('Dried clay',(.243,.042,.022),.87),('Work linen',(.33,.216,.121),.88),
 ('Graphite iron',(.059,.071,.089),.50,.75),('Forged steel',(.182,.207,.248),.39,.77),
 ('Heat stain',(.231,.109,.051),.49,.62),('Brass',(.42,.258,.082),.52,.62),
 ('Stitch',(.60,.417,.212),.82),('Volcanic Ember',(.92,.182,.042),.38,.14,1.48),
 ('Skin',(.405,.213,.137),.57),('Warm joint',(.325,.143,.090),.61),('Coal-black hair',(.037,.017,.010),.76),
 ('Grey temple',(.215,.158,.099),.84),('Eye',(.265,.221,.177),.45),('Iris',(.062,.105,.112),.39),
 ('Ground',(.038,.041,.045),.76)]:
    make_mat(*spec)
# Deterministic generated PBR mineral/fabric roughness atlas, packed inside the GLB.
im=bpy.data.images.new('Forging and grain roughness',128,128,alpha=False); im.colorspace_settings.name='Non-Color'
tex=[]
for j in range(128):
    for i in range(128):
        r=.64+.11*sin(i*pi/8)*cos(j*pi/7)+.065*(rng.random()-.5)
        tex.extend((r,r,r,1.))
im.pixels.foreach_set(tex); im.pack()
for nm in ['Cinnabar #c4553b','Scuffed hide','Oiled black leather']:
    m=M[nm]; src=m.node_tree.nodes.new('ShaderNodeTexImage');src.image=im
    sep=m.node_tree.nodes.new('ShaderNodeSeparateColor')
    m.node_tree.links.new(src.outputs['Color'],sep.inputs[0]);m.node_tree.links.new(sep.outputs['Green'],m.node_tree.nodes.get('Principled BSDF').inputs['Roughness'])
bones={}
def B(n,a,b,p=None):bones[n]=(Vector(a),Vector(b),p)
B('Root',(0,0,0),(0,0,.24))
B('Hips',(0,0,.855),(0,.014,1.0),'Root')
B('Chest',(0,.014,1.0),(0,.015,1.40),'Hips')
B('Head',(0,0,1.45),(0,-.015,1.73),'Chest')
B('ApronTop',(0,-.17,1.19),(0,-.18,.83),'Hips')
B('ApronHem',(0,-.18,.83),(0,-.20,.46),'ApronTop')
for s,t in ((1,'L'),(-1,'R')):
    a=(s*.238,.009,1.395);b=(s*.37,.03,1.149);c=(s*.418,-.205,1.10)
    B('Upper.'+t,a,b,'Chest');B('Fore.'+t,b,c,'Upper.'+t)
    B('Hand.'+t,c,(s*.447,-.31,1.09),'Fore.'+t)
    h=(s*.129,.031,.846);k=(s*.168,-.064,.47);j=(s*.185,.018,.112)
    B('Thigh.'+t,h,k,'Hips');B('Shin.'+t,k,j,'Thigh.'+t);B('Foot.'+t,j,(s*.196,-.154,.039),'Shin.'+t)
B('Hammer',(-.438,-.248,1.091),(-.58,-.34,1.469),'Hand.R')
B('Towel',(.223,-.001,.894),(.29,.006,.63),'Hips')

def jacket(n,values,N,m,b):
    return rings(n,values,N,m,b,lambda x,y,z,t,j:(x*(1+.017*sin(7*t+j*.35)),y*(1+.02*cos(11*t+j*.4)),z+.006*cos(t*4+j*.25)))
jacket('Forge waist shoulders, padded work shirt',[(0,0,.89,.208,.112),(0,0,1.01,.223,.126),(0,0,1.15,.269,.151),(0,.009,1.30,.279,.155),(0,.01,1.386,.243,.134),(0,0,1.44,.134,.093)],36,'Cinnabar #c4553b','Chest')
jacket('Bound red raised collar',[(0,0,1.365,.116,.086),(0,-.001,1.435,.093,.074),(0,-.005,1.477,.084,.067)],24,'Dried clay','Chest')
sphere('Muscular neck',(0,-.002,1.455),(.078,.073,.102),'Skin','Chest',N=24)
jacket('Cased hips and work trousers',[(0,.022,.745,.205,.117),(0,.016,.831,.226,.139),(0,.011,.926,.216,.128),(0,.012,.987,.201,.111)],32,'Forge soot','Hips')
for s,t in ((1,'L'),(-1,'R')):
    U='Upper.'+t;F='Fore.'+t;H='Hand.'+t;T='Thigh.'+t;S='Shin.'+t;P='Foot.'+t
    sphere('Bare bulging bicep '+t,(s*.307,.022,1.268),(.101,.107,.166),'Skin',U,(0,-s*.44,0),25)
    sphere('Rolled quilted sleeve '+t,(s*.265,.018,1.374),(.124,.122,.104),'Cinnabar #c4553b',U,(0,s*.30,0),24)
    tube('Cinnabar sleeve bound edge '+t,(s*.31,.030,1.31),(s*.325,.025,1.284),.091,.088,'Dried clay',U,24)
    sphere('Forearm flexor '+t,(s*.392,-.085,1.119),(.080,.147,.079),'Skin',F,(-.22,0,s*.19),24)
    tube('Wrapped forge bracer '+t,(s*.395,-.103,1.126),(s*.418,-.204,1.108),.077,.058,'Scuffed hide',F,22)
    for i in range(5):
        y=-.111-i*.020
        tube('Crossed bracer leather strap '+t,(s*.40,y,1.112+(.005 if i%2 else -.005)),(s*.411,y-.012,1.105),.074-i*.003,.072-i*.003,'Oiled black leather',F,17)
    sphere('Smith hand '+t,(s*.443,-.255,1.092),(.055,.078,.051),'Warm joint',H,N=20)
    for i in range(4):
        x=s*(.413+.018*i)
        sphere('Curled finger '+t,(x,-.303,1.08+i*.004),(.014,.032,.019),'Skin',H,N=14)
    sphere('Thumb, set off axis '+t,(s*.402,-.268,1.119),(.022,.035,.021),'Skin',H,(-.35,0,0),14)
    jacket('Twill trouser thigh '+t,[(s*.132,.024,.84,.114,.111),(s*.153,.005,.729,.113,.113),(s*.162,-.022,.595,.099,.100),(s*.170,-.058,.465,.083,.086)],26,'Forge soot',T)
    sphere('Trouser knee '+t,(s*.173,-.048,.441),(.089,.087,.10),'Forge soot',S,N=20)
    jacket('Tapered boot tall upper '+t,[(s*.185,.015,.096,.082,.080),(s*.183,.013,.199,.084,.081),(s*.177,.007,.302,.093,.085),(s*.169,-.022,.411,.087,.085)],25,'Oiled black leather',S)
    sphere('Built leather last '+t,(s*.187,-.061,.071),(.100,.158,.070),'Scuffed hide',P,N=26)
    jacket('Double welt sole '+t,[(s*.187,-.063,.004,.094,.155),(s*.187,-.063,.022,.102,.164),(s*.187,-.063,.043,.10,.161)],34,'Forge soot',P)
    for i in range(4):
       z=.32-i*.051
       chain('Boot braided tie '+t,[(s*.107,-.041,z),(s*.175,-.086,z+.013),(s*.254,-.039,z)],.006,'Stitch',S,8)
    for i in range(7):
       x=s*.187+.081*cos(pi*i/6); y=-.058-.128*sin(pi*i/6)
       sphere('Boot welt iron hobnail '+t,(x,y,.028),(.009,.009,.007),'Graphite iron',P,N=11)

# One broad diagonal work apron: thick leather, sloped shoulder, pleats and stitched welt.
def apron_pt(t,u,front=True):
    xl=-.183-(.039*t); xr=.224+.025*t; z=1.330-.89*t+.075*u-.025*sin(pi*t)
    x=xl+(xr-xl)*(u+1)*.5
    y=-.161-.040*sin(pi*t*.84)-.015*abs(u)+.016*sin(u*6*pi+t*3)*max(0,t-.20)
    return (x,y+(0 if front else .013),z)
V=[];groups={'Chest':[],'ApronTop':[],'ApronHem':[]};F=[]
nu=26;nt=32;layer=(nu+1)*(nt+1)
for k in range(2):
 for j in range(nt+1):
  t=j/nt
  for i in range(nu+1):
   u=-1+2*i/nu;p=apron_pt(t,u,k==0); idx=len(V);V.append(p)
   a=max(0,min(1,(t-.37)/.19));b=max(0,min(1,(t-.56)/.20))
   for n,w in [('Chest',1-a),('ApronTop',a*(1-b)),('ApronHem',a*b)]:groups[n].append((idx,w))
for k in range(2):
 for j in range(nt):
  for i in range(nu):
   a=k*layer+j*(nu+1)+i;q=(a,a+nu+1,a+nu+2,a+1)
   F.append(tuple(reversed(q)) if k==0 else q)
edge=list(range(nu+1))+[j*(nu+1)+nu for j in range(1,nt+1)]+[nt*(nu+1)+i for i in range(nu-1,-1,-1)]+[j*(nu+1) for j in range(nt-1,0,-1)]
for i,a in enumerate(edge):
 b=edge[(i+1)%len(edge)];F.append((a,b,b+layer,a+layer))
hide=add('Asymmetric double-walled forge apron',V,F,'Oiled black leather','ApronTop',True,groups)
uv=hide.data.uv_layers.new(name='Seam UV')
for l in hide.data.loops:
 ix=l.vertex_index%layer; uv.data[l.index].uv=((ix%(nu+1))/nu*2,(ix//(nu+1))/nt*3)
for u in [-.94,.94]:
 for i in range(32):
  t=i/33; dt=.014; a=Vector(apron_pt(t,u)); b=Vector(apron_pt(t+dt,u))
  a.y-=.003;b.y-=.003
  tube('Contrasting saddle stitch',a,b,.003,.003,'Stitch','Chest' if t<.41 else 'ApronTop' if t<.66 else 'ApronHem',6)
for i in range(20):
 u=-.95+.10*i;a=Vector(apron_pt(.96,u)); b=Vector(apron_pt(.963,u+.032)); a.y-=.003;b.y-=.004
 tube('Apron hem stitching',a,b,.003,.003,'Stitch','ApronHem',6)

# Distinct shoulder strap, offset pouch and patterned chest medallion.
belt=[(0,.01,.861,.227,.157),(0,.009,.921,.229,.158)]
rings('Load-bearing tool belt',belt,44,'Scuffed hide','Hips')
prism('Offset bronze belt clasp',(.081,-.213,.889),[(-.052,-.030),(.047,-.030),(.061,0),(.048,.031),(-.048,.031),(-.06,0)],.020,'Brass','Hips',bevel=.004)
sphere('Ruled clinker pouch',(.236,-.014,.823),(.090,.091,.119),'Scuffed hide','Hips',N=24)
for i in range(12):
 z=.779+i*.013; x=.281-.015*cos(i*pi/12)
 sphere('Offset pouch stud',(x,-.087,z),(.009,.007,.009),'Brass','Hips',N=10)
strap=[(-.182,-.159,1.114),(-.141,-.178,1.299),(-.093,-.148,1.395),(-.052,-.072,1.465),(-.023,.047,1.435),(.010,.142,1.361),(.107,.145,1.209),(.179,.127,.994)]
for delta in [-.016,0,.016]:
 chain('Over-shoulder forged carrying strap',[(x+delta,y,z) for x,y,z in strap],.012,'Scuffed hide','Chest',11)
for i in range(7):
 x=-.13+i*.005;z=1.20+i*.025
 sphere('Strap rivet',(x,-.177,z),(.010,.008,.010),'Brass','Chest',N=12)
prism('Chest Saint Eligius smith-mark',(.024,-.199,1.193),[(-.07,0),(-.034,.051),(.032,.050),(.069,0),(.032,-.054),(-.034,-.054)],.018,'Graphite iron','Chest',bevel=.003)
chain('Brass anvil badge',[(-.022,-.217,1.217),(-.005,-.222,1.202),(.055,-.222,1.202),(.041,-.220,1.217),(-.022,-.217,1.217)],.005,'Brass','Chest',7)
tube('Carved badge stem',(.026,-.222,1.205),(.026,-.220,1.171),.007,.010,'Brass','Chest',8)
chain('Cast badge foot',[(.004,-.218,1.167),(.047,-.220,1.167)],.006,'Brass','Chest',7)
# Folded cloth tucked under one belt side.
jacket('Cinnabar towel',[(.27,.045,.58,.048,.022),(.272,.034,.641,.051,.035),(.254,.026,.713,.049,.043),(.225,.011,.807,.039,.037),(.205,.007,.88,.031,.034)],22,'Cinnabar #c4553b','Towel')
for i in range(8):
 x=.226+.011*i
 tube('Towel warp tassel',(x,.039,.582),(x,.044,.553-.007*cos(i*pi/7)),.004,.003,'Stitch','Towel',6)
# Head topology adapted from MakeHuman CC0 (see credits).
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'forge_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
F=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point
    # Broader jaw, sculpted cheekbones and less perfectly symmetric features.
    x*=1.+.145*exp(-((h-6.78)/.34)**2)
    if f>.92:x+=.014*sin(h*5.2)*exp(-((h-7.15)/.57)**2)
    return (x*.126,-(f-.59)*.124-.012,1.735+(h-8.491)*.128)
HV=[headpos(v) for v in body]
head=add('Anatomical head, base mesh CC0',HV,F,'Skin','Head',True)
face_mats=['Coal-black hair','Grey temple','Skin']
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
    sphere('Dark limbal iris',(eye[0]+si*.001,eye[1]-.024,eye[2]+.002),(.0071,.005,.0071),'Iris','Head',N=14)
    # Brows follow lid curvature. Narrower eyes than the original stylised pass.
    chain('Weathered eyebrow',[headpos((si*.135,7.453,1.343)),headpos((si*.244,7.49,1.326)),headpos((si*.36,7.48,1.257)),headpos((si*.50,7.43,1.196))],.0032,'Coal-black hair','Head',7)
# Use the actual scalp to seed a smooth, narrow silhouette, not blocks above the hairline.
scalp=[]
for f in F:
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
    hairline=7.08 if d<.28 else (7.63 if d<.98 else 8.08-.25*max(0,abs(x)-.27))
    if h>hairline:scalp.append(f)
P=[(x*1.065,y*1.07+.005,z+.018) for x,y,z in HV]
use=sorted(set(i for f in scalp for i in f)); mp={j:i for i,j in enumerate(use)}
add('Swept hair underlayer',[P[i] for i in use],[tuple(mp[i] for i in f) for f in scalp],'Coal-black hair','Head',True)
# Close-cropped topknot, forked beard and separate worn leather forehead binding.
sphere('Bound compact high knot',(0,.070,1.728),(.078,.077,.068),'Coal-black hair','Head',N=24)
tube('Leather knot wrap',(-.02,.079,1.748),(.021,.079,1.748),.043,.044,'Cinnabar #c4553b','Head',18)
for j in range(3):
 for s in [-1,1]:
  seed=[(s*(.012+j*.012),-.090,1.520),(s*(.020+j*.012),-.105,1.471),(s*(.038+j*.010),-.089,1.403)]
  rings('Forgemaster bifurcated beard',[(x,y,z,rx,rx*.83) for (x,y,z),rx in zip(reversed(seed),[.008,.016,.019])],14,'Coal-black hair' if j!=1 else 'Grey temple','Head')
for s in [-1,1]:
 chain('Twisted sienna leather temple binding',[(s*.084,.045,1.644),(s*.098,-.018,1.659),(s*.077,-.081,1.680),(s*.023,-.102,1.684),(0,-.105,1.683)],.009,'Cinnabar #c4553b','Head',10)
 sphere('Single smith ring',(s*.111,.010,1.562),(.009,.016,.020),'Brass','Head',N=14)
# Handy skived apron pocket and leather-bound shoulder stitching.
pocket=[(-.063,-.16),(.087,-.152),(.121,-.113),(.120,.055),(.091,.085),(-.092,.074),(-.104,-.098)]
prism('Asymmetric chest tool pouch',(.064,-.208,.773),pocket,.013,'Scuffed hide','ApronTop',bevel=.004)
for i in range(10):
 x=-.009+i*.018
 chain('Chest pocket slanted top stitching',[(x,-.225,.845),(x+.007,-.225,.847)],.0024,'Stitch','ApronTop',6)
for i in range(7):
 z=.63+i*.028
 chain('Chest pocket wear-stitch',[(.168,-.226,z),(.177,-.226,z+.006)],.0026,'Stitch','ApronTop',6)
for x in (.035,.125):
 tube('Slender smith punch in pocket',(x,-.226,.828),(x-.014,-.228,.937),.010,.007,'Forged steel','ApronTop',12)
 sphere('Tool stop bead',(x-.014,-.228,.933),(.012,.012,.007),'Brass','ApronTop',N=13)
for side,tag in [(1,'L'),(-1,'R')]:
 for j in range(9):
    t=j*pi/8
    x=side*(.29+.082*cos(t)); z=1.34+.076*sin(t)
    tube('Contrasting shoulder embroidery',(x,-.093,z),(x+side*.008,-.094,z+.004),.0035,.0035,'Stitch','Upper.'+tag,7)
# Thicker eyebrows read beneath the ambient forge light.
for side in [-1,1]:
 chain('Coal-dark carved eyebrow', [headpos((side*.137,7.435,1.355)),headpos((side*.251,7.479,1.333)),headpos((side*.373,7.453,1.283)),headpos((side*.489,7.397,1.229))],.006,'Coal-black hair','Head',9)
 chain('Forge grime, temple crease',[headpos((side*.50,7.24,1.189)),headpos((side*.54,7.05,1.17)),headpos((side*.56,6.99,1.10))],.002,'Scuffed hide','Head',7)
# Real beveled cross-peen smith's hammer, carried by the weapon joint at its actual grip.
def block(n,c,whd,m,b,bevel=.012,rot=None):
 bpy.ops.mesh.primitive_cube_add(size=2,location=c)
 o=ob_from(n,m,b,True);o.scale=whd
 bpy.ops.object.transform_apply(location=False,rotation=False,scale=True)
 if rot: o.rotation_euler=rot
 q=o.modifiers.new('Hand-ground chamfer','BEVEL');q.width=bevel;q.segments=3
 w=o.modifiers.new('Weighted forged normals','WEIGHTED_NORMAL');w.keep_sharp=True
 return o
aa=Vector((-.424,-.237,.902));bb=Vector((-.623,-.327,1.565));axis=(bb-aa).normalized()
tube('Hammer charred ash haft',aa,bb,.037,.044,'Scuffed hide','Hammer',24)
tube('Red leather hammer grip',aa+axis*.070,aa+axis*.264,.041,.040,'Dried clay','Hammer',22)
for i in range(12):
 p=aa+axis*(.066+i*.016)
 tube('Spiral binding on loaded hammer',p,p+axis*.006,.045,.045,'Oiled black leather','Hammer',18)
sq=(-.636,-.331,1.598)
block('Oversized rectangular hammer chassis',sq,(.203,.107,.116),'Graphite iron','Hammer',.029,(.02,.16,-.05))
block('Deep pass-through forging eye',(sq[0],sq[1]-.103,sq[2]),(.080,.014,.078),'Forged steel','Hammer',.012)
block('Far forge beating face',(-.830,-.324,1.622),(.043,.130,.136),'Forged steel','Hammer',.020,(.06,.16,-.04))
block('Near peen collar',(-.454,-.337,1.567),(.060,.105,.112),'Heat stain','Hammer',.013,(.02,.16,-.06))
block('Squared near peen plane',(-.419,-.340,1.560),(.026,.086,.090),'Forged steel','Hammer',.012,(.02,.16,-.06))
for j in range(6):
 x=-.779+j*.055;z=1.664-(x+.64)*.16
 chain('Forge-head engraved tally',[(x-.015,-.438,z-.030),(x,-.447,z),(x+.014,-.438,z-.031)],.004,'Brass','Hammer',7)
for side in [-1,1]:
 y=sq[1]+side*.109;x=sq[0]
 chain('Ember held in split iron',[(x-.057,y,1.591),(x-.025,y,1.607),(x+.034,y,1.589),(x+.060,y,1.603)],.006,'Volcanic Ember','Hammer',8)
# Bind all rigid lamellae to one skinned mesh; cloth weights already blended.
for o in parts:
    for m in list(o.modifiers):
        bpy.context.view_layer.objects.active=o
        bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Gorn_Forgework'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
data=bpy.data.armatures.new('Gorn Skeleton')
arm=bpy.data.objects.new('Gorn',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
    bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
    if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Gorn skin','ARMATURE');mod.object=arm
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
    s=sin(a); c=cos(a); ph={'Hips':(0,0,4*s,0,0,.025*(1-cos(a*2))), 'Chest':(5,2*s,-5*s),'Head':(-3,0,3*s),'ApronTop':(7+4*c,-5*s,0),'ApronHem':(15+12*c,-10*s,0)}
    for ss,tag in [(1,'L'),(-1,'R')]:
        u=s*ss; lift=max(0,c*ss)
        ph['Thigh.'+tag]=(31*u,-2*ss,0)
        ph['Shin.'+tag]=(-47*lift,-2*ss,0)
        ph['Foot.'+tag]=(20*lift-11*u,0,0)
        ph['Upper.'+tag]=(-13*u,3*ss,-1)
        ph['Fore.'+tag]=(6*lift,0,-6*ss)
    return ph
clip('idle',[(1,{}),(31,{'Chest':(-3,1,-1),'Hips':(0,0,0,0,0,-.015),'Head':(-1,3,2),'Fore.R':(5,-3,1),'Hammer':(-4,0,5),'Towel':(6,-6,9)}),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(9,{'Chest':(2,-7,-24),'Upper.R':(-25,-15,-30),'Fore.R':(-27,13,39),'Hammer':(-22,0,-18),'Head':(3,0,22)}),(15,{'Chest':(19,5,27),'Upper.R':(66,4,50),'Fore.R':(10,9,-35),'Hammer':(29,0,17),'Head':(-11,0,-21),'Towel':(11,12,-15)}),(25,{'Chest':(7,0,9),'Fore.R':(4,-4,-11)}),(34,{})])
clip('hammer',[(1,{}),(9,{'Chest':(-14,4,-16),'Upper.R':(136,-8,-16),'Fore.R':(65,13,10),'Hammer':(-32,0,-18),'Upper.L':(21,8,-9),'Head':(7,-3,12)}),(17,{'Hips':(0,0,4,.02,-.08,-.13),'Chest':(34,-1,12),'Head':(-29,0,-9),'Upper.R':(24,7,19),'Fore.R':(15,-9,-24),'Hammer':(33,0,9),'Thigh.R':(25,0,6),'Shin.R':(-30,0,0),'ApronHem':(22,0,0)}),(23,{'Chest':(20,-1,4),'Fore.R':(20,-5,-10)}),(44,{})])
clip('forge_heat',[(1,{}),(10,{'Chest':(8,-5,-26),'Fore.L':(66,14,24),'Upper.L':(47,10,-16),'Upper.R':(40,-13,-5),'Hammer':(24,-7,-34),'Head':(12,-5,18)}),(22,{'Chest':(-14,0,28),'Head':(-15,3,-8),'Upper.L':(48,-23,18),'Fore.L':(-14,8,-15),'Fore.R':(34,-8,24),'Hammer':(27,4,19),'ApronHem':(-11,0,11)}),(33,{'Chest':(-6,0,10),'Fore.L':(-9,8,6),'Hammer':(12,0,6)}),(50,{})])
clip('anvil',[(1,{}),(12,{'Hips':(0,0,0,0,.02,-.056),'Chest':(4,-7,-19),'Head':(9,0,12),'Upper.L':(67,9,-6),'Fore.L':(55,0,8),'Upper.R':(83,-15,-10),'Fore.R':(10,8,22),'Hammer':(-21,-7,9)}),(23,{'Hips':(0,0,0,0,-.07,-.12),'Chest':(36,5,16),'Head':(-27,0,-10),'Upper.L':(35,0,-21),'Fore.L':(47,0,12),'Upper.R':(32,-9,24),'Fore.R':(40,0,-22),'Hammer':(36,3,-9),'Shin.L':(-34,0,0),'Thigh.L':(31,0,0),'ApronHem':(16,0,16)}),(31,{'Chest':(13,0,12),'Head':(-9,0,-8),'Fore.L':(16,0,9)}),(48,{})])
clip('hit',[(1,{}),(5,{'Chest':(-15,9,-12),'Head':(-21,6,6),'Upper.L':(-12,10,9),'Hammer':(-14,-3,-6),'ApronHem':(-9,7,10)}),(16,{})])
clip('death',[(1,{}),(12,{'Hips':(0,0,0,.051,.07,-.214),'Chest':(16,-9,-15),'Head':(24,7,2),'Thigh.L':(32,-3,-10),'Shin.R':(-46,0,0),'Shin.L':(-38,0,0),'Upper.L':(28,-11,-4),'Upper.R':(-22,12,16)}),(32,{'Root':(-79,-18,14,.01,.05,.334),'Chest':(-6,4,-11),'Head':(-13,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Hammer':(-51,8,21),'ApronHem':(-27,10,8)}),(49,{'Root':(-83,-19,15,.01,.052,.341),'Chest':(-6,4,-10),'Head':(-14,-12,-12),'Thigh.L':(6,-6,-5),'Thigh.R':(-17,8,11),'Shin.L':(-15,0,0),'Shin.R':(-22,0,0),'Hammer':(-53,8,24),'ApronHem':(-28,10,7)})])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
bpy.ops.export_scene.gltf(filepath=str(OUT/'gorn.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
hero.data.calc_loop_triangles()
print('GORN_METRICS',len(hero.data.loop_triangles),len(data.bones),flush=True)
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(1)
def aim(o,p):o.rotation_euler=(Vector(p)-o.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,loc,w,c,size):
    d=bpy.data.lights.new(name,'AREA');d.energy=w;d.color=c;d.size=size
    o=bpy.data.objects.new(name,d);scene.collection.objects.link(o);o.location=loc;aim(o,(0,0,.98))
lamp('Sun',(-3,-4,4),360,(1,.91,.77),3.4)
lamp('Gold',(2,-3,2),150,(1,.80,.52),2.6)
lamp('River',(1,2.5,3),370,(.52,.88,1),2.2)
bpy.ops.mesh.primitive_circle_add(vertices=96,radius=1.25,fill_type='NGON',location=(0,0,-.008));ob_from('Ironworks studio base','Ground',False)
d=bpy.data.cameras.new('Battle study');c=bpy.data.objects.new('Battle study',d);scene.collection.objects.link(c);scene.camera=c;d.type='ORTHO';d.ortho_scale=2.28
c.location=(-2.65,-6.5,4.2);aim(c,(0,0,.92))
scene.render.engine='CYCLES';scene.cycles.samples=45;scene.cycles.use_denoising=False
scene.render.threads_mode='FIXED';scene.render.threads=3
scene.render.resolution_x=660;scene.render.resolution_y=740;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'gorn-preview.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Gorn.blend'),compress=True)
bpy.ops.render.render(write_still=True)
