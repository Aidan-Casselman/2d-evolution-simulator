#!/usr/bin/env python3
"""Do true carnivores survive in the realistic food world, and how do they live? (E13)

    python analysis/realistic.py results/final/E13_realistic

Needs runs with diet on. Groups by the diet gene: herbivore d < 0.2, carnivore d > 0.8, mixed in between.

From organisms.csv (snapshots): each group's share over the last quarter of the run, and the number of runs with at
least 5 carnivores in the last snapshot ("survive"). From summary.json (dietGroups, counted over the second half):

- diet: share of the group's energy income that is meat;
- time: share of its ticks spent eating plants, digesting meat and hunting;
- meals: ticks of life per plant meal and per kill;
- prey: what its kills were (herbivore / mixed / carnivore);
- risk: share of its attacks in which it was killed by the prey, and how it died.

Rates are pooled per run, then averaged over the runs where that group lived at least 10,000 organism-ticks.
Cycles, for runs whose hunter lineage (lineage 1, the second founding lineage) lives to the end: correlation of prey
numbers (everyone else) now with hunter numbers `lag` ticks later, from timeseries.csv after the first 2,000 ticks. In
a predator-prey cycle hunters peak after their prey, so the correlation peaks at a lag above 0 and is negative at the
mirrored lag (hunters first, prey later). "Unrelated" pairs one run's prey with another run's hunters: what chance gives.

"max energy created" is the largest rise of the arena's total energy in any tick that plants do not explain; it must
be 0 up to rounding. Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import os
import statistics as st
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import egta  # same folder: CIs
from invasion_conventions import open_log

GROUPS = ("herbivore", "mixed", "carnivore")
MIN_TICKS = 10_000  # organism-ticks a group needs in a run before its rates are used
SURVIVE = 5


def group(d: float) -> int:
    return 0 if d < 0.2 else 2 if d > 0.8 else 1


def one_run(path: str) -> dict:
    run = Path(path)
    s = json.loads((run / "summary.json").read_text(encoding="utf-8"))
    counts: dict[int, Counter] = {}
    with open_log(run, "organisms.csv") as f:
        for r in csv.DictReader(f):
            counts.setdefault(int(r["tick"]), Counter())[group(float(r["diet"]))] += 1
    ticks = s["ticksRequested"]
    late = [c for t, c in counts.items() if t > 0.75 * ticks]
    total = sum(sum(c.values()) for c in late)
    end = counts.get(ticks, Counter())
    return {"condition": run.parent.name, "seed": s["seed"], "extinct": s["extinct"], "population": s["finalPopulation"],
            "share": [sum(c[g] for c in late) / total if total else math.nan for g in range(3)],
            "end": [end[g] for g in range(3)], "created": s.get("maxEnergyCreatedInATick"), "groups": [{k[0].lower() + k[1:]: v for k, v in g.items()} for g in s["dietGroups"]],
            "trajectory": {t: [c[g] for g in range(3)] for t, c in sorted(counts.items())}}


def series(run: Path) -> tuple[list[int], list[int], int]:
    prey, hunters, ticks = [], [], []
    with open_log(run, "timeseries.csv") as f:
        for r in csv.DictReader(f):
            if int(r["tick"]) < 2000:
                continue
            ticks.append(int(r["tick"]))
            hunters.append(int(r["invaders"]))
            prey.append(int(r["population"]) - hunters[-1])
    return prey, hunters, ticks[1] - ticks[0] if len(ticks) > 1 else 1


def lagged(prey: list[int], hunters: list[int], k: int) -> float:
    """Correlation of prey[i] with hunters[i + k]."""
    a, b = (prey[: len(prey) - k], hunters[k:]) if k >= 0 else (prey[-k:], hunters[:k])
    n = min(len(a), len(b))
    return st.correlation(a[:n], b[:n]) if n > 10 and st.pstdev(a[:n]) and st.pstdev(b[:n]) else math.nan


def cycles(rs: list[dict], batch: Path, max_lag: int = 1500) -> dict | None:
    data = [x for r in rs if not r["extinct"] and (x := series(batch / r["condition"] / f"seed_{r['seed']}"))[1]
            and x[1][-1] > 0]
    if len(data) < 2:
        return None
    step = data[0][2]
    lags = range(-max_lag // step, max_lag // step + 1, max(1, 100 // step))
    own = {k * step: [lagged(p, h, k) for p, h, _ in data] for k in lags}
    other = {k * step: [lagged(data[i][0], data[(i + 1) % len(data)][1], k) for i in range(len(data))] for k in lags}
    peaks = [max(own, key=lambda lag: own[lag][i] if not math.isnan(own[lag][i]) else -9) for i in range(len(data))]
    return {"runs": len(data), "own": own, "unrelated": other, "peak_lag": peaks}


def rates(g: dict) -> dict | None:
    n = g["organismTicks"]
    if n < MIN_TICKS:
        return None
    kills = sum(g["killsByPreyGroup"])
    income = g["plantEnergy"] + g["meatEnergy"]
    deaths = g["huntingDeaths"] + g["predatedDeaths"] + g["starvationDeaths"] + g["foodFightDeaths"]
    d = lambda a, b: a / b if b else math.nan
    return {"meat share of income": d(g["meatEnergy"], income), "time eating plants": g["plantEatingTicks"] / n,
            "time digesting meat": g["meatDigestingTicks"] / n, "time hunting": g["huntingTicks"] / n,
            "ticks per plant meal": d(n, g["plantMeals"]), "ticks per kill": d(n, kills),
            "kills: herbivores": d(g["killsByPreyGroup"][0], kills), "kills: mixed": d(g["killsByPreyGroup"][1], kills),
            "kills: carnivores": d(g["killsByPreyGroup"][2], kills), "attacks that succeed": d(kills, g["attacks"]),
            "attacks that kill the hunter": d(g["huntingDeaths"], g["attacks"]),
            "deaths: starved": d(g["starvationDeaths"], deaths), "deaths: while hunting": d(g["huntingDeaths"], deaths),
            "deaths: eaten": d(g["predatedDeaths"], deaths), "deaths: food fights": d(g["foodFightDeaths"], deaths)}


def ci(v: list[float], digits: int = 3) -> str:
    m, h, n = egta.mean_ci(v)
    return "-" if not n else f"{m:.{digits}f}" + ("" if math.isnan(h) else f" ± {h:.{digits}f}")


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("batch", type=Path)
    ap.add_argument("--brief", action="store_true", help="only the survival table")
    a = ap.parse_args()
    runs = sorted(str(p.parent) for p in a.batch.glob("*/seed_*/summary.json"))
    with ProcessPoolExecutor(os.cpu_count()) as pool:
        rows = list(pool.map(one_run, runs))
    by: dict[str, list[dict]] = {}
    for r in rows:
        by.setdefault(r["condition"], []).append(r)

    width = max(map(len, by))
    print(f"{'condition':{width}}  runs extinct  population        carnivore share   carnivores survive  herbivore share   mixed share")
    for name, rs in by.items():
        alive = [r for r in rs if not r["extinct"]]
        print(f"{name:{width}}  {len(rs):4} {len(rs) - len(alive):7}  {ci([r['population'] for r in rs], 0):16}  "
              f"{ci([r['share'][2] for r in alive]):16}  {sum(r['end'][2] >= SURVIVE for r in rs):3} / {len(rs):<12}  "
              f"{ci([r['share'][0] for r in alive]):16}  {ci([r['share'][1] for r in alive]):16}")
    created = [r["created"] for r in rows if r["created"] is not None]
    if created:
        print(f"\nMax energy created in any tick, over {len(created)} runs: {max(created):.2e}")
    out = {}
    for name, rs in by.items():
        out[name] = {"runs": rs}
        if a.brief:
            continue
        print(f"\n== {name}: how each group lives")
        table = [[x for r in rs if (x := rates(r["groups"][g]))] for g in range(3)]
        print(f"   {'':30}" + "".join(f"{f'{GROUPS[g]} (n={len(table[g])})':22}" for g in range(3)))
        for key in rates({k: 10**6 if k != "killsByPreyGroup" else [1, 1, 1] for k in rs[0]["groups"][0]}):
            digits = 0 if key.startswith("ticks") else 3
            print(f"   {key:30}" + "".join(f"{ci([x[key] for x in table[g]], digits):22}" for g in range(3)))
        c = cycles(rs, a.batch)
        if c:
            best = max(c["own"], key=lambda lag: egta.mean_ci(c["own"][lag])[0])
            later = sum(p > 0 for p in c["peak_lag"])
            print(f"   cycles ({c['runs']} runs with hunters at the end): prey now vs hunters {best} ticks later r = {ci(c['own'][best], 2)}"
                  f" (unrelated runs {ci(c['unrelated'][best], 2)}); hunters {best} ticks earlier r = {ci(c['own'][-best], 2)};"
                  f" peak lag above 0 in {later}/{c['runs']} runs, median {st.median(c['peak_lag']):.0f} ticks")
            out[name]["cycles"] = c
        out[name]["rates"] = {GROUPS[g]: table[g] for g in range(3)}
    (a.batch / "realistic.json").write_text(json.dumps(out), encoding="utf-8")


if __name__ == "__main__":
    main()
