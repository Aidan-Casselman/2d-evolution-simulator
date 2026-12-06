"""Tests for analysis/gamemap.py on a small synthetic batch.

    python -m unittest discover -s tests/analysis -v

Standard library only.
"""

from __future__ import annotations

import csv
import json
import math
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "analysis"))
import gamemap  # noqa: E402


def condition(name: str, rate: str, patches: str) -> dict:
    return {"name": name, "sweep": {"food.spawnRate": rate, "food.patchCount": patches}}


def hawk_dove(game: str, ambiguous: bool = False) -> dict:
    return {"hawk_dove": {"R": 4.0, "S": 0.5, "T": 15.0, "P": 1.0, "game": game, "ambiguous": ambiguous},
            "attack_pure_nash": ["Press/Flee"]}


CONDITIONS = [
    condition("full__r1.5_p32", "1.5", "32"),
    condition("full__r1.5_p8", "1.5", "8"),
    condition("full__r1.5_p0", "1.5", "0"),
    condition("full__r4.5_p0", "4.5", "0"),
    {"name": "no_sweep", "sweep": {}},
]
EGTA = {
    "full__r1.5_p32": hawk_dove("Prisoner's dilemma"),
    "full__r1.5_p8": hawk_dove("Hawk-Dove (snowdrift/chicken)", ambiguous=True),
    "full__r1.5_p0": hawk_dove("Prisoner's dilemma"),
    # full__r4.5_p0 has no egta result
}
SUMMARY = {
    "full__r1.5_p32": {"late_population": "160", "late_population_ci": "8", "late_mean_fight_tendency": "0.8",
                       "late_mean_fight_tendency_ci": "0.02"},
    "full__r1.5_p8": {"late_population": "120", "late_mean_fight_tendency": "0.6"},
    "full__r1.5_p0": {"late_population": "200", "late_mean_fight_tendency": "0.85"},
    "full__r4.5_p0": {"late_population": "400", "late_mean_fight_tendency": "0.9"},
}
AREA = 2000 * 2000


class BuildMapTests(unittest.TestCase):
    def setUp(self):
        self.m = gamemap.build_map(CONDITIONS, EGTA, SUMMARY, AREA, "food.spawnRate", "food.patchCount")

    def test_rows_and_columns_sort_numerically(self):
        self.assertEqual(self.m["rows"], ["1.5", "4.5"])
        self.assertEqual(self.m["cols"], ["0", "8", "32"])  # not "0", "32", "8"

    def test_conditions_without_both_sweep_keys_are_skipped(self):
        self.assertEqual(len(self.m["cells"]), 4)
        self.assertNotIn("no_sweep", [c["condition"] for c in self.m["cells"].values()])

    def test_cell_carries_game_ambiguity_and_attack_equilibria(self):
        cell = self.m["cells"]["1.5|8"]
        self.assertEqual(cell["game"], "Hawk-Dove (snowdrift/chicken)")
        self.assertTrue(cell["ambiguous"])
        self.assertEqual(cell["attack_pure_nash"], ["Press/Flee"])
        self.assertFalse(self.m["cells"]["1.5|32"]["ambiguous"])

    def test_density_is_population_per_million_square_units(self):
        self.assertAlmostEqual(self.m["cells"]["1.5|32"]["density_per_1000x1000"], 160 / 4)
        self.assertAlmostEqual(self.m["cells"]["4.5|0"]["density_per_1000x1000"], 100)

    def test_missing_egta_result_is_marked_not_guessed(self):
        cell = self.m["cells"]["4.5|0"]
        self.assertEqual(cell["game"], "no data")
        self.assertIsNone(cell["payoffs"])

    def test_missing_summary_values_become_nan(self):
        self.assertTrue(math.isnan(self.m["cells"]["1.5|8"]["p_hold_ci"]))

    def test_axis_labels(self):
        self.assertEqual(gamemap.axis_label("food.patchCount", "0"), "uniform food")
        self.assertEqual(gamemap.axis_label("food.patchCount", "32"), "32 patches")
        self.assertEqual(gamemap.axis_label("food.spawnRate", "1.5"), "food rate 1.5")

    def test_report_counts_games(self):
        text = gamemap.report(self.m)
        self.assertIn("Prisoner's dilemma: 2/4 conditions", text)
        self.assertIn("borderline", text)

    def test_svg_names_every_game_in_text_and_marks_borderline(self):
        out = gamemap.svg(self.m)
        self.assertTrue(out.startswith("<svg"))
        self.assertIn("Prisoner&#x27;s dilemma", out)
        self.assertIn("Hawk-Dove", out)
        self.assertIn("url(#borderline)", out)
        self.assertIn("Other / no data", out)  # legend entry for the missing cell


