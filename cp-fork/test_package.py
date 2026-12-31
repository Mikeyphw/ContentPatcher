import json
import tempfile
import unittest
import zipfile
from pathlib import Path
from package import make_receipt, verify_archive

COMMIT = "0123456789abcdef" * 2 + "01234567"
VERSION = "2.9.1-cp.7.123.g" + COMMIT[:12]
MANIFEST = {"UniqueID": "Pathoschild.ContentPatcher", "EntryDll": "ContentPatcher.dll", "Version": VERSION, "UpdateKeys": ["GitHub:Mikeyphw/ContentPatcher"]}

class PackageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.archive = self.root / "candidate.zip"

    def pack(self, extra=(), manifest=None):
        with zipfile.ZipFile(self.archive, "w") as z:
            z.writestr("Content Patcher/manifest.json", json.dumps(manifest or MANIFEST))
            z.writestr("Content Patcher/ContentPatcher.dll", b"MZtest")
            z.writestr("Content Patcher/i18n/default.json", "{}")
            for name, data in extra:
                z.writestr(name, data)

    def test_receipt_binds_identity_and_runs(self):
        self.pack()
        result = make_receipt(self.root, VERSION, COMMIT, 12, 34)
        self.assertFalse(result["device_qualified"])
        self.assertEqual(result["commit"], COMMIT)
        self.assertEqual(result["qualifications"], {"public": 12, "trusted": 34})
        self.assertEqual(result["sha256"], verify_archive(self.root / result["file"], VERSION))

    def test_refuse_private_assembly_disguised_binary_and_traversal(self):
        for extra in [[("Content Patcher/Stardew Valley.dll", b"MZ")], [("Content Patcher/hidden.json", b"MZ")], [("../oops.txt", b"bad")], [("Content Patcher/I18N/DEFAULT.JSON", "{}")], [("Other/mod.json", "{}")]]:
            with self.subTest(extra=extra):
                self.pack(extra)
                with self.assertRaises(ValueError):
                    verify_archive(self.archive, VERSION)

    def test_refuse_wrong_version_or_update_channel(self):
        for overrides in [{"Version": "2.9.1"}, {"UpdateKeys": ["GitHub:Pathoschild/StardewMods"]}]:
            self.pack(manifest={**MANIFEST, **overrides})
            with self.assertRaises(ValueError):
                verify_archive(self.archive, VERSION)

    def test_refuse_missing_runs_or_wrong_commit(self):
        self.pack()
        with self.assertRaises(ValueError):
            make_receipt(self.root, VERSION, COMMIT, 0, 34)
        with self.assertRaises(ValueError):
            make_receipt(self.root, VERSION, "f"*40, 12, 34)
