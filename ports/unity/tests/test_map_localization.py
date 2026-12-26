"""Regression for a fail-closed stage after new camp/position translations."""
import csv
from pathlib import Path
import sys
import tempfile
import unittest

PORT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PORT))
from prepare_content import (TEXT_HEADER, LOBBY_KEYS, OBJECTIVE_KEYS,
                             OBJECTIVE_PLACEHOLDERS, validate_keyed_texts)


class LocalizationContract(unittest.TestCase):
    def setUp(self):
        self.map_dir = PORT / "Art" / "Map"

    def test_real_objective_and_position_keys(self):
        validate_keyed_texts(self.map_dir / "guardian_objectives.csv", OBJECTIVE_KEYS,
                             "objective texts", OBJECTIVE_PLACEHOLDERS)
        validate_keyed_texts(self.map_dir / "lobby.csv", LOBBY_KEYS, "lobby texts")
        self.assertIn("UNITY_CAMP_MINOR", OBJECTIVE_KEYS)
        self.assertEqual({key for key in LOBBY_KEYS if key.startswith("UNITY_POSITION_")},
                         {"UNITY_POSITION_" + role for role in ("EXP", "GOLD", "MID", "JUNGLE", "ROAM")})

    def test_reject_duplicate_missing_unknown_or_blank_locale(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "locale.csv"
            good = [[key, "ok", "ok", "ok", "ok", "ok"] for key in sorted(LOBBY_KEYS)]
            for bad in (good[:-1], [*good[:-1], good[0]],
                        [*good[:-1], ["UNKNOWN", "ok", "ok", "ok", "ok", "ok"]],
                        [*good[:-1], [good[-1][0], "ok", "ok", " ", "ok", "ok"]]):
                with self.subTest(bad=bad[-1]):
                    with path.open("w", encoding="utf-8", newline="") as stream:
                        csv.writer(stream).writerows([TEXT_HEADER, *bad])
                    with self.assertRaises(ValueError):
                        validate_keyed_texts(path, LOBBY_KEYS, "lobby texts")

    def test_reject_missing_placeholder_in_one_locale(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "objective.csv"
            rows = [[key, *["{0}" if key in OBJECTIVE_PLACEHOLDERS else "ok"] * 5]
                    for key in sorted(OBJECTIVE_KEYS)]
            next(row for row in rows if row[0] == "UNITY_GUARDIAN_CHOOSE")[4] = "missing"
            with path.open("w", encoding="utf-8", newline="") as stream:
                csv.writer(stream).writerows([TEXT_HEADER, *rows])
            with self.assertRaises(ValueError):
                validate_keyed_texts(path, OBJECTIVE_KEYS, "objective texts", OBJECTIVE_PLACEHOLDERS)


if __name__ == "__main__":
    unittest.main()
