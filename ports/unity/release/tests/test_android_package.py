"""The Android-only C# bridge must have its built-in Unity JNI module."""
import json
from pathlib import Path
import unittest


class AndroidPackageContract(unittest.TestCase):
    def test_jni_module_declared(self):
        unity = Path(__file__).resolve().parents[2]
        modules = json.loads((unity / "Packages" / "manifest.json").read_text())["dependencies"]
        self.assertEqual(modules.get("com.unity.modules.androidjni"), "1.0.0")
