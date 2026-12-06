#!/usr/bin/env python3
"""Summarise a batch produced by run_batch.py: one block per condition, mean +/- 95% CI over seeds.

    python experiments/scripts/summarize_batch.py results/<batch name> [--late 0.5]

Per condition it reports:
- runs, extinctions, final population
- trait means averaged over the late part of each run (default: second half), so a single noisy
  final tick does not dominate: hawkishness, fight tendency (P(hold) in physical mode), aggression,
  speed, sensing
- deaths by cause as shares of all deaths, and contest/attack outcome counts

It also writes <batch>/condition_summary.csv with the same numbers, one row per condition.
Standard library only.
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

LATE_TRAITS = [
    ("population", "population"),
    ("mean_hawkishness", "hawkishness"),
    ("mean_fight_tendency", "fight tendency"),
    ("mean_aggression", "aggression"),
    ("mean_speed", "speed"),
    ("mean_sensing", "sensing"),
    ("mean_size", "size"),
    ("mean_diet", "diet"),
    ("species_count", "species"),
    ("mean_tolerance", "tolerance"),
    ("mean_hunger", "hunger"),
    ("waiting_for_mate", "waiting for mate"),
]

DEATH_FIELDS = [
    ("starvationDeaths", "starved"),
    ("foodFightDeaths", "food fight"),
    ("predatedDeaths", "predated"),
    ("killedByPreyDeaths", "hunter killed by prey"),
]

COUNT_FIELDS = [
    ("births", "births"),
    ("foodContests", "food contests"),
    ("hawkHawk", "HH"),
    ("hawkDove", "HD"),
    ("doveDove", "DD"),
    ("ownerWins", "owner won"),
    ("intruderWins", "intruder won"),
    ("noWinner", "nobody won"),
    ("attacks", "attacks"),
    ("predationKills", "prey eaten"),
    ("defenderKills", "attacker eaten"),
    ("escapes", "escaped"),
    ("attacksAbandoned", "abandoned"),
    ("attacksWithinSpecies", "attacks on kin"),
    ("withinSpeciesKills", "kin eaten"),
    ("sexualBirths", "sexual births"),
    ("fallbackBirths", "fallback births"),
]


def find_log(run: Path, name: str) -> Path | None:
    """A run's log, plain (x.csv) or gzip-compressed by run_batch.py (x.csv.gz)."""
    for candidate in (run / name, run / (name + ".gz")):
        if candidate.exists():
            return candidate
    return None


def open_log(path: Path):
    """Open a plain or .gz CSV log as text."""
    if path.suffix == ".gz":
        return gzip.open(path, "rt", newline="", encoding="utf-8")
    return path.open(newline="", encoding="utf-8")


def mean_ci(values: list[float]) -> tuple[float, float]:
    """Mean and 95% CI half-width (normal approximation; 0 for a single value)."""
    values = [v for v in values if v is not None and not math.isnan(v)]
    if not values:
        return math.nan, math.nan
    if len(values) == 1:
        return values[0], 0.0
    return st.mean(values), 1.96 * st.stdev(values) / math.sqrt(len(values))


def fmt(m: float, ci: float, digits: int = 3) -> str:
    if math.isnan(m):
        return "-"
    return f"{m:.{digits}f} ± {ci:.{digits}f}"


def late_means(timeseries: Path, late: float) -> dict[str, float]:
    """Average each trait column over the last `late` fraction of the run's rows."""
    with open_log(timeseries) as f:
        rows = list(csv.DictReader(f))
    if not rows:
        return {}
    last_tick = int(rows[-1]["tick"])
    cutoff = last_tick * (1 - late)
    out = {}
    for column, _ in LATE_TRAITS:
        vals = [float(r[column]) for r in rows if column in r and r[column] != "" and int(r["tick"]) >= cutoff]
        out[column] = st.mean(vals) if vals else math.nan
    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("batch", type=Path, help="batch folder (contains batch.json and condition folders)")
    parser.add_argument("--late", type=float, default=0.5, help="fraction of each run to average traits over (default 0.5)")
    args = parser.parse_args()

    manifest_path = args.batch / "batch.json"
    if not manifest_path.exists():
        sys.exit(f"No batch.json in {args.batch}")
    manifest = json.loads(manifest_path.read_text())

    print(f"Batch: {args.batch.name}   seeds: {len(manifest['seeds'])}   fixed: {' '.join(manifest['sets']) or '-'}")
    print(f"Git: {manifest['git']['commit'][:8]}{' (dirty)' if manifest['git']['dirty'] else ''}   "
          f"traits averaged over the last {args.late:.0%} of each run\n")

    table = []
    for condition in manifest["conditions"]:
        folder = args.batch / condition["name"]
        summaries, lates = [], []
        for seed_dir in sorted(folder.glob("seed_*")):
            summary_path = seed_dir / "summary.json"
            if not summary_path.exists():
                continue
            summaries.append(json.loads(summary_path.read_text()))
            lates.append(late_means(find_log(seed_dir, "timeseries.csv"), args.late))
        if not summaries:
            print(f"== {condition['name']}: no finished runs\n")
            continue

        row = {"condition": condition["name"], **{f"sweep:{k}": v for k, v in condition["sweep"].items()}}
        extinct = sum(1 for s in summaries if s.get("extinct"))
        ticks = [s["ticksRun"] for s in summaries]
        row.update(runs=len(summaries), extinct=extinct, mean_ticks=st.mean(ticks))

        print(f"== {condition['name']}  ({len(summaries)} runs, {extinct} extinct, {st.mean(ticks):.0f} ticks avg)")
        m, ci = mean_ci([s["finalPopulation"] for s in summaries])
        row.update(final_population=m, final_population_ci=ci)
        print(f"   final population      {fmt(m, ci, 1)}")
        for column, label in LATE_TRAITS:
            m, ci = mean_ci([l.get(column, math.nan) for l in lates])
            row.update({f"late_{column}": m, f"late_{column}_ci": ci})
            if not math.isnan(m):
                print(f"   late {label:<17}{fmt(m, ci, 1 if column in ('population', 'mean_sensing', 'species_count', 'waiting_for_mate') else 3)}")

        totals = {field: [s.get(field, 0) or 0 for s in summaries] for field, _ in DEATH_FIELDS}
        all_deaths = [sum(totals[f][i] for f, _ in DEATH_FIELDS) for i in range(len(summaries))]
        parts = []
        for field, label in DEATH_FIELDS:
            shares = [totals[field][i] / all_deaths[i] if all_deaths[i] else math.nan for i in range(len(summaries))]
            m, ci = mean_ci(shares)
            row.update({f"share_{field}": m, f"share_{field}_ci": ci})
            if not math.isnan(m) and m > 0:
                parts.append(f"{label} {m:.0%}±{ci:.0%}")
        print(f"   deaths (share)        {', '.join(parts) or '-'}")

        counts = []
        for field, label in COUNT_FIELDS:
            vals = [s.get(field) for s in summaries if s.get(field) is not None]
            if not vals or not any(vals):
                continue
            m = st.mean(vals)
            row[f"mean_{field}"] = m
            counts.append(f"{label} {m:.0f}")
        print(f"   counts (mean/run)     {', '.join(counts)}")
        print()
        table.append(row)

    out = args.batch / "condition_summary.csv"
    fields = []
    for row in table:
        fields += [k for k in row if k not in fields]
    with out.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=fields)
        writer.writeheader()
        writer.writerows(table)
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
