"""Artwork must agree with the live lane order and camera limits."""
import json
import math
from pathlib import Path
import re
import unittest

UNITY = Path(__file__).resolve().parents[1]
ASSETS = UNITY / "Assets/Rubezh"
MAP = json.loads((UNITY / "Art/Map/arena_three_lane.json").read_text())


class Sightlines(unittest.TestCase):
    def test_rotated_courtyard_points_into_the_same_three_lanes(self):
        fortress = (ASSETS / "Editor/SkirmishJadeFortress.cs").read_text()
        self.assertIn("int route=team==0?sector:2-sector;", fortress)
        self.assertIn("mark<=route", fortress)
        self.assertIn("if (team==1) mesh.Points[i]=V(-p.x,p.y,-p.z);", fortress)
        for sector, lane in enumerate(MAP["routes"]):
            first = lane["points"][:2]
            far = MAP["routes"][2-sector]["points"][-2:][::-1]
            for a, b in zip(first, far):
                self.assertEqual((a["x"], a["y"]), (-b["x"], -b["y"]))
            # The signed temperature in JadeCartography is positive on
            # Gold, zero in mid and negative on the EXP side.
            middle = lane["points"][len(lane["points"])//2]
            self.assertAlmostEqual(max(-1, min(1, (middle["x"]-middle["y"])/28)), sector-1)

    def test_wind_fits_the_reed_footprint(self):
        grass = (ASSETS / "Art/JadeGrass.shader").read_text()
        mesh = (ASSETS / "Editor/SkirmishJadeWilds.cs").read_text()
        # A sum of two unit waves reaches its maximum length at a
        # corner of [-1,1]^2. Check against the actual authoring margin.
        wind = re.search(r"float2 wind = float2\(([.0-9]+) \* wave \+ ([.0-9]+) \* ripple, ([.0-9]+) \* ripple\)", grass)
        limit = re.search(r"float safeRadius = 1f - ([.0-9]+)f \* wind / shortAxis", mesh)
        self.assertIsNotNone(wind)
        self.assertIsNotNone(limit)
        a,b,c = map(float,wind.groups())
        for wave in (-1,1):
            for ripple in (-1,1):
                self.assertLessEqual(math.hypot(a*wave+b*ripple,c*ripple),float(limit[1]))
        self.assertIn("v.vertex.xz += wind * blade * blade * v.color.a;", grass)
        self.assertIn("c.a = wind;", mesh)

    def test_leaf_motion_respects_clipped_edges_and_quality(self):
        paint = (ASSETS / "Art/JadePaint.shader").read_text()
        wind = paint.split("void Wind(",1)[1].split("struct Input",1)[0]
        self.assertIn("#ifndef RUBEZH_TERRAIN_LOW", wind)
        self.assertIn("if (v.texcoord.x > 127.0)", wind)
        self.assertEqual(re.findall(r"v\.vertex\.(\w+)\s*[-+*/]?=",wind),["y"])
        self.assertIn("v.vertex.y -=", wind)
        ground = (ASSETS / "Art/JadeGround.shader").read_text()
        # Only the existing team veil, paint and packed detail sample.
        self.assertCountEqual(re.findall(r"tex2D\((\w+),",ground),
                              ["_MainTex","_JadeVisibility","_JadeDetail"])


if __name__ == "__main__":
    unittest.main()
