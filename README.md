# 2D Evolution Simulator

Agent-based evolutionary simulation for COMP 4116/5900 (Multiagent Systems). Organisms forage in a wrapping 2D arena, contest food in physical fights whose game structure is measured rather than assumed (a textbook Hawk-Dove mode is kept for validation), hunt and eat each other (predation, evolved through an aggression gene), reproduce asexually with mutation, and die by starvation, food fights or predation. Design and decisions: [docs/decisions.md](docs/decisions.md).

## Layout

| Path | What |
|---|---|
| `src/Sim/` | Simulation library (`net10.0`, no Godot). `Config/`, `Core/` (World, Organism, Genome, Step loop), `Rules/`, `Strategies/`, `Spatial/`, `Logging/` |
| `src/Runner/` | Headless console app: config in, CSVs out |
| `src/Viewer/` | Godot scripts that draw sim state |
| `scenes/main.tscn` | Main Godot scene (the viewer) |
| `tests/Sim.Tests/` | xunit tests for the Sim library |
| `experiments/configs/` | One JSON config per experiment |
| `results/` | Run output (gitignored) |

## Build

```
dotnet build EvolutionSim.sln
dotnet test EvolutionSim.sln                      # simulation tests (xUnit)
python -m unittest discover -s tests/analysis     # analysis script tests (standard library only)
```

## Headless run

```
dotnet run --project src/Runner -c Release -- experiments/configs/default.json
```

Options: `--seed N`, `--ticks N`, `--out DIR`, `--set section.key=value` (repeatable, any config value, e.g. `--set food.spawnRate=2 --set genes.hawkishnessInit=Binary`), `--contest-log`, `--quiet`. Output goes to `results/<config name>/seed_<seed>/`:

- `timeseries.csv`: one row every `logging.interval` ticks (population, food, mean/sd of each gene, cumulative births and deaths by cause, contest counts). Deaths: `starvation_deaths`, and `killed_deaths` = `food_fight_deaths` + `predated_deaths` (eaten by a hunter) + `killed_by_prey_deaths` (hunter killed by the organism it attacked); `patches.csv` and `summary.json` have the same split
- `patches.csv`: the same every interval, split per food patch, plus patch `-1` for everything outside all patches (`logging.patchLog`, on by default). An organism or event belongs to the nearest *active* patch, at its current position, within `logging.patchRadius` (100). With depletion on, a patch keeps its index when it respawns elsewhere (so its `x`/`y` change), and `active`/`remaining` show its state; dormant patches attract nothing.
- `organisms.csv`: every living organism (position, energy, lineage, genes including hold/combat weights, patch, fight/foraging state) every `logging.snapshotInterval` ticks (500; 0 = off). For trait scatter plots and lineages.
- `contests.csv`: one row per contest, including its patch (only with `logging.contestLog` or `--contest-log`)
- `births.csv`: one row per organism when it is created (founders at tick 0) with its parent and full 14-gene genome; `deaths.csv`: one row per death with cause, age and number of children (`logging.lifeLog`, on by default). Together they give every organism's genome and lifetime, and complete lineages
- `config.original.json`, `config.resolved.json`: the exact config used (overrides included), so the run can be regenerated
- `summary.json`: final numbers, plus the V/C ESS prediction

## Batch runs

[experiments/scripts/run_batch.py](experiments/scripts/run_batch.py) builds the Runner once, then runs every (condition, seed) in parallel. It uses only the Python standard library.

```
python experiments/scripts/run_batch.py experiments/configs/default.json --name scarcity_clumping --seeds 1-30 --sweep food.patchCount=0,32 --sweep food.spawnRate=2,3,4
```

- `--sweep key=v1,v2,...` (repeatable): every combination becomes a condition. `--set key=value` applies to all runs.
- Output: `results/<name>/<condition>/seed_<n>/`, plus `batch_summary.csv` (one row per run, every `summary.json` field and the sweep values) and `batch.json` (command, git commit, seeds, conditions).
- Re-running the same command skips runs that already have a `summary.json`, so an interrupted batch resumes. `--force` redoes them. `--jobs N` limits parallelism (default: all cores).

