"""Contract checks for the approved three-lane layout and shared render data."""
import json
import math
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[3]
MAP = json.loads((ROOT / "ports/unity/Art/Map/arena_three_lane.json").read_text())


def dist_to_path(p, path):
    best = math.inf
    for a, b in zip(path, path[1:]):
        ax, az = a["x"], a["y"]
        dx, dz = b["x"]-ax, b["y"]-az
        t = min(1,max(0, ((p[0]-ax)*dx+(p[1]-az)*dz)/(dx*dx+dz*dz)))
        best = min(best, math.hypot(p[0]-ax-dx*t, p[1]-az-dz*t))
    return best


class ThreeLaneLayout(unittest.TestCase):
    def test_proportional_fountain_is_explicit_and_bounded(self):
        fraction = MAP["fountain_regen_fraction"]
        self.assertTrue(math.isfinite(fraction) and 0 < fraction <= 1)
        self.assertGreater(MAP["fountain_regen_hp"], 0)


    def test_three_routes_connect_both_bases_and_do_not_share_midpoint(self):
        routes = MAP["routes"]
        self.assertEqual(len(routes),3)
        for route in routes:
            self.assertEqual(route["points"][0],{"x":0,"y":-MAP["core_z"]})
            self.assertEqual(route["points"][-1],{"x":0,"y":MAP["core_z"]})
            self.assertEqual(route["points"],[{"x":p["x"],"y":-p["y"]} for p in reversed(route["points"])])
        self.assertEqual([r["lane"] for r in routes],[-18,0,18])

    def test_three_towers_per_lane_per_team_with_clear_wave_center(self):
        towers=MAP["towers"]
        self.assertEqual(len(towers),18)
        for team in (0,1):
            for r in range(3):
                lane=[t for t in towers if t["team"]==team and t["route"]==r]
                self.assertEqual(sorted(t["tier"] for t in lane),[0,1,2])
                for t in lane:
                    self.assertGreater(dist_to_path(t["pos"],MAP["routes"][r]["points"]),t["radius"]+.45)
                    mirror=next(k for k in towers if k["team"]!=team and k["route"]==r and k["tier"]==t["tier"])
                    self.assertEqual(mirror["pos"],[t["pos"][0],-t["pos"][1]])

    def test_obstacles_do_not_block_any_wave_path(self):
        for o in MAP["obstacles"]:
            for route in MAP["routes"]:
                self.assertGreater(dist_to_path(o["pos"],route["points"]),o["radius"]+.45)
        for o in MAP["stones"]+[MAP["strazh"]]:
            for route in MAP["routes"]:
                self.assertGreater(dist_to_path(o["pos"],route["points"]),o["radius"]+.45)

    def test_camp_rewards_and_jungle_obstacles_are_team_reflective(self):
        for obj in MAP["stones"]:
            self.assertTrue(any(x["pos"]==[obj["pos"][0],-obj["pos"][1]] and x["kind"]==obj["kind"] for x in MAP["stones"]))
        for obj in MAP["obstacles"]:
            self.assertTrue(any(x["pos"]==[obj["pos"][0],-obj["pos"][1]] and x["radius"]==obj["radius"] for x in MAP["obstacles"]))
        self.assertEqual(len(MAP["side_camps"]["sites"]),8)
        self.assertEqual(len(MAP["brushes"]),16)

    def test_each_jungle_quadrant_has_buff_and_minor_camp(self):
        sites=MAP["side_camps"]["sites"]
        for x_sign in (-1,1):
            for z_sign in (-1,1):
                zone=[c for c in sites if c["center"][0]*x_sign>0 and c["center"][1]*z_sign>0]
                self.assertEqual(len(zone),2)
                self.assertEqual(sum(c["reward"]=="minor" for c in zone),1)
                for c in zone:
                    self.assertTrue(any(x["center"]==[c["center"][0],-c["center"][1]] and x["reward"]==c["reward"] for x in sites))
                    for member in c["members"]:
                        for route in MAP["routes"]:
                            self.assertGreater(dist_to_path(member,route["points"]),route["width"]/2+.48)
                        for obstacle in MAP["obstacles"]+MAP["stones"]+[MAP["strazh"]]:
                            self.assertGreater(math.dist(member,obstacle["pos"]),obstacle["radius"]+.48)

if __name__=="__main__":
    unittest.main()
