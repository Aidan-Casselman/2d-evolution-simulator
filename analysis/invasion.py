#!/usr/bin/env python3
"""Invasion analysis: does a rare strategy spread, persist, or die out?

    python analysis/invasion.py results/<batch or run>

For runs with invasion.enabled (see InvasionConfig), reads the `invaders` column of timeseries.csv and reports,
per condition over seeds (mean with 95% CI):

- invader share of the population right after the invasion, 1000 and 5000 ticks later, and at the end
- persisted: the share of runs in which the invader lineage is still alive at the end
- spread: the share of runs in which it ends above its starting share

Drift alone makes a neutral 5% lineage either vanish or wander, so every condition is compared with a neutral
control (a condition whose name contains "neutral" and the same prefix before it, e.g. phys_neutral for
phys_hawk): the difference in final share, and whether its CI excludes zero.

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


def find_log(run: Path, name: str) -> Path | None:
    for candidate in (run / name, run / (name + ".gz")):
        if candidate.exists():
            return candidate
    return None


def open_log(path: Path):
    if path.suffix == ".gz":
        return gzip.open(path, "rt", newline="", encoding="utf-8")
    return path.open(newline="", encoding="utf-8")


def mean_ci(values: list[float]) -> tuple[float, float]:
    values = [v for v in values if not math.isnan(v)]
    if not values:
        return math.nan, math.nan
    if len(values) == 1:
        return values[0], math.nan
    return st.mean(values), 1.96 * st.stdev(values) / math.sqrt(len(values))


def fmt(m: float, ci: float, pct: bool = True) -> str:
    if math.isnan(m):
        return "-"
    if pct:
        return f"{100 * m:.1f}%" if math.isnan(ci) else f"{100 * m:.1f}% ± {100 * ci:.1f}"
    return f"{m:.2f}" if math.isnan(ci) else f"{m:.2f} ± {ci:.2f}"


def analyse_run(run: Path) -> dict | None:
    config = json.loads((run / "config.resolved.json").read_text())
    if not config.get("invasion", {}).get("enabled"):
        return None
    t0 = config["invasion"]["tick"]
    log = find_log(run, "timeseries.csv")
    if log is None:
        return None
    with open_log(log) as f:
        rows = [(int(r["tick"]), int(r["population"]), int(r["invaders"])) for r in csv.DictReader(f) if r.get("invaders") not in (None, "")]
    if not rows:
        return None

    def share_at(tick: int) -> float:
        # First logged row at or after the tick; NaN if the run ended before it.
        for t, pop, inv in rows:
            if t >= tick:
                return inv / pop if pop else math.nan
        return math.nan

    start = share_at(t0)
    end_tick, end_pop, end_inv = rows[-1]
    end = end_inv / end_pop if end_pop else math.nan
    return {
        "start": start,
        "plus1000": share_at(t0 + 1000),
        "plus5000": share_at(t0 + 5000),
        "end": end,
        "persisted": 1.0 if end_inv > 0 else 0.0,
        "spread": 1.0 if not math.isnan(start) and not math.isnan(end) and end > start else 0.0,
    }


def find_conditions(path: Path) -> dict[str, list[Path]]:
    if (path / "summary.json").exists():
        return {path.name: [path]}
    manifest = path / "batch.json"
    names = ([c["name"] for c in json.loads(manifest.read_text())["conditions"]] if manifest.exists()
             else sorted(p.name for p in path.iterdir() if p.is_dir()))
    return {n: sorted(p for p in (path / n).glob("seed_*") if (p / "summary.json").exists()) for n in names}


def neutral_for(name: str, names: list[str]) -> str | None:
    """phys_hawk -> phys_neutral: same text before the last underscore-separated label."""
    if "neutral" in name:
        return None
    base = name.rsplit("_", 1)[0]
    for other in names:
        if "neutral" in other and other.rsplit("_", 1)[0] == base:
            return other
    return None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    args = parser.parse_args()

    per_condition: dict[str, list[dict]] = {}
    for name, runs in find_conditions(args.path).items():
        results = [r for r in (analyse_run(d) for d in runs) if r is not None]
        if results:
            per_condition[name] = results
    if not per_condition:
        print("No runs with invasion.enabled found.")
        return 0

    names = list(per_condition)
    summary = {}
    for name, results in per_condition.items():
        agg = {k: mean_ci([r[k] for r in results]) for k in results[0]}
        summary[name] = agg
        print(f"== {name}   ({len(results)} runs)")
        print(f"   invader share: start {fmt(*agg['start'])}   +1000 ticks {fmt(*agg['plus1000'])}   "
              f"+5000 {fmt(*agg['plus5000'])}   end {fmt(*agg['end'])}")
        print(f"   persisted in {fmt(agg['persisted'][0], math.nan)} of runs, spread above its start in {fmt(agg['spread'][0], math.nan)}")
        neutral = neutral_for(name, names)
        if neutral:
            diff = [r["end"] for r in results]
            base = [r["end"] for r in per_condition[neutral]]
            m = st.mean(diff) - st.mean(base)
            ci = 1.96 * math.sqrt(st.variance(diff) / len(diff) + st.variance(base) / len(base)) if len(diff) > 1 and len(base) > 1 else math.nan
            verdict = ("does better than neutral" if m - ci > 0 else "does worse than neutral" if m + ci < 0
                       else "not distinguishable from neutral")
            print(f"   vs {neutral}: end share {'+' if m >= 0 else ''}{100 * m:.1f} points ± {100 * ci:.1f}  ->  {verdict}")
            agg["vs_neutral"] = (m, ci, verdict)
        print()

    out = (args.path if args.path.is_dir() else args.path.parent) / "invasion.json"
    out.write_text(json.dumps(summary, indent=2, default=lambda v: None))
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
