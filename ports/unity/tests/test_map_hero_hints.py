"""Cross-check the five localized hold hints against the live roster and Unity formatter."""
import csv
import json
import re
import unittest
from pathlib import Path


UNITY = Path(__file__).resolve().parents[1]
BALANCE = UNITY.parents[1] / "data/balance"


class HeroHints(unittest.TestCase):
    def test_hints(self):
        def read(name):
            return json.loads((BALANCE / f"{name}.json").read_text(encoding="utf-8"))

        skills = [s for hero in read("heroes")["order"] for s in read("hero_" + hero)["skills"]]
        view = (UNITY / "Assets/Rubezh/Preview/SkirmishView.cs").read_text(encoding="utf-8")
        formatter = view.split("private void PrepareSkillHint()", 1)[1].split("private void ShowAimGuide", 1)[0]
        supported = set(re.findall(r'\.Replace\("({\w+})"', formatter))
        with (UNITY / "Art/Map/lobby.csv").open(encoding="utf-8-sig", newline="") as file:
            hints = [row for row in csv.reader(file) if row and row[0].startswith("UNITY_HINT_")]
        self.assertCountEqual([row[0] for row in hints], ["UNITY_HINT_" + s["name_key"] for s in skills])
        self.assertEqual(len(hints), 36)
        used = set()
        for key, *locales in hints:
            with self.subTest(key=key):
                self.assertEqual(len(locales), 5)
                for text in locales:
                    self.assertTrue(text.strip())
                    tokens = re.findall(r"{\w+}", text)
                    used.update(tokens)
                    self.assertCountEqual(tokens, re.findall(r"{\w+}", locales[0]))
                    expanded = re.sub(r"{\w+}", "1.25", text)
                    self.assertNotRegex(expanded, r"[{}\n\r]")
                    self.assertLessEqual(len(expanded), 78)
        self.assertEqual(used, supported)
