#!/usr/bin/env python3
"""Run the project's headline experiments (E1-E4) and analyse them. One command reproduces every result.

    python experiments/scripts/run_experiments.py                 # all experiments, 30 seeds each
    python experiments/scripts/run_experiments.py E2 E3 --seeds 1-5 --out results/quick

Experiments (each condition x every seed; see docs/decisions.md for the hypotheses):

  E1 validation   H1   Matrix Hawk-Dove, pure strategies, traits fixed. Uniform food vs 32 patches, starting
                       hawk share 10/50/90%. Expect the hawk share to converge to V/C = 0.667.
  E2 ablation     H2   Matrix Hawk-Dove with evolving hawkishness. Clean baseline (speed and sensing fixed, no
                       patch depletion, no digestion pause), then one mechanism switched on at a time, then all.
                       Attributes the fall of the hawk share below V/C to a specific mechanism.
  E2b ablation    H2   As E2, but 1% mutation (instead of 5%) and every founder starting at V/C, so the
                       baseline sits at the ESS (5% mutation drags a heritable mixed strategy away from it).
  E2c ablation    H2   As E2b for hawkishness only (1%, start at V/C); speed and sensing keep 5% mutation so
                       they can evolve. The clean test of whether evolving movement pulls escalation off V/C.
  E3 ladder       H4   Full physical model: physical fights only, + predation, + body size, + both.
  E4 environment  H3   Full model (physical, predation, size) over food scarcity (spawn rate 1.5 / 3 / 4.5)
                       x clumping (uniform / 8 / 32 patches).
  E5 diet         H4   Full model + evolvable diet (plants vs meat trade-off): founders herbivores; founders
                       generalists; a convex trade-off that favours specialists; and diet without body size.
  E5b diet        H4   As E5 with an energy-conserving kill value (aggression.killValue=Prey: what the prey held),
                       meat efficiency 0.5 / 0.8 / 1 x herbivore or generalist founders.
  E6 invasion     ESS  Invasion tests (an addition; no other result changes): at tick 10,000, 5% invaders that
                       differ from residents only in the tested genes. Physical world (no predation, no size): pure
                       Hawk, Dove and Bourgeois hold rules; diet world (diet on, energy-conserving kills): carnivores
                       (diet 1, aggression 0.8, size 1.8). Each world has a neutral control for the drift baseline.

For each experiment it writes, under <out>/<experiment>/:
  the usual run_batch.py output (one folder per condition and seed, batch_summary.csv, batch.json),
  summary.txt (summarize_batch.py: traits, deaths by cause, contest counts per condition, with CIs),
  egta.txt and egta.json (analysis/egta.py: payoff matrices, game classification, ESS, replicator dynamics),
  niche.txt and niche.json (analysis/niche.py: diet specialisation, size/aggression/diet correlations).

Re-running the same command skips finished runs, so an interrupted run can be resumed.
Standard library only.
"""

from __future__ import annotations

import argparse
import subprocess
import sys
import time
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
CONFIGS = REPO_ROOT / "experiments" / "configs"
SCRIPTS = REPO_ROOT / "experiments" / "scripts"

