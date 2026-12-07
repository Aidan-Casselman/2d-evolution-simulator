#!/usr/bin/env python3
"""War of attrition analysis of the physical food fights.

    python analysis/attrition.py results/<batch or run> [--late 0.5] [--max-round 10] [--jobs N] [--reference NAME]

A physical food fight is played in rounds. Each round both fighters hold or leave; while both hold, each takes
damage. Holding on is the only weapon, so this is a war of attrition (Maynard Smith 1974; Bishop & Cannings 1978)
with damage as the cost of time. This script checks the model's textbook predictions against the logged fights from
the late part of each run (contests.csv, kind "fight", where a = the owner, who reached the food first, and
b = the intruder) and the fighters' genomes (births.csv). Needs runs made with the contest log on (--contest-log).

1. Persistence. In the symmetric war of attrition with prize V and cost c per round in which both hold, the ESS
   holds each round with probability p* = V / (V + c): every round it is indifferent between holding and leaving.
   Fights then end each round with probability 1 - p*^2. Measured:
   - the evolved P(hold) at an even fight (organisms.csv snapshots: both fighters at half the reproduction
     threshold, role-neutral; the same P(hold) that sensitivity.py reports);
   - the hold rates of owners and intruders in round 1.
   The implied extra cost per round, k = V (1 - p) / p - c, is what the organisms behave as if a round cost on
   top of the damage. If one k fits every food value and damage setting, the war of attrition explains how
   persistence responds to them. The realised cost per round (damage taken, plus energy lost by fighters who died)
   gives a benchmark with no free parameter: V / (V + realised cost).
2. No sunk costs. ESS persistence is memoryless: the chance of quitting does not depend on how long the fight has
   gone on (no Concorde effect), so durations are geometric. Measured: the hazard that a decision ends the fight in
   round k (fights ended by a death are censored), against the hazard the fighters' own evolved rules predict with
   their duration weight set to 0. A mixed population has a falling hazard even if nobody's persistence changes:
   the pairs still fighting in round 8 are the persistent ones. A falling hazard is therefore a sunk-cost effect
   only if it falls faster than this expectation. The evolved duration weight itself is reported too.
3. Rent dissipation. At the ESS a fight is worth nothing on average: the two fighters together lose about as much
   as the food is worth. Measured: R = (value - net gain of both fighters) / value. Metabolism is added back (it is
   paid whether fighting or not), and a death counts as the loss of the fighter's whole start energy.
   R = 1 is full dissipation, R = 0 a fight settled at no cost, and R > 1 means fights destroy more than the food
   is worth. R is split into food left unclaimed (both left), damage taken by survivors, and energy lost by the dead.
4. Ownership conventions. When both fighters can see an asymmetry that says nothing about fighting ability (who got
   there first), the war of attrition has two conventional ESSs that settle fights without escalating: owners win
   (Bourgeois) or intruders win (anti-Bourgeois, "paradoxical"). Which one a population adopts is an accident of
   history (Maynard Smith & Parker 1976; Hammerstein & Parker 1982). A mean over runs would average the two away,
   so each run is classified from the share of decided fights its owners win: above 0.6 Bourgeois, below 0.4
   anti-Bourgeois, otherwise none. Convention strength |2 x owner share - 1| is then correlated, across the runs
   of a condition, with what the fights cost (R, length, deaths): conventions should make fights cheaper. Also
   shown: whether the role is in fact uncorrelated with fighting ability (owners richer / bigger in about half the
   fights).
5. Assessment. When the asymmetry is in fighting ability (energy, since damage scales with the energy ratio),
   Taylor & Elwood (2003) apply. Pure self-assessment predicts fight length rising with the loser's energy only;
   mutual assessment predicts it rising with the loser's energy and falling with the winner's. Fights here are
   simultaneous rounds that last until either fighter quits, so self-assessment lengthens a fight with either
   fighter's energy. Measured: a standardised regression of log fight length on the winner's and the loser's start
   energy (decided fights without deaths), the share won by the fighter with more energy, and the evolved own- and
   opponent-energy weights.

Two numbers check this script against the simulation and should be about 0 and 1:
- the damage left over in fights with no exchange (tests the metabolism formula);
- observed / expected endings under the fighters' full rules (tests the hold rule and the energy path).

Writes attrition.txt (printed), attrition.json, and three figures in the batch (or run) folder:
- attrition_persistence.svg: P(hold) against V/c with the war of attrition's predictions. Only when the batch
  varies the food value or the damage.
- attrition_hazard.svg: hazard by round, observed vs memoryless expectation.
- attrition_conventions.svg: each run's convention, and convention strength vs dissipation.
Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import os
import statistics as st
import sys
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
from html import escape
from pathlib import Path

import egta  # same folder: log finding, sigmoid, CIs, condition discovery

WEIGHTS = ("h_bias", "h_own_energy", "h_opp_energy", "h_owner", "h_duration")
GENOME_KEYS = WEIGHTS + ("speed", "sensing", "size", "diet")
NAN = math.nan
CONVENTION = 0.6  # owners win more than this share of decided fights: Bourgeois; less than 1 - this: anti-Bourgeois

# Per-run numbers that are averaged over runs (mean with 95% CI) for each condition.
RUN_STATS = ("fights", "mean_rounds", "ended_round1", "round1_hold_owner", "round1_hold_intruder",
             "death_share", "no_winner_share", "owner_win_share", "convention_strength", "owner_richer_share",
             "owner_bigger_share", "stronger_win_share", "dissipation", "dissipation_unclaimed", "dissipation_damage",
             "dissipation_deaths", "damage_per_round", "cost_per_round", "te_winner", "te_loser", "obs_exp_free",
             "obs_exp_rule", "zero_exchange_residual")
EVOLVED = WEIGHTS + ("p_even", "p_even_owner", "p_even_intruder")
PER_RUN = ("owner_win_share", "convention_strength", "dissipation", "mean_rounds", "death_share")

# Figures: validated categorical slots 1-2 (light mode), a recessive grey, text and grid tokens.
BLUE, ORANGE, GREY = "#257de0", "#f47230", "#9c9c9c"
TEXT, TEXT_2, GRID, BAND = "#1f1f1f", "#5c5c5c", "#e3e3e3", "#f2f2f2"
FONT = "font-family='Helvetica, Arial, sans-serif'"


# ----------------------------------------------------------------------------- the simulation's fight rules

def metabolic_cost(config: dict, g: dict) -> float:
    """Energy paid per tick, fighting or not (Metabolism.CostPerTick)."""
    e = config["energy"]
    move = e["moveCostCoeff"] * g["speed"] ** 2
    sense = e["senseCostCoeff"] * g["sensing"]
    if config["size"]["enabled"]:
        z = g["size"]
        return e["baselineDrain"] * z ** config["size"]["metabolicExponent"] + move * z + sense
    return e["baselineDrain"] + move + sense


def damage(config: dict, attacker: float, defender: float) -> float:
    """Damage per round from a fighter with energy `attacker` to one with `defender` (PhysicalContests.Damage)."""
    p = config["contest"]["physical"]
    if p["energyStrength"] == 0:
        return p["damagePerTick"]
    ratio = min(max(attacker / max(defender, 1e-6), 0.1), 10)
    return p["damagePerTick"] * ratio ** p["energyStrength"]


def strength_factor(config: dict, attacker: dict, defender: dict) -> float:
    """Body-size multiplier on damage (BodySize.StrengthFactor)."""
    if not config["size"]["enabled"]:
        return 1.0
    return (attacker["size"] / defender["size"]) ** config["size"]["strengthExponent"]


def plant_gain(config: dict, g: dict) -> float:
    """Energy a fighter would get from the food (Diet.PlantGain)."""
    value = config["food"]["value"]
    diet = config.get("diet") or {}
    if diet.get("enabled"):
        return value * (1 - g["diet"]) ** diet["shape"]
    return value


def hold_probability(g: dict, own: float, opp: float, role: int, elapsed: int, duration: bool = True) -> float:
    """P(hold) this round (Behaviour.HoldProbability). Energies are already divided by the reproduction threshold;
    role is +1 for the owner, -1 for the intruder; elapsed is the round number - 1."""
    x = g["h_bias"] + g["h_own_energy"] * own + g["h_opp_energy"] * opp + g["h_owner"] * role
    if duration:
        x += g["h_duration"] * elapsed / 10
    return egta.sigmoid(x)


def continue_probabilities(config: dict, ga: dict, gb: dict, ea: float, eb: float, rounds: int,
                           duration: bool = True) -> list[float]:
    """P(both hold) in each of the first `rounds` rounds of a fight (a = owner), given that both held in every
    earlier round. That condition fixes the energy path: every tick both pay metabolism, then decide, then (both
    holding) take damage computed from their energies before the hit. Round 1 is the tick after the fight started.
    With duration=False the fighters' duration weights are ignored (the memoryless counterfactual)."""
    threshold = config["reproduction"]["threshold"]
    ma, mb = metabolic_cost(config, ga), metabolic_cost(config, gb)
    fab, fba = strength_factor(config, ga, gb), strength_factor(config, gb, ga)
    out = []
    for k in range(rounds):
        ea, eb = ea - ma, eb - mb
        pa = hold_probability(ga, ea / threshold, eb / threshold, +1, k, duration)
        pb = hold_probability(gb, eb / threshold, ea / threshold, -1, k, duration)
        out.append(pa * pb)
        ea, eb = ea - damage(config, eb, ea) * fba, eb - damage(config, ea, eb) * fab
    return out


