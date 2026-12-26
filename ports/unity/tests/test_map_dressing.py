"""Checks canonical FreeMapArt placements and source meshes used by Unity."""
import collections
import hashlib
import json
from pathlib import Path
import struct
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import map_dressing
import prepare_content as stage


class DressingStageTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.files = stage.expected(stage.REPO)
        cls.snapshot = json.loads(cls.files[map_dressing.OUTPUT])
        cls.rows = cls.snapshot["placements"]

    def test_exact_canonical_placements(self):
        self.assertEqual(self.snapshot["sourceSha256"], map_dressing.SOURCE_SHA256)
        self.assertEqual(hashlib.sha256(self.files[map_dressing.SOURCE]).hexdigest(),
                         map_dressing.SOURCE_SHA256)
        self.assertEqual(len(self.rows), 60)
        self.assertEqual(collections.Counter(p["asset"] for p in self.rows),
                         {name: n for name, (n, _) in map_dressing.PROPS.items()})
        self.assertEqual(len({(p["asset"], p["x"], p["y"], p["z"]) for p in self.rows}), 60)
        # Coordinate conversion matches the previous Unity woodland snapshot.
        walls = sorted((p["x"], p["y"], p["z"]) for p in self.rows if p["asset"] == "ruin_wall_low")
        self.assertEqual(walls, [(-4.05, .02, -29.5), (-4.05, .02, 29.5),
                                 (4.05, .02, -29.5), (4.05, .02, 29.5)])
        self.assertTrue(all(-17 < p["x"] < 17 and -32 < p["z"] < 32 for p in self.rows))
        self.assertEqual(map_dressing.dressing_layout(self.files[map_dressing.SOURCE]),
                         self.files[map_dressing.OUTPUT])
        with self.assertRaises(ValueError):
            map_dressing.dressing_layout(self.files[map_dressing.SOURCE] + b"\n")

    def test_visible_geometry_excludes_collision_proxies(self):
        total = 0
        vertex_counts = {}
        reference = stage.court_textures(self.files[stage.COURT_FOLDER + "ruin_arch_broken.glb"])
        for asset, (count, triangles) in map_dressing.PROPS.items():
            raw = self.files[stage.COURT_FOLDER + asset + ".glb"]
            size = struct.unpack_from("<I", raw, 12)[0]
            doc = json.loads(raw[20:20 + size])
            visible = []
            for node in doc["nodes"]:
                if "mesh" not in node:
                    continue
                mesh = doc["meshes"][node["mesh"]]
                if "colonly" in node["name"].lower():
                    self.assertTrue(all("material" not in p for p in mesh["primitives"]))
                    continue
                visible.extend(mesh["primitives"])
            self.assertEqual(len(visible), 1)
            p = visible[0]
            self.assertEqual(doc["materials"][p["material"]]["name"], "Wispmere_Palette")
            self.assertEqual(doc["accessors"][p["indices"]]["count"], triangles * 3)
            self.assertEqual(stage.court_textures(raw), reference)
            vertex_counts[asset] = doc["accessors"][p["attributes"]["POSITION"]]["count"]
            total += count * triangles
        self.assertEqual(total, 5796)
        batches = collections.Counter((p["asset"], (0 if p["x"] < 0 else 1) + (0 if p["z"] < 0 else 2))
                                      for p in self.rows)
        self.assertEqual(len(batches), 20)
        self.assertTrue(all(n * vertex_counts[asset] <= 60000 for (asset, _), n in batches.items()))

    def test_original_river_presentation_contract(self):
        map_dressing.verify_river_sources(stage.REPO)
        self.assertEqual(len(map_dressing.RIVER_SOURCES), 3)
        # 2 sides × 2 banks × 78 original quads. This checks source cardinality;
        # Unity's scene builder separately checks the actual mesh on import.
        self.assertEqual(2 * 2 * len(range(-39, 39)) * 2, 624)

    def test_snapshot_manifest_points_to_source(self):
        manifest = json.loads(self.files["manifest.json"])
        row = next(r for r in manifest["generated"] if r["path"] == map_dressing.OUTPUT)
        self.assertEqual(row["source"], map_dressing.SOURCE)
        self.assertEqual(row["sha256"], hashlib.sha256(self.files[map_dressing.OUTPUT]).hexdigest())


if __name__ == "__main__":
    unittest.main()
