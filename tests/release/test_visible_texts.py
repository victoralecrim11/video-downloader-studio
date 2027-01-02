import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORD = re.compile(r"(?<!\.)\baulas?\b(?! \||\s*=[^=])", re.IGNORECASE)
LITERAL = re.compile(r'"(?:[^"\\]|\\.)*"')
# Dados de teste das próprias telas ("Aula A", "Aula {i}"): títulos de exemplo, não textos do Studio.
SAMPLE = re.compile(r'Aula (?:[A-Z\d{"]|de |que |anterior|\|)|- Aula|\(\?:Aula\||https?://|\.aulas')


class VisibleTextsTests(unittest.TestCase):
    """As telas chamam cada item de "vídeo", no Windows e no Linux (pedido do Victor, 02/01/2027)."""

    def test_screens_say_video(self):
        found = []
        for path in sorted((ROOT / "src").rglob("*.xaml")):
            if not {"bin", "obj"} & set(path.parts):
                found += [f"{path.name}: {m.group(0)[:90]}" for m in LITERAL.finditer(path.read_text("utf-8-sig")) if WORD.search(m.group(0))]
        for path in sorted((ROOT / "src").rglob("*.cs")):
            if {"bin", "obj"} & set(path.parts):
                continue
            for number, line in enumerate(path.read_text("utf-8-sig").splitlines(), 1):
                if line.lstrip().startswith("//"):
                    continue
                for text in LITERAL.findall(line.split(" // ")[0]):
                    if " " in text and WORD.search(SAMPLE.sub("", text)):
                        found.append(f"{path.name}:{number}: {text[:90]}")
        self.maxDiff = None
        self.assertEqual(found, [], "Use vídeo no lugar de aula nos textos da tela")


if __name__ == "__main__":
    unittest.main()