# ----------------------------------------------------------------------------- one run

def parse_fight(row: dict, ga: dict, gb: dict) -> dict:
    """One logged food fight. How it ended decides which of its rounds were decisions:
    quit      someone left in the last round (nobody died): every round was a decision, the last one the event.
    killed    both held in the last round and someone died of the damage: every round was a decision, none ended it
              by choice (censored).
    external  a fighter died between rounds (starvation): the last round had no decision (censored)."""
    a_held, b_held = row["a_strategy"] == "held", row["b_strategy"] == "held"
    a_died, b_died = row["a_died"] == "1", row["b_died"] == "1"
    if a_died or b_died:
        ending = "killed" if a_held and b_held else "external"
    else:
        ending = "quit"
    rounds = int(row["duration"])
    winner_id = int(row["winner_id"])
    winner = "a" if winner_id == int(row["a_id"]) else "b" if winner_id == int(row["b_id"]) else None
    return {"rounds": rounds, "ending": ending, "decisions": rounds - 1 if ending == "external" else rounds,
            "a_held": a_held, "b_held": b_held, "a_died": a_died, "b_died": b_died, "winner": winner,
            "a_payoff": float(row["a_payoff"]), "b_payoff": float(row["b_payoff"]),
            "a_energy": float(row["a_start_energy"]), "b_energy": float(row["b_start_energy"]),
            "ga": ga, "gb": gb}


def standardised_slopes(y: list[float], x1: list[float], x2: list[float]) -> tuple[float, float]:
    """Standardised coefficients (beta1, beta2) of the least-squares regression of y on x1 and x2."""
    n = len(y)
    if n < 10:
        return NAN, NAN

    def z(v: list[float]) -> list[float] | None:
        m, s = st.fmean(v), st.pstdev(v)
        return [(a - m) / s for a in v] if s > 0 else None

    zy, z1, z2 = z(y), z(x1), z(x2)
    if zy is None or z1 is None or z2 is None:
        return NAN, NAN
    r12 = sum(a * b for a, b in zip(z1, z2)) / n
    ry1 = sum(a * b for a, b in zip(zy, z1)) / n
    ry2 = sum(a * b for a, b in zip(zy, z2)) / n
    det = 1 - r12 * r12
    if det < 1e-9:
        return NAN, NAN
    return (ry1 - r12 * ry2) / det, (ry2 - r12 * ry1) / det


def share(k: float, n: float) -> float:
    return k / n if n else NAN


