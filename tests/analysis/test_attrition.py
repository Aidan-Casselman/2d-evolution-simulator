"""Tests for analysis/attrition.py: the re-implemented fight rules, how logged fights are read, the war of attrition
measures on hand-made and simulated fights, and a small synthetic batch end to end.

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
import attrition  # noqa: E402

M = 0.12  # metabolism of the default genome under make_config(): 0.05 + 0.01 * 2^2 + 0.0005 * 60


def make_config(value: float = 20.0, damage: float = 2.0, size: bool = False, diet: bool = False,
                energy_strength: float = 1.0) -> dict:
    return {
        "contest": {"enabled": True, "mode": "Physical",
                    "physical": {"damagePerTick": damage, "energyStrength": energy_strength, "retreatTicks": 5}},
        "food": {"value": value},
        "energy": {"baselineDrain": 0.05, "moveCostCoeff": 0.01, "senseCostCoeff": 0.0005},
        "size": {"enabled": size, "strengthExponent": 1, "metabolicExponent": 0.75},
        "diet": {"enabled": diet, "shape": 1},
        "reproduction": {"threshold": 100},
    }


def genome(bias: float = 0.0, own: float = 0.0, opp: float = 0.0, owner: float = 0.0, duration: float = 0.0,
           speed: float = 2.0, sensing: float = 60.0, size: float = 1.0, diet: float = 0.0) -> dict:
    return {"h_bias": bias, "h_own_energy": own, "h_opp_energy": opp, "h_owner": owner, "h_duration": duration,
            "speed": speed, "sensing": sensing, "size": size, "diet": diet}


def fight_row(rounds: int, a_held: bool, b_held: bool, winner: str | None, a_pay: float, b_pay: float,
              a_died: bool = False, b_died: bool = False, ea: float = 50.0, eb: float = 50.0,
              a_id: int = 1, b_id: int = 2, tick: int = 900) -> dict:
    """A contests.csv row for a food fight, as ContestLogger writes it (a = owner)."""
    return {"tick": str(tick), "kind": "fight", "food_id": "7", "a_id": str(a_id), "b_id": str(b_id),
            "a_strategy": "held" if a_held else "left", "b_strategy": "held" if b_held else "left",
            "winner_id": str({"a": a_id, "b": b_id}.get(winner, -1)),
            "a_payoff": repr(a_pay), "b_payoff": repr(b_pay),
            "a_died": "1" if a_died else "0", "b_died": "1" if b_died else "0",
            "duration": str(rounds), "a_start_energy": repr(ea), "b_start_energy": repr(eb)}


def simulate(rng: random.Random, config: dict, ga: dict, gb: dict, e0: float = 50.0, a_id: int = 1,
             b_id: int = 2, tick: int = 900) -> dict:
    """One fight played by the simulation's rules (PhysicalContests): each tick both pay metabolism, decide, and if
    both hold take damage; the holder eats when the other leaves; a fighter at 0 energy dies (of the damage, or of
    starvation before the round) and the survivor eats."""
    threshold = config["reproduction"]["threshold"]
    value = config["food"]["value"]
    ea = eb = e0
    ma, mb = attrition.metabolic_cost(config, ga), attrition.metabolic_cost(config, gb)

    def end(k: int, a_held: bool, b_held: bool, winner: str | None, a_dead: bool = False, b_dead: bool = False):
        a_pay = -e0 if a_dead else ea - e0 + (value if winner == "a" else 0)
        b_pay = -e0 if b_dead else eb - e0 + (value if winner == "b" else 0)
        return fight_row(k, a_held, b_held, winner, a_pay, b_pay, a_died=a_dead, b_died=b_dead,
                         a_id=a_id, b_id=b_id, tick=tick)

    def survivor(a_dead: bool, b_dead: bool) -> str | None:
        return None if a_dead and b_dead else "b" if a_dead else "a"

    k = 0
    while True:
        k += 1
        ea, eb = ea - ma, eb - mb
        if ea <= 0 or eb <= 0:  # starved since the last round: no decision, the survivor takes the food
            return end(k, ea > 0, eb > 0, survivor(ea <= 0, eb <= 0), ea <= 0, eb <= 0)
        a_hold = rng.random() < attrition.hold_probability(ga, ea / threshold, eb / threshold, +1, k - 1)
        b_hold = rng.random() < attrition.hold_probability(gb, eb / threshold, ea / threshold, -1, k - 1)
        if a_hold and b_hold:
            ea, eb = ea - attrition.damage(config, eb, ea), eb - attrition.damage(config, ea, eb)
            if ea <= 0 or eb <= 0:  # died of the damage
                return end(k, True, True, survivor(ea <= 0, eb <= 0), ea <= 0, eb <= 0)
            continue
        return end(k, a_hold, b_hold, "a" if a_hold else "b" if b_hold else None)


def population(n: int, duration: float, seed: int = 1, config: dict | None = None,
               owner_weight: float = 0.0) -> tuple[dict, list[dict], dict[int, dict]]:
    """n simulated fights between fighters whose persistence differs (bias uniform on [-1, 3])."""
    config = config or make_config()
    rng = random.Random(seed)
    fights, genomes = [], {}
    for i in range(n):
        ga = genome(bias=rng.uniform(-1, 3), duration=duration, owner=owner_weight)
        gb = genome(bias=rng.uniform(-1, 3), duration=duration, owner=owner_weight)
        a_id, b_id = 2 * i + 1, 2 * i + 2
        genomes[a_id], genomes[b_id] = ga, gb
        fights.append(attrition.parse_fight(simulate(rng, config, ga, gb, a_id=a_id, b_id=b_id), ga, gb))
    return config, fights, genomes


class RuleTests(unittest.TestCase):
    """The script's copies of the simulation's formulas."""

    def test_metabolism_without_and_with_body_size(self):
        self.assertAlmostEqual(attrition.metabolic_cost(make_config(), genome()), M)
        sized = attrition.metabolic_cost(make_config(size=True), genome(size=2.0))
        self.assertAlmostEqual(sized, 0.05 * 2 ** 0.75 + 0.01 * 2 * 4 + 0.03)

    def test_damage_scales_with_the_energy_ratio_and_is_clamped(self):
        cfg = make_config()
        self.assertAlmostEqual(attrition.damage(cfg, 50, 50), 2.0)
        self.assertAlmostEqual(attrition.damage(cfg, 100, 50), 4.0)
        self.assertAlmostEqual(attrition.damage(cfg, 1000, 1), 20.0)  # ratio capped at 10
        self.assertAlmostEqual(attrition.damage(cfg, 1, 1000), 0.2)  # and floored at 0.1
        self.assertAlmostEqual(attrition.damage(make_config(energy_strength=0), 100, 1), 2.0)

    def test_size_multiplies_damage_and_diet_shrinks_the_prize(self):
        self.assertEqual(attrition.strength_factor(make_config(), genome(size=2), genome()), 1.0)
        self.assertAlmostEqual(attrition.strength_factor(make_config(size=True), genome(size=2), genome()), 2.0)
        self.assertEqual(attrition.plant_gain(make_config(), genome(diet=0.25)), 20.0)
        self.assertAlmostEqual(attrition.plant_gain(make_config(diet=True), genome(diet=0.25)), 15.0)

    def test_hold_probability_is_the_evolved_rule(self):
        g = genome(bias=0.5, own=1.0, opp=-2.0, owner=0.3, duration=2.0)
        # 0.5 + 1 * 0.5 - 2 * 0.25 - 0.3 (intruder) + 2 * 4 / 10 = 1.0
        self.assertAlmostEqual(attrition.hold_probability(g, 0.5, 0.25, -1, 4), 1 / (1 + math.exp(-1.0)))
        self.assertAlmostEqual(attrition.hold_probability(g, 0.5, 0.25, -1, 4, duration=False),
                               1 / (1 + math.exp(-0.2)))

    def test_continue_probabilities_follow_the_energy_path(self):
        cfg = make_config()
        self.assertEqual(attrition.continue_probabilities(cfg, genome(), genome(), 50, 50, 3), [0.25] * 3)
        # Uneven fight: a (80) barely hurt, b (20) hurt 4x as hard; b's hold rule reads its own energy.
        p = attrition.continue_probabilities(cfg, genome(), genome(own=10), 80, 20, 2)
        ea, eb = 80 - M, 20 - M
        self.assertAlmostEqual(p[0], 0.5 * attrition.egta.sigmoid(10 * eb / 100))
        ea, eb = ea - 2 * eb / ea - M, eb - 2 * ea / eb - M
        self.assertAlmostEqual(p[1], 0.5 * attrition.egta.sigmoid(10 * eb / 100))

    def test_duration_weight_only_counts_from_round_two(self):
        g = genome(duration=5)
        with_memory = attrition.continue_probabilities(make_config(), g, g, 50, 50, 3)
        without = attrition.continue_probabilities(make_config(), g, g, 50, 50, 3, duration=False)
        self.assertAlmostEqual(with_memory[0], without[0])
        self.assertGreater(with_memory[1], without[1])
        self.assertGreater(with_memory[2], with_memory[1])


class ParseFightTests(unittest.TestCase):
    def test_someone_left(self):
        f = attrition.parse_fight(fight_row(3, True, False, "a", 1.0, -1.0), genome(), genome())
        self.assertEqual((f["ending"], f["decisions"], f["winner"]), ("quit", 3, "a"))

    def test_death_by_damage_is_censored_after_its_last_decision(self):
        f = attrition.parse_fight(fight_row(4, True, True, "a", 1.0, -50.0, b_died=True), genome(), genome())
        self.assertEqual((f["ending"], f["decisions"], f["winner"]), ("killed", 4, "a"))

    def test_death_between_rounds_had_no_decision_in_its_last_round(self):
        f = attrition.parse_fight(fight_row(4, False, True, "b", -50.0, 1.0, a_died=True), genome(), genome())
        self.assertEqual((f["ending"], f["decisions"], f["winner"]), ("external", 3, "b"))

    def test_no_winner(self):
        f = attrition.parse_fight(fight_row(2, False, False, None, -1.0, -1.0), genome(), genome())
        self.assertIsNone(f["winner"])


def hand_fights() -> list[dict]:
    """Four fights at V 20, damage 2, metabolism 0.12, start energies 50:
    1 round, owner holds, intruder leaves  ->  owner wins at no damage
    3 rounds, intruder wins                ->  2 exchanges each
    2 rounds, both leave in round 2        ->  no winner, 1 exchange each
    2 rounds, both hold, intruder dies     ->  owner wins, 2 exchanges, intruder loses its 50"""
    rows = [fight_row(1, True, False, "a", 20 - M, -M),
            fight_row(3, False, True, "b", -3 * M - 4, 20 - 3 * M - 4),
            fight_row(2, False, False, None, -2 * M - 2, -2 * M - 2),
            fight_row(2, True, True, "a", 20 - 2 * M - 4, -50.0, b_died=True)]
    return [attrition.parse_fight(r, genome(), genome()) for r in rows]


class FightStatsTests(unittest.TestCase):
    def setUp(self):
        self.s = attrition.fight_stats(hand_fights(), make_config(), max_round=4, min_at_risk=1)

    def test_hazard_counts_decisions_and_censors_deaths(self):
        self.assertEqual(self.s["at_risk"], [4, 3, 1, 0])
        self.assertEqual(self.s["events"], [1, 1, 1, 0])  # the killed fight never ends by a decision
        self.assertAlmostEqual(self.s["hazard"][0], 0.25)
        self.assertAlmostEqual(self.s["hazard"][1], 1 / 3)
        self.assertTrue(math.isnan(self.s["hazard"][3]))

    def test_first_round_hold_rates_and_length(self):
        self.assertEqual(self.s["round1_hold_owner"], 1.0)
        self.assertEqual(self.s["round1_hold_intruder"], 0.75)
        self.assertEqual(self.s["mean_rounds"], 2.0)
        self.assertEqual(self.s["ended_round1"], 0.25)

    def test_outcome_shares(self):
        self.assertEqual(self.s["death_share"], 0.25)
        self.assertEqual(self.s["no_winner_share"], 0.25)
        self.assertAlmostEqual(self.s["owner_win_share"], 2 / 3)
        self.assertAlmostEqual(self.s["convention_strength"], 1 / 3)
        self.assertTrue(math.isnan(self.s["stronger_win_share"]))  # every fight was even

    def test_rent_dissipation_and_its_parts(self):
        # Lost: 20 unclaimed + 16 damage to survivors + 50 for the dead, of 4 x 20 contested.
        self.assertAlmostEqual(self.s["dissipation"], 86 / 80)
        self.assertAlmostEqual(self.s["dissipation_unclaimed"], 20 / 80)
        self.assertAlmostEqual(self.s["dissipation_damage"], 16 / 80)
        self.assertAlmostEqual(self.s["dissipation_deaths"], 50 / 80)

    def test_cost_per_round(self):
        self.assertAlmostEqual(self.s["damage_per_round"], 2.0)  # survivors: 16 over 8 exchanges
        self.assertAlmostEqual(self.s["cost_per_round"], 66 / 10)  # plus the death, over all 10 fighter-exchanges
        self.assertAlmostEqual(self.s["zero_exchange_residual"], 0.0)

    def test_role_and_fighting_ability(self):
        rows = [fight_row(1, True, False, "a", 20 - M, -M, ea=60, eb=40),
                fight_row(1, False, True, "b", -M, 20 - M, ea=30, eb=40)]
        cfg = make_config(size=True)
        fights = [attrition.parse_fight(rows[0], genome(size=2), genome(size=1)),
                  attrition.parse_fight(rows[1], genome(size=1), genome(size=1))]
        s = attrition.fight_stats(fights, cfg, max_round=4)
        self.assertEqual(s["owner_richer_share"], 0.5)
        self.assertEqual(s["owner_bigger_share"], 1.0)  # only the fight with unequal sizes counts
        self.assertEqual(s["stronger_win_share"], 1.0)


class SimulatedPopulationTests(unittest.TestCase):
    """The method on fights simulated by the simulation's own rules."""

    @classmethod
    def setUpClass(cls):
        cls.memoryless = attrition.fight_stats(population(20000, duration=0.0)[1], make_config(), max_round=10)

    def test_checks_pass_on_fights_played_by_the_rules(self):
        s = self.memoryless
        self.assertAlmostEqual(s["obs_exp_rule"], 1.0, delta=0.03)
        self.assertLess(s["zero_exchange_residual"], 1e-9)
        self.assertAlmostEqual(s["damage_per_round"], 2.0, places=6)  # equal fighters take exactly c per exchange

    def test_falling_hazard_from_mixed_persistence_is_not_a_sunk_cost(self):
        s = self.memoryless
        self.assertGreater(s["hazard"][0], s["hazard"][4] + 0.1)  # the population hazard falls...
        self.assertAlmostEqual(s["obs_exp_free"], 1.0, delta=0.03)  # ...exactly as memoryless rules predict

    def test_a_real_duration_effect_is_detected(self):
        persist = attrition.fight_stats(population(20000, duration=4.0, seed=2)[1], make_config(), max_round=10)
        give_up = attrition.fight_stats(population(20000, duration=-4.0, seed=3)[1], make_config(), max_round=10)
        self.assertLess(persist["obs_exp_free"], 0.95)
        self.assertGreater(give_up["obs_exp_free"], 1.05)
        self.assertAlmostEqual(persist["obs_exp_rule"], 1.0, delta=0.03)
        self.assertEqual(attrition.verdict_memory({"obs_exp_free": (persist["obs_exp_free"], 0.01, 30)})[:9],
                         "sunk-cost")

    def test_dissipation_parts_add_up(self):
        s = self.memoryless
        self.assertAlmostEqual(s["dissipation"], s["dissipation_unclaimed"] + s["dissipation_damage"]
                               + s["dissipation_deaths"])

    def test_owner_weight_shows_as_a_convention(self):
        s = attrition.fight_stats(population(3000, duration=0.0, owner_weight=3.0)[1], make_config(), max_round=10)
        self.assertGreater(s["owner_win_share"], 0.8)
        self.assertEqual(attrition.convention(s["owner_win_share"]), "Bourgeois")


