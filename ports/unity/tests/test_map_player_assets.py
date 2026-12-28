"""Both APK layouts must resolve mesh, material and texture references."""
import io
from pathlib import Path
import sys
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verify_ground_apk import load_player_assets


class PlayerAssets(unittest.TestCase):
    def load(self, files):
        self.seen = {}
        with zipfile.ZipFile(io.BytesIO(), "w") as archive:
            for filename in files:
                archive.writestr("assets/bin/Data/" + filename, filename.encode())
            return load_player_assets(self, archive)

    def load_file(self, data, name):
        self.assertNotIn(name, self.seen)
        self.seen[name] = data

    base = ("level0", "sharedassets0.assets", "globalgamemanagers.assets")

    def test_direct_entry(self):
        self.assertEqual(self.load(self.base), "level0")
        self.assertCountEqual(self.seen, self.base)

    def test_startup_then_arena(self):
        self.assertEqual(self.load(self.base + ("level1", "sharedassets1.assets.split1",
                                                 "sharedassets1.assets.split0")), "level1")
        self.assertCountEqual(self.seen, self.base + ("level1", "sharedassets1.assets"))
        self.assertEqual(self.seen["sharedassets1.assets"],
                         b"sharedassets1.assets.split0sharedassets1.assets.split1")

    def test_incomplete_arena_must_not_fall_back_to_startup(self):
        for extra in (("level1",), ("sharedassets1.assets",),
                      ("level1", "sharedassets1.assets.split1")):
            with self.subTest(extra=extra), self.assertRaises(ValueError):
                self.load(self.base + extra)