def fight_stats(fights: list[dict], config: dict, max_round: int, min_at_risk: int = 20) -> dict:
    """Everything one run's late fights say (see the module docstring for each measure)."""
    K = max_round
    at_risk, events = [0] * (K + 1), [0] * (K + 1)  # index = round 1..K; K pools K and later
    exp_free, exp_rule = [0.0] * (K + 1), [0.0] * (K + 1)  # expected endings: memoryless / full rule
    first = {"a": [0, 0], "b": [0, 0]}  # round 1: [held, decided]
    value = unclaimed = dead_loss = surv_damage = surv_exchanges = all_exchanges = 0.0
    zero_residuals: list[float] = []
    decided = owner_wins = stronger_n = stronger_wins = with_death = ended_round1 = 0
    richer_n = owner_richer = bigger_n = owner_bigger = 0
    te_rounds: list[float] = []
    te_winner: list[float] = []
    te_loser: list[float] = []

    for f in fights:
        ga, gb, n = f["ga"], f["gb"], f["decisions"]

        # 2. Hazard of a decision ending, by round, against the fighters' own rules.
        if n > 0:
            rule = continue_probabilities(config, ga, gb, f["a_energy"], f["b_energy"], n, duration=True)
            free = continue_probabilities(config, ga, gb, f["a_energy"], f["b_energy"], n, duration=False)
            for k in range(1, n + 1):
                at_risk[min(k, K)] += 1
                exp_rule[min(k, K)] += 1 - rule[k - 1]
                exp_free[min(k, K)] += 1 - free[k - 1]
            if f["ending"] == "quit":
                events[min(n, K)] += 1
            # 1. Round-1 hold rates. Both held every round before the last decision, and in the last one unless
            # someone quit.
            for side in ("a", "b"):
                last = f[side + "_held"] if f["ending"] == "quit" else True
                first[side][0] += 1 if n > 1 else int(last)
                first[side][1] += 1
        if f["ending"] == "quit" and f["rounds"] == 1:
            ended_round1 += 1

        # 3. Rent dissipation, with metabolism added back to the survivors and deaths at their start energy.
        gains = {"a": plant_gain(config, ga), "b": plant_gain(config, gb)}
        prize = gains[f["winner"]] if f["winner"] else (gains["a"] + gains["b"]) / 2
        value += prize
        if f["winner"] is None:
            unclaimed += prize
        exchanges = f["rounds"] if f["ending"] == "killed" else f["rounds"] - 1
        for side, g in (("a", ga), ("b", gb)):
            all_exchanges += exchanges
            if f[side + "_died"]:
                dead_loss += f[side + "_energy"]
                continue
            gain = prize if f["winner"] == side else 0.0
            taken = gain - (f[side + "_payoff"] + metabolic_cost(config, g) * f["rounds"])
            surv_damage += taken
            surv_exchanges += exchanges
            if exchanges == 0:
                zero_residuals.append(abs(taken))
        with_death += f["a_died"] or f["b_died"]

        # 4. Is the owner role related to fighting ability?
        if f["a_energy"] != f["b_energy"]:
            richer_n += 1
            owner_richer += f["a_energy"] > f["b_energy"]
        if config["size"]["enabled"] and ga["size"] != gb["size"]:
            bigger_n += 1
            owner_bigger += ga["size"] > gb["size"]

        # 4-5. Who wins: role, and energy as fighting ability.
        if f["winner"]:
            decided += 1
            owner_wins += f["winner"] == "a"
            if f["a_energy"] != f["b_energy"]:
                stronger_n += 1
                stronger_wins += (f["winner"] == "a") == (f["a_energy"] > f["b_energy"])
            if f["ending"] == "quit":
                w, l = ("a", "b") if f["winner"] == "a" else ("b", "a")
                te_rounds.append(math.log(f["rounds"]))
                te_winner.append(f[w + "_energy"])
                te_loser.append(f[l + "_energy"])

    total = len(fights)
    beta_w, beta_l = standardised_slopes(te_rounds, te_winner, te_loser)
    lost = unclaimed + surv_damage + dead_loss
    owner_share = share(owner_wins, decided)

    def hazard(counts: list[float]) -> list[float]:
        return [counts[k] / at_risk[k] if at_risk[k] >= min_at_risk else NAN for k in range(1, K + 1)]

    return {
        "fights": total,
        "mean_rounds": st.fmean(f["rounds"] for f in fights) if fights else NAN,
        "ended_round1": share(ended_round1, total),
        "round1_hold_owner": share(*first["a"]),
        "round1_hold_intruder": share(*first["b"]),
        "death_share": share(with_death, total),
        "no_winner_share": share(total - decided, total),
        "owner_win_share": owner_share,
        "convention_strength": abs(2 * owner_share - 1),
        "owner_richer_share": share(owner_richer, richer_n),
        "owner_bigger_share": share(owner_bigger, bigger_n),
        "stronger_win_share": share(stronger_wins, stronger_n),
        "dissipation": share(lost, value),
        "dissipation_unclaimed": share(unclaimed, value),
        "dissipation_damage": share(surv_damage, value),
        "dissipation_deaths": share(dead_loss, value),
        "damage_per_round": share(surv_damage, surv_exchanges),
        "cost_per_round": share(surv_damage + dead_loss, all_exchanges),
        "te_winner": beta_w,
        "te_loser": beta_l,
        "obs_exp_free": share(sum(events), sum(exp_free)),
        "obs_exp_rule": share(sum(events), sum(exp_rule)),
        "zero_exchange_residual": max(zero_residuals) if zero_residuals else NAN,
        "hazard": hazard(events),
        "hazard_free": hazard(exp_free),
        "hazard_rule": hazard(exp_rule),
        "at_risk": at_risk[1:],
        "events": events[1:],
    }


def evolved_strategy(rows: list[dict]) -> dict:
    """Mean hold-rule weights of the living population (organisms.csv rows), and P(hold) at an even fight: both at
    half the reproduction threshold, round 1; role-neutral, as owner and as intruder."""
    if not rows:
        return {k: NAN for k in EVOLVED}
    out = {k: st.fmean(float(r[k]) for r in rows) for k in WEIGHTS}

    def even(r: dict, role: int) -> float:
        return egta.even_fight_probability(float(r["h_bias"]), float(r["h_own_energy"]), float(r["h_opp_energy"]),
                                           float(r["h_owner"]), role)

    out["p_even"] = st.fmean(even(r, 0) for r in rows)
    out["p_even_owner"] = st.fmean(even(r, +1) for r in rows)
    out["p_even_intruder"] = st.fmean(even(r, -1) for r in rows)
    return out


def load_run(run: Path, late: float, max_round: int) -> dict | None:
    """One run's fight statistics and evolved strategy, from the last `late` fraction of the run."""
    contests_path, births_path = egta.find_log(run, "contests.csv"), egta.find_log(run, "births.csv")
    if contests_path is None or births_path is None:
        return None
    config = json.loads((run / "config.resolved.json").read_text())
    if config["contest"]["mode"].lower() != "physical":
        return None
    summary = json.loads((run / "summary.json").read_text())
    cutoff = summary["ticksRun"] * (1 - late)

    genomes: dict[int, dict] = {}
    with egta.open_log(births_path) as f:
        for row in csv.DictReader(f):
            genomes[int(row["id"])] = {k: float(row[k]) for k in GENOME_KEYS if k in row}

    fights = []
    with egta.open_log(contests_path) as f:
        for row in csv.DictReader(f):
            if row["kind"] != "fight" or int(row["tick"]) < cutoff:
                continue
            ga, gb = genomes.get(int(row["a_id"])), genomes.get(int(row["b_id"]))
            if ga is not None and gb is not None:
                fights.append(parse_fight(row, ga, gb))

    rows: list[dict] = []
    snapshots = egta.find_log(run, "organisms.csv")
    if snapshots is not None:
        with egta.open_log(snapshots) as f:
            rows = [r for r in csv.DictReader(f) if int(r["tick"]) >= cutoff]

    return {"run": run.name, "config": config, "stats": fight_stats(fights, config, max_round),
            "evolved": evolved_strategy(rows)}


# ----------------------------------------------------------------------------- one condition

def prize_and_cost(config: dict) -> tuple[float, float]:
    """V (food value) and c (damage per round between equal fighters)."""
    return float(config["food"]["value"]), float(config["contest"]["physical"]["damagePerTick"])


def implied_extra_cost(V: float, c: float, p: float) -> float:
    """The extra cost per round k at which V / (V + c + k) equals the observed P(hold) p."""
    return V * (1 - p) / p - c if 0 < p <= 1 else NAN


def pearson(x: list[float], y: list[float]) -> float:
    pairs = [(a, b) for a, b in zip(x, y) if not (math.isnan(a) or math.isnan(b))]
    if len(pairs) < 5:
        return NAN
    xs, ys = [a for a, _ in pairs], [b for _, b in pairs]
    sx, sy = st.pstdev(xs), st.pstdev(ys)
    if sx == 0 or sy == 0:
        return NAN
    mx, my = st.fmean(xs), st.fmean(ys)
    return sum((a - mx) * (b - my) for a, b in pairs) / len(pairs) / sx / sy


def convention(owner_share: float) -> str:
    if math.isnan(owner_share):
        return "none"
    return "Bourgeois" if owner_share > CONVENTION else "anti-Bourgeois" if owner_share < 1 - CONVENTION else "none"


