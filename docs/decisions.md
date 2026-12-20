# Project Handoff: 2D Evolution Simulator

> Put this file at `docs/decisions.md` in the repo. It is the written source of truth for the project, so a fresh Claude Code session can pick up without the earlier chat. Sections 1-2 double as instructions for the coding assistant; you can also copy them into a root `CLAUDE.md`.

Last updated: 2026-12-06

---

## 1. Rules for the coding assistant

- Solution file: `EvolutionSim.sln`. Build everything with `dotnet build EvolutionSim.sln`.
- **`src/Sim` is a plain `net10.0` class library with NO Godot references.** It must never contain `using Godot;`. The Godot project (viewer) references it, never the other way around.
- All tuning values live in one `SimConfig` record loaded from JSON. Do not hard-code parameters in the sim logic.
- Everything is deterministic: one seeded RNG per run, fixed timestep, shuffled-but-seeded organism processing order. The same config and seed must reproduce the same run exactly.
- Build in thin vertical slices (section 9) and run each one before starting the next.
- Keep the sim headless-first. The Godot viewer is built last and only reads sim state.
- Mechanics are toggles (aggression, kin recognition, size effects, and so on) so ablation experiments are possible.
- Log everything needed for analysis from day one (section 8). Retrofitting logs is painful.
- Do not use Godot's physics engine. Movement and overlap checks are custom code.
- Namespaces: `EvolutionSim.Sim.*` for the library, `EvolutionSim.Viewer` for Godot code.

---

## 2. Project description

**Course:** COMP 4116/5900 Multiagent Systems, Carleton University, Fall 2026. The final project is 65% of the grade in total (proposal 5%, presentation 25%, paper 30%, peer feedback 5%). Done in a pair.

**Project type:** Application (MAS concepts applied to a domain), with some Development elements. Simulation-based.

**What we are building:** a 2D agent-based evolutionary simulation. Single-celled-organism-like agents move through a continuous, wrapping 2D arena (agar.io style), forage for food, contest food with each other, reproduce asexually with mutation, and die by starvation or by being killed. Organisms are identical in physics and metabolism and differ only in a heritable genome. Over generations, evolution acts on that genome.

**Why this fits MAS:** decentralized agents with partial observability (limited sensing radius), strategic interaction over contested resources, evolutionary game theory (Hawk-Dove, Maynard Smith), replicator dynamics, and possible extensions to kin selection, coalitions, and signalling.

