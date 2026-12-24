import importlib.util
import os
import pathlib
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), ROOT / f"scripts/{name}.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


module = load("update-changelog")
versioning = load("ci-release-version")

CHANGELOG = "# Changelog\n\nIntro.\n\n## 1.1.2 - 11/12/2026\n\n- Primeira.\n"
README = ("a <!-- versao:inicio -->x<!-- versao:fim --> b <!-- extensao:inicio --><!-- extensao:fim -->\n"
          "<!-- novidades:inicio -->velho<!-- novidades:fim -->\nfim\n")


def release(tag, published="2026-12-25T01:30:00Z", **flags):
    return {"tag_name": tag, "published_at": published, "draft": False, "prerelease": False, **flags}


class EntryTests(unittest.TestCase):
    def test_merge_squash_and_direct_commits(self):
        messages = ["Merge pull request #7 from dono/branch\n\nTítulo da PR\n", "Corrige X (#8)\n\ncorpo", "ajuste direto\n"]
        self.assertEqual(module.entries(messages, {}), [
            f"- Título da PR ([#7]({module.REPOSITORY}/pull/7))",
            f"- Corrige X ([#8]({module.REPOSITORY}/pull/8))",
            "- ajuste direto"])

    def test_changelog_section_wins_over_title(self):
        body = "Texto\r\n\r\n## Changelog\r\n\r\n- Adiciona A\r\n  em duas linhas.\r\n* Corrige B\r\n\r\n---\r\n_rodapé_\r\n- fora\r\n## Testes\r\n- nada\r\n"
        lines = module.entries(["Merge pull request #7 from dono/branch\n\nTítulo"], {7: body})
        self.assertEqual([line.split(" ([#")[0] for line in lines], ["- Adiciona A em duas linhas.", "- Corrige B"])

    def test_empty_section_or_body_uses_title(self):
        for body in (None, "", "## Changelog\n\n## Testes\n- x"):
            self.assertTrue(module.entries(["Título (#7)"], {7: body})[0].startswith("- Título ("))

    def test_comments_cannot_break_readme_markers(self):
        line = module.entries(["T <!-- novidades:fim --> (#7)"], {})[0]
        self.assertNotIn("<!--", line)

    def test_only_changelog_commits(self):
        self.assertEqual(module.entries(["docs: x\n\nChangelog-Release: v1.1.2"], {}), [module.EMPTY])


class VersionTests(unittest.TestCase):
    def test_adds_missing_versions_newest_first(self):
        ranges = []

        def messages(older, newer):
            ranges.append((older, newer))
            return [f"Muda {newer} (#9)"]

        releases = [release("v1.1.10"), release("v1.1.9"), release("v1.1.2"), release("v1.1.11", draft=True),
                    release("v1.1.12", prerelease=True), release("v1.1.13-beta")]
        result = module.add_versions(CHANGELOG, releases, {}, messages)
        self.assertEqual(ranges, [("v1.1.2", "v1.1.9"), ("v1.1.9", "v1.1.10")])
        self.assertEqual([m[1] for m in module.HEADING.finditer(result)], ["1.1.10", "1.1.9", "1.1.2"])
        self.assertTrue(result.startswith("# Changelog\n\nIntro.\n\n## 1.1.10 - 24/12/2026\n\n- Muda v1.1.10"))
        self.assertTrue(result.endswith("## 1.1.2 - 11/12/2026\n\n- Primeira.\n"))
        self.assertEqual(module.add_versions(result, releases, {}, messages), result)

    def test_changelog_without_versions_fails(self):
        with self.assertRaises(ValueError):
            module.add_versions("# Changelog\n", [release("v1.1.3")], {}, lambda *_: [])


class ReadmeTests(unittest.TestCase):
    def test_fills_markers_and_is_idempotent(self):
        result = module.update_readme(README, CHANGELOG, "0.4.2")
        self.assertIn("a <!-- versao:inicio -->v1.1.2 em 11/12/2026<!-- versao:fim --> b "
                      "<!-- extensao:inicio -->0.4.2<!-- extensao:fim -->", result)
        self.assertIn("### 1.1.2 - 11/12/2026\n\n- Primeira.\n<!-- novidades:fim -->\nfim\n", result)
        self.assertNotIn("velho", result)
        self.assertEqual(module.update_readme(result, CHANGELOG, "0.4.2"), result)

    def test_keeps_only_recent_versions(self):
        changelog = "".join(f"## 1.1.{n} - 11/12/2026\n\n- N{n}.\n\n" for n in range(9, 1, -1))
        result = module.update_readme(README, changelog, "0.4.2")
        self.assertEqual(result.count("### "), module.README_VERSIONS)
        self.assertNotIn("N4.", result)

    def test_missing_marker_fails(self):
        with self.assertRaises(ValueError):
            module.update_readme("sem marcadores", CHANGELOG, "0.4.2")

    def test_repository_files_match_the_format(self):
        changelog = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
        versions = [match[1] for match in module.HEADING.finditer(changelog)]
        self.assertEqual(len(versions), changelog.count("\n## "))
        self.assertEqual(versions, sorted(set(versions), key=module.key, reverse=True))
        module.update_readme((ROOT / "README.md").read_text(encoding="utf-8"), changelog, "0")


class HistoryTests(unittest.TestCase):
    def test_changelog_commits_do_not_change_the_version(self):
        with tempfile.TemporaryDirectory() as folder:
            env = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
            for role in ("AUTHOR", "COMMITTER"):
                env.update({f"GIT_{role}_NAME": "Teste", f"GIT_{role}_EMAIL": "teste@example.com"})

            def git(*args):
                return subprocess.check_output(["git", "-C", folder, *args], text=True, env=env).strip()

            git("init", "-q")
            for message in ("anchor", "first", "second"):
                git("commit", "-q", "--allow-empty", "-m", message)
            anchor = git("rev-parse", "HEAD~2")
            self.assertEqual(versioning.version_for(versioning.release_history(folder), anchor), "1.1.2")
            git("commit", "-q", "--allow-empty", "-m", "docs: registrar", "-m", "Changelog-Release: v1.1.2")
            self.assertEqual(versioning.version_for(versioning.release_history(folder), anchor), "1.1.2")
            git("commit", "-q", "--allow-empty", "-m", "third")
            self.assertEqual(versioning.version_for(versioning.release_history(folder), anchor), "1.1.3")


if __name__ == "__main__":
    unittest.main()