def summarise(runs: list[dict], max_round: int) -> dict:
    V, c = prize_and_cost(runs[0]["config"])
    p_star = V / (V + c)
    res: dict = {"runs": len(runs), "V": V, "c": c, "p_star": p_star, "ess_hazard": 1 - p_star ** 2,
                 "ess_rounds": 1 / (1 - p_star ** 2),
                 "diet": bool((runs[0]["config"].get("diet") or {}).get("enabled")),
                 "size": bool(runs[0]["config"]["size"]["enabled"])}
    for key in RUN_STATS:
        res[key] = egta.mean_ci([r["stats"][key] for r in runs])
    for key in EVOLVED:
        res[key] = egta.mean_ci([r["evolved"][key] for r in runs])
    # k is a decreasing function of P(hold): its CI comes from the ends of P(hold)'s CI.
    p, ci, n = res["p_even"]
    res["implied_k"] = (implied_extra_cost(V, c, p),
                        NAN if math.isnan(ci) else implied_extra_cost(V, c, min(p + ci, 1)),
                        NAN if math.isnan(ci) else implied_extra_cost(V, c, p - ci))
    res["p_star_realised"] = egta.mean_ci([V / (V + r["stats"]["cost_per_round"]) for r in runs
                                           if not math.isnan(r["stats"]["cost_per_round"])])
    for key in ("hazard", "hazard_free", "hazard_rule"):
        res[key] = [egta.mean_ci([r["stats"][key][k] for r in runs]) for k in range(max_round)]
    res["at_risk"] = [sum(r["stats"]["at_risk"][k] for r in runs) for k in range(max_round)]
    res["events"] = [sum(r["stats"]["events"][k] for r in runs) for k in range(max_round)]

    res["per_run"] = [{"run": r["run"], **{key: r["stats"][key] for key in PER_RUN},
                       "convention": convention(r["stats"]["owner_win_share"])} for r in runs]
    counts = Counter(x["convention"] for x in res["per_run"])
    res["conventions"] = {k: counts.get(k, 0) for k in ("Bourgeois", "anti-Bourgeois", "none")}
    strength = [x["convention_strength"] for x in res["per_run"]]
    res["convention_vs_cost"] = {key: pearson(strength, [x[key] for x in res["per_run"]])
                                 for key in ("dissipation", "mean_rounds", "death_share")}
    return res


def fit_extra_cost(conditions: dict[str, dict]) -> dict | None:
    """One extra cost per round k for every condition: least squares of the evolved P(hold) on V / (V + c + k).
    Only when V or c differ between conditions (otherwise k is just each condition's implied k)."""
    points = [(name, r["V"], r["c"], r["p_even"][0]) for name, r in conditions.items() if not math.isnan(r["p_even"][0])]
    if len({(V, c) for _, V, c, _ in points}) < 2:
        return None

    def sse(k: float) -> float:
        return sum((p - V / (V + c + k)) ** 2 for _, V, c, p in points)

    lo = -min(c for _, _, c, _ in points) + 0.01  # keep V + c + k > 0
    ks = [lo + i * 0.01 for i in range(int((50 - lo) / 0.01))]
    k = min(ks, key=sse)
    predicted = {name: V / (V + c + k) for name, V, c, _ in points}
    return {"k": k, "rmse": math.sqrt(sse(k) / len(points)), "predicted": predicted,
            "rmse_damage_only": math.sqrt(sum((p - V / (V + c)) ** 2 for _, V, c, p in points) / len(points))}


# ----------------------------------------------------------------------------- report

def f2(mc: tuple, digits: int = 2) -> str:
    return egta.fmt(mc[0], mc[1], digits)


def clear(mc: tuple) -> int:
    """Sign of a mean whose 95% CI excludes 0 (+1 / -1), else 0."""
    m, ci = mc[0], mc[1]
    if math.isnan(m) or math.isnan(ci) or abs(m) <= ci:
        return 0
    return 1 if m > 0 else -1


def verdict_memory(res: dict) -> str:
    m, ci, n = res["obs_exp_free"]
    if n < 2 or math.isnan(ci):
        return "needs 2+ runs for a CI"
    effect = abs(m - 1) * 100
    if m - ci > 1:
        return f"fighters give up as fights drag on ({effect:.0f}% more endings than memoryless rules predict)"
    if m + ci < 1:
        return f"sunk-cost persistence ({effect:.0f}% fewer endings than memoryless rules predict)"
    return "memoryless: the falling hazard is what the fighters' different fixed persistence produces"


def verdict_assessment(res: dict) -> str:
    if res["te_winner"][2] < 2 or math.isnan(res["te_winner"][1]):
        return "needs 2+ runs for a CI"
    sw, sl = clear(res["te_winner"]), clear(res["te_loser"])
    if sl > 0 and sw < 0:
        return "mutual assessment (longer when the loser is strong, shorter when the winner is)"
    if sl > 0 and sw >= 0:
        return "self-assessment pattern (fights last longer the more energy either fighter has)"
    if sw < 0:
        return "opponent assessment (fights shorter against a strong opponent)"
    return "no clear assessment pattern"


def verdict_convention(res: dict) -> str:
    n = res["runs"]
    b, a, none = (res["conventions"][k] for k in ("Bourgeois", "anti-Bourgeois", "none"))
    if n < 2:
        return f"this run: {convention(res['owner_win_share'][0])}"
    if none > n / 2:
        return "most runs have no ownership convention"
    if b and a:
        return "conventions form, and which one is an accident of history (both are ESSs)"
    return "owners win (Bourgeois)" if b else "intruders win (anti-Bourgeois)"


