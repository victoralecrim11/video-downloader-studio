import importlib.util
import pathlib
import tempfile
import unittest

path = pathlib.Path(__file__).resolve().parents[2] / "scripts/release-license-fingerprint.py"
spec = importlib.util.spec_from_file_location("fingerprint", path)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

class FingerprintTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = pathlib.Path(self.temp.name)
        self.old_root, self.old_policy = module.ROOT, module.POLICY
        module.ROOT = self.root
        module.POLICY = ("example.csproj", "LICENSE")
        self.win = self.root / "windows"
        self.linux = self.root / "linux"
        for directory in (self.win, self.linux):
            directory.mkdir()
            (directory / "inventory.json").write_text("[]")
        (self.root / "example.csproj").write_text("<Version>1.1.1</Version>")
        (self.root / "LICENSE").write_text("Synthetic license evidence")
    def tearDown(self):
        module.ROOT, module.POLICY = self.old_root, self.old_policy
        self.temp.cleanup()
    def value(self):
        return module.fingerprint(self.win, self.linux)
    def test_patch_does_not_require_new_approval(self):
        before = self.value()
        (self.root / "example.csproj").write_text("<Version>1.1.2</Version>")
        self.assertEqual(before, self.value())
    def test_dependency_change_requires_review(self):
        before = self.value()
        (self.linux / "inventory.json").write_text('[{"version":"2"}]')
        self.assertNotEqual(before, self.value())
    def test_notice_change_requires_review(self):
        before = self.value()
        (self.root / "LICENSE").write_text("Changed notice")
        self.assertNotEqual(before, self.value())
    def runtime(self, version, notice="MIT notice", package="microsoft.netcore.app.runtime.win-x64", license="MIT"):
        import json, shutil
        shutil.rmtree(self.win)
        self.win.mkdir()
        folder = self.win / package / version
        folder.mkdir(parents=True)
        (folder / "LICENSE.TXT").write_text("MIT License")
        (folder / "THIRD-PARTY-NOTICES.TXT").write_text(notice)
        (folder / "package.nuspec").write_text(f"<version>{version}</version><repository commit=\"{version}\"/>")
        (self.win / "inventory.json").write_text(json.dumps([{"package": package, "version": version, "license": license}]))
    def test_runtime_patch_does_not_require_new_approval(self):
        self.runtime("10.0.15")
        before = self.value()
        self.runtime("10.0.16")
        self.assertEqual(before, self.value())
    def test_runtime_minor_requires_review(self):
        self.runtime("10.0.15")
        before = self.value()
        self.runtime("10.1.0")
        self.assertNotEqual(before, self.value())
    def test_runtime_notice_change_requires_review(self):
        self.runtime("10.0.15")
        before = self.value()
        self.runtime("10.0.16", notice="New bundled component")
        self.assertNotEqual(before, self.value())
    def test_runtime_license_change_requires_review(self):
        self.runtime("10.0.15")
        before = self.value()
        self.runtime("10.0.16", license="Proprietary")
        self.assertNotEqual(before, self.value())
    def test_regular_package_patch_requires_review(self):
        self.runtime("13.0.4", package="newtonsoft.json")
        before = self.value()
        self.runtime("13.0.5", package="newtonsoft.json")
        self.assertNotEqual(before, self.value())
    def test_missing_inventory_rejected(self):
        (self.win / "inventory.json").unlink()
        with self.assertRaises(ValueError):
            self.value()

if __name__ == "__main__":
    unittest.main()
