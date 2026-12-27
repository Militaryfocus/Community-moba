"""Contract checks for the approved three-lane layout and shared render data."""
import json
import math
import re
import struct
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
        self.assertEqual(MAP["half_width"], MAP["half_length"])
        self.assertGreater(MAP["core_x"], 0)
        for i, route in enumerate(routes):
            self.assertEqual(route["points"][0],{"x":-MAP["core_x"],"y":-MAP["core_z"]})
            self.assertEqual(route["points"][-1],{"x":MAP["core_x"],"y":MAP["core_z"]})
            self.assertEqual(route["points"],[{"x":-p["x"],"y":-p["y"]} for p in reversed(routes[2-i]["points"])])
            length=sum(math.dist(tuple(a.values()),tuple(b.values())) for a,b in zip(route["points"],route["points"][1:]))
            self.assertTrue((83 < length < 85) if i==1 else (109 < length < 112))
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
                    self.assertEqual(mirror["pos"],[-t["pos"][1],-t["pos"][0]])

    def test_camp_stone_visual_footprint_matches_collision(self):
        editor = (ROOT / "ports/unity/Assets/Rubezh/Editor/SkirmishJadeSanctuaries.cs").read_text()
        self.assertIn('CutJadeShrine(mesh,at,s.radius,s.kind=="heal")',editor)
        self.assertIn('Mathf.Abs(Mathf.Sqrt(extent)-s.radius)>.0001f',editor)
        self.assertCountEqual([v["kind"] for v in MAP["stones"]], ["speed","speed","heal","heal"])

    def test_archived_shrine_meshes_stay_normalized(self):
        bound=1.0
        for model in ("shrine_purple", "shrine_orange"):
            data=(ROOT/f"ports/unity/Art/Map/Architecture/{model}.glb").read_bytes()
            count = struct.unpack_from("<I", data, 12)[0]
            gltf = json.loads(data[20:20+count])
            binary = data[28+count:]
            radius = 0.0
            for node in gltf["nodes"]:
                if "mesh" not in node:
                    continue
                self.assertFalse(any(k in node for k in ("matrix","translation","rotation","scale")))
                for primitive in gltf["meshes"][node["mesh"]]["primitives"]:
                    accessor = gltf["accessors"][primitive["attributes"]["POSITION"]]
                    view = gltf["bufferViews"][accessor["bufferView"]]
                    self.assertEqual(accessor["componentType"],5126)
                    start = view.get("byteOffset",0)+accessor.get("byteOffset",0)
                    for i in range(accessor["count"]):
                        x, _, z = struct.unpack_from("<fff",binary,start+i*view.get("byteStride",12))
                        radius = max(radius,math.hypot(x,z))
            self.assertAlmostEqual(radius,bound,places=5)
            self.assertLessEqual(radius,bound+.00001)
            for stone in MAP["stones"]:
                self.assertLessEqual(radius*stone["radius"]/bound,stone["radius"]+.00001)

    def test_archived_tree_solids_and_guardian_rest_fit_authored_collision(self):
        # Rest mesh positions, not an assertion about animated attack limbs
        # or visual foliage. Solid tree wood is wholly inside island body.
        def max_radius(path):
            data = path.read_bytes()
            count = struct.unpack_from("<I", data, 12)[0]
            gltf = json.loads(data[20:20+count])
            binary = data[28+count:]
            radius = 0.0
            for mesh in gltf["meshes"]:
                for primitive in mesh["primitives"]:
                    accessor = gltf["accessors"][primitive["attributes"]["POSITION"]]
                    view = gltf["bufferViews"][accessor["bufferView"]]
                    self.assertEqual(accessor["componentType"], 5126)
                    start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
                    for i in range(accessor["count"]):
                        x, _, z = struct.unpack_from("<fff", binary, start+i*view.get("byteStride",12))
                        radius = max(radius, math.hypot(x, z))
            return radius

        assets = ROOT / "prototypes/ratibor_sandbox/assets"
        # The archived GLBs were authored for islands of 1.55 m and
        # 1.80 m. They are not instantiated on Jade Rift's smaller rocks.
        smallest_archived_island = 1.55
        for species in ("oak_near", "pine_near", "amber_near"):
            self.assertLess(max_radius(assets / f"rubezh_forest/{species}_wood.glb")*.72,
                            smallest_archived_island)
        for species in ("oak","amber"):
            self.assertLess(max_radius(ROOT/f"ports/unity/Art/Map/Foliage/arena_{species}_wood.glb")*.72,
                            smallest_archived_island)
        self.assertLess(max_radius(assets / "rubezh_v2/guardian_sculpt.glb"), MAP["strazh"]["radius"])

    def test_live_rock_envelopes_use_each_obstacles_radius(self):
        editor = (ROOT / "ports/unity/Assets/Rubezh/Editor/SkirmishJadeWilds.cs").read_text()
        self.assertIn("float r = obstacle.radius;", editor)
        self.assertIn("for (int j = first; j < mesh.Points.Count; j++)", editor)
        self.assertNotIn("_wood.glb", editor)
        self.assertIn(".Wall(at, dir, r,", editor)
        self.assertIn("d.x*d.x + d.z*d.z > r*r + .0001f", editor)
        self.assertIn("Jade rock exceeds collision envelope.", editor)

    def test_obstacle_policy_is_explicit_and_independent(self):
        required = {"blocks_movement", "blocks_vision", "blocks_projectile",
                    "allows_dash", "allows_teleport", "allows_flight", "is_destructible", "is_decorative"}
        groups = [MAP["towers"], MAP["stones"], MAP["obstacles"], [MAP["strazh"]]]
        for group in groups:
            for body in group:
                rule = body["rules"]
                self.assertEqual(set(rule), required)
                self.assertTrue(all(type(v) is bool for v in rule.values()))
                self.assertTrue(rule["blocks_movement"])
                self.assertEqual(rule["blocks_vision"],group is groups[2])
                self.assertFalse(rule["blocks_projectile"])
                self.assertFalse(rule["is_decorative"])
                self.assertEqual(rule["is_destructible"], group is groups[0] or group is groups[3])
                self.assertEqual(rule["allows_dash"], group is groups[2])
                self.assertEqual(rule["allows_teleport"], group is groups[2])
                self.assertEqual(rule["allows_flight"], group is groups[2])
        core = MAP["core_obstacle_rules"]
        self.assertEqual(set(core), required)
        self.assertTrue(core["blocks_movement"])
        self.assertFalse(any(v for k,v in core.items() if k != "blocks_movement"))

    def test_continuous_walls_and_clear_paths(self):
        self.assertEqual([r["width"] for r in MAP["routes"]],[7.6,8.6,7.6])
        self.assertTrue(all(3.65<=p["width"]<=4.4 for p in MAP["side_paths"]))
        paths=[(r["width"],r["points"]) for r in MAP["routes"]]
        paths.extend((p["width"],[dict(x=x,y=y) for x,y in p["points"]]) for p in MAP["side_paths"])
        remaining=list(MAP["obstacles"])
        groups=[]
        while remaining:
            connected=[remaining.pop()]
            for stone in connected:
                for width,path in paths:
                    self.assertGreater(dist_to_path(stone["pos"],path),stone["radius"]+width/2)
                for other in remaining[:]:
                    if math.dist(stone["pos"],other["pos"])<=stone["radius"]+other["radius"]:
                        connected.append(other)
                        remaining.remove(other)
            groups.append(len(connected))
        self.assertEqual(groups,[3]*16)
        for camp in MAP["side_camps"]["sites"]:
            self.assertLess(max(map(abs,camp["center"])),MAP["side_camps"]["jungle_extent"])

    def test_obstacles_do_not_block_any_wave_path(self):
        for o in MAP["obstacles"]:
            for route in MAP["routes"]:
                self.assertGreater(dist_to_path(o["pos"],route["points"]),o["radius"]+.45)
        for o in MAP["stones"]+[MAP["strazh"]]:
            for route in MAP["routes"]:
                self.assertGreater(dist_to_path(o["pos"],route["points"]),o["radius"]+.45)

    def test_camp_rewards_and_jungle_obstacles_are_team_reflective(self):
        for obj in MAP["stones"]:
            self.assertTrue(any(x["pos"]==[-obj["pos"][1],-obj["pos"][0]] and x["kind"]==obj["kind"] for x in MAP["stones"]))
        for obj in MAP["obstacles"]:
            self.assertTrue(any(x["pos"]==[-obj["pos"][1],-obj["pos"][0]] and x["radius"]==obj["radius"] for x in MAP["obstacles"]))
        self.assertEqual(len(MAP["side_camps"]["sites"]),8)
        self.assertEqual(len(MAP["brushes"]),20)

    def test_camera_config_finite_projection_parameters(self):
        camera=MAP["camera"]
        for key in ("follow_half_life_sec","return_half_life_sec","aim_half_life_sec",
                    "teleport_snap_dist","height","back","look_down","look_forward"):
            self.assertTrue(math.isfinite(camera[key]) and camera[key]>0)
        for key in ("follow_forward","aim_max_offset"):
            self.assertTrue(math.isfinite(camera[key]) and 0<=camera[key]<MAP["half_width"])

    def test_brush_group_identifiers_are_unambiguous(self):
        zones=MAP["brushes"]
        self.assertEqual(len({b["group"] for b in zones}),len(zones))
        self.assertTrue(all(isinstance(b["group"],int) and b["group"]>0 for b in zones))
        for i,b in enumerate(zones):
            for other in zones[i+1:]:
                self.assertGreater(math.dist(b["pos"],other["pos"]),max(b["radii"])+max(other["radii"]))

    def test_each_jungle_sector_has_buff_and_minor_camp(self):
        sites=MAP["side_camps"]["sites"]
        for x_sign in (-1,1):
            for z_sign in (-1,1):
                zone=[c for c in sites if (c["center"][0]-c["center"][1])*x_sign>0 and (c["center"][0]+c["center"][1])*z_sign>0]
                self.assertEqual(len(zone),2)
                self.assertEqual(sum(c["reward"] in ("small","special") for c in zone),1)
                for c in zone:
                    self.assertTrue(any(x["center"]==[-c["center"][1],-c["center"][0]] and x["reward"]==c["reward"] for x in sites))
                    for member in c["members"]:
                        for route in MAP["routes"]:
                            self.assertGreater(dist_to_path(member,route["points"]),route["width"]/2+.48)
                        for obstacle in MAP["obstacles"]+MAP["stones"]+[MAP["strazh"]]:
                            self.assertGreater(math.dist(member,obstacle["pos"]),obstacle["radius"]+.48)

    def test_clear_spawns_and_brushes(self):
        c = MAP["core_x"], MAP["core_z"]
        s = MAP["hero_spawn_x"], MAP["hero_spawn_z"]
        d = math.hypot(*s)
        cross = s[1]/d, -s[0]/d
        bodies = MAP["towers"] + MAP["obstacles"] + MAP["stones"] + [MAP["strazh"]]
        for sign in (-1, 1):
            core=tuple(sign*x for x in c)
            for slot in range(-2,3):
                pos=tuple(sign*s[i]+cross[i]*slot*MAP["hero_spawn_spacing"] for i in range(2))
                self.assertLess(math.dist(core,pos),MAP["fountain_radius"])
                self.assertGreater(math.dist(core,pos),MAP["core_radius"]+.6)
                for obj in bodies:
                    self.assertGreater(math.dist(pos,obj["pos"]),obj["radius"]+.6)
        for b in MAP["brushes"]:
            for o in bodies:
                self.assertGreater(math.dist(b["pos"],o["pos"]),max(b["radii"])+o["radius"])
            self.assertTrue(any(x["pos"]==[-b["pos"][1],-b["pos"][0]] and x["radii"]==b["radii"][::-1] for x in MAP["brushes"]))
        for o in bodies:
            self.assertLess(abs(o["pos"][0])+o["radius"],MAP["half_width"])
            self.assertLess(abs(o["pos"][1])+o["radius"],MAP["half_length"])

    def test_neutral_courts_equidistant_from_bases(self):
        c = MAP["core_x"], MAP["core_z"]
        pos = MAP["strazh"]["pos"]
        self.assertAlmostEqual(math.dist(c,pos),math.dist(tuple(-x for x in c),pos))
        # A fair centroid can hide an advantage on the first spawn.
        sites = MAP["spirit_sites"]
        self.assertEqual(len(sites), 2)
        self.assertNotEqual(sites[0], sites[1])
        for site in sites:
            for base in (c, (MAP["hero_spawn_x"], MAP["hero_spawn_z"])):
                self.assertAlmostEqual(math.dist(base, site), math.dist(tuple(-x for x in base), site))
        spirit = [sum(p[i] for p in MAP["spirit_sites"])/2 for i in range(2)]
        self.assertAlmostEqual(math.dist(c,spirit),math.dist(tuple(-x for x in c),spirit))
        self.assertEqual(spirit,[-x for x in MAP["strazh"]["pos"]])

if __name__=="__main__":
    unittest.main()
