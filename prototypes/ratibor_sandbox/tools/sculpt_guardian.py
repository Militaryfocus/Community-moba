#!/usr/bin/env python3
"""Build original carved-stone 3D assets with Blender, from authored profiles and a voxel sculpt.

blender --background --factory-startup --python tools/sculpt_guardian.py
Optional: append -- --blend /absolute/path/Guardian.blend to retain an editable model.
Blender axes: Z up, face towards -Y (Godot +Z after glTF conversion).
"""
import argparse
import math
import random
import sys
from pathlib import Path

import bpy
import bmesh
from mathutils import Quaternion, Vector
from mathutils.noise import noise

TAU = math.tau
rng = random.Random(967312)
OUT = Path(__file__).resolve().parents[1] / "assets" / "rubezh_v2" / "guardian_sculpt.glb"
GROUPS = {}
PALETTE = {
    # Low, mid, light in sRGB; vertex colours are written as linear values.
    "stone": ("40504c", "879185", "c0c2a8"),
    "face": ("5f6355", "aea58a", "e0d1a5"),
    "jade": ("275349", "528777", "94bd94"),
    "copper": ("694935", "aa7849", "dabb78"),
    "leaf": ("3c5a36", "758943", "adc373"),
    "deep": ("202d2b", "38433a", "786957"),
    "rune": ("b8652b", "eeab51", "ffe3a2"),
}
ROUGHNESS = {"stone": .91, "face": .88, "jade": .72, "copper": .69, "leaf": .87, "deep": .94, "rune": .67}


def rgb(h):
    return tuple(int(h[i:i+2],16)/255 for i in (0,2,4))


def linear(v):
    return v/12.92 if v <= .04045 else ((v+.055)/1.055)**2.4


def mix(a, b, t):
    return tuple(u+(v-u)*t for u,v in zip(a,b))


def clamp(v):
    return min(1.,max(0.,v))


def dis(p, seed):
    o=Vector((seed*1.17,seed*.67,seed*-.36))
    return (.53*noise(p*2.9+o)+.27*noise(p*7.9+o)+.14*noise(p*18.7+o)+.06*noise(p*38.0+o))


def mesh(name, vs, fs, group=None, smooth=True):
    data=bpy.data.meshes.new(name)
    data.from_pydata(vs,[],fs)
    data.update()
    obj=bpy.data.objects.new(name,data)
    bpy.context.collection.objects.link(obj)
    for face in data.polygons:
        face.use_smooth=smooth
    if group:
        GROUPS.setdefault(group,[]).append(obj)
    return obj


