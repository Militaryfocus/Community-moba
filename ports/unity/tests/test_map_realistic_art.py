"""Realistic map art regression: geometry, LODs, cutout and texture provenance."""
import hashlib
import json
import math
from pathlib import Path
import struct
import unittest

ROOT=Path(__file__).resolve().parents[3]
FOLDER=ROOT/"ports/unity/Art/Map/Foliage"
PBR=ROOT/"ports/unity/Art/Map/RealisticPBR"

class RealisticMapArt(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        raw=(FOLDER/"arena_jacaranda_mobile.glb").read_bytes()
        magic,version,total=struct.unpack_from("<III",raw)
        assert magic==0x46546c67 and version==2 and total==len(raw)
        n,t=struct.unpack_from("<II",raw,12)
        assert t==0x4e4f534a
        cls.doc=json.loads(raw[20:20+n])
        size,k=struct.unpack_from("<II",raw,20+n)
        assert k==0x004e4942
        cls.data=raw[28+n:28+n+size]
    def group(self,name):
        node=next(n for n in self.doc["nodes"] if n["name"]==name)
        return [self.doc["meshes"][self.doc["nodes"][i]["mesh"]] for i in node["children"]]
    def vertices(self,primitive):
        a=self.doc["accessors"][primitive["attributes"]["POSITION"]]
        v=self.doc["bufferViews"][a["bufferView"]]
        start=v.get("byteOffset",0)+a.get("byteOffset",0)
        return (struct.unpack_from("<fff",self.data,start+i*v.get("byteStride",12)) for i in range(a["count"]))
    def test_mobile_lod_and_footprint(self):
        for name,expected,limit in (("NearGeometry",14225,15000),("FarGeometry",1836,2000)):
            meshes=self.group(name)
            triangles=sum(self.doc["accessors"][p["indices"]]["count"]//3 for m in meshes for p in m["primitives"])
            self.assertEqual(triangles,expected)
            self.assertLessEqual(triangles,limit)
            pts=[v for m in meshes for p in m["primitives"] for v in self.vertices(p)]
            self.assertLess(max(math.hypot(x,z) for x,y,z in pts)*(.72*.58),1.55)
            self.assertGreater(max(y for x,y,z in pts),4)
            self.assertLess(min(y for x,y,z in pts),.06)
            for m in meshes:
                for p in m["primitives"]:
                    self.assertIn("TEXCOORD_0",p["attributes"])
        self.assertNotIn("images",self.doc)
        self.assertLess((FOLDER/"arena_jacaranda_mobile.glb").stat().st_size,1_000_000)
    def test_cutout_and_texture_channels(self):
        leaf=next(m for m in self.doc["materials"] if "leaf" in m["name"])
        self.assertEqual(leaf["alphaMode"],"MASK")
        self.assertAlmostEqual(leaf["alphaCutoff"],.44)
        self.assertTrue(leaf["doubleSided"])
        for kind in ("leaves","trunk","branches"):
            for channel in ("albedo","normal","orm"):
                path=FOLDER/f"jacaranda_{kind}_{channel}.png"
                data=path.read_bytes()
                self.assertEqual(data[:8],b"\x89PNG\r\n\x1a\n")
                size=1024 if kind=="leaves" and channel=="albedo" else 512
                self.assertEqual(struct.unpack_from(">II",data,16),(size,size))
                if kind=="leaves" and channel=="albedo":
                    self.assertEqual(data[25],6,"Foliage needs real alpha, not black background")
        self.assertIn("CC0",(FOLDER/"JACARANDA_LICENSE.md").read_text())
    def test_real_terrain_provenance(self):
        rows=json.loads((PBR/"terrain_provenance.json").read_text())
        self.assertEqual(len(rows),9)
        self.assertEqual({r["asset"] for r in rows},{"forest_leaves_02","grassy_cobblestone","stony_dirt_path"})
        for row in rows:
            data=(PBR/row["file"]).read_bytes()
            self.assertEqual(row["license"],"CC0")
            self.assertEqual(hashlib.sha256(data).hexdigest(),row["sha256"])
            self.assertEqual(data[:8],b"\x89PNG\r\n\x1a\n")
            self.assertEqual(struct.unpack_from(">II",data,16),(1024,1024))
            self.assertEqual(data[24],8)
if __name__=="__main__":
    unittest.main()
