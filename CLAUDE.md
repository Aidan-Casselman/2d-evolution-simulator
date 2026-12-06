# CLAUDE.md

The source of truth for this project is [docs/decisions.md](docs/decisions.md). Read it before making changes.

Key rules (section 1 of that file):

- Build everything with `dotnet build EvolutionSim.sln`.
- `src/Sim` is a plain `net10.0` library with no Godot references. Never add `using Godot;` there. The viewer references Sim, never the reverse.
- All tuning values live in `SimConfig` (`src/Sim/Config/SimConfig.cs`), loaded from JSON in `experiments/configs/`. No hard-coded parameters in sim logic.
- Deterministic: one seeded `SimRandom` per run (`World.Rng`), fixed timestep, seeded shuffle of processing order each tick. Every random draw goes through `World.Rng`.
- Mechanics are toggles so ablations are possible.
- No Godot physics. Movement and overlap are custom code (`Spatial/Torus.cs`).
- Neighbour lookups go through `INeighbourIndex` only.
- Namespaces: `EvolutionSim.Sim.*` for the library, `EvolutionSim.Viewer` for Godot code.
- The Godot `.csproj` must keep the `Compile Remove` lines for `src/Sim`, `src/Runner`, and `tests`.
