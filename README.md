# 2D Evolution Simulator

Agent-based evolutionary simulation for COMP 4116/5900 (Multiagent Systems). Organisms forage in a wrapping 2D arena, contest food in physical fights whose game structure is measured rather than assumed (a textbook Hawk-Dove mode is kept for validation), reproduce asexually with mutation, and die by starvation or fights. Design and decisions: [docs/decisions.md](docs/decisions.md).

## Layout

| Path | What |
|---|---|
| `src/Sim/` | Simulation library (`net8.0`, no Godot). `Config/`, `Core/` (World, Organism, Genome, Step loop), `Rules/`, `Strategies/`, `Spatial/`, `Logging/` |
| `src/Runner/` | Headless console app: config in, CSVs out |
| `src/Viewer/` | Godot scripts that draw sim state |
| `scenes/main.tscn` | Main Godot scene (the viewer) |
| `tests/Sim.Tests/` | xunit tests for the Sim library |
| `experiments/configs/` | One JSON config per experiment |
| `results/` | Run output (gitignored) |

## Build

```
dotnet build EvolutionSim.sln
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
- `config.original.json`, `config.resolved.json`: the exact config used (overrides included), so the run can be regenerated
- `summary.json`: final numbers, plus the V/C ESS prediction

## Batch runs

[experiments/scripts/run_batch.py](experiments/scripts/run_batch.py) builds the Runner once, then runs every (condition, seed) in parallel. It uses only the Python standard library.

```
python experiments/scripts/run_batch.py experiments/configs/default.json --name scarcity_clumping --seeds 1-30 --sweep food.patchCount=0,8 --sweep food.spawnRate=1.0,1.5,2.0
```

- `--sweep key=v1,v2,...` (repeatable): every combination becomes a condition. `--set key=value` applies to all runs.
- Output: `results/<name>/<condition>/seed_<n>/`, plus `batch_summary.csv` (one row per run, every `summary.json` field and the sweep values) and `batch.json` (command, git commit, seeds, conditions).
- Re-running the same command skips runs that already have a `summary.json`, so an interrupted batch resumes. `--force` redoes them. `--jobs N` limits parallelism (default: all cores).

Validation (pure Hawks and Doves, no mutation; compare the hawk share to V/C ≈ 0.667):

```
python experiments/scripts/run_batch.py experiments/configs/validation_hawkdove.json --name validation --seeds 1-20 --sweep food.patchCount=0,8
```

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
| K | Toggle combat visuals: damage flashes, and with predation on, red chase lines (hunter to prey, lingering after an attack), red X on kills and hunter outlines |
| Wheel, right or middle drag, WASD | Zoom, pan |
| F | Fit arena to window |

Organisms are coloured blue to red by how likely they are to fight: hawkishness in matrix mode, P(hold) at the start of an even fight in physical mode. Expanding rings mark contests: in matrix mode red Hawk-Hawk, orange Hawk-Dove, cyan Dove-Dove; in physical mode a pulsing ring marks a fight in progress, and when it ends red means someone died, orange one left, cyan both left. The selected organism shows its sensing radius, its eat radius, and a line to its target food.

## Configs

Any key left out of a config JSON keeps its default from `SimConfig.cs`, including keys inside nested sections. Unknown keys are an error, so typos fail loudly.

Notable knobs beyond the decisions doc:

- `eating.envelopFraction`: how far an organism must cover food before eating it. 0 = touching, 0.5 = edge reaches the food's centre, 1 = fully enveloped (default).
- `eating.contestRange`, `eating.contestRequiresTarget`: who counts as "also at the food" when someone eats it.
- `aggression.enabled`: predation (on in default.json). The `aggression` gene sets how strongly an organism prefers hunting other organisms over food; attacked organisms fight back or flee using evolved `combatWeights`; a kill is worth `killEnergyMultiplier` food items. In the viewer, pure red is reserved for predation: a red line from hunter to prey (lingers through chases), a red X where a kill happened, and a thin red outline on genomes with aggression >= 0.2. Any organism that takes damage flashes. Food fights are orange.
- `contest.mode`: `physical` (default.json: multi-tick fights, evolved hold-or-leave weights, no payoff table) or `matrix` (textbook Hawk-Dove, for validation; the built-in default). Physical-mode tuning lives in `contest.physical` and the weight range in `genes.holdWeights`.
- `genes.hawkishnessInit`: `Uniform`, `Fixed`, or `Binary` (pure strategies, with `initialHawkFraction`).
- `genes.<gene>.mutate`: turn mutation off per gene.
