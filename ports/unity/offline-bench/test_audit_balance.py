import unittest

from audit_balance import ROLES, diagnostics, parse, report
from test_audit_paired import leg


def fixture():
    # Gold, then simultaneous Mid and Gold in the return leg.
    rows, lines = [], []
    for side in (0, 1):
        rows.append(dict(leg(14321, side, side), first_tower_s="360.03", towers="2",
                         spirits="0", guardian_kills="0"))
        key = f"seed=14321 leg={side}"
        lines.append(f"SIDE_AUDIT {key} first={2 if side else 0} spirit=-1 s0=0 s1=0 b0=0 b1=0")
        for team in (0, 1):
            for role in ROLES:
                lines.append(f"ROLE_AUDIT {key} picker=1 inverted=0 team={team} role={role} "
                             f"gold106={500+team} farm_skill_tick=0 navigation_stall_ticks=4")
            for route in range(3):
                kill = (team, route) == (0, 2) or (side, team, route) == (1, 1, 1)
                result = ("first_tick=10801 source=creep actor=95 hero_hp=500 creep_hp=1500" if kill
                          else "first_tick=0 source=none actor=0 hero_hp=0 creep_hp=0")
                lines.append(f"SIEGE_AUDIT {key} team={team} route={route} {result} "
                             "hero_shield=50 creep_shield=450 shield_gold=5 pressure_ticks=3 "
                             "undefended_ticks=2 roam_ticks=0 jungle_tick=0 wave_tick=100")
    return rows, lines


class BalanceTests(unittest.TestCase):
    def test_simultaneous_is_one_event(self):
        rows, lines = fixture()
        result = report(parse(lines[::-1], rows, 1, 0))
        self.assertEqual(result["matches"], 2)
        self.assertEqual(result["first_tower"]["simultaneous"], 1)
        self.assertEqual(result["lanes"]["Gold"]["blue"], 1)
        self.assertEqual(result["lanes"]["multiple"]["simultaneous"], 1)
        self.assertEqual(result["jungle_gold106_red_minus_blue"], 1)

    def test_siege_means_include_surviving_towers(self):
        rows, lines = fixture()
        details = diagnostics(parse(lines, rows, 1, 0))
        red_mid = details["red"]["lanes"]["Mid"]
        self.assertEqual(red_mid["mean"]["hero_hp"], 250)
        self.assertEqual(red_mid["destroyed_on_first_tick_by"], {"creep": 1})
        self.assertEqual(details["blue"]["lanes"]["Gold"]["destroyed_on_first_tick_by"], {"creep": 2})
        self.assertEqual(details["blue"]["roles"]["Jungle"]["mean_stall_ticks"], 4)

    def test_reject_broken_records(self):
        rows, lines = fixture()
        for bad in (lines[1:], lines[:-1], lines + lines[-1:], lines + lines[1:2], lines[:1] + lines[2:]):
            with self.assertRaises(ValueError):
                parse(bad, rows, 1, 0)
        for before, after in (("actor=95", "actor=0"), ("first=2", "first=1"),
                              ("first_tick=10801", "first_tick=10802"), ("gold106=500", "gold106=-1"),
                              ("hero_hp=500", "hero_hp=nan"), ("shield_gold=5 ", "shield_gold=6 "),
                              ("inverted=0", "inverted=1"), ("picker=1", "picker=0"),
                              ("undefended_ticks=2", "undefended_ticks=4"), ("wave_tick=100", "wave_tick=10802"),
                              ("pressure_ticks=3", "pressure_ticks=10802"),
                              ("navigation_stall_ticks=4", "navigation_stall_ticks=999999"),
                              ("role=Jungle gold106=500 farm_skill_tick=0", "role=Jungle gold106=500 farm_skill_tick=1")):
            with self.subTest(before=before), self.assertRaises(ValueError):
                parse([line.replace(before, after) for line in lines], rows, 1, 0)
