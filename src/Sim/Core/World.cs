using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Rules;
using EvolutionSim.Sim.Spatial;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Core;

/// <summary>The whole simulation state plus the fixed-timestep <see cref="Step"/> loop.</summary>
public sealed class World
{
    private readonly List<Organism> _organisms = new();
    private readonly List<Food> _food = new();
    private readonly List<FoodPatch> _patches = new();
    private readonly List<Organism> _order = new();
    private readonly List<ContestRecord> _contests = new();
    private readonly List<Fight> _fights = new();
    private readonly List<DeathRecord> _deaths = new();
    private readonly List<Organism> _births = new();
    private readonly List<Food> _foodScratch = new();
    private readonly List<Organism> _organismScratch = new();
    private int _nextOrganismId = 1;
    private int _nextFoodId = 1;
    private int _aliveCount;

    public World(SimConfig config)
    {
        config.Validate();
        Config = config;
        Rng = new SimRandom(config.Seed);
        Space = new Torus(config.World.Width, config.World.Height);
        _wallsOn = config.Walls.Enabled;
        Index = config.Spatial.Index switch
        {
            SpatialIndexKind.Grid => new SpatialHashGrid(this, config.Spatial.CellSize),
            SpatialIndexKind.BruteForce => new BruteForceIndex(this),
            _ => throw new ArgumentOutOfRangeException(nameof(config), config.Spatial.Index, "Unknown spatial index"),
        };

        FoodSpawner.CreatePatches(this, _patches);
        Stats = new WorldStats(_patches.Count);
        for (int i = 0; i < config.Food.InitialFood; i++)
            FoodSpawner.TrySpawnOne(this);

        int secondFounders = (int)Math.Round(config.Founders.Fraction * config.Organism.InitialPopulation);
        for (int i = 0; i < config.Organism.InitialPopulation; i++)
        {
            var genome = Genome.CreateInitial(config, Rng);
            bool second = i < secondFounders;
            if (second) genome = Invasion.WithOverrides(genome, config.Founders.Genes);
            var position = config.Food.Islands.Enabled
                ? FoodSpawner.RandomIslandPoint(this)
                : new Vec2(Rng.Range(0, Space.Width), Rng.Range(0, Space.Height));
            var founder = AddOrganism(position, Rng.NextAngle(), config.Organism.StartEnergy, genome, parent: null);
            if (second) founder.Lineage = Invasion.InvaderLineage;
        }
        Index.Rebuild();
    }

    public SimConfig Config { get; }
    private readonly bool _wallsOn;
    public SimRandom Rng { get; }
    public Torus Space { get; }
    public INeighbourIndex Index { get; }
    public WorldStats Stats { get; }

    /// <summary>Ticks completed so far. 0 before the first Step().</summary>
    public int Tick { get; private set; }

    /// <summary>Living organisms (dead ones are removed at the end of each tick).</summary>
    public IReadOnlyList<Organism> Organisms => _organisms;
    public IReadOnlyList<Food> Food => _food;
    public IReadOnlyList<FoodPatch> FoodPatches => _patches;
    /// <summary>Physical contests in progress.</summary>
    public IReadOnlyList<Fight> Fights => _fights;
    internal List<Fight> FightList => _fights;
    /// <summary>Contests and attacks resolved during the most recent tick.</summary>
    public IReadOnlyList<ContestRecord> ContestsThisTick => _contests;
    /// <summary>Organisms that died during the most recent tick, with cause and position.</summary>
    public IReadOnlyList<DeathRecord> DeathsThisTick => _deaths;
    /// <summary>Organisms created during the most recent tick (before the first Step: the founders).</summary>
    public IReadOnlyList<Organism> BirthsThisTick => _births;

    public int Population => _aliveCount;
    public bool IsExtinct => _aliveCount == 0;

    internal double FoodSpawnAccumulator;

    /// <summary>
    /// All energy in the arena: uneaten plants, the organisms' reserves and bodies, and the wounds of attacks still
    /// going on (the hunter eats those too if it wins). With KillValueMode.Body this can only rise when plants grow
    /// (or an invasion test adds organisms); see the energy ledger test.
    /// </summary>
    public double TotalEnergy()
    {
        double total = _food.Count * Config.Food.Value;
        foreach (var o in _organisms)
            total += Math.Max(o.Energy, 0) + o.BodyEnergy + (o.Fight is { Kind: FightKind.Attack } ? o.Wounds : 0);
        return total;
    }

    /// <summary>Advance the simulation by one fixed tick.</summary>
    public void Step()
    {
        Tick++;
        _contests.Clear();
        _deaths.Clear();
        _births.Clear();

        FoodSpawner.SpawnForTick(this);

        // Seeded shuffle so low-index organisms get no systematic advantage.
        _order.Clear();
        _order.AddRange(_organisms);
        Rng.Shuffle(_order);

        Index.Rebuild();
        foreach (var organism in _order)
        {
            Behaviour.Move(this, organism);
            Metabolism.Apply(this, organism);
            DietStats.RecordTick(this, organism);
        }

        Index.Rebuild();
        FoodContests.Resolve(this, _order);
        if (Config.Aggression.Enabled)
            Aggression.Resolve(this, _order);
        Reproduction.Apply(this, _order);

        _organisms.RemoveAll(o => !o.Alive);
        _food.RemoveAll(f => f.Consumed);
        Invasion.ApplyIfDue(this); // no-op unless invasion.enabled and this is the invasion tick
        // So queries between ticks (viewer selection, tests) see newborns.
        Index.Rebuild();
    }

