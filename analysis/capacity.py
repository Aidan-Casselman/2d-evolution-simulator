#!/usr/bin/env python3
"""Can the world support more predators? (E16)

    python analysis/capacity.py results/final/E16_carrying_capacity [more batches ...]

If carnivores are few only because the world cannot feed more of them, their numbers should follow their prey: more
plant energy -> more herbivores -> more carnivores, while the carnivore share stays about the same. If their share
grows with plant energy too, something besides food is holding them back in the poorer worlds.

Per run, over the last quarter (organisms.csv snapshots; herbivore diet < 0.2, carnivore > 0.8):
mean numbers of herbivores, mixed and carnivores, carnivores per 100 herbivores, and "survive" (at least 5
carnivores in the last snapshot). From timeseries.csv after tick 2,000: how much prey numbers swing (coefficient of
variation, and max / min), and whether the founding hunter lineage (lineage 1, the `invaders` column) dies out.

Per condition: means with 95% CI over runs (all runs, so extinctions count as 0). Per world (conditions named
<world>_<n>x, e.g. grass_1x ... grass_5x), across its runs where carnivores survive: log-log slope of carnivore
numbers on herbivore numbers (1 = carnivores in proportion to their prey, 0 = unrelated to prey numbers).
Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import os
import statistics as st
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import egta  # same folder: CIs
from invasion_conventions import open_log


def one_run(path: str) -> dict:
    run = Path(path)
    cfg = json.loads((run / "config.resolved.json").read_text(encoding="utf-8"))
    s = json.loads((run / "summary.json").read_text(encoding="utf-8"))
    ticks = cfg["ticks"]
    counts: dict[int, list[int]] = {}
    with open_log(run, "organisms.csv") as f:
        for r in csv.DictReader(f):
            d = float(r["diet"])
            counts.setdefault(int(r["tick"]), [0, 0, 0])[0 if d < 0.2 else 2 if d > 0.8 else 1] += 1
    late = [c for t, c in counts.items() if t > 0.75 * ticks] or [[0, 0, 0]]  # extinct early: nobody left
    mean = [st.fmean(c[i] for c in late) for i in range(3)]
    last = counts[max(counts)]
    return {
        "condition": run.parent.name, "seed": cfg["seed"],
        "plant_input": cfg["food"]["spawnRate"] * cfg["food"]["value"],
        "herbivores": mean[0], "mixed": mean[1], "carnivores": mean[2],
        "share": mean[2] / sum(mean) if sum(mean) else 0.0,
        "per100": 100 * mean[2] / mean[0] if mean[0] else math.nan,
        "survive": last[2] >= 5, **swings(run),
        "created": s.get("maxEnergyCreatedInATick", 0),
    }


def swings(run: Path) -> dict:
    with open(run / "timeseries.csv", encoding="utf-8") as f:
        rows = [r for r in csv.DictReader(f) if int(r["tick"]) > 2000]
    prey = [int(r["population"]) - int(r["invaders"]) for r in rows]
    gone = [int(r["tick"]) for r in rows if int(r["invaders"]) == 0]
    return {"prey_cv": st.pstdev(prey) / st.fmean(prey) if prey and st.fmean(prey) else math.nan,
            "prey_ratio": max(prey) / max(min(prey), 1) if prey else math.nan,
            "hunters_gone": min(gone) if gone else None}


def ci(v: list[float], d: int = 1) -> str:
    v = [x for x in v if not math.isnan(x)]
    if not v:
        return "n/a"
    m, h = egta.mean_ci(v)[:2]
    return f"{m:.{d}f} ± {h:.{d}f}"


def slope(xs: list[float], ys: list[float]) -> float:
    lx, ly = [math.log(x) for x in xs], [math.log(y) for y in ys]
    return st.linear_regression(lx, ly).slope if len(lx) > 2 else math.nan


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("batches", type=Path, nargs="+")
    a = ap.parse_args()
    runs = sorted(p.parent for b in a.batches for p in b.glob("*/seed_*/summary.json"))
    with ProcessPoolExecutor(os.cpu_count()) as pool:
        rows = list(pool.map(one_run, map(str, runs)))
    by: dict[str, list[dict]] = {}
    for r in rows:
        by.setdefault(r["condition"], []).append(r)

    print(f"{'condition':34} {'plants/tick':>11} {'herbivores':>13} {'carnivores':>12} {'share %':>11}"
          f" {'per 100 prey':>13} {'survive':>8}")
    for name in sorted(by, key=lambda k: (k.split("_")[-2] if "_" in k else k, by[k][0]["plant_input"])):
        rs = by[name]
        print(f"{name:34} {rs[0]['plant_input']:>11.0f} {ci([r['herbivores'] for r in rs], 0):>13}"
              f" {ci([r['carnivores'] for r in rs]):>12} {ci([100 * r['share'] for r in rs]):>11}"
              f" {ci([r['per100'] for r in rs]):>13} {sum(r['survive'] for r in rs):>5}/{len(rs)}")
    print(f"\n{'condition':34} {'prey CV':>11} {'prey max/min (median)':>22} {'hunter lineage dies out':>24}")
    for name in sorted(by, key=lambda k: (k.split("_")[-2] if "_" in k else k, by[k][0]["plant_input"])):
        rs = by[name]
        gone = [r["hunters_gone"] for r in rs if r["hunters_gone"] is not None]
        ratios = [r["prey_ratio"] for r in rs if not math.isnan(r["prey_ratio"])]
        print(f"{name:34} {ci([r['prey_cv'] for r in rs], 2):>11} {st.median(ratios) if ratios else math.nan:>22.1f}"
              f" {len(gone):>12}/{len(rs)}" + (f", median tick {st.median(gone):.0f}" if gone else ""))
    print()
    worlds: dict[str, list[dict]] = {}
    for name, rs in by.items():
        if name.endswith("x") and name.rsplit("_", 1)[-1][:-1].replace(".", "").isdigit():
            worlds.setdefault(name.rsplit("_", 1)[0], []).extend(rs)
    for world, rs in sorted(worlds.items()):
        alive = [r for r in rs if r["survive"] and r["carnivores"] > 0 and r["herbivores"] > 0]
        if len(alive) > 2:
            hx, cy = [r["herbivores"] for r in alive], [r["carnivores"] for r in alive]
            print(f"{world}: {len(alive)} runs with surviving carnivores; log-log slope of carnivores on herbivores "
                  f"{slope(hx, cy):.2f} (r = {st.correlation(hx, cy):.2f})")
    print(f"max energy created in any tick, any run: {max(r['created'] for r in rows)}")
    out = Path(a.batches[0]) / "capacity.json"
    out.write_text(json.dumps(by, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main()
