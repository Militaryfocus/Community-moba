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
 ('Midnight linen',(.016,.038,.105),.84),('Cornflower dye',(.022,.071,.168),.70),
 ('Sky silk',(.033,.18,.29),.66),('Silver wire',(.42,.60,.77),.33,.75),
 ('Pewter filigree',(.24,.38,.48),.43,.68),('Copper clasps',(.53,.277,.11),.38,.67),
 ('Glove leather',(.045,.033,.036),.72),('Sole leather',(.013,.015,.023),.88),
 ('Skin',(.53,.277,.205),.57),('Lips',(.377,.149,.128),.63),('Eye white',(.41,.44,.46),.42),
 ('Blue iris',(.027,.25,.46),.33),('Brow',(.065,.037,.04),.71),
 ('Pearl hair',(.63,.62,.56),.52),('Ash hair',(.30,.29,.269),.58),
 ('Stormglass',(.081,.35,.92),.20,.31,1.2),('Thunder heart',(.21,.56,1),.23,.22,2.1)]:
    make_mat(*args)
make_mat('Ivory stormsilk',(.72,.76,.76),.63)
make_mat('Deep peacock',(.016,.14,.155),.57)
make_mat('Frost pearl',(.57,.74,.78),.27,.64)
make_mat('Patina silver',(.27,.44,.47),.36,.71)
make_mat('Prussian cuffs',(.019,.050,.090),.61)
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
B('Astrolabe',(.456,-.24,1.24),(.456,-.24,1.49),'Hand.L')
B('Core',(.456,-.24,1.341),(.456,-.24,1.47),'Astrolabe')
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
def knot(n,x,y,z,r,m,b):
    # Four closed motifs form an original woven quartered storm sign.
    for j in range(4):
     a=j*pi/2
     pts=[(.07,0),(.38,.17),(.65,0),(.38,-.17),(.07,0)]
     chain(n,[(x+r*(u*cos(a)-v*sin(a)),y,z+r*(u*sin(a)+v*cos(a))) for u,v in pts],r*.039,m,b,6)
rings('Fitted stormweave gambeson',[(0,.02,.885,.192,.119),(0,.019,.981,.157,.111),(0,.019,1.07,.148,.11),(0,.015,1.18,.169,.124),(0,.009,1.27,.188,.128),(0,.014,1.37,.169,.101),(0,0,1.405,.076,.067)],36,'Midnight linen',fn=lambda x,y,z,t,j:(x*(1+.013*sin(9*t+j)),y*(1+.026*cos(8*t-j*.9)),z))
rings('Raised collar of silver stitched linen',[(0,0,1.35,.122,.098),(0,.001,1.399,.103,.071),(0,.001,1.442,.079,.068)],29,'Cornflower dye')
rings('Silver hem of collar',[(0,.001,1.428,.083,.073),(0,.000,1.443,.081,.071)],28,'Silver wire')
# Asymmetric fabric lapels, with embroidered contour and layered texture folds.
for side in [-1,1]:
    def lap(t,u,s=side):
        return (s*(.112-t*.065)+(.068-.035*t)*u,-.107-.051*sin(pi*t*.68)-.01*cos(pi*u),1.389-.377*t)
    sweep('Diagonal coat lapel',lap,8,14,'Ivory stormsilk' if side>0 else 'Deep peacock',lambda t:{'Chest':1})
    for e in [-.94,.94]:
        chain('Hand stitched lapel braid',[(x,y-.005,z) for x,y,z in [lap(i/16,e) for i in range(17)]],.0042,'Silver wire','Chest',7)
for z in [1.32,1.255,1.19,1.125]:
    knot('Front stitch: quartered rain motif',0,-.150,z,.040,'Copper clasps','Chest')
rings('Wide leather girdle',[(0,.018,.969,.170,.128),(0,.018,1.027,.158,.121)],32,'Glove leather','Hips')
for s in [-1,1]:
    for j in range(3):
        sphere('Buckled sash caps',(s*(.073+j*.026),-.111+j*.007,1.003),(.009,.005,.010),'Copper clasps','Hips',N=10)