EXPERIMENTS: dict[str, dict] = {
    "E1": {
        "name": "E1_validation",
        "config": "validation_hawkdove.json",
        "sets": ["ticks=20000"],
        "sweeps": ["food.patchCount=0,32", "genes.initialHawkFraction=0.1,0.5,0.9"],
        "variants": [],
    },
    "E2": {
        "name": "E2_ablation",
        "config": "ablation_matrix.json",
        "sets": [],
        "sweeps": [],
        "variants": [
            "baseline:",
            "traits:genes.speed.mutate=true,genes.sensingRadius.mutate=true",
            "depletion:food.depletion.enabled=true",
            "digestion:eating.digestTicks=10",
            "all:genes.speed.mutate=true,genes.sensingRadius.mutate=true,food.depletion.enabled=true,eating.digestTicks=10",
        ],
    },
    "E2b": {
        # Same ablation with 1% mutation and every founder at V/C, so the baseline sits at the ESS and each
        # mechanism's effect reads as a departure from theory. Kept alongside E2 (5% mutation, uniform start).
        "name": "E2b_ablation_lowmut",
        "config": "ablation_matrix.json",
        "sets": ["mutation.sigmaFraction=0.01", "genes.hawkishnessInit=Fixed", "genes.hawkishness.initial=0.667"],
        "sweeps": [],
        "variants": [
            "baseline:",
            "traits:genes.speed.mutate=true,genes.sensingRadius.mutate=true",
            "depletion:food.depletion.enabled=true",
            "digestion:eating.digestTicks=10",
            "all:genes.speed.mutate=true,genes.sensingRadius.mutate=true,food.depletion.enabled=true,eating.digestTicks=10",
        ],
    },
    "E2c": {
        # The clean H2 test: hawkishness at 1% mutation starting at V/C (so the baseline sits at the ESS), while
        # speed and sensing keep the normal 5% (so the movement traits can actually evolve).
        "name": "E2c_ablation_pergene",
        "config": "ablation_matrix.json",
        "sets": ["genes.hawkishness.sigmaFraction=0.01", "genes.hawkishnessInit=Fixed", "genes.hawkishness.initial=0.667"],
        "sweeps": [],
        "variants": [
            "baseline:",
            "traits:genes.speed.mutate=true,genes.sensingRadius.mutate=true",
            "depletion:food.depletion.enabled=true",
            "digestion:eating.digestTicks=10",
            "all:genes.speed.mutate=true,genes.sensingRadius.mutate=true,food.depletion.enabled=true,eating.digestTicks=10",
        ],
    },
    "E3": {
        "name": "E3_ladder",
        "config": "full.json",
        "sets": [],
        "sweeps": [],
        "variants": [
            "physical:aggression.enabled=false,size.enabled=false",
            "predation:size.enabled=false",
            "size:aggression.enabled=false",
            "full:",
        ],
    },
    "E4": {
        "name": "E4_environment",
        "config": "full.json",
        "sets": [],
        "sweeps": ["food.spawnRate=1.5,3,4.5", "food.patchCount=0,8,32"],
        "variants": [],
    },
    "E5": {
        "name": "E5_diet",
        "config": "full.json",
        "sets": ["diet.enabled=true"],
        "sweeps": [],
        "variants": [
            "herbivore_start:",
            "generalist_start:genes.diet.initial=0.5",
            "specialist_tradeoff:diet.shape=2",
            "no_size:size.enabled=false",
        ],
    },
    "E5b": {
        # As E5, but a kill is worth what the prey actually held (energy when the attack began + the reproduction
        # cost of its body), times a meat efficiency <= 1, from herbivore and from generalist founders.
        "name": "E5b_diet_conserving",
        "config": "full.json",
        "sets": ["diet.enabled=true", "aggression.killValue=Prey"],
        "sweeps": ["aggression.killEnergyMultiplier=0.5,0.8,1", "genes.diet.initial=0,0.5"],
        "variants": [],
    },
    "E6": {
        # Invasion tests (additive: nothing else changes). At tick 10,000, 5% invaders copy random residents with
        # only the tested genes changed; neutral controls (no changes) give the drift baseline for each world.
        "name": "E6_invasion",
        "config": "full.json",
        "sets": ["invasion.enabled=true", "invasion.tick=10000", "invasion.fraction=0.05"],
        "sweeps": [],
        "variants": [
            "phys_neutral:aggression.enabled=false,size.enabled=false",
            "phys_hawk:aggression.enabled=false,size.enabled=false,invasion.genes.h_bias=4,invasion.genes.h_own_energy=0,invasion.genes.h_opp_energy=0,invasion.genes.h_owner=0,invasion.genes.h_duration=0",
            "phys_dove:aggression.enabled=false,size.enabled=false,invasion.genes.h_bias=-4,invasion.genes.h_own_energy=0,invasion.genes.h_opp_energy=0,invasion.genes.h_owner=0,invasion.genes.h_duration=0",
            "phys_bourgeois:aggression.enabled=false,size.enabled=false,invasion.genes.h_bias=0,invasion.genes.h_own_energy=0,invasion.genes.h_opp_energy=0,invasion.genes.h_owner=4,invasion.genes.h_duration=0",
            "diet_neutral:diet.enabled=true,aggression.killValue=Prey,aggression.killEnergyMultiplier=1",
            "diet_carnivore:diet.enabled=true,aggression.killValue=Prey,aggression.killEnergyMultiplier=1,invasion.genes.diet=1,invasion.genes.aggression=0.8,invasion.genes.size=1.8",
        ],
    },
}


