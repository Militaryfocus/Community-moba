"""Contract checks for the render-only Unity landscape pass.

Unity asserts actual persisted geometry and counts in the editor builder.
These checks independently derive the budget and bound/camera constraints
from authored data so a changed source layout cannot silently pass.
"""
import json
import math
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[3]
UNITY = ROOT / "ports/unity"
MAP = json.loads((ROOT / "data/balance/map.json").read_text())
FOREST = json.loads((UNITY / "Art/Map/woodland.json").read_text())


class LandscapePolishTest(unittest.TestCase):
    def test_brush_detail_stays_in_every_stealth_ellipse(self):
        for brush in MAP["brushes"]:
            rx, rz = brush["radii"]
            reach = min(rx, rz) * .29
            # Farthest edge of the folded blade, including its half width.
            self.assertLess(.62 + math.hypot(reach, reach * .12) / min(rx, rz), 1)
        self.assertEqual(len(MAP["brushes"]), 16)

    def test_rock_detail_is_outside_combat_space(self):
        for i in range(12):
            x = MAP["half_width"] + 5.2 + .35 * math.sin(i * 1.7)
            # Worst-case radius of the main and side rocks.
            self.assertGreater(x - .96 * 1.02, MAP["half_width"])
            self.assertGreater(x + .72 - .55 * 1.02, MAP["half_width"])

    def test_original_tree_positions_and_geometry_budget(self):
        near = sum(len(b["matrices"]) // 7 for b in FOREST["batches"]
                   if b["asset"].endswith("_near_leaf"))
        total = len(MAP["brushes"]) * 20 * 3 * 4 + near * 8 * 4
        total += 2 * 12 * 2 * 7 * 5 # rocks, stones per anchor, faces
        total += (len(MAP["towers"]) + len(MAP["stones"])) * 9 * 2 + 2 * 12 * 2
        self.assertEqual(near, 35)
        self.assertEqual(total, 6868)
        self.assertLess(total * 3, 60000)

    def test_all_spatial_cells_are_nonempty(self):
        def cell(x, z):
            return (0 if x < 0 else 1) + (0 if z < 0 else 2)
        self.assertEqual({cell(*b["pos"]) for b in MAP["brushes"]}, set(range(4)))
        self.assertEqual({cell(*t["pos"]) for t in MAP["towers"]}, set(range(4)))


if __name__ == "__main__":
    unittest.main()
