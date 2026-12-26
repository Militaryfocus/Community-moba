"""Independent structural contract for the approved Gromhard mobile asset.

This does not prove animation quality; Unity import/playback and visual tests
remain mandatory. Do not use this to replace the legacy parity test for other heroes.
"""
import argparse
import json
import math
import re
import struct
from pathlib import Path

CLIPS = {"idle", "run", "attack", "hit", "death", "ram", "stone_skin", "quake"}
DURATIONS = {"idle": 2.433, "run": .833, "attack": 1.133, "ram": 1.067,
             "stone_skin": 1.8, "quake": 1.6, "hit": .567, "death": 1.567}
WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
FMT = {5120: "b", 5121: "B", 5122: "h", 5123: "H", 5125: "I", 5126: "f"}
BUDGETS = [(20000,35000), (10000,18000), (4000,8000), (1500,3000)]

def need(condition, why):
    if not condition:
        raise ValueError(why)

def read_glb(path):
    blob = path.read_bytes()
    need(len(blob) >= 28, "GLB too short")
    magic, version, size = struct.unpack_from("<4sII", blob)
    need((magic, version, size) == (b"glTF", 2, len(blob)), "GLB header")
    n, tag = struct.unpack_from("<I4s", blob, 12)
    need(tag == b"JSON", "missing JSON")
    data = json.loads(blob[20:20+n])
    m, tag = struct.unpack_from("<I4s", blob, 20+n)
    need(tag == b"BIN\0" and 28+n+m == len(blob), "BIN chunk")
    return data, memoryview(blob)[28+n:]

def values(tree, bin_data, index):
    a = tree["accessors"][index]
    need("sparse" not in a and "bufferView" in a, "unsupported sparse accessor")
    v = tree["bufferViews"][a["bufferView"]]
    need(v["buffer"] == 0, "external buffer")
    fmt = "<" + FMT[a["componentType"]] * WIDTH[a["type"]]
    size = struct.calcsize(fmt)
    stride = v.get("byteStride", size)
    offset = v.get("byteOffset", 0) + a.get("byteOffset", 0)
    count = a["count"]
    need(stride >= size and offset >= 0 and count > 0, "stride/count")
    need(a.get("byteOffset", 0)+(count-1)*stride+size <= v["byteLength"], "accessor outside view")
    need(offset+(count-1)*stride+size <= len(bin_data), "accessor outside BIN")
    result = [struct.unpack_from(fmt, bin_data, offset+i*stride) for i in range(count)]
    need(all(math.isfinite(x) for row in result for x in row), "nonfinite accessor")
    return result

def weight_rows(doc, bin_data, index):
    a=doc["accessors"][index]
    data=values(doc,bin_data,index)
    if a["componentType"] == 5126:
        return data
    need(a.get("normalized") is True and a["componentType"] in (5121,5123),"invalid normalized weights")
    divisor = 255 if a["componentType"] == 5121 else 65535
    return [tuple(x/divisor for x in row) for row in data]