prism('Girdle clasp',(0,-.123,.999),[(-.052,0),(-.032,-.032),(.032,-.032),(.052,0),(.032,.032),(-.032,.032)],.024,'Pewter filigree','Hips',bevel=.004)
knot('Girdle silver knot',0,-.129,.999,.046,'Silver wire','Hips')
# Blue open coat tails leave silhouette room between the legs.
for s in [-1,1]:
    def skirt(t,u,s=s):
        return (s*(.081+.064*t)+u*(.085+.051*t),-.102-.073*t+.021*sin(u*8.6+t*3.1)*(t+.1),.975-t*(.419+.087*sin(u*1.1)*s))
    sweep('Split blue coat tail',skirt,17,17,'Cornflower dye' if s>0 else 'Midnight linen',lambda t:{'Hips':1-min(1,t*1.3),'SkirtFront':min(1,t*1.3)})
    for k in [.89,.95]:
        v=[skirt(k,i/12-1) for i in range(25)]
        chain('Tail hem braided stripe',[(x,y-.004,z) for x,y,z in v],.004,'Silver wire','SkirtFront',6)
    for k in range(3):
        x,y,z=skirt(.72,-.49+k*.49)
        knot('Coat embroidery',x,y-.014,z,.049,'Silver wire','SkirtFront')
def mantle(t,u):
    return (.105*t+u*(.20+.205*t),.099+.268*t+.047*sin(u*9+t*2)*(t+.2),1.394-.926*t+.13*abs(u)*t**4+.032*sin(8*u)*t**4)
sweep('Split weighted cape',mantle,20,24,'Ivory stormsilk',lambda t:{'Mantle':1-min(1,max(0,(t-.22)*1.6)),'MantleHem':min(1,max(0,(t-.22)*1.6))})
for j in [.90,.955]:
    chain('Cape silver wave trim',[(x,y+.012,z) for x,y,z in [mantle(j,i/16-1) for i in range(33)]],.0048,'Silver wire','MantleHem',7)
for u in [-.62,-.31,0,.31,.62]:
    x,y,z=mantle(.81,u);knot('Cape heraldic rain cells',x,y+.017,z,.069,'Pewter filigree','MantleHem')
