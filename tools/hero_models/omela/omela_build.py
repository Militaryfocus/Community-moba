import bpy, math, mathutils, pathlib, json, random
from mathutils import Vector, Quaternion
from math import sin,cos,pi,exp
OUT=pathlib.Path(__file__).resolve().parent
bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
scene=bpy.context.scene
scene.unit_settings.system='METRIC'
scene.render.fps=30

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
 ('Bog Linen',(.105,.142,.052),.87),('Dyed Nettle',(.095,.30,.080),.81),('Fern Fold',(.20,.41,.109),.80),
 ('Walnut hide',(.093,.049,.022),.80),('Mud',(.028,.026,.014),.85),('Birch',(.34,.24,.093),.81),
 ('Hazel bark',(.107,.081,.028),.87),('Copper',(.392,.224,.069),.35,.67),('Boiled bronzeware',(.226,.281,.111),.46,.46),
 ('Olive Skin',(.405,.213,.137),.57),('Lips',(.295,.095,.098),.66),('Eye white',(.56,.59,.65),.37),
 ('Gold Iris',(.38,.223,.037),.33),('Brow',(.065,.037,.04),.71),('Burnt Auburn',(.225,.067,.027),.63),
 ('Russet Root',(.17,.055,.018),.7),('Toxic seed',(.202,.51,.02),.23,.05,.79),('Oxide jar',(.449,.218,.088),.7)]:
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
    points=[Vector(p) for p in points]
    V=[]
    for j,p in enumerate(points):
        tangent=points[min(j+1,len(points)-1)]-points[max(0,j-1)]
        q=tangent.to_track_quat('Z','Y')
        V.extend(tuple(p+q@Vector((r*cos(2*pi*i/N),r*sin(2*pi*i/N),0))) for i in range(N))
    faces=[tuple(range(N-1,-1,-1)),tuple(range(len(V)-N,len(V)))]
    for j in range(len(points)-1):
        faces.extend((j*N+i,j*N+(i+1)%N,(j+1)*N+(i+1)%N,(j+1)*N+i) for i in range(N))
    return add(n,V,faces,m,b,True)
def prism(n,c,poly,depth,m,b='Chest',yaw=0,lean=0,bevel=0):
    x,y,z=c;q=Quaternion((0,0,1),yaw)@Quaternion((1,0,0),lean);N=len(poly)
    vv=[tuple(Vector(c)+q@Vector((u,d,v)) ) for d in [0,depth] for u,v in poly]
    xx=add(n,vv,[tuple(range(N)),tuple(range(2*N-1,N-1,-1))]+[(j,j+N,(j+1)%N+N,(j+1)%N) for j in range(N)],m,b)
    if bevel:
        md=xx.modifiers.new('Forged bevel','BEVEL');md.width=bevel;md.segments=2
    return xx
bones={}
def B(n,a,b,p=None): bones[n]=(Vector(a),Vector(b),p)
B('Root',(0,0,0),(0,0,.24))
B('Hips',(0,.03,.91),(0,.03,1.01),'Root')
B('Chest',(0,.03,1.01),(0,.01,1.38),'Hips')
B('Head',(0,0,1.42),(0,0,1.74),'Chest')
B('Mantle',(0,.13,1.37),(0,.28,.97),'Chest')
B('MantleHem',(0,.28,.97),(0,.40,.48),'Mantle')
B('SkirtFront',(0,-.116,1.015),(0,-.23,.53),'Hips')
B('Braid',(0,.083,1.61),(.038,.22,1.20),'Head')
for s,t in [(1,'L'),(-1,'R')]:
    a=(s*.177,.01,1.34); e=(s*.286,.031,1.12)
    w=(s*(.372 if s>0 else .36),-.158,1.13 if s>0 else 1.07)
    f=(w[0]+s*.04,w[1]-.080,w[2]+.021)
    h=(s*.113,.02,.923); k=(s*.126,-.035 if s>0 else .035,.51); p=(s*.143,.004 if s>0 else .073,.105)
    B('Upper.'+t,a,e,'Chest'); B('Fore.'+t,e,w,'Upper.'+t); B('Hand.'+t,w,f,'Fore.'+t)
    B('Thigh.'+t,h,k,'Hips'); B('Shin.'+t,k,p,'Thigh.'+t); B('Foot.'+t,p,(p[0],p[1]-.129,.056),'Shin.'+t)
