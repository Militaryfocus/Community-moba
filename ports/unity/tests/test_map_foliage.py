import json,math,pathlib,struct,unittest
ROOT=pathlib.Path(__file__).resolve().parents[3]
FOLDER=ROOT/"ports/unity/Art/Map/Foliage"

class Foliage(unittest.TestCase):
    def test_real_volume_and_cover(self):
        manifest=json.loads((FOLDER/"foliage.json").read_text())
        self.assertEqual(len(manifest),6)
        for row in manifest:
            b=(FOLDER/row["file"]).read_bytes()
            n=struct.unpack_from("<I",b,12)[0];j=json.loads(b[20:20+n]);data=b[28+n:]
            self.assertEqual((len(j["meshes"]),len(j["materials"])),(1,1))
            self.assertFalse(any(k in j for k in ("images","skins","animations")))
            p=j["meshes"][0]["primitives"][0];self.assertIn("COLOR_0",p["attributes"])
            a=j["accessors"][p["attributes"]["POSITION"]];v=j["bufferViews"][a["bufferView"]]
            start=v.get("byteOffset",0)+a.get("byteOffset",0)
            verts=[struct.unpack_from("<fff",data,start+i*v.get("byteStride",12)) for i in range(a["count"])]
            radius=max(math.hypot(x,z) for x,y,z in verts)
            self.assertAlmostEqual(radius,row["radial_extent"],places=4)
            self.assertGreater(max(y for x,y,z in verts),.75)
            self.assertGreaterEqual(len(set(round(y,2) for x,y,z in verts)),10)
            self.assertEqual(j["accessors"][p["indices"]]["count"]//3,row["triangles"])
            if "brush" in row["file"]:
                # MapPaint maximum wind displacement < .06 in model-local
                # XZ. Normalized brush geometry + deformation < ellipse.
                self.assertLess(radius+.06,1)
            else:
                self.assertLess(radius*.72,1.55)
            self.assertLessEqual(row["triangles"],2000)
if __name__=="__main__":unittest.main()