for s,t in [(1,'L'),(-1,'R')]:
    a,e,_=bones['Upper.'+t]; _,w,_=bones['Fore.'+t];_,f,_=bones['Hand.'+t]
    sphere('Sleeve structural quilting',a.lerp(e,.31),(.102,.098,.12),'Sky silk','Upper.'+t,N=24)
    tube('Tapered lower sleeve',a,e,.093,.069,'Cornflower dye','Upper.'+t,16)
    sphere('Bent sleeve elbow',e,(.073,.07,.073),'Midnight linen','Upper.'+t,N=18)
    tube('Fitted forearm sleeve',e,w,.069,.044,'Midnight linen','Fore.'+t,18)
    for j in range(6):
        q=e.lerp(w,.13+j*.129)
        tube('Silver spiral cuff band',q,q.lerp(w,.075)+Vector((0,-.002,0)),.073-j*.004,.071-j*.004,'Pewter filigree' if j%2 else 'Silver wire','Fore.'+t,12)
    sphere('Leather palm',w.lerp(f,.49),(.046,.060,.036),'Glove leather','Hand.'+t,N=20)
    for j in range(4):
        k=Vector((.023*j-.035,0,.009));p=f+k; end=p+Vector((s*.005,-.033+.004*abs(j-1),.012))
        tube('Gloved finger articulation',p,end,.011,.0085,'Glove leather','Hand.'+t,10)
        sphere('Silver finger cap',end,(.009,.01,.009),'Silver wire','Hand.'+t,N=8)
    sphere('Thumb',w.lerp(f,.47)+Vector((-s*.032,-.014,.020)),(.017,.036,.016),'Glove leather','Hand.'+t,N=14)
    h,k,_=bones['Thigh.'+t];_,a,_=bones['Shin.'+t]
    tube('Riding breeches',h,k,.094,.069,'Midnight linen','Thigh.'+t,18)
    sphere('Knee seam',k,(.074,.070,.078),'Glove leather','Shin.'+t,N=20)
    tube('Tall fitted leather boot',k,a,.067,.053,'Glove leather','Shin.'+t,18)
    for j in range(4):
        p=k.lerp(a,.17+j*.18)
        tube('Crosswind boot straps',p,p+Vector((0,.003,-.017)),.071-j*.004,.071-j*.004,'Pewter filigree' if j==0 else 'Midnight linen','Shin.'+t,13)
    for j in range(5):
        p=k.lerp(a,.21+.12*j)
        chain('Boot silver cross lace',[(p.x-.023,p.y-.064,p.z+.011),(p.x+.019,p.y-.065,p.z-.011)],.0037,'Copper clasps','Shin.'+t,7)
    rings('Folded leather foot',[(a.x,a.y-.062,.01,.066,.135),(a.x,a.y-.062,.040,.066,.133),(a.x,a.y-.071,.062,.060,.117),(a.x,a.y-.019,.125,.054,.084),(a.x,a.y,.155,.05,.077)],18,'Glove leather','Foot.'+t)
    rings('Double stacked outsole',[(a.x,a.y-.062,0,.068,.136),(a.x,a.y-.062,.018,.069,.136)],18,'Sole leather','Foot.'+t)
for j in range(4):
    prism('Storm feather mantle armour',(-.155-j*.021,-.085,1.39-j*.034),[(-.102,0),(-.069,.055),(.048,.059),(.079,.012),(.021,-.057),(-.053,-.052)],.142,'Pewter filigree' if j%2 else 'Silver wire','Upper.R',yaw=-.22,lean=.1,bevel=.007)
for s in [-1,1]:
    sphere('Filigreed mantle button',(s*.164,-.086,1.352),(.027,.012,.024),'Copper clasps','Chest',N=18)
chain('Clasp chain',[(-.162,-.103,1.35),(-.086,-.137,1.309),(0,-.145,1.298),(.083,-.14,1.322),(.163,-.103,1.353)],.006,'Silver wire','Chest',9)
# The weather-mage gets an asymmetric ivory collar and woven silver capes, not metal plate armour.
scarf=[(-.050,.033),(.009,.051),(.063,.029),(.069,-.011),(.005,-.037),(-.035,-.028)]
for j in range(3):
    prism('Folded high stormsilk on one shoulder',(-.156-j*.026,-.074,1.405-j*.029),
        scarf,.118,'Ivory stormsilk','Upper.R',-.15,.25,.009)
for side,tag in [(1,'L'),(-1,'R')]:
    a,e,_=bones['Upper.'+tag];_,w,_=bones['Fore.'+tag]
    p=e.lerp(w,.54)
    tube('Tapered weather bracer',e.lerp(w,.24),e.lerp(w,.80),.067,.056,'Prussian cuffs','Fore.'+tag,15)
    for f in [.32,.68]:
        pt=e.lerp(w,f)
        tube('Silver azimuth tick band',pt,pt+(w-e)*.046,.069-f*.013,.069-f*.013,'Patina silver','Fore.'+tag,15)
    knot('Engraved cuff compass',p.x,p.y-.061,p.z,.053,'Frost pearl','Fore.'+tag)
chain('Pearl mantle edge',[(-.210,-.091,1.408),(-.161,-.139,1.391),(-.107,-.146,1.366),
    (.077,-.151,1.324),(.188,-.092,1.359)],.0052,'Frost pearl','Chest',8)
prism('Storm seal throat clasp',(0,-.116,1.375),[(-.030,0),(-.014,-.028),(.014,-.028),(.030,0),
    (.014,.028),(-.014,.028)],.016,'Patina silver','Chest',bevel=.004)