B('Staff',(-.382,-.23,1.11),(-.406,-.22,1.51),'Hand.R')
B('Seed',(-.49,-.23,1.73),(-.49,-.23,1.90),'Staff')
def sweep(n,fn,N,M,m,weight,th=.009):
    V=[]; w={}
    for q in range(2):
      for j in range(M):
       for i in range(N):
        u=i/(N-1)*2-1;t=j/(M-1);x,y,z=fn(t,u); idx=len(V)
        V.append((x,y+q*th,z))
        for bn,v in weight(t).items():w.setdefault(bn,[]).append((idx,v))
    L=N*M;F=[]
    for j in range(M-1):
     for i in range(N-1):
      k=j*N+i
      F += [(k,k+N,k+N+1,k+1),(k+1+L,k+N+1+L,k+N+L,k+L)]
    for i in range(N-1):
     k=(M-1)*N+i; F += [(i,i+1,i+1+L,i+L),(k,k+L,k+1+L,k+1)]
    for j in range(M-1):
     k=j*N; r=k+N-1;F += [(k,k+L,k+N+L,k+N),(r,r+N,r+N+L,r+L)]
    return add(n,V,F,m,next(iter(w)),True,w)
def leaf(n,a,b,w,m,bone,twist=0):
 a,b=Vector(a),Vector(b); axis=(b-a).normalized()
 x=axis.cross(Vector((0,1,0))).normalized()
 if x.length_squared<.01:x=axis.cross(Vector((0,0,1))).normalized()
 x=Quaternion(axis,twist)@x; up=axis.cross(x).normalized()
 v=[]; solid=w>=.025; L=10 if solid else 8;W=6 if solid else 5
 for face in ([-1,1] if solid else [-1]):
  for j in range(L):
   t=j/(L-1)
   ctr=a.lerp(b,t)+up*(w*.56*sin(pi*t)-w*.25*t**3)
   for i in range(W):
    u=i/(W-1)*2-1
    v.append(tuple(ctr+x*(u*w*(.023+.977*sin(pi*t)**.82))+up*(w*(.15*(1-u*u)+.024*face)*sin(pi*t))))
 f=[]; k=L*W
 for j in range(L-1):
  for i in range(W-1):
   q=j*W+i;f.append((q,q+1,q+1+W,q+W))
   if solid:f.append((q+k,q+k+W,q+k+W+1,q+k+1))
 if solid:
  for j in range(L-1):
   for q in [j*W,j*W+W-1]:f.append((q,q+W,q+W+k,q+k))
  for i in range(W-1):
   for q in [i,(L-1)*W+i]:f.append((q,q+k,q+1+k,q+1))
 add(n,v,f,m,bone,True)
 path=[tuple(a.lerp(b,t)+up*(w*.56*sin(pi*t)-w*.25*t**3+w*.19*sin(pi*t))) for t in [.06,.22,.38,.54,.70,.86]]
 chain('Raised leaf vein',path,.0026 if w<.04 else .004,'Fern Fold' if m=='Dyed Nettle' else 'Bog Linen',bone,5)

rings('Fitted russet undershirt',[(0,.02,.865,.177,.118),(0,.019,.981,.156,.108),(0,.019,1.08,.162,.109),(0,.011,1.20,.174,.121),(0,.011,1.29,.19,.127),(0,.012,1.37,.169,.10),(0,.001,1.426,.073,.065)],28,'Walnut hide',fn=lambda x,y,z,t,j:(x*(1+.013*sin(9*t+j)),y*(1+.026*cos(8*t-j*.9)),z))
def bod(t,u):
 return (u*(.155+.028*sin(pi*t)),-.125-.025*sin(pi*t*.8)+.04*abs(u)**3,1.372-.38*t+.018*sin(u*6)*t**3)
