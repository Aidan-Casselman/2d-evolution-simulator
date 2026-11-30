#!/usr/bin/env python3
"""Niche analysis: do distinct ecological roles (hunters vs grazers, carnivores vs herbivores) evolve?

    python analysis/niche.py results/<batch or run> [--late 0.5]

Uses the organism snapshots (organisms.csv, plain or .gz) from the late part of each run. Per condition,
over seeds (mean with 95% CI):

- diet: mean, and the share of herbivores (d < 0.2), generalists (0.2-0.8) and carnivores (d > 0.8).
  A real niche split shows up as both herbivores and carnivores being common at once.
- correlations within each population between size, aggression and diet (only when both traits vary).
  A positive size-aggression or diet-aggression correlation means the hunters are a distinct kind of organism.
- mean size and aggression of carnivores vs herbivores, when both exist.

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

PAIRS = [("size", "aggression"), ("diet", "aggression"), ("diet", "size")]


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


def fmt(m: float, ci: float, digits: int = 2) -> str:
    if math.isnan(m):
        return "-"
    return f"{m:.{digits}f}" if math.isnan(ci) else f"{m:.{digits}f} ± {ci:.{digits}f}"


def analyse_run(run: Path, late: float) -> dict | None:
    snapshots = find_log(run, "organisms.csv")
    summary_path = run / "summary.json"
    if snapshots is None or not summary_path.exists():
        return None
    cutoff = json.loads(summary_path.read_text())["ticksRun"] * (1 - late)
    with open_log(snapshots) as f:
        rows = [r for r in csv.DictReader(f) if int(r["tick"]) >= cutoff]
    if not rows:
        return None

    traits = {t: [float(r[t]) if r.get(t) not in (None, "") else 0.0 for r in rows] for t in ("size", "aggression", "diet")}
    out = {}
    for a, b in PAIRS:
        xa, xb = traits[a], traits[b]
        out[f"corr_{a}_{b}"] = st.correlation(xa, xb) if len(set(xa)) > 1 and len(set(xb)) > 1 else math.nan

    diet = traits["diet"]
    n = len(diet)
    out["diet_mean"] = st.mean(diet)
    out["herbivores"] = sum(1 for d in diet if d < 0.2) / n
    out["generalists"] = sum(1 for d in diet if 0.2 <= d <= 0.8) / n
    out["carnivores"] = sum(1 for d in diet if d > 0.8) / n
    for group, test in (("carnivore", lambda d: d > 0.8), ("herbivore", lambda d: d < 0.2)):
        idx = [i for i, d in enumerate(diet) if test(d)]
        out[f"{group}_size"] = st.mean(traits["size"][i] for i in idx) if idx else math.nan
        out[f"{group}_aggression"] = st.mean(traits["aggression"][i] for i in idx) if idx else math.nan
    return out


def find_conditions(path: Path) -> dict[str, list[Path]]:
    if (path / "summary.json").exists():
        return {path.name: [path]}
    manifest = path / "batch.json"
    names = ([c["name"] for c in json.loads(manifest.read_text())["conditions"]] if manifest.exists()
             else sorted(p.name for p in path.iterdir() if p.is_dir()))
    return {n: sorted(p for p in (path / n).glob("seed_*") if (p / "summary.json").exists()) for n in names}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    parser.add_argument("--late", type=float, default=0.5, help="analyse snapshots in the last fraction of each run (default 0.5)")
    args = parser.parse_args()

    results = {}
    for name, runs in find_conditions(args.path).items():
        per_run = [r for r in (analyse_run(d, args.late) for d in runs) if r is not None]
        if not per_run:
            print(f"== {name}: no organisms.csv snapshots\n")
            continue
        agg = {k: mean_ci([r[k] for r in per_run]) for k in per_run[0]}
        results[name] = agg
        print(f"== {name}   ({len(per_run)} runs)")
        print(f"   diet mean {fmt(*agg['diet_mean'])}   herbivores {fmt(*agg['herbivores'])}   "
              f"generalists {fmt(*agg['generalists'])}   carnivores {fmt(*agg['carnivores'])}")
        corr = []
        for a, b in PAIRS:
            key = f"corr_{a}_{b}"
            vals = [r[key] for r in per_run if not math.isnan(r[key])]
            if vals:
                corr.append(f"{a}~{b} {fmt(*agg[key], digits=2)} (positive in {sum(v > 0 for v in vals)}/{len(vals)})")
        print("   correlations: " + ("; ".join(corr) if corr else "-"))
        if not math.isnan(agg["carnivore_size"][0]) and not math.isnan(agg["herbivore_size"][0]):
            print(f"   carnivores: size {fmt(*agg['carnivore_size'])}, aggression {fmt(*agg['carnivore_aggression'])}   "
                  f"herbivores: size {fmt(*agg['herbivore_size'])}, aggression {fmt(*agg['herbivore_aggression'])}")
        print()

    out = args.path / "niche.json"
    out.write_text(json.dumps(results, indent=2, default=lambda v: None))
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
