#!/usr/bin/env python3
"""Do experiments E1 to E9 and S1 to S3, and analyze them. Use run_batch.py for E10 to E16.

    python experiments/scripts/run_experiments.py                 # all experiments, 30 seeds each
    python experiments/scripts/run_experiments.py E2 E3 --seeds 1-5 --out results/quick

Hypotheses:

  H1  The Hawk share goes to V/C.
  H2  Evolving movement makes organisms fight less.
  H3  Scarce food and clumped food increase the number of fights.
  H4  A predator niche evolves.

Experiments (each condition uses all the seeds):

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
  E7 species      H4   Tag-based species recognition (species.json: 4 founder species, hunters spare their own
                       species unless starving). Species off vs on; strict recognition (no starvation override);
                       one founder species (can species split?); and the diet world with and without species.
                       Do species coexist, and do they become distinct roles (a predator species)?
  E8 sex          H4   Sexual reproduction (sexual.json = species.json + obligate sex between organisms whose tags are
                       within 0.05): asexual vs obligate vs facultative sex (fission after 200 ticks without a mate);
                       one founder species (does sex split it?); open mating (any tag, so species can hybridise);
                       and sex vs asexual without species. Does sex keep species apart or change what evolves?
  E9 tag invasion ESS  Invasion tests in the E7 species world: hunters (aggression 0.5) with the residents' evolved
                       recognition rule, against hunters that attack anyone (tolerance 0), never eat kin (hunger 0) or
                       eat kin whenever hungry (hunger 1); residents that never spare anyone invaded by restrained
                       hunters; and big aggressive hunters (size 1.8, aggression 0.8) asexual vs under obligate sex.

Sensitivity analysis (one parameter at a time, to half and double its default; analysis/sensitivity.py reports
which headline conclusions survive each change):

  S1 sensitivity  E3   Physical fights only. Is the food-fight game still a prisoner's dilemma?
  S2 sensitivity  H4   Full model. Does predation still select larger bodies, with the hunters the larger ones?
  S3 sensitivity  H4   Diet world, generalist founders. Does a carnivore niche still fail to evolve?

For each experiment it writes, under <out>/<experiment>/:
  the usual run_batch.py output (one folder per condition and seed, batch_summary.csv, batch.json),
  summary.txt (summarize_batch.py: traits, deaths by cause, contest counts per condition, with CIs),
  egta.txt and egta.json (analysis/egta.py: payoff matrices, game classification, ESS, replicator dynamics),
  niche.txt and niche.json (analysis/niche.py: diet specialisation, size/aggression/diet correlations),
  gamemap.txt, gamemap.json and gamemap.svg for E4 (analysis/gamemap.py: which game appears under each food rate x
    clumping condition, with escalation and realised density),
  species.txt and species.json for E7 and E8 (analysis/species.py: coexistence, recognition, species differentiation),
  attrition.txt, attrition.json and attrition_*.svg for E3, E4 and S1 (analysis/attrition.py: the physical food fights
    as a war of attrition: persistence against V/(V+c), memoryless quitting, rent dissipation, ownership conventions,
    assessment),
  cycles.txt, cycles.json and cycles.svg for E3, E4 and S1 (analysis/cycles.py: whether the Hawk / Dove / Bourgeois /
    anti-Bourgeois game is a rock-paper-scissors cycle, from the payoff matrix and from the population's composition),
  sensitivity.txt, sensitivity.json and sensitivity_*.svg for S1-S3 (analysis/sensitivity.py).

If Windows Smart App Control blocks a freshly built Release Runner, add --configuration Debug (slower, same results).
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

# E9: a hunter invader with a given recognition rule; residents that never spare anyone (tolerance fixed at 0).
TAG_HUNTER = "invasion.genes.aggression=0.5,invasion.genes.tolerance={tol},invasion.genes.hunger={hunger}"
OPEN = "genes.tolerance.initial=0,genes.tolerance.mutate=false"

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
        "analyses": ["egta", "niche", "attrition", "cycles"],
    },
    "E4": {
        "name": "E4_environment",
        "config": "full.json",
        "sets": [],
        "sweeps": ["food.spawnRate=1.5,3,4.5", "food.patchCount=0,8,32"],
        "variants": [],
        # gamemap.py reads egta.json, so it must come after egta.
        "analyses": ["egta", "niche", "gamemap", "attrition", "cycles"],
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
    "E7": {
        # Tag-based species (Riolo, Cohen & Axelrod 2001): a hunter spares prey whose tag is within its own tolerance
        # unless its energy is below hunger x its reproduction threshold. species.json is full.json with species on.
        "name": "E7_species",
        "config": "species.json",
        "sets": ["logging.contestLog=false"],
        "contest_log": False,
        "sweeps": [],
        "variants": [
            "control:species.enabled=false",
            "species:",
            "strict:genes.hunger.mutate=false",
            "one_species:species.founderSpecies=1",
            "diet_control:species.enabled=false,diet.enabled=true,aggression.killValue=Prey,aggression.killEnergyMultiplier=1,genes.diet.initial=0.5",
            "diet_species:diet.enabled=true,aggression.killValue=Prey,aggression.killEnergyMultiplier=1,genes.diet.initial=0.5",
        ],
        "analyses": ["niche", "species"],
    },
    "E8": {
        # Sexual reproduction: two ready organisms with tags within sex.maxTagDistance have one child (uniform
        # crossover, then mutation); each parent pays half a fission. sexual.json = species.json + obligate sex.
        "name": "E8_sex",
        "config": "sexual.json",
        "sets": ["logging.contestLog=false"],
        "contest_log": False,
        "sweeps": [],
        "variants": [
            "asexual:sex.enabled=false",
            "sexual:",
            "facultative:sex.asexualFallbackTicks=200",
            "one_species:species.founderSpecies=1",
            "open_mating:sex.maxTagDistance=0.5",
            "asexual_no_species:sex.enabled=false,species.enabled=false",
            "sexual_no_species:species.enabled=false",
        ],
        "analyses": ["niche", "species"],
    },
    "E9": {
        # Tag-strategy invasion tests: E6's invasion test in the E7 species world. Tolerance and hunger only matter
        # to an organism that hunts, so every tag invader is a hunter (aggression 0.5), compared with a hunter that
        # uses the residents' evolved rule (tolerance 0.11, hunger 0.17, as evolved in E7) as well as with the
        # neutral control. "open" residents never spare anyone (tolerance fixed at 0): can restraint invade them?
        # "package" invaders are big, aggressive hunters (size 1.8, aggression 0.8), asexual (tag_) or under
        # obligate sex (sex_, = sexual.json): can recombination stop the hunter strategy from spreading?
        "name": "E9_tag_invasion",
        "config": "species.json",
        "sets": ["invasion.enabled=true", "invasion.tick=10000", "invasion.fraction=0.05", "logging.contestLog=false"],
        "contest_log": False,
        "sweeps": [],
        "variants": [
            "tag_neutral:",
            "tag_hunter:" + TAG_HUNTER.format(tol=0.11, hunger=0.17),
            "tag_attackall:" + TAG_HUNTER.format(tol=0, hunger=0.17),
            "tag_nevercheat:" + TAG_HUNTER.format(tol=0.11, hunger=0),
            "tag_alwayscheat:" + TAG_HUNTER.format(tol=0.11, hunger=1),
            "tag_package:invasion.genes.size=1.8,invasion.genes.aggression=0.8",
            "open_neutral:" + OPEN,
            "open_hunter:" + OPEN + ",invasion.genes.aggression=0.5,invasion.genes.tolerance=0",
            "open_restrained:" + OPEN + ",invasion.genes.aggression=0.5,invasion.genes.tolerance=0.11",
            "sex_neutral:sex.enabled=true",
            "sex_package:sex.enabled=true,invasion.genes.size=1.8,invasion.genes.aggression=0.8",
        ],
        "analyses": ["niche"],
        # Invaders that differ from the resident-rule hunter in one gene are compared with it directly.
        "invasion_args": ["--compare", "tag_attackall=tag_hunter", "--compare", "tag_nevercheat=tag_hunter",
                          "--compare", "tag_alwayscheat=tag_hunter", "--compare", "open_restrained=open_hunter"],
    },
}

# ----------------------------------------------------------------------------------------------- sensitivity
# One-at-a-time sensitivity analysis: each experiment holds one world fixed and changes a single parameter to
# half and to double its default (exponents use a plausible range instead), one parameter per condition, so
# analysis/sensitivity.py can say which headline conclusions survive which changes. 30 seeds each, like E1-E6.
# Every value is a (key, default, [low, high]) triple; the default is only documentation (sensitivity.py reads
# the real one from the baseline run's resolved config).

SENS_COMMON = [
    ("food.value", 20, [10, 40]),
    ("contest.physical.damagePerTick", 2, [1, 4]),
    ("energy.baselineDrain", 0.05, [0.025, 0.1]),
    ("energy.moveCostCoeff", 0.01, [0.005, 0.02]),
    ("energy.senseCostCoeff", 0.0005, [0.00025, 0.001]),
    ("reproduction.threshold", 100, [50, 200]),
    ("reproduction.cost", 10, [5, 20]),
    ("mutation.sigmaFraction", 0.05, [0.025, 0.1]),
    ("eating.digestTicks", 10, [5, 20]),
]
SENS_PREDATION = [("aggression.damagePerTick", 2, [1, 4])]
# Fixed kill value only: in Prey mode the multiplier is an efficiency capped at 1 (E5b already sweeps it there).
SENS_KILL_VALUE = [("aggression.killEnergyMultiplier", 2, [1, 4])]
SENS_SIZE = [
    ("size.metabolicExponent", 0.75, [0.5, 1.0]),  # sub-linear (surface-like) to isometric
    ("size.strengthExponent", 1, [0.5, 2]),
]
SENS_DIET = [("diet.shape", 1, [0.5, 2])]


def sensitivity_variants(params: list[tuple[str, float, list[float]]]) -> list[str]:
    """'baseline:' plus one 'key=value:key=value' variant per perturbed value."""
    variants = ["baseline:"]
    for key, _default, values in params:
        variants += [f"{key}={v}:{key}={v}" for v in values]
    return variants


EXPERIMENTS.update({
    "S1": {
        # Physical food fights only (E3 'physical'). Headline: the food-fight game is a prisoner's dilemma.
        "name": "S1_sensitivity_physical",
        "config": "full.json",
        "sets": ["aggression.enabled=false", "size.enabled=false"],
        "sweeps": [],
        "variants": sensitivity_variants(SENS_COMMON),
        # S1 changes the food value and the fight damage, the war of attrition's V and c.
        "analyses": ["egta", "attrition", "cycles"],
        "sensitivity_world": "physical",
    },
    "S2": {
        # Full model (E3 'full'). Headline: predation selects larger bodies and the hunters are the larger ones.
        "name": "S2_sensitivity_full",
        "config": "full.json",
        "sets": ["logging.contestLog=false"],
        "contest_log": False,
        "sweeps": [],
        "variants": sensitivity_variants(SENS_COMMON + SENS_PREDATION + SENS_KILL_VALUE + SENS_SIZE),
        "analyses": ["niche"],
        "sensitivity_world": "full",
    },
    "S3": {
        # Diet world as in E6 (energy-conserving kills at efficiency 1), founders generalists (d = 0.5), the start
        # most favourable to carnivores. Headline: no carnivore niche evolves.
        "name": "S3_sensitivity_diet",
        "config": "full.json",
        "sets": ["logging.contestLog=false", "diet.enabled=true", "aggression.killValue=Prey",
                 "aggression.killEnergyMultiplier=1", "genes.diet.initial=0.5"],
        "contest_log": False,
        "sweeps": [],
        "variants": sensitivity_variants(SENS_COMMON + SENS_PREDATION + SENS_SIZE + SENS_DIET),
        "analyses": ["niche"],
        "sensitivity_world": "diet",
    },
})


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
    parser.add_argument("--configuration", choices=["Release", "Debug"], default="Release",
                        help="Runner build (default Release; Debug if Windows Smart App Control blocks the Release build)")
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
               "--seeds", args.seeds, "--out", str(out)]
        if exp.get("contest_log", True):
            cmd.append("--contest-log")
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
        if args.configuration != "Release":
            cmd += ["--configuration", args.configuration]
        if built:
            cmd.append("--no-build")
        if run(cmd) != 0:
            print(f"  {key}: some runs failed (see error.log files under {out})")
        built = True

        run([sys.executable, str(SCRIPTS / "summarize_batch.py"), str(out)], out / "summary.txt")
        written = ["summary.txt"]
        for analysis in exp.get("analyses", ["egta", "niche"]):
            run([sys.executable, str(REPO_ROOT / "analysis" / f"{analysis}.py"), str(out)], out / f"{analysis}.txt")
            written.append(f"{analysis}.txt")
        if any("invasion.enabled=true" in x for x in exp["sets"]):
            run([sys.executable, str(REPO_ROOT / "analysis" / "invasion.py"), str(out)] + exp.get("invasion_args", []),
                out / "invasion.txt")
            written.append("invasion.txt")
        if "sensitivity_world" in exp:
            run([sys.executable, str(REPO_ROOT / "analysis" / "sensitivity.py"), str(out),
                 "--world", exp["sensitivity_world"]], out / "sensitivity.txt")
            written.append("sensitivity.txt")
        print(f"  wrote {', '.join(written)} in {out}")

    print(f"\nAll done in {time.time() - start:.0f}s.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