def run(p_hh: float, p_dh: float, n: int = 6) -> dict:
    """A run as egta.load_run returns it: (own type, opponent type) -> [(payoff, died), ...]."""
    return {"food": {("Hawk", "Hawk"): [(p_hh, False)] * n, ("Dove", "Hawk"): [(p_dh, False)] * n}}


class PooledMarginTests(unittest.TestCase):
    def test_p_minus_s_is_per_run_difference_averaged_over_runs(self):
        g = gamemap.p_minus_s([run(1.0, 0.0), run(3.0, 0.0)])
        self.assertAlmostEqual(g["mean"], 2.0)
        self.assertEqual((g["n"], g["positive"]), (2, 2))

    def test_runs_with_too_few_observations_are_left_out(self):
        g = gamemap.p_minus_s([run(1.0, 0.0), run(50.0, 0.0, n=4)], min_n=5)
        self.assertEqual(g["n"], 1)
        self.assertAlmostEqual(g["mean"], 1.0)

    def test_verdict_needs_the_ci_to_exclude_zero(self):
        self.assertTrue(gamemap.p_minus_s([run(2.0, 0.0), run(2.2, 0.0), run(1.8, 0.0)])["verdict"].startswith("Prisoner"))
        self.assertTrue(gamemap.p_minus_s([run(-2.0, 0.0), run(-2.2, 0.0), run(-1.8, 0.0)])["verdict"].startswith("Hawk-Dove"))
        self.assertTrue(gamemap.p_minus_s([run(3.0, 0.0), run(-3.0, 0.0)])["verdict"].startswith("undecided"))
        self.assertEqual(gamemap.p_minus_s([])["verdict"], "no data")

    def test_margins_pool_every_condition_in_a_row_or_column(self):
        m = gamemap.build_map(CONDITIONS, EGTA, SUMMARY, AREA, "food.spawnRate", "food.patchCount")
        runs = {"full__r1.5_p0": [run(1.0, 0.0)], "full__r4.5_p0": [run(3.0, 0.0)],
                "full__r1.5_p8": [run(-4.0, 0.0)], "full__r1.5_p32": [run(-2.0, 0.0)]}
        g = gamemap.margins(m, runs)
        self.assertAlmostEqual(g["cols"]["0"]["mean"], 2.0)          # uniform: rates 1.5 and 4.5
        self.assertEqual(g["cols"]["0"]["n"], 2)
        self.assertAlmostEqual(g["rows"]["1.5"]["mean"], (1 - 4 - 2) / 3)  # rate 1.5: all three layouts
        self.assertEqual(g["rows"]["4.5"]["n"], 1)

    def test_cell_p_minus_s_comes_from_the_egta_payoffs(self):
        m = gamemap.build_map(CONDITIONS, EGTA, SUMMARY, AREA, "food.spawnRate", "food.patchCount")
        self.assertAlmostEqual(gamemap.cell_p_minus_s(m["cells"]["1.5|32"]), 1.0 - 0.5)
        self.assertTrue(math.isnan(gamemap.cell_p_minus_s(m["cells"]["4.5|0"])))

    def test_svg_and_report_show_margins_when_present(self):
        m = gamemap.build_map(CONDITIONS, EGTA, SUMMARY, AREA, "food.spawnRate", "food.patchCount")
        m["margins"] = gamemap.margins(m, {"full__r1.5_p0": [run(1.0, 0.0), run(1.2, 0.0)]})
        self.assertIn("all layouts pooled", gamemap.svg(m))
        self.assertIn("Pooled over each column", gamemap.report(m))


class LoadTests(unittest.TestCase):
    def test_load_reads_a_batch_folder(self):
        with tempfile.TemporaryDirectory() as tmp:
            batch = Path(tmp)
            (batch / "batch.json").write_text(json.dumps({"conditions": CONDITIONS}))
            (batch / "egta.json").write_text(json.dumps(EGTA))
            with (batch / "condition_summary.csv").open("w", newline="", encoding="utf-8") as f:
                fields = ["condition", "late_population", "late_population_ci", "late_mean_fight_tendency",
                          "late_mean_fight_tendency_ci"]
                writer = csv.DictWriter(f, fieldnames=fields)
                writer.writeheader()
                for name, row in SUMMARY.items():
                    writer.writerow({"condition": name, **row})
            seed = batch / "full__r1.5_p32" / "seed_1"
            seed.mkdir(parents=True)
            (seed / "config.resolved.json").write_text(json.dumps({"world": {"width": 1000, "height": 500}}))

            m = gamemap.load(batch, "food.spawnRate", "food.patchCount")
            # Area comes from the run's resolved config: 1000 x 500 = 0.5 million square units.
            self.assertAlmostEqual(m["cells"]["1.5|32"]["density_per_1000x1000"], 160 / 0.5)


if __name__ == "__main__":
    unittest.main()