sweep('Segmented green velvet bodice',bod,15,16,'Dyed Nettle',lambda t:{'Chest':1})
for s in [-1,1]:
 for j in range(7):
    x,y,z=bod(.15+j*.103,s*.75)
    leaf('Decorative bodice leaf',(x*.32,y-.007,z+.038),(x,y-.007,z),.023,'Fern Fold','Chest',s*.06)
 chain('Corded side seam',[(x,y-.01,z) for x,y,z in [bod(t/9,s*.91) for t in range(10)]],.006,'Copper','Chest',7)
for z in [1.32,1.255,1.19,1.125]:
    sphere('Green corundum front closure',(0,-.157,z),(.011,.005,.012),'Boiled bronzeware','Chest',N=12)
rings('Hazel leather girdle',[(0,.022,.962,.175,.136),(0,.021,1.018,.164,.13)],24,'Walnut hide','Hips')
for s in [-1,1]:
 for j in range(3):
    sphere('Robe brass rivet',(s*(.035+j*.019),-.122+j*.004,.992),(.007,.006,.007),'Copper','Hips',N=10)
prism('Crescent relic clasp',(0,-.136,1.008),[(-.033,.010),(-.016,-.016),(.013,-.024),(.036,-.007),(.025,.017),(.016,.006),(-.011,.001)],.018,'Boiled bronzeware','Hips',bevel=.004)
for s in [-1,1]:
    def skirt(t,u,s=s):
        return (s*(.084+.071*t)+u*(.1+.087*t),-.14-.072*t+.041*sin(u*7.6+t*3.1)*(t+.1),.975-t*(.557+.10*sin(u*1.1)*s)+.04*t**4*cos(u*9))
    sweep('Petal cut outer skirt',skirt,16,19,'Dyed Nettle' if s>0 else 'Bog Linen',lambda t:{'Hips':1-min(1,t*1.3),'SkirtFront':min(1,t*1.3)})
    for k in [.87,.946]:
     v=[skirt(k,i/12-1) for i in range(25)]
     chain('Knotted linen skirt band',[(x,y-.005,z) for x,y,z in v],.0048,'Birch','SkirtFront',6)
    for k in range(4):
     x,y,z=skirt(.76,-.60+k*.4)
     leaf('Skirt herb motif',(x,y-.008,z-.046),(x+.011,y-.012,z+.046),.014,'Fern Fold','SkirtFront')
def mantle(t,u):
    return (.055*t+u*(.19+.167*t),.091+.267*t+.063*sin(u*9+t*2)*(t+.2),1.394-.926*t+.23*abs(u)*t**4+.032*sin(8*u)*t**4)
sweep('Petal cape over herb dress',mantle,20,24,'Bog Linen',lambda t:{'Mantle':1-min(1,max(0,(t-.22)*1.6)),'MantleHem':min(1,max(0,(t-.22)*1.6))})
for j in [.88,.95]:
    chain('Cape verdigris weave',[(x,y+.012,z) for x,y,z in [mantle(j,i/16-1) for i in range(33)]],.005,'Fern Fold','MantleHem',7)
for j in range(8):
 t=j/7;x,y,z=mantle(t*.64+.12,t*1.4-.7)
 leaf('Cape layered leaf',(x,y+.017,z),(x+.029,y+.024,z-.116),.023,'Fern Fold' if j%2==0 else 'Dyed Nettle','Mantle' if t<.24 else 'MantleHem')