def run(cmd: list[str], log: Path | None = None) -> int:
    print("  $ " + " ".join(cmd), flush=True)
    if log is None:
        return subprocess.run(cmd, cwd=REPO_ROOT).returncode
    result = subprocess.run(cmd, cwd=REPO_ROOT, capture_output=True, text=True)
    log.write_text(result.stdout + result.stderr, encoding="utf-8")
    return result.returncode


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("experiments", nargs="*", default=list(EXPERIMENTS), help="which to run (default: all)")
    parser.add_argument("--seeds", default="1-30", help="seed list for every condition (default 1-30)")
    parser.add_argument("--out", type=Path, default=REPO_ROOT / "results" / "final", help="output root (default results/final)")
    parser.add_argument("--jobs", type=int, help="parallel runs (default: all cores)")
    parser.add_argument("--force", action="store_true", help="re-run finished runs")
    args = parser.parse_args()

    unknown = [e for e in args.experiments if e not in EXPERIMENTS]
    if unknown:
        sys.exit(f"Unknown experiment(s): {', '.join(unknown)}. Choose from {', '.join(EXPERIMENTS)}.")

    start = time.time()
    built = False
    for key in args.experiments:
        exp = EXPERIMENTS[key]
        out = args.out / exp["name"]
        print(f"\n=== {key}: {exp['name']} -> {out}", flush=True)

        cmd = [sys.executable, str(SCRIPTS / "run_batch.py"), str(CONFIGS / exp["config"]),
               "--seeds", args.seeds, "--out", str(out), "--contest-log"]
        # Coarser time-series and patch rows (every 50 ticks, 400 per run) keep 720 runs to a few GB.
        for s in ["logging.interval=50", *exp["sets"]]:
            cmd += ["--set", s]
        for s in exp["sweeps"]:
            cmd += ["--sweep", s]
        for v in exp["variants"]:
            cmd += ["--variant", v]
        if args.jobs:
            cmd += ["--jobs", str(args.jobs)]
        if args.force:
            cmd.append("--force")
        if built:
            cmd.append("--no-build")
        if run(cmd) != 0:
            print(f"  {key}: some runs failed (see error.log files under {out})")
        built = True

        run([sys.executable, str(SCRIPTS / "summarize_batch.py"), str(out)], out / "summary.txt")
        run([sys.executable, str(REPO_ROOT / "analysis" / "egta.py"), str(out)], out / "egta.txt")
        run([sys.executable, str(REPO_ROOT / "analysis" / "niche.py"), str(out)], out / "niche.txt")
        written = "summary.txt, egta.txt and niche.txt"
        if any("invasion.enabled=true" in x for x in exp["sets"]):
            run([sys.executable, str(REPO_ROOT / "analysis" / "invasion.py"), str(out)], out / "invasion.txt")
            written += " and invasion.txt"
        print(f"  wrote {written} in {out}")

    print(f"\nAll done in {time.time() - start:.0f}s.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