Validation (matrix mode, pure Hawks and Doves, no mutation; compare the hawk share to V/C ≈ 0.667):

```
python experiments/scripts/run_batch.py experiments/configs/validation_hawkdove.json --name validation --seeds 1-20 --sweep food.patchCount=0,32
```

The validation result in [docs/decisions.md](docs/decisions.md) (0.665-0.675) was measured in the original 1000×1000 world with 8 patches. The config now inherits the 2000×2000 defaults; add `--set world.width=1000 --set world.height=1000 --set food.patchCount=8 --set food.spawnRate=1.5 --set food.maxFood=500 --set food.initialFood=200 --set organism.initialPopulation=100 --set organism.maxPopulation=1000` to reproduce it exactly.

## Headline experiments

[experiments/scripts/run_experiments.py](experiments/scripts/run_experiments.py) runs the experiments behind the paper and analyses each one. One command reproduces every result (30 seeds per condition, about 2 GB of compressed logs under `results/final/` for E1-E8, plus the sensitivity analysis S1-S3 below):

```
python experiments/scripts/run_experiments.py
```

| | Tests | Config | Conditions |
|---|---|---|---|
| E1 validation | H1 | `validation_hawkdove.json` | uniform vs 32 patches × starting hawk share 10/50/90% |
| E2 ablation | H2 | `ablation_matrix.json` (matrix contests, evolving hawkishness, nothing else) | baseline, + evolving speed and sensing, + patch depletion, + digestion pause, all three |
| E2b ablation | H2 | `ablation_matrix.json` with 1% mutation and founders at V/C | same five conditions as E2 |
| E2c ablation | H2 | as E2b, but only hawkishness at 1% (`genes.hawkishness.sigmaFraction`); speed and sensing keep 5% | same five conditions |
| E3 ladder | H4 | `full.json` (physical contests, predation, body size) | physical only, + predation, + size, + both |
| E4 environment | H3 | `full.json` | food spawn rate 1.5 / 3 / 4.5 × uniform / 8 / 32 patches |
| E5 diet | H4 | `full.json` + `diet.enabled` | herbivore founders, generalist founders, convex trade-off, diet without size |
| E5b diet | H4 | as E5 with `aggression.killValue=Prey` (energy-conserving) | meat efficiency 0.5 / 0.8 / 1 × herbivore or generalist founders |
| E6 invasion | ESS | `full.json` + `invasion.enabled` (an addition; no other result changes) | 5% invaders at tick 10,000: neutral, Hawk, Dove, Bourgeois (physical world); neutral, carnivore (diet world) |
| E7 species | H4 | `species.json` (`full.json` + tag-based species, 4 founder species) | species off, species on, strict (no starvation override), one founder species, diet world with species off / on |
| E8 sex | H4 | `sexual.json` (`species.json` + obligate sex between organisms with tags within 0.05) | asexual, sexual, facultative (fission after 200 ticks without a mate), one founder species, open mating (any tag), and asexual / sexual without species |
| E9 tag invasion | ESS | `species.json` + `invasion.enabled` | 5% invaders at tick 10,000: neutral; hunters (aggression 0.5) with the residents' evolved rule (tolerance 0.11, hunger 0.17), attack anyone (tolerance 0), never eat kin (hunger 0), eat kin whenever hungry (hunger 1); big aggressive hunters (size 1.8, aggression 0.8); residents that never spare anyone (tolerance fixed at 0) invaded by restrained hunters; the big hunters under obligate sex |
| S1 sensitivity | E3 game | `full.json`, no predation, no size | baseline + one parameter at a time at half and double its default (9 parameters) |
| S2 sensitivity | H4 | `full.json` | as S1, plus predation damage, kill value and the two size exponents (13 parameters) |
| S3 sensitivity | H4 | `full.json` + diet, energy-conserving kills, generalist founders | as S1, plus predation damage, size exponents and diet shape (13 parameters) |

