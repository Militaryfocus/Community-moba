import unittest
from audit_paired import summarize

A = "a|b|c|d|e"
B = "a|f|c|g|h"


def leg(seed, swap, winner, timeout=0):
    return {"seed": str(seed), "pair_leg": str(swap), "winner": str(winner),
            "timeout": str(timeout), "duration_s": "720.25",
            "blue_roster": B if swap else A, "red_roster": A if swap else B}


class PairAuditTest(unittest.TestCase):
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


if __name__ == "__main__":
    unittest.main()
