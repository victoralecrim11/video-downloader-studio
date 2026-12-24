#!/usr/bin/env python3
"""Registra no CHANGELOG.md as releases publicadas e atualiza o README.

Cada PR da versão vira um ou mais itens. Se a descrição da PR tiver uma seção
"## Changelog" com uma lista, os itens vêm dela; senão, vale o título da PR.
Versões que já estão no CHANGELOG.md nunca são reescritas, então o texto pode
ser melhorado à mão depois. Trechos do README entre marcadores são gerados.
"""
import argparse
import datetime
import json
import pathlib
import re
import subprocess

ROOT = pathlib.Path(__file__).resolve().parent.parent
REPOSITORY = "https://github.com/victoralecrim11/video-downloader-studio"
MANIFEST = "extensions/course-downloader-capture/manifest.json"
# Commits com esta linha só registram uma versão já publicada: ci-release-version.py não os conta.
TRAILER = "Changelog-Release"
README_VERSIONS = 5
BRASILIA = datetime.timezone(datetime.timedelta(hours=-3))
TAG = re.compile(r"v(\d+)\.(\d+)\.(\d+)")
HEADING = re.compile(r"^## (\d+\.\d+\.\d+) - (\d{2}/\d{2}/\d{4})[ \t]*$", re.M)
MERGE = re.compile(r"Merge pull request #(\d+) from ")
SQUASH = re.compile(r"(.+) \(#(\d+)\)")
SECTION = re.compile(r"^##[ \t]+Changelog[ \t]*\n(.*?)(?=^#{1,2}[ \t]|\Z)", re.M | re.S | re.I)
EMPTY = "- Manutenção interna, sem mudança visível no aplicativo."


def key(version):
    return tuple(int(part) for part in version.split("."))


def clean(text):
    """Uma linha só, sem comentários HTML, que quebrariam os marcadores do README."""
    return " ".join(text.replace("<!--", "").replace("-->", "").split())


def section_items(body):
    """Itens da seção "## Changelog" da descrição de uma PR; linhas recuadas continuam o item."""
    section = SECTION.search((body or "").replace("\r\n", "\n"))
    items = []
    for line in section[1].splitlines() if section else []:
        bullet = re.match(r"[-*] +(\S.*)", line)
        if bullet:
            items.append(bullet[1])
        elif items and re.match(r"\s+\S", line):
            items[-1] += " " + line.strip()
        elif line.strip():
            break  # fim da lista: rodapés e texto solto não entram
    return [item for item in map(clean, items) if item]


def entries(messages, bodies):
    """Itens de uma versão, a partir das mensagens de commit da main (da mais nova para a mais antiga)."""
    lines = []
    for message in messages:
        if re.search(rf"^{TRAILER}: ", message, re.M):
            continue
        parts = [line.strip() for line in message.splitlines() if line.strip()]
        if not parts:
            continue
        merge, squash = MERGE.match(parts[0]), SQUASH.fullmatch(parts[0])
        if merge:
            number, title = int(merge[1]), parts[1] if len(parts) > 1 else f"PR #{merge[1]}"
        elif squash:
            number, title = int(squash[2]), squash[1]
        else:
            number, title = None, parts[0]
        link = f" ([#{number}]({REPOSITORY}/pull/{number}))" if number else ""
        for item in section_items(bodies.get(number)) or [clean(title)]:
            lines.append(f"- {item}{link}")
    return lines or [EMPTY]


def stable(releases):
    """{versão: data de publicação em Brasília}, sem rascunhos nem prévias."""
    result = {}
    for release in releases:
        tag = TAG.fullmatch(release["tag_name"])
        if tag and not release["draft"] and not release["prerelease"]:
            published = datetime.datetime.fromisoformat(release["published_at"].replace("Z", "+00:00"))
            result[release["tag_name"][1:]] = published.astimezone(BRASILIA).strftime("%d/%m/%Y")
    return result


def add_versions(changelog, releases, bodies, messages_between):
    """Acrescenta no topo as releases mais novas que a última registrada."""
    dates = stable(releases)
    recorded = [match[1] for match in HEADING.finditer(changelog)]
    if not recorded:
        raise ValueError("CHANGELOG.md sem nenhuma versão no formato '## X.Y.Z - DD/MM/AAAA'")
    previous = max(recorded, key=key)
    for version in sorted((v for v in dates if key(v) > key(previous)), key=key):
        items = entries(messages_between(f"v{previous}", f"v{version}"), bodies)
        block = f"## {version} - {dates[version]}\n\n" + "\n".join(items) + "\n\n"
        first = HEADING.search(changelog).start()
        changelog = changelog[:first] + block + changelog[first:]
        previous = version
    return changelog


def fill(readme, name, content):
    """Troca o texto entre <!-- name:inicio --> e <!-- name:fim -->."""
    pattern = re.compile(rf"(<!-- {name}:inicio -->).*?(<!-- {name}:fim -->)", re.S)
    readme, count = pattern.subn(lambda match: match[1] + content + match[2], readme)
    if count != 1:
        raise ValueError(f"O README precisa de exatamente um par de marcadores '{name}'")
    return readme


def update_readme(readme, changelog, extension):
    found = list(HEADING.finditer(changelog))
    blocks = []
    for index, match in enumerate(found[:README_VERSIONS]):
        end = found[index + 1].start() if index + 1 < len(found) else len(changelog)
        blocks.append(f"### {match[1]} - {match[2]}\n\n{changelog[match.end():end].strip()}")
    readme = fill(readme, "versao", f"v{found[0][1]} em {found[0][2]}")
    readme = fill(readme, "extensao", extension)
    return fill(readme, "novidades", "\n" + "\n\n".join(blocks) + "\n")


def git_messages(older, newer):
    output = subprocess.check_output(
        ["git", "-C", str(ROOT), "log", "--first-parent", "-z", "--format=%B", f"{older}..{newer}"],
        text=True, encoding="utf-8")
    return [message for message in output.split("\0") if message.strip()]


def write(path, content):
    path.write_text(content, encoding="utf-8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--releases", type=pathlib.Path, help="JSON de GET /repos/{repo}/releases; sem ele, só o README é refeito")
    parser.add_argument("--pulls", type=pathlib.Path, help="JSON de GET /repos/{repo}/pulls?state=closed")
    args = parser.parse_args()

    def load(path):
        return json.loads(path.read_text(encoding="utf-8")) if path else []

    changelog_path, readme_path = ROOT / "CHANGELOG.md", ROOT / "README.md"
    bodies = {pull["number"]: pull["body"] for pull in load(args.pulls)}
    changelog = add_versions(changelog_path.read_text(encoding="utf-8"), load(args.releases), bodies, git_messages)
    extension = json.loads((ROOT / MANIFEST).read_text(encoding="utf-8"))["version"]
    readme = update_readme(readme_path.read_text(encoding="utf-8"), changelog, extension)
    write(changelog_path, changelog)
    write(readme_path, readme)
    print(HEADING.search(changelog)[1])


if __name__ == "__main__":
    main()
