"""Reject inconsistent growth and training reports before building a player."""
import json
from pathlib import Path
import sys
import unittest

UNITY = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(UNITY))
import prepare_content as stage


class HeroProfileTests(unittest.TestCase):
    def setUp(self):
        balance = stage.REPO / "data/balance"
        self.ids = json.loads((balance / "heroes.json").read_text(encoding="utf-8"))["order"]
        self.progression = json.loads((balance / "progression.json").read_text(encoding="utf-8"))
        self.growth = self.progression["hero_growth"]
        self.trials = json.loads((UNITY / "skill-lab/results.json").read_text(encoding="utf-8"))["heroes"]

    def validate(self):
        stage.validate_hero_profiles(self.ids, self.progression, self.trials)

    def test_records_are_keyed_by_hero(self):
        self.trials.reverse()
        self.growth.reverse()
        self.validate()
        for records in (self.trials, self.growth):
            original = records[0]["id"]
            records[0]["id"] = records[1]["id"]
            with self.assertRaises(ValueError):
                self.validate()
            records[0]["id"] = original

    def test_invalid_growth(self):
        for key, value in (("armor", -1), ("attack_per_level_frac", True),
                           ("hp_per_level_frac", float("nan")), ("magic_resist_per_level", 30)):
            original = self.growth[0][key]
            self.growth[0][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.validate()
            self.growth[0][key] = original

    def test_malformed_measurements(self):
        hero = self.trials[0]
        skill = hero["skills"][0]
        for record, key, value in ((hero, "success", -1), (skill, "slot", 2),
                                   (skill, "shield", float("inf")), (skill, "controlTicks", -1),
                                   (skill, "angleSuccess", 17), (skill, "attempts", 0)):
            original = record[key]
            record[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.validate()
            record[key] = original
