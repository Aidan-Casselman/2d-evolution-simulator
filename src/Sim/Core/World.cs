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
        Index = new BruteForceIndex(this);

        FoodSpawner.CreatePatches(this, _patches);
        for (int i = 0; i < config.Food.InitialFood; i++)
            FoodSpawner.TrySpawnOne(this);

        for (int i = 0; i < config.Organism.InitialPopulation; i++)
        {
            var genome = Genome.CreateInitial(config, Rng);
            var position = new Vec2(Rng.Range(0, Space.Width), Rng.Range(0, Space.Height));
            AddOrganism(position, Rng.NextAngle(), config.Organism.StartEnergy, genome, parent: null);
        }
    }

    public SimConfig Config { get; }
    public SimRandom Rng { get; }
    public Torus Space { get; }
    public INeighbourIndex Index { get; }
    public WorldStats Stats { get; } = new();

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

    public int Population => _aliveCount;
    public bool IsExtinct => _aliveCount == 0;

    internal double FoodSpawnAccumulator;

    /// <summary>Advance the simulation by one fixed tick.</summary>
    public void Step()
    {
        Tick++;
        _contests.Clear();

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
        }

        Index.Rebuild();
        FoodContests.Resolve(this, _order);
        if (Config.Aggression.Enabled)
            Aggression.Resolve(this, _order);
        Reproduction.Apply(this, _order);

        _organisms.RemoveAll(o => !o.Alive);
        _food.RemoveAll(f => f.Consumed);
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
        Stats.FoodSpawned++;
        return food;
    }

    internal Organism AddOrganism(Vec2 position, double heading, double energy, Genome genome, Organism? parent)
    {
        var organism = new Organism(
            _nextOrganismId++,
            parent?.Id ?? 0,
            parent == null ? 0 : parent.Generation + 1,
            Tick,
            genome,
            Space.Wrap(position),
            heading,
            energy);
        _organisms.Add(organism);
        _aliveCount++;
        if (parent != null)
        {
            parent.ChildCount++;
            Stats.Births++;
        }
        return organism;
    }

    internal void Kill(Organism organism, DeathCause cause)
    {
        if (!organism.Alive) return;
        organism.Alive = false;
        organism.DeathCause = cause;
        _aliveCount--;
        if (cause == DeathCause.Starvation) Stats.StarvationDeaths++;
        else Stats.KilledDeaths++;
    }

    internal void RecordContest(ContestRecord record) => _contests.Add(record);
}
