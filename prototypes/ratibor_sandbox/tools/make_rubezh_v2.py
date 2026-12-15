#!/usr/bin/env python3
"""Original Rubezh arena art. Python 3 standard library only. glTF uses Godot Y-up."""
import json
import math
import random
import struct
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "assets" / "rubezh_v2"
TAU = math.tau
rng = random.Random(3206415)
PALETTE = {
    "slate": "566475", "shadow": "293843", "silver": "a9b5b3",
    "oak": "745440", "darkoak": "432f2b", "gold": "e3af67",
    "blue": "435eae", "sky": "71d9ff", "ice": "cdf8ff",
    "wine": "913f53", "red": "ff715b", "ember": "ffcb7b",
    "moss": "607b4e", "jade": "79dd8d", "mint": "cbffab",
    "tide": "38767b", "cyan": "71ead6", "pearl": "b9fff0",
}
def rgb(name):
    h = PALETTE.get(name, name)
    return tuple(int(h[i:i+2],16)/255 for i in (0,2,4))
def shade(c,f):
    return tuple(min(1.,t*f) for t in (rgb(c) if isinstance(c,str) else c))
def lerp(a,b,t):
    return tuple(i+(j-i)*t for i,j in zip(rgb(a) if isinstance(a,str) else a,rgb(b) if isinstance(b,str) else b))
def linear(x):
    return x/12.92 if x <= .04045 else ((x+.055)/1.055)**2.4
def unit(u):
    m=math.sqrt(sum(x*x for x in u))
    return tuple(x/m for x in u) if m else (0,1,0)
def sub(a,b):
    return tuple(x-y for x,y in zip(a,b))
def cross(a,b):
    return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])
def polar(x,y,z,r,a):
    return (x+math.cos(a)*r,y,z+math.sin(a)*r)

