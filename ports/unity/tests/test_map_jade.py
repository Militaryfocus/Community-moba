"""Contracts of the live mobile battlefield, independent of archived art."""
import hashlib
import json
import math
from pathlib import Path
import struct
import unittest

UNITY = Path(__file__).resolve().parents[1]
ASSETS = UNITY / 'Assets/Rubezh'
MAP = json.loads((UNITY / 'Art/Map/arena_three_lane.json').read_text())


class JadeRift(unittest.TestCase):
    def test_single_battlefield(self):
        self.assertEqual(MAP['arena_id'], 'jade_rift')
        apk = (ASSETS / 'Editor/SkirmishApk.cs').read_text()
        scene = apk[apk.index('public static void CreateScene()'):apk.index('private static void ConfigureEnvironmentAudio')]
        self.assertEqual(scene.count('BuildJadeRift(view, map);'), 1)
        for old in ('CreateMapArt(', 'BuildThreeLane', 'DawnGardens', 'SolarInlays'):
            self.assertNotIn(old, scene)
        entry = (ASSETS / 'Editor/SkirmishThreeLane.cs').read_text()
        for stage in ('Ground','Wilds','Fortresses','Sanctuaries'):
            self.assertEqual(entry.count('BuildJade'+stage+'('), 1)
        self.assertIn('trails?.trails?.Length!=map.routes.Length+map.side_paths.Length', entry)

    def test_jungle_tracks_match_across_the_fair_axis(self):
        paths = MAP['side_paths']
        self.assertEqual(len({p['id'] for p in paths}), 20)
        self.assertEqual(len(paths), 20)
        for path in paths:
            points = path['points']
            self.assertGreater(path['width'], 0)
            self.assertGreaterEqual(len(points), 4)
            for a, b in zip(points, points[1:]):
                self.assertGreater(math.dist(a, b), 0)
            reflected = [[-y,-x] for x,y in points]
            self.assertTrue(any(p['width'] == path['width'] and p['points'] in
                                (reflected, reflected[::-1]) for p in paths))

    def test_no_tower_intersects_a_rock(self):
        self.assertEqual(len(MAP['obstacles']),48)
        for tower in MAP['towers']:
            for rock in MAP['obstacles']:
                gap = math.dist(tower['pos'],rock['pos']) - tower['radius'] - rock['radius']
                self.assertGreater(gap, .25)

    def test_mobile_ground_shader_requires_paint_and_team_vision(self):
        shader = (ASSETS/'Art/JadeGround.shader').read_text()
        self.assertIn('#pragma vertex GroundVertex', shader)
        self.assertIn('#pragma fragment GroundFragment', shader)
        self.assertIn('#pragma multi_compile __ RUBEZH_TERRAIN_LOW', shader)
        low = shader.split('GroundFragment(GroundData i)', 1)[1].split('#ifndef')[0]
        self.assertIn('tex2D(_MainTex,i.terrainSight.xy)', low)
        self.assertIn('tex2D(_JadeVisibility,i.terrainSight.zw)', low)
        self.assertIn('return half4(lit*veil,1.0h)', shader)

    def test_relief_sampler_is_confined_to_full_quality(self):
        shader = (ASSETS/'Art/JadeGround.shader').read_text()
        frag = shader.split('GroundFragment(GroundData i)', 1)[1]
        high = frag.split('#ifndef RUBEZH_TERRAIN_LOW', 1)[1].split('#endif', 1)[0]
        self.assertEqual(high.count('tex2D(_JadeDetail,'), 1)
        self.assertNotIn('tex2D(_JadeDetail,', frag.replace(high, ''))
        bake = (ASSETS/'Editor/SkirmishJadeGround.cs').read_text()
        self.assertIn('detail?TextureWrapMode.Repeat:TextureWrapMode.Clamp', bake)
        self.assertIn('JadeCartography.DetailSize,10,true', bake)
        self.assertIn('surface.SetTexture("_JadeDetail",detail)', bake)

    def test_every_reward_has_an_engraving_and_a_creature(self):
        cartography = (ASSETS/'Editor/JadeCartography.cs').read_text()
        ground = (ASSETS/'Editor/SkirmishJadeGround.cs').read_text()
        creatures = (ASSETS/'Editor/SkirmishNeutrals.cs').read_text()
        self.assertIn('canvas.PlaceCamp(camp.reward,camp.center[0],camp.center[1])', ground)
        motifs = {'purple':'Geode', 'orange':'Tusk', 'small':'Leaf', 'special':'Opal'}
        sites = MAP['side_camps']['sites']
        self.assertCountEqual([s['reward'] for s in sites], list(motifs)*2)
        for reward, motif in motifs.items():
            self.assertIn(f'"{reward}" => Den.{motif}', cartography)
            self.assertIn(f'RequireCreature(creatures,"camp_{reward}")', creatures)

    def test_bake_uses_authored_swatches(self):
        paint = (ASSETS/'Art/JadeWeave.png').read_bytes()
        self.assertEqual(struct.unpack_from('>II',paint,16), (1254,1254))
        self.assertEqual(hashlib.sha256(paint).hexdigest(),
                         '0cad52f1de57facc40b4c9bec1e481e3a506d05d23a26c4c699ffd3a88359653')
        bake = (ASSETS/'Editor/SkirmishJadeGround.cs').read_text()
        self.assertIn('const int extent=3072;', bake)
        self.assertIn('EditorUtility.CompressTexture(baked,TextureFormat.ASTC_6x6', bake)
        self.assertIn('baked.Apply(false,true)', bake)
        self.assertIn('saved.format!=TextureFormat.ASTC_6x6 || saved.isReadable', bake)
        for name in ('JadeGround','JadeGrass','JadePaint'):
            self.assertIn(f'Shader "Rubezh/{name}"', (ASSETS/f'Art/{name}.shader').read_text())


if __name__=='__main__':
    unittest.main()