def report(name: str, res: dict, fit: dict | None) -> str:
    n = res["runs"]
    V, c = res["V"], res["c"]
    lines = [f"== {name}  ({n} run{'s' if n != 1 else ''}, {res['fights'][0]:.0f} late fights per run)",
             f"   prize V = {V:g}, damage c = {c:g} per round between equal fighters"
             + ("  (diet on: the prize is each winner's plant gain)" if res["diet"] else "")]
    lines.append("   1. Persistence (ESS of the symmetric war of attrition: p* = V/(V+c))")
    lines.append(f"      ESS p* {res['p_star']:.3f}  ->  fights end each round w.p. {res['ess_hazard']:.3f}, "
                 f"mean {res['ess_rounds']:.1f} rounds")
    lines.append(f"      evolved P(hold), even fight   {f2(res['p_even'], 3)}   "
                 f"(owner {f2(res['p_even_owner'], 3)}, intruder {f2(res['p_even_intruder'], 3)})")
    lines.append(f"      round-1 hold rate             owner {f2(res['round1_hold_owner'], 3)}, "
                 f"intruder {f2(res['round1_hold_intruder'], 3)}")
    lines.append(f"      fight length                  {f2(res['mean_rounds'])} rounds; "
                 f"{f2(res['ended_round1'], 3)} end in round 1")
    k, k_lo, k_hi = res["implied_k"]
    k_ci = "" if math.isnan(k_lo) else f" ({k_lo:.2f} to {k_hi:.2f})"
    lines.append(f"      implied extra cost per round  k = {k:.2f}{k_ci}   (V(1-p)/p - c)")
    lines.append(f"      realised cost per round       {f2(res['cost_per_round'])} (damage {f2(res['damage_per_round'])}"
                 f" + deaths)  ->  V/(V+cost) = {f2(res['p_star_realised'], 3)}")
    if fit is not None and name in fit["predicted"]:
        lines.append(f"      one k for all conditions      k = {fit['k']:.2f} predicts {fit['predicted'][name]:.3f}")

    lines.append("   2. No sunk costs (hazard = P(a decision ends the fight in round k | it got there))")
    K = len(res["hazard"])
    lines.append("      round        " + "".join(f"{str(k + 1) + ('+' if k + 1 == K else ''):>7}" for k in range(K)))
    for label, key in (("observed", "hazard"), ("no memory", "hazard_free"), ("full rule", "hazard_rule")):
        lines.append(f"      {label:<12} " + "".join(f"{'-' if math.isnan(m) else f'{m:.3f}':>7}" for m, _, _ in res[key]))
    lines.append("      at risk      " + "".join(f"{x:>7}" for x in res["at_risk"]))
    lines.append(f"      ESS hazard {res['ess_hazard']:.3f} every round. Observed/expected endings: "
                 f"no memory {f2(res['obs_exp_free'], 3)}, full rule {f2(res['obs_exp_rule'], 3)} (check, ~1)")
    lines.append(f"      evolved duration weight {f2(res['h_duration'])}  ->  {verdict_memory(res)}")

    lines.append("   3. Rent dissipation (ESS: R = 1, the fight costs what the food is worth)")
    lines.append(f"      R = {f2(res['dissipation'])}  =  unclaimed {f2(res['dissipation_unclaimed'])}"
                 f" + damage {f2(res['dissipation_damage'])} + deaths {f2(res['dissipation_deaths'])}")
    lines.append(f"      fights with a death {f2(res['death_share'], 3)}; with no winner {f2(res['no_winner_share'], 3)}")

    lines.append(f"   4. Ownership conventions (owner share of decided fights: > {CONVENTION:g} Bourgeois, "
                 f"< {1 - CONVENTION:g} anti-Bourgeois)")
    conv = res["conventions"]
    lines.append(f"      runs: {conv['Bourgeois']} Bourgeois, {conv['anti-Bourgeois']} anti-Bourgeois, {conv['none']} none"
                 f"  ->  {verdict_convention(res)}")
    lines.append(f"      convention strength |2 x owner share - 1| {f2(res['convention_strength'])}; mean owner share "
                 f"{f2(res['owner_win_share'], 3)} (averages the two conventions); evolved owner weight {f2(res['h_owner'])}")
    cc = res["convention_vs_cost"]
    if not math.isnan(cc["dissipation"]):
        lines.append(f"      stronger convention, cheaper fights? r over runs with R {cc['dissipation']:+.2f}, "
                     f"length {cc['mean_rounds']:+.2f}, deaths {cc['death_share']:+.2f}")
    role = f"      owner has more energy in {f2(res['owner_richer_share'], 3)} of fights"
    if res["size"]:
        role += f", is bigger in {f2(res['owner_bigger_share'], 3)}"
    lines.append(role + "  (0.5: the role says nothing about fighting ability)")

    lines.append("   5. Assessment (energy is fighting ability)")
    lines.append(f"      more energy wins {f2(res['stronger_win_share'], 3)}; evolved weights own energy "
                 f"{f2(res['h_own_energy'])}, opponent energy {f2(res['h_opp_energy'])}")
    lines.append(f"      log fight length vs energy (std. beta): winner {f2(res['te_winner'])}, loser {f2(res['te_loser'])}"
                 f"  ->  {verdict_assessment(res)}")
    lines.append(f"   check: damage left in fights without an exchange {f2(res['zero_exchange_residual'], 4)} (~0)")
    return "\n".join(lines) + "\n"


# ----------------------------------------------------------------------------- figures

def short_name(name: str, compact: bool = False) -> str:
    """'full__food.spawnRate-3__food.patchCount-8' -> 'food.spawnRate = 3, food.patchCount = 8'
    (compact: 'spawnRate = 3, patchCount = 8')."""
    parts = name.split("__")
    parts = parts[1:] if len(parts) > 1 else parts
    out = []
    for p in parts:
        key, sep, val = p.rpartition("-") if "-" in p else p.rpartition("_")
        if compact:
            key = key.rpartition(".")[2]
        out.append(f"{key} = {val}" if sep and key else p)
    return ", ".join(out)


def text(x: float, y: float, s: str, size: int = 12, color: str = TEXT, anchor: str = "start",
         weight: str = "normal") -> str:
    return (f"<text x='{x:.1f}' y='{y:.1f}' font-size='{size}' fill='{color}' text-anchor='{anchor}'"
            + (f" font-weight='{weight}'" if weight != "normal" else "") + f">{escape(s)}</text>")


def line(x1: float, y1: float, x2: float, y2: float, color: str = GRID, width: float = 1) -> str:
    return (f"<line x1='{x1:.1f}' y1='{y1:.1f}' x2='{x2:.1f}' y2='{y2:.1f}' stroke='{color}' "
            f"stroke-width='{width}' stroke-linecap='round'/>")


def polyline(points: list[tuple[float, float]], color: str, width: float = 2) -> str:
    pts = " ".join(f"{x:.1f},{y:.1f}" for x, y in points)
    return (f"<polyline points='{pts}' fill='none' stroke='{color}' stroke-width='{width}' "
            f"stroke-linejoin='round' stroke-linecap='round'/>")


def dot(x: float, y: float, color: str, tip: str, ci: tuple[float, float] | None = None, r: float = 4.5) -> str:
    """A marker with a surface ring, optional vertical CI whisker, and a hover title (on a larger hit target)."""
    out = ["<g>", f"<title>{escape(tip)}</title>"]
    if ci is not None:
        out.append(line(x, ci[0], x, ci[1], color, 1.5))
    out.append(f"<circle cx='{x:.1f}' cy='{y:.1f}' r='10' fill='transparent'/>")
    out.append(f"<circle cx='{x:.1f}' cy='{y:.1f}' r='{r}' fill='{color}' stroke='#ffffff' stroke-width='2'/>")
    out.append("</g>")
    return "".join(out)


def legend_item(x: float, y: float, color: str, label: str, kind: str = "dot") -> str:
    mark = (f"<circle cx='{x + 6:.1f}' cy='{y - 4:.1f}' r='4.5' fill='{color}'/>" if kind == "dot"
            else line(x, y - 4, x + 14, y - 4, color, 2))
    return mark + text(x + 20, y, label, 12, TEXT)


def svg_doc(width: int, height: int, title: str, subtitle: list[str], body: list[str]) -> str:
    head = [f"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' "
            f"viewBox='0 0 {width} {height}' {FONT}>",
            f"<rect width='{width}' height='{height}' fill='#ffffff'/>",
            text(20, 30, title, 17, TEXT, weight="bold")]
    head += [text(20, 52 + 17 * i, s, 12, TEXT_2) for i, s in enumerate(subtitle)]
    return "\n".join(head + body + ["</svg>"]) + "\n"


def reference_pair(conditions: dict[str, dict]) -> tuple[float, float]:
    """The (V, c) most conditions share: the batch's default."""
    return Counter((r["V"], r["c"]) for r in conditions.values()).most_common(1)[0][0]


def config_value(config: dict, key: str):
    for part in key.split("."):
        if not isinstance(config, dict) or part not in config:
            return None
        config = config[part]
    return config


