#!/usr/bin/env python3
"""Original Rubezh woodland. Geometry-only leaves, independent of Blender/Pillow.

python3 tools/make_forest.py
Near models: wood and branching bent leaves; far models retain 3D geometry with a lower count.
Brush radius is normalized to 1 in X/Z. Draw it with the same ellipse that determines concealment.
"""
import json
import math
import random
import struct
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "assets" / "rubezh_forest"
TAU = math.tau
WOOD = ("45342a", "61503b", "7c654a", "93815d")
GREEN = ("2c4b35", "436c41", "64874a", "80a559", "a6ba70")
GOLD = ("5d582d", "867338", "ab8b43", "d3a753", "e4bd70")
PINE = ("274731", "3e633f", "557c49", "769456", "9bab65")
BRUSH = ("24453a", "436b4b", "639358", "8ca969", "b6c980")


def add(a,b):
    return tuple(x+y for x,y in zip(a,b))


def sub(a,b):
    return tuple(x-y for x,y in zip(a,b))


def mul(a,s):
    return tuple(x*s for x in a)


def cross(a,b):
    return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])


def unit(a):
    s=math.sqrt(sum(v*v for v in a))
    return mul(a,1/s) if s>1e-10 else (0,1,0)


def rgb(c, shade=1.0):
    def linear(x):
        return x/12.92 if x <= .04045 else ((x+.055)/1.055)**2.4
    return tuple(linear(min(1.,int(c[k:k+2],16)/255*shade)) for k in (0,2,4))+(1.,)


class Geometry:
    def __init__(self):
        self.p=[]; self.n=[]; self.c=[]

    def tri(self,a,b,c,color,normal=None):
        n=unit(cross(sub(b,a),sub(c,a)))
        self.p.extend((a,b,c)); self.n.extend(normal if normal is not None else (n,n,n))
        self.c.extend((color,color,color))

    def branch(self, points, radii, seed, n=8):
        """Continuous rounded tissue: normals radial, silhouette tapered and asynchronously twisted."""
        r=random.Random(seed)
        rings=[]; normals=[]
        ref=(0,0,1) if abs(unit(sub(points[-1],points[0]))[2])<.87 else (0,1,0)
        noise=[r.uniform(.84,1.15) for _ in range(n)]
        for i,p in enumerate(points):
            axis=unit(sub(points[min(i+1,len(points)-1)],points[max(i-1,0)]))
            a=unit(cross(axis,ref))
            b=unit(cross(axis,a))
            radial=[add(mul(a,math.cos(k*TAU/n+.09*i)),mul(b,math.sin(k*TAU/n+.09*i))) for k in range(n)]
            normals.append(radial)
            rings.append([add(p,mul(d,radii[i]*noise[k])) for k,d in enumerate(radial)])
        for i in range(len(rings)-1):
            lo,hi=rings[i:i+2]; nl,nh=normals[i:i+2]
            for j in range(n):
                k=(j+1)%n
                c=rgb(WOOD[(j+seed)%len(WOOD)],r.uniform(.91,1.07))
                self.tri(lo[j],lo[k],hi[k],c,(nl[j],nl[k],nh[k]))
                self.tri(lo[j],hi[k],hi[j],c,(nl[j],nh[k],nh[j]))
        for j in range(n):
            self.tri(points[-1],rings[-1][j],rings[-1][(j+1)%n],rgb(WOOD[-1],.9))

    def leaf(self, root, to, length, half_width, color, bright, bend, detailed):
        """A twisted, non-billboard leaf with a raised midrib and folded surfaces."""
        d=unit(to)
        lateral=unit(cross(d,(0,1,0))) if abs(d[1])<.93 else unit(cross(d,(1,0,0)))
        normal=unit(cross(lateral,d))
        if normal[1]<0:
            lateral=mul(lateral,-1); normal=mul(normal,-1)
        tip=add(add(root,mul(d,length)),mul(normal,length*bend))
        middle=add(add(root,mul(d,length*.49)),mul(normal,length*.12))
        left=add(add(root,mul(d,length*.44)),mul(lateral,half_width))
        right=sub(add(root,mul(d,length*.53)),mul(lateral,half_width*.93))
        self.tri(root,middle,left,bright)
        self.tri(root,right,middle,color)
        if detailed:
            a=add(add(root,mul(d,length*.75)),mul(lateral,half_width*.66))
            b=sub(add(root,mul(d,length*.78)),mul(lateral,half_width*.60))
            self.tri(left,middle,a,bright); self.tri(a,middle,tip,bright)
            self.tri(middle,right,b,color); self.tri(middle,b,tip,color)
        else:
            self.tri(middle,tip,left,bright); self.tri(middle,right,tip,color)