**Core design idea:** we do not hard-code Hawk-Dove or any other game. Organisms interact physically (they fight over food tick by tick, take damage, and can walk away), and each one decides what to do with an evolved rule that reacts to what it can observe. Any game structure (Hawk-Dove, war of attrition, Bourgeois-style ownership, prisoner's dilemma, ...) has to be *measured* from logged outcomes with empirical game-theoretic analysis, not assumed.

Contests therefore have two modes, chosen per config with `contest.mode` (decided 2026-11-06):

| Mode | What it is | Used for |
|---|---|---|
| `physical` | Multi-tick fight with no payoff table. Each tick each organism holds or leaves using evolved, state-dependent weights. Whoever is still there eats. | All experiments (`default.json`) |
| `matrix` | Textbook Hawk-Dove: one coin flip per organism against its `hawkishness` gene, payoff looked up from Maynard Smith's matrix (V/2, V/0, V or −C). This *does* hard-code the game. | Validation and control only (`validation_hawkdove.json`) |

Why keep the matrix mode: theory gives an exact answer for it (Hawk share → V/C), so it proves that reproduction, mutation, selection and energy accounting work. It also gives the paper a baseline: "under the textbook rules our engine reproduces Maynard Smith; when contests become physical, the effective game becomes X under conditions Y". Earlier versions of this document claimed the matrix "emerges from contest rules"; that was not true of the code, since the contest rules were the matrix.

**Guiding research question (exploratory, per the prof's feedback):**
> What game-theoretic structures (Hawk-Dove, prisoner's dilemma, stag hunt, rock-paper-scissors cycles, etc.) emerge when organisms with evolvable behaviour and physical traits compete in a spatial resource world, and which environmental conditions (scarcity, clumping, density) determine which one appears?

**Prof's feedback (consultation, Fri Oct 23):**
- Approved the idea.
- We can make it as complicated as we want.
- Start with an MVP first.
- Physical traits (sensing, speed, size) and entirely different organism types (herbivore and carnivore) can evolve, as time allows.
- A strict research question is not required. It can emerge from the simulation ("this looks like Hawk-Dove / a prisoner's dilemma"). We still write a guiding question, because the rubric gives 30% to a well-defined question situated in MAS.

**Rubric weights for the paper:** Problem Context 30%, Quality of Research 50%, Clarity of Communication 20%. Research quality and analysis matter more than engine polish, so a clean engine with a sharp analysis beats a fancy engine with a thin one.

**Related work to cite:** Maynard Smith (evolutionary game theory, Hawk-Dove, ESS), Axelrod (1984, *The Evolution of Cooperation*, tournament methodology), Hamilton's rule (kin selection, if we get to kin recognition), WarAgent (arXiv 2311.17227, LLM-based war simulation; cited as related work, but we use classical agents for reproducibility and many-run statistics), and empirical game-theoretic analysis.

**How emergent results are made rigorous (empirical game-theoretic analysis):**
1. Identify strategy clusters that emerge (for example "contests food", "backs down", "preys on others").
2. Run controlled matchups and measure average payoff (energy gain or offspring) per pairing, which gives an empirical payoff matrix.
3. Classify its structure (Hawk-Dove, prisoner's dilemma, stag hunt, cycles).
4. Repeat across conditions (food scarcity, clumping, density) and report which structure appears where.

---

## 3. Team, tools, and environment

- Engine: **Godot 4, .NET build** (not the standard build), with C#. The Godot version is shown in Help → About.
- Editor: VS Code with the C# Dev Kit. External editor is set in Godot under Editor Settings → Dotnet → Editor.
- SDKs: .NET 10 and .NET 8 SDKs are installed. The solution targets `net10.0`; keep the .NET 8 SDK available until Godot editor tooling is verified with the updated target.
- Renderer: Compatibility or Forward+ (undecided). Our 2D viewer will not be affected much, and headless batch runs use no renderer at all. It can be switched later in Project Settings.
- Viewer drawing: one node drawing all organisms (a single `_Draw()` override on an arena node, or `MultiMeshInstance2D`), not one node per organism.
- Version control: Git, with the repo on GitHub (set up and pushed).
- Windows machine. Use the `_console` Godot executable for command-line runs if we ever launch Godot headless.
- Language choice reasoning: GDScript is much slower for hot loops. C# is far faster, and the sim core being plain C# makes it fast, testable, and portable. If profiling ever demands it, only the sim core would be ported to C++.
- Scale: thousands of runs is the target and is realistic. 100,000 runs is not needed. The Runner is a plain console app that calls the sim library directly, so batch runs skip Godot startup entirely.
- Analysis in Python or R (the partner owns experiment design and analysis). The split is: Aidan owns the simulator, and the partner owns experiments, analysis, and the metric list. Both agree early on the config schema and log format.

---

## 4. Build problems already solved (do not repeat)

1. `dotnet build` said "Specify a project or solution file": no `.csproj` existed yet.
2. The original project name `2d-evolution-simulator` starts with a digit and has hyphens, which is an invalid C# assembly name. Fix: set **Assembly Name** in Project Settings → Dotnet → Project (Advanced Settings on).
3. "Create C# solution" then failed with a missing `Microsoft.Build` assembly. Fix: install the **.NET 8 SDK** alongside the .NET 10 SDK, restart Godot.
4. The build then succeeded but the output was named `Evolution Simulator.dll` (a space in the name). **Rename the assembly, `.csproj`, and `.sln` to `EvolutionSim`** (one word, no spaces), then rebuild and confirm the output is `EvolutionSim.dll`.
5. Godot compiles every `.cs` file under the project folder. The Godot `.csproj` must exclude the other projects:
   ```xml
   <ItemGroup>
     <Compile Remove="src/Sim/**" />
     <Compile Remove="src/Runner/**" />
     <Compile Remove="tests/**" />
   </ItemGroup>
   ```
   Godot may regenerate parts of the `.csproj`, so re-check this line if builds start duplicating types.
6. Template files `NewScript.cs`, `NewScript.cs.uid`, `Node2d.cs`, `Node2d.cs.uid`, and `node_2d.tscn` should be deleted.
7. `.gitignore` must include `.godot/`, `.mono/`, `bin/`, `obj/`, `results/`, `*.tmp`.

---

## 5. Repository structure

Only the big split is fixed. Subfolders are created when code needs them and moved with `git mv` if needed.

```
2d-evolution-simulator/
├── EvolutionSim.sln
├── EvolutionSim.csproj        # Godot project (viewer only)
├── project.godot
├── src/
│   ├── Sim/                   # class library, net10.0, no Godot
│   ├── Runner/                # console app: reads config, runs sim, writes results
│   └── Viewer/                # Godot scripts that draw sim state
├── tests/
│   └── Sim.Tests/             # xunit, references src/Sim
├── scenes/
├── assets/
├── experiments/
│   ├── configs/               # one JSON per experiment
│   └── scripts/               # Python launcher for parallel runs
├── analysis/
├── docs/                      # this file, design notes, proposal
└── results/                   # gitignored run output
```

Suggested setup commands (PowerShell, from the repo root):

```powershell
dotnet new classlib -n Sim -o src/Sim -f net10.0
dotnet new console -n Runner -o src/Runner -f net10.0
dotnet new xunit -n Sim.Tests -o tests/Sim.Tests -f net10.0
dotnet add src/Runner reference src/Sim
dotnet add tests/Sim.Tests reference src/Sim
dotnet add EvolutionSim.csproj reference src/Sim/Sim.csproj
dotnet sln EvolutionSim.sln add src/Sim src/Runner tests/Sim.Tests
```

Suggested subfolders under `src/Sim/` as code appears: `Core/` (World, Organism, Genome, Step loop), `Rules/` (metabolism, encounters, reproduction, mutation), `Strategies/`, `Spatial/`, `Logging/`. Delete template files (`Class1.cs`, `UnitTest1.cs`) as you go. Add `.gitkeep` to folders that are empty but should be tracked.

---

## 6. Initial parameter values (MVP)

These are starting guesses and all live in `SimConfig` (JSON). Tuning is a number change, not a code change.

### World
| Parameter | Value |
|---|---|
| Arena | 2000 × 2000 units, wrapping edges (continuous float positions) |
| Time | Fixed timestep, 1 tick = 1 unit |
| Run length | 5,000 ticks |
| Food spawn rate | 6 items/tick (built-in default). `default.json` uses 3 since 2026-11-06 to keep the population around 300-400 with patch depletion and digestion on |
| Food layout | 32 fixed patches (Gaussian σ = 50). Patch count 0 means uniform spawning (for comparison) |
| Max food on map | 2,000 |
| Food value V | 20 energy |
| Starting population | 200 |
| Hard population cap | 4,000 (safety only, so a bug cannot freeze batch runs) |

Patchy food is deliberate: with uniform food, organisms can walk around each other and the Hawk-Dove dilemma never appears.

**Patch depletion** (added 2026-11-06, toggle `food.depletion.enabled`; on in `default.json`, off in the built-in defaults so validation keeps fixed patches). Each patch produces `food.depletion.capacity` items (default 200, initial food included), then goes dormant for `food.depletion.respawnDelay` ticks (default 300) and reappears at a new uniformly random position with full capacity. Food already on the ground stays. Each active patch produces `spawnRate / patchCount` per tick on average, so dormant patches reduce total food inflow (a real shortage) rather than handing their share to the active ones. `food.depletion.staggerStart` (default on) starts each patch with a random supply in [1, capacity] so patches do not all run out together. With depletion off, runs reproduce the fixed-patch results exactly (same RNG draws).

Changed 2026-11-06: the first version kept total inflow fixed and split it across active patches. That caused a feedback loop: patches started in sync, each exhaustion sped up the rest, all 32 died within ~200 ticks, and each respawned patch then got the full 6 food/tick (about 30× normal) and dumped its 200 food in ~33 ticks.

### Organism
- Body radius fixed at 5 (size evolution is a later extension).
- State: position, heading, energy, genome, age, id, parent id.
- Starting energy 50. Death at energy ≤ 0.
- All organisms share identical physics and metabolism. Only the genome differs.

### Genome (MVP, 4 genes)
| Gene | Range | Initial |
|---|---|---|
| Sensing radius | 20-150 | 60 |
| Speed (units/tick) | 0.5-4 | 2 |
| Food-escalation probability (hawkishness) | 0-1 | random uniform |
| Aggression (preference for hunting organisms over food; predation toggle) | 0-1 | 0 |
| Combat weights (predation only): bias, own energy, opponent energy, attacker, duration | each −4 to 4 | bias uniform random, others 0 |
| Hold weights (physical contests only): bias, own energy, opponent energy, owner, duration | each −4 to 4 | bias uniform random, others 0 |

Genes are continuous numbers (probabilities, not yes/no switches), so evolution is smooth. Clusters can be labelled "mostly Hawk" or "mostly Dove" during analysis. Hawkishness is only used in matrix mode and the hold weights only in physical mode; in the other mode they are neither drawn nor mutated, so matrix-mode runs are bit-for-bit identical to runs from before physical mode existed.

Mutation: at reproduction, each gene gets a Gaussian nudge with σ = 5% of its range, clamped to the range. Add a per-gene mutation probability later if needed.

### Energy rules (per tick)
- Baseline drain: 0.05
- Movement: 0.01 × speed² (0.04 at speed 2)
- Sensing: 0.0005 × radius (0.03 at radius 60)
- Total at the starting genome ≈ 0.12/tick
- Every useful trait must have a cost, otherwise evolution maxes it out.

### Reproduction (asexual fission)
- At energy ≥ 100: pay a cost of 10, split the remainder evenly. Parent and child each end at 45.
- The child spawns adjacent to the parent with a mutated copy of the genome (lineages are spatially clustered).
- The reproduction cost makes reproduction non-free, so energy is not created from nothing.
- The reproduction threshold is fixed for the MVP (evolving it is a possible later extension).

### Fitness and success measure
- Success is **reproduction**, not survival or amount eaten. A strategy is successful if its genome share grows in the population.
- There is no single "winner". We measure what the population evolves into (strategy and trait frequencies over time).
- Energy is a fuel tank, not strength, in the core model. Organisms do NOT get stronger by eating. "Energy grows size/strength" is a later toggle.

### Death causes (both logged separately)
1. **Starvation:** energy reaches 0 from metabolic drain.
2. **Killed:** energy reaches 0 because of a lost fight or an attack. A fight loss costs energy C and kills only if energy hits 0 (this keeps the Hawk-Dove baseline clean). No old-age rule.
The ratio of starvation deaths to killed deaths is a useful metric (scarcity-driven world vs. violent world).

---

## 7. Behaviour rules (MVP)

Each organism has three behaviours, mapped to the genome:
1. **Movement:** head toward the nearest visible food, otherwise wander (small random heading change per tick).
2. **Food contest:** escalate or back down when two organisms reach the same food (the Hawk-Dove decision).
3. **Predation** (`aggression.enabled`; on in `default.json` since 2026-11-10, off in the built-in defaults and for validation): hunt, attack, kill and eat another organism. See "Predation" below.

Details:
- **Eating requires enveloping the food** (changed 2026-11-02; was "claimed when within 8 units"). `eating.envelopFraction` sets how far the organism must cover the food: eat distance = body radius + food radius − 2 × food radius × fraction. 0 = bodies just touch (8 units), 0.5 = organism edge reaches the food's centre (5), 1 = food fully inside the organism (2, the default). Organisms stop on top of their target instead of overshooting.
- **Digestion pause** (added 2026-11-06, `eating.digestTicks`; 10 in `default.json`, 0 = off in the built-in defaults and validation). After gaining energy from food (eating alone, a Dove-Dove share, or winning a contest), an organism ignores food for that many ticks and wanders instead. It cannot eat or be drawn into a food contest while digesting. A contest loser does not digest. This is handling time: it caps intake at V / digestTicks per tick (2 energy/tick at the defaults), so one organism can no longer strip a patch, and later arrivals get a share.
- Because envelopment makes truly simultaneous arrival rare, a contest happens when one organism eats and another organism that is also heading for that food is within `eating.contestRange` (default 8, i.e. touching the food). `eating.contestRequiresTarget` can drop the "heading for it" condition.
- **Contest, matrix mode** (`contest.mode: "matrix"`; two organisms reach the same food in the same tick), with fight cost **C = 30**:
  - Each organism rolls against its escalation probability to be Hawk or Dove for that contest.
  - Dove vs. Dove: each gets V/2.
  - Hawk vs. Dove: Hawk gets V, Dove gets 0.
  - Hawk vs. Hawk: coin flip picks the winner (gets V), and the loser pays C.
  - A loser who drops to ≤ 0 dies (cause: "killed").
  - MVP resolves pairs only. A third arrival keeps looking.
- **Contest, physical mode** (`contest.mode: "physical"`, added 2026-11-06). Same trigger, but nobody eats yet. The organism that reached the food is the **owner**, the other the **intruder**. The food is reserved for the two of them. Each following tick, each one independently **holds** or **leaves**:
  - both hold: each loses `damagePerTick × (own energy / opponent energy)^energyStrength` (defaults 2 and 1, so a healthier organism hits harder). Anyone at ≤ 0 energy dies (cause "killed"); the survivor eats.
  - one leaves: the one still holding eats V; the leaver gets nothing and retreats (turns away, ignores food for `retreatTicks` = 5).
  - both leave: nobody eats; the food stays.
  - Fighters cannot move, eat elsewhere or reproduce, but still pay metabolism, so time spent fighting is a real cost. If one dies of anything else mid-fight, the other eats.
  - **Decision rule:** P(hold) = sigmoid(bias + w_own·e_self + w_opp·e_opp + w_owner·role + w_dur·t), with energies divided by the reproduction threshold, role = +1 owner / −1 intruder, t = fight length / 10. The five weights are genes. Founders start unconditional (random bias, other weights 0), i.e. the same mixed strategies as the matrix mode; any dependence on energy, ownership or time has to evolve. Named strategies are not in the code: "Hawk" is a high bias, "Bourgeois" would be a large positive owner weight, "assessor" a positive own-energy and negative opponent-energy weight.
  - **Logged payoff** per fight = energy change from start to end (food, damage, metabolism), or −start energy if it died. These are the entries of the empirical payoff matrix.
- **Predation** (added 2026-11-10, replaces the old coin-flip attack; independent of the contest mode):
  - **Who hunts:** the aggression gene a ∈ [0, 1] sets the preference between prey and food. An organism chases the nearest other organism in its sensing radius instead of the nearest food when `prey distance × (1 − a) < food distance × a` (with no food in sight, the sensing radius stands in for the food distance). So a = 0 never hunts, a = 0.5 goes for whichever is closer, a = 1 hunts anything in sight. No random draw. Direct kin (parent, children, siblings) are never hunted while `aggression.spareDirectKin` is on; this is a stand-in for the kin-recognition extension, without it a hunter's first victim is its own newborn. Organisms that are digesting, retreating, fleeing or already in a fight neither hunt nor get targeted mid-fight.
  - **Attack:** once the hunter is within `aggression.range` (10) of its prey, a fight with no food starts and both are locked in place. Each tick, each side decides with its evolved **combat weights** whether to fight: P(fight) = sigmoid(bias + w_own·e_self + w_opp·e_opp + w_attacker·role + w_dur·t), same layout as the hold rule, role = +1 attacker / −1 defender.
    - both fight: each loses `damagePerTick × (own energy / opponent energy)^energyStrength`; anyone at ≤ 0 dies.
    - defender flees, attacker fights: the defender takes one hit on the way out, then runs straight away from the attacker for `fleeTicks` (10) at its own speed, ignoring food. Whether it gets away is decided by the two speed genes; the attacker can re-attack after `attackCooldown` (5) if it is still in range.
    - attacker gives up: the attack ends with no damage.
  - **Eating the kill:** whoever kills the other, attacker or defender, gains `killEnergyMultiplier × V` (2 × 20 = 40) and digests. Death cause is "killed".
  - **Logged** per attack in the contest log (`kind` = `attack`, a = attacker, b = defender): fought / gave_up / fled, killer, duration, start energies, payoffs as full energy change, both aggression genes and both combat tendencies. The time series adds hunters, mean combat weights, and prey eaten / attacker eaten / escapes / abandoned.
  - Nothing says "predator" or "prey": hunting only spreads if it pays. With aggression off, runs are bit-identical to before predation existed (no extra genes drawn or mutated).
- **Processing order:** shuffle the organism order each tick using the seeded RNG, otherwise low-index organisms get a systematic advantage.
- **Neighbour queries:** hide them behind one interface, `GetNeighbours(position, radius)`. Start with brute force. Later swap in a spatial hash grid with identical results (add a test that both return the same answers).

**Validation target (matrix mode):** with V = 20 and C = 30 (C > V), the classic mixed-strategy ESS predicts a Hawk proportion of about V/C ≈ 0.67. Validation run: fixed Hawk/Dove mix, aggression OFF, no mutation on hawkishness, `contest.mode: "matrix"`. Compare the simulated equilibrium to V/C. This is the milestone that proves the sim is correct. Expect space, patches, and limited sensing to cause some deviation, and that deviation is itself a finding.

**Energy sanity check:** food inflow is 1.5 × 20 = 30 energy/tick. At about 0.12/tick per organism that supports about 250 organisms before reproduction overhead, so expect a steady population of roughly 150-300. If it is wrong, tune only the food spawn rate first: raise it if the population goes extinct early, lower it if the population explodes to the cap. The first goal is a population that stabilizes without crashing, before looking at any strategy result.

**Spatial hash grid (for later):** it does not restrict movement, because positions stay continuous floats. It is a lookup table that divides the arena into coarse cells (about the max sensing radius, with wraparound), so a neighbour query checks only the organism's own cell and the 8 around it, instead of all N organisms. Same results as brute force, just faster. Needed only when populations reach hundreds, and the max sensing radius must stay capped so cell size stays valid.

---

## 8. Logging and config interfaces

Agree on these with the partner before anyone writes code against them.

**Config:** one JSON file per experiment holding the seed and all parameters. The runner saves a copy of the config next to each run's output so every result can be regenerated.

**Per-run log (CSV):** one row every 10 ticks with:
- tick, population, food count
- mean and standard deviation of each gene
- cumulative births, starvation deaths, killed deaths

**Optional contest log** (behind a flag): one row per contest with tick, the two strategies, outcome, and payoffs. This is the raw material for the empirical payoff matrix. In physical mode there is one row per fight (`kind` = `fight`, a = owner, b = intruder) with `held`/`left` at the end, duration, both start energies and both organisms' fight tendency; the time series also logs the mean of each hold weight and owner/intruder/no-winner counts.

**Other metrics to support:** time to fixation or coexistence, extinction rate across runs, robustness to invasion (seed 5% of a new strategy and see if it spreads), mean fitness (offspring per organism or energy per contest).

**Rigor requirements:** many seeded runs per configuration, confidence intervals, metrics fixed before looking at results, and ablation runs (turn one mechanic on at a time). Finite populations drift, so use populations of a few hundred, a small ongoing mutation rate, and many runs.

---

## 9. Build order (thin vertical slices)

Run and verify each slice before starting the next. Until the viewer exists, drive the sim from the Runner or tests, with no Godot involved.

1. `SimConfig` (JSON), seeded RNG, `World`, `Organism`, `Genome`, and a fixed `Step()`. Food spawns, and organisms exist as plain data. Run from the Runner.
2. Movement toward nearest food, metabolism, starvation.
3. Eating (no conflict yet).
4. Reproduction with mutation.
5. Food contests (Hawk/Dove), fight costs, aggression behind a toggle.
6. Logging, plus the Runner: read a config, run headlessly, write a CSV.
7. **Validation run** against V/C (see section 7).
8. Spatial hash grid and a benchmark (200 organisms, a few thousand steps, headless) if brute force is too slow.
9. Godot viewer, built last on top of the same `Sim` library.

---

## 10. Planned extensions (after the MVP works and is validated)

Add in this order, each as a toggle, validating before enabling the next:
1. **Evolving physical traits** (speed, sensing, body size). Every trait needs a cost and a benefit. Size makes fights asymmetric and breaks the clean Hawk-Dove theory, so validate before turning it on.
2. **Diet as an evolvable trait** instead of hard-coded species: a continuous diet gene with a tradeoff (plant efficiency goes up as meat efficiency goes down), so herbivores and carnivores can emerge on their own. Hard-coded separate species is a last resort.
3. **Unprovoked aggression as predation:** DONE 2026-11-10 (section 7, "Predation"), with a fixed meal of 2 × V per kill rather than a fraction of the loser's energy. This is also what "cannibalism" is in this model, since everyone is the same species. Still open: a diet tradeoff (extension 2), so that being good at hunting costs something at eating plants.
4. **Kin recognition:** organisms refuse to attack others with a similar inherited "lineage tag" (not magical genome reading). Connects to kin selection (Hamilton's rule). Question: when does kin tolerance evolve, and does it stabilize populations against predation collapse?
   DONE 2026-12-02 as **tag-based species** (`species.enabled`, off by default and bit-identical when off; `src/Sim/Rules/Species.cs`), after Riolo, Cohen & Axelrod (2001). Reproduction is still asexual, so a "species" is a cluster of a heritable tag, not an interbreeding group (sexual reproduction is future work). Genes: `tag` on the circle [0, 1) (mutation wraps), `tolerance` (0-0.5) and `hunger` (0-1). A hunter skips prey whose tag is within its own tolerance (one-sided recognition) unless it is starving (energy < hunger x its reproduction threshold), so both how wide "my kind" is and when to break the rule evolve. Founders start on `founderSpecies` evenly spaced tags. Species are counted as tag clusters (gap > `clusterGap`, at least `minSpeciesSize` members). New RNG draws come after all existing ones, so runs with species off are unchanged (verified CSV by CSV on default, full, diet and invasion configs).
   **Sexual reproduction:** DONE 2026-12-06 (`sex.enabled`, off by default and bit-identical when off, checked CSV by CSV against stored full and species runs; `src/Sim/Rules/Sex.cs`). Hermaphroditic: any two ready organisms (at their reproduction threshold) can mate if their tags are within `sex.maxTagDistance` (0.05: reproductive isolation between species; with species off every tag is 0, so everyone is compatible). A ready organism heads for the nearest ready, compatible organism it sees, ahead of food and prey; within `sex.mateRange` (10) they have one child. Each parent pays half its reproduction cost and gives a quarter of the rest, so equal parents give exactly a fission child's energy and each parent pays half a fission per child: no built-in twofold cost of sex, the only extra cost is finding a mate. Genes: uniform crossover (each gene from either parent with probability 1/2, the tag too, so tags are never averaged), then the usual mutation. One mating per organism per tick. `sex.asexualFallbackTicks` > 0 makes sex facultative (fission after waiting that long). Energy storage is capped at `sex.maxEnergyFactor` (1.5) x the reproduction threshold, sex only; surplus food or meat is wasted (`energyWasted` in summary.json). Without the cap, organisms waiting for a mate kept eating (up to 27 x the threshold, 8% of organisms above 1.5 x) and a rich pair turned the stockpile into a burst of children in consecutive ticks (5% of children born already ready to mate); asexual organisms never exceed the threshold at the end of a tick, so they need no cap and their results are unchanged. Both parents count as direct kin; the invasion lineage follows the initiating parent.
5. **Human-controlled organism** in the Godot viewer (should be nearly free if all organisms act through a common interface). For demos only. Do NOT use human-play data in the paper, since it would likely need a research ethics board review.
6. Other possibilities: terrain, signalling, coalitions, an RL or LLM-driven agent as one more strategy.

Candidate headline experiments (pick 2-3 and fix them early): "Does a carnivore niche evolve, and under what food scarcity and clumping?", "Does evolving size shift the Hawk-Dove equilibrium?", "What game structure appears under different scarcity and clumping levels?"

Avoid scope creep: no physics-engine detail, no graphics polish before results, no extra death rules, no balancing for fun.

---

## 11. Deadlines

| Date | Milestone |
|---|---|
| Tue Nov 3 | Early proposal due (about two paragraphs, answering the template questions). Content: project type, topic and guiding question, resources, aspects and exploration plan, terminology and models |
| Tue Nov 10 | Firm proposal (optional, graded as the max of the two). Adds Introduction and Related Work paragraphs |
| ~Nov 6-10 (target) | MVP running and Hawk-Dove validation done |
| ~Nov 16 (target) | Evolving traits and diet working, first experiments running |
| Dec 8 | In-class presentation: research question, plan and progress, interim results, plus a demo. Spoken naturally, not read from a script |
| Dec 15 | Final paper (about 10 pages in Word, or AAMAS LaTeX format at 7 pages) plus code as a zip. Must describe changes made since the presentation and feedback incorporated |

Paper structure (recommended by the course): Introduction, Related Work, Background (MAS concepts in our own words), Model, Methodology (enough detail to replicate), Results, Discussion, Conclusion.

---

## 12. Current status

- Done: Godot .NET project created, VS Code integrated, .NET 8 SDK installed, `dotnet build` works, Git and GitHub set up and pushed (initial commit).
- Done (2026-11-02): solution structure (Sim, Runner, Sim.Tests, Godot viewer), and a first untested pass at slices 1-6 plus an early Godot viewer. The viewer was pulled forward from slice 9 on purpose: seeing the sim makes bugs visible that a log never shows. It still only reads sim state.
- Done (2026-11-06, Chenkai_Branch): arena 2000×2000, patch depletion, digestion pause, and physical contest mode (see sections 2 and 7). Matrix mode verified bit-identical to before.
- First physical-mode observation (3 seeds × 10,000 ticks, default.json, second half of each run; exploratory, not a result yet): fights last ~3 ticks, someone dies in 13-18% of them, the higher-energy side wins ~60%, and the mean hold probability rises from ~0.5 to 0.77-0.87. Own-energy weights went positive in all three seeds (fight when healthy). In two seeds the owner weight went negative and intruders won ~58% of fights with much better payoffs (+5 vs +0.3 to +1.0), the opposite of Bourgeois. Needs many seeds and an explanation before it goes in the paper (one candidate: the owner is whoever happened to be closest, which may correlate with something else).
- Done (2026-11-10, main): MVP finishing touches. Spatial hash grid (slice 8; bit-identical runs to brute force, ~1.5x faster near 700 organisms, which is not yet a bottleneck), per-patch logging (`patches.csv`), per-organism snapshots (`organisms.csv`), patch column in `contests.csv`, `--set` config overrides, and the Python batch launcher (`experiments/scripts/run_batch.py`).
- **Validation passed (slice 7, 2026-11-10).** Pure Hawks/Doves, all mutation off, 20 seeds per condition, 20,000 ticks, hawk share averaged over ticks 10k-20k: uniform food 0.665 ± 0.018, 8 patches 0.675 ± 0.020 (95% CI), vs V/C = 0.667. Starting from 10% or 90% hawks also converges to 0.66-0.71, so V/C is an attractor, not drift. Unlike Killingback & Doebeli (1996), space did not lower the hawk share here; patches are slightly (not significantly) higher. Worth discussing in the paper (continuous space with movement vs. a lattice).
- Agreed roadmap (2026-11-10): physical traits that change the game's parameters (V, C, win odds), each with a cost. Commit to body size (asymmetric contests), then diet (herbivore/carnivore, predation); armour and weapons optional. No free-form morphology or neural-network brains (not classifiable as strategies). Freeze features for the last two weeks before the paper.
- Done (2026-11-10, Chenkai_Branch): predation (section 7). First observation (3 seeds × 10,000 ticks, default.json, second half; exploratory): the population settles lower (~190 vs ~250 without predation), but aggression stays low (mean 0.06-0.08) because attacking does not pay on average: only 7-10% of attacks end with the prey eaten, 5-7% end with the *attacker* eaten, and the mean attacker payoff is slightly negative (−0.4 to −0.9 energy). The stronger side wins every fight to the death. Meanwhile the prey side responds: fight-back probability rises from ~0.5 to 0.7-0.8, speed from 2.0 to 2.9-3.4 and sensing from 60 to 94-118, far more than without predation. So a small minority of opportunistic hunters persists and drives an arms race in everyone else. Whether a real predator niche can evolve (higher kill reward? diet tradeoff? size?) is an open experiment.
- Merged (2026-11-13, merge-chenkai): Chenkai_Branch and main combined. Per-patch logging now follows patches as they deplete and respawn: a patch keeps its index, events are attributed to active patches at their current position only, and `patches.csv` gains `active`, `remaining`, physical-fight outcome and fight-tendency columns. `organisms.csv` gains hold/combat weights and fight/foraging state. The grid stays bit-identical to brute force with depletion, physical contests and predation all on (tested).
- Next: multi-seed physical and predation runs with the contest log (batch launcher), and an empirical payoff matrix from them. Then body size: physical mode already resolves fights from energy, so size should enter through damage and win odds there.
- Done (2026-11-29): birth/death logs (`births.csv`, `deaths.csv`), EGTA pipeline (`analysis/egta.py`, validated: recovers T=20, R=10, S=0, P=-5 and V/C on matrix data), evolvable body size (`size.enabled`, off by default, bit-identical when off), and the headline experiments (`experiments/scripts/run_experiments.py`, configs `full.json` and `ablation_matrix.json`).
- **Headline experiments, first full run (2026-11-29; 30 seeds per condition, 20,000 ticks, traits averaged over the second half, 95% CIs; outputs in `results/final/`):**
  - *E1 validation (H1):* pure hawks/doves converge to V/C: 0.643-0.688 across uniform/patchy food and 10/50/90% starts (e.g. 0.668 ± 0.008 with 32 patches, 50% start). Supported.
  - *E2 ablation (H2), matrix mode with a heritable hawkishness probability:* baseline 0.535 ± 0.016; + evolving speed and sensing 0.405 ± 0.022 (speed rises to 3.1); + patch depletion 0.488 ± 0.017; + digestion pause 0.608 ± 0.014; all three 0.548 ± 0.040. So evolving movement traits lower escalation (H2 supported) and a digestion pause raises it; in the full combination they roughly cancel. Caveat: the baseline is already below V/C because selection near a mixed ESS is weak and 5% mutation (clamped to [0, 1]) keeps the population spread out. Check runs: starting at 0.667 with 1% mutation stays at 0.661 ± 0.004; with 5% mutation it drifts to 0.601 ± 0.018. Compare E2 conditions against their own baseline, not against V/C. The EGTA's Hawk/Dove typing is not meaningful in this mode (types are probabilities, so "predicted" vs "observed" hawk shares there should not be reported).
  - *E2b, the same ablation with 1% mutation and every founder at V/C:* the hawk share stays at V/C in every condition (baseline 0.664 ± 0.003, + traits 0.663 ± 0.004, + depletion 0.663 ± 0.005, + digestion 0.667 ± 0.002, all 0.663 ± 0.004). So once the population sits at the ESS with little variation, depletion and the digestion pause do not move it: their E2 effects act through the mutation-maintained spread of strategies. The traits test is inconclusive here, because at 1% mutation speed and sensing barely evolve (speed 2.0 to 2.1 instead of 3.1). Cleanly testing H2 needs low mutation on hawkishness but normal mutation on speed and sensing (per-gene mutation rates, not yet supported).
  - *E2c, the clean H2 test (2026-11-29): hawkishness at 1% mutation starting at V/C, speed and sensing at 5% (per-gene mutation rates, `genes.<gene>.sigmaFraction`):* evolving movement barely moves escalation: baseline 0.664 ± 0.003, + traits 0.656 ± 0.007 (speed rises to 2.9, sensing to 84), all mechanisms 0.664 ± 0.007; depletion and digestion have no effect. So with a population near the ESS, evolving movement lowers the hawk share by at most ~0.01. H2 in its strong form is **not supported**: the large drops in E2 come from evolving movement acting on a population kept polymorphic by mutation, not from movement alone.
  - *E3 ladder (H4):* body size shrinks without predation (0.877 ± 0.020) and grows with it (1.386 ± 0.075). With size + predation, size and aggression are positively correlated within populations (+0.42 ± 0.07, positive in 29/30 seeds; -0.08 without predation): the larger organisms are the hunters, so a predator niche begins to emerge only once an asymmetry exists. Supported. Pressing an attack on a fleeing prey pays 2.7 ± 0.4 with size against 1.0 ± 0.1 without.
  - *E3/E4 game structure:* physical food fights are a prisoner's dilemma without predation (T=15.2 > R=3.9 > P=1.2 > S=0.4, unambiguous) and shift towards Hawk-Dove once predation and size are on (P falls below S, often within CI). The attack game is an anti-coordination game in nearly every condition (pure equilibria Press/Flee and Quit/FightBack).
  - *E4 environment (H3):* clumping matters more than scarcity. With 8 large patches, escalation is lowest (P(hold) 0.60-0.67, high variance), bodies are biggest (up to 1.58 ± 0.07) and the size-aggression link is weakest (+0.15 to +0.17); uniform food gives the strongest link (+0.65) and the most predation deaths (up to 51%). H3 (escalation rises with scarcity/clumping) is not supported in this form.
- Done (2026-11-29): per-gene mutation rates and an evolvable diet (`diet.enabled`, gene `genes.diet`: energy from food x (1-d)^shape, from a kill x d^shape; off by default, bit-identical when off), `analysis/niche.py` (diet specialisation and trait correlations), experiments E2c and E5.
- **E5 diet (H4; 30 seeds, 20,000 ticks, full model + diet):** no carnivore niche evolves. Mean diet ends at 0.04-0.08 whether founders start as herbivores (0.060 ± 0.002) or generalists at 0.5 (0.074 ± 0.006, collapsing back towards plants), with a convex trade-off (0.041 ± 0.001) and without body size (0.057 ± 0.003). Carnivores (d > 0.8) are absent in every condition. With diet on, aggression falls to 0.05, predation deaths halve (16% against 35% in E3 full), and the size-aggression link of E3 disappears (+0.06 against +0.42). Interpretation: once a hunter must give up plant efficiency to profit from meat, killing no longer pays: kills are rare (about 900 per run against ~13,000 food contests) and worth a fixed 2V. A plausible follow-up is to make a kill worth the prey's own energy, or to sweep `aggression.killEnergyMultiplier`, to find where a predator niche becomes viable.
- **E5b (2026-11-29), kill worth the prey (`aggression.killValue=Prey`: multiplier x (prey energy at attack start + body value, threshold x size / 2)):** at multiplier 1 nothing changes (diet 0.06-0.08, no carnivores). At multiplier 2 from generalist founders, and at 4 from either start, carnivores take over (diet 0.77-0.90, 67-85% carnivores, size 1.7-1.9, aggression 0.33-0.41) and the population runs to the 4000 safety cap. **These runs are not valid ecology:** the body value was never paid in energy (reproduction only costs 10), so every kill creates energy, and with multiplier >= 2 a kill returns more than the prey ever held. A population of carnivores eating each other then grows without food. Fix before using: make Prey mode energy-conserving (meat = efficiency <= 1 x what the prey actually held, with body value equal to the reproduction cost that was really paid), and add a test that total energy never rises except through food.
- **E5b rerun with an energy-conserving kill value (2026-11-29; `E5b_diet_conserving`):** meat = efficiency (0.5 / 0.8 / 1) x what the prey actually held (energy at attack start + reproduction cost of its body). A per-kill test now checks a hunter never gains more than its prey held (it fails on the earlier flawed rule). Result: **no carnivore niche at any efficiency or start** (diet 0.06-0.08, carnivores 0%, aggression ~0.05, populations ~190, normal). So H4's negative result is robust: with a diet trade-off and energy conservation, predation is not a viable specialisation in this model; the earlier carnivore takeover (`E5b_diet_prey_value`, invalid, can be deleted) came entirely from created energy. Without a diet trade-off (E3), hunters do become a distinct large kind of organism, so what blocks a predator niche is giving up plants, not hunting itself.
- **E6 invasion tests (2026-11-29; an addition, no earlier result changes; `invasion.enabled` off by default and bit-identical when off):** at tick 10,000, 5% invaders copy random residents with only the tested genes changed; neutral controls give the drift baseline (30 seeds each; end share at tick 20,000, difference from the neutral control with 95% CI).
  - *Physical world (no predation, no size):* neutral 3.8% ± 2.6 at the end (persists in 33% of runs). Pure Dove invaders are excluded every time (0% end, 0/30 persist; -3.8 points vs neutral). Pure Hawk invaders do worse than neutral (0.5%, -3.3 ± 2.7 points): the resident population already escalates (P(hold) ~0.79), so a fully committed hawk pays more in fights than it gains. Bourgeois invaders hold their ground (5.3% ± 4.6, persist in 30%), indistinguishable from neutral (+1.5 ± 5.3): residents cannot push Bourgeois out, consistent with the EGTA finding that Bourgeois is close to an ESS, but it does not take over either.
  - *Diet world (diet on, energy-conserving kills):* carnivore invaders (diet 1, aggression 0.8, size 1.8) collapse within 1,000 ticks (0.1% at +1000, 0/30 persist; -5.0 points vs neutral). Confirms E5/E5b directly: carnivory cannot establish even when seeded.
  - *Follow-up (2026-12-07; `analysis/invasion_conventions.py`, no new runs): does Bourgeois invader success depend on the residents' convention?* The attrition analysis suggested Bourgeois invaders look neutral because about half the resident populations are anti-Bourgeois. Residents' convention was read from fights in ticks 5,000-9,999 (identical across conditions on a seed): 7 Bourgeois, 15 none, 8 anti-Bourgeois (a weaker split than S1's 15/14/1, because the window is earlier and shorter). Each invasion is compared with the neutral control on the same seed. Bourgeois invaders vs neutral: +5.0 ± 17.3 points among Bourgeois residents, +0.7 ± 4.1 among none, -0.2 ± 1.2 among anti-Bourgeois; r(owner share, difference) = 0.01. **Not supported, and not ruled out:** in 19/30 seeds both lineages die out (difference 0), and the two big Bourgeois wins (+53, +12 points) and two of the three big losses (-15, -16) are all among owner-favouring residents, so the test is dominated by drift. Note also that Hawk and Dove invaders do much worse than neutral among Bourgeois residents (-12.8 ± 7.5 and -13.2 ± 7.5) but not elsewhere; this mostly reflects the neutral lineage happening to do well on those 7 seeds, so read it as noise until a larger test confirms it. Do not claim the convention explanation in the paper; say E6 cannot distinguish it.
- **E4 game-type map (2026-12-06; `analysis/gamemap.py` on a rerun of E4, 30 seeds x 9 conditions, full model; the rerun reproduces the E4 numbers above, e.g. P(hold) 0.60-0.67 with 8 patches).** Answers the second half of the research question (which conditions determine which game). Prisoner's dilemma vs Hawk-Dove hinges on P (Hawk vs Hawk) against S (Dove vs Hawk), so runs are also pooled per food layout and per food rate (per-run P - S, mean ± 95% CI).
  - *Clumping decides the game; scarcity does not.* Uniform food is a prisoner's dilemma at every food rate (3/3 cells; pooled P - S = +0.48 ± 0.46, positive in 63/89 runs). Patchy food is Hawk-Dove at every food rate (6/6 cells): clearly with 8 large patches (P - S = -3.12 ± 1.34), only as a tendency with 32 small patches (-0.53 ± 0.62, CI includes 0). Pooled by food rate, P - S is -0.43 ± 0.93, -0.97 ± 0.89 and -1.29 ± 0.80 for rates 1.5 / 3 / 4.5: overlapping CIs, no clear effect of scarcity. 8 of 9 single cells are borderline; the conclusion rests on the consistent pattern and the pooled margins.
  - *Mechanism (interpretation, not tested):* in large patches, Hawk-Hawk fights are costly (P falls to -2.3 to -4.6 against 0.2 to 1.0 on uniform food), so backing down against a fighter beats escalating, which is the Hawk-Dove condition C > V. Plausible reasons are crowding (more interruptions and predation around a patch) and that a lost item can be replaced by another one nearby, lowering the value of any single item relative to the cost of fighting for it.
  - *Density is an outcome, not a setting:* the population grows until food runs short, so realised density (20-74 organisms per 1000 x 1000) follows the food supply and the layout (patchy food supports fewer organisms: 80-206 against 123-294 uniform). It cannot be varied independently of scarcity in this model; the map reports it per condition.
  - *Attack game:* anti-coordination in most cells (pure equilibria Press/Flee and Quit/FightBack); with 8 patches at rates 3 and 4.5 only Press/Flee remains.
- **War of attrition analysis of the physical food fights (2026-12-06; `analysis/attrition.py` on the stored S1 batch and on E4; second half of each run; no new runs, no earlier result changes).**
  - Data:
    - S1: physical fights only, 19 conditions, including food value V and fight damage c at x0.5 and x2.
    - E4: full model, 9 environments.
    - 30 seeds per condition.
  - Every round of a fight, both fighters hold or leave; while both hold, each takes damage (c = 2 between equal fighters). That makes it a war of attrition. Values below are means with 95% CIs.
  - The script's two self-checks pass everywhere: the fighters' own evolved rules reproduce the logged fight endings (observed/expected 0.996-1.003), and no damage is left over in fights without an exchange.
  - *Persistence follows the war of attrition, plus a fixed extra cost per round.*
    - The symmetric ESS holds each round with p* = V/(V+c) = 0.909. Evolved P(hold) at the S1 baseline is lower: 0.791 ± 0.023.
    - It responds to V and c in the direction theory predicts: V x0.5 0.636, V x2 0.886, c x0.5 0.843, c x2 0.739.
    - One extra cost per round, k = 3.56 energy, fitted to all 19 S1 conditions, predicts P(hold) = V/(V+c+k) with RMSE 0.019. The damage-only formula V/(V+c) gives RMSE 0.130.
    - The damage-only formula depends on V/c alone, so it cannot explain why halving V lowers persistence more than doubling c (0.636 vs 0.739). The extra cost explains it.
    - The realised energy cost per round (damage plus deaths) is only 0.4-0.7 above c: 2.56 at the baseline. So k is mostly not energy.
    - Candidates for k:
      - time spent fighting is time not spent foraging;
      - a death costs future offspring, not just the energy lost;
      - mutation pulls P(hold) toward 0.5: the implied k is 2.7 / 3.3 / 4.4 at mutation x0.5 / x1 / x2.
    - In the full model (E4), persistence is lower still: P(hold) 0.60-0.73, implied k 5.5-11.3.
  - *No sunk costs: quitting is memoryless.*
    - Fights are short: 2.4 rounds at the baseline, against 5.8 at the ESS.
    - The chance that a round ends the fight falls from 0.56 in round 1 to 0.09 in rounds 10+, so it is not constant. But the fighters' own rules with the duration weight set to 0 predict the same fall through round 9 (observed/expected 1.01 ± 0.03 overall). The pairs still fighting late are the persistent ones; nobody becomes more persistent because of time already invested.
    - The evolved duration weight is -0.03 ± 0.39. Only fights that reach round 10 (6% of fight-rounds) last longer than memoryless rules predict (0.09 vs 0.13), because the fighters left in them tend to carry positive duration weights.
    - E4: memoryless in 9/9 environments.
    - S1: memoryless in 12/19 conditions, and the departures are within 4%:
      - six slightly give up as fights drag on (O/E 1.013-1.031, duration weights -0.17 to -0.44);
      - food value x2 shows slight sunk-cost persistence (0.963 ± 0.034, duration weight +0.34 ± 0.27).
  - *Fights dissipate about half the food's value, not all of it.*
    - At the baseline R = 0.46 ± 0.05: food left unclaimed 0.07, damage 0.23, deaths 0.17. Someone dies in 13% of fights.
    - R ranges 0.35-0.63 across S1 and 0.53-0.62 in E4.
    - The symmetric ESS with damage as the only cost would use up all of it (R = 1). Organisms quit before damage alone would cost the whole food item, which is consistent with the extra cost k.
  - *Ownership conventions form, and which one is an accident of history.*
    - At the S1 baseline:
      - 15/30 runs are Bourgeois (owners win more than 60% of decided fights, up to 97%);
      - 14/30 are anti-Bourgeois (intruders win more than 60%, up to 91%);
      - 1 has no convention.
    - The mean owner share (0.505 ± 0.103) and the mean owner weight (0.06 ± 0.61) hide this completely.
    - Who got there first says nothing about fighting ability: the owner has more energy in 50.2% of fights. So both conventions are ESSs and each population settles on one (Maynard Smith & Parker 1976).
    - In nature the anti-Bourgeois convention is rare: displaced owners would become intruders again and again (Maynard Smith's infinite regress). Here every fight is over one item that is eaten at once, so nothing stops it.
    - Totals: 242 Bourgeois / 192 anti-Bourgeois / 136 none over all 570 S1 runs; 95 / 109 / 66 of 270 in E4.
    - Stronger conventions make fights cheaper. Within each condition, the correlation of convention strength with R across runs is negative in 19/19 S1 conditions (-0.39 to -0.91; baseline -0.81, with fight length -0.71 and deaths -0.75) and in 9/9 E4 environments (-0.19 to -0.77).
    - This answers the open question from the first physical-mode observation above (seeds where intruders won).
    - It probably also explains why E6's Bourgeois invaders were neutral on average: in about half the resident populations they meet the opposite convention. Check per seed before claiming it.
  - *Assessment.*
    - The fighter with more energy wins 55-68% of decided fights.
    - Fight length rises with both the winner's and the loser's start energy in 19/19 S1 conditions (standardised betas at the baseline: +0.09 ± 0.01 and +0.12 ± 0.01). That is Taylor & Elwood's self-assessment pattern. Under mutual assessment a strong winner would shorten fights; that never happens.
    - The evolved rules read both energies, own energy more strongly at the baseline: own-energy weight +0.68 ± 0.26 (positive in 10/19 conditions), opponent-energy weight -0.25 ± 0.33 (negative in 11/19). In E4 the own-energy weight is near 0, and the opponent-energy weight is negative in 5/9 environments.
  - *Figures for the presentation:*
    - `attrition_persistence.svg` (S1): P(hold) against V/c with the ESS curves.
    - `attrition_hazard.svg`: hazard by round, observed vs memoryless.
    - `attrition_conventions.svg`: every run's convention, and convention strength vs dissipation.
  - E3 is not stored on this machine. S1's baseline is E3's "physical" condition, and E4's default cell is E3's "full". `run_experiments.py` now runs attrition.py on E3, E4 and S1.
- **Cyclic dominance check (2026-12-06; `analysis/cycles.py` on the stored S1 batch and on E4; same runs, typing and payoff cells as egta.py; no new runs, no earlier result changes).** Answers the "rock-paper-scissors cycles" part of the research question for the four food-fight types (Hawk, Dove, Bourgeois, anti-Bourgeois).
  - Method:
    - Invasion advantage adv(i, j) = E(i, j) - E(j, j), per run as a paired difference, mean with 95% CI over seeds.
    - Each pair is classified as dominance, coexistence (mutual invasion) or bistable (neither invades).
    - A cycle is a directed loop of dominance among 3 or 4 types, with bootstrap support over seeds (1000 resamples).
    - Also: best-response paths, and the replicator dynamics of the full game from 20 random starts.
    - Observed rotation: the composition of the living population, rebuilt from births.csv and deaths.csv every 50 ticks, and how fast it turns around its mean for every triple of types.
  - *No rock-paper-scissors anywhere.*
    - 0/19 S1 conditions and 0/9 E4 environments have cyclic dominance, and no cycle appears in any bootstrap resample.
    - No replicator run oscillates.
    - Observed rotation is at most 0.013 turns per 1000 ticks, with no consistent direction: the 95% CI excludes 0 in 10 of 112 condition x triple tests, against about 6 expected by chance.
    - For comparison, a simulated rock-paper-scissors population with similar turnover rotates at 0.1 (weak selection) to 0.3 (strong selection) turns per 1000 ticks. The test is sensitive enough.
  - *Why a cycle cannot form: two relations that hold everywhere (clear in 28/28 conditions).*
    - Both conventions dominate Dove. Dove dominates no type in any condition (against Hawk it loses or coexists), so it cannot be part of a loop.
    - Bourgeois and anti-Bourgeois are bistable: each beats the other only when it is common. So neither dominates the other, and the only remaining loop (Hawk, Bourgeois, anti-Bourgeois) cannot close.
    - These two facts rule out every 3- and 4-type loop, whatever happens in the Hawk pairs. The Hawk pairs are noisy: only 8 of 56 Hawk-vs-convention relations are clear.
    - The Hawk-vs-Dove relation itself matches the game-type map: Hawk dominates (prisoner's dilemma-like) in 16/19 S1 conditions, while in E4 the two mostly coexist (Hawk-Dove-like, 6/9).
  - *The structure is Maynard Smith's Hawk-Dove-Bourgeois game, with both conventions.* That textbook game also has no cycle: Bourgeois beats Hawk and Dove, anti-Bourgeois likewise, and the two conventions are bistable. `tests/analysis/test_cycles.py` checks that the script reads it that way.
  - *Alternative end states.*
    - In 18/28 conditions, the replicator dynamics end in one of two states depending on the start: one dominated by Bourgeois, one by anti-Bourgeois (sometimes mixed with Hawk).
    - This is the bistability behind the per-run conventions in the attrition analysis (15 Bourgeois / 14 anti-Bourgeois runs at the S1 baseline). The population settles into one convention; it does not cycle between them.
  - Limits:
    - The four types are thresholds on continuous hold rules (P(hold) at an even fight above or below 0.5 in each role). A cycle inside one type, or in other traits, would not show here.
    - Spatial cycles (different strategies chasing each other across the arena) are not tested.
  - Figure for the presentation: `cycles.svg` (who beats whom at the baseline, and the outcome of every pair in every condition).
- **E7 species (2026-12-02; 30 seeds per condition, 20,000 ticks, `species.json`, `results/final/E7_species/`; an addition, no earlier result changes).** Run with `run_experiments.py E7 --configuration Debug` because Windows Smart App Control blocks the freshly built Release Runner DLL on this machine; the Debug build gives identical output (checked CSV by CSV against a stored Release run, and the species-off control reproduces the S2 baseline on all 30 seeds). Conditions: species off (control), species on (4 founder species), strict (hunger fixed at 0: kin are never hunted), one founder species, and the diet world (energy-conserving kills, generalist founders) with species off and on. Values are means with 95% CIs.
  - *Species rarely coexist: competitive exclusion.* From 4 founder species, 13/30 runs end with 2+ species (final count 1.5 ± 0.2); in 19/30 the population is down to one species, on average by tick 12,700. Strict recognition does not change this (15/30 end with 2+). In the diet world exclusion is stronger (6/30 end with 2+). One founder species never splits into separate tag clusters.
  - *Recognition is used, and a starvation override evolves.* Tolerance rises from 0.05 to about 0.11 and hunger from 0 to 0.17 ± 0.03. With species on, 11.5% ± 2.5% of attacks target recognised kin (5% of kills). Attacks halve (39,000 to 23,000 per run), the predated share of deaths falls from 35% to 24%, and the population is larger (176 ± 7 against 159 ± 8), while mean aggression is higher (0.155 against 0.108): hunters stay aggressive but aim it at other species. In the one-species run, tags drift apart within one connected cluster, and 74% of attacks still land outside the hunter's tolerance, so "kin" becomes a moving tag neighbourhood rather than a species.
  - *Species do not become distinct roles.* While 2+ species coexist, species membership explains 20% ± 8% of the variance in size and 8% ± 2% in aggression; the most and least aggressive species differ by only 0.09. The within-population size-aggression correlation weakens (0.42 to 0.20), because size now also tracks species identity. No predator species forms. In the diet world there are still no carnivores (diet 0.07, same as without species), so H4's negative result holds with species too.
  - *Pilot vs full run:* an 8-seed pilot had suggested strict recognition helps coexistence (6/8 vs 3/8) and species make bodies larger; neither holds at 30 seeds (15/30 vs 13/30; size 1.39 vs 1.39).
- **E8 sex (2026-12-06; 30 seeds per condition, 20,000 ticks, `sexual.json` = `species.json` + obligate sex + energy cap 1.5, `results/final/E8_sex/`; an addition, no earlier result changes).** The asexual conditions reproduce E7 species and E7 control exactly. Values are means with 95% CIs. A first run without the energy cap suggested that sex keeps species apart (29/30 runs with 2+ species); with the cap that effect is gone, so it came from energy stockpiling, not from sex.
  - *Reproductive isolation does not help species coexist; it creates an Allee effect.* With obligate sex between tags within 0.05, 17/30 runs end with 2+ species (final count 1.7 ± 0.3), close to asexual (13/30, 1.5 ± 0.2). Members of a rare species struggle to find a compatible mate. Letting rare organisms escape that keeps more species: facultative sex (fission after 200 ticks without a mate, 18% of births) 21/30, and open mating (any tag can interbreed) 28/30 (2.8 ± 0.3).
  - *With open mating, species are only labels.* Crossover passes on one parent's tag, never a blend, so tag clusters persist while the rest of the genome mixes freely between them: species explain 4% of the variance in size (12% with isolation, 20% asexual). Isolation is what makes species genetically distinct, and it is also what makes rare species vulnerable.
  - *Sex suppresses the hunter strategy (robust to the cap).* Mean aggression falls from 0.155 to 0.059 (with species) and from 0.108 to 0.058 (without), bodies stay standard-sized (1.01 against 1.39 asexual), and the within-population size-aggression correlation that defines hunters in E3 drops from 0.42 to 0.12 without species. Interpretation: a successful hunter needs a big body and high aggression together, and crossover keeps splitting that combination (recombination breaks up co-adapted genes), so the hunter niche no longer pays. Predation deaths fall (24% to 15% of deaths with species, 35% to 25% without) and populations are larger (232 ± 6 against 176 ± 7).
  - *Mate limitation is real.* About 14% of the population is ready but waiting for a mate at any time (33 of 232), births fall by a third (4,100 against 6,300 per run), starvation becomes the main cause of death (53%), and waiting organisms at the cap throw away about 83,000 energy per run (about 4,100 food items' worth). Sensing does not rise to help find mates (91 against 104 asexual).
  - *No speciation from one founder species.* One founder species with sex stays one tag cluster in 30/30 runs: isolation by tag distance alone does not split a population that mates with its nearest compatible neighbour.
- **E9 tag-strategy invasion tests (2026-12-06; 30 seeds per condition, 20,000 ticks, `species.json` + invasion, `results/final/E9_tag_invasion/`; an addition, no earlier result changes).** Asks whether the evolved in-group restraint of E7 is an ESS. Run with `run_experiments.py E9 --configuration Debug`.
  - Design:
    - At tick 10,000, 5% invaders copy random residents with only the tested genes changed, as in E6.
    - Tolerance and hunger only matter to an organism that hunts, so every tag invader is a hunter (aggression 0.5).
    - Each is compared with a hunter that has the residents' evolved rule (tolerance 0.11, hunger 0.17, from E7), not only with the neutral control. Tag invaders: attack anyone (tolerance 0), never eat kin (hunger 0), eat kin whenever hungry (hunger 1).
    - Reverse test: residents that never spare anyone (tolerance fixed at 0) invaded by restrained hunters (tolerance 0.11), against unrestrained hunter invaders.
    - Hunter package (size 1.8, aggression 0.8), asexual and under obligate sex.
    - `analysis/invasion.py` now also reports the invader lineage's genes at the end, and the share of carriers of the invader gene values against the neutral background. Under sex a child's lineage follows only one parent, so carriers are the measure there.
  - *Drift dominates, and the test only sees strong selection.*
    - A neutral 5% lineage (about 9 organisms) survives to tick 20,000 in only 20% of runs (2.1% ± 2.2 at the end).
    - The 95% CI on a difference in end share is ±3 to 5 points, so only an invader that roughly doubles its share, or one that is wiped out much faster than neutral, would register.
  - *No tag strategy is distinguishable from the residents' rule.*
    - End share against the resident-rule hunter: attack anyone +1.2 ± 4.7 points, never eat kin -1.7 ± 2.8, eat kin whenever hungry -1.9 ± 2.7.
    - In the reverse test, restraint against unrestrained hunters: +0.5 ± 3.3.
    - None differs from neutral either.
    - So in-group restraint is neither invaded nor able to invade within 10,000 ticks: at most it is neutrally stable, like Bourgeois in E6. This fits E7, where recognition changes only about 11% of attacks and tolerance rose only from 0.05 to 0.11. The recognition genes are under weak selection.
  - *One early signal:* hunters that eat kin whenever hungry lose ground faster in the first 1,000 ticks than resident-rule hunters (1.1% against 2.7% of the population, -1.5 ± 1.2 points). The difference is gone by the end, so treat it as suggestive only.
  - *Hunting itself:*
    - Invading hunters fall faster than neutral invaders early on (1,000 ticks after the invasion: resident-rule hunters 2.7%, the big hunter package 1.4%, against 3.1% neutral). None differs from neutral at the end.
    - Surviving hunter lineages keep their aggression (0.44 to 0.48 against 0.17 in residents) and the package keeps its size (1.79).
  - *Sex and the hunter package:*
    - Under sex, the package invaders' lineage keeps the size (1.79 ± 0.05) but loses aggression (0.45 ± 0.35 against 0.69 ± 0.25 asexual). This is consistent with E8's recombination argument.
    - But carriers of the full package are rare at the end both with sex (0.6%) and without (0.2%). The test cannot say that sex is what stops the package.
  - *Mutation, not selection, moved the invaders' genes back:* the "attack anyone" lineage ends at tolerance 0.09, and "never eat kin" at hunger 0.07. Mutation is clamped at the lower bound of 0, so a lineage that starts there can only drift up, which alone moves it about that far in 10,000 ticks.
  - A more powerful follow-up would measure selection on tolerance and hunger directly across all residents (number of children against gene values; a selection gradient), rather than through about 9 invaders per run.
- **Post-presentation feedback (2026-12-19): E10, E11 and walls (E12).** Three new toggles, all off by default and bit-identical when off (checked against stored S1, E5b and E8 runs, summary by summary). 135 unit tests pass (143 after E10b).
  - *Mechanics:*
    - `aggression.ambushHits` (E10): free hits an attacker lands when an attack starts, before the prey can fight back or flee; a prey brought to 0 is eaten at once (`ambushKills` in summary.json).
    - `contest.physical.ownerDamageFactor` (E11): the owner's damage per round in food fights is multiplied by this, so ownership becomes a real asymmetry in fighting ability (resource-holding power, Maynard Smith & Parker 1976) instead of an arbitrary cue. Chosen over a single "first hit" because our fights last ~2.4 rounds, so a first hit's weight would depend on fight length.
    - `walls.*` (E12; `src/Sim/Rules/Walls.cs`, config `experiments/configs/walls.json`): `count` vertical walls (default 2, at x = W/4 and 3W/4, so the wrap-around arena splits into two halves), `thickness` 30, `gaps` openings per wall ("bridges", 0 = sealed), `gapWidth` 100. Walls block movement (slide along the face, bounce off head-on; thickness must exceed max speed so no step can jump a wall), sight (food, prey, mates and opponents behind solid wall are invisible, so nobody gets stuck pushing towards food it can't reach) and spawning (food redrawn around its patch; children placed at the parent). No pathfinding: gaps are found by wandering. `wallCrossings` and `wallBumps` in summary.json; the viewer draws the walls. Smoke test (walls.json, seed 1): population 204, 355 crossings in 20,000 ticks. Batch: see E12 below.
  - *E11 owner advantage (30 seeds x 7 factors, S1 world: physical fights, no predation, no size; `analysis/attrition.py`):* **giving ownership real value makes Bourgeois win, as Maynard Smith & Parker predict.** Runs Bourgeois / anti-Bourgeois / none: factor 0.67 (intruders hit harder) 6/18/6; 1 (control) 15/14/1, reproducing S1 exactly; 1.1: 20/6/4; 1.25: 19/5/6; 1.5: 25/1/4; 2: 30/0/0; 3: 30/0/0. A 10% edge already tips the accidental 50/50 choice. It is behaviour, not just mechanics: the evolved owner weight in the hold rule rises from 0.06 ± 0.61 (control) to 0.73, 1.38, 2.03 and 2.37 (factor 1.1, 1.5, 2, 3) and is negative (-0.58) in the mirror condition; round-1 hold rates split (owner 0.89 vs intruder 0.38 at factor 2, against 0.71 vs 0.68 in the control), so intruders give up early. Fights get shorter (2.42 -> 1.46 rounds) and waste less (R 0.46 -> 0.32 of the food's value at factor 3). The stronger-convention-cheaper-fights correlation holds in every condition (r = -0.73 to -0.92).
  - *E10 predator viability (30 seeds x 24 conditions, full model + diet, diet starts at 0.5, Fixed kill value; `analysis/viability.py`):* factors ambush hits 0/10/30, kill value 2x/5x a plant item, plant supply 1.5/3 per tick, diet trade-off shape 1 (linear) / 2 (convex).
    - **Carnivores in only one corner, and not under conserving kills (see the caveat below):** ambush 30 + kill 5x + plant supply 3 + linear trade-off: carnivores (d > 0.8) 7% ± 3 of organisms, >= 5% in 12/30 runs, 26% meat-reliant (d > 0.5), mean diet 0.38. Every other cell: carnivores <= 1%.
    - The factors only work together (two-way interactions): ambush does nothing at kill value 2x (0.000) and adds 0.019 ± 0.008 at 5x; plant supply and kill value likewise each help only when the other is high.
    - **More plants help carnivores, scarcity hurts** (spawn 3 vs 1.5: +0.005 ± 0.003 carnivores, and 40 more organisms): carnivores need abundant prey, and prey are made of plants. This contradicts the presentation's interpretation that plentiful plants keep carnivores out; drop it.
    - **A convex trade-off (shape 2) removes carnivory completely** (0 carnivores and 0 meat-reliant in every shape-2 cell; diet mean 0.06-0.08): it makes the intermediate diets that lead to carnivory the worst option, so selection from d = 0.5 runs to the reliable plant side.
    - Ambush is the strongest lever on hunting itself (+161 kills per 1000 ticks) but halves the population (-77 organisms): hunting pays, specialising rarely does.
    - Interpretation (not tested): a generalist takes both food streams, and diet changes only digestion, not hunting skill, so specialising on meat gives up the reliable plant income for nothing extra. Candidate next tests: tie hunting ability to the diet gene, and a size-ratio one-shot kill.
    - **Caveat on E10 itself:** the Fixed kill value at 5x (100 energy for a standard prey) does not depend on what the prey held, so a kill can return more than the prey's energy plus the 10 paid to build it (the E5b flaw). With energy-conserving kills the same cell falls from 7% to 0% carnivores (E10c), so do not report the 7% as a viable niche. The other E10 effects were also measured under this kill value and were not retested with conserving kills.
  - *E10b/E10c carnivore skill (2026-12-19; 30 seeds x 12 conditions each; diet on, diet starts at 0.5, plant supply 3, linear trade-off; `analysis/viability.py`).* Two new toggles, off by default and bit-identical when off (S1 and E5b stored runs rerun identically); 143 unit tests pass.
    - *Mechanics:* `diet.huntingBonus` (needs diet): attack damage x (1 + bonus x diet), so carnivores are better hunters, not only better digesters (food fights unaffected). `aggression.oneShotSizeRatio` (needs size): when an attack starts and the attacker is at least this many times the prey's size, the prey dies at once (`oneShotKills` in summary.json).
    - Factors: hunting bonus 0/1/3, one-shot off/1.5, ambush 0/30.
    - *E10b, Fixed kill value 5x (`E10b_carnivore_skill`): invalid, created energy.* Hunting bonus + ambush gives 52% (bonus 1) and 82% (bonus 3) carnivores, but populations run to the 4,000 cap (28/30 runs at bonus 3; 15/30 at bonus 1, one-shot off): in one 82% run there were 9.1 million births against 53,000 plants eaten. Carnivores farm each other's offspring (a kill returns ~100, a child costs 10). Do not report as carnivory; it is the E5b runaway again. The (bonus 0, one-shot off, ambush 30) cell reproduces E10's 7%.
    - *E10c, energy-conserving kill value (Prey mode, efficiency 1; `E10c_carnivore_conserving`): no carnivore niche.* Carnivores <= 1% in every cell (best: bonus 3 + ambush 30, 1% ± 0.5; >= 5% in at most 1/30 runs). Ambush and the hunting bonus raise hunting (kills 46 -> 317 per 1000 ticks) and push diet up a little (mean 0.08 -> 0.27, meat-reliant d > 0.5 up to 14%), but organisms stay generalists. The size-ratio one-shot does nothing (main effect 0.000 ± 0.001; why is not tested).
    - **Conclusion (revised 2026-12-19, see the pilot below):** at this plant supply (3 per tick) and from generalist founders, better hunting alone leaves carnivory at ~1% once kills conserve energy. This is a limit of those conditions, not of the model: do not write that carnivores need created energy.
  - *Predator pilot (2026-12-19; 30 fresh seeds 101-130 per condition, `results/pilots/carnivore_ablation`, config changes only, energy-conserving kills at efficiency 1). **Carnivores persist when they are seeded and plants are plentiful.*** Base: plants 9 per tick (3x; depletion capacity 600), herbivore founders (diet 0), convex trade-off (shape 2), hunting bonus 3, ambush 30, and at tick 10,000 5% invaders with diet 1, aggression 1, size 1.8, combat bias 4. Carnivore share (d > 0.8) over the last 5,000 ticks, and runs with any carnivores at the end:

    | Condition | Carnivore share | Runs with carnivores |
    |---|---|---|
    | base | 18.5% ± 2.6 | 29/30 |
    | base, 40,000 ticks | 18.5% ± 2.8 | 28/30 |
    | no ambush | 14.2% ± 1.2 | 30/30 |
    | no hunting bonus | 10.6% ± 3.7 | 18/30 |
    | neither | 0.1% ± 0.1 | 1/30 |
    | linear trade-off | 8.1% ± 2.0 | 26/30 |
    | plants 2x | 7.8% ± 2.6 | 20/30 |
    | plants 1x | 1.0% ± 0.7 | 3/30 |
    | not seeded (herbivore founders) | 0.6% ± 1.1 | 1/30 |
    | not seeded, generalist founders, linear trade-off | 4.9% ± 1.7 | 25/30 |

    - Plant supply, some hunting advantage (either one is enough), and a starting lineage all matter. The convex trade-off now helps (18.5% vs 8.1%) where E10 found it removes carnivory; E10 had no seeded carnivores. Interpretation (not tested directly): it punishes generalists, so it stops carnivory from evolving gradually but protects it once present.
    - No run hit the population cap (largest 586). Not checked: whether carnivores mostly eat herbivores or each other.
    - *Grass pilot (10 seeds, `results/pilots/grass`):* the same plant energy in smaller bites (value 20, 10, 5) does not create carnivores by itself (0-1%). At value 2.5 everyone starves, because the 10-tick digestion pause is the same for any meal and caps intake.
  - *E12 walls (2026-12-19; 30 seeds x 4 conditions, S1 world: physical fights, no predation, no size; `walls.json`, `analysis/walls.py`, `results/final/E12_walls`).* Question: do separated groups settle on different ownership conventions? Each run is cut into the same two halves and the owner's win share is compared between them over the last 10,000 ticks; "unrelated" is the gap between halves of different runs (nothing in common). The no-walls control reproduces E11's control on 30/30 seeds.

    | Walls | Crossings per run | Gap between halves | Unrelated halves | r between halves | Both halves have a convention: same / opposite |
    |---|---|---|---|---|---|
    | none | - | 0.057 ± 0.015 | 0.336 | 0.97 | 23 / 0 |
    | 2 gaps | 911 ± 56 | 0.130 ± 0.049 | 0.297 | 0.73 | 20 / 3 |
    | 1 gap | 456 ± 43 | 0.198 ± 0.056 | 0.311 | 0.58 | 16 / 3 |
    | sealed | 0 | 0.283 ± 0.069 | 0.304 | 0.17 | 12 / 9 |

    - **Sealed halves choose independently:** their gap is about what unrelated populations show, and they end with opposite conventions about as often as the same one. Without walls the whole arena shares one convention.
    - **Migration pulls the halves together.** Same-seed differences in the gap: sealed - 1 gap 0.084 ± 0.073, sealed - 2 gaps 0.153 ± 0.076, 1 gap - none 0.141 ± 0.062, 2 gaps - none 0.073 ± 0.052. 1 gap vs 2 gaps is not distinguishable (0.068 ± 0.082). The evolved owner weight shows the same order, so the split is genetic.
    - Population size does not change (188-195). Gap width, 1 gap (`E12_walls_gapwidth`, run after seeing the above): width 50 gives 0.246 ± 0.068, width 200 gives 0.198 ± 0.063, against 0.198 at width 100; overlapping, so no clear effect of width.
    - For the paper: the convention is an arbitrary local choice (as in E11's control) and gene flow is what makes it population-wide.
- **E13 realistic food world (2026-12-19; `experiments/configs/realistic.json`, `analysis/realistic.py`).** Goal: grazers that must eat most of the time, hunters that take risks but eat rarely, and no energy from nowhere. All new mechanics are toggles, off by default; 11 stored runs (E2, E7, E8, E10c, E11, E12 and the predator pilot) rerun identically and 156 unit tests pass.
  - *Mechanics:*
    - `eating.plantTicksPerEnergy` / `eating.meatTicksPerEnergy`: eating time grows with the meal, divided by body size, instead of one flat pause. Config: plants worth 4 (was 20) at 2 ticks per energy, so 8 ticks a bite; meat at 0.5 ticks per energy.
    - `eating.restWhileDigesting`: a digesting organism stays put and pays no movement cost. It can still be attacked.
    - `aggression.killValue=Body`: a kill is worth the energy the prey has left + what this attack knocked out of it + what its parent really paid for its body (`Organism.BodyEnergy`). This closes two small leaks in Prey mode, which E10c and the predator pilot used: Prey mode also returned energy the prey burned during the fight, and valued the body at the prey's own mutated size.
    - Body cost 40 (was 10), so a body holds real energy that a hunter gets back.
    - `diet.minEfficiency` 0.05: nobody eats food they digest at under 5% (carnivores skip grass, grazers do not hunt; everyone can still defend themselves).
    - `founders.fraction` / `founders.genes`: a second founding lineage from tick 0. Config: 10% of founders are hunters (diet 1, aggression 1, size 1.8, combat bias 4), the rest pure grazers. They replace founders, so no energy is added.
    - Plant energy supply is 180 per tick (3x `full.json`, as in the pilot). No ambush, so hunting is a real fight. Hunting skill +300% at diet 1, as in the pilot.
  - *Energy ledger:* `World.TotalEnergy()` (plants + reserves + bodies + wounds in open attacks). A unit test checks every tick that only growing plants can raise it, and a second test shows the check catches the old Fixed kill value. Metabolism could hide a small leak from that check, so a stricter test switches metabolism off: Body mode still creates nothing, and the same check does catch Prey mode's tiny leak. The Runner makes the coarse check on every tick of every Body-mode run (`maxEnergyCreatedInATick`; 0 in all 510 E13 runs).
  - `dietGroups` in summary.json: what herbivores (d < 0.2), mixed eaters and carnivores (d > 0.8) ate, how they spent their time and how they died, over the second half of the run.
  - *E13 results (`results/final/E13_realistic`, seeds 301-330, 20,000 ticks; `E13b_persist_emerge`, seeds 401-430). **True carnivores survive, and under some conditions emerge, with no created energy.*** Survive = at least 5 carnivores at the end. Share = carnivores over the last quarter of the run. "Rich plants" = the same plant energy per tick in big items (value 20, flat 10-tick pause).

    | Condition | Carnivore share | Survive |
    |---|---|---|
    | base (realistic.json) | 7.9% ± 1.8 | 22/30 |
    | base, 40,000 ticks | 2.7% ± 1.2 | 11/30 |
    | rich plants | 19.9% ± 1.7 | 30/30 |
    | rich plants, 40,000 ticks (E13b) | 20.4% ± 2.0 | 29/30 |
    | no hunting skill bonus | 0.6% ± 0.3 | 6/30 |
    | ambush 30 | 5.9% ± 1.7 | 17/30 |
    | meat 80% efficient | 4.7% ± 1.4 | 19/30 |
    | cheap bodies (cost 10) | 3.9% ± 1.1 | 19/30 |
    | no resting while digesting | 2.2% ± 1.7 | 5/30 |
    | no minimum efficiency | 7.9% ± 0.9 | 29/30 |
    | no minimum efficiency, 40,000 ticks (E13b) | 2.3% ± 0.8 | 9/30 |
    | *unseeded:* grazers only | 0 | 0/30 |
    | *unseeded:* generalist founders, shape 2 or shape 1 | 0 | 0/30 each |
    | *unseeded:* generalists, shape 1, rich plants (E13b) | 1.4% ± 1.7 | 4/30 |
    | *unseeded:* the same + ambush 30 (E13b) | 9.0% ± 1.8 | 26/30 |
    | *unseeded:* the same + ambush, pilot rules (E13b) | 6.0% ± 2.2 | 17/30 |

    - **Lifestyles (base):** grazers eat a meal every 14 ticks and spend 39% of their time chewing; nearly all the rest is looking for food. Carnivores kill once per 125 ticks, live on meat only, spend 42% of their time hunting and 21% digesting. Hunting is risky: 1 attack in 5 succeeds and 47% of carnivore deaths are from prey fighting back. 80% of their kills are herbivores, 19% other carnivores.
    - **Predator-prey cycles:** hunters peak after their prey in 23/23 base runs with hunters left (median 1,500 ticks later). Prey now vs hunters 1,300 ticks later r = 0.49 ± 0.09, against 0.13 ± 0.10 between unrelated runs; the mirrored lag is -0.61 ± 0.05.
    - **Realistic grass makes predators less stable, not more.** In the base world hunters keep dying out (22/30 at 20,000 ticks, 11/30 at 40,000); with the same energy in rich plants they last (29/30). Interpretation: deeper boom-and-bust cycles in a finite arena leave too few hunters at the low point. E16 supports this (prey swings grow with plant energy in grass worlds, not with big plants), though only by correlation.
    - **Emergence needs generalist founders, a linear trade-off, concentrated plants and ambush.** Those emerged carnivores are mostly cannibals: 58% of their kills are other carnivores and 26% herbivores, against 17% and 81% for the seeded ones in rich plants. From pure grazers nothing emerges.
    - What matters most in the base world: hunting skill and resting after a meal. Expensive bodies help in share (7.9% vs 3.9%) but not clearly in survival (22 vs 19 runs).
    - Population never reached the cap (largest 1,410 in the snapshots).
    - For the paper: H4's negative result holds for the original world and founders. Carnivory is viable with conserved energy once there is enough plant energy (3x), a hunting advantage tied to diet, and a way in (a seeded lineage, or ambush with generalist founders). Conditions were added after seeing earlier results, so present E13 as an exploratory extension.
- **Professor's feedback on the presentation (2026-12-20): E14-E16.** Three points asked for new work: island biogeography (isolated food pockets surrounded by desert), whether some environments make a strategy dominant (abundant food should favour Dove), and whether predators stay few because the world cannot support more. All new mechanics are toggles, off by default: 9 configs (default, full, sexual, species, walls, realistic, validation, ablation, uniform food) give identical summaries and identical CSV logs with the new code and the previous commit (4,000 ticks each). 168 unit tests pass.
  - *New toggles:*
    - `food.islands` (E14; `enabled`, `grid`, `radius`): grid x grid round islands on a regular lattice, spaced world / grid apart so all are equally isolated on the torus. Food grows only on islands, uniformly inside each (a hard shore), and never runs out. The desert between them has no food but can be crossed. Founders start on islands. Islands are the food patches, so per-patch logging works per island. Needs depletion off.
    - `organism.maxEnergyFactor` (E15): the asexual version of `sex.maxEnergyFactor`. Storage is capped at this x the reproduction threshold, the rest is wasted. 0 = off.
    - `organism.backgroundMortality` (E15): chance per tick of dying of something unrelated to food or fights (death cause `Background`, `backgroundDeaths` in summary.json). 0 = off.
    - `analysis/islands.py`, `analysis/capacity.py`; `analysis/gamemap.py` now accepts `--rows variant`.
  - *E16 carrying capacity (`results/final/E16_carrying_capacity`, seeds 501-530, 20,000 ticks, realistic.json with seeded hunters; `analysis/capacity.py`).* Plant energy per tick at 1x, 2x, 3x and 5x `full.json` (60-300), as grass (value 4, slow chewing) or big plants (value 20, as E13's rich plants). Means over the last quarter, 95% CI; survive = at least 5 carnivores at the end.

    | World | Plants/tick | Herbivores | Carnivores | Share | Survive | Prey max/min | Hunter lineage dies out |
    |---|---|---|---|---|---|---|---|
    | big plants 1x | 60 | 153 ± 7 | 13.7 ± 3.7 | 8.1% ± 2.2 | 20/30 | 3.2 | 9/30 |
    | big plants 3x | 180 | 280 ± 7 | 78.6 ± 7.3 | 21.3% ± 1.9 | 29/30 | 3.0 | 1/30 |
    | big plants 5x | 300 | 395 ± 7 | 113.9 ± 10.1 | 21.8% ± 1.7 | 30/30 | 2.6 | 0/30 |
    | grass 1x | 60 | 274 ± 24 | 10.4 ± 3.8 | 4.2% ± 1.6 | 13/30 | 6.7 | 16/30 |
    | grass 2x | 120 | 403 ± 40 | 20.0 ± 5.7 | 5.4% ± 1.5 | 18/30 | 8.4 | 8/30 |
    | grass 3x | 180 | 479 ± 67 | 30.4 ± 7.2 | 7.1% ± 1.6 | 20/30 | 13.7 | 9/30 |
    | grass 5x | 300 | 879 ± 113 | 19.6 ± 9.7 | 3.6% ± 1.8 | 12/30 | 35.6 | 18/30 |

    - **With big plants the professor is right: predators are limited by what the world can feed.** Carnivore numbers rise with plant energy (14 -> 79 -> 114) and their prey (log-log slope 1.66, r = 0.81 over surviving runs). From 3x up their share levels off at about 21% (28-29 carnivores per 100 herbivores), so carnivores grow in proportion to prey, as a carrying capacity predicts. Below that (1x), carnivores are fewer than their prey alone explains (8%) and the hunter lineage dies out in 9/30 runs: too few to survive chance.
    - **With grass, more food does not mean more predators.** Herbivores triple from 1x to 5x, but carnivores peak at 3x and fall at 5x (survive 12/30). Prey numbers swing harder the more plant energy there is (median max/min 6.7 -> 35.6; CV 0.37 -> 0.55), and the hunter lineage dies out more often (18/30 at 5x). This looks like the "paradox of enrichment" from ecology (more food destabilises predator-prey cycles), but we have not read that literature, so describe the pattern without citing it. Big plants keep the swings small (max/min 2.6-3.2) at every level.
    - Carnivores never exceed about 22% here. Energy-conserving kills (Body mode) cap what a predator can get to what its prey ate, so a smaller predator population is expected and not a model artefact. 0 energy created in any of the 210 runs.
  - *E15 abundant food (`results/final/E15_abundance`, seeds 1-30, 20,000 ticks, full.json at food rate 4.5, the E4 world; `egta.py`, `gamemap.py --rows variant`).* E4 found that the amount of food does not change the game, because the population grows until food is short again. To make food truly abundant per organism, the population is held below what the food supports (`organism.maxPopulation` 120 / 60 / 30, starting at the cap). Every run, the uncapped control included, uses storage cap 1.5 (otherwise blocked organisms pile up energy without limit) and background mortality 0.002 per tick (mean life 500 ticks).
    - **First attempt invalid (kept in `results/pilots/E15_no_mortality`):** without background mortality, capped worlds with uniform food had 0-7 births per run and at most 1 generation: nobody died, so nobody could be born and nothing evolved. The values looked Dove-like only because they were still at their starting point (P(hold) 0.5). With mortality, capped runs reach 41-97 generations.

    | Cap | Food | Population | P(hold) | Dove share | Hawk share | T (winning vs a Dove) | Game (P - S) |
    |---|---|---|---|---|---|---|---|
    | none | uniform | 248 | 0.645 ± 0.035 | 0.10 | 0.32 | 14.2 | prisoner's dilemma (+1.56) |
    | 120 | uniform | 120 | 0.454 ± 0.039 | 0.28 | 0.19 | 8.0 | Hawk-Dove, borderline (-0.26) |
    | 60 | uniform | 60 | 0.502 ± 0.066 | 0.24 | 0.24 | 7.0 | Hawk-Dove, borderline (-0.76) |
    | 30 | uniform | 30 | 0.445 ± 0.063 | 0.24 | 0.17 | 7.1 | Hawk-Dove, borderline (-2.82) |
    | none | 8 patches | 131 | 0.536 ± 0.075 | 0.18 | 0.24 | 14.0 | Hawk-Dove, borderline (-0.65) |
    | 120 | 8 patches | 111 | 0.567 ± 0.078 | 0.15 | 0.23 | 12.2 | Hawk-Dove, borderline (-1.24) |
    | 60 | 8 patches | 60 | 0.394 ± 0.088 | 0.33 | 0.18 | 7.6 | Hawk-Dove, borderline (-4.32) |
    | 30 | 8 patches | 29 | 0.385 ± 0.085 | 0.36 | 0.16 | 6.9 | Hawk-Dove, borderline (-4.02) |

    - **Abundant food moves the population towards Dove, as the professor suggested, but only part of the way.** Winning a food item is worth about half as much once organisms are full (T 14 -> 7), escalation falls (P(hold) 0.645 -> 0.45-0.50 on uniform food; 0.54 -> 0.39 with 8 patches) and the Dove share rises (0.10 -> 0.24-0.28; 0.18 -> 0.33-0.36). The uniform-food game moves from a clear prisoner's dilemma to Hawk-Dove, though each capped cell is borderline on its own. Cap 120 with 8 patches hardly binds (the population is 111 against 131 uncapped) and hardly changes anything, which fits.
    - Dove does not take over. When everyone is full, a fight hardly affects who reproduces, so selection on fighting is weak. On uniform food, P(hold) falls to about its neutral starting value (0.5); only the 8-patch caps clearly go below it.
    - Caveat: abundance here needs an outside limit we impose (a population cap and a fixed death rate). In the original model, food alone never makes food abundant per organism.
  - *E14 food islands (`results/final/E14_islands`, seeds 601-630, 20,000 ticks, `experiments/configs/islands.json` = realistic.json with seeded hunters and big plants (the stable predator world from E13 and E16); `analysis/islands.py`).* The same total food in four layouts: large islands (2 x 2, radius 350 or 200) or small islands (4 x 4, radius 175 or 100), near or far apart. Small islands are the large ones scaled down by half, so for each distance the total island area is the same. The desert between shores is 300 / 600 (large) and 150 / 300 (small). The control has the usual patches (E13 rich plants). Cells = the island lattice, so each cell holds one island; the control uses 2 x 2 cells.

    | Layout | Carnivore share | Survive | Cells with carnivores at the end | Local carnivore extinctions / colonisations (per cell per 10k ticks) | Owner share spread (ratio to unrelated) | Body size spread (ratio) |
    |---|---|---|---|---|---|---|
    | patches (control) | 21.6% ± 2.0 | 29/30 | 97% | 0.14 / 0.11 | 0.18 | 0.30 |
    | large, near | 25.5% ± 1.8 | 30/30 | 98% | 0.05 / 0.03 | 0.74 | 0.66 |
    | large, far | 14.2% ± 1.9 | 29/30 | 70% | 0.50 / 0.23 | 0.87 | 1.01 |
    | small, near | 25.1% ± 1.3 | 30/30 | 92% | 0.77 / 0.73 | 0.31 | 0.47 |
    | small, far | 10.3% ± 2.0 | 27/30 | 44% | 2.18 / 1.79 | 0.40 | 0.71 |

    - **Isolated islands lose their predators; small isolated islands constantly lose and regain them.** Far-apart islands hold fewer carnivores (14% and 10% against about 25% near) and fewer islands have any at the end (70% and 44%). Turnover is highest on small, far islands: 2.2 local carnivore extinctions and 1.8 recolonisations per island per 10,000 ticks, against 0.05 / 0.03 on large, near ones. This matches the island biogeography pattern (small and isolated means more turnover and fewer species present), here for one trophic level. MacArthur & Wilson should only be cited if we read it.
    - **Large, isolated islands become separate worlds.** Their ownership conventions and body sizes differ about as much as those of unrelated runs (ratios 0.87 and 1.01), against 0.18 and 0.30 for the same cells in the patch world. This is E12's result (sealed halves settle independently) without walls: the desert alone is enough. Small islands diverge less (0.31-0.47), as the deserts between them are narrower in absolute terms and each holds few organisms.
    - About 8-19% of organisms are in the desert at the end, so islands are linked by migration in every layout. Carnivores are the travellers: 18-46% of them are in the desert, against 6-16% of the others. 0 energy created in all 150 runs.
- **Sensitivity analysis S1-S3 (2026-12-02; in response to proposal feedback; no earlier result changes):** one parameter at a time to half and double its default (size exponents: metabolic 0.5 / 1, strength 0.5 / 2), 30 seeds per value, 73 conditions, 2,190 runs (`run_experiments.py S1 S2 S3`, `analysis/sensitivity.py`). Parameters: food value, physical fight damage, the three metabolic coefficients, reproduction threshold and cost, mutation rate and digestion pause in every world; plus predation damage, kill value (S2 only, Fixed mode) and the size exponents; plus diet shape (S3). Each baseline reproduces the corresponding E3/E6 result exactly (determinism check).
  - *S1, physical fights only: the prisoner's dilemma is not robust; the game sits on the PD/Hawk-Dove boundary.* PD in 9/18 perturbations, PD by point estimate but with overlapping CIs in 6, Hawk-Dove in 3: food value x0.5 (R=1.4 S=-0.2 T=6.6 P=-1.6, clear), fight damage x2 (P=-0.6 < S=0.0) and mutation x2 (P=0.3 vs S=0.4, ambiguous). T >> R > {P, S} holds everywhere; only the sign of P - S (both near 0) flips, and it flips the way theory predicts: when fighting costs more relative to the food (lower V or higher damage), mutual escalation (P) falls below backing down (S) and the game becomes Hawk-Dove. Report food fights as "a prisoner's dilemma at the default cost/value ratio, turning into Hawk-Dove when fights are costlier", not as a fixed PD. P(hold) itself is stable (0.74-0.89 everywhere except food value x0.5, 0.64).
  - *S2, full model: robust.* Hunters are the larger organisms (size~aggression correlation > 0) in 26/26 perturbations. Bodies grow above the founders' size in 24/26; the two exceptions (food value x0.5: 0.92; reproduction threshold x2: 0.96) are also where predation nearly disappears (aggression 0.05-0.06, predation deaths 17-25% vs 35%). Across all 27 conditions, mean size tracks predation (r = 0.92 with the predation death share, 0.93 with aggression), which supports predation as the driver of larger bodies. Caveat: the correlation falls to ~0 (0.01-0.05) where size saturates at the gene's maximum of 2 (food value x2, kill value x4, threshold x0.5): with every organism at the cap, size can no longer distinguish hunters.
  - *S3, diet world with generalist founders: robust.* No carnivores (diet > 0.8) in 26/26 perturbations (0.000 in every condition, including diet shape 0.5 which favours generalists). Mean diet stays below 0.2 in 24/26; the exceptions (mutation x0.5: 0.27; reproduction threshold x2: 0.20, averaged over the second half) are slower evolution, not a different outcome: diet is still falling at tick 20,000 (0.47, 0.39, 0.27, 0.16 at ticks 5k/10k/15k/20k for mutation x0.5, against 0.06 for the baseline at 20k).
  - Most influential parameters overall: food value and reproduction threshold (population, size, predation), kill value (size, aggression), mutation rate (speed, sensing, convergence speed). Metabolic coefficients, reproduction cost and the size exponents move traits but never change a conclusion.