def same_value(a, b) -> bool:
    try:
        return float(a) == float(b)
    except (TypeError, ValueError):
        return str(a).lower() == str(b).lower()


def default_condition(batch: Path, names: list[str]) -> str | None:
    """The swept condition whose swept values are the base config's own (e.g. E4's spawnRate 3, patchCount 32),
    from the batch manifest; None if there is no manifest, sweep or match."""
    manifest = batch / "batch.json"
    if not manifest.exists():
        return None
    for c in json.loads(manifest.read_text()).get("conditions", []):
        if c.get("name") not in names or not c.get("sweep"):
            continue
        try:
            base = json.loads(Path(c["config"]).read_text())
        except (OSError, KeyError, ValueError):
            return None
        if all(same_value(config_value(base, k), v) for k, v in c["sweep"].items()):
            return c["name"]
    return None


def reference_condition(conditions: dict[str, dict], preferred: str | None = None) -> str:
    """The condition the single-condition panels show: `preferred` (--reference or the batch's default
    condition), else one named like a baseline, else the first at the default (V, c)."""
    if preferred in conditions:
        return preferred
    pair = reference_pair(conditions)
    at_ref = [n for n, r in conditions.items() if (r["V"], r["c"]) == pair]
    named = [n for n in at_ref if "baseline" in n]
    return (named or at_ref or list(conditions))[0]


def persistence_svg(conditions: dict[str, dict], fit: dict | None, preferred: str | None = None) -> str | None:
    """Evolved P(hold) against V/c: the damage-only ESS and the ESS with the fitted extra cost k, one curve for
    changing V (at the default c) and one for changing c (at the default V)."""
    if fit is None:
        return None
    V0, c0 = reference_pair(conditions)
    k = fit["k"]
    pts = []
    for name, r in conditions.items():
        p, ci, _ = r["p_even"]
        if math.isnan(p):
            continue
        group = ("ref" if (r["V"], r["c"]) == (V0, c0) else "V" if r["c"] == c0 else "c" if r["V"] == V0 else "both")
        pts.append((name, r["V"] / r["c"], p, 0.0 if math.isnan(ci) else ci, group, r))
    ratios = [x for _, x, *_ in pts]
    x_lo, x_hi = min(ratios) / 1.6, max(ratios) * 1.6
    xs = [x_lo * (x_hi / x_lo) ** (i / 80) for i in range(81)]
    curves = [(GREY, [x / (x + 1) for x in xs], "ESS, damage only: V/(V+c)"),
              (BLUE, [x * c0 / (x * c0 + c0 + k) for x in xs], f"ESS + k, V changed (c = {c0:g})"),
              (ORANGE, [V0 / (V0 + V0 / x + k) for x in xs], f"ESS + k, c changed (V = {V0:g})")]
    lows = [p - ci for _, _, p, ci, *_ in pts] + [min(ys) for _, ys, _ in curves]
    y_lo = max(0.0, math.floor((min(lows) - 0.02) * 10) / 10)
    y_hi = 1.0

    W, H = 860, 570
    L, R, T, B = 80, 250, 130, 60
    pw, ph = W - L - R, H - T - B

    def sx(x: float) -> float:
        return L + (math.log(x) - math.log(x_lo)) / (math.log(x_hi) - math.log(x_lo)) * pw

    def sy(y: float) -> float:
        return T + (y_hi - y) / (y_hi - y_lo) * ph

    body = []
    tick = y_lo
    while tick <= y_hi + 1e-9:
        body.append(line(L, sy(tick), L + pw, sy(tick)))
        body.append(text(L - 8, sy(tick) + 4, f"{tick:.1f}", 11, TEXT_2, "end"))
        tick += 0.1
    for x in sorted(set(ratios)):
        body.append(text(sx(x), T + ph + 18, f"{x:g}", 11, TEXT_2, "middle"))
    body.append(text(L + pw / 2, T + ph + 40, "V / c  (food value / damage per round, log scale)", 12, TEXT, "middle"))
    body.append(f"<text transform='translate({L - 46},{T + ph / 2}) rotate(-90)' font-size='12' fill='{TEXT}' "
                f"text-anchor='middle'>P(hold) at an even fight</text>")

    ends = []  # [label y, curve end y, label]
    for color, ys, label in curves:
        body.append(polyline([(sx(x), sy(y)) for x, y in zip(xs, ys)], color))
        ends.append([sy(ys[-1]) + 4, sy(ys[-1]), label])
    ends.sort(key=lambda e: e[1])
    for i in range(1, len(ends)):  # keep end labels apart; a leader line ties each to its curve
        ends[i][0] = max(ends[i][0], ends[i - 1][0] + 16)
    for label_y, end_y, label in ends:
        body.append(line(L + pw + 4, end_y, L + pw + 14, label_y - 4, GREY, 1))
        body.append(text(L + pw + 18, label_y, label, 11, TEXT))

    ref = [q for q in pts if q[4] in ("ref", "both")]  # batch order: sorting by P(hold) would draw a fake trend
    baseline = reference_condition(conditions, preferred)
    for i, (name, x, p, ci, group, r) in enumerate(ref):  # spread the default-V/c conditions for legibility
        off = (i - (len(ref) - 1) / 2) * min(0.012, 0.12 / max(len(ref), 1))
        cx = sx(x * 10 ** off)
        tip = f"{name}: P(hold) {p:.3f} ± {ci:.3f}; V {r['V']:g}, c {r['c']:g}"
        body.append(dot(cx, sy(p), GREY, tip, (sy(p + ci), sy(p - ci)), r=3.5))
        if name == baseline:
            body.append(line(cx, sy(p + ci) - 3, cx, sy(p + ci) - 22, GREY, 1))
            body.append(text(cx, sy(p + ci) - 26, short_name(name), 11, TEXT_2, "middle"))
    for name, x, p, ci, group, r in pts:
        if group not in ("V", "c"):
            continue
        color = BLUE if group == "V" else ORANGE
        tip = f"{name}: P(hold) {p:.3f} ± {ci:.3f}; predicted {fit['predicted'][name]:.3f} (k = {k:.2f})"
        body.append(dot(sx(x), sy(p), color, tip, (sy(p + ci), sy(p - ci))))
        label = f"V = {r['V']:g}" if group == "V" else f"c = {r['c']:g}"
        body.append(text(sx(x) + 10, sy(p) + (16 if group == "c" else -8), label, 11, TEXT_2))

    ly = T - 22
    body.append(legend_item(L, ly, BLUE, "food value V changed"))
    body.append(legend_item(L + 175, ly, ORANGE, "damage c changed"))
    body.append(legend_item(L + 330, ly, GREY, f"other parameters (V = {V0:g}, c = {c0:g})"))
    title = "Evolved persistence follows the war of attrition, plus a fixed cost per round"
    sub = [f"P(hold) at an even fight, mean ± 95% CI over runs. Coloured lines: the ESS V/(V+c+k) with one extra cost "
           f"k = {k:.2f} fitted to all {len(pts)} conditions",
           f"(RMSE {fit['rmse']:.3f}). Grey line: the damage-only ESS V/(V+c) (RMSE {fit['rmse_damage_only']:.3f}). "
           f"Grey dots change other parameters at the default V/c,",
           "spread sideways for legibility."]
    return svg_doc(W, H, title, sub, body)