def canopy(g, center, axes, amount, colors, rng, detail, leaf_length, angle_bias=0.0, squash=.9):
    for j in range(amount):
        # Skirt below the top, then full 3D layered canopy. Offsets aren't screen-aligned.
        angle=TAU*(j*.61803398875+rng.uniform(-.035,.035))+angle_bias
        h=rng.uniform(-.80,.97)
        r=math.sqrt(max(0.,1.0-h*h))*rng.uniform(.49,.98)
        root=add(center,(math.cos(angle)*axes[0]*r,axes[1]*h,math.sin(angle)*axes[2]*r))
        direction=(math.cos(angle+rng.uniform(-.68,.68)),
                   rng.uniform(-.55,.68)*squash,
                   math.sin(angle+rng.uniform(-.66,.66)))
        l=leaf_length*rng.uniform(.65,1.30)
        tone=min(3,max(0,int(h*1.03+2.10)+rng.choice((-1,0,0,1))))
        g.leaf(root,direction,l,l*rng.uniform(.23,.36),rgb(colors[tone],rng.uniform(.88,1.06)),
               rgb(colors[tone+1],rng.uniform(.91,1.07)),rng.uniform(-.17,.23),detail)


def tree(species, near):
    wood=Geometry(); leaf=Geometry()
    amber=species=="amber"; pine=species=="pine"
    rng=random.Random({"oak":34013,"amber":23645,"pine":40475}[species]+int(near)*1217)
    h=3.10 if amber else 3.65 if pine else 3.30
    bend=.46 if amber else -.34 if pine else .27
    trunk=[(0,-.055,0),(.04,.40,-.05),(bend*.32,h*.39,-.06),
           (bend*.71,h*.68,.03),(bend,h*.88,.12),(bend*.98,h*1.01,.10)]
    if not near:
        trunk=trunk[::2]+[trunk[-1]]
    thick=.224 if pine else .294
    radii=[thick*(1-i/(len(trunk)-.7))**1.18 for i in range(len(trunk))]
    wood.branch(trunk,radii,rng.randrange(2000),10 if near else 6)
    if near:
        for i in range(5):
            a=i*TAU/5+rng.uniform(-.21,.21)
            x,z=.67*math.cos(a),.67*math.sin(a)
            wood.branch([(0,.23,0),(x*.50,.074,z*.46),(x*.84,.007,z*.82),
                         (x,-.045,z)],[.108,.097,.063,.008],211+i,6)
    arms=7 if near else 4
    palette=GOLD if amber else PINE if pine else GREEN
    for i in range(arms):
        a=(i*.61803398875+.19)*TAU
        upper=(i/(arms-1))
        root=(bend*(.2+.65*upper),h*(.34+upper*.48),.01)
        dx,dz=math.cos(a),math.sin(a)
        span=((.75 if pine else 1.03)+rng.uniform(-.14,.28))*((1.-upper*.54) if pine else (1.-upper*.26))
        reach=add(root,(dx*span,h*(.12+rng.uniform(.037,.135)),dz*span))
        elbow=(root[0]+dx*span*.51,root[1]+h*.095,root[2]+dz*span*.43)
        points=[root,elbow,reach] if not near else [root,add(root,(dx*.21,.19,dz*.18)),elbow,reach]
        wood.branch(points,[.10,.052,.009] if not near else [.113,.092,.057,.006],rng.randrange(5000),5 if near else 4)
        width=(.42 if pine else .62)*(1.-upper*.17)
        if near:
            twig=add(reach,(dz*.28,.14,-dx*.28))
            wood.branch([elbow,add(reach,(dz*.18,-.015,-dx*.16)),twig],[.035,.025,.004],rng.randrange(5000),4)
            canopy(leaf,twig,(width*.83,.28,width*.80),16,palette,rng,True,.30 if pine else .36,a)
        canopy(leaf,reach,(width,.32 if pine else .43,width),22 if near else 6,palette,rng,near,.31 if pine else .39,a)
    canopy(leaf,(bend,h*.93,.12),(.39,.45,.43),24 if near else 8,palette,rng,near,.31)
    return wood,leaf


