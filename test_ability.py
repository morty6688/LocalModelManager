import json
import unittest
from pathlib import Path

from generate_advanced import generate


class AbilityMaterials(unittest.TestCase):
    def test_embedded_materials(self):
        suite = Path(__file__).parent / "AbilitySuite"
        files = generate()
        self.assertEqual(len(files), 14)
        for name, text in files.items():
            self.assertEqual((suite / name).read_text(encoding="utf-8"), text, name)

    def test_log_answers_from_printed_rows(self):
        files = generate()
        for n in (5, 6, 7):
            lines = files[f"pro{n}.txt"].splitlines()
            target = lines[0].split()[1].split("。")[0]
            data = {}
            for line in lines[1:-2]:
                _, account, _, project, _, version, status, _, value = line.split()
                if account != target or status != "正式" or (n == 7 and version == "8"):
                    continue
                data.setdefault(project, {})[int(version)] = int(value)
            answers = {}
            for project, values in data.items():
                latest, previous = sorted(values, reverse=True)[:2]
                answers[project] = values[latest] - (values[previous] if n > 5 else 0)
            self.assertEqual(answers, json.loads(files[f"key{n}.json"]))