for s,t in [(1,'L'),(-1,'R')]:
 a,e,_=bones['Upper.'+t]; _,w,_=bones['Fore.'+t];_,f,_=bones['Hand.'+t]
 sphere('Gathered hemp shoulder',a.lerp(e,.31),(.088,.095,.117),'Bog Linen','Upper.'+t,N=24)
 tube('Dyed linen sleeve',a,e,.092,.063,'Dyed Nettle','Upper.'+t,16)
 sphere('Sleeve elbow fold',e,(.063,.065,.063),'Bog Linen','Upper.'+t,N=18)
 tube('Leather forearm',e,w,.065,.044,'Walnut hide','Fore.'+t,16)
 for j in range(5):
    q=e.lerp(w,.13+j*.137);x=.072-j*.005
    tube('Tied hazel cuff band',q,q.lerp(w,.08)+Vector((0,-.002,0)),x,x,'Birch' if j%2==0 else 'Bog Linen','Fore.'+t,12)
 sphere('Dyed leather palm',w.lerp(f,.49),(.044,.059,.034),'Walnut hide','Hand.'+t,N=20)
 for j in range(4):
    p=f+Vector((.021*j-.032,0,.009));end=p+Vector((s*.005,-.032+.004*abs(j-1),.010))
    tube('Gloved fingers',p,end,.01,.008,'Walnut hide','Hand.'+t,10)
    sphere('Bronze nail tip',end,(.008,.01,.008),'Boiled bronzeware','Hand.'+t,N=8)
 sphere('Thumb',w.lerp(f,.47)+Vector((-s*.032,-.014,.020)),(.017,.036,.016),'Walnut hide','Hand.'+t,N=14)
 h,k,_=bones['Thigh.'+t];_,a,_=bones['Shin.'+t]
 tube('Dark linen leggings',h,k,.094,.069,'Mud','Thigh.'+t,18)
 sphere('Leather knee',k,(.074,.070,.078),'Walnut hide','Shin.'+t,N=20)
 tube('Tall fitted leather boot',k,a,.067,.053,'Walnut hide','Shin.'+t,18)
 for j in range(4):
    p=k.lerp(a,.17+j*.18)
    tube('Leather boot wraps',p,p+Vector((0,.003,-.017)),.071-j*.004,.071-j*.004,'Bog Linen','Shin.'+t,13)
 for j in range(5):
    p=k.lerp(a,.21+.12*j)
    chain('Hemp cross lacing',[(p.x-.023,p.y-.064,p.z+.011),(p.x+.019,p.y-.065,p.z-.011)],.0037,'Birch','Shin.'+t,7)
 rings('Leather foot',[(a.x,a.y-.062,.01,.066,.135),(a.x,a.y-.062,.040,.066,.133),(a.x,a.y-.071,.062,.060,.117),(a.x,a.y-.019,.125,.054,.084),(a.x,a.y,.155,.05,.077)],18,'Walnut hide','Foot.'+t)
 rings('Toughened outsole',[(a.x,a.y-.062,0,.068,.136),(a.x,a.y-.062,.018,.069,.136)],18,'Mud','Foot.'+t)
for j in range(6):
 x=.133+.039*j; y=.041-.037*j; z=1.435-.022*j
 leaf('Asymmetric fern shoulder fronds',(x-.05,y+.04,z-.031),(x+.091,y-.012,z+.012),.029,'Fern Fold' if j%2==0 else 'Dyed Nettle','Upper.L')
for i,(x,y) in enumerate([(-.15,-.095),(.13,-.111),(.174,-.057)]):
 z=.896-.025*(i%2);w=.033+i*.004
 rings('Round clay field flask',[(x,y,z-.063,w*.60,w*.67),(x,y,z-.054,w*.91,w*.88),(x,y,z-.022,w,w),(x,y,z+.016,w*.91,w*.88),(x,y,z+.039,w*.58,w*.58),(x,y,z+.060,w*.46,w*.46),(x,y,z+.069,w*.52,w*.52)],24,'Oxide jar' if i!=1 else 'Boiled bronzeware','Hips')
 rings('Cork stopper',[(x,y,z+.068,w*.43,w*.43),(x,y,z+.083,w*.45,w*.45)],14,'Birch','Hips')
 chain('Braided flask shoulder strap',[(x-.021,y+.011,z+.018),(x-.02,y-.011,z+.04),(x,y+.005,1.002),(x+.018,y+.01,z+.042)],.005,'Birch','Hips',8)
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'ratibor_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
F=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point
    x*=.94-.12*exp(-((h-6.63)/.32)**2)+.04*exp(-((h-7.18)/.21)**2)
    f-=.042*exp(-((h-7.)/.45)**2)*exp(-((x)/.22)**2)
    return (x*.115,-(f-.62)*.112,1.752+(h-8.491)*.127)