sphere('Storm seal luminous stone',(0,-.123,1.375),(.016,.009,.017),'Stormglass','Chest',N=16)
import struct,zlib,base64
raw=zlib.decompress(base64.b85decode((OUT/'ratibor_head.b85').read_bytes()))
count,nfaces=struct.unpack_from('<HH',raw)
body=[tuple(t/1000 for t in struct.unpack_from('<hhh',raw,4+6*i)) for i in range(count)]
F=[struct.unpack_from('<HHHH',raw,4+6*count+8*i) for i in range(nfaces)]
def headpos(point):
    x,h,f=point
    x*=.94-.12*exp(-((h-6.63)/.32)**2)+.04*exp(-((h-7.18)/.21)**2)
    f-=.042*exp(-((h-7.)/.45)**2)*exp(-((x)/.22)**2)
    # Relax the neutral expression: close the open base-mesh lip seam while
    # sculpting lip corners symmetrically and keeping nose/chin unaffected.
    if f > 1.15:
        lip = .64 * exp(-((h-6.675)/.24)**2) * exp(-(x/.36)**4)
        h = 6.675 + (h-6.675) * (1.-lip)
        h += .020 * exp(-((abs(x)-.27)/.10)**2) * exp(-((h-6.68)/.16)**2)
    return (x*.115,-(f-.62)*.112,1.752+(h-8.491)*.127)
HV=[headpos(v) for v in body]
head=add('Sculpted anatomical face (CC0 base)',HV,F,'Skin','Head',True)
head.data.materials.append(M['Lips'])
for j,f in enumerate(F):
 x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
 if abs(x)<.377 and d>1.515 and 6.59<h<6.78:
    head.data.polygons[j].material_index=1
for s in [-1,1]:
 eye=headpos((s*.3077,7.2842,1.2453))
 sphere('Eye whites',eye,(.0148,.018,.0128),'Eye white','Head',N=20)
 sphere('Blue-gray iris',(eye[0]+s*.001,eye[1]-.018,eye[2]+.001),(.0076,.0046,.0070),'Blue iris','Head',N=16)
 sphere('Pupil',(eye[0]+s*.001,eye[1]-.0213,eye[2]+.001),(.0036,.0022,.0038),'Brow','Head',N=12)
 chain('Arched brows',[headpos((s*x,h,d)) for x,h,d in [(.133,7.452,1.343),(.245,7.495,1.326),(.36,7.492,1.257),(.49,7.445,1.196)]],.0029,'Brow','Head',7)
 chain('Silver dangling earrings',[(s*.103,-.022,1.557),(s*.111,-.024,1.518),(s*.118,-.021,1.494)],.0037,'Copper clasps','Head',8)
 sphere('Stormglass earrings',(s*.118,-.021,1.487),(.008,.009,.014),'Stormglass','Head',N=12)
scalp=[]
for f in F:
    x,h,d=(sum(body[i][axis] for i in f)/4 for axis in range(3))
    if h>(7.12 if d<.3 else (7.51 if d<.98 else 7.98-.26*abs(x))):scalp.append(f)
P=[(x*1.065,y*1.075+.005,z+.014) for x,y,z in HV]
use=sorted(set(i for f in scalp for i in f)); mp={j:i for i,j in enumerate(use)}
add('Storm-grey hair cap',[P[i] for i in use],[tuple(mp[i] for i in f) for f in scalp],'Ash hair','Head',True)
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
    add('Sculpted hair strand',v,f,m,b,True)
for j in range(20):
 t=j/19
 hairlock([(-.058+.12*t,-.076+.01*t,1.695+.037*sin(pi*t)),(-.073+.115*t,-.070+.049*t,1.73+.04*sin(pi*t)),(-.038+.13*t,-.017+.047*t,1.773-.008*t),(.016+.079*t,.037+.045*t,1.753-.027*t),(.02+.067*t,.106+.007*t,1.702-.028*t)],'Ash hair' if j%5==0 else 'Pearl hair',thick=.95)
