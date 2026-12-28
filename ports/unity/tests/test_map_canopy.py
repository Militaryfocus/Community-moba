"""Contracts between cover geometry, the follow camera and foliage materials."""
import json
import math
from pathlib import Path
import re
import unittest

UNITY = Path(__file__).resolve().parents[1]
ASSETS = UNITY / "Assets/Rubezh"
ARENA = json.loads((UNITY / "Art/Map/arena_three_lane.json").read_text())
WILDS = (ASSETS / "Editor/SkirmishJadeWilds.cs").read_text()


class Canopy(unittest.TestCase):
    def test_projected_cover_margin_at_full_aim(self):
        # A metre-high point projects onto the plane through the actor's
        # torso. For higher points the extra displacement is bounded by the
        # camera's back distance plus free aim, divided by eye-to-torso height.
        camera = ARENA["camera"]
        view = WILDS.split("static float ViewCeiling(", 1)[1]
        bounds = re.search(r"float back = ([.0-9]+)f / depth, aim = ([.0-9]+)f / shortAxis", view)
        self.assertIsNotNone(bounds)
        back, aim = map(float, bounds.groups())
        gap = camera["height"] - 1
        self.assertGreaterEqual(back * gap, camera["back"])
        self.assertGreaterEqual(aim * gap, camera["aim_max_offset"])
        # Positive leading coefficient keeps the upper root well defined
        # on long, narrow thickets as well as their rotated counterparts.
        for brush in ARENA["brushes"]:
            width, depth = brush["radii"]
            self.assertGreater(back / depth, aim / min(width, depth), brush)
        reeds = WILDS.split("public void Reeds(", 1)[1]
        self.assertIn(f"far = z + {bounds[1]}f * h / radii.y", reeds)
        self.assertIn(f"{bounds[2]}f * h / shortAxis > safeRadius", reeds)

    def test_unbound_light_uses_the_morning_direction(self):
        pitch, yaw = map(math.radians, (55, -35))
        towards_sun = (-math.sin(yaw) * math.cos(pitch), math.sin(pitch),
                       -math.cos(yaw) * math.cos(pitch))
        for name in ("JadeGrass", "JadePaint"):
            with self.subTest(shader=name):
                shader = (ASSETS / "Art" / f"{name}.shader").read_text()
                # A global vector with a valid direction and w=0 means
                # intentionally dark. Only a missing direction uses the preset.
                self.assertIn("dot(_RiftKey.xyz, _RiftKey.xyz)", shader)
                fallback = re.search(r"\? _RiftKey : float4\(([^)]+)\)", shader)
                self.assertIsNotNone(fallback)
                x, y, z, strength = map(float, fallback[1].split(","))
                self.assertLess(math.dist((x, y, z), towards_sun), .001)
                self.assertTrue(0 < strength <= 1)

    def test_transmission_stays_in_the_high_quality_vertex_pass(self):
        for name, samples in (("JadeGrass", ["_JadeVisibility"]), ("JadePaint", [])):
            with self.subTest(shader=name):
                shader = (ASSETS / "Art" / f"{name}.shader").read_text()
                self.assertIn("#pragma multi_compile __ RUBEZH_TERRAIN_LOW", shader)
                self.assertEqual(re.findall(r"tex2D\((\w+),", shader), samples)
                self.assertIn("UnityObjectToWorldNormal", shader)
                low = re.sub(r"#ifndef RUBEZH_TERRAIN_LOW.*?#endif", "", shader, flags=re.S)
                self.assertNotIn("UnityObjectToWorldNormal", low)
                self.assertNotIn("UnityWorldSpaceViewDir", low)


if __name__ == "__main__":
    unittest.main()
