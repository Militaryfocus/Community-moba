import unittest

from touch_analyze import analyze, HEADER


class Touch(unittest.TestCase):
    def setUp(self):
        self.head = "rules=3 version=test targetFps=60\nactiveTicksToWarm=36000 returns=10\n"+HEADER+"\n"

    def test_exact_and_unsupported(self):
        sample = "".join(f"0,0,1,60,{i},{i},{i},{i+1},5,{i},{i+5}\n" for i in range(1, 101))
        result = analyze(self.head+sample+"1,1,2,45,91,9,92,10,5,7,12\nageMs,tick\n")
        self.assertTrue(result["ten_resumptions_observed"])
        groups = result["measurements"]
        self.assertEqual(groups["initial_movement"]["confirmed_p95_ms"], 100)
        self.assertTrue(groups["initial_movement"]["within_budget"])
        self.assertIsNone(groups["warm_roll"]["within_budget"])
        self.assertIsNone(groups["warm_cancel"]["confirmed_p95_ms"])
        self.assertIsNone(analyze(self.head+sample.replace("0,0,1,60,", "0,0,1,45,"))["measurements"]["initial_movement"]["within_budget"])

    def test_unmatched_and_partial(self):
        group = analyze(self.head+"1,2,3,30,4,0,5,1,,2,\n1,2,4,30,6,2,,,10,,\n")["measurements"]["warm_cancel"]
        self.assertEqual(group["unknown_native"], 1)
        self.assertEqual(group["unconfirmed"], 1)
        self.assertIsNone(group["within_budget"])

    def test_reject_inconsistent(self):
        for row in ["0,1,1,60,8,2,9,2,5,6,11", "1,0,1,60,5,1,6,2,3,0,1", "0,0,1,60,1,0,2,1,0,3,nan"]:
            with self.assertRaises(ValueError):
                analyze(self.head+row)