def select(objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active=objects[0]


def rock(name, center, radii, group=None, turn=0., lean=0., seed=1., n=34, rings=20, chips=.059):
    """Asymmetric closed subdivision surface with carved ridge noise (not a hard-shaded sphere)."""
    center=Vector(center)
    yaw=Quaternion((0,0,1),turn)
    tilt=Quaternion((1,0,0),lean)
    vs=[]; fs=[]
    def point(dx,dy,dz):
        q=Vector((dx*radii[0],dy*radii[1],dz*radii[2]))
        amplitude=dis(q,seed)*chips+math.sin(5.1*dx+5.9*dy+dz*.4)*chips*.16
        q=q*(1+amplitude)
        return center+yaw @ (tilt @ q)
    vs.append(point(0,0,1))
    for j in range(1,rings):
        th=math.pi*j/rings
        for i in range(n):
            phi=TAU*i/n
            vs.append(point(math.sin(th)*math.cos(phi),math.sin(th)*math.sin(phi),math.cos(th)))
    vs.append(point(0,0,-1))
    for i in range(n):
        k=(i+1)%n
        fs.append((0,1+i,1+k))
        for j in range(rings-2):
            u,v=1+j*n,1+(j+1)*n
            fs.append((u+i,v+i,v+k,u+k))
        u=1+(rings-2)*n
        fs.append((u+k,u+i,len(vs)-1))
    return mesh(name,vs,fs,group)


def line(name, pts, radii, group, n=8):
    """Tapered swept curves used for antlers, seams, brows, inlay and plant stems."""
    ps=[Vector(p) for p in pts]
    vs=[]; fs=[]
    for i,(p,r) in enumerate(zip(ps,radii)):
        axis=(ps[min(i+1,len(ps)-1)]-ps[max(0,i-1)]).normalized()
        a=axis.cross(Vector((0,1,0) if abs(axis.y)<.93 else (1,0,0))).normalized()
        b=axis.cross(a).normalized()
        for j in range(n):
            f=TAU*j/n
            vs.append(p+r*(math.cos(f)*a+math.sin(f)*b))
    for i in range(len(ps)-1):
        for j in range(n):
            k=(j+1)%n
            fs.append((i*n+j,i*n+k,(i+1)*n+k,(i+1)*n+j))
    fs.append(tuple(reversed(range(n))))
    fs.append(tuple((len(ps)-1)*n+i for i in range(n)))
    return mesh(name,vs,fs,group)


def leaf(base, angle, scale, rise=.08):
    p=Vector(base)
    a=Vector((math.cos(angle),math.sin(angle),0))
    b=Vector((-a.y,a.x,0))
    q=p+a*scale*.41+Vector((0,0,rise*.52))
    tip=p+a*scale+Vector((0,0,rise))
    vs=[p,q+b*scale*.275,q+Vector((0,0,scale*.074)),q-b*scale*.23,tip]
    fs=[(0,1,2),(0,2,3),(1,4,2),(2,4,3)]
    mesh("Lierre",vs,fs,"leaf")


def vine(path, density=3, scale=.17):
    line("Tige de lierre",path,[.014]*(len(path)-1)+[.005],"leaf",5)
    for a,b in zip(path,path[1:]):
        for j in range(density):
            at=Vector(a).lerp(Vector(b),(j+.45)/density)
            leaf(at,rng.uniform(0,TAU),scale*rng.uniform(.65,1.35),rng.uniform(.02,.09))


def voxel_form(objects):
    select(objects)
    bpy.ops.object.join()
    core=bpy.context.object
    core.name="Sculpt stone volumes"
    core.data.remesh_voxel_size=.047
    bpy.ops.object.voxel_remesh()
    smooth=core.modifiers.new("Eroded shoulders","SMOOTH")
    smooth.factor=.85
    smooth.iterations=4
    bpy.ops.object.modifier_apply(modifier=smooth.name)
    reduce=core.modifiers.new("Real-time sculpt surface","DECIMATE")
    reduce.ratio=.52
    bpy.ops.object.modifier_apply(modifier=reduce.name)
    for poly in core.data.polygons:
        poly.use_smooth=True
    GROUPS.setdefault("stone",[]).append(core)
    return core


def visible_seams(sculpt):
    # Project chips onto the actual voxel surface so cracks bend across the 3D arms.
    inv=sculpt.matrix_world.inverted()
    for s in (-1,1):
        for j,curve in enumerate([
          [(s*1.35,1.08),(s*1.24,.98),(s*1.30,.85),(s*1.20,.77),(s*1.19,.67)],
          [(s*.83,.93),(s*.90,.78),(s*.79,.69),(s*.83,.59)],
          [(s*1.46,.53),(s*1.38,.46),(s*1.31,.45),(s*1.24,.33)],
        ]):
            points=[]
            for a,b in zip(curve,curve[1:]):
                for i in range(5):
                    t=i/5
                    x=a[0]+(b[0]-a[0])*t
                    z=a[1]+(b[1]-a[1])*t
                    found,at,norm,_=sculpt.ray_cast(inv @ Vector((x,-3,z)),Vector((0,1,0)))
                    if found:
                        points.append(sculpt.matrix_world @ (at+norm*.006))
            if len(points)>4:
                line("Natural chisel fracture",points,[.005]+[.010-j*.001]*(len(points)-2)+[.004],"deep",5)


def body():
    pieces=[
      rock("Hunched spine",(0,.44,1.08),(1.01,1.03,1.04),turn=.12,lean=-.18,seed=12,chips=.14),
      rock("Chest",(0,-.17,.92),(.96,.61,.80),turn=-.08,lean=-.14,seed=8,chips=.15),
      rock("Seat",(.02,.45,.36),(1.10,.87,.40),turn=.17,seed=30,chips=.17),
    ]
    for s in (-1,1):
        pieces += [
          rock("Shoulder",(s*1.01,.07,1.14),(.65,.67,.64),turn=s*.23,seed=98+s,chips=.16),
          rock("Upper arm",(s*1.22,-.13,.77),(.46,.51,.63),turn=s*.38,lean=.71,seed=20+s,chips=.14),
          rock("Arm at rest",(s*1.03,-.66,.47),(.39,.66,.35),turn=s*-.39,lean=.18,seed=27+s,chips=.12),
          rock("Folded knee",(s*.83,.14,.53),(.47,.52,.65),turn=s*.28,lean=-.45,seed=51+s,chips=.13),
          rock("Foot behind",(s*.92,.66,.22),(.47,.63,.24),turn=s*.18,seed=59+s,chips=.15),
        ]
    stone=voxel_form(pieces)
    visible_seams(stone)
    for s in (-1,1):
        rock("Palm",(s*.97,-1.06,.39),(.35,.29,.19),"stone",s*.30,seed=80+s,chips=.115,n=23,rings=13)
        for i in range(4):
            x=s*(.76+i*.127)
            length=(.20+.037*i)*(1-.095*abs(i-1))
            rock("Weight-bearing finger",(x,-1.28+.045*i,.26),( .084,length,.108),"face",
                 s*.37,lean=.16,seed=83+i,n=15,rings=10,chips=.08)
            line("Knuckle carving",[(x-.029,-1.26+.04*i,.350),(x,-1.29+.04*i,.368),
                 (x+.034,-1.27+.04*i,.352)],[.005,.014,.006],"deep",5)
        rock("Thumb",(s*.64,-1.16,.45),(.129,.22,.11),"face",s*-.64,seed=94+s,n=17,rings=10,chips=.09)


def mask():
    # Hand-shaped cross sections. Top and lower edges taper rather than forming a box.
    levels=[
      (1.10,.062,-.54,.103),(1.17,.135,-.58,.22),(1.28,.222,-.61,.286),
      (1.42,.277,-.60,.32),(1.57,.319,-.57,.345),(1.73,.353,-.55,.355),
      (1.89,.329,-.50,.325),(2.00,.258,-.46,.267),(2.08,.145,-.43,.169),
      (2.12,.025,-.43,.07),
    ]
    n=48; vs=[]; fs=[]
    for z,rx,cy,dep in levels:
        for i in range(n):
            a=TAU*i/n
            f=max(0.,math.sin(a))
            x=rx*math.cos(a)
            y=cy-dep*math.sin(a)
            zv=z+math.sin(a*3+z*2)*.012+dis(Vector((x,y,z)),27)*.017
            # A broad flat plane along the cheeks with a narrow center ridge.
            y-=max(0.,1.0-abs(x)/.138)*f*.014
            vs.append((x,y,zv))
    for j in range(len(levels)-1):
        for i in range(n):
            k=(i+1)%n
            fs.append((j*n+k,j*n+i,(j+1)*n+i,(j+1)*n+k))
    fs.extend([tuple(range(n)),tuple(reversed(range((len(levels)-1)*n,len(levels)*n)))])
    o=mesh("Carved sleeping mask",vs,fs,"face")
    select([o])
    mod=o.modifiers.new("Sanded contours","SUBSURF")
    mod.levels=1
    bpy.ops.object.modifier_apply(modifier=mod.name)
    rock("Bridge of nose",(0,-.927,1.535),(.075,.104,.162),"face",lean=.19,seed=102,n=24,rings=16,chips=.037)
    rock("Nose tip",(0,-.976,1.446),(.096,.081,.074),"face",seed=104,n=24,rings=14,chips=.045)
    for s in (-1,1):
        # Eyelids are closed, not luminous eye cubes.
        profile=[(.062,-.902,1.661),(.121,-.906,1.629),(.181,-.880,1.616),
                 (.239,-.843,1.628),(.287,-.777,1.667)]
        line("Closed eye",[(s*x,y,z) for x,y,z in profile],[.007,.014,.018,.018,.008],"deep")
        brow=[(.058,-.904,1.725),(.113,-.919,1.744),(.179,-.882,1.754),(.253,-.831,1.753),(.305,-.738,1.725)]
        line("Sculpt brow",[(s*x,y,z) for x,y,z in brow],[.019,.025,.031,.023,.011],"face")
        line("Cheek incision",[(s*.275,-.76,1.655),(s*.232,-.825,1.593),(s*.203,-.846,1.527),
                 (s*.223,-.791,1.467)],[.004,.012,.013,.004],"deep",6)
        line("Copper face frame",[(s*.071,-.699,2.025),(s*.215,-.678,1.987),(s*.287,-.671,1.891),
                 (s*.344,-.571,1.782)],[.014,.019,.023,.010],"copper",7)
        line("Ear scroll",[(s*.285,-.50,1.80),(s*.394,-.556,1.68),(s*.378,-.58,1.50),(s*.290,-.61,1.43)],
             [.069,.065,.037,.018],"face",10)
    line("Resting mouth",[(-.107,-.872,1.362),(-.052,-.903,1.353),(0,-.908,1.367),
         (.065,-.899,1.355),(.101,-.864,1.368)],[.006,.010,.011,.010,.004],"deep",7)
    line("Forehead inlay",[(0,-.831,1.974),(-.065,-.855,1.912),(0,-.877,1.859),(.065,-.855,1.913),(0,-.831,1.974)],
         [.012,.014,.015,.014,.012],"copper",7)


def antlers():
    for s in (-1,1):
        h=.055 if s==1 else 0
        def P(x,y,z):
            return (s*x,y,z+h)
        rock("Antler socket",P(.28,-.38,1.996),(.153,.160,.130),"jade",seed=70+s,n=20,rings=12)
        line("Bronze antler", [
            P(.27,-.37,2.017),P(.42,-.35,2.13),P(.61,-.32,2.20),P(.80,-.31,2.27),
            P(.96,-.30,2.39),P(1.02,-.26,2.54),P(.99,-.21,2.68),P(.91,-.165,2.78)
        ],[.120,.112,.105,.093,.076,.056,.038,.006],"copper",10)
        line("Inner antler fork",[P(.59,-.34,2.19),P(.64,-.33,2.29),P(.65,-.29,2.43),
              P(.61,-.23,2.52),P(.53,-.19,2.61)],[.080,.064,.046,.026,.008],"copper",9)
        line("Outer antler fork",[P(.86,-.30,2.31),P(1.01,-.25,2.33),P(1.12,-.20,2.43),
              P(1.18,-.15,2.53)],[.062,.051,.030,.006],"copper",8)


def pauldrons():
    n=32
    for s in (-1,1):
        def at(u,v,lift=0):
            return (s*(1.04+u*.58),.035+v*.63,
                    1.65 + .24*math.sqrt(max(0,1-u*u*.58-v*v*.60))-.24*u+.20*v+lift)
        vs=[at(0,0,.018)]
        for radius in (.37,.66,.84,1.0,1.012):
            for i in range(n):
                a=TAU*i/n
                k=1+.09*math.sin(3*a+.4)+.04*math.sin(5*a)
                vs.append(at(radius*math.cos(a)*k,radius*math.sin(a)*k,-.045 if radius>1 else .018))
        fs=[]
        fs.extend((0,1+i,1+(i+1)%n) for i in range(n))
        for j in range(4):
            for i in range(n):
                k=(i+1)%n; a=1+j*n; b=a+n
                fs.append((a+i,b+i,b+k,a+k))
        if s<0:
            fs=[tuple(reversed(f)) for f in fs]
        mesh("Jade enamel on shoulder",vs,fs,"jade")
        pts=[]
        for i in range(n+1):
            a=TAU*i/n; k=.915*(1+.09*math.sin(3*a+.4)+.04*math.sin(5*a))
            pts.append(at(k*math.cos(a),k*math.sin(a),.040))
        line("Forged raised edge",pts,[.026]*len(pts),"copper",7)
        line("Bronze tree inlay",[at(-.36,-.52,.045),at(-.11,-.20,.045),at(.02,.17,.047),at(.12,.54,.046)],
             [.017,.022,.023,.007],"copper",7)
        for j in range(3):
            v=-.28+j*.21
            u=-.13+j*.073
            for sign in (-1,1):
                line("Tree inlay branch",[at(u,v,.052),at(u+sign*.21,v+.038,.054),
                     at(u+sign*.34,v+.18,.048)],[.013,.018,.006],"copper",6)


def tablet():
    # The stone seal leans back against the body and is genuinely solid.
    n=28;r=.57
    def at(u,v,depth=0.):
        return (u*r,-1.14+v*r*.52+depth,.57+v*r*.85-depth*.35)
    vs=[at(0,0,-.058)]
    for rad,depth in [(.69,-.054),(.91,-.05),(1,-.005),(.99,.158)]:
        for i in range(n):
            a=i*TAU/n
            r0=rad*(1+.033*math.sin(a*7)+.023*math.sin(a*11))
            vs.append(at(math.cos(a)*r0,math.sin(a)*r0,depth))
    fs=[(0,(i+1)%n+1,i+1) for i in range(n)]
    for j in range(3):
        for i in range(n):
            k=(i+1)%n;a=1+j*n;b=a+n
            fs.append((a+i,a+k,b+k,b+i))
    fs=[tuple(reversed(f)) for f in fs]
    mesh("Weathered stone oath seal",vs,fs,"face")
    marks=[(-.11,-.99),(.05,-.56),(.01,-.28),(.13,-.03),(.08,.31),(.28,.65),(.25,.95)]
    line("Oath fracture",[at(x,y,-.089) for x,y in marks],[.022,.028,.023,.030,.023,.025,.010],"deep",7)
    line("Warm seam",[at(x,y,-.108) for x,y in marks],[.011,.016,.010,.016,.011,.013,.005],"rune",7)
    for i in range(12):
        a=i*TAU/12
        if i==3 or i==9:
            continue
        coords=[(.77,a-.073),(.89,a),(.77,a+.073)]
        line("Fine chisel mark",[at(r*math.cos(a),r*math.sin(a),-.068) for r,a in coords],
             [.008,.011,.008],"deep",5)


def plants():
    vine([(-.61,.32,1.94),(-.58,.10,1.89),(-.47,-.15,1.80),(-.31,-.34,1.74),
          (-.35,-.53,1.72),(-.32,-.69,1.56),(-.45,-.76,1.39)],3,.17)
    vine([(1.31,.45,1.69),(1.43,.27,1.65),(1.52,.04,1.53),
          (1.49,-.16,1.37),(1.40,-.36,1.15),(1.44,-.58,.91),(1.27,-.72,.69)],3,.185)
    vine([(-1.43,-.29,1.09),(-1.4,-.54,.80),(-1.20,-.77,.71),(-1.13,-1.00,.60),
          (-1.02,-1.15,.56),(-.86,-1.23,.49)],3,.147)
    vine([(.33,-1.07,.91),(.47,-1.16,.80),(.52,-1.25,.68),(.48,-1.38,.50),(.42,-1.43,.30)],3,.145)


def sanctuary():
    # Broken platform with an actual bevel and thickness; all pieces within r=2.45.
    # This layer sits only under the existing guardian collider.
    for i in range(13):
        if i in (0, 7):
            continue
        a=i*TAU/13 + .021
        b=(i+1)*TAU/13 - .018
        radius=2.28+rng.uniform(-.11,.12)
        top=rng.uniform(.093,.173)
        v=[]
        for yy,rim in [(0.024,radius), (top*.70,radius+.025), (top,radius-.07)]:
            v.extend([(r*math.cos(f),r*math.sin(f),yy)
                      for r,f in [(1.72,a+.011),(rim,a),(rim,(a+b)*.50),(rim,b),(1.72,b-.012)]])
        faces=[]
        for j in range(2):
            for k in range(5):
                kn=(k+1)%5; low=j*5; high=low+5
                faces.append((low+k,low+kn,high+kn,high+k))
        faces.append((10,11,12,13,14))
        faces.append((4,3,2,1,0))
        mesh("Fractured sanctuary segments",v,faces,"stone",False)
        if i%2==0:
            t=(a+b)*.5
            values=[(radius-.29,t-.09),(radius-.15,t),(radius-.27,t+.09)]
            path=[(r*math.cos(f),r*math.sin(f),top+.013) for r,f in values]
            line("Worn sanctuary inlay",path,[.009,.013,.008],"copper",6)
    for i in range(6):
        a=.31+i*.39
        p=(2.01*math.cos(a),2.01*math.sin(a),.16)
        rock("Fallen chisel fragment",p,(.20,.15,.13),"stone",a,seed=12+i,n=13,rings=8,chips=.16)
        if i%2==0:
            for j in range(4):
                leaf((p[0]-.10*j,p[1]+.077*j,p[2]+.025*j),a+j*.77,.16-j*.022,.069)


def add_weights():
    for label,objects in GROUPS.items():
        for obj in objects:
            n=obj.name.split(".")[0]
            groepen={key:obj.vertex_groups.new(name=key) for key in ("Foundation","Chest","Head","ArmL","ArmR")}
            for v in obj.data.vertices:
                x,y,z=obj.matrix_world @ v.co
                if n in ("Fractured sanctuary segments","Worn sanctuary inlay","Fallen chisel fragment") or z < .23 and y > -.90:
                    weights={"Foundation":1.}
                elif n in ("Carved sleeping mask","Bridge of nose","Nose tip","Closed eye","Sculpt brow","Cheek incision",
                            "Copper face frame","Ear scroll","Resting mouth","Forehead inlay","Antler socket",
                            "Bronze antler","Inner antler fork","Outer antler fork"):
                    weights={"Head":1.}
                else:
                    arm="ArmL" if x<0 else "ArmR"
                    if n in ("Palm","Weight-bearing finger","Knuckle carving","Thumb"):
                        weights={arm:1.}
                    elif n in ("Sculpt stone volumes","Natural chisel fracture","Lierre","Tige de lierre"):
                        fade=clamp((abs(x)-.53)/.48)*clamp((-y-.09)/.65)*clamp((1.37-z)/.64)
                        weights={arm:fade,"Chest":1.-fade}
                    else:
                        weights={"Chest":1.}
                for key,weight in weights.items():
                    if weight>.00001:
                        groepen[key].add([v.index],weight,"REPLACE")


def rig():
    data=bpy.data.armatures.new("Guardian armature")
    arm=bpy.data.objects.new("Guardian Rig",data)
    bpy.context.collection.objects.link(arm)
    select([arm])
    bpy.ops.object.mode_set(mode="EDIT")
    for name,p,parent in [
        ("Foundation",(0,0,0),None),
        ("Facing",(0,0,0),"Foundation"),
        ("Chest",(0,.10,.53),"Facing"),
        ("Head",(0,-.52,1.31),"Chest"),
        ("ArmL",(-1.07,-.12,1.10),"Chest"),
        ("ArmR",(1.07,-.12,1.10),"Chest"),
    ]:
        bone=data.edit_bones.new(name);bone.head=p;bone.tail=(p[0],p[1],p[2]+.32)
        if parent:
            bone.parent=data.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")
    for obj in [o for o in bpy.context.scene.objects if o.type=="MESH"]:
        obj.parent=arm
        arm_mod=obj.modifiers.new("Guardian rig","ARMATURE")
        arm_mod.object=arm


def colors_and_export():
    for label,objects in GROUPS.items():
        select(objects)
        if len(objects)>1:
            bpy.ops.object.join()
        obj=bpy.context.object
        # Set the realtime budget after triangulation; preserve planar carved features.
        bm=bmesh.new()
        bm.from_mesh(obj.data)
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
        bm.to_mesh(obj.data)
        bm.free()
        factor={"stone":.53,"face":.56,"jade":.81,"copper":.72,"leaf":1.0,"deep":.83,"rune":1.0}[label]
        if factor<1.0:
            limit=obj.modifiers.new("Realtime silhouette budget","DECIMATE")
            limit.ratio=factor
            bpy.ops.object.modifier_apply(modifier=limit.name)
        obj.name={"stone":"Sculpted body","face":"Carved limestone","jade":"Jade enamel","copper":"Bronze detail",
                  "leaf":"Ivy geometry","deep":"Deep incisions","rune":"Fracture ember"}[label]
        data=obj.data
        paint=data.color_attributes.new(name="StonePaint",type="FLOAT_COLOR",domain="POINT")
        color0,color1,color2=map(rgb,PALETTE[label])
        moss=rgb("6d8554")
        for i,v in enumerate(data.vertices):
            p=obj.matrix_world @ v.co; q=v.normal
            n=dis(p,59)
            variation=.39+n*.52+.20*clamp(q.z)+.065*math.sin(p.z*34.7+p.x*19+n*6)
            fade=.73+.27*clamp((p.z+.12)*1.12)
            c=mix(color0,color1,clamp(variation*1.58)) if variation<.61 else mix(color1,color2,clamp((variation-.61)*2.1))
            if label in ("stone","face"):
                growth=clamp((noise(p*5.7+Vector((9,13,16)))+.14+q.z*.22)*1.35)*(.61 if label=="stone" else .19)
                c=mix(c,moss,growth)
            c=tuple(linear(clamp(v*fade)) for v in c)
            paint.data[i].color=(*c,1.)
        mat=bpy.data.materials.new(obj.name)
        mat.use_nodes=True
        bs=mat.node_tree.nodes.get("Principled BSDF")
        bs.inputs["Roughness"].default_value=ROUGHNESS[label]
        bs.inputs["Metallic"].default_value=.28 if label=="copper" else .0
        bs.inputs["Specular IOR Level"].default_value=.30
        col=mat.node_tree.nodes.new("ShaderNodeVertexColor")
        col.layer_name=paint.name
        mat.node_tree.links.new(col.outputs["Color"],bs.inputs["Base Color"])
        if label=="rune":
            bs.inputs["Emission Color"].default_value=(.82,.38,.085,1)
            bs.inputs["Emission Strength"].default_value=.43
        data.materials.append(mat)
    rig()
    OUT.parent.mkdir(parents=True,exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(OUT),export_format="GLB",export_animations=False,
                             export_cameras=False,export_lights=False,export_draco_mesh_compression_enable=False)
    print("Sculpt triangles:",sum(len(o.data.polygons) for o in bpy.context.scene.objects if o.type=="MESH"))
    print("Original sculpt exported to",OUT)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--blend",type=Path)
    args=parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    body()
    mask()
    antlers()
    pauldrons()
    tablet()
    plants()
    sanctuary()
    add_weights()
    colors_and_export()
    if args.blend:
        bpy.ops.wm.save_as_mainfile(filepath=str(args.blend.resolve()))


if __name__=="__main__":
    main()
