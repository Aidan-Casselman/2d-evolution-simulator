#!/usr/bin/env python3
"""What makes true predators (carnivores) viable? Factorial analysis of a run_batch.py sweep (E10).

    python analysis/viability.py results/final/E10_predator_viability [--late 0.5]

The batch is a full cross of --sweep factors (e.g. ambush hits x kill value x plant supply x diet trade-off shape).
Per run, from the organism snapshots in the late part of the run (niche.py's measures):

- carnivores: share of organisms with diet d > 0.8 (true carnivores, the headline outcome);
- meat-reliant: share with d > 0.5 (gets more from a kill than from a plant of the same value);
- diet mean;
plus, from summary.json, kills per 1000 ticks and the final population.

Reported:
1. Every condition: mean with 95% CI over seeds, and in how many runs carnivores made up at least 5%.
2. Main effects: for each factor, the change in each outcome from its lowest to its highest level, averaged over
   every combination of the other factors (each combination weighted equally, so the factorial design stays
   balanced), with a 95% CI from the per-condition standard errors. Factors are ranked by their effect on the
   headline outcome: this answers "what influences carnivore viability the most".
3. Two-way interactions between factors (lowest/highest levels): how much the effect of one factor changes when
   the other is high instead of low. A large interaction means two conditions only work together.

Writes viability.json next to the batch. Standard library only.
"""

from __future__ import annotations

import argparse
import itertools
import json
import math
import statistics as st
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from niche import analyse_run, fmt, mean_ci  # noqa: E402

OUTCOMES = [("carnivores", "carnivores (d > 0.8)"), ("meat_reliant", "meat-reliant (d > 0.5)"),
            ("diet_mean", "diet mean"), ("kills_per_k", "kills / 1000 ticks"), ("population", "final population")]
HEADLINE = "carnivores"


def per_run(run: Path, late: float) -> dict | None:
    niche = analyse_run(run, late)
    if niche is None:
        return None
    summary = json.loads((run / "summary.json").read_text())
    ticks = max(summary.get("ticksRun") or 1, 1)
    out = {"carnivores": niche["carnivores"], "diet_mean": niche["diet_mean"],
           "kills_per_k": 1000 * (summary.get("predationKills") or 0) / ticks,
           "population": float(summary.get("finalPopulation") or 0)}
    return out  # meat_reliant is added by meat_reliant_share (niche.py only bins at 0.2 / 0.8)


def meat_reliant_share(run: Path, late: float) -> float:
    import csv
    from niche import find_log, open_log
    snapshots = find_log(run, "organisms.csv")
    cutoff = json.loads((run / "summary.json").read_text())["ticksRun"] * (1 - late)
    with open_log(snapshots) as f:
        diets = [float(r["diet"] or 0) for r in csv.DictReader(f) if int(r["tick"]) >= cutoff]
    return sum(d > 0.5 for d in diets) / len(diets) if diets else math.nan