class SummaryTests(unittest.TestCase):
    def test_implied_extra_cost_inverts_the_ess(self):
        self.assertAlmostEqual(attrition.implied_extra_cost(20, 2, 20 / 25), 3.0)
        self.assertTrue(math.isnan(attrition.implied_extra_cost(20, 2, 0.0)))

    def test_one_extra_cost_is_recovered_across_prizes_and_damages(self):
        pairs = [(20, 2), (10, 2), (40, 2), (20, 1), (20, 4)]
        conditions = {f"V{V}c{c}": {"V": V, "c": c, "p_even": (V / (V + c + 3.0), 0.01, 30)} for V, c in pairs}
        fit = attrition.fit_extra_cost(conditions)
        self.assertAlmostEqual(fit["k"], 3.0, delta=0.011)
        self.assertLess(fit["rmse"], 1e-3)
        self.assertGreater(fit["rmse_damage_only"], 0.05)
        same = {n: {"V": 20, "c": 2, "p_even": (0.8, 0.01, 30)} for n in ("a", "b")}
        self.assertIsNone(attrition.fit_extra_cost(same))

    def test_convention_thresholds(self):
        self.assertEqual(attrition.convention(0.61), "Bourgeois")
        self.assertEqual(attrition.convention(0.39), "anti-Bourgeois")
        self.assertEqual(attrition.convention(0.5), "none")
        self.assertEqual(attrition.convention(math.nan), "none")

    def test_pearson(self):
        self.assertAlmostEqual(attrition.pearson([1, 2, 3, 4, 5], [2, 4, 6, 8, 10]), 1.0)
        self.assertAlmostEqual(attrition.pearson([1, 2, 3, 4, 5], [5, 4, 3, 2, 1]), -1.0)
        self.assertTrue(math.isnan(attrition.pearson([1, 2, 3, 4], [1, 2, 3, 4])))  # too few runs
        self.assertTrue(math.isnan(attrition.pearson([1, 1, 1, 1, 1], [1, 2, 3, 4, 5])))

    def test_standardised_slopes(self):
        x1 = [1, -1, 1, -1] * 5
        x2 = [1, 1, -1, -1] * 5  # orthogonal to x1
        y = [2 * a + b for a, b in zip(x1, x2)]
        b1, b2 = attrition.standardised_slopes(y, x1, x2)
        self.assertAlmostEqual(b1, 2 / math.sqrt(5))
        self.assertAlmostEqual(b2, 1 / math.sqrt(5))
        self.assertTrue(math.isnan(attrition.standardised_slopes(y[:5], x1[:5], x2[:5])[0]))

    def test_summary_counts_conventions_and_keeps_the_mean_honest(self):
        cfg = make_config()
        runs = []
        for seed, owner in ((1, 3.0), (2, 3.0), (3, -3.0)):
            stats = attrition.fight_stats(population(1500, 0.0, seed, owner_weight=owner)[1], cfg, max_round=10)
            evolved = {k: 0.0 for k in attrition.EVOLVED} | {"p_even": 0.8}
            runs.append({"run": f"seed_{seed}", "config": cfg, "stats": stats, "evolved": evolved})
        res = attrition.summarise(runs, max_round=10)
        self.assertEqual(res["conventions"], {"Bourgeois": 2, "anti-Bourgeois": 1, "none": 0})
        self.assertGreater(res["convention_strength"][0], 0.5)  # each run is strongly conventional...
        self.assertLess(abs(res["owner_win_share"][0] - 0.5), 0.35)  # ...though the mean share looks undecided
        k, lo, hi = res["implied_k"]
        self.assertAlmostEqual(k, 3.0)
        self.assertTrue(math.isnan(lo) or lo <= k <= hi)
        self.assertEqual(len(res["per_run"]), 3)

    def test_verdicts(self):
        self.assertTrue(attrition.verdict_memory({"obs_exp_free": (1.0, 0.03, 30)}).startswith("memoryless"))
        self.assertTrue(attrition.verdict_memory({"obs_exp_free": (1.1, 0.03, 30)}).startswith("fighters give up"))
        self.assertTrue(attrition.verdict_memory({"obs_exp_free": (1.1, math.nan, 1)}).startswith("needs"))
        both_up = {"te_winner": (0.1, 0.01, 30), "te_loser": (0.12, 0.01, 30)}
        mutual = {"te_winner": (-0.1, 0.01, 30), "te_loser": (0.12, 0.01, 30)}
        self.assertTrue(attrition.verdict_assessment(both_up).startswith("self-assessment"))
        self.assertTrue(attrition.verdict_assessment(mutual).startswith("mutual"))
        split = {"runs": 30, "conventions": {"Bourgeois": 15, "anti-Bourgeois": 14, "none": 1}}
        self.assertIn("accident of history", attrition.verdict_convention(split))
        undecided = {"runs": 30, "conventions": {"Bourgeois": 5, "anti-Bourgeois": 5, "none": 20}}
        self.assertTrue(attrition.verdict_convention(undecided).startswith("most runs have no"))

    def test_short_names(self):
        self.assertEqual(attrition.short_name("full__food.value_10"), "food.value = 10")
        self.assertEqual(attrition.short_name("full__food.spawnRate-1.5__food.patchCount-0", compact=True),
                         "spawnRate = 1.5, patchCount = 0")
        self.assertEqual(attrition.short_name("full__baseline"), "baseline")


