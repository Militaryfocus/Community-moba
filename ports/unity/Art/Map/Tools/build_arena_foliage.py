"""Original 3D woodland geometry: actual folded leaves, branching wood and bark.
Blender 4.3.2, one painted material per mesh, no alpha cards or images.
"""
import bpy, math, random, json, pathlib, sys
from mathutils import Vector

OUT=pathlib.Path(sys.argv[sys.argv.index("--")+1])
OUT.mkdir(parents=True,exist_ok=True)
TAU=math.tau

def rgb_mix(a,b,t):return tuple(x+(y-x)*t for x,y in zip(a,b))

class Mesh:
    def __init__(self):self.verts=[];self.faces=[];self.colors=[]
    def polygon(self,pts,col):
        i=len(self.verts);self.verts.extend(tuple(v) for v in pts)
        self.faces.append(tuple(range(i,i+len(pts))));self.colors.append(col)
    def tube(self,a,b,r0,r1,color,sides=7):
        a,b=Vector(a),Vector(b);d=(b-a).normalized()
        u=d.cross(Vector((0,0,1)))
        if u.length<.05:u=d.cross(Vector((1,0,0)))
        u.normalize();v=d.cross(u)
        ring=lambda p,r:[p+(u*math.cos(TAU*i/sides)+v*math.sin(TAU*i/sides))*r for i in range(sides)]
        aa,bb=ring(a,r0),ring(b,r1)
        self.polygon(list(reversed(aa)),color)
        for i in range(sides):
            k=(i+1)%sides
            c=tuple(x*(.92+.10*(i%3)/2) for x in color)
            self.polygon([aa[i],aa[k],bb[k],bb[i]],c)
        self.polygon(bb,color)
    def leaf(self,root,direction,length,width,bend,color,limit=None):
        root=Vector(root);d=Vector(direction).normalized()
        side=d.cross(Vector((0,0,1)))
        if side.length<.05:side=d.cross(Vector((1,0,0)))
        side.normalize();normal=side.cross(d).normalized()
        tip=root+d*length+Vector((0,0,bend))
        mid=root+d*(length*.43)+Vector((0,0,bend*.24))
        ridge=mid+normal*(width*.20)
        l=mid-side*width;r=mid+side*width
        far=root+d*(length*.72)+Vector((0,0,bend*.64))
        far_l=far-side*width*.58;far_r=far+side*width*.58
        # Clip *all* vertices to authored normalized bush envelope; never
        # place a hidden solid visual outside the gameplay cover volume.
        def fit(p):
            if limit:
                radial=math.hypot(p.x,p.y)
                if radial>limit:p=Vector((p.x*limit/radial,p.y*limit/radial,p.z))
            return p
        root,ridge,l,r,tip,far_l,far_r=map(fit,(root,ridge,l,r,tip,far_l,far_r))
        dark=tuple(c*.82 for c in color);light=tuple(min(1,c*1.14) for c in color)
        self.polygon([root,l,ridge],dark);self.polygon([root,ridge,r],color)
        self.polygon([ridge,l,far_l],color);self.polygon([ridge,far_l,tip],color)
        self.polygon([ridge,tip,far_r],light);self.polygon([ridge,far_r,r],color)
        # narrow ridge highlights at gameplay zoom, actual folded leaf surface
    def export(self,name):
        bpy.ops.object.select_all(action="SELECT");bpy.ops.object.delete(use_global=False)
        data=bpy.data.meshes.new(name);data.from_pydata(self.verts,[],self.faces);data.update()
        obj=bpy.data.objects.new(name,data);bpy.context.collection.objects.link(obj)
        attr=data.color_attributes.new(name="Tint",type="FLOAT_COLOR",domain="CORNER");data.color_attributes.active_color=attr
        for p,c in zip(data.polygons,self.colors):
            for i in p.loop_indices:attr.data[i].color=(*c,1)
        m=bpy.data.materials.new(name+" | original painted facets");m.use_nodes=True;m.diffuse_color=(.25,.4,.18,1)
        m.use_backface_culling=False
        n=m.node_tree.nodes.new("ShaderNodeVertexColor");n.layer_name="Tint"
        bs=m.node_tree.nodes.get("Principled BSDF");m.node_tree.links.new(n.outputs["Color"],bs.inputs["Base Color"]);bs.inputs["Roughness"].default_value=.84
        data.materials.append(m);obj.select_set(True);bpy.context.view_layer.objects.active=obj
        tris=sum(len(p)-2 for p in self.faces);radius=max(math.hypot(v[0],v[1]) for v in self.verts)
        h=max(v[2] for v in self.verts)
        assert tris<=3500 and len(self.verts)<=18000
        bpy.ops.export_scene.gltf(filepath=str(OUT/(name+".glb")),export_format="GLB",use_selection=True,export_yup=True,export_animations=False)
        return {"file":name+".glb","triangles":tris,"radial_extent":round(radius,5),"height":round(h,5)}

