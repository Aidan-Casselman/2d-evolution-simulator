#!/usr/bin/env python3
"""Run many seeded simulations in parallel and collect their summaries.

Builds the Runner once (Release by default; --configuration Debug if Windows Smart App Control blocks a
fresh Release build), then launches one process per (condition, seed).
Conditions are every config file x every --variant x every combination of --sweep values.

Examples (from the repo root):

    # 20 seeds of the default config on all cores
    python experiments/scripts/run_batch.py experiments/configs/default.json --seeds 1-20

    # Scarcity x clumping sweep, 30 seeds each (2 x 3 x 30 = 180 runs)
    python experiments/scripts/run_batch.py experiments/configs/default.json \
        --name scarcity_clumping --seeds 1-30 \
        --sweep food.patchCount=0,8 --sweep food.spawnRate=1.0,1.5,2.0

    # Named conditions that are not a full cross-product (ablations): label:key=value,key=value
    python experiments/scripts/run_batch.py experiments/configs/full.json --name ladder --seeds 1-30 \
        --variant "physical:aggression.enabled=false,size.enabled=false" \
        --variant "predation:size.enabled=false"

Output layout:

    results/<name>/
        batch.json             what was run: command, git commit, conditions, seeds
        batch_summary.csv      one row per run (all summary.json fields + sweep values)
        <condition>/seed_<n>/  the Runner's usual output (timeseries.csv, patches.csv, ...)

Runs whose summary.json already exists are skipped, so an interrupted batch can be
resumed by running the same command again (use --force to redo them).

The large per-run logs (contests, births, deaths, organisms, patches) are gzip-compressed after
each run (--no-gzip to keep them plain); summarize_batch.py and analysis/egta.py read either form.

Standard library only, so it runs anywhere Python 3.9+ does.
"""

from __future__ import annotations

import argparse
import csv
import datetime as dt
import gzip
import itertools
import json
import os
import re
import shutil
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
RUNNER_PROJECT = REPO_ROOT / "src" / "Runner"
CONFIGURATIONS = ("Release", "Debug")


def runner_dll(configuration: str) -> Path:
    # Read the target framework from Runner.csproj so a retarget (e.g. net8.0 -> net10.0) never leaves this
    # pointing at a stale build from the old framework.
    match = re.search(r"<TargetFramework>\s*([^<\s]+)\s*</TargetFramework>",
                      (RUNNER_PROJECT / "Runner.csproj").read_text(encoding="utf-8"))
    if match is None:
        sys.exit("Could not find <TargetFramework> in src/Runner/Runner.csproj.")
    return RUNNER_PROJECT / "bin" / configuration / match.group(1) / "EvolutionSim.Runner.dll"


RUNNER_DLL = runner_dll("Release")  # set from --configuration in main()


def parse_seeds(text: str) -> list[int]:
    """'1-5,8,10-11' -> [1, 2, 3, 4, 5, 8, 10, 11]"""
    seeds: list[int] = []
    for part in text.split(","):
        part = part.strip()
        if not part:
            continue
        if "-" in part:
            lo, hi = part.split("-", 1)
            seeds.extend(range(int(lo), int(hi) + 1))
        else:
            seeds.append(int(part))
    if not seeds:
        raise argparse.ArgumentTypeError("no seeds given")
    return sorted(set(seeds))


def parse_sweep(text: str) -> tuple[str, list[str]]:
    """'food.spawnRate=1,1.5,2' -> ('food.spawnRate', ['1', '1.5', '2'])"""
    if "=" not in text:
        raise argparse.ArgumentTypeError(f"sweep '{text}' must look like section.key=v1,v2,...")
    key, values = text.split("=", 1)
    values_list = [v.strip() for v in values.split(",") if v.strip()]
    if not values_list:
        raise argparse.ArgumentTypeError(f"sweep '{text}' has no values")
    return key.strip(), values_list


def parse_variant(text: str) -> tuple[str, dict[str, str]]:
    """'nopred:aggression.enabled=false,size.enabled=true' -> ('nopred', {...}). 'baseline:' has no overrides."""
    if ":" not in text:
        raise argparse.ArgumentTypeError(f"variant '{text}' must look like label:key=value,key=value")
    label, rest = text.split(":", 1)
    if not label.strip():
        raise argparse.ArgumentTypeError(f"variant '{text}' needs a label")
    sets = {}
    for part in (p.strip() for p in rest.split(",")):
        if not part:
            continue
        if "=" not in part:
            raise argparse.ArgumentTypeError(f"variant '{text}': '{part}' must look like key=value")
        key, value = part.split("=", 1)
        sets[key.strip()] = value.strip()
    return label.strip(), sets


