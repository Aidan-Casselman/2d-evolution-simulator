#!/usr/bin/env python3
"""Does an invader's success depend on the residents' ownership convention? (E6 follow-up)

    python analysis/invasion_conventions.py results/final/E6_invasion [--window 5000]

E6 found Bourgeois invaders (hold as owner, leave as intruder) indistinguishable from neutral on average. The war
of attrition analysis (attrition.py) found that each population settles on its own convention by accident: owners
win (Bourgeois) in some runs, intruders win (anti-Bourgeois) in others. This script tests the obvious explanation:
Bourgeois invaders do well among Bourgeois residents and badly among anti-Bourgeois ones, and the two cancel out.

Per run, the residents' convention is read from the food fights in the `window` ticks before the invasion (identical
in every condition with the same seed, since invasion draws no random numbers before its tick): the share of
decided fights won by the owner (side a in contests.csv), classified as in attrition.py (> 0.6 Bourgeois,
< 0.4 anti-Bourgeois, otherwise none). The invader's result is its final share of the population minus the neutral
control's on the same seed (paired, so the shared pre-invasion history cancels). Reported per convention group,
mean with 95% CI, plus the correlation of owner win share with the paired difference across all runs.

Needs contests.csv (logging.contestLog). Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import gzip
import json
import math
import statistics as st
import sys
from pathlib import Path

CONVENTION = 0.6  # same threshold as attrition.py


def open_log(run: Path, name: str):
    for p in (run / name, run / (name + ".gz")):
        if p.exists():
            return gzip.open(p, "rt", newline="", encoding="utf-8") if p.suffix == ".gz" else p.open(newline="", encoding="utf-8")
    return None


def owner_win_share(run: Path, start: int, end: int) -> float:
    f = open_log(run, "contests.csv")
    if f is None:
        return math.nan
    owner = decided = 0
    with f:
        for r in csv.DictReader(f):
            t = int(r["tick"])
            if t < start or t >= end or r["kind"] != "fight":
                continue
            w = int(r["winner_id"])
            if w == int(r["a_id"]):
                owner += 1; decided += 1
            elif w == int(r["b_id"]):
                decided += 1
    return owner / decided if decided else math.nan


def end_share(run: Path) -> float:
    f = open_log(run, "timeseries.csv")
    with f:
        last = list(csv.DictReader(f))[-1]
    pop = int(last["population"])
    return int(last["invaders"]) / pop if pop else math.nan


def convention(s: float) -> str:
    if math.isnan(s):
        return "unknown"
    return "Bourgeois" if s > CONVENTION else "anti-Bourgeois" if s < 1 - CONVENTION else "none"


def mean_ci(v: list[float]) -> str:
    v = [x for x in v if not math.isnan(x)]
    if not v:
        return "-"
    if len(v) == 1:
        return f"{100 * v[0]:+.1f}"
    return f"{100 * st.mean(v):+.1f} ± {100 * 1.96 * st.stdev(v) / math.sqrt(len(v)):.1f}"


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("batch", type=Path, help="the E6_invasion folder")
    ap.add_argument("--window", type=int, default=5000, help="ticks before the invasion used to read the convention")
    args = ap.parse_args()

    conds = {p.name.split("__")[-1]: p for p in args.batch.iterdir() if p.is_dir() and "phys_" in p.name}
    if "phys_neutral" not in conds:
        print("No phys_neutral condition found."); return 1
    t0 = json.loads(next(conds["phys_neutral"].glob("seed_*/config.resolved.json")).read_text())["invasion"]["tick"]

    neutral = {}
    residents = {}
    for run in sorted(conds["phys_neutral"].glob("seed_*")):
        if (run / "summary.json").exists():
            neutral[run.name] = end_share(run)
            residents[run.name] = owner_win_share(run, t0 - args.window, t0)

    groups = ["Bourgeois", "none", "anti-Bourgeois"]
    counts = {g: sum(1 for s in residents.values() if convention(s) == g) for g in groups}
    print(f"Resident convention in ticks {t0 - args.window}-{t0 - 1} (owner share of decided fights), "
          f"{len(residents)} seeds: " + ", ".join(f"{g} {counts[g]}" for g in groups))
    print("Final invader share minus the neutral control on the same seed, in points (mean ± 95% CI):\n")
    print(f"{'invader':<16}" + "".join(f"{g + ' residents':>26}" for g in groups) + f"{'all':>18}{'r(owner share, diff)':>24}")
    out = {"window": args.window, "resident_counts": counts, "conditions": {}}
    for name in ("phys_bourgeois", "phys_hawk", "phys_dove"):
        if name not in conds:
            continue
        diffs = {}
        for run in sorted(conds[name].glob("seed_*")):
            if run.name in neutral and (run / "summary.json").exists():
                diffs[run.name] = end_share(run) - neutral[run.name]
        by = {g: [d for s, d in diffs.items() if convention(residents[s]) == g] for g in groups}
        xs = [residents[s] for s in diffs if not math.isnan(residents[s])]
        ys = [diffs[s] for s in diffs if not math.isnan(residents[s])]
        r = st.correlation(xs, ys) if len(xs) > 2 and len(set(ys)) > 1 else math.nan
        print(f"{name:<16}" + "".join(f"{mean_ci(by[g]) + f' (n={len(by[g])})':>26}" for g in groups)
              + f"{mean_ci(list(diffs.values())):>18}{r:>24.2f}")
        out["conditions"][name] = {"by_convention": {g: by[g] for g in groups}, "r_owner_share_diff": r,
                                   "per_seed": {s: {"owner_share": residents[s], "diff": d} for s, d in diffs.items()}}
    (args.batch / "invasion_conventions.json").write_text(json.dumps(out, indent=2, default=lambda v: None))
    print(f"\nWrote {args.batch / 'invasion_conventions.json'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
