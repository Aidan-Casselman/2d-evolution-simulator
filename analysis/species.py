#!/usr/bin/env python3
"""Species analysis: do tag-recognising species coexist, and do they become different kinds of organism?

    python analysis/species.py results/<batch or run> [--late 0.5]

Species are clusters of the heritable tag on the circle [0, 1): sorted tags split wherever the gap to the next one
is larger than species.clusterGap, and a cluster counts once it has species.minSpeciesSize members (the same rule
as Species.Count in the sim; both values come from each run's resolved config). Per condition, over seeds (mean
with 95% CI):

- coexistence: final species count, the share of runs that end with 2+ species, and the first tick the population
  is down to one species (exclusion), from timeseries.csv.
- recognition: evolved tolerance and hunger, and the share of attacks (and kills) aimed at recognised kin (prey whose
  tag is within the hunter's own tolerance), from summary.json. A low share means recognition is in use; hunger > 0
  means starving hunters may break it. Kin are defined by tolerance, species by clusters, so they can differ.
- differentiation (late snapshots with 2+ species): the share of variance in size, aggression and diet explained
  by species (eta squared), and the gap between the most and least aggressive species. High values mean species
  have become distinct ecological roles (for example a predator species and a grazer species).

Runs with species off are reported too (attack shares are then 0 by construction), as controls.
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
from collections import defaultdict
from pathlib import Path

TRAITS = ("size", "aggression", "diet")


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
    values = [v for v in values if v is not None and not math.isnan(v)]
    if not values:
        return math.nan, math.nan
    if len(values) == 1:
        return values[0], math.nan
    return st.mean(values), 1.96 * st.stdev(values) / math.sqrt(len(values))


def fmt(m: float, ci: float, digits: int = 2, pct: bool = False) -> str:
    if math.isnan(m):
        return "-"
    if pct:
        return f"{m:.1%}" if math.isnan(ci) else f"{m:.1%} ± {ci:.1%}"
    return f"{m:.{digits}f}" if math.isnan(ci) else f"{m:.{digits}f} ± {ci:.{digits}f}"


def cluster(tags: list[float], gap: float, min_size: int) -> list[int]:
    """Species label per tag (-1 for members of clusters below min_size). Mirrors Species.Count in the sim."""
    if not tags:
        return []
    order = sorted(range(len(tags)), key=lambda i: tags[i] % 1.0)
    sorted_tags = [tags[i] % 1.0 for i in order]
    run_of = [0] * len(order)
    run = 0
    for k in range(1, len(order)):
        if sorted_tags[k] - sorted_tags[k - 1] > gap:
            run += 1
        run_of[k] = run
    # The circle closes: if the last and first tags are within the gap, the last run joins the first.
    if run > 0 and sorted_tags[0] + 1.0 - sorted_tags[-1] <= gap:
        run_of = [0 if r == run else r for r in run_of]
    sizes = defaultdict(int)
    for r in run_of:
        sizes[r] += 1
    labels = [-1] * len(tags)
    for k, i in enumerate(order):
        labels[i] = run_of[k] if sizes[run_of[k]] >= min_size else -1
    return labels


def eta_squared(values: list[float], labels: list[int]) -> float:
    """Share of the variance in values explained by group membership (between-group SS / total SS)."""
    total_mean = st.mean(values)
    total = sum((v - total_mean) ** 2 for v in values)
    if total <= 0:
        return math.nan
    groups = defaultdict(list)
    for v, g in zip(values, labels):
        groups[g].append(v)
    between = sum(len(g) * (st.mean(g) - total_mean) ** 2 for g in groups.values())
    return between / total


def analyse_run(run: Path, late: float) -> dict | None:
    summary_path = run / "summary.json"
    config_path = run / "config.resolved.json"
    if not summary_path.exists() or not config_path.exists():
        return None
    summary = json.loads(summary_path.read_text())
    species_cfg = json.loads(config_path.read_text()).get("species", {})
    gap, min_size = species_cfg.get("clusterGap", 0.03), species_cfg.get("minSpeciesSize", 5)
    attacks = summary.get("attacks") or 0
    kills = summary.get("predationKills") or 0

    out = {
        "species_on": 1.0 if summary.get("speciesEnabled") else 0.0,
        "final_species": float(summary.get("finalSpeciesCount") or 0),
        "coexist": 1.0 if (summary.get("finalSpeciesCount") or 0) >= 2 else 0.0,
        "tolerance": summary.get("finalMeanTolerance") or math.nan,
        "hunger": summary.get("finalMeanHunger") or math.nan,
        "attack_share_own": (summary.get("attacksWithinSpecies") or 0) / attacks if attacks else math.nan,
        "kill_share_own": (summary.get("withinSpeciesKills") or 0) / kills if kills else math.nan,
        "exclusion_tick": math.nan,
    }
    if not summary.get("speciesEnabled"):
        return out

    timeseries = find_log(run, "timeseries.csv")
    if timeseries is not None:
        with open_log(timeseries) as f:
            for r in csv.DictReader(f):
                if r.get("species_count") not in (None, "") and int(r["species_count"]) <= 1 and int(r["tick"]) > 0:
                    out["exclusion_tick"] = float(r["tick"])
                    break

    snapshots = find_log(run, "organisms.csv")
    if snapshots is None:
        return out
    cutoff = summary["ticksRun"] * (1 - late)
    by_tick = defaultdict(list)
    with open_log(snapshots) as f:
        for r in csv.DictReader(f):
            if int(r["tick"]) >= cutoff:
                by_tick[int(r["tick"])].append(r)

    eta = {t: [] for t in TRAITS}
    aggression_gap, late_counts = [], []
    for rows in by_tick.values():
        labels = cluster([float(r["tag"]) for r in rows], gap, min_size)
        members = [(r, g) for r, g in zip(rows, labels) if g >= 0]
        species = {g for _, g in members}
        late_counts.append(len(species))
        if len(species) < 2:
            continue
        lab = [g for _, g in members]
        for t in TRAITS:
            e = eta_squared([float(r[t]) for r, _ in members], lab)
            if not math.isnan(e):
                eta[t].append(e)
        means = defaultdict(list)
        for r, g in members:
            means[g].append(float(r["aggression"]))
        species_means = [st.mean(v) for v in means.values()]
        aggression_gap.append(max(species_means) - min(species_means))

    out["late_species"] = st.mean(late_counts) if late_counts else math.nan
    for t in TRAITS:
        out[f"eta_{t}"] = st.mean(eta[t]) if eta[t] else math.nan
    out["aggression_gap"] = st.mean(aggression_gap) if aggression_gap else math.nan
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
            print(f"== {name}: no runs\n")
            continue
        keys = sorted({k for r in per_run for k in r})
        agg = {k: mean_ci([r.get(k, math.nan) for r in per_run]) for k in keys}
        results[name] = agg
        on = agg["species_on"][0] > 0
        print(f"== {name}   ({len(per_run)} runs, species {'on' if on else 'off'})")
        if on:
            excluded = [r["exclusion_tick"] for r in per_run if not math.isnan(r["exclusion_tick"])]
            print(f"   final species {fmt(*agg['final_species'], digits=1)}   late species {fmt(*agg['late_species'], digits=1)}   "
                  f"runs ending with 2+ species {sum(r['coexist'] for r in per_run):.0f}/{len(per_run)}   "
                  f"down to one species by tick {fmt(*mean_ci(excluded), digits=0)} ({len(excluded)}/{len(per_run)} runs)")
            print(f"   tolerance {fmt(*agg['tolerance'], digits=3)}   hunger {fmt(*agg['hunger'], digits=3)}")
        print(f"   attacks on recognised kin (tag within the hunter's tolerance) {fmt(*agg['attack_share_own'], pct=True)}   "
              f"kills of kin {fmt(*agg['kill_share_own'], pct=True)}")
        if on and "eta_size" in agg:
            print(f"   variance explained by species (late, 2+ species): size {fmt(*agg['eta_size'])}   "
                  f"aggression {fmt(*agg['eta_aggression'])}   diet {fmt(*agg['eta_diet'])}   "
                  f"aggression gap between species {fmt(*agg['aggression_gap'], digits=3)}")
        print()

    out = (args.path if args.path.is_dir() else args.path.parent) / "species.json"
    out.write_text(json.dumps(results, indent=2, default=lambda v: None))
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
