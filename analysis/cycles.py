#!/usr/bin/env python3
"""Cyclic dominance (rock-paper-scissors) check on the 4x4 food-fight game.

    python analysis/cycles.py results/<batch or run> [--late 0.5] [--min-n 5] [--step 50] [--boot 1000] [--jobs N] [--reference NAME]

egta.py types every organism as Hawk, Dove, Bourgeois or AntiBourg (anti-Bourgeois) and measures the mean payoff of
each type against each type. This script asks whether that game is intransitive: does some type beat a second, the
second beat a third, and the third beat the first, so that no type can win and the population cycles? Same runs,
typing and cells as egta.py (contest log and life log needed).

1. Invasion. A rare type i invades a population of type j if it does better there than the residents:
   adv(i, j) = E(i, j) - E(j, j) > 0. Computed per run as a paired difference and averaged over runs (95% CI).
   Replicator dynamics depend only on these differences, so they are the whole game for this purpose.
2. Pairs. Each pair of types plays a 2x2 sub-game with one of four outcomes:
     i dominates j   i invades j and j cannot invade i (i takes over from any mix)
     coexist         each invades the other (stable mix, as Hawk and Dove when C > V)
     bistable        neither invades the other (whichever is common wins: a convention)
   "clear" when both CIs exclude 0.
3. Cycles. Cyclic dominance (rock-paper-scissors) is a directed cycle of "dominates" among 3 or 4 types. For a
   3-type cycle the replicator dynamics spiral in to a stable mix if det > 0 (wins outweigh losses) and out towards
   the edges of the simplex if det < 0 (Zeeman 1980; Hofbauer & Sigmund 1998, ch. 7), det taken over the 3x3
   matrix of adv values. Bootstrap support: the share of resamples of runs (seeds) in which the cycle exists.
   Also shown: the best-response path (the best invader of each resident type, which is itself if nothing invades
   it: a pure Nash equilibrium); a best-response cycle through 3 or more types is the other textbook sign of RPS.
4. Dynamics. Where the replicator dynamics of the full 4x4 game go from 20 random starts: distinct end states, and
   how many starts never settle (sustained cycling).
5. Observed cycling. Rock-paper-scissors makes type frequencies rotate: a rises, then the type that beats a, then
   the type that beats that. For every triple of types, the composition of the living population (from births.csv
   and deaths.csv, every --step ticks in the late part of a run) is projected on that triple, and its mean rotation
   is measured in turns per 1000 ticks: the r^2-weighted mean angle swept around the run's mean composition,
   positive in the order the triple is written. Time-reversible fluctuations (drift, noise around an equilibrium)
   give 0 on average; a cycle gives a consistent sign across runs. A nonzero rotation is not proof of RPS on its
   own (mutation between types can also create one), so it is compared with the direction the matrix predicts.

Writes cycles.txt (printed), cycles.json and cycles.svg (who beats whom in the reference condition, and the outcome
of every pair in every condition) in the batch (or run) folder. Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import itertools
import json
import math
import os
import random
import statistics as st
import sys
from concurrent.futures import ProcessPoolExecutor
from html import escape
from pathlib import Path

import attrition  # same folder: SVG helpers, condition names, the batch's default condition
import egta  # same folder: run loading, strategy typing, CIs, condition discovery

TYPES = egta.PHYSICAL_TYPES  # Hawk, Dove, Bourgeois, AntiBourg
ABBR = {"Hawk": "H", "Dove": "D", "Bourgeois": "B", "AntiBourg": "A"}
NAN = math.nan
N = len(TYPES)
PAIRS = list(itertools.combinations(range(N), 2))
TRIPLES = list(itertools.combinations(range(N), 3))
STARTS = 20  # random starts for the replicator dynamics


# ----------------------------------------------------------------------------- game structure

def invasion_matrix(m: list[list[float]]) -> list[list[float]]:
    """adv[i][j] = m[i][j] - m[j][j]: how much better a rare i does than the residents in a population of j."""
    return [[m[i][j] - m[j][j] for j in range(len(m))] for i in range(len(m))]


def relation(a_ij: float, a_ji: float) -> str:
    """Outcome of the 2x2 sub-game between i and j from the two invasion advantages."""
    if math.isnan(a_ij) or math.isnan(a_ji):
        return "unknown"
    if a_ij > 0 and a_ji < 0:
        return "i dominates"
    if a_ji > 0 and a_ij < 0:
        return "j dominates"
    if a_ij > 0 and a_ji > 0:
        return "coexist"
    if a_ij < 0 and a_ji < 0:
        return "bistable"
    return "neutral"


def dominates(adv: list[list[float]], i: int, j: int) -> bool:
    return adv[i][j] > 0 and adv[j][i] < 0


def dominance_cycles(adv: list[list[float]]) -> list[tuple[int, ...]]:
    """Directed cycles of 'beats' among 3 or 4 types, written loser first: (a, b, c) means b beats a, c beats b and
    a beats c, so the population would run a -> b -> c -> a. Each cycle once, starting from its lowest index."""
    n = len(adv)
    out = []
    for size in (3, 4):
        for combo in itertools.combinations(range(n), size):
            first, rest = combo[0], combo[1:]
            for perm in itertools.permutations(rest):
                cycle = (first,) + perm
                if all(dominates(adv, cycle[(k + 1) % size], cycle[k]) for k in range(size)):
                    out.append(cycle)
    return out


def det3(m: list[list[float]]) -> float:
    return (m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1])
            - m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0])
            + m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]))


def cycle_stability(adv: list[list[float]], cycle: tuple[int, ...]) -> tuple[float, str]:
    """det of the 3x3 invasion matrix of a 3-type cycle and what it means for the replicator dynamics."""
    sub = [[adv[i][j] for j in cycle] for i in cycle]
    d = det3(sub)
    if abs(d) < 1e-12:
        return d, "neutral cycles"
    return d, ("spirals in to a stable mix" if d > 0 else "spirals out to the edges (heteroclinic cycle)")


def best_response_path(adv: list[list[float]]) -> dict:
    """Best invader of each resident type (itself if no type invades it), and the cycle that path ends in."""
    n = len(adv)
    br = []
    for j in range(n):
        if any(math.isnan(adv[i][j]) for i in range(n)):
            br.append(None)
            continue
        best = max(range(n), key=lambda i: adv[i][j])
        br.append(best if adv[best][j] > 0 else j)
    cycles = set()
    for start in range(n):
        seen, k = [], start
        while k is not None and k not in seen:
            seen.append(k)
            k = br[k]
        if k is not None:
            loop = seen[seen.index(k):]
            low = loop.index(min(loop))
            cycles.add(tuple(loop[low:] + loop[:low]))
    return {"best_response": br, "cycles": sorted(cycles, key=lambda c: (len(c), c))}


# ----------------------------------------------------------------------------- replicator dynamics

def replicator_step(adv: list[list[float]], x: list[float], dt: float) -> list[float]:
    n = len(x)
    f = [sum(adv[i][j] * x[j] for j in range(n)) for i in range(n)]
    fbar = sum(x[i] * f[i] for i in range(n))
    new = [max(0.0, x[i] + dt * x[i] * (f[i] - fbar)) for i in range(n)]
    total = sum(new)
    return [v / total for v in new]


def replicator_run(adv: list[list[float]], x: list[float], dt: float = 0.01, max_steps: int = 100_000,
                   tol: float = 1e-9, window: int = 20_000) -> tuple[list[float], str]:
    """Euler-integrated replicator dynamics on the invasion matrix (the same flow as on the payoff matrix).
    Returns the end state and "settled", "oscillating" (still turning back and forth after max_steps: some
    frequency changes direction 4+ times in a further `window` steps) or "slow" (still drifting one way, e.g.
    towards a point along a direction in which selection is almost neutral)."""
    for _ in range(max_steps):
        new = replicator_step(adv, x, dt)
        moved = max(abs(a - b) for a, b in zip(new, x))
        x = new
        if moved < tol:
            return x, "settled"
    turns = [0] * len(x)
    last = [0] * len(x)
    for _ in range(window):
        new = replicator_step(adv, x, dt)
        for i, (a, b) in enumerate(zip(new, x)):
            sign = (a - b > 1e-13) - (a - b < -1e-13)
            if sign and last[i] and sign != last[i]:
                turns[i] += 1
            if sign:
                last[i] = sign
        x = new
    return x, "oscillating" if max(turns) >= 4 else "slow"


def replicator_outcomes(adv: list[list[float]], starts: int = STARTS, seed: int = 0) -> dict:
    """Distinct end states of the replicator dynamics from random interior starts (slow ones grouped by where they
    are heading), and how many keep oscillating."""
    rng = random.Random(seed)
    ends, oscillating = [], 0
    for _ in range(starts):
        w = [-math.log(1.0 - rng.random()) for _ in range(len(adv))]  # uniform on the simplex
        x, status = replicator_run(adv, [v / sum(w) for v in w])
        if status == "oscillating":
            oscillating += 1
            continue
        for e in ends:
            if max(abs(a - b) for a, b in zip(e["state"], x)) < 0.02:
                e["starts"] += 1
                e["slow"] = e["slow"] or status == "slow"
                break
        else:
            ends.append({"state": x, "starts": 1, "slow": status == "slow"})
    ends.sort(key=lambda e: -e["starts"])
    return {"ends": ends, "oscillating": oscillating, "starts": starts}


# ----------------------------------------------------------------------------- observed rotation

def type_counts(run: Path, start: float, end: float, step: int) -> dict[str, list[int]] | None:
    """Living organisms of each type at start, start + step, ..., end (births.csv and deaths.csv)."""
    births, deaths = egta.find_log(run, "births.csv"), egta.find_log(run, "deaths.csv")
    if births is None or deaths is None:
        return None
    died: dict[int, float] = {}
    with egta.open_log(deaths) as f:
        for row in csv.DictReader(f):
            died[int(row["id"])] = float(row["tick"])
    n = int((end - start) // step) + 1
    diff = {t: [0] * (n + 1) for t in TYPES}
    with egta.open_log(births) as f:
        for row in csv.DictReader(f):
            g = {k: float(row[k]) for k in ("h_bias", "h_own_energy", "h_opp_energy", "h_owner")}
            born, gone = float(row["tick"]), died.get(int(row["id"]), math.inf)
            lo = max(0, math.ceil((born - start) / step))  # alive at start + k*step if born <= it < gone
            hi = n if gone == math.inf else min(n, math.ceil((gone - start) / step))
            if lo < hi:
                d = diff[egta.physical_type(g)]
                d[lo] += 1
                d[hi] -= 1
    counts = {}
    for t in TYPES:
        acc, out = 0, []
        for k in range(n):
            acc += diff[t][k]
            out.append(acc)
        counts[t] = out
    return counts


def rotation(counts: dict[str, list[int]], triple: tuple[str, str, str], step: int) -> float:
    """Mean rotation of the composition of `triple` around its mean, in turns per 1000 ticks, positive in the order
    triple[0] -> triple[1] -> triple[2]. NaN if the triple is absent or never varies."""
    a, b, c = triple
    points = []
    for k in range(len(counts[a])):
        total = counts[a][k] + counts[b][k] + counts[c][k]
        points.append((counts[a][k] / total, counts[b][k] / total) if total else None)
    valid = [p for p in points if p is not None]
    if len(valid) < 3:
        return NAN
    ma, mb = st.mean(p[0] for p in valid), st.mean(p[1] for p in valid)
    centred = [None if p is None else (p[0] - ma, p[1] - mb) for p in points]
    swept = spread = 0.0
    for p, q in zip(centred, centred[1:]):
        if p is None or q is None:
            continue
        # In the plane of the simplex, the cross product of two centred compositions is sqrt(3) (da db' - db da')
        # and |d|^2 = da^2 + db^2 + dc^2 with dc = -da - db.
        swept += math.sqrt(3) * (p[0] * q[1] - p[1] * q[0])
        spread += p[0] ** 2 + p[1] ** 2 + (p[0] + p[1]) ** 2
    if spread == 0:
        return NAN
    return swept / spread / (2 * math.pi) * (1000 / step)


# ----------------------------------------------------------------------------- one run, one condition

def run_matrix(food: dict, min_n: int) -> list[list[float]]:
    """Mean payoff of each type against each type in one run (NaN where a cell has fewer than min_n contests)."""
    m = [[NAN] * N for _ in range(N)]
    for i, a in enumerate(TYPES):
        for j, b in enumerate(TYPES):
            obs = food.get((a, b), [])
            if len(obs) >= min_n:
                m[i][j] = st.mean(p for p, _ in obs)
    return m


def load_run(run: Path, late: float, min_n: int, step: int) -> dict | None:
    r = egta.load_run(run, late)
    if r is None or not r["physical"]:
        return None
    ticks = json.loads((run / "summary.json").read_text())["ticksRun"]
    start = math.ceil(ticks * (1 - late) / step) * step
    counts = type_counts(run, start, ticks, step)
    rot = {}
    if counts is not None:
        for t in TRIPLES:
            names = tuple(TYPES[k] for k in t)
            rot["|".join(names)] = rotation(counts, names, step)
    return {"m": run_matrix(r["food"], min_n), "rotation": rot,
            "freq": [r["freq"].get(t, 0.0) for t in TYPES]}


def run_advantages(runs: list[dict]) -> list[list[list[float]]]:
    """Per run: adv[i][j] (NaN where either cell is missing)."""
    return [invasion_matrix(r["m"]) for r in runs]


def mean_adv(per_run: list[list[list[float]]], pick: list[int] | None = None) -> list[list[float]]:
    pick = range(len(per_run)) if pick is None else pick
    out = [[0.0] * N for _ in range(N)]
    for i in range(N):
        for j in range(N):
            vals = [per_run[k][i][j] for k in pick if not math.isnan(per_run[k][i][j])]
            out[i][j] = st.mean(vals) if vals else NAN
    return out


def cycle_key(cycle: tuple[int, ...]) -> str:
    return " -> ".join(TYPES[k] for k in cycle + cycle[:1])


def analyse(runs: list[dict], boot: int, seed: int = 1) -> dict:
    per_run = run_advantages(runs)
    adv_ci = [[egta.mean_ci([a[i][j] for a in per_run]) for j in range(N)] for i in range(N)]
    adv = [[adv_ci[i][j][0] if i != j else 0.0 for j in range(N)] for i in range(N)]

    # Bootstrap over runs: pair relations and cycles.
    rng = random.Random(seed)
    rel_count = {p: {} for p in PAIRS}
    cyc_count: dict[tuple, int] = {}
    any_cycle = 0
    for _ in range(boot):
        b = mean_adv(per_run, [rng.randrange(len(per_run)) for _ in per_run])
        for i in range(N):
            b[i][i] = 0.0
        for i, j in PAIRS:
            name = relation(b[i][j], b[j][i])
            rel_count[(i, j)][name] = rel_count[(i, j)].get(name, 0) + 1
        found = dominance_cycles(b)
        any_cycle += bool(found)
        for c in found:
            cyc_count[c] = cyc_count.get(c, 0) + 1

    pairs = []
    for i, j in PAIRS:
        (aij, cij, _), (aji, cji, _) = adv_ci[i][j], adv_ci[j][i]
        name = relation(aij, aji)
        clear = not any(math.isnan(v) for v in (cij, cji)) and abs(aij) > cij and abs(aji) > cji
        label = {"i dominates": f"{TYPES[i]} dominates", "j dominates": f"{TYPES[j]} dominates"}.get(name, name)
        pairs.append({"i": TYPES[i], "j": TYPES[j], "adv_ij": (aij, cij), "adv_ji": (aji, cji), "relation": label,
                      "clear": clear, "support": rel_count[(i, j)].get(name, 0) / boot if boot else NAN})

    cycles = []
    for c in dominance_cycles(adv):
        entry = {"cycle": cycle_key(c), "types": [TYPES[k] for k in c],
                 "support": cyc_count.get(c, 0) / boot if boot else NAN,
                 "clear": all(adv_ci[c[(k + 1) % len(c)]][c[k]][0] - adv_ci[c[(k + 1) % len(c)]][c[k]][1] > 0
                              and adv_ci[c[k]][c[(k + 1) % len(c)]][0] + adv_ci[c[k]][c[(k + 1) % len(c)]][1] < 0
                              for k in range(len(c)))}
        if len(c) == 3:
            entry["det"], entry["dynamics"] = cycle_stability(adv, c)
        cycles.append(entry)
    # Cycles that appear in some resamples but not in the point estimate.
    near = [{"cycle": cycle_key(c), "support": n / boot} for c, n in sorted(cyc_count.items(), key=lambda kv: -kv[1])
            if c not in dominance_cycles(adv) and n / boot >= 0.05]

    br = best_response_path(adv)
    rep = replicator_outcomes(adv) if not any(math.isnan(v) for row in adv for v in row) else None

    # Observed rotation per triple, with the direction the matrix predicts (if the triple is a dominance cycle).
    predicted = {}
    for c in dominance_cycles(adv):
        if len(c) == 3:
            canon = tuple(sorted(c))
            # +1 if the cycle runs in the canonical (written) order of the triple, -1 if reversed.
            rot = c.index(canon[0])
            predicted[canon] = +1 if c[rot:] + c[:rot] == canon else -1
    rotation_rows = []
    for t in TRIPLES:
        key = "|".join(TYPES[k] for k in t)
        vals = [r["rotation"].get(key, NAN) for r in runs]
        m, ci, n = egta.mean_ci(vals)
        valid = [v for v in vals if not math.isnan(v)]
        rotation_rows.append({"triple": [TYPES[k] for k in t], "turns_per_1000": (m, ci), "runs": n,
                              "positive_runs": sum(1 for v in valid if v > 0),
                              "predicted": predicted.get(t, 0)})

    observed = [st.mean(r["freq"][k] for r in runs) for k in range(N)]
    # A type can only be in a dominance cycle if it beats some type and is beaten by another.
    candidates = [TYPES[i] for i in range(N)
                  if any(dominates(adv, i, j) for j in range(N)) and any(dominates(adv, j, i) for j in range(N))]
    return {"runs": len(runs), "types": list(TYPES), "adv": [[adv_ci[i][j][:2] for j in range(N)] for i in range(N)],
            "pairs": pairs, "cycles": cycles, "near_cycles": near, "any_cycle_support": any_cycle / boot if boot else NAN,
            "cycle_candidates": candidates,
            "best_response": {"next": [None if k is None else TYPES[k] for k in br["best_response"]],
                              "cycles": [[TYPES[k] for k in c] for c in br["cycles"]]},
            "replicator": None if rep is None else
            {"ends": [{"state": dict(zip(TYPES, e["state"])), "starts": e["starts"], "slow": e["slow"]}
                      for e in rep["ends"]],
             "oscillating": rep["oscillating"], "starts": rep["starts"]},
            "rotation": rotation_rows, "observed_frequency": dict(zip(TYPES, observed))}


# ----------------------------------------------------------------------------- report

def f2(pair, digits: int = 2) -> str:
    m, ci = pair
    return egta.fmt(m, ci, digits)


def composition(state: dict[str, float]) -> str:
    parts = [f"{t} {v:.2f}" for t, v in state.items() if v >= 0.005]
    return ", ".join(parts) or "-"


def report(name: str, res: dict) -> None:
    print(f"== {name}   ({res['runs']} runs)")
    print("   invasion advantage adv(ROW, COLUMN) = E(row, column) - E(column, column), 95% CI over runs")
    print("   (> 0: a rare ROW type invades a population of COLUMN)")
    print("   " + " " * 11 + "".join(f"{t:>14}" for t in TYPES))
    for i, a in enumerate(TYPES):
        print("   " + f"{a:<11}" + "".join(f"{'.':>14}" if i == j else f"{f2(res['adv'][i][j], 1):>14}"
                                          for j in range(N)))
    print("   pairs (bootstrap support of the relation over resampled runs):")
    for p in res["pairs"]:
        tag = "clear" if p["clear"] else "unclear"
        print(f"     {p['i']:<10} vs {p['j']:<10} {p['relation']:<22} {tag:<8} support {p['support']:.2f}")
    if res["cycles"]:
        for c in res["cycles"]:
            dyn = f"; det {c['det']:.1f}: {c['dynamics']}" if "det" in c else ""
            print(f"   CYCLIC DOMINANCE: {c['cycle']}  ({'clear' if c['clear'] else 'unclear'}, "
                  f"support {c['support']:.2f}{dyn})")
    else:
        print(f"   cyclic dominance: none (any 3- or 4-type cycle in {res['any_cycle_support']:.0%} of resamples)")
        cand = res["cycle_candidates"]
        print(f"   types that both beat one type and lose to another: {', '.join(cand) or 'none'}"
              + (" (a cycle needs 3)" if len(cand) < 3 else ""))
    for c in res["near_cycles"]:
        print(f"     in resamples only: {c['cycle']} ({c['support']:.0%})")
    br = res["best_response"]
    arrows = ", ".join(f"{ABBR[t]}->{ABBR[n] if n else '?'}" for t, n in zip(TYPES, br["next"]))
    loops = "; ".join(" -> ".join(c + c[:1]) if len(c) > 1 else f"{c[0]} (pure Nash equilibrium)"
                      for c in br["cycles"])
    print(f"   best invader of each resident: {arrows}   ends in: {loops or '-'}")
    rep = res["replicator"]
    if rep:
        ends = "; ".join(f"{composition(e['state'])} ({e['starts']}/{rep['starts']}{', still drifting' if e['slow'] else ''})"
                         for e in rep["ends"])
        extra = f"; keep oscillating: {rep['oscillating']}/{rep['starts']}" if rep["oscillating"] else ""
        print(f"   replicator dynamics from {rep['starts']} random starts end at: {ends}{extra}")
    print("   observed: " + composition(res["observed_frequency"]))
    print("   rotation of the living population, turns per 1000 ticks (+ = in the written order), runs with + :")
    for r in res["rotation"]:
        pred = {1: "predicted +", -1: "predicted -", 0: ""}[r["predicted"]]
        print(f"     {' -> '.join(ABBR[t] for t in r['triple']):<12} {f2(r['turns_per_1000'], 3):>14}   "
              f"{r['positive_runs']}/{r['runs']}   {pred}")
    print()


# ----------------------------------------------------------------------------- figure

# Categorical slots 1-3 of the dataviz palette (validated; every mark also carries a text label).
REL_COLOUR = {"dominates": attrition.BLUE, "coexist": "#00b894", "bistable": attrition.ORANGE}
REL_TEXT = {"dominates": "{w} wins", "coexist": "mix", "bistable": "bistable"}


def relation_kind(pair: dict) -> tuple[str, str]:
    """('dominates' | 'coexist' | 'bistable' | other, winner type or '')."""
    rel = pair["relation"]
    if rel.endswith(" dominates"):
        return "dominates", rel[: -len(" dominates")]
    return rel, ""


def cell_label(pair: dict) -> str:
    kind, winner = relation_kind(pair)
    return REL_TEXT.get(kind, kind).format(w=ABBR.get(winner, winner))


def arrow_defs() -> str:
    out = ["<defs>"]
    for kind, colour in REL_COLOUR.items():
        out.append(f"<marker id='head-{kind}' viewBox='0 0 10 10' refX='9' refY='5' markerWidth='7' markerHeight='7' "
                   f"orient='auto-start-reverse'><path d='M0,0 L10,5 L0,10 z' fill='{colour}'/></marker>")
    out.append("</defs>")
    return "".join(out)


def graph_panel(res: dict, x0: float, y0: float, name: str) -> list[str]:
    """Who beats whom among the four types: Dove in the middle, the other three on a triangle."""
    t = attrition.text
    w, h = 400, 330
    pos = {"Hawk": (x0 + w / 2, y0 + 60), "Bourgeois": (x0 + 60, y0 + h - 30), "AntiBourg": (x0 + w - 60, y0 + h - 30),
           "Dove": (x0 + w / 2, y0 + 60 + (h - 90) * 2 / 3)}
    hw, hh = 46, 15  # node half-width and half-height
    out = [t(x0, y0, f"Who beats whom: {attrition.short_name(name, compact=True)}", 13, attrition.TEXT, weight="bold"),
           t(x0, y0 + 18, "Arrows point to the type that takes over from the other.", 12, attrition.TEXT_2)]
    for p in res["pairs"]:
        kind, winner = relation_kind(p)
        if kind not in REL_COLOUR:
            continue
        a, b = p["i"], p["j"]
        if kind == "dominates" and winner == a:
            a, b = b, a  # draw from loser to winner
        (xa, ya), (xb, yb) = pos[a], pos[b]
        dx, dy = xb - xa, yb - ya
        length = math.hypot(dx, dy)
        cut = min(hw / abs(dx) if dx else math.inf, hh / abs(dy) if dy else math.inf) * length + 6
        ux, uy = dx / length, dy / length
        x1, y1, x2, y2 = xa + ux * cut, ya + uy * cut, xb - ux * cut, yb - uy * cut
        colour = REL_COLOUR[kind]
        dash = "" if p["clear"] else " stroke-dasharray='6 4'"
        heads = {"dominates": f" marker-end='url(#head-{kind})'",
                 "coexist": f" marker-start='url(#head-{kind})' marker-end='url(#head-{kind})'",
                 "bistable": ""}[kind]
        tip = (f"{p['i']} vs {p['j']}: {p['relation']} ({'clear' if p['clear'] else '95% CIs include 0'}); "
               f"adv({p['i']}, {p['j']}) = {f2(p['adv_ij'], 1)}, adv({p['j']}, {p['i']}) = {f2(p['adv_ji'], 1)}")
        out.append(f"<g><title>{escape(tip)}</title>"
                   f"<line x1='{x1:.1f}' y1='{y1:.1f}' x2='{x2:.1f}' y2='{y2:.1f}' stroke='{colour}' stroke-width='2'"
                   f"{dash}{heads}/>"
                   f"<line x1='{x1:.1f}' y1='{y1:.1f}' x2='{x2:.1f}' y2='{y2:.1f}' stroke='transparent' stroke-width='12'/>")
        mx, my = (x1 + x2) / 2, (y1 + y2) / 2
        label = cell_label(p) + ("" if p["clear"] else "?")
        out.append(f"<rect x='{mx - 4 * len(label) - 5:.1f}' y='{my - 10:.1f}' width='{8 * len(label) + 10:.1f}' "
                   f"height='17' rx='3' fill='#ffffff'/>")
        out.append(t(mx, my + 3, label, 11, attrition.TEXT, "middle"))
        out.append("</g>")
    for name_, (x, y) in pos.items():
        out.append(f"<rect x='{x - hw:.1f}' y='{y - hh:.1f}' width='{2 * hw}' height='{2 * hh}' rx='6' fill='#ffffff' "
                   f"stroke='{attrition.TEXT}' stroke-width='1.5'/>")
        out.append(t(x, y + 4, name_, 12, attrition.TEXT, "middle", "bold"))
    out.append(t(x0, y0 + h + 22, "Dashed, '?': the sign of an invasion advantage is not clear (95% CI includes 0).",
                 11, attrition.TEXT_2))
    return out


def grid_panel(results: dict[str, dict], x0: float, y0: float) -> tuple[list[str], float]:
    """Outcome of every 2-type sub-game in every condition."""
    t = attrition.text
    label_w, cw, ch = 190, 76, 22
    names = list(results)
    pairs = [(p["i"], p["j"]) for p in next(iter(results.values()))["pairs"]]
    out = [t(x0, y0, "Every pair in every condition", 13, attrition.TEXT, weight="bold"),
           t(x0, y0 + 18, "Pale: 95% CIs include 0. H Hawk, D Dove, B Bourgeois, A anti-Bourgeois.", 12, attrition.TEXT_2)]
    top = y0 + 52
    for k, (a, b) in enumerate(pairs):
        out.append(t(x0 + label_w + k * cw + cw / 2, top - 8, f"{ABBR[a]} vs {ABBR[b]}", 12, attrition.TEXT, "middle"))
    for r, name in enumerate(names):
        y = top + r * ch
        out.append(t(x0 + label_w - 8, y + 15, attrition.short_name(name, compact=True), 11, attrition.TEXT, "end"))
        cyc = results[name]["cycles"]
        for k, p in enumerate(results[name]["pairs"]):
            kind, _ = relation_kind(p)
            colour = REL_COLOUR.get(kind, attrition.GREY)
            x = x0 + label_w + k * cw
            tip = f"{name}: {p['i']} vs {p['j']}: {p['relation']} ({'clear' if p['clear'] else 'unclear'}), " \
                  f"bootstrap support {p['support']:.2f}"
            opacity = "1" if p["clear"] else "0.3"
            ink = "#ffffff" if p["clear"] else attrition.TEXT
            out.append(f"<g><title>{escape(tip)}</title>"
                       f"<rect x='{x + 1:.1f}' y='{y + 1:.1f}' width='{cw - 2}' height='{ch - 2}' rx='3' fill='{colour}' "
                       f"fill-opacity='{opacity}'/>" + t(x + cw / 2, y + 15, cell_label(p), 11, ink, "middle") + "</g>")
        if cyc:
            out.append(t(x0 + label_w + len(pairs) * cw + 8, y + 15, "cycle: " + cyc[0]["cycle"], 11, attrition.TEXT))
    bottom = top + len(names) * ch
    return out, bottom


def cycles_svg(results: dict[str, dict], reference: str, boot: int) -> str:
    n, k = len(results), sum(1 for r in results.values() if r["cycles"])
    left = graph_panel(results[reference], 20, 110, reference)
    right, bottom = grid_panel(results, 470, 110)
    legend_y = max(110 + 330 + 55, bottom + 30)  # below the graph footnote and the grid
    legend = []
    x = 20
    for kind, label in (("dominates", "one type takes over (arrow points to it)"),
                        ("coexist", "each invades the other: stable mix"),
                        ("bistable", "neither invades: whichever is common wins")):
        legend.append(f"<rect x='{x}' y='{legend_y - 11}' width='14' height='14' rx='3' fill='{REL_COLOUR[kind]}'/>")
        legend.append(attrition.text(x + 20, legend_y, label, 12, attrition.TEXT))
        x += 30 + 7 * len(label)
    width = 470 + 190 + 6 * 76 + 20 + (220 if k else 0)
    title = "Do the four fight strategies form a rock-paper-scissors cycle?"
    sub = [f"Cyclic dominance in {k} of {n} conditions ({boot} bootstrap resamples of seeds per condition).",
           "Each pair of types plays a 2-type sub-game: a rare type invades if it does better than the residents do "
           "against themselves."]
    return attrition.svg_doc(width, legend_y + 20, title, sub, [arrow_defs()] + left + right + legend)


# ----------------------------------------------------------------------------- main

def clean(v):
    if isinstance(v, float):
        return None if math.isnan(v) or math.isinf(v) else v
    if isinstance(v, dict):
        return {k: clean(x) for k, x in v.items()}
    if isinstance(v, (list, tuple)):
        return [clean(x) for x in v]
    return v


def analyse_condition(run_dirs: list[Path], late: float, min_n: int, step: int, boot: int) -> dict | None:
    runs = [r for r in (load_run(d, late, min_n, step) for d in run_dirs) if r is not None]
    return analyse(runs, boot) if runs else None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    parser.add_argument("--late", type=float, default=0.5, help="analyse the last fraction of each run (default 0.5, as egta.py)")
    parser.add_argument("--min-n", type=int, default=5, help="contests a cell needs in a run to count (default 5, as egta.py)")
    parser.add_argument("--step", type=int, default=50, help="ticks between population compositions (default 50)")
    parser.add_argument("--boot", type=int, default=1000, help="bootstrap resamples of runs (default 1000)")
    parser.add_argument("--jobs", type=int, default=min(8, os.cpu_count() or 1), help="conditions analysed in parallel")
    parser.add_argument("--reference", help="condition for the who-beats-whom panel (default: one named 'baseline', "
                                            "else the batch's default condition, else the first)")
    args = parser.parse_args()

    conditions = egta.find_conditions(args.path)
    names = list(conditions)
    work = [(conditions[n], args.late, args.min_n, args.step, args.boot) for n in names]
    if args.jobs > 1 and len(names) > 1:
        with ProcessPoolExecutor(max_workers=args.jobs) as pool:
            results = list(pool.map(analyse_condition, *zip(*work)))
    else:
        results = [analyse_condition(*w) for w in work]

    out = {}
    for name, res in zip(names, results):
        if res is None:
            print(f"== {name}: no physical-mode runs with contests.csv and births.csv (run with --contest-log)\n")
            continue
        report(name, res)
        out[name] = res
    if not out:
        return 1
    with_cycle = [n for n, r in out.items() if r["cycles"]]
    print(f"Cyclic dominance in {len(with_cycle)}/{len(out)} conditions"
          + (": " + ", ".join(with_cycle) if with_cycle else "."))
    rows = [r for res in out.values() for r in res["rotation"] if not math.isnan(r["turns_per_1000"][1])]
    nonzero = [r for r in rows if abs(r["turns_per_1000"][0]) > r["turns_per_1000"][1]]
    print(f"Observed rotation: 95% CI excludes 0 for {len(nonzero)} of {len(rows)} condition x triple tests "
          f"(about {0.05 * len(rows):.0f} expected by chance); largest |mean| "
          f"{max((abs(r['turns_per_1000'][0]) for r in rows), default=NAN):.3f} turns per 1000 ticks.")

    reference = args.reference if args.reference in out else next(
        (n for n in out if "baseline" in n), None) or attrition.default_condition(args.path, list(out)) or next(iter(out))
    target = args.path / "cycles.json"
    target.write_text(json.dumps(clean(out), indent=2, allow_nan=False))
    figure = args.path / "cycles.svg"
    figure.write_text(cycles_svg(out, reference, args.boot), encoding="utf-8")
    print(f"Wrote {target}, {figure}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