def bush():
    rng=random.Random(30131);wood=Mesh();leaves=Mesh()
    dark=(.075,.20,.10);light=(.29,.49,.19);bark=(.20,.16,.093)
    # Dense layered broadleaf clump, staggered stems of varied heights.
    for i in range(13):
        a=i*TAU/13+rng.uniform(-.24,.24);r=.07+.39*rng.random()
        ground=Vector((r*math.cos(a),r*math.sin(a),.025))
        h=.72+.35*rng.random();tip=Vector((ground.x+.23*math.cos(a),ground.y+.23*math.sin(a),h))
        mid=ground.lerp(tip,.5);wood.tube(ground,mid,.022,.017,bark,5);wood.tube(mid,tip,.017,.007,bark,5)
        for j in range(5):
            p=ground.lerp(tip,.29+j*.142)
            for k in (-1,1):
                t=a+k*(.74+.11*j)+rng.uniform(-.16,.16)
                d=(math.cos(t),math.sin(t),.11+.30*rng.random())
                leaves.leaf(p,d,.25+.13*rng.random(),.085+.045*rng.random(),.04,
                            rgb_mix(dark,light,.21+.70*rng.random()),.88)
    # Crossed interior shoots fill the centre so the brush is a natural
    # cover mass, not a hollow geometric wreath.
    for i in range(7):
        a=rng.uniform(0,TAU);r=rng.uniform(.02,.23)
        ground=Vector((r*math.cos(a),r*math.sin(a),.02))
        tip=Vector((ground.x+.12*math.cos(a),ground.y+.12*math.sin(a),rng.uniform(.83,1.10)))
        wood.tube(ground,tip,.019,.006,bark,5)
        for j in range(4):
            p=ground.lerp(tip,.42+j*.16)
            for k in (-1,1):
                t=a+k*.92+j*.62+rng.uniform(-.3,.3)
                leaves.leaf(p,(math.cos(t),math.sin(t),rng.uniform(.05,.38)),rng.uniform(.24,.35),rng.uniform(.085,.12),.045,
                            rgb_mix(dark,light,rng.uniform(.27,.83)),.88)
    # Distinct bottom leaves without a flat alpha card.
    for i in range(18):
        a=rng.uniform(0,TAU);r=rng.uniform(.25,.62)
        p=(r*math.cos(a),r*math.sin(a),.04)
        leaves.leaf(p,(math.cos(a),math.sin(a),.40),rng.uniform(.22,.38),.055,.25,
                    rgb_mix(dark,light,rng.random()),.88)
    rows=[wood.export("arena_brush_wood"),leaves.export("arena_brush_leaf")]
    assert all(r["radial_extent"]<.90 for r in rows)
    return rows

def tree(species):
    rng=random.Random(8711 if species=="oak" else 8712)
    bark=(.18,.12,.074);light=(.31,.24,.14)
    base=(.095,.27,.11) if species=="oak" else (.17,.23,.095)
    tip=(.33,.55,.18) if species=="oak" else (.57,.51,.19)
    wood=Mesh();leaves=Mesh()
    # Tapered central bole with real root flares and irregular forked limbs.
    wood.tube((0,0,.02),(.018,-.015,.82),.19,.13,bark,9)
    wood.tube((.018,-.015,.82),(-.035,.018,1.63),.13,.085,light,8)
    wood.tube((-.035,.018,1.63),(.025,.025,2.4),.085,.024,bark,7)
    for i in range(6):
        a=i*TAU/6
        wood.tube((.04*math.cos(a),.04*math.sin(a),.19),(.40*math.cos(a),.40*math.sin(a),.035),.083,.022,bark,6)
    anchors=[]
    for i in range(7):
        a=i*TAU/7+.22;h=1.02+.11*i
        endpoint=Vector((.65*math.cos(a),.65*math.sin(a),h+.53))
        mid=Vector((.33*math.cos(a),.33*math.sin(a),h+.23))
        wood.tube((0,0,h),mid,.074,.046,bark,6);wood.tube(mid,endpoint,.046,.017,light,5)
        anchors.append(endpoint)
        b=a+.55
        outer=endpoint+Vector((.31*math.cos(b),.31*math.sin(b),.19))
        wood.tube(endpoint,outer,.024,.009,bark,5);anchors.append(outer)
    anchors.extend([Vector((0,0,2.39)),Vector((.35,.20,2.43)),Vector((-.38,-.16,2.35))])
    for j,c in enumerate(anchors):
        # Individually modeled many overlapping foliage surfaces in 3D,
        # not planes with billboard textures. Canopy overhang is decorative.
        for i in range(19):
            a=rng.random()*TAU;r=rng.uniform(.03,.31)
            p=c+Vector((r*math.cos(a),r*math.sin(a),rng.uniform(-.10,.19)))
            d=(math.cos(a+rng.uniform(-.6,.6)),math.sin(a+rng.uniform(-.6,.6)),rng.uniform(-.15,.42))
            leaves.leaf(p,d,rng.uniform(.21,.36),rng.uniform(.07,.12),rng.uniform(.015,.09),
                        rgb_mix(base,tip,rng.uniform(.18,.84)),1.28)
    rows=[wood.export("arena_"+species+"_wood"),leaves.export("arena_"+species+"_leaf")]
    assert rows[0]["radial_extent"]<=1.05 and rows[1]["radial_extent"]<=1.29
    return rows

rows=bush()+tree("oak")+tree("amber")
(OUT/"foliage.json").write_text(json.dumps(rows,indent=2)+"\n")
print("ARENA_FOLIAGE_OK",json.dumps(rows))
