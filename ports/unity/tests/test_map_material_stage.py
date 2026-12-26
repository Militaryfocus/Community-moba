"""Regression for the real, checked-in CC0 terrain triplets and Unity staging."""
import hashlib
import json
from pathlib import Path
import struct
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import prepare_content as stage


class TerrainMaterialStageTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.files = stage.expected(stage.REPO)
        cls.manifest = json.loads(cls.files["manifest.json"])

    def test_complete_source_triplets(self):
        expected = {
            f"{stage.PBR_SOURCE}{name}_{channel}.webp"
            for name in ("lane", "forest", "pavers", "moss", "wood")
            for channel in ("base", "normal", "orm")
        }
        self.assertEqual(set(stage.PBR_CONVERSIONS), expected)
        self.assertEqual(len(set(stage.PBR_CONVERSIONS.values())), 15)
        self.assertEqual(stage.PBR_CONVERSIONS[stage.TRAIL_WEBP], stage.TRAIL_PNG)
        sources = {row["path"]: row for row in self.manifest["files"]}
        for source in expected:
            with self.subTest(source=source):
                actual = (stage.REPO / source).read_bytes()
                self.assertEqual(self.files[source], actual)
                self.assertEqual(sources[source]["sha256"], hashlib.sha256(actual).hexdigest())

    def test_png_dimensions_and_provenance(self):
        generated = {row["path"]: row for row in self.manifest["generated"]}
        for source, target in stage.PBR_CONVERSIONS.items():
            with self.subTest(target=target):
                data = self.files[target]
                self.assertEqual(data[:8], b"\x89PNG\r\n\x1a\n")
                self.assertEqual(struct.unpack_from(">II", data, 16), (1024, 1024))
                self.assertEqual(generated[target]["source"], source)
                self.assertEqual(generated[target]["sha256"], hashlib.sha256(data).hexdigest())

    def test_map_geometry_and_licensing_unchanged(self):
        for source in (
            "data/balance/map.json",
            stage.WOODLAND,
            stage.CREDITS,
            stage.PBR_SOURCE + "WISPMERE_LICENSE.txt",
            "prototypes/ratibor_sandbox/assets/rubezh_v2/terrain.glb",
        ):
            with self.subTest(source=source):
                self.assertEqual(self.files[source], (stage.REPO / source).read_bytes())


if __name__ == "__main__":
    unittest.main()
