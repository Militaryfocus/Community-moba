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

    def flagstone(self,x,y,z,w,d,c,yaw):
        # Split/chipped corners on the main lane, same perimeter and walking plane.
        co,si=math.cos(yaw),math.sin(yaw)
        shape=[(-.47,-.40),(-.32,-.50),(.37,-.50),(.50,-.29),(.47,.35),(.29,.50),(-.40,.48),(-.50,.24)]
        shape=[(a*rng.uniform(.85,1.04),b*rng.uniform(.82,1.02)) for a,b in shape]
        def layer(yy,k):
            return [(x+k*(a*w*co-b*d*si),yy,z+k*(a*w*si+b*d*co)) for a,b in shape]
        lo,hi=layer(y,1),layer(y+.043,.90)
        for i in range(len(shape)):
            j=(i+1)%len(shape)
            self.quad(lo[i],hi[i],hi[j],lo[j],shade(c,.72+i*.021))
            self.tri((x,y+.043,z),hi[i],hi[j],shade(c,rng.uniform(.91,1.045)),True)

    def beam(self, points, radii, colors, n=5):
        """Tapered, asymmetric tube for living wood, metal scrolls, and horns."""
        rings = []
        for i,p in enumerate(points):
            axis=unit(sub(points[min(i+1,len(points)-1)],points[max(i-1,0)]))
            a=unit(cross((0,0,1) if abs(axis[2])<.95 else (1,0,0),axis))
            b=cross(axis,a)
            r=radii[i]
            rings.append([tuple(p[k]+r*(a[k]*math.cos(j*TAU/n)+b[k]*math.sin(j*TAU/n)) for k in range(3)) for j in range(n)])
        for k in range(len(rings)-1):
            lo,hi=rings[k],rings[k+1]
            for j in range(n):
                q=(j+1)%n
                self.quad(lo[j],lo[q],hi[q],hi[j],shade(colors[k % len(colors)],.76+.33*j/(n-1)))
        for j in range(n):
            self.tri(points[-1],rings[-1][j],rings[-1][(j+1)%n],colors[-1])

    def crown(self,x,y,z,rx,ry,rz,colors,seed):
        # Three staggered rings: broad light-facing crowns, faceted lower boughs.
        r=random.Random(seed)
        rings=[]
        n=6
        for k,(h,radius) in enumerate([(-.48,.67),(.02,1.0),(.57,.74)]):
            ring=[]
            for j in range(n):
                angle=(j+k*.18)*TAU/n
                f=radius*r.uniform(.76,1.21)
                ring.append((x+rx*f*math.cos(angle),y+ry*(h+r.uniform(-.14,.14)),z+rz*f*math.sin(angle)))
            rings.append(ring)
        lo=(x-.08*rx,y-ry*.68,z+.17*rz)
        hi=(x+.09*rx,y+ry*.95,z-.19*rz)
        for j in range(n):
            k=(j+1)%n
            self.tri(lo,rings[0][j],rings[0][k],shade(colors[0],r.uniform(.82,1.01)))
            for q in range(2):
                self.quad(rings[q][j],rings[q+1][j],rings[q+1][k],rings[q][k],
                          shade(colors[q+1],r.uniform(.85,1.06)))
            self.tri(hi,rings[2][k],rings[2][j],shade(colors[-1],r.uniform(.86,1.08)),True)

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
        gltf={"asset":{"version":"2.0","generator":"Community-moba / Rubezh V4 original art"},"scene":0,"scenes":[{"nodes":[0],"name":name}],"nodes":[{"mesh":0,"name":name}],"meshes":[{"name":name,"primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"COLOR_0":2},"material":0}]}],"materials":[{"name":"Painted surfaces","pbrMetallicRoughness":{"metallicFactor":0,"roughnessFactor":.91}}],"buffers":[{"byteLength":len(data)}],"bufferViews":buffer_views,"accessors":access}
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
        garden=lerp("426340","94a867",n)
        slate=lerp("3d6050","779267",n)
        color=lerp(garden,slate,max(0.,min(1.,.51+x*.028)))
        banks=max(0.,min(1.,(abs(x)-14.)/9.))
        return lerp(color,lerp("314947","5a7657",n),banks*.72)
    for ix in range(47):
        for iz in range(54):
            x=-52+ix*2.24;z=-60+iz*2.24
            pts=[(x,-.12,z),(x+2.24,-.12,z),(x+2.24,-.12,z+2.24),(x,-.12,z+2.24)]
            m.gradient(pts,[grass(p[0],p[2]) for p in pts])
    # River beds and shallow streaks: decor lies outside x=17 and blocks nothing.
    for side in (-1,1):
        for zi in range(-60,60):
            a=side*river_x(zi); b=side*river_x(zi+1)
            for radius,yy,col in [(1.74,-.092,"404e46"),(1.48,-.069,"779f8e"),(1.19,-.053,"468a85"),(.81,-.042,"347981")]:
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
        m.quad((-4.12-t,-.077,z),(4.12+t,-.077,z),(4.13+t,-.077,z+1),(-4.13-t,-.077,z+1),rng.choice(["6c694c","777552","777257"]),True)
        m.quad((-3.25,-.052,z),(3.25,-.052,z),(3.25,-.052,z+1),(-3.25,-.052,z+1),rng.choice(["83795f","8b8165","91866c"]),True)
        # Weathered paving only where it reads well; central dais is laid over the road.
        if abs(z+.5)>6:
            for k in range(4):
                x=-2.77+k*1.41+(.22 if z%2 else 0)+rng.uniform(-.06,.06)
                w=rng.uniform(1.12,1.34)
                m.flagstone(x,-.029,z+.47,w,rng.uniform(.76,.97),rng.choice(["b6a486","b3a78a","a09a80","c0ab87","a09377"]),rng.uniform(-.08,.08))
            for s in (-1,1):
                m.block(3.27*s,-.035,z+.35,.31,.043,.76,rng.choice(["b4a281","747b6c","938c74"]),rng.uniform(-.14,.14))
                if (z+2)%7 == 0:
                    m.rune(2.94*s,.023,z+.86,.57,"d0b38c",s*.51)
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
    # Cliff cascades are outside the playable boundary and seen from the overhead camera.
    for side in (-1,1):
        for z in (-19.7, 9.65, 27.1):
            x=side*river_x(z)
            for i in range(5):
                dz=(i-2)*.11
                m.quad((x+side*.91,-.028,z+dz),(x+side*1.04,.16,z+dz+.023),
                       (x+side*1.04,.16,z+dz+.126),(x+side*.91,-.028,z+dz+.113),"83b9aa",True)
                m.quad((x+side*1.04,.16,z+dz+.023),(x+side*1.88,1.12,z+dz-.04),
                       (x+side*1.88,1.12,z+dz+.070),(x+side*1.04,.16,z+dz+.126),
                       ["86bfc1","589c9d","9ecdc6","81b8ba","73a9ae"][i],True)
            for i in range(4):
                zz=z-.26+i*.17
                m.strip([(x+side*.94,-.022,zz),(x+side*.43,-.022,zz+.16),
                         (x+side*.14,-.022,zz+.14),(x-side*.29,-.022,zz+.41)],
                        .042,"9ed7c7")
    # Layered river rock supports the cascades instead of leaving free-standing water ribbons.
    for side in (-1,1):
        for z in (-19.7,9.65,27.1):
            x=side*river_x(z)
            for i in range(5):
                xx=x+side*(2.03+i*.38);zz=z+(i-2)*.74
                lift=1.30 + (.26 if i%2 else -.11)
                m.profile(xx,zz,[(.97,-.11),(1.05,.17),(.84,lift*.57),(.51,lift)],
                          ["415556","587271","7a8a78"],7,side*(i*.82),rough=.23)
                if i%2==0:
                    m.band(xx,lift+.009,zz,.44,.13,"657c52",9)
    # Rocks and low brush blend the sharp meadow border with the bridge approaches.
    for side in (-1,1):
        for i in range(17):
            z=-27+i*3.32+math.sin(i*2.7)*.64
            x=side*(8.9+1.23*math.sin(i*1.68))
            if abs(z)<5.9:
                continue
            r=random.Random(632+i*23+int(side)*2036)
            for j in range(3):
                px=x+r.uniform(-.72,.72);pz=z+r.uniform(-.68,.68)
                m.crown(px,.145+r.uniform(0,.15),pz,.37+r.uniform(.08,.24),.32,.37+r.uniform(.08,.20),
                        ["334b3d","506c49","6e8b52","94a867"],i*71+j*5+int(side)*102)
                tuft(m,px+.39,-.08,pz+.32,.37,.31,j==0)
            if i%3==0:
                boulder(m,x+side*.79,-.08,z-.6,.54,.52,"697d70",6)
    # Three surfaces have distinct functions and palettes.
    disk(m,0,.002,0,6.52,"414f56")
    paving(m,0,0,6.37,["607171","72847e","7c8b87","87938b","75837d"])
    for r,w in [(6.33,.112),(5.74,.041),(4.46,.058),(2.93,.077)]:
        m.band(0,.044,0,r,w,"a78e69")
    for i in range(12):
        a=i*TAU/12
        x,_,z=polar(0,0,0,5.15,a)
        m.rune(x,.048,z,.60,"92c9b9",a)
    # Staggered split basalt fissure filled with red heat, readable around the guardian.
    crack=[(-5.37,.047,-2.14),(-4.41,.048,-1.67),(-3.64,.047,-1.59),(-2.87,.048,-1.14),
           (-2.02,.047,-1.23),(-1.47,.048,-.78),(.18,.047,.18),(1.42,.048,.55),(2.32,.047,.35),
           (3.08,.048,1.17),(3.75,.047,1.06),(4.59,.048,1.86),(5.09,.047,1.96)]
    for i,(a,b) in enumerate(zip(crack,crack[1:])):
        m.strip([a,b],.16+.19*math.sin((i+1)*1.47)**2,"303639")
        m.strip([(a[0],.052,a[2]),(b[0],.052,b[2])],.025+.075*math.sin(i*1.61)**2,"f39f68")
    for x,z,d in [(-4.42,-1.68,-1),(-2.86,-1.14,1),(3.05,1.17,1),(4.59,1.86,-1)]:
        m.strip([(x,.050,z),(x+d*.37,.050,z-.52*d),(x+d*.29,.050,z-.83*d)],.074,"444344")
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
    # Lush edges frame the lane; low plants never change collision or conceal gameplay.
    for i in range(830):
        x=rng.uniform(-16.9,16.9);z=rng.uniform(-32,32)
        if abs(x)<4.35 or math.hypot(x,z)<6.65 or min(math.hypot(x+13,z),math.hypot(x-13,z))<3.86 or min(math.hypot(x,z+27),math.hypot(x,z-27))<5.24:
            continue
        if math.sin(x*1.52+z*.55)+math.sin(z*1.06-x*.39)<-1.10:
            continue
        tuft(m,x,-.093,z,rng.uniform(.15,.43),rng.uniform(.13,.41),i%9==0)
    for side in (-1,1):
        for i in range(101):
            z=rng.uniform(-35,35)
            x=side*(river_x(z)+rng.choice((-1,1))*rng.uniform(1.43,2.38))
            tuft(m,x,-.082,z,rng.uniform(.24,.57),rng.uniform(.30,.73),i%5==0)
        for i in range(11):
            z=-30+i*5.81+side*.74
            x=side*(river_x(z)-1.4)
            m.strip([(x,.004,z-.60),(x-.12*side,.004,z-.17),(x+.21*side,.004,z+.29),(x+.42*side,.004,z+.37)],.036,"91ddc5")
    for team in (-1,1):
        for side in (-1,1):
            # Two-sided painted pennants frame the exits from each fortified base.
            x=side*3.86
            z=team*24.81
            m.profile(x,z,[(.10,.04),(.09,1.93),(.075,2.44),(.028,2.62)],["darkoak","oak","gold"],6)
            m.block(x-.28,2.18,z,.73,.11,.08,"gold")
            col="4677ac" if team>0 else "ae454a"
            light="75b2e0" if team>0 else "d76f58"
            p0,p1,p2,p3,p4=(x-.61,2.16,z),(x-.04,2.16,z),(x-.06,1.20,z+.08),(x-.37,1.05,z+.12),(x-.60,1.30,z+.08)
            for aa,bb,cc,co in [(p0,p1,p4,col),(p1,p3,p4,light),(p1,p2,p3,col)]:
                m.tri(aa,bb,cc,co);m.tri(cc,bb,aa,co)
            for n in (-1,1):
                y=1.76
                zz=z+n*.049
                aa,bb,cc,dd=(x-.33,y+.14,zz),(x-.19,y,zz),(x-.33,y-.15,zz),(x-.46,y,zz)
                m.quad(aa,bb,cc,dd,"gold");m.quad(dd,cc,bb,aa,"gold")
    return m

def tuft(m,x,y,z,r,h,flower):
    a=rng.uniform(0,TAU)
    leafs=["36543a","4b7041","6a8b4b","819e55","aac269"]
    # Brighter and darker halves give fine folded leaves readable game-camera silhouettes.
    for j in range(5):
        d=a+j*TAU/5+rng.uniform(-.23,.23)
        tip=polar(x,y+h*rng.uniform(.56,1.09),z,r*rng.uniform(.54,1.16),d)
        a0=polar(x,y,z,.09*r,d+math.pi)
        a1=polar(x,y+h*.17,z,r*.32,d-.66)
        a2=polar(x,y+h*.28,z,r*.43,d+.42)
        m.tri(a0,a1,tip,leafs[j],True)
        m.tri(a0,tip,a2,leafs[(j+1)%5],True)
    if flower:
        for i in range(2):
            x1,y1,z1=polar(x,y+h*(.68+i*.40),z,r*.41,a+2.42*i)
            rr=r*(.18+i*.06)
            m.tri((x,y,z),(x1-.025,y1,z1),(x1+.025,y1,z1+.02),"75934f",True)
            for j in range(4):
                d=j*TAU/4
                m.tri((x1,y1+.009,z1),polar(x1,y1,z1,rr,d),polar(x1,y1-.024,z1,rr,d+.88),"dfc980" if j%2 else "eee8b3",True)


def crystal_build(kind,side):
    m=Mesh(); blue=side=="blue"
    tint,pale,top=("blue","sky","ice") if blue else ("wine","red","ember")
    if kind=="tower":
        casing=["313c4b","5d7080","a5b4b1","526473"] if blue else ["392e36","66575d","a08678","57484c"]
        # Stepped plinth and tiered shaft with four reinforced structural ribs.
        m.profile(0,0,[(1.56,0),(1.60,.12),(1.39,.31),(1.19,.38),(1.10,.60),(.97,.72),
                       (.78,1.08),(.67,1.91),(.86,2.14),(.99,2.32),(.73,2.53)],
                  [casing[0],casing[1],casing[2],casing[0],casing[2],casing[1],casing[3],
                   casing[1],casing[0],"gold"],8)
        m.band(0,.387,0,1.196,.085,pale,24)
        m.band(0,2.541,0,.735,.078,"gold",24)
        m.gem(0,2.43,0,.486,1.14,[tint,pale,top],6)
        for i in range(4):
            a=math.pi/4+i*TAU/4
            def arm(r,y): return polar(0,y,0,r,a)
            x,_,z=arm(.99,.52)
            m.block(x,.49,z,.31,.22,.46,casing[1],-a)
            if blue:
                # Azure towers have arched copper fins bridging a stone base and the crystal.
                m.beam([arm(1.0,.62),arm(.84,1.11),arm(.71,1.62),arm(.78,2.10)],
                       [.165,.136,.096,.056],["735e4d","aa8961","d1b783"],5)
                m.beam([arm(.67,2.26),arm(.91,2.55),arm(.96,2.88),arm(.72,3.18),arm(.54,3.27)],
                       [.166,.145,.111,.075,.023],["674b39","b48b60","e3bf81","e8d099"],5)
                x,_,z=arm(.86,2.69)
                m.gem(x,2.66,z,.105,.27,[tint,pale,top],5,(-x*.12,-z*.12))
            else:
                # Crimson towers are dark basalt with angular outward blades.
                m.beam([arm(1.10,.56),arm(.95,1.05),arm(.74,1.64),arm(.79,2.02)],
                       [.175,.190,.104,.052],["623d41","955956","bf795f"],4)
                x,_,z=arm(.74,2.19)
                m.gem(x,2.16,z,.29,1.05,[casing[3],"b65f53","e1a17f"],4,(x*.45,z*.45))
                m.gem(x*.71,2.45,z*.71,.121,.62,[tint,pale,top],4,(-x*.24,-z*.24))
            x,_,z=arm(.707,1.29)
            m.gem(x,1.23,z,.156,.35,[tint,pale,casing[1]],4,(x*.09,z*.09))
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
    stone0=["303b3c","4b5c56","667769","829382"]
    stone1=["43574d","627860","879179","9fa88a"]
    bronze=["684c38","a27b4f","d4b377"]
    jade=["315b52","519077","9ccd9f"]
    m.profile(0,-.47,[(1.18,.15),(1.54,.48),(1.45,1.29),(1.12,2.0),(.72,2.28)],stone0,8,.18,rough=.14)
    # Individual chest plates cradle the light at the heart.
    m.block(0,.52,.62,1.18,.76,.62,"4c665c")
    m.gem(0,.55,1.03,.22,.52,["326270","70dcda","e0fff3"],6,(.01,.17))
    for side in (-1,1):
        m.beam([(side*.29,.49,1.03),(side*.56,.73,1.02),(side*.46,1.06,1.10),(side*.28,1.25,1.03)],
               [.064,.077,.068,.025],bronze,4)
        # Crouched shoulders and forearms, with segmented fingers on the slab.
        m.profile(side*1.22,-.31,[(.62,.29),(.85,.76),(.91,1.37),(.66,1.85),(.45,2.02)],stone1,7,.60*side,rough=.14)
        m.beam([(side*1.49,1.19,.05),(side*1.68,.74,.50),(side*1.74,.33,1.29)],
               [.45,.50,.40],stone0,7)
        m.block(side*1.75,.074,1.25,.84,.42,.71,"668171",-.16*side)
        for j in range(4):
            x=side*1.75+(j-1.5)*.177;z=1.48-.044*abs(j-1.5)
            m.beam([(x,.35,z-.13),(x+.045*side,.22,z+.18),(x+.032*side,.129,z+.28)],
                   [.089,.086,.061],stone1,4)
        m.block(side*.85,.056,1.15,.85,.39,.91,"526657",-.29*side)
        # Overlapping jade plates, with a warm filigree seam on each shoulder.
        for j in range(3):
            x=side*(.91+j*.29)
            m.gem(x,1.62-j*.12,-.16+j*.07,.27,.54,jade,5,(side*.20,-.16))
            m.block(x,1.52-j*.12,.10+j*.042,.18,.097,.25,"c0a76d",side*.41)
        m.gem(side*1.21,1.17,.423,.127,.35,["386e66","76d9cb","b7ede2"],5,(side*.09,.03))
    # A recessed dark mask under the brow, two slit eyes and a pointed carved beard.
    m.profile(0,.21,[(.23,1.11),(.35,1.35),(.55,1.58),(.58,2.02),(.45,2.34),(.24,2.47)],
              ["364b46","5e756e","869385","97a28c","697c77"],8,math.pi/8,.045)
    m.block(0,1.69,.693,.73,.27,.12,"344e4d")
    m.gem(0,1.55,.769,.109,.42,["6b8c81","adbaa3","749582"],6,(.0,.04))
    for side in (-1,1):
        m.block(side*.229,1.808,.79,.235,.061,.056,"76ebdf",side*.06)
        m.beam([(side*.48,1.90,.73),(side*.28,1.97,.821),(side*.084,1.94,.827)],
               [.085,.081,.063],["87978b","b3bfa5"],5)
        m.beam([(side*.27,1.68,.70),(side*.215,1.33,.75),(side*.083,1.15,.69)],
               [.13,.098,.039],stone1,5)
        # Split antlers work even at the overhead scale; all geometry stays inside the clearing.
        m.beam([(side*.37,2.20,.17),(side*.59,2.42,.09),(side*.78,2.58,-.06),
                (side*.88,2.86,-.18),(side*.83,3.05,-.27)],
               [.13,.115,.09,.062,.015],bronze,5)
        m.beam([(side*.62,2.49,.08),(side*.61,2.72,.05),(side*.48,2.85,.01)],
               [.089,.052,.013],bronze,5)
        m.beam([(side*.75,2.57,-.031),(side*1.02,2.64,-.10),(side*1.13,2.83,-.18)],
               [.070,.048,.013],bronze,5)
    m.gem(0,2.02,.756,.105,.36,["519282","98d4ae","cae8ba"],5,(0,-.11))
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
    base=["352b25","574033","7b573b","906647"]
    # A wind-bent trunk with exposed outer roots and individually placed crown masses.
    bend=.28 if gold else -.17
    m.beam([(0,-.13,0),(.06,.50,-.05),(bend*.68,1.44,.05),(bend,2.26,.11)],
           [.29,.20,.14,.065],base,6)
    for i in range(3):
        a=.37+i*TAU/3
        x,_,z=polar(0,0,0,.51,a)
        m.beam([(0,.36,0),(x*.59,.10,z*.64),(x,-.035,z)], [.13,.09,.025],base,4)
    if gold:
        palette=["535337","777344","9d934c","c2ae66"]
        lobes=[(-.57,1.55,.32, .67,.48,.59),(.58,1.86,.13,.75,.66,.68),(.18,1.90,-.46,.75,.63,.64),
               (-.40,2.20,-.22,.66,.59,.63),(.13,2.61,.12,.65,.59,.69)]
    else:
        palette=["2d483b","4c6950","648253","8b9b61"]
        lobes=[(-.47,1.35,.27,.63,.49,.59),(.51,1.56,.12,.59,.54,.56),(.11,1.88,-.43,.67,.67,.67),
               (-.28,2.27,.20,.65,.66,.63),(-.03,2.81,.06,.47,.68,.48)]
    for i,(x,y,z,rx,ry,rz) in enumerate(lobes):
        if i<2:
            m.beam([(bend*.20,y*.56,0),(x*.55,y*.75,z*.53),(x,y,z)], [.108,.076,.026],base,4)
        m.crown(x,y,z,rx,ry,rz,palette,6311+i*39+int(gold)*730)
    return m


def treeline(gold=False):
    m=Mesh()
    colors=["615b39","90874e","b6a75e","cab46a"] if gold else ["31493c","4b654a","637c50","7f945e"]
    m.beam([(0,-.08,0),(.07,1.34,.04),(.24,2.50,-.05)],[.21,.13,.025],["604136","73503e"],5)
    for i,(x,y,z,rx,ry,rz) in enumerate([(-.35,1.41,.03,.69,.56,.63),(.36,1.82,-.26,.69,.65,.60),
                                        (.08,2.38,.13,.59,.79,.63)]):
        m.crown(x,y,z,rx,ry,rz,colors,888+i*223)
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
            "pine_edge":treeline(),"pine_gold_edge":treeline(True),
            "rock":rock(),"palisade":pal,"neutral_green":neutral(False),"neutral_cyan":neutral(True),
            "creep_blue":creep("blue"),"creep_red":creep("red")}

def main():
    OUT.mkdir(parents=True,exist_ok=True)
    stats={name:mesh.export(name) for name,mesh in assets().items()}
    print("Rubezh V4 meshes (triangles):",stats)

if __name__=="__main__":
    main()