# ----------------------------------------------------------------------------- a synthetic batch, end to end

GENOME_COLUMNS = ["h_bias", "h_own_energy", "h_opp_energy", "h_owner", "h_duration", "speed", "sensing", "size", "diet"]


def write_csv(path: Path, rows: list[dict]) -> None:
    with path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


def write_run(run: Path, config: dict, seed: int, n: int = 400) -> None:
    run.mkdir(parents=True)
    _, fights, genomes = population(n, 0.0, seed, config, owner_weight=2.0 if seed % 2 else -2.0)
    rng = random.Random(seed)
    rows = [simulate(rng, config, genomes[2 * i + 1], genomes[2 * i + 2], a_id=2 * i + 1, b_id=2 * i + 2)
            for i in range(n)]
    rows.append(fight_row(1, True, False, "a", 1.0, -1.0, tick=100))  # early: outside the late half
    rows.append({**rows[0], "kind": "attack"})  # not a food fight
    write_csv(run / "contests.csv", rows)
    write_csv(run / "births.csv", [{"tick": 0, "id": i, "parent_id": 0, "generation": 0,
                                    **{k: g[k] for k in GENOME_COLUMNS}} for i, g in genomes.items()])
    write_csv(run / "organisms.csv", [{"tick": t, "id": i, **{k: g[k] for k in attrition.WEIGHTS}}
                                      for t in (200, 800) for i, g in list(genomes.items())[:50]])
    (run / "config.resolved.json").write_text(json.dumps(config))
    (run / "summary.json").write_text(json.dumps({"ticksRun": 1000}))