for s in [-1,1]:
 for j in range(7):
    t=j/6
    hairlock([(s*(.053+.035*t),.026+.047*t,1.752-.063*t),(s*(.088+.013*t),.042+.051*t,1.699-.033*t),(s*(.101+.011*t),.082+.032*t,1.636-.045*t),(s*(.069+.01*t),.12+.016*t,1.558+.019*t)],'Pearl hair' if j%4 else 'Ash hair',thick=.92)
hairlock([(-.041,-.027,1.756),(-.084,-.070,1.72),(-.108,-.075,1.665),(-.107,-.048,1.592)],"Ash hair",thick=.91)
hairlock([(.049,-.038,1.743),(.087,-.061,1.728),(.100,-.077,1.677),(.102,-.043,1.610)],"Pearl hair",thick=.87)
for k in range(3):
 p=[]
 for j in range(12):
    t=j/11;a=k*2*pi/3+t*pi*5
    p.append((.045*t+(.034-.016*t)*cos(a),.106+.115*t+(.031-.018*t)*sin(a),1.661-.439*t))
 hairlock(p,'Pearl hair' if k%2 else 'Ash hair','Braid',1.45)
chain('Silver circlet',[(.108*cos(t*pi/14),-.076*sin(t*pi/14)-.007,1.692+.036*sin(t*pi/14)**2) for t in range(15)],.0052,'Pewter filigree','Head',8)
prism('Storm diadem',(0,-.091,1.728),[(-.036,-.007),(-.016,.009),(0,.035),(.016,.009),(.036,-.007),(0,-.022)],.014,'Silver wire','Head',bevel=.004)
sphere('Diadem heart',(0,-.099,1.732),(.012,.008,.015),'Stormglass','Head',N=20)
# A three-ring focus floated above her casting hand, designed around a thunderstone.
C=Vector((.47,-.28,1.352))
def orbit(name,r,b,ztilt,xstretch=1,m='Silver wire'):
 q=Quaternion((0,1,0),ztilt)@Quaternion((1,0,0),.21)
 v=[]
 N=48;R=7
 for i in range(N):
    a=2*pi*i/N
    rad=Vector((cos(a),0,sin(a)))
    for j in range(R):
      u=2*pi*j/R
      p=(r+b*cos(u))*rad+Vector((0,b*sin(u),0));p.x*=xstretch
      v.append(tuple(C+q@p))
 return add(name,v,[(i*R+j,i*R+(j+1)%R,((i+1)%N)*R+(j+1)%R,((i+1)%N)*R+j) for i in range(N) for j in range(R)],m,'Astrolabe',True)
orbit('Main silver astrolabe',.173,.014,0,.92,'Frost pearl')
orbit('Patina retaining crescent',.142,.009,.21,.9,'Patina silver')
orbit('Orbit tine',.17,.007,1.04,.84,'Pewter filigree')
for i in range(10):
 a=2*pi*i/10
 p=C+Vector((.158*cos(a),-.02,.173*sin(a)));q=C+Vector((.176*cos(a),-.02,.197*sin(a)))
 tube('Gilded astrolabe index',p,q,.009,.003,'Copper clasps','Astrolabe',9)
for i in range(4):
 a=i*pi/2
 p=C+Vector((.151*cos(a),-.015,.172*sin(a)))
 sphere('Blue lodestone at cardinal point',p,(.017,.017,.017),'Stormglass','Astrolabe',N=16)
def crystal(name,c,b,r,h,mat):
 v=[tuple(c+Vector((r*cos(k*pi/3),r*sin(k*pi/3),z))) for z,r in [(-h*.42,r*.70),(h*.39,r)] for k in range(6)]
 v.extend([tuple(c+Vector((0,0,-h))),tuple(c+Vector((0,0,h)))])
 F=[]
 for i in range(6):
    j=(i+1)%6;F.extend([(i,j,j+6,i+6),(j,i,12),(i+6,j+6,13)])
 add(name,v,F,mat,b)
