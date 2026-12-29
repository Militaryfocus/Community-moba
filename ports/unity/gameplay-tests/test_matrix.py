"""Boundary fixtures. Never combine these rows with bench measurements."""
import unittest
from analyze import first_towers, score, quantiles, deficit, recovery


class MatrixChecks(unittest.TestCase):
    def test_denominators(self):
        def game(routes):
            return {"first": 90 if routes else -1, "destroyed": [
                {"core":False, "tick":90, "route":r} for r in routes]}
        cases = [[2]]*60+[[1]]*15+[[0]]*15+[[0,2]]*5+[[]]*5
        counts, share, single = first_towers(map(game, cases))
        self.assertEqual((counts["none"],counts["simultaneous"]), (5,5))
        self.assertEqual(share["2"],60/95)
        self.assertEqual(single["2"],60/90)
        self.assertEqual(first_towers([game([])])[1:], ({},{}))

    def test_quantiles_and_recovery(self):
        self.assertEqual(sum(map(score,[0,0,None,1])) / 4, .625)
        self.assertEqual(quantiles([1,8,12,16,30]), {"p10":1,"p50":12,"p90":30,"p95":30})
        self.assertEqual(deficit(9000,10000), "10-20")
        self.assertEqual(deficit(11400,12000), "5-10")
        self.assertEqual(deficit(8000,10000), "20+")
        self.assertEqual(deficit(0,0), "missing")
        rows=[dict(gold=[[9000,9000,10000],[14400,11400,12000]], tick=15000),
              dict(gold=[[9000,9000,10000],[14400,13000,12000]], tick=15000)]
        r=recovery(rows,9000)
        self.assertEqual(r["10-20"], {"n":2, "behind":1, "ahead":1})