    /// <summary>
    /// Index of the nearest active food patch (at its current position) within logging.patchRadius,
    /// or -1 if outside every active patch. Dormant patches attract nothing.
    /// Used for analysis attribution only; it never changes what happens in the sim.
    /// </summary>
    public int PatchIndexOf(Vec2 position)
    {
        double r2 = Config.Logging.PatchRadius * Config.Logging.PatchRadius;
        int best = -1;
        double bestDistSq = double.MaxValue;
        for (int i = 0; i < _patches.Count; i++)
        {
            if (!_patches[i].Active) continue;
            double d = Space.DistanceSquared(position, _patches[i].Position);
            if (d <= r2 && d < bestDistSq)
            {
                best = i;
                bestDistSq = d;
            }
        }
        return best;
    }

    internal PatchCounters PatchCountersAt(Vec2 position)
    {
        int patch = PatchIndexOf(position);
        return patch < 0 ? Stats.Outside : Stats.Patches[patch];
    }

    /// <summary>Nearest uneaten food within radius, ties broken by id. Null if none.</summary>
    public Food? NearestFood(Vec2 position, double radius)
    {
        Index.QueryFood(position, radius, _foodScratch);
        Food? best = null;
        double bestDistSq = double.MaxValue;
        foreach (var food in _foodScratch)
        {
            if (food.Fight != null) continue; // reserved for the two organisms fighting over it
            if (_wallsOn && Walls.Blocked(this, position, food.Position)) continue; // behind a wall
            double d = Space.DistanceSquared(position, food.Position);
            if (d < bestDistSq || (d == bestDistSq && best != null && food.Id < best.Id))
            {
                best = food;
                bestDistSq = d;
            }
        }
        return best;
    }

    /// <summary>Nearest living organism within radius that passes the filter, ties broken by id.</summary>
    public Organism? NearestOrganism(Vec2 position, double radius, Func<Organism, bool> filter)
    {
        Index.QueryOrganisms(position, radius, _organismScratch);
        Organism? best = null;
        double bestDistSq = double.MaxValue;
        foreach (var other in _organismScratch)
        {
            if (!filter(other)) continue;
            if (_wallsOn && Walls.Blocked(this, position, other.Position)) continue; // behind a wall
            double d = Space.DistanceSquared(position, other.Position);
            if (d < bestDistSq || (d == bestDistSq && best != null && other.Id < best.Id))
            {
                best = other;
                bestDistSq = d;
            }
        }
        return best;
    }

    internal Food AddFood(Vec2 position)
    {
        var food = new Food(_nextFoodId++, Space.Wrap(position));
        _food.Add(food);
        Index.Add(food);
        Stats.FoodSpawned++;
        PatchCountersAt(food.Position).FoodSpawned++;
        return food;
    }

    internal Organism AddOrganism(Vec2 position, double heading, double energy, Genome genome, Organism? parent,
                                  Organism? mate = null, double? bodyEnergy = null)
    {
        var organism = new Organism(
            _nextOrganismId++,
            parent?.Id ?? 0,
            parent == null ? 0 : Math.Max(parent.Generation, mate?.Generation ?? 0) + 1,
            Tick,
            genome,
            _wallsOn ? Walls.PlaceOrganism(this, position, parent) : Space.Wrap(position),
            heading,
            energy);
        organism.BodyEnergy = bodyEnergy ?? BodySize.ReproductionCost(this, organism);
        // Invasion lineage follows the initiating parent (sexual children of mixed pairs count as that parent's).
        if (parent != null) organism.Lineage = parent.Lineage;
        if (mate != null)
        {
            organism.MateId = mate.Id;
            mate.ChildCount++;
        }
        _organisms.Add(organism);
        _births.Add(organism);
        Index.Add(organism);
        _aliveCount++;
        if (parent != null)
        {
            parent.ChildCount++;
            Stats.Births++;
            PatchCountersAt(organism.Position).Births++;
        }
        return organism;
    }

    internal void Kill(Organism organism, DeathCause cause)
    {
        if (!organism.Alive) return;
        organism.Alive = false;
        organism.DeathCause = cause;
        _aliveCount--;
        DietStats.RecordDeath(this, organism, cause);
        _deaths.Add(new DeathRecord(Tick, organism.Id, organism.Position, cause, organism.Age, organism.ChildCount));

        if (cause == DeathCause.Background)
        {
            Stats.BackgroundDeaths++;
            return;
        }
        var patch = PatchCountersAt(organism.Position);
        if (cause == DeathCause.Starvation)
        {
            Stats.StarvationDeaths++;
            patch.StarvationDeaths++;
            return;
        }

        Stats.KilledDeaths++;
        patch.KilledDeaths++;
        switch (cause)
        {
            case DeathCause.FoodFight:
                Stats.FoodFightDeaths++;
                patch.FoodFightDeaths++;
                break;
            case DeathCause.Predated:
                Stats.PredatedDeaths++;
                patch.PredatedDeaths++;
                break;
            case DeathCause.KilledByPrey:
                Stats.KilledByPreyDeaths++;
                patch.KilledByPreyDeaths++;
                break;
        }
    }

    internal void RecordContest(ContestRecord record) => _contests.Add(record);
}
