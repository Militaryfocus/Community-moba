"""Independent mobile geometry, atlas and canonical forest-floor contracts."""
import hashlib,json,math,struct,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3];UNITY=ROOT/'ports/unity';FOLDER=UNITY/'Art/Map/Foliage'
class LowForestFloor(unittest.TestCase):
    def test_mobile_meshes_share_existing_verified_photo_atlas(self):
        rows=json.loads((FOLDER/'floor_provenance.json').read_text())
        self.assertEqual(len(rows['models']),4)
        self.assertEqual({row['asset'] for row in rows['models']},{'fern_02','grass_medium_02'})
        for k,sha in rows['shared_atlas_sha256'].items(): self.assertEqual(hashlib.sha256((FOLDER/f'understory_{k}.png').read_bytes()).hexdigest(),sha)
        for row in rows['models']:
            raw=(FOLDER/row['file']).read_bytes();self.assertEqual(row['license'],'CC0');self.assertEqual(hashlib.sha256(raw).hexdigest(),row['sha256'])
            self.assertLess(len(raw),30000);n=struct.unpack_from('<I',raw,12)[0];doc=json.loads(raw[20:20+n]);data=raw[28+n:]
            self.assertNotIn('images',doc);self.assertEqual(len(doc['meshes']),1);self.assertEqual(len(doc['nodes']),1)
            self.assertFalse(any(k in doc['nodes'][0] for k in ('matrix','scale','rotation','translation')))
            prim=doc['meshes'][0]['primitives'][0];self.assertIn('NORMAL',prim['attributes']);self.assertIn('TEXCOORD_0',prim['attributes']);self.assertEqual(doc['accessors'][prim['indices']]['count']//3,row['triangles']);self.assertLessEqual(row['triangles'],360)
            def values(name,fmt):
                a=doc['accessors'][prim['attributes'][name]];v=doc['bufferViews'][a['bufferView']];off=v.get('byteOffset',0)+a.get('byteOffset',0)
                return [struct.unpack_from(fmt,data,off+i*v.get('byteStride',struct.calcsize(fmt))) for i in range(a['count'])]
            pts=values('POSITION','<fff');self.assertLessEqual(max(math.hypot(x,z) for x,y,z in pts),1.003);self.assertGreaterEqual(min(y for x,y,z in pts),-.003);self.assertLessEqual(max(y for x,y,z in pts),1.003);self.assertGreater(max(y for x,y,z in pts),.95)
            uv=values('TEXCOORD_0','<ff')
            # glTF uses top-left V origin; Blender atlas tile conversion flips V.
            if row['asset']=='fern_02':self.assertTrue(all(.5<u<1 and .5<v<1 for u,v in uv))
            else:self.assertTrue(all(0<u<.5 and 0<v<.5 for u,v in uv))
    def test_placement_envelope_and_low_batched_rendering(self):
        s=(UNITY/'Assets/Rubezh/Editor/SkirmishArenaDressing.cs').read_text();p=s[s.index('private static void CreateLowForestFloor'):s.index('private static void CreateArenaInlays')]
        for canonical in ('map.routes','trails.trails','map.Core(0)','map.Core(1)','map.obstacles','map.towers','map.stones','map.brushes','map.side_camps.sites','map.strazh','turtle'):
            self.assertIn(canonical,p)
        self.assertIn('MaxPlants=176,Grid=4',p);self.assertLessEqual(176*360,63500)
        self.assertIn('radius+.025f',p);self.assertIn('Free(q.x,q.z,.025f)',p);self.assertIn('Free(p.x,p.z,.025f)',p)
        self.assertIn('q.y<-.11f||q.y>.18f',p);self.assertLessEqual(-.10+.27*1.003,.18)
        self.assertIn('material.SetFloat("_CoverReveal",1f)',p);self.assertIn('NaturalRockBatch(root,',p);self.assertIn('material,false,p=>',p)
        self.assertNotIn('AddComponent<Collider>',p);self.assertNotIn('AddComponent<Brush',p)
        atlas=(UNITY/'Assets/Rubezh/Art/UnderstoryFoliage.shader').read_text();self.assertIn('RUBEZH_TERRAIN_LOW',atlas);self.assertIn('alphatest:_Cutoff',atlas)
if __name__=='__main__':unittest.main()
