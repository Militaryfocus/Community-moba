from pathlib import Path
import tempfile
import unittest
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import queue_worker as w

class EvidenceTest(unittest.TestCase):
    def test_exact_qa_result_and_hash_required(self):
        with tempfile.TemporaryDirectory() as temp:
            d = Path(temp)
            source = d / "unity-qa"
            source.mkdir()
            commit = "a" * 40
            checksum = "b" * 64
            result = d / ("result-" + commit[:16] + ".txt")
            log = d / ("log-" + commit[:16] + ".txt")
            apk = source / ("Arena-Rubezha-Unity-Skirmish-QA-" + commit[:12] + ".apk")
            result.write_text("STATE DONE\nACTION build\nEXIT 0\n")
            log.write_text(f"{checksum}  {apk}\nAPK READY: {apk}\n")
            w.confirmed_build(d, source, commit, checksum)
            with self.assertRaises(ValueError):
                w.confirmed_build(d, source, commit, "c" * 64)
            result.write_text("STATE DONE\nACTION build\nEXIT 1\n")
            with self.assertRaises(ValueError):
                w.confirmed_build(d, source, commit, checksum)
            result.write_text("STATE RUNNING\nACTION build\n")
            with self.assertRaises(ValueError):
                w.confirmed_build(d, source, commit, checksum)

    def test_request_only_exact_operation_and_hashes(self):
        self.assertIsNotNone(w.REQUEST.fullmatch("download " + "a" * 40 + " " + "b" * 64 + "\n"))
        self.assertIsNotNone(w.REQUEST.fullmatch("publish " + "a" * 40 + " " + "b" * 64))
        for bad in ("rm -rf /", "download ../../file", "publish " + "a" * 40, "download " + "a" * 40 + " " + "b" * 64 + "; cat /etc/passwd"):
            self.assertIsNone(w.REQUEST.fullmatch(bad))

if __name__ == "__main__":
    unittest.main()
