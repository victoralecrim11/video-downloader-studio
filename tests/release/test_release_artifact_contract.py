"""Check that every artifact directory consumed by release assembly is uploaded by CI."""
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2] / ".github" / "workflows"

class ArtifactContractTests(unittest.TestCase):
    def test_release_uses_uploaded_artifacts(self):
        release = (ROOT / "prepare-release.yml").read_text(encoding="utf-8")
        for platform, workflow in (("win", "course-studio-ci.yml"), ("linux", "course-studio-linux.yml")):
            source = (ROOT / workflow).read_text(encoding="utf-8")
            uploaded = set(re.findall(r"(?m)^          name: ([A-Za-z0-9_-]+)\s*$", source))
            consumed = set(re.findall(r'\$work/' + platform + r'/([A-Za-z0-9_-]+)', release))
            self.assertTrue(consumed, platform)
            self.assertEqual(consumed - uploaded, set(), f"{platform} release references an artifact not uploaded by CI")
            self.assertFalse(any(name.startswith("CourseDownloader") for name in consumed))
    def test_release_output_names(self):
        release = (ROOT / "prepare-release.yml").read_text(encoding="utf-8")
        outputs = set(re.findall(r'\$work/release/([A-Za-z0-9_.-]+)', release))
        self.assertFalse(any(name.startswith("CourseDownloader") for name in outputs))
        for name in ("video-downloader-studio-win-x64-single.exe", "video-downloader-studio-win-x64-multi.zip",
                     "video-downloader-studio-linux-x64-single", "video-downloader-studio-linux-x64.tar.gz",
                     "video-downloader-studio-linux-x64.pkg.tar.zst", "video-downloader-studio-linux-amd64.deb",
                     "video-downloader-studio-linux-x64.AppImage", "video-downloader-capture-chrome-edge.zip",
                     "video-downloader-capture-firefox-unsigned.zip"):
            self.assertIn(name, outputs)

if __name__ == "__main__":
    unittest.main()
