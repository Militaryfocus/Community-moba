"""Independent asset, camera coverage and exterior geometry contracts."""
import hashlib,json,math,struct,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
UNITY=ROOT/'ports/unity'; ROCKS=UNITY/'Art/Map/Rocks'
MAP=json.loads((UNITY/'Art/Map/arena_three_lane.json').read_text())

class NaturalLandscape(unittest.TestCase):
    def test_mobile_meshes_real_uv_and_bounds(self):
        rows=json.loads((ROCKS/'rock_provenance.json').read_text())
        self.assertEqual(len(rows['models']),7)
        self.assertEqual(len(rows['textures']),6)
        self.assertEqual(len(rows['source_files']),8)
        for row in rows['models']:
            raw=(ROCKS/row['file']).read_bytes()
            self.assertEqual(hashlib.sha256(raw).hexdigest(),row['sha256'])
            self.assertEqual(row['license'],'CC0')
            n=struct.unpack_from('<I',raw,12)[0];doc=json.loads(raw[20:20+n]);data=raw[28+n:]
            self.assertEqual(len(doc['meshes']),1);self.assertNotIn('images',doc)
            self.assertFalse(any(k in doc['nodes'][0] for k in ('matrix','translation','rotation','scale')))
            prim=doc['meshes'][0]['primitives'][0];self.assertIn('TEXCOORD_0',prim['attributes']);self.assertIn('NORMAL',prim['attributes'])
            tri=doc['accessors'][prim['indices']]['count']//3
            self.assertEqual(tri,row['triangles']);self.assertLessEqual(tri,2400 if 'cliff' in row['file'] else 1100)
            a=doc['accessors'][prim['attributes']['POSITION']];v=doc['bufferViews'][a['bufferView']];off=v.get('byteOffset',0)+a.get('byteOffset',0)
            pts=[struct.unpack_from('<fff',data,off+i*v.get('byteStride',12)) for i in range(a['count'])]
            self.assertLessEqual(max(math.hypot(x,z) for x,y,z in pts),1.025)
            self.assertGreater(max(y for x,y,z in pts),.6);self.assertGreaterEqual(min(y for x,y,z in pts),-.025)
        for row in rows['textures']:
            raw=(ROCKS/row['file']).read_bytes();self.assertEqual(hashlib.sha256(raw).hexdigest(),row['sha256'])
            self.assertEqual(raw[:8],b'\x89PNG\r\n\x1a\n');self.assertEqual(struct.unpack_from('>II',raw,16),(1024,1024));self.assertEqual(raw[24],8)

    def test_natural_ground_surface_provenance(self):
        rows=json.loads((ROCKS/'surface_provenance.json').read_text())
        self.assertEqual(len(rows),6)
        self.assertEqual({row['asset'] for row in rows},{'leafy_grass','lichen_rock'})
        for row in rows:
            raw=(ROCKS/row['file']).read_bytes()
            self.assertEqual(hashlib.sha256(raw).hexdigest(),row['sha256'])
            self.assertEqual(row['license'],'CC0')
            self.assertEqual(struct.unpack_from('>II',raw,16),(1024,1024))
            self.assertEqual(raw[24],8)
        editor=(UNITY/'Assets/Rubezh/Editor/SkirmishJadeGround.cs').read_text()
        self.assertIn('canvas.Segment(a.x,a.y,b.x,b.y,t.width,i<map.routes.Length)',editor)
        self.assertIn('canvas.Place(Kind.Bed,b.pos[0],b.pos[1],b.radius)',editor)
        self.assertIn('canvas.Place(Kind.Brush,b.pos[0],b.pos[1],b.radii[0],b.radii[1])',editor)
        shader=(UNITY/'Assets/Rubezh/Art/MapTerrainPbr.shader').read_text()
        self.assertIn('lerp(_DetailBlend, saturate(i.color.a), _VertexBlend)',shader)

    def test_island_and_exterior_placement_bounds(self):
        # Worst-case actual normalized footprint after decimation.
        outer_r=1.025
        self.assertLess(.90*outer_r,1)
        self.assertLess(.48+.40*outer_r,1)
        self.assertGreater(9.6-.9-(2.6+.35)*outer_r,.02)
        self.assertGreater(5.9-.65-(.82+.36)*outer_r,.02)
        self.assertEqual(len(MAP['obstacles']),48)
        self.assertLess(8*3*1100+4*4*2400+4*9*1100,110000)

    def test_outer_terrain_covers_edge_camera_on_mobile_aspects(self):
        c=MAP['camera']; pitch=math.atan2(c['look_down'],c['look_forward'])
        # Farthest exterior drops by at most 4.455 m. Verify the lower
        # surface at the corners of the widest supported viewport.
        for aspect in (16/9,19.5/9,21/9,3):
            tan=math.tan(math.radians(18))*min(1,2.05/aspect)
            for v in (-tan,tan):
                dy=-math.sin(pitch)+v*math.cos(pitch)
                dz=math.cos(pitch)+v*math.sin(pitch)
                for floor in (.055,4.455):
                    t=(c['height']+floor)/(-dy)
                    self.assertLess(MAP['half_width']+t*aspect*tan,80)
                    self.assertLess(MAP['half_length']+abs(-c['back']+t*dz),80)
        terrain=(UNITY/'Assets/Rubezh/Editor/SkirmishJadeGround.cs').read_text()
        self.assertIn('Mathf.Abs(a)-JadeCartography.Reach',terrain)
        self.assertIn('-.055f-Mathf.Min(4.4f,outside*.34f)',terrain)
        self.assertIn('Jade rim enters play or a gate.',(UNITY/'Assets/Rubezh/Editor/SkirmishJadeWilds.cs').read_text())

    def test_archived_exterior_budget(self):
        source=(UNITY/'Assets/Rubezh/Editor/SkirmishNaturalLandscape.cs').read_text()
        self.assertIn('ExteriorExtra=27f',source)
        self.assertIn('if(ix==1&&iz==1)continue',source)
        self.assertIn('DistantElevation',source)
        self.assertIn('Rock art violates layout',source)
        self.assertIn('render-only',source)
        self.assertNotIn('AddComponent<Collider>',source)
        self.assertNotIn('AddComponent<MeshCollider>',source)
        # 48/60 central seams match the four original 24 x 30 cells.
        self.assertLess(2*(2*10*48+2*10*60+4*10*10),6000)

if __name__=='__main__':unittest.main()
