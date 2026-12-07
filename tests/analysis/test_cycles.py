"""Tests for analysis/cycles.py: pair relations and dominance cycles on textbook games, the replicator dynamics,
the rotation measure on known trajectories, population counts from life logs, and synthetic batches end to end
(a rock-paper-scissors population that really cycles, and Maynard Smith's Hawk-Dove-Bourgeois game, which does not).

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
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "analysis"))
import cycles  # noqa: E402
import egta  # noqa: E402

H, D, B, A = range(4)
TYPES = cycles.TYPES

# Rock-paper-scissors: payoff to the row type; b beats a, c beats b, a beats c (loser first: a -> b -> c).
def rps(win: float = 1.0, loss: float = 1.0) -> list[list[float]]:
    return [[0, -loss, win], [win, 0, -loss], [-loss, win, 0]]


def hawk_dove_bourgeois(v: float = 20, c: float = 30) -> list[list[float]]:
    """Maynard Smith's game with both conventions (roles equally likely; two conventional players who both retreat
    or both escalate split or fight as Doves or Hawks do)."""
    hh, hd, dh, dd = (v - c) / 2, v, 0.0, v / 2
    h = [hh, hd, (v + hh) / 2, (v + hh) / 2]
    d = [dh, dd, dd / 2, dd / 2]
    bo = [(hh + dh) / 2, (hd + dd) / 2, v / 2, (hh + dd) / 2]
    an = [(hh + dh) / 2, (hd + dd) / 2, (hh + dd) / 2, v / 2]
    return [h, d, bo, an]


class StructureTests(unittest.TestCase):
    def test_relation_names(self):
        self.assertEqual(cycles.relation(1, -1), "i dominates")
        self.assertEqual(cycles.relation(-1, 1), "j dominates")
        self.assertEqual(cycles.relation(1, 1), "coexist")
        self.assertEqual(cycles.relation(-1, -1), "bistable")
        self.assertEqual(cycles.relation(math.nan, 1), "unknown")

    def test_invasion_matrix_has_a_zero_diagonal_and_is_column_shift_invariant(self):
        m = hawk_dove_bourgeois()
        shifted = [[m[i][j] + 7 * j for j in range(4)] for i in range(4)]  # add a constant to each column
        self.assertEqual(cycles.invasion_matrix(m), cycles.invasion_matrix(shifted))
        self.assertTrue(all(cycles.invasion_matrix(m)[i][i] == 0 for i in range(4)))

    def test_rock_paper_scissors_is_one_three_cycle(self):
        adv = cycles.invasion_matrix(rps())
        self.assertEqual(cycles.dominance_cycles(adv), [(0, 1, 2)])
        reverse = [[adv[j][i] for j in range(3)] for i in range(3)]  # who beats whom swapped
        self.assertEqual(cycles.dominance_cycles(reverse), [(0, 2, 1)])

    def test_four_type_cycle(self):
        # 1 beats 0, 2 beats 1, 3 beats 2, 0 beats 3; the diagonals are neutral.
        adv = [[0, -1, 0, 1], [1, 0, -1, 0], [0, 1, 0, -1], [-1, 0, 1, 0]]
        self.assertEqual(cycles.dominance_cycles(adv), [(0, 1, 2, 3)])

    def test_hawk_dove_bourgeois_has_no_cycle_and_bistable_conventions(self):
        adv = cycles.invasion_matrix(hawk_dove_bourgeois())
        self.assertEqual(cycles.dominance_cycles(adv), [])
        self.assertEqual(cycles.relation(adv[H][D], adv[D][H]), "coexist")      # C > V: Hawk and Dove mix
        self.assertEqual(cycles.relation(adv[B][H], adv[H][B]), "i dominates")  # Bourgeois beats Hawk
        self.assertEqual(cycles.relation(adv[B][D], adv[D][B]), "i dominates")  # and Dove
        self.assertEqual(cycles.relation(adv[B][A], adv[A][B]), "bistable")     # the two conventions
        br = cycles.best_response_path(adv)
        self.assertEqual(br["best_response"][B], B)  # pure Nash equilibrium
        self.assertEqual(br["best_response"][A], A)
        self.assertIn((H, D), br["cycles"])  # Hawk and Dove are each other's best invader

    def test_rps_best_response_cycle(self):
        br = cycles.best_response_path(cycles.invasion_matrix(rps()))
        self.assertEqual(br["cycles"], [(0, 1, 2)])

    def test_cycle_stability_from_the_determinant(self):
        for win, loss, expected in ((2, 1, "spirals in"), (1, 2, "spirals out"), (1, 1, "neutral")):
            adv = cycles.invasion_matrix(rps(win, loss))
            d, text = cycles.cycle_stability(adv, (0, 1, 2))
            self.assertAlmostEqual(d, win ** 3 - loss ** 3)
            self.assertTrue(text.startswith(expected), text)


class ReplicatorTests(unittest.TestCase):
    def test_stable_rps_settles_at_the_centre(self):
        x, status = cycles.replicator_run(cycles.invasion_matrix(rps(2, 1)), [0.6, 0.3, 0.1])
        self.assertEqual(status, "settled")
        for v in x:
            self.assertAlmostEqual(v, 1 / 3, places=3)

    def test_neutral_rps_keeps_oscillating(self):
        out = cycles.replicator_outcomes(cycles.invasion_matrix(rps(1, 1)), starts=3)
        self.assertEqual(out["oscillating"], 3)
        self.assertEqual(out["ends"], [])

    def test_hawk_dove_bourgeois_ends_in_one_convention(self):
        out = cycles.replicator_outcomes(cycles.invasion_matrix(hawk_dove_bourgeois()))
        self.assertEqual(out["oscillating"], 0)
        winners = {max(range(4), key=lambda k: e["state"][k]) for e in out["ends"]}
        self.assertEqual(winners, {B, A})
        self.assertTrue(all(max(e["state"]) > 0.99 for e in out["ends"]))
        self.assertEqual(sum(e["starts"] for e in out["ends"]), out["starts"])


class RotationTests(unittest.TestCase):
    @staticmethod
    def circle(period: float, step: int, n: int, order=(0, 1, 2)) -> dict[str, list[int]]:
        counts = {t: [] for t in TYPES}
        for k in range(n):
            phase = 2 * math.pi * k * step / period
            shares = [1 / 3 + 0.2 * math.cos(phase - 2 * math.pi * r / 3) for r in range(3)]
            for slot, idx in enumerate(order):
                counts[TYPES[idx]].append(round(10_000 * shares[slot]))
            counts[TYPES[3]].append(500)
        return counts

    def test_known_rotation_rate_and_sign(self):
        step, triple = 50, ("Hawk", "Dove", "Bourgeois")
        forward = cycles.rotation(self.circle(2000, step, 200), triple, step)
        self.assertAlmostEqual(forward, 0.5, delta=0.01)  # one turn per 2000 ticks
        backward = cycles.rotation(self.circle(2000, step, 200, order=(0, 2, 1)), triple, step)
        self.assertAlmostEqual(backward, -0.5, delta=0.01)

    def test_noise_has_no_rotation_on_average(self):
        rng = random.Random(3)
        values = []
        for _ in range(200):
            counts = {t: [rng.randint(20, 60) for _ in range(100)] for t in TYPES}
            values.append(cycles.rotation(counts, ("Hawk", "Dove", "Bourgeois"), 50))
        m, ci, _ = egta.mean_ci(values)
        self.assertLess(abs(m), ci + 0.01)

    def test_absent_triple_is_nan(self):
        counts = {t: [0] * 10 for t in TYPES}
        self.assertTrue(math.isnan(cycles.rotation(counts, ("Hawk", "Dove", "Bourgeois"), 50)))


# ----------------------------------------------------------------------------- synthetic runs

GENOME = {"Hawk": (3, 0), "Dove": (-3, 0), "Bourgeois": (0, 3), "AntiBourg": (0, -3)}  # (h_bias, h_owner)


def genome_row(tick: int, oid: int, kind: str) -> dict:
    bias, owner = GENOME[kind]
    return {"tick": tick, "id": oid, "parent_id": 0, "generation": 0, "h_bias": bias, "h_own_energy": 0,
            "h_opp_energy": 0, "h_owner": owner, "h_duration": 0}


def simulate_population(rng: random.Random, adv: list[list[float]], kinds: list[str], ticks: int = 20_000,
                        step: int = 50, n: int = 150, turnover: int = 15, s: float = 0.6, mu: float = 0.03):
    """Wright-Fisher-like turnover: every `step` ticks `turnover` random organisms die and as many are born, of
    type i with probability proportional to x_i (1 + s f_i) (f_i = sum_j adv[i][j] x_j), or of a random type with
    probability mu. Returns births and deaths rows."""
    births, deaths, alive, next_id = [], [], [], 1
    for k in range(n):
        kind = kinds[k % len(kinds)]
        births.append(genome_row(0, next_id, kind))
        alive.append((next_id, kind))
        next_id += 1
    for t in range(step // 2, ticks, step):
        x = [sum(1 for _, kind in alive if kind == c) / len(alive) for c in kinds]
        f = [sum(adv[i][j] * x[j] for j in range(len(kinds))) for i in range(len(kinds))]
        w = [x[i] * max(0.0, 1 + s * f[i]) for i in range(len(kinds))]
        for _ in range(turnover):
            oid, _ = alive.pop(rng.randrange(len(alive)))
            deaths.append({"tick": t, "id": oid})
        for _ in range(turnover):
            kind = rng.choice(kinds) if rng.random() < mu else rng.choices(kinds, weights=w)[0]
            births.append(genome_row(t, next_id, kind))
            alive.append((next_id, kind))
            next_id += 1
    return births, deaths


def write_csv(path: Path, rows: list[dict]) -> None:
    with path.open("w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def write_run(run: Path, payoff: list[list[float]], kinds: list[str], seed: int, s: float = 0.6,
              mode: str = "Physical", ticks: int = 20_000, contests: int = 1500) -> None:
    """A run whose fights pay payoff[i][j] (+ noise) to type i against type j and whose population follows
    simulate_population on the same game."""
    run.mkdir(parents=True)
    rng = random.Random(seed)
    m = [[payoff[TYPES.index(a)][TYPES.index(b)] for b in kinds] for a in kinds]
    births, deaths = simulate_population(rng, cycles.invasion_matrix(m), kinds, ticks=ticks, s=s)
    write_csv(run / "births.csv", births)
    write_csv(run / "deaths.csv", deaths)
    kind_of = {row["id"]: next(k for k, g in GENOME.items() if g == (row["h_bias"], row["h_owner"])) for row in births}
    ids = list(kind_of)
    rows = []
    for _ in range(contests):
        a, b = rng.sample(ids, 2)
        ia, ib = TYPES.index(kind_of[a]), TYPES.index(kind_of[b])
        rows.append({"tick": rng.randint(ticks // 2, ticks - 1), "kind": "fight", "a_id": a, "b_id": b,
                     "a_payoff": payoff[ia][ib] + rng.gauss(0, 0.5), "b_payoff": payoff[ib][ia] + rng.gauss(0, 0.5),
                     "a_died": 0, "b_died": 0})
    rows.sort(key=lambda r: r["tick"])
    write_csv(run / "contests.csv", rows)
    (run / "config.resolved.json").write_text(json.dumps({"contest": {"mode": mode}}))
    (run / "summary.json").write_text(json.dumps({"ticksRun": ticks}))


# Rock-paper-scissors on Hawk, Dove, Bourgeois: Dove beats Hawk, Bourgeois beats Dove, Hawk beats Bourgeois, so the
# population should run Hawk -> Dove -> Bourgeois -> Hawk. Anti-Bourgeois never appears.
RPS_GAME = [[5, 2, 8, 0], [8, 5, 2, 0], [2, 8, 5, 0], [0, 0, 0, 0]]


class LifeLogTests(unittest.TestCase):
    def test_type_counts_follow_births_and_deaths(self):
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp)
            write_csv(run / "births.csv", [genome_row(0, 1, "Hawk"), genome_row(0, 2, "Dove"),
                                           genome_row(120, 3, "Hawk"), genome_row(260, 4, "AntiBourg")])
            write_csv(run / "deaths.csv", [{"tick": 100, "id": 1}, {"tick": 250, "id": 3}])
            counts = cycles.type_counts(run, 0, 300, 50)  # alive at t if born <= t < died
            self.assertEqual(counts["Hawk"], [1, 1, 0, 1, 1, 0, 0])
            self.assertEqual(counts["Dove"], [1] * 7)
            self.assertEqual(counts["AntiBourg"], [0, 0, 0, 0, 0, 0, 1])
            self.assertEqual(counts["Bourgeois"], [0] * 7)

    def test_simulated_rps_population_rotates_in_the_predicted_direction(self):
        with tempfile.TemporaryDirectory() as tmp:
            values = []
            for seed in range(4):
                run = Path(tmp) / f"seed_{seed}"
                write_run(run, RPS_GAME, ["Hawk", "Dove", "Bourgeois"], seed, contests=50)
                counts = cycles.type_counts(run, 10_000, 20_000, 50)
                values.append(cycles.rotation(counts, ("Hawk", "Dove", "Bourgeois"), 50))
            self.assertTrue(all(v > 0.02 for v in values), values)

    def test_load_run_skips_matrix_mode(self):
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp) / "seed_1"
            write_run(run, RPS_GAME, ["Hawk", "Dove", "Bourgeois"], 1, mode="Matrix", contests=50)
            self.assertIsNone(cycles.load_run(run, 0.5, 5, 50))


class BatchTests(unittest.TestCase):
    def test_batch_end_to_end(self):
        with tempfile.TemporaryDirectory() as tmp:
            batch = Path(tmp) / "batch"
            conditions = {"full__rps": (RPS_GAME, ["Hawk", "Dove", "Bourgeois"], 0.6),
                          "full__baseline": (hawk_dove_bourgeois(), list(TYPES), 0.0)}
            for name, (game, kinds, s) in conditions.items():
                for seed in range(4):
                    write_run(batch / name / f"seed_{seed}", game, kinds, seed, s=s)
            (batch / "batch.json").write_text(json.dumps({"conditions": [{"name": n} for n in conditions]}))

            out = io.StringIO()
            with mock.patch.object(sys, "argv", ["cycles.py", str(batch), "--jobs", "1", "--boot", "200"]), \
                    contextlib.redirect_stdout(out):
                self.assertEqual(cycles.main(), 0)

            def no_nan(token):
                raise ValueError(f"non-standard JSON token {token}")

            data = json.loads((batch / "cycles.json").read_text(), parse_constant=no_nan)
            rps_res, hdb = data["full__rps"], data["full__baseline"]

            self.assertEqual([c["cycle"] for c in rps_res["cycles"]], ["Hawk -> Dove -> Bourgeois -> Hawk"])
            self.assertTrue(rps_res["cycles"][0]["clear"])
            self.assertGreater(rps_res["cycles"][0]["support"], 0.95)
            row = next(r for r in rps_res["rotation"] if r["triple"] == ["Hawk", "Dove", "Bourgeois"])
            self.assertEqual(row["predicted"], 1)
            self.assertGreater(row["turns_per_1000"][0], row["turns_per_1000"][1])  # CI above 0
            self.assertIsNone(rps_res["replicator"])  # AntiBourg absent: the 4x4 game is incomplete

            self.assertEqual(hdb["cycles"], [])
            ba = next(p for p in hdb["pairs"] if (p["i"], p["j"]) == ("Bourgeois", "AntiBourg"))
            self.assertEqual((ba["relation"], ba["clear"]), ("bistable", True))
            self.assertEqual(hdb["replicator"]["oscillating"], 0)

            ET.parse(batch / "cycles.svg")  # well-formed
            report = out.getvalue()
            self.assertIn("CYCLIC DOMINANCE: Hawk -> Dove -> Bourgeois -> Hawk", report)
            self.assertIn("Cyclic dominance in 1/2 conditions", report)
            self.assertIn("Who beats whom: baseline", (batch / "cycles.svg").read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