HV=[headpos(v) for v in body]
head=add('Sculpted anatomical face (CC0 base)',HV,F,'Olive Skin','Head',True)
head.data.materials.append(M['Lips'])
for j,f in enumerate(F):
 x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
 if abs(x)<.377 and d>1.515 and 6.59<h<6.78:
    head.data.polygons[j].material_index=1
for s in [-1,1]:
 eye=headpos((s*.3077,7.2842,1.2453))
 sphere('Eye whites',eye,(.016,.019,.016),'Eye white','Head',N=20)
 sphere('Blue-gray iris',(eye[0]+s*.001,eye[1]-.018,eye[2]+.001),(.0071,.0044,.0075),'Gold Iris','Head',N=16)
 sphere('Pupil',(eye[0]+s*.001,eye[1]-.0213,eye[2]+.001),(.0038,.0023,.004),'Brow','Head',N=12)
 chain('Arched brows',[headpos((s*x,h,d)) for x,h,d in [(.133,7.452,1.343),(.245,7.533,1.326),(.36,7.509,1.257),(.49,7.445,1.196)]],.0029,'Brow','Head',7)
 chain('Silver dangling earrings',[(s*.103,-.022,1.557),(s*.111,-.024,1.518),(s*.118,-.021,1.494)],.0037,'Copper','Head',8)
 sphere('Stormglass earrings',(s*.118,-.021,1.487),(.008,.009,.014),'Toxic seed','Head',N=12)
scalp=[]
for f in F:
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
    if h>(7.12 if d<.3 else (7.51 if d<.98 else 7.98-.26*abs(x))):scalp.append(f)
P=[(x*1.065,y*1.075+.005,z+.014) for x,y,z in HV]
use=sorted(set(i for f in scalp for i in f)); mp={j:i for i,j in enumerate(use)}
add('Storm-grey hair cap',[P[i] for i in use],[tuple(mp[i] for i in f) for f in scalp],'Russet Root','Head',True)
def catmull(points,t):
    a,b,c,d=points
    return .5*((2*b)+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t*t*t)
def hairlock(guides,m,b='Head',thick=1):
    p=[Vector(x) for x in guides]; p=[p[0]]+p+[p[-1]]
    curve=[catmull(p[i:i+4],j/4) for i in range(len(p)-3) for j in range(4)]+[p[-1]]
    v=[]; ridges=6;scale=len(curve)-1
    for i,c in enumerate(curve):
        tangent=(curve[min(scale,i+1)]-curve[max(0,i-1)]).normalized()
        n=tangent.cross(Vector((0,0,1)))
        if n.length_squared<.0001:n=tangent.cross(Vector((1,0,0)))
        n.normalize(); v_up=tangent.cross(n).normalized()
        u=i/scale
        radius=(.003+sin(pi*u)**.74*.017)*thick
        for j in range(ridges):
            a=2*pi*j/ridges
            v.append(tuple(c+n*(radius*cos(a))+v_up*(radius*.47*sin(a))))
    f=[(i*ridges+j,i*ridges+(j+1)%ridges,(i+1)*ridges+(j+1)%ridges,(i+1)*ridges+j) for i in range(scale) for j in range(ridges)]
    add("Braided copper strand",v,f,m,b,True)
def hood(t,u):
 a=(u+1)*pi/2
 x=cos(a)*(.115+.062*t)-.018*t
 y=-.046+.126*t+(.020+.082*t)*sin(a)
 z=1.462+(.294-.075*t)*sin(a)+.045*t+(.016+.024*t)*sin(a*9)*sin(t*pi)
 return x,y,z
