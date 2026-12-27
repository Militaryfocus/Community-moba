"""Tall, realistic cover geometry stays within authoritative concealment zones."""
import math
from pathlib import Path
import struct
import json
import unittest
ROOT=Path(__file__).resolve().parents[3]
FOLDER=ROOT/"ports/unity/Art/Map/Foliage"
class TallCover(unittest.TestCase):
    def test_mobile_lods_real_height_and_bounds(self):
        for kind,yscale,near,far in (("a",2.30,9546,3346),("b",2.16,10002,3466)):
            raw=(FOLDER/f"arena_understory_{kind}.glb").read_bytes()
            magic,version,total,length,tag=struct.unpack_from("<IIIII",raw)
            self.assertEqual((magic,version,total,tag),(0x46546c67,2,len(raw),0x4e4f534a))
            doc=json.loads(raw[20:20+length]); data=raw[28+length:]
            self.assertNotIn("images",doc)
            self.assertLess(len(raw),1_000_000)
            for group,expected,budget in (("NearGeometry",near,11000),("FarGeometry",far,3600)):
                node=next(n for n in doc["nodes"] if n["name"]==group)
                meshes=[doc["meshes"][doc["nodes"][i]["mesh"]] for i in node["children"]]
                self.assertEqual(len(meshes),2)
                triangles=0; height=0; radial=0
                for mesh in meshes:
                    for p in mesh["primitives"]:
                        a=doc["accessors"][p["attributes"]["POSITION"]];v=doc["bufferViews"][a["bufferView"]]
                        offset=v.get("byteOffset",0)+a.get("byteOffset",0)
                        for i in range(a["count"]):
                            x,y,z=struct.unpack_from("<fff",data,offset+i*v.get("byteStride",12))
                            radial=max(radial,math.hypot(x,z));height=max(height,y)
                        triangles+=doc["accessors"][p["indices"]]["count"]//3
                self.assertEqual(triangles,expected)
                self.assertLessEqual(triangles,budget)
                self.assertLess(radial+.025,1,"Wind must not exceed concealment ellipse")
                self.assertGreaterEqual(height*yscale-.10,2.625,"Full actor height")
            mat=next(m for m in doc["materials"] if "cutout" in m["name"])
            self.assertEqual(mat["alphaMode"],"MASK")
            self.assertAlmostEqual(mat["alphaCutoff"],.44)
    def test_shared_atlas(self):
        for ch in ("albedo","normal","orm"):
            data=(FOLDER/f"understory_{ch}.png").read_bytes()
            self.assertEqual(data[:8],b"\x89PNG\r\n\x1a\n")
            self.assertEqual(struct.unpack_from(">II",data,16),(1024,1024))
            self.assertEqual(data[24],8)
            if ch=="albedo":self.assertEqual(data[25],6)
    def test_authoritative_visual_filter_preserved(self):
        view=(ROOT/"ports/unity/Assets/Rubezh/Preview/SkirmishView.cs").read_text(encoding="utf-8")
        self.assertIn("frame.Alive&&sim.CanSeeHero(sim.LocalTeam,subject)",view)
        self.assertIn("if(wasVisible)proxies[i].SetActive(false);",view)
        self.assertIn("if (!sim.CanSeeHero(sim.LocalTeam, i)) continue;",view)
        root=ROOT/"ports/unity/Assets/Rubezh"
        generator=(root/"Editor/SkirmishJadeWilds.cs").read_text(encoding="utf-8")
        self.assertIn("cover.Configure(center, radii, zone.GetComponentsInChildren<Renderer>(true));",generator)
        self.assertIn(".Reeds(center, radii);",generator)
        self.assertNotIn("AddComponent<Collider>",generator)
        self.assertIn("cover.SetSubject(point,visible,veil)",view)
        self.assertIn("frame.Hero.Spec.Team==sim.LocalTeam && sim.IsConcealedByBrush(subject)",view)

    def test_local_veil_is_bound_and_reversible(self):
        root=ROOT/"ports/unity/Assets/Rubezh"
        self.assertIn('view.brushVeilMaterial=JadeMaterial("JadeVeil")',
                      (root/"Editor/SkirmishApk.cs").read_text())
        shader=(root/"Art/JadeVeil.shader").read_text()
        self.assertLess(shader.index("ColorMask 0"),shader.index("ZTest Equal"))
        self.assertIn("Blend SrcAlpha OneMinusSrcAlpha",shader)
        view=(root/"Preview/SkirmishView.cs").read_text()
        self.assertIn("SetVeiledSubject(veil?actor:null)",view)
        self.assertIn("SetSharedMaterials(veilOriginals[i])",view)
        self.assertIn("actor==veiledSubject",(root/"Preview/SkirmishView.Footing.cs").read_text())

    def test_local_movement_has_no_permanent_ring(self):
        root=ROOT/"ports/unity/Assets/Rubezh/Preview"
        hud=(root/"SkirmishView.SkillVisuals.cs").read_text().split("private void DrawSkillFeedback()",1)[1]
        compact="".join(hud.split())
        self.assertIn("if(attackHeld&&aimingFinger<0)SkillRing(center,basicAttackReach,",compact)
        self.assertEqual(compact.count("SkillRing(center,"),1)
        ground=(root.parent/"Art/JadeFooting.shader").read_text()
        focus=ground.split("if(i.data.z<1.5)",1)[1].split("else",1)[0]
        self.assertIn("abs(p.x)",focus)
        self.assertNotIn("sqrt(rr)",focus)
        for mode,origin in (("", "touchOrigin"),(".Academy","academyStick"),(".NetworkQa","projectedTouch")):
            src=(root/f"SkirmishView{mode}.cs").read_text()
            self.assertIn(f"BattleHud.Stick({origin},",src)

    def test_jade_presses_grass_locally_without_erasing_the_zone(self):
        root=ROOT/"ports/unity/Assets/Rubezh"
        visual=(root/"Preview/BrushCoverVisual.cs").read_text()
        shader=(root/"Art/JadeGrass.shader").read_text()
        self.assertIn('Shader.PropertyToID("_CoverSubject")',visual)
        self.assertIn('block.SetVector(Subject,next)',visual)
        self.assertIn('Vector4.zero',visual)
        self.assertIn('float2 delta = at - _CoverSubject.xy',shader)
        self.assertIn('dot(delta,delta)',shader)
        self.assertIn('v.vertex.y -=',shader)
        self.assertIn('lerp(.994, .105, _CoverSubject.z)',shader)
        self.assertNotIn('_CoverReveal',shader)
        self.assertNotIn('clip(',shader)
        self.assertIn('tex2D(_JadeVisibility, i.sightUV)',shader)
if __name__=="__main__":
    unittest.main()
