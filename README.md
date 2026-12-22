# 2D Evolution Simulator

This project is an agent-based simulation of evolution. We made it for COMP 4116/5900 (Multiagent Systems) at Carleton University.

Organisms live in a 2D arena with edges that wrap. They find food, fight for food, hunt other organisms, and reproduce with mutation. Their bodies and their decision rules evolve.

The physical fight mode has no payoff table. The analysis scripts measure the game that the organisms play. A second mode uses the textbook Hawk-Dove game. Use that mode only to validate the simulation.

The references are in [docs/citations.md](docs/citations.md).

## Contents

- [How the model works](#how-the-model-works)
- [Main results](#main-results)
- [Requirements](#requirements)
- [Project layout](#project-layout)
- [Build and test](#build-and-test)
- [Do one run](#do-one-run)
- [Do a batch of runs](#do-a-batch-of-runs)
- [Experiments](#experiments)
- [Analysis scripts](#analysis-scripts)
- [Make the paper results again](#make-the-paper-results-again)
- [Share the results](#share-the-results)
- [Viewer](#viewer)
- [Configuration](#configuration)

## How the model works

**World.** The standard arena is 2000 × 2000 units. Food grows in patches. A patch becomes empty, then a new patch appears at a different position.

**Organisms.** Each organism has energy. It uses energy to live, to move and to sense. It dies when its energy is 0. When it has sufficient energy, it makes a child. The child gets the genes of its parent with small random changes.

**Genes.** The genes set the speed, the sensing distance, the body size, the diet and the aggression. They also set the weights of the decision rules.

**Food fights.** The first organism at a food item is the owner. The second organism is the intruder. In each tick, each organism holds or leaves. If the two organisms hold, they damage each other. If one organism leaves, the other organism eats.

**Predation.** An organism can hunt other organisms. The prey fights or flees. The hunter eats the prey if it kills the prey.

**Measurement.** The model does not contain a payoff table for these fights. The analysis finds the strategy of each organism from its genes. Then it calculates the mean payoff of each pair of strategies from the logs. These payoffs show which game the organisms play.

## Main results

| Experiment | Result |
|---|---|
| E1 | The Hawk share goes to 0.64 to 0.69. The theory predicts 0.667. |
| E2 | Evolving movement, patch depletion and digestion have almost no effect when mutation is low. |
| E3 | Predation increases the mean body size from 0.88 to 1.39. Large organisms are more aggressive. |
| E4 | The food layout changes the game, but the food rate does not. Uniform food gives a prisoner's dilemma. Eight rich patches give Hawk-Dove. |
| E5 | No carnivores evolve in the original world. |
| E6 | Doves cannot invade. Hawks do worse than a neutral group. Bourgeois invaders are not different from a neutral group. |
| E7 | Species usually do not live together. Two or more species stay in 13 of 30 runs. |
| E8 | Sexual reproduction decreases the mean aggression from 0.155 to 0.059. |
| E9 | No recognition rule is clearly better than the rule of the residents. |
| E10 | Ambush and hunting skill are not sufficient. Carnivores stay at 1% or less when kills do not create energy. |
| E11 | Without an owner advantage, owners win in 15 runs and intruders win in 14 runs. With two times the damage, owners win in all 30 runs. |
| E12 | Closed walls let the two halves have different conventions. Movement through gaps makes the halves more similar. |
| E13 | Carnivores survive in 22 of 30 runs with realistic food, and in 30 of 30 runs with large plants. Hunters are there from the start. |
| E14 | Islands that are far apart lose their carnivores more frequently. Large islands that are far apart become almost independent. |
| E15 | Abundant food decreases fights and increases the number of Doves. Doves do not replace the other strategies. |
| E16 | With large plants, carnivores increase with their prey, up to 21% of the population. With grass, their number decreases when the energy supply is highest. |
| S1 | The game in food fights is near the limit between a prisoner's dilemma and Hawk-Dove. |
| S2, S3 | The results for body size and diet stay almost the same when the parameters change. |

E13 to E16 are exploratory. We selected their conditions after we saw earlier results.

## Requirements

| Tool | Necessary for |
|---|---|
| .NET 10 SDK | The simulation, the Runner and the C# tests |
| Python 3.9 or later | The batch scripts and the analysis scripts |
| Godot 4.7 (.NET version) | The viewer only |
| matplotlib | `analysis/paper_figures.py` only |

All other Python scripts use only the standard library. On Windows, use `py` if the `python` command does not start Python.

## Project layout

| Path | Contents |
|---|---|
| `src/Sim/` | The simulation library. It has no Godot references. |
| `src/Runner/` | The console program. It reads a configuration file and writes the results. |
| `src/Viewer/` | The Godot scripts that show the simulation |
| `scenes/main.tscn` | The main Godot scene |
| `tests/Sim.Tests/` | The C# tests (xUnit) |
| `tests/analysis/` | The tests for the analysis scripts |
| `experiments/configs/` | The JSON configuration files |
| `experiments/scripts/` | The scripts that do batches of runs and make summaries |
| `analysis/` | The analysis scripts |
| `docs/` | The reference list |
| `results/` | The output of the runs. Git ignores this folder. |

## Build and test

Do all commands from the root folder of the repository.

1. Build the solution:

   ```
   dotnet build EvolutionSim.sln
   ```

2. Do the C# tests:

   ```
   dotnet test EvolutionSim.sln
   ```

3. Do the tests for the analysis scripts:

   ```
   python -m unittest discover -s tests/analysis
   ```

## Do one run

```
dotnet run --project src/Runner -c Release -- experiments/configs/default.json
```

| Option | Function |
|---|---|
| `--seed N` | Sets the random seed. |
| `--ticks N` | Sets the length of the run. |
| `--out DIR` | Sets the output folder. |
| `--set section.key=value` | Changes one configuration value. You can use this option many times. |
| `--contest-log` | Writes `contests.csv`. |
| `--quiet` | Shows less text on the console. |

Each run is deterministic. The same configuration and the same seed always give the same result.

The default output folder is `results/<config name>/seed_<seed>/`. The Runner writes these files:

| File | Contents |
|---|---|
| `summary.json` | The final values and the totals for the run |
| `timeseries.csv` | One row for each `logging.interval` ticks: population, food, gene means, births, deaths and contests |
| `patches.csv` | The same type of data for each food patch. Patch `-1` is the area outside all patches. |
| `organisms.csv` | All living organisms, at each `logging.snapshotInterval` ticks |
| `births.csv` | One row for each new organism, with its parent and its genes |
| `deaths.csv` | One row for each death, with the cause, the age and the number of children |
| `contests.csv` | One row for each contest or attack. The contest log must be on. |
| `config.original.json` | The configuration file that you gave |
| `config.resolved.json` | The full configuration, with all changes. Use it to do the same run again. |

`killed_deaths` is the sum of three causes: `food_fight_deaths`, `predated_deaths` and `killed_by_prey_deaths`. `starvation_deaths` is a different count. `summary.json` gives background deaths as `backgroundDeaths`.

## Do a batch of runs

[run_batch.py](experiments/scripts/run_batch.py) builds the Runner one time. Then it does the runs in parallel.

```
python experiments/scripts/run_batch.py experiments/configs/default.json --name scarcity_clumping --seeds 1-30 --sweep food.patchCount=0,32 --sweep food.spawnRate=2,3,4
```

| Option | Function |
|---|---|
| `--name NAME` | Writes the output to `results/NAME/`. |
| `--out DIR` | Writes the output to a different folder. |
| `--seeds 1-30` | Sets the seeds. Each condition uses all the seeds. |
| `--sweep key=v1,v2` | Makes one condition for each value. Two sweeps make all combinations. |
| `--variant label:key=value,key=value` | Makes one condition with a name. |
| `--set key=value` | Changes one value in all conditions. |
| `--contest-log` | Writes `contests.csv` for each run. |
| `--jobs N` | Sets the number of parallel runs. The default is the number of CPU cores. |
| `--force` | Does completed runs again. |
| `--no-build` | Does not build the Runner. |
| `--no-gzip` | Does not compress the large logs. |
| `--configuration Debug` | Uses the Debug build. |

The output folder contains these items:

- `batch.json`: the command, the Git commit, the seeds and the conditions.
- `batch_summary.csv`: one row for each run.
- `<condition>/seed_<n>/`: the output of each run.

If a batch stops before the end, use the same command again. The script ignores the runs that are complete.

Windows Smart App Control can block a new Release build. If this occurs, add `--configuration Debug`. The Debug build is slower, but its results are the same.

### Validate the simulation

This batch compares the share of Hawks with the theoretical value V/C = 0.667:

```
python experiments/scripts/run_batch.py experiments/configs/validation_hawkdove.json --name validation --seeds 1-20 --sweep food.patchCount=0,32
```

## Experiments

Each condition has 30 seeds. Refer to [Main results](#main-results) for the results.

### Experiments E1 to E9 and S1 to S3

[run_experiments.py](experiments/scripts/run_experiments.py) does these experiments and analyzes them:

```
python experiments/scripts/run_experiments.py
```

To do only some experiments, give their names:

```
python experiments/scripts/run_experiments.py E2 E3 --seeds 1-5 --out results/quick
```

| Name | Question | Configuration | Conditions |
|---|---|---|---|
| E1 | Does the Hawk share go to V/C? | `validation_hawkdove.json` | Uniform food or 32 patches, with 10, 50 or 90% Hawks at the start |
| E2 | Which mechanism changes the Hawk share? | `ablation_matrix.json` | Baseline, evolving speed and sensing, patch depletion, digestion pause, all three |
| E2b | The same question, with 1% mutation | `ablation_matrix.json` | The same as E2. All founders start at V/C. |
| E2c | The same question, with 1% mutation for hawkishness only | `ablation_matrix.json` | The same as E2b. Speed and sensing keep 5% mutation. |
| E3 | What do predation and body size change? | `full.json` | Food fights only, then predation, then body size, then both |
| E4 | Which environment gives which game? | `full.json` | Food rate 1.5, 3 or 4.5, with uniform food, 8 patches or 32 patches |
| E5 | Do carnivores evolve? | `full.json` with diet | Herbivore founders, generalist founders, a convex trade-off, no body size |
| E5b | Do carnivores evolve if a kill does not create energy? | `full.json` with diet | Meat efficiency 0.5, 0.8 or 1, with herbivore or generalist founders |
| E6 | Can a rare strategy invade? | `full.json` with invasion | 5% invaders at tick 10,000: neutral, Hawk, Dove, Bourgeois, carnivore |
| E7 | Can species live together? | `species.json` | Species off, on, strict, one founder species, and the diet world |
| E8 | What does sexual reproduction change? | `sexual.json` | Asexual, sexual, facultative, one founder species, open mating, and no species |
| E9 | Can a different recognition rule invade? | `species.json` with invasion | Invaders with different tolerance, hunger, size and aggression |
| S1 | Is the game the same with different parameters? | `full.json`, food fights only | One parameter at a time, at half and at two times its default |
| S2 | Is the result for body size the same? | `full.json` | The same as S1, with the predation and size parameters |
| S3 | Is the result for diet the same? | `full.json` with diet | The same as S1, with the predation, size and diet parameters |

### Experiments E10 to E16

We added these experiments after the presentation. `run_experiments.py` does not include them. Use `run_batch.py`, then use the analysis script in the table.

| Name | Question | Configuration | Seeds | Analysis script |
|---|---|---|---|---|
| E10, E10b, E10c | Which advantages help predators? | `full.json` with diet | 1-30 | `viability.py` |
| E11 | Does an owner advantage select the convention? | `full.json`, food fights only | 1-30 | `attrition.py` |
| E12 | Do walls keep conventions apart? | `walls.json` | 1-30 | `walls.py` |
| E13, E13b | Do carnivores survive with realistic food? | `realistic.json` | 301-330, 401-430 | `realistic.py` |
| E14 | What do food islands change? | `islands.json` | 601-630 | `islands.py` |
| E15 | Does abundant food help Doves? | `full.json` | 1-30 | `egta.py`, `gamemap.py` |
| E16 | Does the energy supply limit predators? | `realistic.json` | 501-530 | `capacity.py` |

The full commands are in [experiments/commands.md](experiments/commands.md).

## Analysis scripts

Give each script the path of a batch folder. For example:

```
python analysis/egta.py results/final/E4_environment
```

The first lines of each script give its method, its options and its output.

| Script | Function |
|---|---|
| `egta.py` | Measures the payoffs between the strategy types and identifies the game. |
| `gamemap.py` | Shows the game for each environment. Use `egta.py` and `summarize_batch.py` first. |
| `attrition.py` | Compares the food fights with the theory of the war of attrition. It also finds the ownership convention of each run. |
| `cycles.py` | Looks for rock-paper-scissors cycles between the strategies. |
| `invasion.py` | Shows if a rare strategy spreads, stays or dies out. |
| `invasion_conventions.py` | Shows if the convention of the residents changes the result of an invasion. |
| `niche.py` | Looks for different roles, such as hunters, grazers and carnivores. |
| `species.py` | Shows how many species live together and how different they are. |
| `sensitivity.py` | Shows if each conclusion stays the same when a parameter changes. |
| `viability.py` | Shows which factors help carnivores (E10). |
| `walls.py` | Compares the conventions in the two halves of the arena (E12). |
| `realistic.py` | Shows if carnivores survive and how each diet group lives (E13). |
| `islands.py` | Compares the islands and counts local extinctions (E14). |
| `capacity.py` | Compares the number of carnivores with the energy supply (E16). |
| `figures.py` | Draws the figures for E1 to E6 as SVG files. |
| `paper_figures.py` | Draws the figures for the paper as PDF and PNG files. |

`experiments/scripts/summarize_batch.py` writes the mean of each trait and the causes of death for each condition. It also writes `condition_summary.csv`.

These scripts read the contest log: `egta.py`, `gamemap.py`, `attrition.py`, `cycles.py`, `invasion_conventions.py`, `walls.py` and `islands.py`. The contest log is off in `default.json` and `uniform_food.json`. Use `--contest-log` with these two files.

### Strategy types

`egta.py` finds the type of each organism from its genes. It uses the probability that the organism holds in an even fight.

| Type | Behavior |
|---|---|
| Hawk | Holds as the owner and as the intruder |
| Dove | Leaves as the owner and as the intruder |
| Bourgeois | Holds only as the owner |
| Anti-Bourgeois | Holds only as the intruder |

## Make the paper results again

1. Do E1 to E9 and S1 to S3. This command also analyzes them:

   ```
   python experiments/scripts/run_experiments.py
   ```

2. Do E10 to E16 with the commands in [experiments/commands.md](experiments/commands.md). Each command has its analysis script. For E15, also use the two commands for the game map.

3. Install matplotlib:

   ```
   python -m pip install matplotlib
   ```

4. Draw the charts:

   ```
   python analysis/paper_figures.py
   ```

The script writes the charts to `paper/figures/` as PDF and PNG files. If an analysis file is missing, the script does not draw that chart and shows a message.

It is not necessary to do all the experiments to draw the charts in the paper:

| Chart in the paper | Experiment | Script to use first |
|---|---|---|
| Validation | E1 | None |
| Owner advantage | E11 | `attrition.py` |
| Carrying capacity | E16 | `capacity.py` |
| Food islands | E14 | `islands.py` |
| Abundant food | E15 | `summarize_batch.py` |

The results of all experiments use more than 100 GB of disk space.

## Share the results

The full `results` folder is larger than 100 GB. [pack_results.py](experiments/scripts/pack_results.py) makes a small ZIP file without the large logs:

```
python experiments/scripts/pack_results.py
```

The ZIP file contains the summaries, the analysis output, and the configuration and time series of each run. These files are sufficient to draw all the figures for the paper.

The script reads `results/final` and `results/figures`. If some experiments are in a different folder, use `--folders` to add that folder.

To use the ZIP file, extract it in the root folder of the repository.

## Viewer

1. Open the project in Godot.
2. Build the project.
3. Start the project.
4. Select a configuration in the setup panel.

The viewer opens `experiments/configs/default.json` first. To change this file, set `ConfigPath` on the `Main` node.

| Control | Function |
|---|---|
| Space | Pauses the simulation or continues it. |
| `.` | Does one tick, then pauses. |
| `+` and `-` | Change the speed. |
| R | Starts again with the same seed. |
| N | Starts again with the next seed. |
| Left click | Selects an organism. |
| Esc | Clears the selection. |
| V | Shows or hides the sensing circles. |
| P | Shows or hides the food patches. |
| G | Shows or hides the graph. |
| K | Shows or hides the combat marks. |
| C | Changes the colors between species and fight behavior. Species must be on. |
| H | Shows or hides the help text. |
| O | Shows or hides all the text and panels. |
| F | Fits the arena in the window. |
| F11 | Changes between the window and the full screen. |
| Mouse wheel | Changes the zoom. |
| Right drag, middle drag, WASD or arrow keys | Move the view. |

### Colors and marks

Blue organisms usually leave a fight. Red organisms usually hold.

| Mark | Meaning |
|---|---|
| Orange ring that pulses | A food fight is in progress (physical mode). |
| Orange ring at the end of a fight | An organism died. |
| Yellow ring at the end of a fight | One organism left. |
| Cyan ring at the end of a fight | The two organisms left. |
| White flash with a red edge | The organism took damage. |
| Red line | A hunter follows or attacks its prey. |
| Thin red outline | The aggression gene is 0.2 or more. |
| Red X | A hunter ate the organism. |
| Red X in a ring | The prey killed the hunter. |
| Orange X | The organism died in a food fight. |
| Small gray X | The organism starved. |
| Pink line | The organism moves to a mate. |

In matrix mode, an orange ring is Hawk against Hawk. A yellow ring is Hawk against Dove. A cyan ring is Dove against Dove.

## Configuration

Each configuration file is a JSON file. If you do not give a key, the simulation uses the default value from [SimConfig.cs](src/Sim/Config/SimConfig.cs). An unknown key causes an error.

| File | World |
|---|---|
| `default.json` | Physical fights and predation, with standard bodies |
| `full.json` | Physical fights, predation and body size |
| `species.json` | `full.json` with species |
| `sexual.json` | `species.json` with sexual reproduction |
| `walls.json` | Food fights only, with walls |
| `realistic.json` | Realistic food, with 10% hunters at the start |
| `islands.json` | Food islands, with large plants and 10% hunters at the start |
| `uniform_food.json` | Uniform food |
| `validation_hawkdove.json` | The textbook game with fixed strategies |
| `ablation_matrix.json` | The textbook game with evolving hawkishness |

Most mechanisms are off by default. When a mechanism is off, it does not change the results of a run.

### Food and environment

| Key | Function |
|---|---|
| `food.spawnRate` | The number of new food items for each tick |
| `food.patchCount` | The number of food patches. The value 0 gives uniform food. |
| `food.depletion` | A patch stops after `capacity` items. It starts again at a random position after `respawnDelay` ticks. |
| `food.islands` | Puts all food on a grid of round islands. `grid` and `radius` set the layout. Depletion must be off. |
| `walls` | Puts vertical walls in the arena. `gaps` and `gapWidth` set the openings. The value 0 for `gaps` closes the walls. |

### Food fights and eating

| Key | Function |
|---|---|
| `contest.mode` | `Physical` uses fights with evolved decisions. `Matrix` uses the textbook Hawk-Dove game. |
| `contest.physical.ownerDamageFactor` | Multiplies the damage that the owner does. The value 1 gives no advantage. |
| `eating.envelopFraction` | How much of the food an organism must cover before it can eat |
| `eating.contestRange` | The distance from the food at which a second organism can start a contest |
| `eating.digestTicks` | The number of ticks for which an organism ignores food after a meal |
| `eating.plantTicksPerEnergy` | The added digestion time for each unit of plant energy |
| `eating.meatTicksPerEnergy` | The added digestion time for each unit of meat energy |
| `eating.restWhileDigesting` | An organism does not move while it digests. It does not pay the movement cost. |

### Predation and diet

| Key | Function |
|---|---|
| `aggression.enabled` | Lets organisms hunt other organisms. |
| `aggression.killValue` | Sets the energy from a kill. Refer to the table below. |
| `aggression.killEnergyMultiplier` | Multiplies the energy from a kill. |
| `aggression.ambushHits` | The number of hits before the prey can react |
| `aggression.oneShotSizeRatio` | A hunter kills immediately if it is this many times larger than its prey. |
| `diet.enabled` | Adds the diet gene. The value 0 is a herbivore and the value 1 is a carnivore. |
| `diet.shape` | The form of the trade-off between plants and meat. The value 1 is linear. |
| `diet.huntingBonus` | Increases the attack damage of organisms that eat meat. |
| `diet.minEfficiency` | An organism ignores food that it digests below this efficiency. |

| `killValue` | Energy from a kill |
|---|---|
| `Fixed` | A fixed value for each prey size. This mode can create energy. |
| `Prey` | The energy of the prey at the start of the attack, and the cost of its body |
| `Body` | The energy that stays in the prey, the energy that the attack removed, and the energy that its parent paid for its body. This mode cannot create energy. |

### Bodies and populations

| Key | Function |
|---|---|
| `size.enabled` | Adds the body size gene. A large body does more damage, but it uses more energy. |
| `organism.maxPopulation` | The maximum population. There are no births at this limit. |
| `organism.maxEnergyFactor` | The maximum stored energy, as a multiple of the reproduction threshold. The value 0 gives no limit. |
| `organism.backgroundMortality` | The probability of death for each tick, without a relation to food or fights |
| `founders` | Gives different genes to a fraction of the founders. |
| `invasion` | Adds invaders at a given tick. Without `genes`, the invaders are a neutral control. |
| `species.enabled` | Adds tags. A hunter does not hunt organisms with a similar tag, unless it starves. |
| `sex.enabled` | Two organisms with similar tags make one child. |

### Genes

| Key | Function |
|---|---|
| `genes.<gene>.mutate` | Sets mutation to on or off for one gene. |
| `genes.<gene>.sigmaFraction` | Sets the mutation size for one gene. |
| `mutation.sigmaFraction` | Sets the mutation size for all other genes. |
| `genes.hawkishnessInit` | Sets the first hawkishness values: `Uniform`, `Fixed` or `Binary`. |

### Neighbor search

`spatial.index` can be `Grid` or `BruteForce`. The two methods give the same results. `Grid` is the default and is faster with many organisms.