Each experiment folder gets `summary.txt` (traits, deaths by cause and contest counts per condition, with 95% CIs), `egta.txt` / `egta.json` (the game analysis below) `invasion.txt` for invasion experiments ([analysis/invasion.py](analysis/invasion.py): invader share over time, how often the lineage persists or spreads, and the difference from a neutral control; when the invaders carry changed genes, also those genes' means in the invader lineage and in the residents at the end, and the share of carriers of the invader values against the neutral background, which still tracks the strategy under sex, where lineage follows only one parent; `--compare A=B` compares two conditions directly, which E9 uses to compare each tag strategy with a hunter that has the residents' rule) and `niche.txt` / `niche.json` ([analysis/niche.py](analysis/niche.py): diet specialisation into herbivores and carnivores, and the size/aggression/diet correlations that show whether hunters are a distinct kind of organism), for E4 `gamemap.txt` / `gamemap.json` / `gamemap.svg` ([analysis/gamemap.py](analysis/gamemap.py): which food-fight game appears under each food rate × clumping condition, with P(hold), realised population density, and P − S pooled over every row and column), and for E7 and E8 `species.txt` / `species.json` ([analysis/species.py](analysis/species.py): how many species coexist and for how long, evolved tolerance and hunger, the share of attacks on recognised kin, and how much of the variation in size, aggression and diet is explained by species), and for E3, E4 and S1 `attrition.txt` / `attrition.json` / `attrition_*.svg` ([analysis/attrition.py](analysis/attrition.py): the physical food fights read as a war of attrition, see below) and `cycles.txt` / `cycles.json` / `cycles.svg` ([analysis/cycles.py](analysis/cycles.py): whether the four fight strategies form a rock-paper-scissors cycle, see below). Pass experiment names to run a subset, e.g. `run_experiments.py E2 E3 --seeds 1-5`. `run_batch.py` also takes `--variant label:key=value,...` for named conditions that are not a full cross-product, and gzips the large logs after each run (`--no-gzip` to keep them plain). If Windows Smart App Control blocks a freshly built Release Runner ("An Application Control policy has blocked this file"), add `--configuration Debug` to `run_experiments.py` or `run_batch.py`: slower, but the output is identical.

## Sensitivity analysis

Every number in the model (food value, metabolic costs, damage, reproduction threshold, mutation rate, ...) was chosen by us, so S1-S3 check that the headline conclusions do not depend on those choices. Each holds one world fixed and changes a single parameter at a time to half and double its default (the size exponents use plausible ranges instead: metabolic 0.5 / 1, strength 0.5 / 2), 30 seeds per value:

```
python experiments/scripts/run_experiments.py S1 S2 S3      # 73 conditions x 30 seeds, about 25 minutes
```

[analysis/sensitivity.py](analysis/sensitivity.py) then reports, per world, every outcome metric for every perturbation (marked `*` where the 95% CI of the difference from baseline excludes 0), whether each headline conclusion still holds (`holds` / `fails` when the 95% CI is clearly on one side of the criterion, `holds?` / `fails?` when only the mean is), where each conclusion breaks, and which parameters move each metric most. It writes `sensitivity.txt`, `sensitivity.json` and tornado charts (`sensitivity_<metric>.svg`). The conclusions tested:

