#!/usr/bin/env python3
"""Zip the experiment results someone needs to work on the paper, without the 100+ GB of raw logs.

    python experiments/scripts/pack_results.py [--out results_share.zip] [--include organisms.csv.gz ...]

What goes in (from results/final, plus results/figures):
  - every batch-level file: batch.json, batch_summary.csv, condition_summary.csv and the outputs of the analysis
    scripts (egta.json, attrition.json, walls.json, islands.json, capacity.json, gamemap.json, *.txt, *.svg, ...);
  - per run (seed_*/): summary.json, config.resolved.json and timeseries.csv.

That is enough to read every number in docs/decisions.md and the paper, and to redraw every paper figure with
analysis/paper_figures.py. Left out: the per-event logs in each run folder (contests, organisms snapshots, births,
deaths, patches), which are what the analysis scripts read to produce the JSON files above. Rerunning those analysis
scripts needs them: add them back with --include (e.g. --include contests.csv.gz), or rerun the batch, since every
run is deterministic from its config.resolved.json.

Standard library only.
"""

from __future__ import annotations

import argparse
import os
import sys
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
PER_RUN = {"summary.json", "config.resolved.json", "timeseries.csv", "timeseries.csv.gz"}


def wanted(rel: Path, extra: set[str]) -> bool:
    in_run = any(part.startswith("seed_") for part in rel.parts[:-1])
    return not in_run or rel.name in PER_RUN or rel.name in extra


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=REPO / "results_share.zip")
    ap.add_argument("--include", action="append", default=[], help="extra per-run file name to keep (repeatable)")
    ap.add_argument("--folders", nargs="+", default=["results/final", "results/figures"],
                    help="folders to pack, relative to the repository (default: results/final results/figures)")
    a = ap.parse_args()
    extra = set(a.include)

    files: list[tuple[Path, Path]] = []
    for folder in a.folders:
        base = REPO / folder
        if not base.exists():
            print(f"skipped {folder}: not found")
            continue
        for dirpath, _, names in os.walk(base):
            for name in names:
                path = Path(dirpath) / name
                rel = path.relative_to(REPO)
                if wanted(path.relative_to(base), extra):
                    files.append((path, rel))

    total = sum(p.stat().st_size for p, _ in files)
    print(f"packing {len(files):,} files, {total / 1e9:.2f} GB before compression -> {a.out}")
    with zipfile.ZipFile(a.out, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for i, (path, rel) in enumerate(files, 1):
            z.write(path, rel.as_posix())
            if i % 5000 == 0:
                print(f"  {i:,} / {len(files):,}", flush=True)
    print(f"done: {a.out.stat().st_size / 1e6:.0f} MB")
    print("Unzip it in the repository root: it recreates results/final and results/figures.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
