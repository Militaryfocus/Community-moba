import unittest
from audit_paired import summarize, summarize_matchup, side_events

A = "a|b|c|d|e"
B = "a|f|c|g|h"


def leg(seed, swap, winner, timeout=0):
    return {"seed": str(seed), "pair_leg": str(swap), "winner": str(winner),
            "timeout": str(timeout), "duration_s": "720.25",
            "blue_roster": B if swap else A, "red_roster": A if swap else B}


class PairAuditTest(unittest.TestCase):
    def test_objectives_join_by_leg_and_conserve_all_kills(self):
        rows = [dict(leg(1, i, 0), towers="2", spirits=str(i), guardian_kills="1") for i in (0, 1)]
        a = "SIDE_AUDIT seed=1 leg=0 first=2 spirit=-1 s0=0 s1=0 b0=1 b1=0"
        b = "SIDE_AUDIT seed=1 leg=1 first=0 spirit=1 s0=0 s1=1 b0=0 b1=1"
        result = side_events(rows, [["TOWER_AUDIT other", b], [a]])
        self.assertEqual(result["first_tower"], {"simultaneous":1, "blue":1, "red":0, "absent":0})
        self.assertEqual(result["first_spirit"], {"blue":0, "red":1, "absent":1})
        self.assertEqual(result["all_lords"], {"blue":1, "red":1})
        for bad in ([a], [b,b], [a,b,a], [a,b.replace("s1=1","s1=2")],
                    [a,b.replace("spirit=1","spirit=0")], [b,a.replace("b1=0","b1=1")]):
            with self.assertRaises(ValueError):
                side_events(rows, [bad])

    def test_roster_and_side_are_distinguished(self):
        r = summarize([leg(1, 0, 0), leg(1, 1, 1), leg(2, 0, 1), leg(2, 1, 1)])
        self.assertEqual(r["pair_outcomes"], {"same_roster_won_both": 1, "red_won_both": 1})
        self.assertEqual(r["blue_core_wins"], 1)
        self.assertEqual(r["red_core_wins"], 3)
        self.assertNotIn("a", r["hero_associations_non_mirror_only"])
        self.assertEqual(r["hero_associations_non_mirror_only"]["b"], {"games": 4, "won": 3})

    def test_timeout_not_core_victory(self):
        r = summarize([leg(1, 0, 0, 1), leg(1, 1, 1)])
        self.assertEqual(r["core_wins"], 1)
        self.assertEqual(r["timeouts"], 1)
        self.assertEqual(r["pair_outcomes"], {"timeout_pair": 1})

    def test_reject_incomplete_or_wrong_swap(self):
        with self.assertRaises(ValueError):
            summarize([leg(1, 0, 0)])
        bad = leg(1, 1, 1)
        bad["blue_roster"] = A
        with self.assertRaises(ValueError):
            summarize([leg(1, 0, 0), bad])

    def test_controlled_matchup_rejects_multiple_changes(self):
        with self.assertRaises(ValueError):
            summarize_matchup([leg(1, 0, 0), leg(1, 1, 1)], "b", "f")

    def test_controlled_matchup_pairs_and_timeout(self):
        def controlled(seed, swap, winner, timeout=0):
            r = leg(seed, swap, winner, timeout)
            r["blue_roster"] = "a|f|c|d|e" if swap else A
            r["red_roster"] = A if swap else "a|f|c|d|e"
            return r
        rows = [controlled(1,0,0),controlled(1,1,1),
                controlled(2,0,0),controlled(2,1,0),
                controlled(3,0,0,1),controlled(3,1,1)]
        r = summarize_matchup(rows,"b","f")
        self.assertEqual(r["variant_wins"], {"b":4,"f":1})
        self.assertEqual(r["paired_outcomes"], {"b_won_both":1,"split":1,"timeout_pair":1})
        self.assertEqual(r["decisive_pairs"],1)
        self.assertEqual(r["paired_sign_test_two_sided_p"],1.0)


if __name__ == "__main__":
    unittest.main()
