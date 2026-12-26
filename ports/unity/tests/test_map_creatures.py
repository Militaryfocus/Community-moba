"""Actual GLB skin/animation/geometry checks for original neutral art."""
import json, math, pathlib, struct, unittest

ROOT=pathlib.Path(__file__).resolve().parents[3]
FOLDER=ROOT/"ports/unity/Art/Map/Creatures"

def read(path):
    b=path.read_bytes()
    magic,ver,total,n,tag=struct.unpack_from("<4sIIII",b)
    assert (magic,ver,total,tag)==(b"glTF",2,len(b),0x4e4f534a)
    doc=json.loads(b[20:20+n])
    size,tag=struct.unpack_from("<II",b,20+n)
    assert tag==0x004e4942
    return doc,b[28+n:28+n+size]

def floats(doc,data,idx):
    a=doc["accessors"][idx];v=doc["bufferViews"][a["bufferView"]]
    widths={"SCALAR":1,"VEC3":3,"VEC4":4,"MAT4":16};width=widths[a["type"]]
    assert a["componentType"]==5126
    offset=v.get("byteOffset",0)+a.get("byteOffset",0)
    stride=v.get("byteStride",4*width)
    for i in range(a["count"]):yield struct.unpack_from("<"+"f"*width,data,offset+i*stride)

class CreatureArt(unittest.TestCase):
    def test_assets_and_clips(self):
        rows=json.loads((FOLDER/"creatures.json").read_text())
        self.assertEqual(len(rows),7)
        for row in rows:
            j,d=read(FOLDER/row["file"])
            self.assertEqual((len(j["meshes"]),len(j["skins"]),len(j["materials"])),(1,1,1))
            self.assertFalse(any(k in j for k in ("images","cameras")))
            p=j["meshes"][0]["primitives"];self.assertEqual(len(p),1)
            p=p[0];attrs=p["attributes"]
            self.assertIn("COLOR_0",attrs)
            self.assertIn("JOINTS_0",attrs);self.assertIn("WEIGHTS_0",attrs)
            self.assertEqual(j["accessors"][p["indices"]]["count"]//3,row["triangles"])
            self.assertLessEqual(row["triangles"],3200)
            pts=list(floats(j,d,attrs["POSITION"]))
            self.assertTrue(all(math.isfinite(x) for pt in pts for x in pt))
            radius=max(math.hypot(x,z) for x,y,z in pts)
            self.assertAlmostEqual(radius,row["rest_radius"],places=4)
            limit=.72 if row["file"].startswith("lord") else .58 if row["file"]=="turtle.glb" else .48
            self.assertLessEqual(radius,limit+.0002)
            self.assertGreaterEqual(min(y for x,y,z in pts),-.015)
            self.assertEqual(len(j["skins"][0]["joints"]),row["bones"])
            for weights in floats(j,d,attrs["WEIGHTS_0"]):
                self.assertAlmostEqual(sum(weights),1,places=4)
            clips={a["name"]:a for a in j["animations"]}
            self.assertEqual(set(clips),{"idle","run","attack","death"})
            for name,a in clips.items():
                self.assertTrue(a["channels"])
                times=list(floats(j,d,a["samplers"][0]["input"]))
                self.assertGreater(times[-1][0]-times[0][0],.3)
                # Real animated pose, not a named zero-effect dummy clip.
                changed=False
                for sam in a["samplers"]:
                    vals=list(floats(j,d,sam["output"]))
                    if any(any(abs(x-y)>1e-4 for x,y in zip(v,vals[0])) for v in vals[1:]):changed=True
                self.assertTrue(changed,(row["file"],name))

if __name__=="__main__":unittest.main()