def shrubs():
    rng=random.Random(82671)
    wood=Geometry(); leaf=Geometry()
    for i in range(24):
        a=i*TAU*.61803398875
        rad=(i/24.)**.57*.75
        x,z=math.cos(a)*rad,math.sin(a)*rad
        h=rng.uniform(.42,.85)*(1.26-.53*rad)
        d=unit((x+rng.uniform(-.2,.2),0,z+rng.uniform(-.28,.2)))
        root=(x,-.022,z)
        top=(x+d[0]*.11,h,z+d[2]*.11)
        wood.branch([root,((x+top[0])*.5,h*.51,(z+top[2])*.5),top],[.026,.018,.004],62+i,4)
        for k in range(8):
            f=.26+k*.099
            root_b=add(root,mul(sub(top,root),f))
            q=a+(-1 if k%2 else 1)*1.21
            direction=(math.cos(q),rng.uniform(-.20,.41),math.sin(q))
            length=rng.uniform(.20,.32)*(1-.24*f)
            tone=rng.randrange(1,4) if k>2 else rng.randrange(0,3)
            leaf.leaf(root_b,direction,length,length*.31,rgb(BRUSH[tone]),rgb(BRUSH[tone+1]),.18,True)
    # A visual bush ellipse must not promise a hiding pixel outside its canonical extent.
    for model in (wood,leaf):
        model.p=[(x*min(1.0,.995/max(1e-8,math.hypot(x,z))),y,
                  z*min(1.0,.995/max(1e-8,math.hypot(x,z)))) for x,y,z in model.p]
    return wood,leaf


def export(name,g,double_sided):
    n=len(g.p)
    assert n>0 and n%3==0
    data=b"".join(struct.pack("<"+"f"*len(v),*v) for group in (g.p,g.n,g.c) for v in group)
    slices=[(0,n*12),(n*12,n*12),(n*24,n*16)]
    views=[{"buffer":0,"byteOffset":off,"byteLength":size,"target":34962} for off,size in slices]
    access=[{"bufferView":i,"componentType":5126,"count":n,"type":"VEC4" if i==2 else "VEC3"} for i in range(3)]
    access[0]["min"]=[min(v[i] for v in g.p) for i in range(3)]
    access[0]["max"]=[max(v[i] for v in g.p) for i in range(3)]
    atlas={"asset":{"version":"2.0","generator":"Arena Rubezha artist woodland"},"scene":0,"scenes":[{"nodes":[0]}],
           "nodes":[{"mesh":0,"name":name}],"meshes":[{"name":name,"primitives":[{
               "attributes":{"POSITION":0,"NORMAL":1,"COLOR_0":2},"material":0}]}],
           "materials":[{"name":"Hand-painted leaves" if double_sided else "Bark","doubleSided":double_sided,
                         "pbrMetallicRoughness":{"metallicFactor":0,"roughnessFactor":.91}}],
           "buffers":[{"byteLength":len(data)}],"bufferViews":views,"accessors":access}
    js=json.dumps(atlas,separators=(",",":")).encode()
    js+=b" "*((-len(js))%4)
    content=struct.pack("<4sII",b"glTF",2,28+len(js)+len(data))+struct.pack("<I4s",len(js),b"JSON")+js
    content+=struct.pack("<I4s",len(data),b"BIN\0")+data
    (OUT/f"{name}.glb").write_bytes(content)
    return n//3


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    stats={}
    for species in ("oak","amber","pine"):
        for near in (True,False):
            tag=species+("_near" if near else "_far")
            wood,leaf=tree(species,near)
            for name,g,ds in ((tag+"_wood",wood,False),(tag+"_leaf",leaf,True)):
                stats[name]=export(name,g,ds)
    wood,leaf=shrubs()
    stats["brush_wood"]=export("brush_wood",wood,False)
    stats["brush_leaf"]=export("brush_leaf",leaf,True)
    print("Rubezh foliage triangle counts:",stats)


if __name__=="__main__":
    main()
