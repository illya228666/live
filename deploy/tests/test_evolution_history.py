import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from status_api import evolution_branches, evolution_events


class EvolutionHistoryTests(unittest.TestCase):
    def test_paged_branch_definitions_keep_legacy_response_and_support_incremental_reads(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary)
            (path / "branches-0.json").write_text(json.dumps([{"id": 1}, {"id": 2}]))
            (path / "branches-2.json").write_text(json.dumps([{"id": 3}, {"id": 4}]))
            index = {"branchCount": 3, "pageSize": 2, "living": [0, 7, 1], "extinctAt": [8, None, None]}
            (path / "branches.json").write_text(json.dumps(index))
            expected = [{"id": 1, "living": 0, "extinctAt": 8},
                        {"id": 2, "living": 7, "extinctAt": None},
                        {"id": 3, "living": 1, "extinctAt": None}]
            self.assertEqual(expected, evolution_branches(path))
            self.assertEqual(expected[2:], evolution_branches(path, 2)["branches"])
            self.assertEqual([], evolution_branches(path, 3)["branches"])
            self.assertEqual(index["living"], evolution_branches(path, 3)["living"])
            (path / "branches.json").write_text(json.dumps(expected))
            self.assertEqual(expected, evolution_branches(path))
            self.assertEqual(expected[1:], evolution_branches(path, 1)["branches"])

    def test_filters_across_chunks_with_stable_upper_bound(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary)
            events = [{
                "number": n, "age": n // 2, "branches": [n % 3],
                "kind": "mutation" if n % 2 == 0 else "population",
                "property": "wing.area" if n % 2 == 0 else "living"
            } for n in range(1, 601)]
            for offset in range(0, len(events), 256):
                (path / f"{offset}.json").write_text(json.dumps(events[offset:offset + 256]), encoding="utf-8")
            filters = {"branch": ["1"], "kind": ["mutation"], "property": ["wing"],
                       "through": ["500"], "from": ["5"], "to": ["230"], "limit": ["7"]}
            actual = []
            while True:
                page = evolution_events(path, filters)
                actual.extend(page["events"])
                if page["next"] is None:
                    break
                filters["after"] = [str(page["next"])]
            expected = [e for e in events if e["number"] <= 500 and 5 <= e["age"] <= 230 and
                        1 in e["branches"] and e["kind"] == "mutation"]
            self.assertEqual(expected, actual)


if __name__ == "__main__":
    unittest.main()
