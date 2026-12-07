#!/usr/bin/env python3
"""Invasion analysis: does a rare strategy spread, persist, or die out?

    python analysis/invasion.py results/<batch or run> [--compare A=B ...] [--width 0.1]

For runs with invasion.enabled (see InvasionConfig), reads the `invaders` column of timeseries.csv and reports,
per condition over seeds (mean with 95% CI):

- invader share of the population right after the invasion, 1000 and 5000 ticks later, and at the end
- persisted: the share of runs in which the invader lineage is still alive at the end
- spread: the share of runs in which it ends above its starting share

Drift alone makes a neutral 5% lineage either vanish or wander, so every condition is compared with a neutral
control (a condition whose name contains "neutral" and the same prefix before it, e.g. phys_neutral for
phys_hawk): the difference in final share, and whether its CI excludes zero. `--compare A=B` adds a direct
comparison of condition A with condition B (e.g. two invaders that differ in one gene); the names may be given
without the batch's config prefix.

When the invaders carry changed genes, it also reads organisms.csv snapshots:
- the mean of each changed gene in the invader lineage and in the residents at the end. Genes keep mutating, so
  this shows whether the invader lineage still carries the strategy it started with;
- carriers: the share of the whole population whose changed genes are all within --width x the gene's range of
  the invader values, at the first snapshot after the invasion and at the end. With sexual reproduction a child's
  lineage follows only one parent, so the lineage share no longer tracks the strategy; carriers do. The same
  share in the neutral control (the background rate of those gene values) is the comparison.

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

# Gene names as in births.csv / organisms.csv / invasion.genes (Invasion.GeneNames in the sim).
GENES = ("sensing", "speed", "hawkishness", "aggression", "size", "diet",
         "h_bias", "h_own_energy", "h_opp_energy", "h_owner", "h_duration",
         "c_bias", "c_own_energy", "c_opp_energy", "c_attacker", "c_duration",
         "tag", "tolerance", "hunger")
CARRIER_WIDTH = 0.1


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


def gene_range(config: dict, gene: str) -> tuple[float, float]:
    """The [min, max] of a gene in the resolved config."""
    genes = config["genes"]
    key = ("sensingRadius" if gene == "sensing" else "holdWeights" if gene.startswith("h_")
           else "combatWeights" if gene.startswith("c_") else gene)
    return float(genes[key]["min"]), float(genes[key]["max"])


def read_snapshots(run: Path, after: int) -> dict[str, list[dict]]:
    """Living organisms (lineage and genes) at the first organisms.csv snapshot after `after` and at the last."""
    log = find_log(run, "organisms.csv")
    if log is None:
        return {}
    by_tick: dict[int, list[dict]] = {}
    with open_log(log) as f:
        for r in csv.DictReader(f):
            t = int(r["tick"])
            if t > after:
                by_tick.setdefault(t, []).append(
                    {"lineage": int(r.get("lineage") or 0), **{g: float(r[g]) for g in GENES if r.get(g) not in (None, "")}})
    if not by_tick:
        return {}
    return {"start": by_tick[min(by_tick)], "end": by_tick[max(by_tick)]}


def carrier_share(rows: list[dict], targets: dict[str, float], ranges: dict[str, tuple[float, float]],
                  width: float = CARRIER_WIDTH) -> float:
    """Share of organisms whose genes are all within width x range of the target values."""
    if not rows or not targets:
        return math.nan
    hits = sum(1 for r in rows if all(abs(r[g] - v) <= width * (ranges[g][1] - ranges[g][0]) + 1e-12
                                      for g, v in targets.items()))
    return hits / len(rows)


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
    result = {
        "start": start,
        "plus1000": share_at(t0 + 1000),
        "plus5000": share_at(t0 + 5000),
        "end": end,
        "persisted": 1.0 if end_inv > 0 else 0.0,
        "spread": 1.0 if not math.isnan(start) and not math.isnan(end) and end > start else 0.0,
    }
    genes = {g: float(v) for g, v in (config["invasion"].get("genes") or {}).items()}
    snaps = read_snapshots(run, t0)
    ranges = {}
    for g in GENES:
        try:
            ranges[g] = gene_range(config, g)
        except KeyError:  # older configs without the species genes
            pass
    return {**result, "_extra": {"targets": genes, "snapshots": snaps, "ranges": ranges}}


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


def resolve(name: str, names: list[str]) -> str | None:
    """A condition name, exact or as the label after the batch's config prefix ('tag_hunter' for
    'species__tag_hunter')."""
    if name in names:
        return name
    matches = [n for n in names if n.endswith("__" + name)]
    return matches[0] if len(matches) == 1 else None


def difference(a: list[float], b: list[float]) -> tuple[float, float, str]:
    """Mean of a minus mean of b, with a 95% CI (Welch), and a verdict."""
    a = [v for v in a if not math.isnan(v)]
    b = [v for v in b if not math.isnan(v)]
    if not a or not b:
        return math.nan, math.nan, "no data"
    m = st.mean(a) - st.mean(b)
    ci = 1.96 * math.sqrt(st.variance(a) / len(a) + st.variance(b) / len(b)) if len(a) > 1 and len(b) > 1 else math.nan
    if math.isnan(ci):
        return m, ci, "too few runs"
    return m, ci, ("does better" if m - ci > 0 else "does worse" if m + ci < 0 else "not distinguishable")


def points(m: float, ci: float) -> str:
    if math.isnan(m):
        return "-"
    return f"{'+' if m >= 0 else ''}{100 * m:.1f} points" + ("" if math.isnan(ci) else f" ± {100 * ci:.1f}")


def gene_means(runs: list[dict], gene: str, lineage: int, when: str = "end") -> tuple[float, float]:
    """Mean over runs of the per-run mean of a gene among invaders (lineage 1) or residents (0)."""
    vals = []
    for r in runs:
        rows = [x[gene] for x in r["_extra"]["snapshots"].get(when, []) if x["lineage"] == lineage and gene in x]
        vals.append(st.mean(rows) if rows else math.nan)
    return mean_ci(vals)


def carriers(runs: list[dict], targets: dict[str, float], when: str, width: float) -> list[float]:
    out = []
    for r in runs:
        rows = r["_extra"]["snapshots"].get(when, [])
        ranges = r["_extra"]["ranges"]
        out.append(carrier_share(rows, targets, ranges, width) if rows and all(g in ranges for g in targets)
                   else math.nan)
    return out


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("path", type=Path, help="a batch folder (from run_batch.py) or a single run folder")
    parser.add_argument("--compare", action="append", default=[], metavar="A=B",
                        help="also compare condition A with condition B (repeatable)")
    parser.add_argument("--width", type=float, default=CARRIER_WIDTH,
                        help="carrier window as a fraction of each gene's range (default 0.1)")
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
        agg = {k: mean_ci([r[k] for r in results]) for k in results[0] if not k.startswith("_")}
        summary[name] = agg
        print(f"== {name}   ({len(results)} runs)")
        print(f"   invader share: start {fmt(*agg['start'])}   +1000 ticks {fmt(*agg['plus1000'])}   "
              f"+5000 {fmt(*agg['plus5000'])}   end {fmt(*agg['end'])}")
        print(f"   persisted in {fmt(agg['persisted'][0], math.nan)} of runs, spread above its start in {fmt(agg['spread'][0], math.nan)}")
        neutral = neutral_for(name, names)
        if neutral:
            m, ci, verdict = difference([r["end"] for r in results], [r["end"] for r in per_condition[neutral]])
            verdict = verdict + (" than neutral" if verdict.startswith("does") else " from neutral"
                                 if verdict == "not distinguishable" else "")
            print(f"   vs {neutral}: end share {points(m, ci)}  ->  {verdict}")
            agg["vs_neutral"] = (m, ci, verdict)

        targets = results[0]["_extra"]["targets"]
        if targets and any(r["_extra"]["snapshots"] for r in results):
            genes = {}
            for g, v in targets.items():
                inv, res = gene_means(results, g, 1), gene_means(results, g, 0)
                genes[g] = {"invader_value": v, "invader_lineage_end": inv, "residents_end": res}
            print("   genes at the end (invader lineage / residents): " + ", ".join(
                f"{g} {fmt(*d['invader_lineage_end'], pct=False)} / {fmt(*d['residents_end'], pct=False)} "
                f"(set to {d['invader_value']:g})" for g, d in genes.items()))
            agg["genes"] = genes
            start, end = carriers(results, targets, "start", args.width), carriers(results, targets, "end", args.width)
            line = (f"   carriers of the invader values (within {args.width:g} x range): "
                    f"start {fmt(*mean_ci(start))}   end {fmt(*mean_ci(end))}")
            agg["carriers"] = {"start": mean_ci(start), "end": mean_ci(end)}
            if neutral and any(r["_extra"]["snapshots"] for r in per_condition[neutral]):
                background = carriers(per_condition[neutral], targets, "end", args.width)
                m, ci, verdict = difference(end, background)
                line += f"   neutral background {fmt(*mean_ci(background))}: {points(m, ci)} -> {verdict}"
                agg["carriers"]["vs_neutral"] = (m, ci, verdict)
            print(line)
        print()

    comparisons = []
    for spec in args.compare:
        a_name, _, b_name = spec.partition("=")
        a, b = resolve(a_name, names), resolve(b_name, names)
        if a is None or b is None:
            print(f"--compare {spec}: unknown condition")
            continue
        end = difference([r["end"] for r in per_condition[a]], [r["end"] for r in per_condition[b]])
        early = difference([r["plus1000"] for r in per_condition[a]], [r["plus1000"] for r in per_condition[b]])
        print(f"{a} vs {b}: end share {points(*end[:2])} -> {end[2]};   +1000 ticks {points(*early[:2])} -> {early[2]}")
        comparisons.append({"a": a, "b": b, "end": end, "plus1000": early})
    if comparisons:
        print()
        summary["_comparisons"] = comparisons

    out = (args.path if args.path.is_dir() else args.path.parent) / "invasion.json"
    out.write_text(json.dumps(summary, indent=2, default=lambda v: None))
    print(f"Wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
