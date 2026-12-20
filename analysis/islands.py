#!/usr/bin/env python3
"""Food islands and deserts (E14): do islands diverge, and does island size decide who survives?

    python analysis/islands.py results/final/E14_islands [--late 0.5]

The arena is cut into grid x grid cells, the same lattice the islands sit on (food.islands.grid, read from each
run's config; the patch-world control uses the same cells, so it says what cells show without islands). With islands
on, each cell holds exactly one island and half the desert around it.

Per run, from organisms.csv (snapshots) and contests.csv:

- carnivores: share of the population with diet > 0.8 over the last quarter; "survive" = at least 5 at the end;
- occupied: share of cells holding at least 2 carnivores at the end;
- turnover (island biogeography): over the late part, each cell is "occupied" in a snapshot when it holds at least 2
  carnivores. A local extinction is occupied -> empty between two snapshots, a colonisation empty -> occupied.
  Reported per cell per 10,000 ticks;
- divergence: per cell, the owner's share of decided food fights (cells with at least 30) and the mean body size
  over the late part. Spread = mean |difference| over pairs of cells in the same run, against pairs of cells from
  different runs of the same condition (unrelated). Ratio near 1: cells behave like separate worlds; near 0: one
  shared population;
- desert: share of organisms outside every island (patch -1) at the end; islands only.

Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import itertools
import json
import math
import os
import statistics as st
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import egta  # same folder: CIs
from invasion_conventions import open_log

NAN = math.nan
CARNIVORE = 0.8
OCCUPIED = 2
MIN_FIGHTS = 30


def one_run(args: tuple[str, float]) -> dict:
    run, late = Path(args[0]), args[1]
    cfg = json.loads((run / "config.resolved.json").read_text(encoding="utf-8"))
    islands = cfg["food"].get("islands", {})
    grid = islands.get("grid", 2)
    w, h, ticks = cfg["world"]["width"], cfg["world"]["height"], cfg["ticks"]
    start = ticks * (1 - late)
    cells = grid * grid

    def cell(x: str, y: str) -> int:
        return min(int(float(y) / (h / grid)), grid - 1) * grid + min(int(float(x) / (w / grid)), grid - 1)

    snaps: dict[int, list[list[int]]] = {}  # tick -> per cell [organisms, carnivores]
    sizes: list[list[float]] = [[] for _ in range(cells)]
    desert = end_pop = 0
    with open_log(run, "organisms.csv") as f:
        for r in csv.DictReader(f):
            t = int(r["tick"])
            c = cell(r["x"], r["y"])
            snap = snaps.setdefault(t, [[0, 0] for _ in range(cells)])
            snap[c][0] += 1
            snap[c][1] += float(r["diet"]) > CARNIVORE
            if t >= start:
                sizes[c].append(float(r["size"]))
            if t == ticks:
                end_pop += 1
                desert += r["patch"] == "-1"

    wins, decided = [0] * cells, [0] * cells
    with open_log(run, "contests.csv") as f:
        for r in csv.DictReader(f):
            if r["kind"] != "fight" or int(r["tick"]) < start or int(r["winner_id"]) not in (int(r["a_id"]), int(r["b_id"])):
                continue
            c = cell(r["x"], r["y"])
            decided[c] += 1
            wins[c] += r["winner_id"] == r["a_id"]

    ts = sorted(snaps)
    lateq = [t for t in ts if t > 0.75 * ticks]
    pop = sum(c[0] for t in lateq for c in snaps[t])
    carn = sum(c[1] for t in lateq for c in snaps[t])
    end = snaps.get(ticks, [[0, 0]] * cells)
    occ = [[c[1] >= OCCUPIED for c in snaps[t]] for t in ts if t >= start]
    ext = sum(a and not b for x, y in zip(occ, occ[1:]) for a, b in zip(x, y))
    col = sum(b and not a for x, y in zip(occ, occ[1:]) for a, b in zip(x, y))
    span = (ts[-1] - min(t for t in ts if t >= start)) if occ else 0
    per = cells * span / 10_000 if span else NAN
    return {
        "condition": run.parent.name, "seed": cfg["seed"], "islands": bool(islands.get("enabled")), "grid": grid,
        "carnivore_share": carn / pop if pop else 0.0, "survive": sum(c[1] for c in end) >= 5,
        "occupied": sum(c[1] >= OCCUPIED for c in end) / cells, "extinctions": ext / per, "colonisations": col / per,
        "owner": [wi / d if d >= MIN_FIGHTS else NAN for wi, d in zip(wins, decided)],
        "size": [st.fmean(s) if s else NAN for s in sizes],
        "desert": desert / end_pop if end_pop else NAN, "population": end_pop,
    }


def spread(rows: list[dict], key: str) -> tuple[float, float]:
    """Mean |difference| between cells of the same run, and between cells of different runs."""
    within = [abs(a - b) for r in rows for a, b in itertools.combinations(r[key], 2) if not (math.isnan(a) or math.isnan(b))]
    across = [abs(a - b) for r, q in itertools.permutations(rows, 2) for a in r[key] for b in q[key]
              if not (math.isnan(a) or math.isnan(b))]
    return (st.fmean(within) if within else NAN, st.fmean(across) if across else NAN)


def ci(v: list[float], d: int = 3) -> str:
    v = [x for x in v if not math.isnan(x)]
    if not v:
        return "n/a"
    m, hw = egta.mean_ci(v)[:2]
    return f"{m:.{d}f} ± {hw:.{d}f}"


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("batch", type=Path)
    ap.add_argument("--late", type=float, default=0.5, help="share of the run, from the end, used for turnover and divergence")
    a = ap.parse_args()
    runs = sorted(p.parent for p in a.batch.glob("*/seed_*/summary.json"))
    with ProcessPoolExecutor(os.cpu_count()) as pool:
        rows = list(pool.map(one_run, [(str(r), a.late) for r in runs]))

    by: dict[str, list[dict]] = {}
    for r in rows:
        by.setdefault(r["condition"], []).append(r)
    out = {}
    for name in sorted(by):
        rs = by[name]
        ow, ou = spread(rs, "owner")
        sw, su = spread(rs, "size")
        print(f"\n{name}   ({len(rs)} runs, {rs[0]['grid']}x{rs[0]['grid']} cells, islands {'on' if rs[0]['islands'] else 'off'})")
        print(f"   population {ci([r['population'] for r in rs], 0)}   in the desert {ci([r['desert'] for r in rs])}")
        print(f"   carnivores {ci([r['carnivore_share'] for r in rs])}   survive {sum(r['survive'] for r in rs)}/{len(rs)}"
              f"   cells occupied at the end {ci([r['occupied'] for r in rs])}")
        print(f"   per cell per 10k ticks: carnivore extinctions {ci([r['extinctions'] for r in rs], 2)}"
              f"   colonisations {ci([r['colonisations'] for r in rs], 2)}")
        print(f"   owner share spread: within run {ow:.3f}   unrelated {ou:.3f}   ratio {ow / ou:.2f}")
        print(f"   body size spread:   within run {sw:.3f}   unrelated {su:.3f}   ratio {sw / su:.2f}")
        out[name] = {"owner_spread": [ow, ou], "size_spread": [sw, su], "runs": rs}
    (a.batch / "islands.json").write_text(json.dumps(out, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main()