def se(values: list[float]) -> float:
    values = [v for v in values if not math.isnan(v)]
    return st.stdev(values) / math.sqrt(len(values)) if len(values) > 1 else math.nan


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="batch folder made by run_batch.py with --sweep factors")
    parser.add_argument("--late", type=float, default=0.5, help="analyse the last fraction of each run (default 0.5)")
    args = parser.parse_args()

    batch = json.loads((args.path / "batch.json").read_text())
    conditions = batch["conditions"]
    factors: dict[str, list[str]] = {}
    for c in conditions:
        for k, v in c.get("sets", {}).items():
            factors.setdefault(k, [])
            if v not in factors[k]:
                factors[k].append(v)
    factors = {k: sorted(v, key=float) for k, v in factors.items() if len(v) > 1}
    if not factors:
        print("no sweep factors found in batch.json")
        return 1

    cells: dict[tuple, dict] = {}
    print("== Conditions (mean ± 95% CI over seeds)\n")
    for c in conditions:
        runs = sorted(p for p in (args.path / c["name"]).glob("seed_*") if (p / "summary.json").exists())
        rows = []
        for run in runs:
            r = per_run(run, args.late)
            if r is None:
                continue
            r["meat_reliant"] = meat_reliant_share(run, args.late)
            rows.append(r)
        if not rows:
            continue
        key = tuple(c["sets"][f] for f in factors)
        stats = {o: (mean_ci([r[o] for r in rows]), se([r[o] for r in rows])) for o, _ in OUTCOMES}
        with_carn = sum(r["carnivores"] >= 0.05 for r in rows)
        cells[key] = {"n": len(rows), "stats": stats, "runs_with_carnivores": with_carn}
        label = ", ".join(f"{f.split('.')[-1]}={v}" for f, v in zip(factors, key))
        print(f"{label}   ({len(rows)} runs; carnivores >= 5% in {with_carn})")
        print("   " + "   ".join(f"{name} {fmt(*stats[o][0])}" for o, name in OUTCOMES))

    names = list(factors)

    def effect(outcome: str, f: str, lo: str, hi: str, fixed: dict[str, str] | None = None):
        diffs, var = [], 0.0
        others = [n for n in names if n != f and (fixed is None or n not in fixed)]
        for combo in itertools.product(*(factors[n] for n in others)):
            assign = dict(zip(others, combo)) | (fixed or {})
            k_lo = tuple(lo if n == f else assign[n] for n in names)
            k_hi = tuple(hi if n == f else assign[n] for n in names)
            if k_lo not in cells or k_hi not in cells:
                continue
            (m_lo, _), s_lo = cells[k_lo]["stats"][outcome]
            (m_hi, _), s_hi = cells[k_hi]["stats"][outcome]
            diffs.append(m_hi - m_lo)
            var += (0 if math.isnan(s_lo) else s_lo ** 2) + (0 if math.isnan(s_hi) else s_hi ** 2)
        if not diffs:
            return math.nan, math.nan
        return st.mean(diffs), 1.96 * math.sqrt(var) / len(diffs)

    print("\n== Main effects: lowest -> highest level, averaged over the other factors (95% CI)\n")
    main_effects = {}
    for f in names:
        lo, hi = factors[f][0], factors[f][-1]
        main_effects[f] = {o: effect(o, f, lo, hi) for o, _ in OUTCOMES}
    ranked = sorted(names, key=lambda f: -abs(main_effects[f][HEADLINE][0]))
    for f in ranked:
        lo, hi = factors[f][0], factors[f][-1]
        print(f"{f} {lo} -> {hi}")
        print("   " + "   ".join(f"{name} {fmt(*main_effects[f][o], digits=3)}" for o, name in OUTCOMES))
        if len(factors[f]) > 2:
            steps = []
            for a, b in zip(factors[f], factors[f][1:]):
                steps.append(f"{a}->{b}: {fmt(*effect(HEADLINE, f, a, b), digits=3)}")
            print(f"   carnivores by step: {'; '.join(steps)}")

    print(f"\n== Two-way interactions on {HEADLINE}: effect of A when B is high minus when B is low\n")
    interactions = {}
    for a, b in itertools.combinations(names, 2):
        lo_b, hi_b = factors[b][0], factors[b][-1]
        e_lo = effect(HEADLINE, a, factors[a][0], factors[a][-1], fixed={b: lo_b})
        e_hi = effect(HEADLINE, a, factors[a][0], factors[a][-1], fixed={b: hi_b})
        inter = (e_hi[0] - e_lo[0], math.hypot(e_hi[1], e_lo[1]))
        interactions[f"{a} x {b}"] = {"effect_when_low": e_lo, "effect_when_high": e_hi, "interaction": inter}
        print(f"{a} x {b}: effect of {a.split('.')[-1]} {fmt(*e_lo, digits=3)} when {b.split('.')[-1]}={lo_b}, "
              f"{fmt(*e_hi, digits=3)} when {b.split('.')[-1]}={hi_b}; interaction {fmt(*inter, digits=3)}")

    best = max(cells, key=lambda k: cells[k]["stats"][HEADLINE][0][0])
    print("\nMost carnivores: " + ", ".join(f"{f.split('.')[-1]}={v}" for f, v in zip(names, best))
          + f" -> {fmt(*cells[best]['stats'][HEADLINE][0])}")

    out = {"factors": factors,
           "cells": {"|".join(k): {"n": v["n"], "runs_with_carnivores": v["runs_with_carnivores"],
                                   **{o: v["stats"][o][0] for o, _ in OUTCOMES}} for k, v in cells.items()},
           "main_effects": main_effects, "ranking": ranked, "interactions": interactions}
    (args.path / "viability.json").write_text(json.dumps(out, indent=2, default=lambda v: None))
    print(f"\nWrote {args.path / 'viability.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
