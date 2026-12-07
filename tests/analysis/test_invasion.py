"""Tests for analysis/invasion.py: invader shares from timeseries.csv, gene readouts and carriers from organisms.csv
snapshots, comparisons with the neutral control and between conditions, on small synthetic batches.

    python -m unittest discover -s tests/analysis -v

Standard library only.
"""

from __future__ import annotations

import contextlib
import csv
import io
import json
import math
import random
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "analysis"))
import invasion  # noqa: E402

GENE_RANGES = {"sensingRadius": (20, 150), "speed": (0.5, 4), "hawkishness": (0, 1), "aggression": (0, 1),
               "holdWeights": (-4, 4), "combatWeights": (-4, 4), "size": (0.7, 2), "diet": (0, 1), "tag": (0, 1),
               "tolerance": (0, 0.5), "hunger": (0, 1)}
RESIDENT = {"sensing": 90, "speed": 2.5, "hawkishness": 0.5, "aggression": 0.1, "size": 1.2, "diet": 0,
            "h_bias": 1, "h_own_energy": 0, "h_opp_energy": 0, "h_owner": 0, "h_duration": 0,
            "c_bias": 0, "c_own_energy": 0, "c_opp_energy": 0, "c_attacker": 0, "c_duration": 0,
            "tag": 0.3, "tolerance": 0.11, "hunger": 0.17}


def config(genes: dict[str, float] | None = None) -> dict:
    return {"invasion": {"enabled": True, "tick": 1000, "fraction": 0.05, "genes": genes or {}},
            "genes": {k: {"min": lo, "max": hi} for k, (lo, hi) in GENE_RANGES.items()}}


def write_run(run: Path, genes: dict[str, float], shares: list[float], carriers_end: int, invaders_end: int,
              n: int = 100) -> None:
    """A run with invasion at tick 1000; `shares` is the invader share at ticks 1000, 2000, ..., and the end
    snapshot has `carriers_end` organisms with the invader genes (`invaders_end` of them in lineage 1)."""
    run.mkdir(parents=True)
    (run / "config.resolved.json").write_text(json.dumps(config(genes)))
    (run / "summary.json").write_text(json.dumps({"ticksRun": 1000 * len(shares)}))
    with (run / "timeseries.csv").open("w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["tick", "population", "invaders"])
        w.writerow([500, n, 0])
        for k, s in enumerate(shares):
            w.writerow([1000 * (k + 1), n, round(s * n)])
    with (run / "organisms.csv").open("w", newline="") as f:
        cols = ["tick", "id", "lineage"] + list(invasion.GENES)
        w = csv.DictWriter(f, fieldnames=cols)
        w.writeheader()
        for tick, carriers, inv in ((500, 0, 0), (1500, 5, 5), (1000 * len(shares), carriers_end, invaders_end)):
            for i in range(n):
                g = dict(RESIDENT)
                if i < carriers:
                    g.update(genes)
                w.writerow({"tick": tick, "id": i, "lineage": 1 if i < inv else 0, **g})


class HelperTests(unittest.TestCase):
    def test_gene_range_maps_names_to_config_keys(self):
        c = config()
        self.assertEqual(invasion.gene_range(c, "sensing"), (20, 150))
        self.assertEqual(invasion.gene_range(c, "h_owner"), (-4, 4))
        self.assertEqual(invasion.gene_range(c, "c_attacker"), (-4, 4))
        self.assertEqual(invasion.gene_range(c, "tolerance"), (0, 0.5))

    def test_carrier_share_needs_every_gene_within_the_window(self):
        ranges = {"size": (0.7, 2), "aggression": (0, 1)}
        rows = [{"size": 1.8, "aggression": 0.8}, {"size": 1.7, "aggression": 0.75},  # both within 0.13 / 0.1
                {"size": 1.8, "aggression": 0.5}, {"size": 1.0, "aggression": 0.8}]
        self.assertAlmostEqual(invasion.carrier_share(rows, {"size": 1.8, "aggression": 0.8}, ranges), 0.5)
        self.assertAlmostEqual(invasion.carrier_share(rows, {"size": 1.8}, ranges), 0.75)
        self.assertTrue(math.isnan(invasion.carrier_share([], {"size": 1.8}, ranges)))

    def test_neutral_and_name_resolution(self):
        names = ["species__tag_neutral", "species__tag_hunter", "species__open_neutral", "species__open_hunter"]
        self.assertEqual(invasion.neutral_for("species__tag_hunter", names), "species__tag_neutral")
        self.assertEqual(invasion.neutral_for("species__open_hunter", names), "species__open_neutral")
        self.assertIsNone(invasion.neutral_for("species__tag_neutral", names))
        self.assertEqual(invasion.resolve("tag_hunter", names), "species__tag_hunter")
        self.assertEqual(invasion.resolve("species__open_hunter", names), "species__open_hunter")
        self.assertIsNone(invasion.resolve("hunter", names))

    def test_difference_verdicts(self):
        rng = random.Random(1)
        high = [0.2 + rng.gauss(0, 0.01) for _ in range(20)]
        low = [0.05 + rng.gauss(0, 0.01) for _ in range(20)]
        self.assertEqual(invasion.difference(high, low)[2], "does better")
        self.assertEqual(invasion.difference(low, high)[2], "does worse")
        self.assertEqual(invasion.difference(low, [v + 0.001 for v in low])[2], "not distinguishable")
        self.assertEqual(invasion.difference([0.1], [0.2])[2], "too few runs")


class RunTests(unittest.TestCase):
    def test_analyse_run_reads_shares_and_snapshots(self):
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp) / "seed_1"
            write_run(run, {"tolerance": 0.0, "aggression": 0.5}, [0.05, 0.06, 0.08, 0.1, 0.12, 0.2], 30, 20)
            r = invasion.analyse_run(run)
            self.assertAlmostEqual(r["start"], 0.05)
            self.assertAlmostEqual(r["plus1000"], 0.06)
            self.assertAlmostEqual(r["plus5000"], 0.2)
            self.assertAlmostEqual(r["end"], 0.2)
            self.assertEqual((r["persisted"], r["spread"]), (1.0, 1.0))
            snaps = r["_extra"]["snapshots"]
            self.assertEqual(snaps["start"][0]["lineage"], 1)  # first snapshot after the invasion (tick 1500)
            self.assertEqual(sum(x["lineage"] for x in snaps["end"]), 20)
            self.assertEqual(r["_extra"]["targets"], {"tolerance": 0.0, "aggression": 0.5})

    def test_runs_without_invasion_are_skipped(self):
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp) / "seed_1"
            write_run(run, {}, [0.05], 0, 0)
            c = config()
            c["invasion"]["enabled"] = False
            (run / "config.resolved.json").write_text(json.dumps(c))
            self.assertIsNone(invasion.analyse_run(run))


