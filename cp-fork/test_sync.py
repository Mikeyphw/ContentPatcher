import unittest
from sync import additive_imports, protected

class MergePolicyTests(unittest.TestCase):
    def test_independent_import_additions(self):
        base="using System;\n\nnamespace Example;\n"
        ours=base.replace("using System;\n","using System;\nusing System.Linq;\n")
        theirs=base.replace("using System;\n","using System;\nusing System.IO;\n")
        self.assertEqual(additive_imports(base,ours,theirs),"using System;\nusing System.Linq;\nusing System.IO;\n\nnamespace Example;\n")
    def test_body_edit_is_refused(self):
        self.assertIsNone(additive_imports("using System;\n\nclass A {}\n","using System;\n\nclass B {}\n","using System;\nusing System.IO;\n\nclass A {}\n"))
    def test_import_removal_is_refused(self):
        self.assertIsNone(additive_imports("using System;\nusing System.IO;\n\nclass A {}\n","using System;\n\nclass A {}\n","using System;\nusing System.IO;\nusing System.Linq;\n\nclass A {}\n"))
    def test_policy_protected_paths(self):
        import json
        from pathlib import Path
        p=json.loads((Path(__file__).parent/"ownership.json").read_text())
        for path in [".github/workflows/build.yml","cp-fork/sync.py","ContentPatcher/ContentPatcher.csproj","Common/Example.cs","Tests.Mods/foo.cs","ContentPatcher/Framework/Performance/A.cs"]:
            self.assertTrue(protected(path,p),path)
        self.assertFalse(protected("ContentPatcher/Framework/PatchLoader.cs",p))

if __name__ == "__main__":
    unittest.main()
