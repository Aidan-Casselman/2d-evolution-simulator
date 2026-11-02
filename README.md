# 2D Evolution Simulator

Agent-based evolutionary simulation for COMP 5900/4900 (Multiagent Systems). Organisms forage in a wrapping 2D arena, contest food (Hawk-Dove emerges from V and C), reproduce asexually with mutation, and die by starvation or fights. Design and decisions: [docs/decisions.md](docs/decisions.md).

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

Options: `--seed N`, `--ticks N`, `--out DIR`, `--contest-log`, `--quiet`. Output goes to `results/<config name>/seed_<seed>/`:

- `timeseries.csv`: one row every `logging.interval` ticks (population, food, mean/sd of each gene, cumulative births and deaths by cause, contest counts)
- `contests.csv`: one row per contest (only with `logging.contestLog` or `--contest-log`)
- `config.original.json`, `config.resolved.json`: the exact config used, so the run can be regenerated
- `summary.json`: final numbers, plus the V/C ESS prediction

Validation run (pure Hawks and Doves, no mutation, compare final hawk fraction to V/C ≈ 0.667):

```
dotnet run --project src/Runner -c Release -- experiments/configs/validation_hawkdove.json
```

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
| Wheel, right or middle drag, WASD | Zoom, pan |
| F | Fit arena to window |

Organisms are coloured blue (dove) to red (hawk) by their hawkishness gene. Expanding rings mark contests: red Hawk-Hawk, orange Hawk-Dove, cyan Dove-Dove. The selected organism shows its sensing radius, its eat radius, and a line to its target food.

## Configs

Any key left out of a config JSON keeps its default from `SimConfig.cs`, including keys inside nested sections. Unknown keys are an error, so typos fail loudly.

Notable knobs beyond the decisions doc:

- `eating.envelopFraction`: how far an organism must cover food before eating it. 0 = touching, 0.5 = edge reaches the food's centre, 1 = fully enveloped (default).
- `eating.contestRange`, `eating.contestRequiresTarget`: who counts as "also at the food" when someone eats it.
- `genes.hawkishnessInit`: `Uniform`, `Fixed`, or `Binary` (pure strategies, with `initialHawkFraction`).
- `genes.<gene>.mutate`: turn mutation off per gene.