class BatchTests(unittest.TestCase):
    def test_batch_with_neutral_control_carriers_and_comparison(self):
        with tempfile.TemporaryDirectory() as tmp:
            batch = Path(tmp) / "batch"
            rng = random.Random(2)
            hunter = {"aggression": 0.5, "tolerance": 0.11}
            attackall = {"aggression": 0.5, "tolerance": 0.0}
            for seed in range(1, 9):
                write_run(batch / "species__tag_neutral" / f"seed_{seed}", {},
                          [0.05, 0.05, 0.04, 0.04, 0.04, 0.03 + rng.uniform(0, 0.02)], 0, 4)
                write_run(batch / "species__tag_hunter" / f"seed_{seed}", hunter,
                          [0.05, 0.05, 0.05, 0.05, 0.05, 0.04 + rng.uniform(0, 0.02)], 5, 5)
                write_run(batch / "species__tag_attackall" / f"seed_{seed}", attackall,
                          [0.05, 0.08, 0.1, 0.15, 0.2, 0.25 + rng.uniform(0, 0.02)], 25, 25)
            names = ["species__tag_neutral", "species__tag_hunter", "species__tag_attackall"]
            (batch / "batch.json").write_text(json.dumps({"conditions": [{"name": n} for n in names]}))

            out = io.StringIO()
            argv = ["invasion.py", str(batch), "--compare", "tag_attackall=tag_hunter", "--compare", "nope=tag_hunter"]
            with mock.patch.object(sys, "argv", argv), contextlib.redirect_stdout(out):
                self.assertEqual(invasion.main(), 0)
            report = out.getvalue()
            self.assertIn("species__tag_attackall vs species__tag_hunter: end share +", report)
            self.assertIn("--compare nope=tag_hunter: unknown condition", report)
            self.assertIn("does better than neutral", report)

            data = json.loads((batch / "invasion.json").read_text())
            attack = data["species__tag_attackall"]
            self.assertEqual(attack["vs_neutral"][2], "does better than neutral")
            self.assertAlmostEqual(attack["carriers"]["end"][0], 0.25)
            self.assertEqual(attack["carriers"]["vs_neutral"][2], "does better")  # background: none carry them
            self.assertAlmostEqual(attack["genes"]["tolerance"]["invader_lineage_end"][0], 0.0)
            self.assertAlmostEqual(attack["genes"]["tolerance"]["residents_end"][0], 0.11)
            comp = data["_comparisons"]
            self.assertEqual(len(comp), 1)
            self.assertEqual(comp[0]["end"][2], "does better")
            self.assertNotIn("genes", data["species__tag_neutral"])  # neutral invaders change no genes


if __name__ == "__main__":
    unittest.main()