def hazard_panels(conditions: dict[str, dict], fit: dict | None, preferred: str | None = None,
                  limit: int = 9) -> list[str]:
    """Which conditions get a hazard panel: the baseline and the V / c changes when the batch varies them, else
    the first `limit` conditions."""
    if fit is not None:
        V0, c0 = reference_pair(conditions)
        varied = [n for n, r in conditions.items() if (r["V"], r["c"]) != (V0, c0)]
        return [reference_condition(conditions, preferred)] + varied[:limit - 1]
    return list(conditions)[:limit]


def hazard_svg(conditions: dict[str, dict], fit: dict | None, preferred: str | None = None) -> str:
    names = hazard_panels(conditions, fit, preferred)
    cols = min(3, len(names))
    rows = math.ceil(len(names) / cols)
    pw, ph, gap_x, gap_y = 250, 170, 50, 70
    L, T = 60, 150
    W = L + cols * pw + (cols - 1) * gap_x + 30
    H = T + rows * ph + (rows - 1) * gap_y + 60
    K = len(next(iter(conditions.values()))["hazard"])
    tops = [0.1] + [conditions[n]["ess_hazard"] for n in names]
    for n in names:
        tops += [m + (0 if math.isnan(ci) else ci) for m, ci, _ in conditions[n]["hazard"] if not math.isnan(m)]
        tops += [m for m, _, _ in conditions[n]["hazard_free"] if not math.isnan(m)]
    y_hi = math.ceil(max(tops) * 10) / 10

    body = []
    for i, name in enumerate(names):
        r = conditions[name]
        x0 = L + (i % cols) * (pw + gap_x)
        y0 = T + (i // cols) * (ph + gap_y)

        def sx(k: int) -> float:
            return x0 + 10 + (k - 1) / (K - 1) * (pw - 20)

        def sy(y: float) -> float:
            return y0 + (y_hi - y) / y_hi * ph

        tick = 0.0
        while tick <= y_hi + 1e-9:
            body.append(line(x0, sy(tick), x0 + pw, sy(tick)))
            body.append(text(x0 - 6, sy(tick) + 4, f"{tick:.1f}", 10, TEXT_2, "end"))
            tick += 0.1 if y_hi <= 0.6 else 0.2
        for k in range(1, K + 1):
            if k in (1, K) or k % 2 == 1:
                body.append(text(sx(k), y0 + ph + 15, f"{k}{'+' if k == K else ''}", 10, TEXT_2, "middle"))
        body.append(text(x0 + pw / 2, y0 + ph + 31, "round", 11, TEXT_2, "middle"))
        oe = r["obs_exp_free"]
        body.append(text(x0, y0 - 24, short_name(name, compact=True), 13, TEXT, weight="bold"))
        body.append(text(x0, y0 - 8, f"observed / expected endings {f2(oe, 2)};  ESS {r['ess_hazard']:.2f}", 11, TEXT_2))

        body.append(line(x0, sy(r["ess_hazard"]), x0 + pw, sy(r["ess_hazard"]), GREY, 1.5))
        free = [(sx(k + 1), sy(m)) for k, (m, _, _) in enumerate(r["hazard_free"]) if not math.isnan(m)]
        body.append(polyline(free, ORANGE))
        for k, (m, ci, n) in enumerate(r["hazard"]):
            if math.isnan(m):
                continue
            ci_px = None if math.isnan(ci) else (sy(m + ci), sy(max(m - ci, 0)))
            tip = (f"{name}, round {k + 1}{'+' if k + 1 == K else ''}: observed {m:.3f}"
                   + ("" if math.isnan(ci) else f" ± {ci:.3f}")
                   + f"; expected without memory {r['hazard_free'][k][0]:.3f}; {r['at_risk'][k]} fight-rounds at risk")
            body.append(dot(sx(k + 1), sy(m), BLUE, tip, ci_px, r=4))

    ly = 100
    body.append(legend_item(L, ly, BLUE, "observed (mean ± 95% CI over runs)"))
    body.append(legend_item(L + 255, ly, ORANGE, "expected from the fighters' rules without memory", "line"))
    body.append(legend_item(L + 595, ly, GREY, "ESS: constant hazard 1 - p*²", "line"))
    title = "Fights are memoryless: the hazard falls only because persistent pairs keep fighting"
    sub = ["Chance that a decision ends the fight in round k, given it got that far (fights ended by a death are "
           "censored). Expected: each fight's own two evolved",
           "hold rules on its energy path, with the duration weight set to 0. Observed / expected near 1 means no "
           "sunk-cost effect."]
    return svg_doc(W, H, title, sub, body)


def lanes(values: list[float], px, radius: float = 4.5, n_lanes: int = 5) -> list[int]:
    """Vertical lane for each dot so that dots in a lane never overlap (a deterministic dodge; y carries no data)."""
    order = sorted(range(len(values)), key=lambda i: values[i])
    last: dict[int, float] = {}
    out = [0] * len(values)
    offsets = [0, -1, 1, -2, 2][:n_lanes]
    for i in order:
        x = px(values[i])
        for lane in offsets:
            if lane not in last or x - last[lane] >= 2 * radius + 1:
                out[i] = lane
                last[lane] = x
                break
        else:
            out[i] = min(offsets, key=lambda ln: last.get(ln, -1e9))
            last[out[i]] = x
    return out


CONVENTION_COLORS = {"Bourgeois": BLUE, "anti-Bourgeois": ORANGE, "none": GREY}


def conventions_svg(conditions: dict[str, dict], preferred: str | None = None) -> str:
    """Left: every run's owner share of decided fights, one row per condition. Right: convention strength against
    rent dissipation, the runs of the reference condition."""
    names = list(conditions)
    row_h = 34
    L, T = 300, 150
    sw = 360  # strip width
    X0, Y0, PW, PH = L + sw + 190, T + 16, 300, 260  # scatter
    W = X0 + PW + 30
    H = max(T + len(names) * row_h + 70, Y0 + PH + 60)

    def sx(v: float) -> float:
        return L + v * sw

    body = [f"<rect x='{sx(1 - CONVENTION):.1f}' y='{T - 6}' width='{sx(CONVENTION) - sx(1 - CONVENTION):.1f}' "
            f"height='{len(names) * row_h + 6}' fill='{BAND}'/>"]
    for v in (0, 0.25, 0.5, 0.75, 1):
        body.append(line(sx(v), T - 6, sx(v), T + len(names) * row_h, GRID if v != 0.5 else "#cfcfcf"))
        body.append(text(sx(v), T + len(names) * row_h + 16, f"{v:g}", 11, TEXT_2, "middle"))
    base = T + len(names) * row_h + 34
    body.append(text(sx(0), base, "intruders win", 11, TEXT_2))
    body.append(text(sx(1), base, "owners win", 11, TEXT_2, "end"))
    body.append(text(sx(0.5), base + 16, "share of decided fights the owner wins (one dot per run)", 12, TEXT, "middle"))
    body.append(text(sx(0.5), T - 12, "no convention", 11, TEXT_2, "middle"))
    body.append(text(L + sw + 20, T - 12, "runs B / anti / none", 11, TEXT_2))
    for i, name in enumerate(names):
        r = conditions[name]
        y = T + i * row_h + row_h / 2
        body.append(text(L - 12, y + 4, short_name(name), 12, TEXT, "end"))
        shares = [x["owner_win_share"] for x in r["per_run"]]
        ok = [j for j, s in enumerate(shares) if not math.isnan(s)]
        lane = lanes([shares[j] for j in ok], sx)
        for j, ln in zip(ok, lane):
            x = r["per_run"][j]
            tip = (f"{name}, {x['run']}: owner wins {x['owner_win_share']:.2f} ({x['convention']}); "
                   f"R {x['dissipation']:.2f}; {x['mean_rounds']:.2f} rounds")
            body.append(dot(sx(x["owner_win_share"]), y + ln * 5, CONVENTION_COLORS[x["convention"]], tip, r=4))
        c = r["conventions"]
        body.append(text(L + sw + 20, y + 4, f"{c['Bourgeois']} / {c['anti-Bourgeois']} / {c['none']}", 12, TEXT))

    # Scatter: convention strength vs dissipation, runs of the reference condition.
    ref = reference_condition(conditions, preferred)
    runs = [x for x in conditions[ref]["per_run"]
            if not (math.isnan(x["convention_strength"]) or math.isnan(x["dissipation"]))]
    if runs:
        d_lo = math.floor(min(x["dissipation"] for x in runs) * 10) / 10
        d_hi = math.ceil(max(x["dissipation"] for x in runs) * 10) / 10
        d_hi = d_hi if d_hi > d_lo else d_lo + 0.1

        def px(v: float) -> float:
            return X0 + v * PW

        def py(v: float) -> float:
            return Y0 + (d_hi - v) / (d_hi - d_lo) * PH

        tick = d_lo
        while tick <= d_hi + 1e-9:
            body.append(line(X0, py(tick), X0 + PW, py(tick)))
            body.append(text(X0 - 6, py(tick) + 4, f"{tick:.1f}", 10, TEXT_2, "end"))
            tick += 0.1
        for v in (0, 0.5, 1):
            body.append(text(px(v), Y0 + PH + 15, f"{v:g}", 10, TEXT_2, "middle"))
        body.append(text(X0 + PW / 2, Y0 + PH + 32, "convention strength |2 x owner share - 1|", 11, TEXT, "middle"))
        body.append(f"<text transform='translate({X0 - 34},{Y0 + PH / 2}) rotate(-90)' font-size='11' "
                    f"fill='{TEXT}' text-anchor='middle'>rent dissipation R</text>")
        rr = conditions[ref]["convention_vs_cost"]["dissipation"]
        body.append(text(X0, Y0 - 46, "Stronger conventions, cheaper fights", 13, TEXT, weight="bold"))
        body.append(text(X0, Y0 - 29, short_name(ref, compact=True), 11, TEXT_2))
        r_text = "r needs 5+ runs" if math.isnan(rr) else f"r = {rr:+.2f}"
        body.append(text(X0, Y0 - 13, f"one dot per run; {r_text}", 11, TEXT_2))
        for x in runs:
            tip = (f"{ref}, {x['run']}: strength {x['convention_strength']:.2f} ({x['convention']}); "
                   f"R {x['dissipation']:.2f}; deaths in {x['death_share']:.2f} of fights")
            body.append(dot(px(x["convention_strength"]), py(x["dissipation"]),
                            CONVENTION_COLORS[x["convention"]], tip, r=4))

    ly = 100
    body.append(legend_item(20, ly, BLUE, f"Bourgeois: owners win > {CONVENTION:g}"))
    body.append(legend_item(235, ly, ORANGE, f"anti-Bourgeois: intruders win > {CONVENTION:g}"))
    body.append(legend_item(510, ly, GREY, "no convention"))
    title = "Every population settles who wins, but which convention it picks is arbitrary"
    sub = ["Who got to the food first says nothing about fighting ability, so owners-win and intruders-win are both "
           "stable conventions.",
           "Each run picks one; the stronger it is, the less the fights cost."]
    return svg_doc(W, H, title, sub, body)


# ----------------------------------------------------------------------------- main

def clean(o):
    """JSON-safe copy: NaN -> null, tuples -> lists."""
    if isinstance(o, float):
        return None if math.isnan(o) else o
    if isinstance(o, dict):
        return {k: clean(v) for k, v in o.items()}
    if isinstance(o, (list, tuple)):
        return [clean(v) for v in o]
    return o


def load_condition(run_dirs: list[Path], late: float, max_round: int, jobs: int) -> list[dict]:
    if jobs > 1 and len(run_dirs) > 1:
        with ProcessPoolExecutor(max_workers=jobs) as pool:
            loaded = list(pool.map(load_run, run_dirs, [late] * len(run_dirs), [max_round] * len(run_dirs)))
    else:
        loaded = [load_run(d, late, max_round) for d in run_dirs]
    return [r for r in loaded if r is not None and r["stats"]["fights"] > 0]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    parser.add_argument("--late", type=float, default=0.5, help="analyse fights in the last fraction of each run (default 0.5)")
    parser.add_argument("--max-round", type=int, default=10, help="hazard table rounds; the last pools later rounds (default 10)")
    parser.add_argument("--jobs", type=int, default=min(8, os.cpu_count() or 1), help="parallel run loading (default min(8, CPUs))")
    parser.add_argument("--reference", help="condition for the single-condition figure panels (default: one named "
                                            "'baseline', else the batch's default condition, else the first)")
    args = parser.parse_args()

    conditions: dict[str, dict] = {}
    for name, run_dirs in egta.find_conditions(args.path).items():
        runs = load_condition(run_dirs, args.late, args.max_round, args.jobs)
        if not runs:
            print(f"== {name}: no physical fights (needs contest mode physical and runs made with --contest-log)\n")
            continue
        conditions[name] = summarise(runs, args.max_round)
    if not conditions:
        return 1

    fit = fit_extra_cost(conditions)
    preferred = args.reference or next((n for n in conditions if "baseline" in n), None) \
        or default_condition(args.path, list(conditions))
    for name, res in conditions.items():
        print(report(name, res, fit))
    if fit is not None:
        print(f"One extra cost per round for all {len(fit['predicted'])} conditions: k = {fit['k']:.2f}; RMSE of "
              f"P(hold) {fit['rmse']:.3f} (damage-only p* = V/(V+c): {fit['rmse_damage_only']:.3f})")

    out = {"conditions": conditions, "extra_cost_fit": fit, "late": args.late, "max_round": args.max_round,
           "convention_threshold": CONVENTION}
    target = args.path / "attrition.json"
    target.write_text(json.dumps(clean(out), indent=2))
    written = [target]
    figures = {"attrition_persistence.svg": persistence_svg(conditions, fit, preferred),
               "attrition_hazard.svg": hazard_svg(conditions, fit, preferred),
               "attrition_conventions.svg": conventions_svg(conditions, preferred)}
    for file, content in figures.items():
        if content is not None:
            (args.path / file).write_text(content, encoding="utf-8")
            written.append(args.path / file)
    print("Wrote " + ", ".join(str(p) for p in written))
    return 0


if __name__ == "__main__":
    sys.exit(main())