sweep('Woodland pointed hood',hood,26,21,'Dyed Nettle',lambda t:{'Head':1})
for j in [0,.082]:
 chain('Frayed hood piping',[(x,y-.006,z) for x,y,z in [hood(j,i/13-1) for i in range(27)]],.0054,'Birch','Head',8)
for s in [-1,1]:
 for j in range(6):
    t=j/5
    hairlock([(s*(.064+.017*t),-.05+.030*t,1.725-.047*t),(s*(.094+.012*t),-.063+.032*t,1.643-.042*t),(s*(.099+.01*t),-.021+.025*t,1.562-.033*t),(s*(.080+.012*t),.021+.019*t,1.492+.01*t)],'Burnt Auburn' if j%4 else 'Russet Root',thick=.95)
for k in range(3):
 p=[]
 for j in range(11):
    t=j/10;a=k*2*pi/3+t*pi*5
    p.append((.045*t+(.025-.015*t)*cos(a),.106+.115*t+(.028-.016*t)*sin(a),1.661-.391*t))
 hairlock(p,'Burnt Auburn' if k%2 else 'Russet Root','Braid',1.33)
# Split carved yew staff, with exposed spring-wood streaks and a cradle of fresh mistletoe.
def bark(n,pts,rs,seed=12,N=19):
 V=[];R=random.Random(seed)
 phase=[R.random()*2*pi for i in range(4)]
 for j,p in enumerate(pts):
    p=Vector(p)
    tangent=Vector(pts[min(j+1,len(pts)-1)])-Vector(pts[max(0,j-1)])
    q=tangent.to_track_quat('Z','Y')
    for i in range(N):
     a=i*2*pi/N
     r=rs[j]*(1+.17*sin(a*5+phase[0]+j*.4)+.065*sin(a*8+phase[1]+j*.84))
     V.append(tuple(p+q@Vector((r*cos(a),r*sin(a),0))))
 F=[tuple(range(N-1,-1,-1))]
 for j in range(len(pts)-1):
    F.extend((j*N+i,j*N+(i+1)%N,(j+1)*N+(i+1)%N,(j+1)*N+i) for i in range(N))
 F.append(tuple(range(len(V)-N,len(V))))
 o=add(n,V,F,'Hazel bark','Staff',True)
 o.data.materials.append(M['Birch'])
 for j,f in enumerate(o.data.polygons):
    if j%N in [7,10] and j%5: f.material_index=1
 return o
p=[(-.448,.118,.043),(-.444,.09,.166),(-.434,.055,.366),(-.409,.018,.578),(-.383,-.093,.79),(-.382,-.196,1.024),(-.384,-.235,1.16),(-.406,-.20,1.362),(-.467,-.20,1.540),(-.505,-.201,1.665),(-.554,-.179,1.773),(-.569,-.157,1.873)]
bark('Gnarled yew shaft',p,[.028,.027,.023,.024,.027,.027,.029,.035,.045,.041,.028,.005])
paths=[
 [p[8],(-.372,-.255,1.557),(-.317,-.28,1.642),(-.323,-.26,1.777),(-.380,-.232,1.823),(-.401,-.197,1.878)],
 [p[8],(-.495,-.16,1.598),(-.507,-.106,1.725),(-.457,-.083,1.815),(-.404,-.092,1.856)],
 [p[9],(-.579,-.211,1.647),(-.638,-.226,1.699),(-.654,-.215,1.783)],
 [p[9],(-.504,-.279,1.676),(-.473,-.337,1.739),(-.431,-.324,1.828)],
 [p[10],(-.592,-.162,1.783),(-.629,-.103,1.827),(-.620,-.077,1.878)]]
for k,branch in enumerate(paths):
 bark('Twisted yew branch',branch,[.032*(1-j/(len(branch)-1))+.004 for j in range(len(branch))],k+19,15)
 for i in range(3):
    root=Vector(branch[min(len(branch)-2,i+1)])
    end=root+Vector(((.071 if i%2 else -.063),-.053+.042*i,.059+.014*k))
    leaf('Young mistletoe leaf',root,end,.021,'Fern Fold' if i%2 else 'Dyed Nettle','Staff',i*.43)