crystal('Faceted primary thunderstone',C,'Core',.059,.107,'Thunder heart')
for i in range(3):
 a=i*2*pi/3
 crystal('Separated glass sliver',C+Vector((.084*cos(a),.083*sin(a),.034*sin(i))), 'Core',.013,.044,'Stormglass')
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
hero=bpy.context.object;hero.name='Iskra_Stormweaver'
bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
data=bpy.data.armatures.new('Iskra Skeleton')
arm=bpy.data.objects.new('Iskra',data);scene.collection.objects.link(arm)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);bpy.context.view_layer.objects.active=arm
bpy.ops.object.mode_set(mode='EDIT')
for n,(a,b,p) in bones.items():
 bone=data.edit_bones.new(n);bone.head=a;bone.tail=b
 if p:bone.parent=data.edit_bones[p]
bpy.ops.object.mode_set(mode='OBJECT')
hero.parent=arm;mod=hero.modifiers.new('Iskra skin','ARMATURE');mod.object=arm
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
    ph["SkirtFront"]=(-8-3*c,0,6*s); ph["Braid"]=(10+7*c,0,-9*s); ph["Astrolabe"]=(5*c,9*s,3*s)
    return ph
def casting(lean,turn,left,right,cape,root=(0,0,0),core=0):
 return {'Chest':(lean,1,turn),'Head':(-lean*.36,4,-turn*.55),
 'Hips':(0,0,turn*.13,*root),'Mantle':(cape,0,-turn*.2),'MantleHem':(cape*.68,0,turn*.22),
 'Upper.L':left[0],'Fore.L':left[1],'Upper.R':right[0],'Fore.R':right[1],
 'Astrolabe':(left[0][0]*-.36,turn*.32,left[1][2]*.31),'Core':(0,core*.27,core),
 'SkirtFront':(-cape*.28,0,turn*.24),'Braid':(cape*.42,0,-turn*.58)}