class BatchTests(unittest.TestCase):
    def test_load_run_reads_late_fights_only(self):
        with tempfile.TemporaryDirectory() as tmp:
            run = Path(tmp) / "seed_1"
            write_run(run, make_config(), seed=1, n=50)
            r = attrition.load_run(run, late=0.5, max_round=10)
            self.assertEqual(r["stats"]["fights"], 50)
            self.assertFalse(math.isnan(r["evolved"]["p_even"]))
            matrix = make_config()
            matrix["contest"]["mode"] = "Matrix"
            (run / "config.resolved.json").write_text(json.dumps(matrix))
            self.assertIsNone(attrition.load_run(run, late=0.5, max_round=10))

    def test_batch_writes_strict_json_and_three_figures(self):
        with tempfile.TemporaryDirectory() as tmp:
            batch = Path(tmp) / "batch"
            names = {"full__baseline": make_config(), "full__food.value_40": make_config(value=40)}
            for name, cfg in names.items():
                for seed in (1, 2):
                    write_run(batch / name / f"seed_{seed}", cfg, seed)
            (batch / "batch.json").write_text(json.dumps({"conditions": [{"name": n} for n in names]}))

            out = io.StringIO()
            with mock.patch.object(sys, "argv", ["attrition.py", str(batch), "--jobs", "1"]), \
                    contextlib.redirect_stdout(out):
                self.assertEqual(attrition.main(), 0)

            def no_nan(token):
                raise ValueError(f"non-standard JSON token {token}")

            data = json.loads((batch / "attrition.json").read_text(), parse_constant=no_nan)
            self.assertEqual(set(data["conditions"]), set(names))
            self.assertIsNotNone(data["extra_cost_fit"])  # the food value differs between conditions
            for figure in ("attrition_persistence.svg", "attrition_hazard.svg", "attrition_conventions.svg"):
                ET.parse(batch / figure)  # well-formed
            report = out.getvalue()
            for section in ("1. Persistence", "2. No sunk costs", "3. Rent dissipation", "4. Ownership conventions",
                            "5. Assessment", "One extra cost per round"):
                self.assertIn(section, report)

    def test_default_condition_from_the_batch_manifest(self):
        with tempfile.TemporaryDirectory() as tmp:
            batch = Path(tmp)
            base = batch / "full.json"
            base.write_text(json.dumps({"food": {"spawnRate": 3, "patchCount": 32}}))
            conditions = [{"name": f"full__food.spawnRate-{r}__food.patchCount-{p}", "config": str(base),
                           "sweep": {"food.spawnRate": r, "food.patchCount": p}}
                          for r in ("1.5", "3") for p in ("0", "32")]
            (batch / "batch.json").write_text(json.dumps({"conditions": conditions}))
            names = [c["name"] for c in conditions]
            self.assertEqual(attrition.default_condition(batch, names), "full__food.spawnRate-3__food.patchCount-32")
            self.assertIsNone(attrition.default_condition(batch / "missing", names))


if __name__ == "__main__":
    unittest.main()