for i in range(8):
 t=i/8
 c=(-.45+.036*cos(t*2*pi),-.236+.033*sin(t*2*pi),1.73+.02*sin(t*8*pi))
 sphere('Mistletoe pearly fruit',c,(.018,.016,.018),'Toxic seed' if i==0 else 'Birch','Seed',N=14)
sphere('Glowing centerpiece seed',(-.453,-.211,1.744),(.047,.036,.053),'Toxic seed','Seed',N=20)
for i in range(6):
 p1=Vector(p[6]).lerp(p[5],i*.105)
 tube('Staff hand grip bindings',p1,p1+Vector((0,.003,.012)),.034,.033,'Birch','Staff',15)
from collections import Counter
counts=Counter()
for o in parts:
 o.data.calc_loop_triangles(); counts[o.name.split(".")[0]]+=len(o.data.loop_triangles)
print("DETAIL",counts.most_common())
for o in parts:
 for m in list(o.modifiers):
    bpy.context.view_layer.objects.active=o
    bpy.ops.object.modifier_apply(modifier=m.name)
bpy.ops.object.select_all(action='DESELECT')
for o in parts:o.select_set(True)
bpy.context.view_layer.objects.active=parts[0];bpy.ops.object.join()
hero=bpy.context.object;hero.name='Omela_Woodland'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
data=bpy.data.armatures.new('Omela Skeleton')
arm=bpy.data.objects.new('Omela',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
 bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
 if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Omela skin','ARMATURE');mod.object=arm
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
        ph["Fore."+tag]=(6*lift,0,-6*ss)
    ph["SkirtFront"]=(-8-3*c,0,6*s); ph["Braid"]=(10+7*c,0,-9*s); ph["Staff"]=(5*c,9*s,3*s)
    return ph
def casting(lean,turn,left,right,cape,root=(0,0,0),core=0):
 return {'Chest':(lean,1,turn),'Head':(-lean*.36,4,-turn*.55),
 'Hips':(0,0,turn*.13,*root),'Mantle':(cape,0,-turn*.2),'MantleHem':(cape*.68,0,turn*.22),
 'Upper.L':left[0],'Fore.L':left[1],'Upper.R':right[0],'Fore.R':right[1],
 'Staff':(right[0][0]*-.45,turn*.30,right[1][2]*.31),'Seed':(0,core*.27,core),
 'SkirtFront':(-cape*.28,0,turn*.24),'Braid':(cape*.42,0,-turn*.58)}
def low(chest,twist,arm_l,arm_r,dz,stem=0):
 return casting(chest,twist,arm_l,arm_r,abs(twist)*.66,root=(0,-.017,dz),core=twist*.7)|{'Staff':(stem,twist*.45,0)}
clip('idle',[(1,{}),(18,low(-3,6,((7,-10,-14),(13,4,0)),((0,3,-3),(-4,-3,1)),-.021,3)),(36,low(1,-4,((-2,5,-4),(6,-9,6)),((5,-9,-5),(8,1,7)),.011,-5)),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(8,low(-8,-18,((6,-14,-13),(25,8,-11)),((-24,10,-10),(-13,6,16)),-.032,22)),(14,low(16,25,((22,-12,14),(33,0,13)),((28,-6,16),(19,6,-13)),-.047,-14)),(28,{})])
clip('poison_thorn',[(1,{}),(9,low(-11,-15,((12,-17,17),(24,-5,-11)),((-21,37,-12),(-3,12,24)),-.045,25)),(15,low(19,22,((28,-17,15),(21,4,12)),((62,-9,8),(33,3,-21)),-.064,-22)),(21,low(9,12,((17,-9,9),(20,-5,9)),((34,14,9),(25,1,-17)),-.022,-18)),(35,{})])
clip('binds',[(1,{}),(10,low(-5,25,((30,-11,-34),(33,9,24)),((19,10,-18),(16,0,23)),-.022,-16)),(19,low(14,-30,((68,-13,-23),(24,-8,-28)),((36,11,26),(14,-11,-14)),-.047,15)),(24,low(10,-10,((49,-13,-19),(21,-6,-22)),((18,10,14),(11,-9,-7)),-.028,9)),(42,{})])
clip('mire',[(1,{}),(11,low(-13,-3,((61,-31,17),(38,-11,6)),((43,25,-25),(26,4,-21)),-.033,16)),(22,low(26,3,((16,-26,18),(49,12,12)),((24,23,-12),(33,-8,-28)),-.142,-20)|{'Thigh.L':(27,-5,2),'Thigh.R':(27,5,-2),'Shin.L':(-33,-5,4),'Shin.R':(-33,5,-4)}),(32,low(12,2,((21,-18,14),(22,7,6)),((14,21,-11),(17,-8,-21)),-.08,-8)),(50,{})])
clip('hit',[(1,{}),(5,low(-20,-14,((-16,-8,2),(22,-12,8)),((-12,8,-20),(13,-5,12)),-.040,-19)),(17,{})])
fall={'Root':(-73,-12,-14,.017,.087,.285),'Hips':(0,2,0),'Chest':(-8,8,2),'Head':(-12,8,12),'Thigh.L':(7,8,1),'Thigh.R':(11,-8,-2),'Shin.R':(-27,4,2),'Shin.L':(-12,-7,0),'Upper.L':(9,-11,-28),'Upper.R':(21,31,34),'Fore.L':(5,-5,-16),'Fore.R':(-13,15,12),'Mantle':(-16,0,9),'MantleHem':(-25,7,5),'Braid':(-9,8,9),'Staff':(18,0,25),'Seed':(0,92,3)}
clip('death',[(1,{}),(10,low(-18,10,((-16,-8,2),(22,-12,8)),((-12,8,-20),(13,-5,12)),-.115,-4)|{'Thigh.L':(27,-4,1),'Shin.L':(-39,0,0),'Thigh.R':(-13,7,0)}),(31,fall),(48,fall)])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
hero.data.calc_loop_triangles()
print('METRICS',len(hero.data.loop_triangles),len(data.bones),len(hero.data.materials))
bpy.ops.export_scene.gltf(filepath=str(OUT/'omela.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(1)
show=low(-7,-8,((2,-4,-16),(14,0,2)),((-4,-9,9),(4,-4,4)),-.014,15)
for bone in arm.pose.bones:
    bone.rotation_mode='QUATERNION'
    bone.rotation_quaternion=rot(bone.name,show.get(bone.name,(0,0,0))[:3])
bpy.context.view_layer.update()
make_mat('Studio ground',(.037,.058,.094),.78,.11)
bpy.ops.mesh.primitive_plane_add(size=200,location=(0,0,-.005));ob_from('Showcase floor','Studio ground',False)
def aim(o,p):o.rotation_euler=(Vector(p)-o.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,loc,w,c,size):
 d=bpy.data.lights.new(name,'AREA');d.energy=w;d.color=c;d.size=size
 o=bpy.data.objects.new(name,d);scene.collection.objects.link(o);o.location=loc;aim(o,(0,0,1.10))
lamp('Moonlight',(-2.3,-4.1,4.7),380,(.76,.86,1),2.6);lamp('Morning fill',(2.6,-2.8,2.9),195,(1,.84,.68),2.8)
lamp('Azure rim',(1.0,2.4,3.8),440,(.49,.80,.60),1.9);lamp('Warm bounce',(-2,1,1.4),93,(1,.61,.41),2)
d=bpy.data.cameras.new('Hero showcase'); cam=bpy.data.objects.new('Hero showcase',d);scene.collection.objects.link(cam);scene.camera=cam;d.type='ORTHO';d.ortho_scale=2.33
cam.location=(2.18,-6.8,2.95);aim(cam,(.05,-.015,.91))
scene.render.engine='CYCLES';scene.cycles.use_denoising=False;scene.cycles.samples=64
scene.render.resolution_x=720;scene.render.resolution_y=820;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'Omela-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Omela.blend'),compress=True)
bpy.ops.render.render(write_still=True)