class Mesh:
    def __init__(self):
        self.p=[]; self.n=[]; self.c=[]

    def tri(self,a,b,c,color,up=False):
        n=unit(cross(sub(b,a),sub(c,a)))
        if up and n[1] < 0:
            b,c=c,b
            n=tuple(-t for t in n)
        self.p.extend((a,b,c)); self.n.extend((n,)*3)
        color=rgb(color) if isinstance(color,str) else color
        self.c.extend((tuple(linear(t) for t in color)+(1.,),)*3)

    def gradient(self,points,colors):
        for ia,ib,ic in [(0,2,1),(0,3,2)]:
            indices=(ia,ib,ic)
            a,b,c=(points[i] for i in indices)
            n=unit(cross(sub(b,a),sub(c,a)))
            for i in indices:
                self.p.append(points[i]); self.n.append(n)
                self.c.append(tuple(linear(t) for t in colors[i])+(1.,))

    def quad(self,a,b,c,d,col,up=False):
        self.tri(a,b,c,col,up); self.tri(a,c,d,col,up)

    def profile(self,x,z,levels,pal,n=8,yaw=math.pi/8,rough=.0,flat_top=True):
        radii=[(r,y) for r,y in levels]
        wobble=[rng.uniform(1-rough,1+rough) for _ in range(n)]
        rings=[[polar(x,y,z,r*wobble[i],yaw+i*TAU/n) for i in range(n)] for r,y in radii]
        for j in range(len(rings)-1):
            lo,hi=rings[j:j+2]
            for i in range(n):
                k=(i+1)%n
                c=shade(pal[j%len(pal)],rng.uniform(.88,1.08))
                self.quad(lo[i],hi[i],hi[k],lo[k],c)
        if flat_top:
            top=rings[-1]
            for i in range(n):
                self.tri((x,levels[-1][1],z),top[i],top[(i+1)%n],shade(pal[-1],rng.uniform(.96,1.06)),True)

    def block(self,x,y,z,w,h,d,c,yaw=0,bevel=.12):
        # bevel keeps edges readable in diffuse lighting.
        co,si=math.cos(yaw),math.sin(yaw)
        layers=[]
        for yy,k in [(y,0),(y+h*(1-bevel),0),(y+h,bevel)]:
            layers.append([(x+a*w*(1-k)*co-b*d*(1-k)*si,yy,z+a*w*(1-k)*si+b*d*(1-k)*co) for a,b in [(-.5,-.5),(.5,-.5),(.5,.5),(-.5,.5)]])
        for j in range(2):
            for i in range(4):
                k=(i+1)%4
                self.quad(layers[j][i],layers[j+1][i],layers[j+1][k],layers[j][k],shade(c, (0.82+i*.05) if j==0 else .97))
        self.quad(*layers[-1],shade(c,1.05),True)

    def strip(self,points,width,c):
        for a,b in zip(points,points[1:]):
            t=unit((b[2]-a[2],0,a[0]-b[0]))
            o=(t[0]*width/2,0,t[2]*width/2)
            self.quad((a[0]-o[0],a[1],a[2]-o[2]),(b[0]-o[0],b[1],b[2]-o[2]),(b[0]+o[0],b[1],b[2]+o[2]),(a[0]+o[0],a[1],a[2]+o[2]),c,True)

    def band(self,x,y,z,r,w,c,n=32,start=0,end=TAU):
        for i in range(n):
            a=start+(end-start)*i/n;b=start+(end-start)*(i+1)/n
            self.quad(polar(x,y,z,r,a),polar(x,y,z,r,b),polar(x,y,z,r-w,b),polar(x,y,z,r-w,a),c,True)

    def rune(self,x,y,z,scale,c,angle=0):
        points=[(-.48,0),(0,.64),(.48,0),(0,-.64),(-.48,0)]
        co,si=math.cos(angle),math.sin(angle)
        self.strip([(x+(a*co-b*si)*scale,y,z+(a*si+b*co)*scale) for a,b in points],.09*scale,c)

    def gem(self,x,y,z,r,h,colors,n=6,lean=(0,0)):
        rows=[]
        for rad,dy,fac in [(r*.55,0,0),(r,.23*h,.1),(r*.76,.69*h,.52),(.008,h,1)]:
            rows.append([polar(x+lean[0]*fac,y+dy,z+lean[1]*fac,rad,.2+i*TAU/n) for i in range(n)])
        for j in range(3):
            for i in range(n):
                k=(i+1)%n
                self.quad(rows[j][i],rows[j+1][i],rows[j+1][k],rows[j][k],shade(colors[(i+j)%len(colors)], .83+j*.097))

    def export(self,name):
        assert self.p and len(self.p)%3==0
        data=b"".join(struct.pack("<"+"f"*len(v),*v) for group in (self.p,self.n,self.c) for v in group)
        n=len(self.p)
        buffer_views=[{"buffer":0,"byteOffset":off,"byteLength":size,"target":34962} for off,size in [(0,n*12),(n*12,n*12),(n*24,n*16)]]
        ext=[[min(v[i] for v in self.p) for i in range(3)],[max(v[i] for v in self.p) for i in range(3)]]
        access=[{"bufferView":i,"componentType":5126,"count":n,"type":"VEC4" if i==2 else "VEC3"} for i in range(3)]
        access[0].update(min=ext[0],max=ext[1])
        gltf={"asset":{"version":"2.0","generator":"Community-moba / Rubezh V2 original art"},"scene":0,"scenes":[{"nodes":[0],"name":name}],"nodes":[{"mesh":0,"name":name}],"meshes":[{"name":name,"primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"COLOR_0":2},"material":0}]}],"materials":[{"name":"Painted surfaces","pbrMetallicRoughness":{"metallicFactor":0,"roughnessFactor":.91}}],"buffers":[{"byteLength":len(data)}],"bufferViews":buffer_views,"accessors":access}
        doc=json.dumps(gltf,separators=(",",":")).encode()
        doc+=b" "*((-len(doc))%4)
        blob=struct.pack("<4sII",b"glTF",2,28+len(doc)+len(data))+struct.pack("<I4s",len(doc),b"JSON")+doc+struct.pack("<I4s",len(data),b"BIN\0")+data
        (OUT/f"{name}.glb").write_bytes(blob)
        return len(self.p)//3

def disk(m,x,y,z,r,c,n=32):
    for i in range(n):
        m.tri((x,y,z),polar(x,y,z,r,i*TAU/n),polar(x,y,z,r,(i+1)*TAU/n),c,True)

def paving(m,x,z,r,colors):
    for i in range(5):
        a,b=r*i/5,r*(i+1)/5
        n=8+i*5
        for k in range(n):
            al=(k+.048)*TAU/n+i*.12; ar=(k+.952)*TAU/n+i*.12
            m.quad(polar(x,.028,z,a+.04,al),polar(x,.028,z,b-.04,al),polar(x,.028,z,b-.04,ar),polar(x,.028,z,a+.04,ar),rng.choice(colors),True)

def river_x(z):
    return 19.15+.72*math.sin(z*.145)+.36*math.cos(z*.32)

def terrain():
    m=Mesh()
    # Continuous hand-tinted gradient, no checkerboard or edge between river and skirt.
    def grass(x,z):
        n=.47+.24*math.sin(x*.29+z*.17)+.18*math.cos(z*.44-x*.52)+.08*math.sin(x*1.9+z*2.7)
        garden=lerp("425146","879061",n)
        slate=lerp("425458","788971",n)
        color=lerp(garden,slate,max(0.,min(1.,.51+x*.028)))
        banks=max(0.,min(1.,(abs(x)-14.)/9.))
        return lerp(color,lerp("3d5051","586a57",n),banks*.72)
    for ix in range(47):
        for iz in range(54):
            x=-52+ix*2.24;z=-60+iz*2.24
            pts=[(x,-.12,z),(x+2.24,-.12,z),(x+2.24,-.12,z+2.24),(x,-.12,z+2.24)]
            m.gradient(pts,[grass(p[0],p[2]) for p in pts])
    # River beds and shallow streaks: decor lies outside x=17 and blocks nothing.
    for side in (-1,1):
        for zi in range(-60,60):
            a=side*river_x(zi); b=side*river_x(zi+1)
            for radius,yy,col in [(1.74,-.092,"404e46"),(1.48,-.069,"668982"),(1.19,-.053,"326366"),(.81,-.042,"254b58")]:
                m.quad((a-radius,yy,zi),(a+radius,yy,zi),(b+radius,yy,zi+1),(b-radius,yy,zi+1),shade(col,rng.uniform(.94,1.045)),True)
        for k in range(78):
            z=rng.uniform(-36,36);x=side*river_x(z)+rng.uniform(-1.22,1.22)
            m.strip([(x,-.03,z),(x+rng.uniform(-.12,.12),-.03,z+rng.uniform(.22,1.0))],rng.uniform(.025,.075),rng.choice(["568b87","75aaa1","48777f"]))
        for k in range(64):
            z=rng.uniform(-34,34);x=side*(river_x(z)-1.63)-side*rng.uniform(0,.29)
            r=rng.uniform(.06,.3)
            m.profile(x,z,[(r,-.085),(.77*r,rng.uniform(-.075,.07)),(.2*r,.10)],["526766","849087"],5,rough=.19)
    # Broad road with irregular ash edging, separate slab band, no walls in the lane.
    for z in range(-27,27):
        t=.2*math.sin(z*.48)+.09*math.cos(z*1.1)
        m.quad((-4.12-t,-.077,z),(4.12+t,-.077,z),(4.13+t,-.077,z+1),(-4.13-t,-.077,z+1),rng.choice(["666249","706d50","716c52"]),True)
        m.quad((-3.25,-.052,z),(3.25,-.052,z),(3.25,-.052,z+1),(-3.25,-.052,z+1),rng.choice(["83795f","8b8165","91866c"]),True)
        # Weathered paving only where it reads well; central dais is laid over the road.
        if abs(z+.5)>6:
            for k in range(4):
                x=-2.77+k*1.41+(.22 if z%2 else 0)+rng.uniform(-.06,.06)
                w=rng.uniform(1.12,1.34)
                m.block(x,-.027,z+.47,w,.045,rng.uniform(.59,.91),rng.choice(["9f9279","a79b80","8f8875","b1a184","93866b"]),rng.uniform(-.07,.07))
            for s in (-1,1):
                m.block(3.21*s,-.035,z+.35,.31,.043,.66,rng.choice(["a09276","6c7469","938c74"]),rng.uniform(-.14,.14))
    # Routed paving merges with eroded mounds; fallen chips break the regular edge.
    for i in range(145):
        z=rng.uniform(-25,25);x=rng.choice((-1,1))*rng.uniform(2.94,4.27)
        if abs(z)<6.65: continue
        r=rng.uniform(.065,.17)
        m.profile(x,z,[(r,-.048),(.76*r,-.012),(.38*r,.034)],["786f58","9b9178"],5,rough=.16)
    for side in (-1,1):
        for z in (-28,-20,-9,10,19,29):
            x=side*river_x(z)+side*1.87
            # Jagged dark cliff ledges beyond the river, laid in clusters, never entered by players.
            m.profile(x,z,[(1.55,-.10),(1.50,.38),(1.10,1.05),(.71,1.53),(.47,1.58)],["shadow","slate","697d7d","8b9b8c"],6,z*.29,rough=.27)
            for i in range(4):
                xx=x+side*rng.uniform(.35,2.1);zz=z+rng.uniform(-1.6,1.6)
                boulder(m,xx,-.10,zz,rng.uniform(.32,.89),rng.uniform(.28,1.02),"667e79",6)
            # Pale curled stream around cliff heads.
            for j in range(4):
                q=z+(j-1.5)*.23;k=side*river_x(q)
                m.strip([(k-.61,-.027,q-.26),(k,-.027,q),(k+.47,-.027,q+.03)],.04,"82beb2")
    # Three surfaces have distinct functions and palettes.
    disk(m,0,.002,0,6.52,"414f56")
    paving(m,0,0,6.37,["607171","72847e","7c8b87","87938b","75837d"])
    for r,w in [(6.33,.16),(5.74,.07),(4.46,.11),(2.93,.10)]:
        m.band(0,.044,0,r,w,"c3a77a")
    for i in range(12):
        a=i*TAU/12
        x,_,z=polar(0,0,0,5.15,a)
        m.rune(x,.048,z,.69,"abe7d9",a)
    # Staggered split basalt fissure filled with red heat, readable around the guardian.
    m.strip([(-4.4,.046,-1.7),(-1.5,.047,-.8),(.2,.046,.2),(1.6,.046,.43),(4.55,.046,1.75)],.32,"343740")
    m.strip([(-4.35,.055,-1.69),(-1.48,.055,-.79),(.2,.055,.2),(1.6,.055,.43),(4.51,.055,1.73)],.085,"e88462")
    for x,col,tiles in [(-13,"jade",["5b7653","778c62","81966b","506c51"]),(13,"cyan",["5c7c78","78908a","8da39a","627977"])]:
        disk(m,x,-.018,0,3.54,"465648");paving(m,x,0,2.52,tiles)
        for r,w in [(2.48,.105),(1.95,.055)]:
            m.band(x,.042,0,r,w,col,32)
        # Camp landmarks: half rings of carved standing stones and low fungi around clearings.
        for i in range(7):
            a=(-1.5+i*.48) if x>0 else (1.64+i*.48)
            q,_,zz=polar(x,0,0,3.47,a)
            h=rng.uniform(.16,.71)
            boulder(m,q,-.085,zz,rng.uniform(.23,.43),h,"687e68" if x<0 else "6b8a89",6)
            m.rune(q,.02,zz+.31,.28,col)
        for i in range(12):
            a=rng.uniform(0,TAU);r=rng.uniform(2.57,3.25)
            q,_,zz=polar(x,0,0,r,a)
            if abs(q)>16.75: continue
            m.profile(q,zz,[(.065,-.07),(.07,.08),(.20,.10),(.10,.18)],["shadow",col,col],6)
        # Quiet branch routes from the lane.
        for j in range(6):
            q=x/13*(5.8+j*.92)
            m.block(q,-.058,math.sin(j*.6)*.52,.68,.038,rng.uniform(.5,.9),"8c8a6e",rng.uniform(-.3,.3))
    for z,side,trim in [(27,1,"sky"),(-27,-1,"red")]:
        disk(m,0,.005,z,4.96,"454c56")
        paving(m,0,z,4.78,["71818a","95a5a6","73868b","84939b"] if side>0 else ["6e6068","998382","927477","b09288"])
        for rad,w in [(4.54,.12),(3.42,.09),(2.15,.12)]:
            m.band(0,.042,z,rad,w,trim,40)
        # Open gate toward the lane. Raised-looking walls are inside decorative base perimeter.
        for i in range(31):
            a=i*TAU/31
            if math.sin(a)*side < -.84: continue
            x,_,q=polar(0,0,z,4.65,a)
            if side>0:
                m.profile(x,q,[(.22,.04),(.22,.82),(.16,1.21),(.015,1.39)],["darkoak","oak","gold"],5,a,rough=.12)
            else:
                m.block(x,.04,q,.49,.95 if i%3 else 1.31,.43,"slate",a)
                m.block(x,.83 if i%3 else 1.22,q,.57,.17,.55,"silver",a)
        for x in (-2.25,2.25):
            for dz in (-2.2,2.2):
                m.rune(x,.052,z+dz,1.15,trim)
        for x in (-2.45,2.45):
            zz=z-side*4.11
            m.profile(x,zz,[(.47,.05),(.39,.21),(.33,1.15),(.47,1.37),(.29,1.59)],["shadow","slate","silver","gold"],6)
            m.gem(x,1.6,zz,.21,.53,[trim,"gold","silver"],5)
    # Split faction architecture without crossing the paths from spawn to the lane.
    for s in (-1,1):
        m.block(s*3.79,.04,28.1,1.24,.81,2.05,"darkoak",s*.17)
        m.block(s*3.79,.84,28.08,1.52,.25,2.13,"blue",s*.17)
        m.profile(s*3.79,28.09,[(1.10,1.02),(.70,1.37),(.06,1.91)],["blue","slate"],4,.78,rough=.035)
        m.block(s*3.56,.04,-28.08,1.36,1.21,1.57,"slate",s*.22)
        m.block(s*3.56,1.17,-28.08,1.45,.18,1.66,"silver",s*.22)
        for i in range(3):
            m.block(s*(3.25+.29*i),1.31,-28.64,.21,.23,.26,"wine")
        # Broken votive pillars at both approaches to the circle, outside the center lane.
        for zz in (-6.77,6.77):
            xx=s*(4.55+(.12 if zz<0 else 0))
            m.profile(xx,zz,[(.48,-.04),(.46,.13),(.31,.43),(.28,.99 if s>0 else .65)],["shadow","slate","silver"],6,zz*.31,rough=.16)
            m.rune(xx,.037,zz+(.40 if zz>0 else -.40),.44,"gold")
    # Low ground cover outside paths: color accents and broken flagstones, not hidden blockers.
    for i in range(910):
        x=rng.uniform(-16.9,16.9);z=rng.uniform(-32,32)
        if abs(x)<4.2 or math.hypot(x,z)<6.65 or min(math.hypot(x+13,z),math.hypot(x-13,z))<3.65 or min(math.hypot(x,z+27),math.hypot(x,z-27))<5.15:
            continue
        r=rng.uniform(.08,.50); y=-.063
        for j in range(3):
            a=rng.uniform(0,TAU)
            p=polar(x,y,z,r,a)
            m.tri((x-.06,y,z),p,(x+.08,y+rng.uniform(.035,.18),z+.04),rng.choice(["717a4e","839058","516a56","9c915e","657356"]))
    return m

def crystal_build(kind,side):
    m=Mesh(); blue=side=="blue"
    tint,pale,top=("blue","sky","ice") if blue else ("wine","red","ember")
    if kind=="tower":
        m.profile(0,0,[(1.56,0),(1.62,.11),(1.42,.33),(1.14,.40),(1.07,.72),(.89,.82),(.72,2.13),(.97,2.29),(1.06,2.55),(.8,2.66)],["shadow","slate","silver","shadow","gold","slate","silver","shadow","gold"],8)
        m.gem(0,2.57,0,.51,1.08,[tint,pale,top],6)
        for i in range(4):
            a=i*TAU/4+math.pi/4
            x,_,z=polar(0,0,0,.76,a)
            if blue:
                m.block(x,2.35,z,.29,.53,.42,"slate",a)
                m.block(x,2.83,z,.39,.18,.46,pale,a)
            else:
                m.gem(x,2.39,z,.24,.89,[tint,pale,top],5,(x*.25,z*.25))
            m.profile(x,z,[(.29,.43),(.24,.62),(.16,1.42)],["gold",tint],4,a)
            m.block(x,1.13,z,.12,.49,.28,tint,a)
        m.band(0,2.668,0,.77,.088,pale,16)
        m.band(0,.409,0,1.26,.085,pale,16)
    else:
        m.profile(0,0,[(1.92,0),(2,.13),(1.57,.35),(1.36,.41),(1.32,.66),(1.02,.74),(.94,1.06),(.76,1.21)],["shadow","slate","silver","gold","slate","shadow","gold"],10)
        m.gem(0,1.2,0,.77,2.5,[tint,pale,top],7)
        for i in range(5):
            a=i*TAU/5+.1
            x,_,z=polar(0,0,0,1.11,a)
            m.gem(x,.74,z,.24,.92 if i%2 else 1.17,[pale,tint,top],5,(x*.23,z*.23))
            x,_,z=polar(0,0,0,1.69,a+.15)
            m.rune(x,.37,z,.45,pale,a)
        m.band(0,.76,0,1.03,.095,pale,20)
    return m

def boulder(m,x,y,z,r,h,c,n=7):
    m.profile(x,z,[(r*.93,y),(r,y+h*.32),(r*.69,y+h*.78),(r*.24,y+h)],["shadow",c,shade(c,1.12)],n,rng.uniform(0,TAU),rough=.22)

def guardian():
    m=Mesh()
    # A crouching sentinel, rendered as sculpted vertebrae, fists, a mask and a glowing chest seal.
    boulder(m,.08,.08,-.25,1.40,1.95,"657670",8)
    boulder(m,-1.21,.13,-.30,.83,1.29,"7d8979")
    boulder(m,1.31,.13,-.32,.79,1.32,"748278")
    for s in (-1,1):
        m.block(s*1.13,.53,.43,.69,.76,.93,"778576",s*.43)
        boulder(m,s*1.74,.02,.78,.62,.62,"899080")
        for i in range(3):
            m.block(s*1.77+(i-1)*.21,.13,1.14,.19,.28,.46,"788478",s*.10)
        m.block(s*.65,.015,1.18,.74,.34,1.18,"63756a",s*.45)
        for a in range(3):
            m.block(s*(.55+.16*a),.26,1.57,.15,.13,.36,"cyan",s*.48)
    boulder(m,.02,1.41,.09,.63,.94,"94a090",8)
    m.block(.03,1.58,.65,.79,.42,.18,"546961",.03)
    for s in (-1,1):
        m.block(s*.21,1.85,.746,.25,.069,.056,"cyan",s*.12)
        m.block(s*.30,1.94,.61,.27,.11,.21,"silver",s*.16)
    m.gem(.045,.47,1.11,.26,.56,["tide","cyan","pearl"],5)
    for i in range(5):
        m.block(-.49+i*.25,1.99-abs(i-2)*.10,-.44,.15,.115,.39,["tide","cyan","pearl"][i%3],.24)
    return m

def stone(speed):
    m=Mesh(); cols=["tide","cyan","pearl"] if speed else ["moss","jade","mint"]
    m.profile(0,0,[(1.07,0),(1.12,.12),(.92,.26),(.64,.36),(.58,.47)],["shadow","slate","silver",cols[0]],7)
    m.gem(0,.42,0,.50,1.47,cols,6,(-.29,.19) if speed else (.07,-.12))
    for i in range(4):
        a=i*TAU/4+.21
        x,_,z=polar(0,0,0,.62,a)
        m.gem(x,.26,z,.18,.55+(.25 if i==2 else 0),cols,5,(.16*math.cos(a),.16*math.sin(a)))
    m.band(0,.29,0,.91,.08,cols[1],22)
    return m

def tree(gold=False):
    m=Mesh()
    m.profile(0,0,[(.36,-.09),(.22,.24),(.15,1.66),(.07,2.67)],["darkoak","oak","gold"],6)
    cols=["786636","9d8245","ad9751","c2a15b"] if gold else ["344d40","48664b","5d7b50","7f8e55"]
    for i in range(4):
        y=.71+i*.48;r=.97-i*.155
        m.profile(rng.uniform(-.10,.10),rng.uniform(-.10,.10),[(r*.50,y),(r,y+.12),(r*.6,y+.50),(.035,y+1.13)],cols,7,i*.78,rough=.17)
    return m

def rock():
    m=Mesh()
    boulder(m,0,-.08,0,.74,.73,"65767a")
    boulder(m,.53,-.075,.2,.29,.33,"84928d",5)
    boulder(m,-.34,-.085,-.31,.30,.40,"778573",6)
    return m

def neutral(river):
    m=Mesh()
    color="5d8b83" if river else "726753"
    bright="cyan" if river else "jade"
    # Quadruped silhouette: articulated haunches, four feet, snout and ears or fins.
    m.block(0,.31,0,.57,.43,1.04,color,.09)
    m.block(0,.40,-.48,.43,.33,.41,color,.05)
    m.block(0,.41,-.75,.28,.20,.27,"shadow",.04)
    for s in (-1,1):
        for z in (-.33,.35):
            m.block(s*.224,0,z,.14,.38,.27,color)
        if river:
            m.gem(s*.31,.53,-.21,.125,.36,["tide","cyan","pearl"],4,(s*.10,-.12))
        else:
            m.gem(s*.145,.66,-.48,.11,.27,[color,"shadow","gold"],4,(s*.045,.04))
        m.block(s*.137,.57,-.715,.045,.045,.045,bright)
    m.block(0,.33,.58,.17,.17,.55,color,-.4)
    if river:
        m.gem(0,.37,.84,.19,.26,["tide","cyan","pearl"],4,(.08,.14))
    return m

def creep(side):
    m=Mesh(); col,trim=("blue","sky") if side=="blue" else ("wine","red")
    for x in (-.14,.14):
        m.block(x,0,0,.15,.36,.23,"shadow")
    m.block(0,.29,0,.46,.39,.33,col)
    m.profile(0,0,[(.18,.64),(.21,.72),(.18,.86),(.08,.94)],["darkoak","slate","silver"],8)
    m.block(-.29,.34,-.07,.13,.32,.23,"oak")
    m.block(.29,.34,-.09,.20,.36,.29,trim)
    return m

def assets():
    pal=Mesh()
    pal.profile(0,0,[(.23,0),(.21,.8),(.06,1.2),(.01,1.32)],["darkoak","oak","gold"],6)
    return {"terrain": terrain(), "tower_blue": crystal_build("tower","blue"),
            "tower_red": crystal_build("tower","red"),"core_blue":crystal_build("core","blue"),
            "core_red":crystal_build("core","red"),"guardian":guardian(),
            "healing_stone":stone(False),"speed_stone":stone(True),"pine":tree(),"pine_gold":tree(True),
            "rock":rock(),"palisade":pal,"neutral_green":neutral(False),"neutral_cyan":neutral(True),
            "creep_blue":creep("blue"),"creep_red":creep("red")}

def main():
    OUT.mkdir(parents=True,exist_ok=True)
    stats={name:mesh.export(name) for name,mesh in assets().items()}
    print("Rubezh V2 meshes (triangles):",stats)

if __name__=="__main__":
    main()
