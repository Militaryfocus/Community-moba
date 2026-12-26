"""Model geometry guard: validate the actual packed Blender GLB, not only generator metadata."""
import json
import math
import pathlib
import struct
import unittest

ROOT=pathlib.Path(__file__).resolve().parents[3]
ARCH=ROOT/"ports/unity/Art/Map/Architecture"

def read_glb(path):
    b=path.read_bytes()
    magic,version,total,length,tag=struct.unpack_from("<4sIIII",b)
    assert (magic,version,total,tag)==(b"glTF",2,len(b),0x4e4f534a)
    doc=json.loads(b[20:20+length])
    offset=20+length
    binary_size,tag=struct.unpack_from("<II",b,offset)
    assert tag==0x004e4942
    data=b[offset+8:offset+8+binary_size]
    return doc,data

def geometry(path):
    doc,data=read_glb(path)
    points=[]
    tris=0
    assert len(doc["meshes"])==6 and len(doc["materials"])==6
    assert not any(k in doc for k in ("skins","animations","images","cameras"))
    for m in doc["meshes"]:
        assert len(m["primitives"])==1
        p=m["primitives"][0]
        assert p.get("mode",4)==4
        a=doc["accessors"][p["attributes"]["POSITION"]]
        v=doc["bufferViews"][a["bufferView"]]
        assert a["type"]=="VEC3" and a["componentType"]==5126 and v["buffer"]==0
        start=v.get("byteOffset",0)+a.get("byteOffset",0)
        stride=v.get("byteStride",12)
        for i in range(a["count"]):
            xyz=struct.unpack_from("<fff",data,start+i*stride)
            assert all(math.isfinite(x) for x in xyz)
            points.append(xyz)
        index=doc["accessors"][p["indices"]]
        assert index["count"]%3==0
        tris+=index["count"]//3
    return doc,points,tris

class Architecture(unittest.TestCase):
    def test_exact_collision_footprint_and_budget(self):
        manifest=json.loads((ARCH/"architecture.json").read_text())
        self.assertEqual(len(manifest),8)
        for row in manifest:
            doc,pts,tris=geometry(ARCH/row["file"])
            self.assertEqual(tris,row["triangles"])
            self.assertLessEqual(tris,4000)
            radius=max(math.hypot(x,z) for x,y,z in pts)
            self.assertAlmostEqual(radius,1,places=5)
            self.assertGreaterEqual(min(y for x,y,z in pts),-.001)
            self.assertAlmostEqual(max(y for x,y,z in pts),row["height"],places=4)
            self.assertLessEqual(max(y for x,y,z in pts),3.1)
            self.assertTrue(all(m.get("alphaMode","OPAQUE")=="OPAQUE" for m in doc["materials"]))
    def test_faction_geometry_identical(self):
        for kind in ("tower","core","bastion"):
            a,ap,at=geometry(ARCH/f"{kind}_blue.glb")
            b,bp,bt=geometry(ARCH/f"{kind}_red.glb")
            self.assertEqual(at,bt)
            self.assertEqual(sorted(ap),sorted(bp))
            self.assertNotEqual(a["materials"],b["materials"])

if __name__=="__main__":
    unittest.main()