GZIP_LOGS = ["contests.csv", "births.csv", "deaths.csv", "organisms.csv", "patches.csv"]


def gzip_logs(out_dir: Path) -> None:
    """Compress the big per-run logs in place (x.csv -> x.csv.gz)."""
    for name in GZIP_LOGS:
        src = out_dir / name
        if not src.exists():
            continue
        with src.open("rb") as fin, gzip.open(out_dir / (name + ".gz"), "wb", compresslevel=6) as fout:
            shutil.copyfileobj(fin, fout)
        src.unlink()


def safe_name(text: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "_", text)


def git_info() -> dict:
    def run(*args: str) -> str:
        try:
            return subprocess.run(["git", *args], cwd=REPO_ROOT, capture_output=True,
                                  text=True, check=True).stdout.strip()
        except (OSError, subprocess.CalledProcessError):
            return ""
    return {"commit": run("rev-parse", "HEAD"), "dirty": bool(run("status", "--porcelain"))}


def build_runner(configuration: str) -> None:
    print(f"Building Runner ({configuration})...", flush=True)
    result = subprocess.run(["dotnet", "build", str(RUNNER_PROJECT), "-c", configuration, "--nologo", "-v", "q"],
                            cwd=REPO_ROOT, capture_output=True, text=True)
    if result.returncode != 0:
        sys.stderr.write(result.stdout + result.stderr)
        sys.exit("Runner build failed.")


def make_conditions(configs: list[Path], sweeps: list[tuple[str, list[str]]],
                    variants: list[tuple[str, dict[str, str]]]) -> list[dict]:
    """Every config x every variant x every combination of sweep values."""
    keys = [k for k, _ in sweeps]
    combos = list(itertools.product(*[values for _, values in sweeps])) or [()]
    conditions = []
    for config in configs:
        for label, variant_sets in (variants or [("", {})]):
            for combo in combos:
                assignments = dict(zip(keys, combo))
                name = config.stem + (f"__{label}" if label else "") + "".join(f"__{k}-{v}" for k, v in assignments.items())
                conditions.append({"name": safe_name(name), "config": config, "variant": label,
                                   "sets": {**variant_sets, **assignments}, "sweep": assignments})
    return conditions


def run_one(condition: dict, seed: int, out_root: Path, fixed_sets: list[str],
            contest_log: bool, force: bool, compress: bool) -> dict:
    out_dir = out_root / condition["name"] / f"seed_{seed}"
    summary_path = out_dir / "summary.json"
    if summary_path.exists() and not force:
        return {"status": "skipped", "summary": json.loads(summary_path.read_text()), "out": out_dir}

    out_dir.mkdir(parents=True, exist_ok=True)
    cmd = ["dotnet", str(RUNNER_DLL), str(condition["config"]), "--seed", str(seed),
           "--out", str(out_dir), "--quiet"]
    for assignment in fixed_sets:
        cmd += ["--set", assignment]
    for key, value in condition["sets"].items():
        cmd += ["--set", f"{key}={value}"]
    if contest_log:
        cmd.append("--contest-log")

    result = subprocess.run(cmd, cwd=REPO_ROOT, capture_output=True, text=True)
    if result.returncode != 0 or not summary_path.exists():
        (out_dir / "error.log").write_text(" ".join(cmd) + "\n\n" + result.stdout + result.stderr)
        return {"status": "failed", "summary": None, "out": out_dir}
    if compress:
        gzip_logs(out_dir)
    return {"status": "ok", "summary": json.loads(summary_path.read_text()), "out": out_dir}


