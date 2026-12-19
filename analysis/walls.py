#!/usr/bin/env python3
"""Do walls let the two halves of the arena settle on different ownership conventions? (E12)

    python analysis/walls.py results/final/E12_walls [--late 0.5]

Each population settles on an ownership convention by accident (attrition.py): owners win food fights (Bourgeois)
or intruders do (anti-Bourgeois). With two walls the wrap-around arena has two halves, joined only by the gaps.
Every run is cut into the same two halves, also the runs without walls, so "none" is the control.

Per half, from the late part of the run: the owner's share of decided food fights (contests.csv, side a = owner),
classified as in attrition.py (> 0.6 Bourgeois, < 0.4 anti-Bourgeois, otherwise none), and the mean evolved owner
weight of the organisms living there (organisms.csv). Per condition:

- gap: mean |owner share left - owner share right|. Compared with the gap between halves of different runs (left of
  seed i with right of seed j), which is what two populations with nothing in common show. ratio = gap / unrelated
  gap: about 1 means the halves are independent, near 0 that they share one convention.
- r: correlation of the two halves' owner shares over runs (independent halves: about 0).
- same / opposite: runs where both halves hold a convention, and it is the same one or the opposite one.
- paired difference of the gap against "none" on the same seed, with 95% CI.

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
from invasion_conventions import CONVENTION, open_log

NAN = math.nan


def label(s: float) -> str:
    return "unknown" if math.isnan(s) else "B" if s > CONVENTION else "anti" if s < 1 - CONVENTION else "none"


def one_run(args: tuple[str, float]) -> dict:
    run, late = Path(args[0]), args[1]
    cfg = json.loads((run / "config.resolved.json").read_text(encoding="utf-8"))
    summary = json.loads((run / "summary.json").read_text(encoding="utf-8"))
    width, ticks = cfg["world"]["width"], cfg["ticks"]
    start = ticks * (1 - late)

    def half(x: str) -> int:  # walls stand at W/4 and 3W/4; half 1 is the middle, half 0 wraps round the edge
        return int(width / 4 <= float(x) < 3 * width / 4)

    wins, decided, weights, pop = [0, 0], [0, 0], [[], []], [0, 0]
    with open_log(run, "contests.csv") as f:
        for r in csv.DictReader(f):
            if r["kind"] != "fight" or int(r["tick"]) < start or int(r["winner_id"]) not in (int(r["a_id"]), int(r["b_id"])):
                continue
            h = half(r["x"])
            decided[h] += 1
            wins[h] += r["winner_id"] == r["a_id"]
    with open_log(run, "organisms.csv") as f:
        for r in csv.DictReader(f):
            if int(r["tick"]) < start:
                continue
            weights[half(r["x"])].append(float(r["h_owner"]))
            pop[half(r["x"])] += int(r["tick"]) == ticks
    shares = [w / d if d else NAN for w, d in zip(wins, decided)]
    return {"condition": run.parent.name, "seed": cfg["seed"], "shares": shares, "fights": decided,
            "labels": [label(s) for s in shares], "owner_weight": [st.fmean(w) if w else NAN for w in weights],
            "owner_share": sum(wins) / sum(decided) if sum(decided) else NAN, "end_population": pop,
            "population": summary["finalPopulation"], "crossings": summary["wallCrossings"]}


def ci(v: list[float]) -> str:
    m, h = egta.mean_ci(v)[:2]
    return f"{m:.3f} ± {h:.3f}"


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("batch", type=Path)
    ap.add_argument("--late", type=float, default=0.5, help="share of the run, from the end, that is analysed")
    a = ap.parse_args()
    runs = sorted(p.parent for p in a.batch.glob("*/seed_*/summary.json"))
    with ProcessPoolExecutor(os.cpu_count()) as pool:
        rows = list(pool.map(one_run, [(str(r), a.late) for r in runs]))

    by: dict[str, list[dict]] = {}
    for r in rows:
        by.setdefault(r["condition"], []).append(r)
    control = next((k for k in by if k.endswith("none")), None)
    base = {r["seed"]: abs(r["shares"][0] - r["shares"][1]) for r in by.get(control, [])}

    out = {}
    for name in sorted(by, key=lambda k: (k != control, k)):
        rs = by[name]
        ok = [r for r in rs if not any(math.isnan(s) for s in r["shares"])]
        gaps = [abs(r["shares"][0] - r["shares"][1]) for r in ok]
        unrelated = st.fmean(abs(x["shares"][0] - y["shares"][1]) for x in ok for y in ok if x is not y)
        wgap = [abs(r["owner_weight"][0] - r["owner_weight"][1]) for r in ok]
        wunrel = st.fmean(abs(x["owner_weight"][0] - y["owner_weight"][1]) for x in ok for y in ok if x is not y)
        both = [r["labels"] for r in ok if all(l in ("B", "anti") for l in r["labels"])]
        same = sum(l[0] == l[1] for l in both)
        whole = [label(r["owner_share"]) for r in ok]
        halves = [l for r in ok for l in r["labels"]]
        r_lr = st.correlation([r["shares"][0] for r in ok], [r["shares"][1] for r in ok])
        strength = [abs(2 * s - 1) for r in ok for s in r["shares"]]
        print(f"\n{name}   ({len(rs)} runs, {len(rs) - len(ok)} with an empty half)")
        print(f"   population {ci([r['population'] for r in rs])}   crossings/run {ci([r['crossings'] for r in rs])}"
              f"   fights per half: median {st.median(d for r in ok for d in r['fights']):.0f}, min {min(d for r in ok for d in r['fights'])}")
        print(f"   gap between halves {ci(gaps)}   unrelated halves {unrelated:.3f}   ratio {st.fmean(gaps) / unrelated:.2f}   r = {r_lr:.2f}")
        print(f"   owner weight: gap {ci(wgap)}   unrelated {wunrel:.3f}   ratio {st.fmean(wgap) / wunrel:.2f}")
        print(f"   both halves hold a convention in {len(both)} runs: same {same}, opposite {len(both) - same}")
        print("   whole run B/anti/none " + "/".join(str(whole.count(x)) for x in ("B", "anti", "none"))
              + "   halves B/anti/none " + "/".join(str(halves.count(x)) for x in ("B", "anti", "none"))
              + f"   convention strength per half {st.fmean(strength):.3f}")
        diffs = [abs(r["shares"][0] - r["shares"][1]) - base[r["seed"]] for r in ok if not math.isnan(base.get(r["seed"], NAN))]
        if name != control and diffs:
            print(f"   gap minus no-walls gap, same seed: {ci(diffs)}")
        out[name] = {"gap": gaps, "unrelated": unrelated, "r": r_lr, "same": same, "opposite": len(both) - same, "runs": rs}
    (a.batch / "walls.json").write_text(json.dumps(out, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main()
