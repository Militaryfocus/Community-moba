"""Cross-check the build, camera transitions and low-cost shader variants."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / 'Assets/Rubezh'


def source(path):
    return (ROOT / path).read_text(encoding="utf-8")


class LightField(unittest.TestCase):
    def test_only_fixed_meshes_feed_the_field(self):
        scene = source('Editor/SkirmishThreeLane.cs')
        self.assertLess(scene.index("BuildJadeWilds("), scene.index("BakeRiftLight("))
        bake = source('Editor/SkirmishRiftLighting.cs')
        self.assertEqual(set(re.findall(r'Static\("([^"]+)"\)', bake)),
                         {"Jade-Walls-", "Jade-Rim-", "Jade-Gate-"})
        self.assertIn('meshData.Points.Count>60000', bake)
        self.assertIn('TextureFormat.RGBA32,false,true', bake)
        self.assertIn('view.riftShafts.enabled=false', bake)

    def test_shadow_receiver_matches_projection(self):
        common = source('Art/RiftLight.cginc')
        self.assertIn('world.y+.055', common)
        self.assertIn(')/80.0', common)
        self.assertIn('(height-.08)*1.25', common)
        self.assertIn('float4(0,1,2,3)', common)
        for material in ("RiftShafts", "Vanguard"):
            shader = source('Art/' + material + '.shader')
            self.assertEqual(shader.count('tex2D(_RiftLightMap,'), 1)
            self.assertIn('RiftLayers(', shader)
            self.assertIn('RiftProjection(', shader)

    def test_venue_reset_and_mobile_fallback(self):
        camera = source('Preview/SkirmishView.Lobby.cs')
        self.assertIn('SetRiftLight(location)', camera)
        self.assertIn('SetRiftLight(null)', camera.split('void EndLobbyPreview()', 1)[1])
        rig = source('Preview/SkirmishView.Lighting.cs')
        self.assertIn('!mobileSurfaceReduced && !courtLight', rig)
        self.assertIn('academy==null', rig)
        self.assertIn('mobileSurfaceReduced)return', rig)
        for name in ('Art/Vanguard.shader', 'Preview/SkyCourt.shader'):
            shader = source(name)
            self.assertIn('multi_compile __ RUBEZH_TERRAIN_LOW', shader)
            low = re.sub(r'#ifndef RUBEZH_TERRAIN_LOW.*?#endif', '', shader, flags=re.S)
            self.assertNotIn('tex2D(_RiftLightMap', low)

    def test_shafts_stay_behind_contact_and_combat_signals(self):
        shader = source('Art/RiftShafts.shader')
        self.assertIn('ZWrite Off ZTest LEqual', shader)
        self.assertIn('tex2D(_JadeVisibility', shader)
        self.assertIn('saturate(_JadeSightUV.w)*(1.0h-sight)', shader)
        def queue(name):
            return int(re.search(r'Transparent([+-]\d+)', source('Art/' + name + '.shader'))[1])
        self.assertLess(queue("RiftShafts"), queue("JadeFooting"))
        self.assertLess(queue("JadeFooting"), queue("JadeRadiance"))
