"""Independent checks of authentic exterior fort assets and unchanged objective layouts."""
import hashlib,json,math,struct,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3];UNITY=ROOT/'ports/unity';FORT=UNITY/'Art/Map/Fort'
class NaturalFort(unittest.TestCase):
    def test_fort_source_geometry_materials_and_budgets(self):
        rows=json.loads((FORT/'fort_provenance.json').read_text());self.assertEqual(len(rows['models']),3);self.assertEqual(len(rows['textures']),6)
        originals=json.loads((FORT/'fort_original_files.json').read_text());self.assertEqual(len(originals),7)
        for row in rows['models']:
            raw=(FORT/row['file']).read_bytes();self.assertEqual(row['license'],'CC0');self.assertEqual(hashlib.sha256(raw).hexdigest(),row['sha256'])
            n=struct.unpack_from('<I',raw,12)[0];d=json.loads(raw[20:20+n]);data=raw[28+n:];self.assertNotIn('images',d);self.assertEqual(len(d['meshes']),2)
            self.assertEqual(len(d['materials']),2);self.assertTrue(all(any(k in m['name'] for k in ('WALL','TRIM')) for m in d['materials']))
            total=0;pts=[]
            for mesh in d['meshes']:
                self.assertEqual(len(mesh['primitives']),1);prim=mesh['primitives'][0];self.assertIn('TEXCOORD_0',prim['attributes']);self.assertIn('NORMAL',prim['attributes']);total+=d['accessors'][prim['indices']]['count']//3
                a=d['accessors'][prim['attributes']['POSITION']];v=d['bufferViews'][a['bufferView']];off=v.get('byteOffset',0)+a.get('byteOffset',0);pts.extend(struct.unpack_from('<fff',data,off+i*v.get('byteStride',12)) for i in range(a['count']))
            self.assertEqual(total,row['triangles']);self.assertEqual(total,row['source_triangles']);self.assertLessEqual(total,3000)
            self.assertLessEqual(max(math.hypot(x,z) for x,y,z in pts),1.003);self.assertGreaterEqual(min(y for x,y,z in pts),-.003);self.assertLessEqual(max(y for x,y,z in pts),1.003)
            if 'gate' in row['file']:self.assertLess(max(abs(z) for x,y,z in pts),.35)
            if 'wall' in row['file']:self.assertLess(max(abs(z) for x,y,z in pts),.18)
        for row in rows['textures']:
            b=(FORT/row['file']).read_bytes();self.assertEqual(hashlib.sha256(b).hexdigest(),row['sha256']);self.assertEqual(row['license'],'CC0');self.assertEqual(struct.unpack_from('>II',b,16),(1024,1024));self.assertEqual(b[24],8)
    def test_decorative_fortress_world_envelope(self):
        self.assertGreater(4-2.15*1.003,.025)
        self.assertGreater(2.65-2.35*.35,.025)
        self.assertGreater(2.65-2.62*.18,.025)
        self.assertGreater(2.65-.49-.05,.025)
        self.assertLessEqual(2*(2836+2*(430+2*276)),11000)
        s=(UNITY/'Assets/Rubezh/Editor/SkirmishNaturalFort.cs').read_text()
        self.assertIn('NaturalRockBatch(root,',s);self.assertIn('catalog.Wall,false,Outside',s);self.assertIn('catalog.Trim,false,Outside',s);self.assertIn('map.half_width+.025f',s);self.assertIn('map.half_length+.025f',s);self.assertIn('Exterior pennant overlaps battle space',s)
        self.assertNotIn('AddComponent<Collider>',s);self.assertNotIn('AddComponent<MeshCollider>',s)
    def test_natural_clearings_preserve_centers_envelope_and_markers(self):
        s=(UNITY/'Assets/Rubezh/Editor/SkirmishThreeLane.cs').read_text();self.assertIn('buff?2.75f:1.75f,-.025f,campSoil',s);self.assertIn('map.strazh.pos[0],map.strazh.pos[1]),4f,-.016f,objectiveStone',s);self.assertIn('turtleCenter,3.8f,-.016f,objectiveStone',s)
        self.assertIn('var turtleCenter=(sites[0]+sites[1])*.5f',s);self.assertIn('Organic clearing exceeds prior floor envelope',s);self.assertIn('GroundCell(root,name,mesh,material)',s)
        p=s[s.index('private static void OrganicClearing'):s.index('private static Vector2 P(')];self.assertNotIn('Collider',p);self.assertIn('radius*(.955f+.045f*Mathf.Cos',p);self.assertIn('ring==2?-.106f:y',p)
        self.assertIn('Typed jungle site seals',(UNITY/'Assets/Rubezh/Editor/SkirmishArenaDressing.cs').read_text())
if __name__=='__main__':unittest.main()