def validate(path, lod, demand_pbr):
    doc, bin_data = read_glb(path)
    nodes=doc.get("nodes", [])
    skins=doc.get("skins", [])
    meshes=doc.get("meshes", [])
    need(nodes and skins and meshes,"missing animated/skin/mesh data")
    parents={}
    for i,n in enumerate(nodes):
        for k in n.get("children",[]):
            need(0<=k<len(nodes) and k not in parents,"invalid/multiple node parents")
            parents[k]=i
    for i in range(len(nodes)):
        seen=set()
        cur=i
        while cur in parents:
            need(cur not in seen,"cyclic node hierarchy")
            seen.add(cur);cur=parents[cur]
    scenes=doc.get("scenes",[])
    need(scenes and 0<=doc.get("scene",0)<len(scenes),"missing default scene")
    reachable=set()
    pending=list(scenes[doc.get("scene",0)].get("nodes",[]))
    while pending:
        i=pending.pop()
        need(0<=i<len(nodes),"invalid scene root")
        if i in reachable:continue
        reachable.add(i);pending.extend(nodes[i].get("children",[]))
    need(all(i in reachable for i,n in enumerate(nodes) if "mesh" in n),"unreachable scene mesh")
    joint_set=set()
    for s in skins:
        joints=s["joints"]
        need(joints and len(set(joints))==len(joints) and all(0<=k<len(nodes) for k in joints),"invalid joints")
        need(all(i in reachable for i in joints),"unreachable joint")
        joint_set.update(joints)
        ibm=values(doc,bin_data,s["inverseBindMatrices"])
        need(len(ibm)==len(joints) and all(len(row)==16 for row in ibm),"bind matrix count/size")
        for mat in ibm:
            a,b,c=mat[0],mat[4],mat[8];d,e,f=mat[1],mat[5],mat[9];g,h,i=mat[2],mat[6],mat[10]
            need(abs(a*(e*i-f*h)-b*(d*i-f*g)+c*(d*h-e*g))>1e-12,"singular inverse bind matrix")
    triangles=0; weighted=0; primitive_count=0; used_materials=set(); degenerate=0
    counts=[0,0,0,0]; skin_counts=[0,0,0,0]
    def level_of(i):
        while True:
            hit=re.match(r"LOD([0-3])_",nodes[i].get("name",""))
            if hit:return int(hit.group(1))
            if i not in parents:return None
            i=parents[i]
    combined=any(level_of(i) is not None for i,n in enumerate(nodes) if "mesh" in n)
    if demand_pbr:need(combined,"release requires a single GLB with all four named LODs")
    for node_i,node in enumerate(nodes):
        if "mesh" not in node: continue
        level=level_of(node_i) if combined else lod
        need(level is not None, "unassigned LOD mesh")
        m=meshes[node["mesh"]]
        for prim in m["primitives"]:
            primitive_count+=1
            need(prim.get("mode",4)==4,"non-triangle primitive")
            attrs=prim["attributes"];pos=values(doc,bin_data,attrs["POSITION"])
            need(all(len(x)==3 for x in pos),"position width")
            norm=values(doc,bin_data,attrs["NORMAL"])
            need(len(norm)==len(pos),"normal count")
            need(all(.89<=sum(c*c for c in row)<=1.11 for row in norm),"invalid normals")
            if "TEXCOORD_0" in attrs:
                need(len(values(doc,bin_data,attrs["TEXCOORD_0"]))==len(pos),"UV count")
            elif demand_pbr:
                raise ValueError("missing UV0")
            ids=[x[0] for x in values(doc,bin_data,prim["indices"])] if "indices" in prim else list(range(len(pos)))
            need(len(ids)%3==0 and all(isinstance(i,int) and 0<=i<len(pos) for i in ids),"index bounds")
            triangles+=len(ids)//3; counts[level]+=len(ids)//3
            for k in range(0,len(ids),3):
                a,b,c=(pos[ids[k+x]] for x in range(3))
                u=[b[i]-a[i] for i in range(3)];v=[c[i]-a[i] for i in range(3)]
                cp=(u[1]*v[2]-u[2]*v[1],u[2]*v[0]-u[0]*v[2],u[0]*v[1]-u[1]*v[0])
                degenerate+=sum(x*x for x in cp)<1e-20
            if "material" in prim:used_materials.add(prim["material"])
            if "skin" in node:
                joint=values(doc,bin_data,attrs["JOINTS_0"])
                weights=weight_rows(doc,bin_data,attrs["WEIGHTS_0"])
                need(len(joint)==len(weights)==len(pos),"skin vertex count")
                for ji,wi in zip(joint,weights):
                    need(all(isinstance(j,int) and 0<=j<len(skins[node["skin"]]["joints"]) for j in ji),"joint out of bounds")
                    need(all(w>=0 for w in wi) and abs(sum(wi)-1)<.015,"weights not normalized")
                weighted+=len(pos); skin_counts[level]+=len(pos)
            else:
                owner=node_i
                while owner not in joint_set and owner in parents:owner=parents[owner]
                need(owner in joint_set,"rigid mesh not attached to animated bone")
    need(weighted>0,"no skinned vertices")
    need(degenerate==0,f"{degenerate} degenerate triangles")
    for level in range(4) if combined else [lod]:
        mn,mx=BUDGETS[level]
        need(mn<=counts[level]<=mx,f"LOD{level} triangles {counts[level]} outside {mn}–{mx}")
        need(skin_counts[level]>0,f"LOD{level} missing skin")
    if combined:need(len(skins)==1,"all LODs must share a single glTF skin")
    anim=doc.get("animations",[])
    need(len(anim)==8 and {a["name"] for a in anim}==CLIPS,"wrong animation set")
    durations={}
    for a in anim:
        end=0.; driven=set(); seen_channels=set(); active=0
        for ch in a["channels"]:
            target=ch["target"];key=(target["node"],target["path"])
            need(key not in seen_channels and 0<=key[0]<len(nodes),"duplicate/invalid animation target")
            seen_channels.add(key)
            if key[0] in joint_set:driven.add(key[0])
            sm=a["samplers"][ch["sampler"]]
            t=[x[0] for x in values(doc,bin_data,sm["input"])]
            o=values(doc,bin_data,sm["output"])
            need(all(x>=0 for x in t) and all(x<y for x,y in zip(t,t[1:])),"invalid sample times")
            cubic=sm.get("interpolation","LINEAR")=="CUBICSPLINE"
            need(len(o)==len(t)*(3 if cubic else 1),"animation sampler length")
            if cubic:o=o[1::3]
            if target["path"]=="rotation":
                need(all(abs(sum(x*x for x in q)-1)<.02 for q in o),"invalid quaternion")
            if key[0] in joint_set and len(o)>1:
                if target["path"]=="rotation":
                    if any(1-abs(sum(x*y for x,y in zip(o[0],q)))>1e-5 for q in o[1:]):active+=1
                elif any(max(abs(x-y) for x,y in zip(o[0],q))>1e-5 for q in o[1:]):active+=1
            end=max(end,t[-1])
        need(driven and active>0,"empty/constant joint motion")
        need(abs(end-DURATIONS[a["name"]])<=.10,f"incompatible duration {a['name']}: {end}")
        durations[a["name"]]=round(end,4)
    if demand_pbr:
        materials=doc.get("materials",[])
        textures=doc.get("textures",[])
        images=doc.get("images",[])
        need(used_materials and all(0<=i<len(materials) for i in used_materials),"missing material")
        need(all("bufferView" in img and "uri" not in img for img in images),"non-embedded textures")
        for i in used_materials:
            m=materials[i]
            need("baseColorTexture" in m.get("pbrMetallicRoughness",{}),f"material {i} lacks baked base color")
        need(all("normalTexture" in materials[i] for i in used_materials),"missing baked normal on a used material")
        need(all("metallicRoughnessTexture" in materials[i].get("pbrMetallicRoughness",{}) for i in used_materials),"missing metallic/roughness on a used material")
        need(textures and images,"missing images")
    return {"asset":str(path),"lod":lod,"triangles":triangles,"lod_triangles":counts,"primitives":primitive_count,"skinned_vertices":weighted,"joints":len(joint_set),"clips":durations,"materials":len(used_materials),"degenerate":degenerate}

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("asset",type=Path)
    parser.add_argument("--lod",type=int,choices=range(4),default=0)
    parser.add_argument("--draft",action="store_true",help="Permit unfinished material stage; never use for release.")
    args=parser.parse_args()
    print(json.dumps(validate(args.asset,args.lod,not args.draft),indent=2))

if __name__=="__main__":
    main()
