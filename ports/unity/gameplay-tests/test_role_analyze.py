"""Small synthetic fixtures for the analyzer only. Never used as match evidence."""
import csv
import json
import tempfile
import unittest
from pathlib import Path

from role_analyze import analyze, validate, MISSING


def fixtures():
    for sample in range(60):
        for side in range(2):
            for variant, name in enumerate(("granit", "tikhon")):
                blue = ["strizh", "iskra", "klin", "gorn", name]
                red = ["veya", "omela", "mgla", "lada", "ratibor"]
                yield dict(pair="granit/tikhon", role="Roam", classes=["tank", "support"],
                           sample=sample, seed=61000+sample, series=sample//30+1, row=sample%12+1,
                           side=side, variant=variant, slot=4+5*side, id=100+side,
                           roster=blue+red if not side else red+blue, hero=name, opponent="ratibor",
                           tick=120, complete=True, live=90, zone=50, income=10+variant,
                           chances=0, captures=0, retreats=1, escaped=1,
                           laneRadius=6, pitRadius=10.5, peaks={"income": {"tick": 61}},
                           audit=dict(BuildingDamage=variant*sample, GuardPrevented=0, ShieldAbsorbed=0,
                                      ControlExtensionTicks=12, LifeSavingShields=0, TimelyShields=0,
                                      AllyWards=0, HealAlly=0, NeutralDamage=0))


class TestRoleAnalysis(unittest.TestCase):
    def test_paired_statistics(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "fixture"
            analyze(fixtures(), path)
            with (path / "paired.csv").open(encoding="utf-8") as src:
                data = list(csv.DictReader(src))
            self.assertEqual(len([r for r in data if r["metric"] == "income"]), 120)
            self.assertEqual({float(r["B-A"]) for r in data if r["metric"] == "income"}, {20})
            self.assertEqual({r["B-A"] for r in data if r["metric"] == "objectives"}, {MISSING})
            with (path / "episodes.jsonl").open(encoding="utf-8") as src:
                logs = [json.loads(line) for line in src]
            income = [r for r in logs if r["metric"] == "income"]
            self.assertEqual(len(income), 20)
            self.assertEqual({r["decile"] for r in income}, set(range(1, 11)))
            self.assertTrue(all("roles-review granit/tikhon" in r["left"]["command"] for r in income))
            self.assertFalse(any(r["metric"] == "objectives" for r in logs))
            self.assertIn("Разные классы", (path / "role-report.md").read_text(encoding="utf-8"))

    def test_data_rejection(self):
        source = list(fixtures())[:4]
        for rows in (source[:3], source + [source[0]], [dict(r, complete=False) for r in source]):
            with self.assertRaises(ValueError):
                validate(rows)
        source[1]["roster"][0] = "unexpected"
        with self.assertRaises(ValueError):
            validate(source)


if __name__ == "__main__":
    unittest.main()