| World | Conclusion | Criterion |
|---|---|---|
| S1 physical fights only | Food fights are a prisoner's dilemma | EGTA's Hawk/Dove sub-game classification |
| S2 full model | With predation, bodies grow | mean late size > 1 (the founders' size; without predation it shrinks) |
| S2 full model | Hunters are the larger organisms | size~aggression correlation within populations > 0 |
| S3 diet world | No carnivore niche | carnivores (diet > 0.8) < 5% |
| S3 diet world | Populations stay herbivorous | mean diet < 0.2 |

## Analysis: which game are they playing?

[analysis/egta.py](analysis/egta.py) runs an empirical game-theoretic analysis on a batch or a single run (standard library only). It needs the contest log, so run batches with `--contest-log`:

```
python experiments/scripts/run_batch.py experiments/configs/default.json --name egta_default --seeds 1-30 --set ticks=10000 --contest-log
python analysis/egta.py results/egta_default
```

Every organism is typed from its genome (`births.csv`): in physical mode as Hawk, Dove, Bourgeois (holds only as owner) or anti-Bourgeois (holds only as intruder), from P(hold) in an even fight; in matrix mode as Hawk or Dove. For each condition it prints the payoff and death-probability matrix between types (mean over seeds with 95% CI), classifies the Hawk/Dove sub-game by payoff ordering (Hawk-Dove, prisoner's dilemma, stag hunt, harmony, deadlock, flagged when CIs make it ambiguous), lists pure ESS and the replicator-dynamics end state of the full type game next to the type frequencies that actually evolved, and gives an attacker × defender bimatrix for predation. Results also go to `egta.json`. On the matrix-mode validation config it recovers T = 20, R = 10, S = 0, P = -5, Hawk-Dove, equilibrium 0.667.

## Analysis: fights as a war of attrition

A physical food fight is a war of attrition: each round both fighters hold or leave, and while both hold each takes damage. [analysis/attrition.py](analysis/attrition.py) checks the war of attrition's textbook predictions against the logged fights (contest log needed, as for egta.py; standard library only):

```
python analysis/attrition.py results/final/S1_sensitivity_physical
```

For each condition (mean ± 95% CI over seeds) it reports:

- **Persistence.** The evolved P(hold) at an even fight against the ESS p* = V/(V+c), where V is the food value and c the damage per round. It also gives the extra cost per round k that the organisms behave as if they pay (V(1−p)/p − c), the realised cost per round (damage plus deaths), and one k fitted to every condition when the batch varies V or c.
- **No sunk costs.** The ESS is memoryless, so its quit rate is constant. The script compares the hazard that a decision ends the fight in round k (fights ended by a death are censored) with the hazard the fighters' own evolved rules predict with their duration weight set to 0. A falling population hazard counts as a sunk-cost effect only if it falls faster than that, because persistent pairs are the ones still fighting late.
- **Rent dissipation.** R = (value − net gain of both fighters) / value, split into food left unclaimed, damage and deaths. The symmetric ESS predicts R = 1.
- **Ownership conventions.** Each run is classified Bourgeois (owners win > 60% of decided fights), anti-Bourgeois (< 40%) or none. A mean over runs would average the two conventions away. Convention strength is then correlated with what fights cost.
- **Assessment.** A Taylor & Elwood regression of fight length on the winner's and loser's energy, the share won by the fighter with more energy, and the evolved own- and opponent-energy weights.

Two self-checks should read about 0 and 1:

- the damage left in fights with no exchange (tests the metabolism formula);
- observed/expected endings under the fighters' full rules (tests the hold rule and the energy path).

Figures:

- `attrition_persistence.svg`: P(hold) against V/c with the ESS curves (only when the batch varies V or c).
- `attrition_hazard.svg`: hazard by round, observed against memoryless.
- `attrition_conventions.svg`: every run's convention, and convention strength against dissipation.

`--reference` picks the condition shown in the single-condition panels. By default that is one named `baseline`, else the batch's default condition from `batch.json`.

## Analysis: is there a rock-paper-scissors cycle?

[analysis/cycles.py](analysis/cycles.py) checks whether the Hawk / Dove / Bourgeois / anti-Bourgeois game from egta.py is intransitive: does one type beat a second, the second a third, and the third the first, so that the population cycles instead of settling? It uses the same runs, typing and payoff cells as egta.py (standard library only):

```
python analysis/cycles.py results/final/S1_sensitivity_physical
```

For each condition it reports:

- **Invasion advantages.** adv(i, j) = E(i, j) − E(j, j): how much better a rare type i does in a population of j than the residents. Computed per run as a paired difference, then mean ± 95% CI over seeds. Replicator dynamics depend only on these differences.
- **Pairs.** Each pair of types is classified as one dominating the other, coexisting (each invades the other) or bistable (neither invades: whichever is common wins), with bootstrap support over resampled seeds.
- **Cycles.** Cyclic dominance is a directed loop of "dominates" among 3 or 4 types, with its bootstrap support. For a 3-type loop, the sign of the determinant says whether the replicator dynamics spiral in to a stable mix or out to the edges (Zeeman 1980). Also reported: the best-response path, and where the replicator dynamics of the full game end from 20 random starts (and whether any keep oscillating).
- **Observed rotation.** For every triple of types, how fast the composition of the living population (rebuilt from `births.csv` and `deaths.csv` every 50 ticks) turns around its mean, in turns per 1000 ticks. Noise and drift give 0 on average; a real cycle gives a consistent sign. A simulated rock-paper-scissors population with similar turnover rotates at about 0.1 (weak selection) to 0.3 (strong selection).

The figure `cycles.svg` shows who beats whom in the reference condition, and the outcome of every pair in every condition. `--reference` works as in attrition.py.

## Neighbour lookups

`spatial.index` is `Grid` (default) or `BruteForce`; `spatial.cellSize` (75) only affects speed. Both give identical runs (tested), so `BruteForce` is there as a reference.

## Viewer

Open the project in Godot 4 (.NET), build, and press Play. It loads `experiments/configs/default.json` (change `ConfigPath` on the `Main` node to use another config).

| Key | Action |
|---|---|
| Space | Pause / resume |
| `.` | Step one tick (pauses) |
| `+` / `-` | Faster / slower |
| R / N | Reset with the same seed / next seed |
| Left click / Esc | Select an organism / deselect |
| V / P / G / H | Toggle sensing circles / food patches / graph / help |
| K | Toggle combat visuals: damage flashes, death markers, and with predation on, red chase lines (hunter to prey, lingering after an attack) and hunter outlines |
| Wheel, right or middle drag, WASD | Zoom, pan |
| F | Fit arena to window |
| C | With species on: colour by species (tag hue, the default) or by fight tendency |

With sex on, a pink line joins an organism that is ready to mate to the mate it is heading for, and the HUD shows sexual and fallback births and how many organisms are waiting for a mate.

Organisms are coloured blue to red by how likely they are to fight: hawkishness in matrix mode, P(hold) at the start of an even fight in physical mode. Expanding rings mark contests: in matrix mode orange Hawk-Hawk, yellow Hawk-Dove, cyan Dove-Dove; in physical mode a pulsing orange ring marks a food fight in progress, and when it ends orange means someone died, yellow one left, cyan both left. An organism that takes damage flashes white with a red rim. Every death leaves an X for about a second: red = eaten by a hunter, red inside a ring = hunter killed by its prey, orange = food fight, small grey = starvation. The selected organism shows its sensing radius, its eat radius, and a line to its target food (or prey).

## Configs

Any key left out of a config JSON keeps its default from `SimConfig.cs`, including keys inside nested sections. Unknown keys are an error, so typos fail loudly.

Notable knobs beyond the decisions doc:

- World scale: the built-in defaults are a 2000×2000 arena with 32 patches and `food.spawnRate` 6 (4× the original 1000×1000 area and food, same density), and 200 starting organisms (originally 100). default.json lowers `food.spawnRate` to 3 because depletion and digestion are on.
- `food.depletion`: patches yield `capacity` items, go dormant for `respawnDelay` ticks, then reappear somewhere random (`staggerStart` desynchronises them). On in default.json.
- `eating.digestTicks`: after eating, an organism ignores food for this many ticks (0 = off; 10 in default.json).
- `eating.envelopFraction`: how far an organism must cover food before eating it. 0 = touching, 0.5 = edge reaches the food's centre, 1 = fully enveloped (default).
- `eating.contestRange`, `eating.contestRequiresTarget`: who counts as "also at the food" when someone eats it.
- `aggression.enabled`: predation (on in default.json). The `aggression` gene sets how strongly an organism prefers hunting other organisms over food; attacked organisms fight back or flee using evolved `combatWeights`; a kill is worth `killEnergyMultiplier` food items. In the viewer, pure red is reserved for predation: a red line from hunter to prey (lingers through chases), red death markers, and a thin red outline on genomes with aggression >= 0.2.
- `contest.mode`: `physical` (default.json: multi-tick fights, evolved hold-or-leave weights, no payoff table) or `matrix` (textbook Hawk-Dove, for validation; the built-in default). Physical-mode tuning lives in `contest.physical` and the weight range in `genes.holdWeights`.
- `size.enabled`: evolvable body size (gene `genes.size`, 0.7–2, 1 = the standard organism; off by default, and runs with it off are bit-identical to before). Radius scales with size, so bigger bodies envelop food and reach prey from further; damage dealt is multiplied by (own size / opponent size)^`size.strengthExponent` (1); a kill is worth the prey's size times as much. Costs: baseline metabolism × size^`size.metabolicExponent` (0.75, Kleiber), movement cost × size, and reproduction threshold and cost × size. All of it lives in `src/Sim/Rules/BodySize.cs`.
- `diet.enabled`: evolvable diet (gene `genes.diet`, 0 = herbivore, 1 = carnivore; off by default, bit-identical when off). Energy from a food item is multiplied by (1 − diet)^`diet.shape` and energy from a kill by diet^`diet.shape` (shape 1 = linear trade-off; > 1 favours specialists). Lives in `src/Sim/Rules/Diet.cs`.
- `aggression.killValue`: `Fixed` (default: a kill is worth `killEnergyMultiplier` × food value × prey size) or `Prey` (energy-conserving: `killEnergyMultiplier`, an efficiency ≤ 1, × what the prey actually held, i.e. its energy when the attack began plus the reproduction cost of its body), so a well-fed or large prey is worth more but a kill never creates energy (a test checks this on every kill).
- `invasion.enabled`: invasion test (off by default, bit-identical when off). At `invasion.tick`, adds `invasion.fraction` × the population as invaders that copy random residents with only `invasion.genes` changed (gene names as in `births.csv`, e.g. `--set invasion.genes.h_owner=4`). Invaders and their descendants carry `lineage` 1 in `births.csv` and `organisms.csv`; `timeseries.csv` counts them in `invaders`. With no genes set, the invaders are a neutral control.
- `species.enabled`: tag-based species recognition (off by default, bit-identical when off; `species.json` turns it on). Every organism carries a heritable `tag` on the circle [0, 1) (mutation wraps round, `genes.tag.sigmaFraction` 0.005), a `tolerance` gene (0–0.5) and a `hunger` gene (0–1). A hunter will not pick as prey anyone whose tag is within its own tolerance of its tag (recognition is one-sided), unless it is starving: energy below hunger × its reproduction threshold. `species.founderSpecies` k > 0 starts founders on k evenly spaced tags (0 = random tags). Species are counted as tag clusters: sorted tags split where the gap exceeds `species.clusterGap` (0.03), and a cluster counts once it has `species.minSpeciesSize` (5) members. `timeseries.csv` adds `species_count`, tolerance and hunger, and `attacks_within_species` / `within_species_kills` (attacks on prey within the hunter's tolerance, i.e. recognised kin). Lives in `src/Sim/Rules/Species.cs`.
- `sex.enabled`: sexual reproduction (off by default, bit-identical when off; `sexual.json` turns it on). An organism at its reproduction threshold is ready to mate: it heads for the nearest ready organism it can see whose tag is within `sex.maxTagDistance` (0.05; with species off all tags are 0, so everyone is compatible), and two ready organisms within `sex.mateRange` (10) have one child. Each parent pays half its reproduction cost and gives the child a quarter of the rest, so two equal parents give exactly what a fission child gets. The child's genes are a uniform crossover of its parents' (each gene from either parent with probability 1/2), then mutated as usual. `sex.asexualFallbackTicks` > 0 lets an organism that has waited that long without a mate split asexually (0 = obligate sex). With sex on, an organism can store at most `sex.maxEnergyFactor` (1.5) × its reproduction threshold; surplus food is wasted (`energyWasted` in summary.json). Without it, organisms waiting for a mate pile up energy and a rich pair turns it into a burst of children. `births.csv` and `organisms.csv` add `mate_id` (the second parent); `timeseries.csv` adds `sexual_births`, `fallback_births` and `waiting_for_mate`. Lives in `src/Sim/Rules/Sex.cs`.
- `genes.<gene>.sigmaFraction`: optional per-gene mutation rate (fraction of the gene's range), overriding `mutation.sigmaFraction`.
- `genes.hawkishnessInit`: `Uniform`, `Fixed`, or `Binary` (pure strategies, with `initialHawkFraction`).
- `genes.<gene>.mutate`: turn mutation off per gene.
