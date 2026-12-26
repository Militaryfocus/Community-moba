"""Test publishing policy and atomic filesystem changes; APK tools are fixtures."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import publish_qa as p


class PublishQA(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.source = self.root / "source"
        self.dest = self.root / "out"
        self.source.mkdir()
        self.dest.mkdir()
        self.token = "0123456789abcdef0123456789abcdef"
        self.channel = self.dest / self.token
        self.channel.mkdir()
        self.commit = "a" * 40
        self.cert = "b" * 64
        self.aapt = self.root / "aapt"
        self.signer = self.root / "apksigner"
        self.tool_meta("100", "0.1.100")
        self.apk = self.source / ("Arena-Rubezha-Unity-Skirmish-QA-" + self.commit[:12] + ".apk")
        self.apk.write_bytes(b"fixture APK")
        self.hash = hashlib.sha256(self.apk.read_bytes()).hexdigest()

    def tearDown(self):
        self.temp.cleanup()

    def tool_meta(self, code, name, package=p.PACKAGE, cert=None):
        self.aapt.write_text("#!/bin/sh\nprintf \"package: name='%s' versionCode='%s' versionName='%s'\\nnative-code: '%s'\\n\"\n" %
                             (package, code, name, "arm64-v8a"))
        self.signer.write_text("#!/bin/sh\necho 'Signer #1 certificate SHA-256 digest: " + (cert or self.cert) + "'\n")
        self.aapt.chmod(0o700)
        self.signer.chmod(0o700)

    def publish(self, **kwargs):
        return p.publish(self.source, self.dest, self.token, self.commit, kwargs.pop("expected_hash", self.hash),
                         self.cert, self.aapt, self.signer, **kwargs)

    def test_atomic_manifest_and_immutable_file(self):
        result = self.publish()
        self.assertEqual(json.loads((self.channel / "manifest.json").read_text()), result)
        self.assertEqual((self.channel / result["apk"]).read_bytes(), self.apk.read_bytes())
        self.assertEqual(self.publish(), result)
        self.assertEqual(result["sha256"], self.hash)
        self.assertEqual(result["packageId"], p.PACKAGE)

    def test_bad_hash_does_not_publish(self):
        with self.assertRaises(ValueError):
            self.publish(expected_hash="c" * 64)
        self.assertEqual(list(self.channel.iterdir()), [])

    def test_wrong_package_or_certificate_rejected(self):
        self.tool_meta("100", "0.1.100", package="ru.moblg.app")
        with self.assertRaises(ValueError):
            self.publish()
        self.tool_meta("100", "0.1.100", cert="d" * 64)
        with self.assertRaises(ValueError):
            self.publish()
        self.assertFalse((self.channel / "manifest.json").exists())

    def test_no_downgrade_or_overwrite(self):
        accepted = self.publish()
        self.tool_meta("99", "0.1.99")
        with self.assertRaises(ValueError):
            self.publish()
        self.tool_meta("100", "0.1.100")
        self.apk.write_bytes(b"changed")
        with self.assertRaises(ValueError):
            self.publish(expected_hash=hashlib.sha256(self.apk.read_bytes()).hexdigest())
        self.assertEqual(json.loads((self.channel / "manifest.json").read_text()), accepted)

    def test_legacy_download_does_not_change_feed(self):
        accepted = self.publish()
        self.tool_meta("1", "0.1")
        legacy = self.publish(download_only=True)
        self.assertEqual(legacy["versionCode"], 1)
        self.assertTrue((self.channel / legacy["apk"]).is_file())
        self.assertEqual(json.loads((self.channel / "manifest.json").read_text()), accepted)

    def test_symlink_source_refused(self):
        other = self.root / "other"
        other.write_bytes(b"fixture APK")
        self.apk.unlink()
        self.apk.symlink_to(other)
        with self.assertRaises(ValueError):
            self.publish()
        self.assertEqual(list(self.channel.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