def write_batch_summary(path: Path, rows: list[dict]) -> None:
    fields: list[str] = []
    for row in rows:
        for key in row:
            if key not in fields:
                fields.append(key)
    with path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("configs", nargs="+", type=Path, help="config JSON file(s)")
    parser.add_argument("--seeds", type=parse_seeds, default=parse_seeds("1-10"),
                        help="seed list, e.g. 1-30 or 1,2,5 (default 1-10)")
    parser.add_argument("--sweep", type=parse_sweep, action="append", default=[],
                        help="section.key=v1,v2,... (repeatable; all combinations are run)")
    parser.add_argument("--variant", type=parse_variant, action="append", default=[],
                        help="named condition label:key=value,... (repeatable; crossed with configs and sweeps)")
    parser.add_argument("--set", dest="sets", action="append", default=[],
                        help="section.key=value applied to every run (repeatable)")
    parser.add_argument("--name", help="batch folder name under results/ (default: timestamp)")
    parser.add_argument("--out", type=Path, help="output root (overrides results/<name>)")
    parser.add_argument("--jobs", type=int, default=os.cpu_count() or 4, help="parallel runs (default: CPU count)")
    parser.add_argument("--contest-log", action="store_true", help="write contests.csv for every run")
    parser.add_argument("--force", action="store_true", help="re-run runs that already have a summary.json")
    parser.add_argument("--no-build", action="store_true", help="skip building the Runner")
    parser.add_argument("--configuration", choices=CONFIGURATIONS, default="Release",
                        help="Runner build to use (default Release; Debug is slower but gives identical results, "
                             "useful when Windows Smart App Control blocks a fresh Release build)")
    parser.add_argument("--no-gzip", action="store_true", help="keep the large logs uncompressed")
    args = parser.parse_args()

    configs = [c if c.is_absolute() else (Path.cwd() / c) for c in args.configs]
    for config in configs:
        if not config.exists():
            sys.exit(f"Config not found: {config}")

    name = args.name or dt.datetime.now().strftime("batch_%Y%m%d_%H%M%S")
    out_root = args.out or (REPO_ROOT / "results" / safe_name(name))
    out_root.mkdir(parents=True, exist_ok=True)
    # Keep the Godot editor from importing thousands of result files (CSVs, SVG figures) as project assets.
    results_dir = REPO_ROOT / "results"
    if out_root.resolve().is_relative_to(results_dir.resolve()):
        (results_dir / ".gdignore").touch()

    global RUNNER_DLL
    RUNNER_DLL = runner_dll(args.configuration)
    if not args.no_build:
        build_runner(args.configuration)
    if not RUNNER_DLL.exists():
        sys.exit(f"Runner not found at {RUNNER_DLL}. Build it or drop --no-build.")

    conditions = make_conditions(configs, args.sweep, args.variant)
    jobs = [(c, s) for c in conditions for s in args.seeds]

    manifest = {
        "command": sys.argv,
        "started": dt.datetime.now().isoformat(timespec="seconds"),
        "git": git_info(),
        "configuration": args.configuration,
        "seeds": args.seeds,
        "sets": args.sets,
        "sweeps": {k: v for k, v in args.sweep},
        "conditions": [{"name": c["name"], "config": str(c["config"]), "variant": c["variant"],
                        "sets": c["sets"], "sweep": c["sweep"]} for c in conditions],
    }
    (out_root / "batch.json").write_text(json.dumps(manifest, indent=2))
    if manifest["git"]["dirty"]:
        print("Warning: working tree has uncommitted changes; batch.json records the commit, not the diff.")

    print(f"{len(conditions)} condition(s) x {len(args.seeds)} seed(s) = {len(jobs)} run(s), "
          f"{args.jobs} at a time -> {out_root}", flush=True)

    rows: list[dict] = []
    failed = 0
    start = time.time()
    with ThreadPoolExecutor(max_workers=max(1, args.jobs)) as pool:
        futures = {pool.submit(run_one, c, s, out_root, args.sets, args.contest_log, args.force, not args.no_gzip): (c, s)
                   for c, s in jobs}
        for done, future in enumerate(as_completed(futures), 1):
            condition, seed = futures[future]
            result = future.result()
            label = f"[{done}/{len(jobs)}] {condition['name']} seed {seed}"
            if result["status"] == "failed":
                failed += 1
                print(f"{label}: FAILED (see {result['out'] / 'error.log'})", flush=True)
                continue

            summary = result["summary"]
            hawk = summary.get("finalMeanHawkishness")
            hawk_text = f"{hawk:.3f}" if isinstance(hawk, (int, float)) else "-"
            note = " (skipped, already done)" if result["status"] == "skipped" else ""
            print(f"{label}: pop {summary.get('finalPopulation')} hawk {hawk_text}"
                  f"{' EXTINCT' if summary.get('extinct') else ''}{note}", flush=True)

            row = {"condition": condition["name"], "config": condition["config"].stem, "variant": condition["variant"]}
            row.update({f"sweep:{k}": v for k, v in condition["sweep"].items()})
            row.update({k: v for k, v in summary.items() if k not in ("config", "overrides")})
            rows.append(row)

    rows.sort(key=lambda r: (r["condition"], r["seed"]))
    write_batch_summary(out_root / "batch_summary.csv", rows)
    manifest["finished"] = dt.datetime.now().isoformat(timespec="seconds")
    manifest["failed"] = failed
    (out_root / "batch.json").write_text(json.dumps(manifest, indent=2))

    print(f"\nDone in {time.time() - start:.1f}s. {len(rows)} ok, {failed} failed. "
          f"Summary: {out_root / 'batch_summary.csv'}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