clip('idle',[(1,{}),(18,casting(-2,-3,((3,1,0),(6,2,-1)),((0,0,3),(3,0,-6)),4,root=(0,0,-.013),core=115)),(36,casting(3,3,((-4,1,-1),(-3,4,0)),((2,0,-3),(-4,0,1)),2,core=258)),(61,{})])
clip('run',[(1+i*3,walk(pi*i/4)) for i in range(9)])
clip('attack',[(1,{}),(7,casting(-7,-17,((9,-4,12),(12,-4,-17)),((-28,6,-14),(-21,1,22)),11)),(13,casting(12,21,((20,-7,4),(30,2,12)),((42,-7,4),(31,0,-12)),17,root=(0,-.051,-.028),core=43)),(25,{})])
clip('bolt',[(1,{}),(9,casting(-14,-18,((6,-14,17),(25,-4,-11)),((-26,35,-20),(-15,0,42)),12,root=(.018,.025,-.035),core=80)),(16,casting(17,18,((40,-15,11),(26,4,0)),((57,5,12),(35,0,-27)),22,root=(0,-.11,-.026),core=150)),(20,casting(11,14,((33,-15,9),(20,4,0)),((39,5,9),(25,0,-22)),28,root=(0,-.068,-.025),core=170)),(35,{})])
clip('chain',[(1,{}),(8,casting(4,28,((40,-19,-22),(10,9,24)),((-13,16,-14),(5,0,30)),7)),(14,casting(-13,-34,((61,13,35),(18,-28,-22)),((65,-24,-14),(31,-9,22)),14,core=100)),(21,casting(8,24,((37,-19,-34),(26,9,22)),((42,16,19),(5,-24,30)),26,core=208)),(37,{})])
clip('field',[(1,{}),(10,casting(-12,0,((55,-24,17),(38,-11,6)),((54,28,-21),(36,5,-12)),9,root=(0,.03,.044),core=75)),(20,casting(26,3,((18,-26,16),(49,12,16)),((28,31,-16),(34,-8,-32)),26,root=(0,-.05,-.135),core=164)|{'Thigh.L':(27,-5,2),'Thigh.R':(27,5,-2),'Shin.L':(-33,-5,4),'Shin.R':(-33,5,-4)}),(26,casting(21,1,((16,-19,8),(32,12,16)),((25,28,-12),(26,-8,-29)),31,root=(0,-.04,-.102),core=201)),(45,{})])
clip('hit',[(1,{}),(5,casting(-19,-11,((-16,-8,2),(22,-12,8)),((-12,8,-20),(13,-5,12)),-8,root=(0,.092,-.041),core=26)),(16,{})])
fall={'Root':(-79,-9,15,.013,.046,.265),'Hips':(0,2,0),'Chest':(-8,8,2),'Head':(-12,8,12),'Thigh.L':(9,8,1),'Thigh.R':(10,-8,-2),'Shin.R':(-27,4,2),'Shin.L':(-12,-7,0),'Upper.L':(10,-11,-18),'Upper.R':(21,31,34),'Fore.L':(5,-5,-16),'Fore.R':(-13,15,12),'Mantle':(-16,0,9),'MantleHem':(-25,7,5),'Braid':(-9,8,9),'Astrolabe':(18,0,25),'Core':(0,92,3)}
clip('death',[(1,{}),(10,casting(-18,10,((-16,-8,2),(22,-12,8)),((-12,8,-20),(13,-5,12)),4,root=(0,.068,-.115),core=71)|{'Thigh.L':(27,-4,1),'Shin.L':(-39,0,0),'Thigh.R':(-13,7,0)}),(31,fall),(48,fall)])
for t in arm.animation_data.nla_tracks:t.mute=False
scene.frame_set(1)
bpy.ops.object.select_all(action='DESELECT');arm.select_set(True);hero.select_set(True)
bpy.context.view_layer.objects.active=arm
hero.data.calc_loop_triangles()
print('METRICS',len(hero.data.loop_triangles),len(data.bones),len(hero.data.materials))
bpy.ops.export_scene.gltf(filepath=str(OUT/'iskra.glb'),export_format='GLB',use_selection=True,export_yup=True,export_animations=True,export_animation_mode='NLA_TRACKS',export_apply=True,export_def_bones=True)
for t in arm.animation_data.nla_tracks:t.mute=True
scene.frame_set(1)
show=casting(-6,8,((27,0,-18),(16,0,5)),((-12,-18,18),(3,-14,24)),5,core=40)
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
lamp('Azure rim',(1.0,2.4,3.8),440,(.35,.61,1),1.9);lamp('Warm bounce',(-2,1,1.4),93,(1,.61,.41),2)
d=bpy.data.cameras.new('Hero showcase'); cam=bpy.data.objects.new('Hero showcase',d);scene.collection.objects.link(cam);scene.camera=cam;d.type='ORTHO';d.ortho_scale=2.19
cam.location=(2.18,-6.8,2.95);aim(cam,(.05,-.015,.91))
scene.render.engine='CYCLES';scene.cycles.use_denoising=False;scene.cycles.samples=36
scene.render.resolution_x=640;scene.render.resolution_y=740;scene.render.resolution_percentage=100
scene.render.image_settings.file_format='JPEG';scene.render.image_settings.quality=93
scene.render.filepath=str(OUT/'Iskra-3D.jpg')
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(OUT/'Iskra.blend'),compress=True)
bpy.ops.render.render(write_still=True)

scene.cycles.samples=12
scene.render.resolution_x=480;scene.render.resolution_y=380
cam.location=(3.25,-5.7,6.6);d.ortho_scale=2.86;aim(cam,(0,-.02,.92))
scene.render.filepath=str(OUT/'Iskra-Battle.jpg')
bpy.ops.render.render(write_still=True)
