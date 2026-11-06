using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Spatial;

namespace EvolutionSim.Sim.Tests;

public class DeterminismTests
{
    private static List<(int Id, double X, double Y, double Energy)> Run(int seed, int ticks)
    {
        var world = new World(new SimConfig { Seed = seed });
        for (int i = 0; i < ticks; i++) world.Step();
        return world.Organisms.Select(o => (o.Id, o.Position.X, o.Position.Y, o.Energy)).ToList();
    }

    [Fact]
    public void SameSeedReproducesRunExactly()
    {
        Assert.Equal(Run(42, 400), Run(42, 400));
    }

    [Fact]
    public void DifferentSeedsDiffer()
    {
        Assert.NotEqual(Run(1, 100), Run(2, 100));
    }

    [Fact]
    public void ConfigRoundTripsThroughJson()
    {
        var config = new SimConfig { Seed = 7 };
        config.Genes.Hawkishness.Mutate = false;
        var copy = SimConfig.FromJson(config.ToJson());
        Assert.Equal(config.ToJson(), copy.ToJson());
    }

    [Fact]
    public void PartialJsonKeepsNestedDefaults()
    {
        var config = SimConfig.FromJson("""{ "genes": { "hawkishness": { "mutate": false } } }""");
        Assert.False(config.Genes.Hawkishness.Mutate);
        Assert.Equal(1.0, config.Genes.Hawkishness.Max);
        Assert.Equal(60, config.Genes.SensingRadius.Initial);
    }

    [Fact]
    public void UnknownConfigKeyIsRejected()
    {
        Assert.ThrowsAny<Exception>(() => SimConfig.FromJson("""{ "fod": { } }"""));
    }
}

public class TorusTests
{
    [Fact]
    public void WrapsIntoArena()
    {
        var t = new Torus(100, 100);
        Assert.Equal(new Vec2(5, 95), t.Wrap(new Vec2(105, -5)));
    }

    [Fact]
    public void DeltaTakesShortestPathAcrossEdge()
    {
        var t = new Torus(100, 100);
        Assert.Equal(new Vec2(4, -4), t.Delta(new Vec2(98, 2), new Vec2(2, 98)));
    }
}

public class EatingTests
{
    private static SimConfig EmptyWorldConfig()
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        return c;
    }

    [Fact]
    public void DigestingOrganismIgnoresFoodUntilPauseEnds()
    {
        var config = EmptyWorldConfig();
        config.Eating.DigestTicks = 10;
        var world = new World(config);
        world.AddFood(new Vec2(500, 500));
        world.AddFood(new Vec2(500, 500));
        var organism = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 0.5, 0, 0), parent: null);

        world.Step(); // tick 1: eats one, digests until tick 11
        Assert.Single(world.Food);
        Assert.True(organism.IsDigesting(world.Tick));

        for (int i = 0; i < 9; i++) world.Step(); // ticks 2-10: food in reach but ignored
        Assert.Single(world.Food);
        Assert.Equal(-1, organism.TargetFoodId);

        for (int i = 0; i < 30; i++) world.Step(); // pause over: walks back and eats
        Assert.Empty(world.Food);
    }

    [Fact]
    public void FoodMustBeEnvelopedNotJustTouched()
    {
        var config = EmptyWorldConfig();
        config.Eating.EnvelopFraction = 1.0; // eat distance = 5 + 3 - 6 = 2
        var world = new World(config);
        var food = world.AddFood(new Vec2(500, 500));
        world.AddOrganism(new Vec2(503, 500), 0, 50, new Genome(60, 0.5, 0, 0), parent: null);

        world.Step(); // distance 2.5: bodies overlap, but not enveloped
        Assert.Contains(food, world.Food);

        for (int i = 0; i < 4; i++) world.Step();
        Assert.DoesNotContain(food, world.Food);
    }

    [Fact]
    public void TouchingIsEnoughWhenEnvelopFractionIsZero()
    {
        var config = EmptyWorldConfig();
        config.Eating.EnvelopFraction = 0.0; // eat distance = 8
        var world = new World(config);
        var food = world.AddFood(new Vec2(500, 500));
        world.AddOrganism(new Vec2(503, 500), 0, 50, new Genome(60, 0.5, 0, 0), parent: null);

        world.Step();
        Assert.DoesNotContain(food, world.Food);
    }

    [Fact]
    public void HawkTakesFoodFromDove()
    {
        var config = EmptyWorldConfig();
        var world = new World(config);
        world.AddFood(new Vec2(500, 500));
        var hawk = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 1, 0), parent: null);
        var dove = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0, 0), parent: null);

        world.Step();

        double drain = 0.05 + 0.01 * 2 * 2 + 0.0005 * 60;
        Assert.Equal(50 - drain + 20, hawk.Energy, 9);
        Assert.Equal(50 - drain, dove.Energy, 9);
        Assert.Equal(1, world.Stats.HawkDove);
    }

    [Fact]
    public void HawkHawkLoserPaysFightCost()
    {
        var config = EmptyWorldConfig();
        var world = new World(config);
        world.AddFood(new Vec2(500, 500));
        var a = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 1, 0), parent: null);
        var b = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 1, 0), parent: null);

        world.Step();

        double drain = 0.05 + 0.01 * 2 * 2 + 0.0005 * 60;
        var energies = new[] { a.Energy, b.Energy }.OrderBy(e => e).ToArray();
        Assert.Equal(50 - drain - 30, energies[0], 9);
        Assert.Equal(50 - drain + 20, energies[1], 9);
    }
}

public class PatchDepletionTests
{
    private static SimConfig OnePatch(bool depletion) => new()
    {
        Seed = 3,
        Food =
        {
            PatchCount = 1,
            SpawnRate = 1,
            InitialFood = 0,
            MaxFood = 10_000,
            Depletion = { Enabled = depletion, Capacity = 5, RespawnDelay = 10, StaggerStart = false },
        },
        Organism = { InitialPopulation = 0 },
    };

    [Fact]
    public void PatchExhaustsThenRespawnsElsewhereAfterDelay()
    {
        var world = new World(OnePatch(depletion: true));
        var patch = world.FoodPatches[0];
        var start = patch.Position;

        for (int i = 0; i < 5; i++) world.Step();
        Assert.False(patch.Active);
        Assert.Equal(5, world.Food.Count);
        Assert.Equal(1, world.Stats.PatchesExhausted);

        // Dormant: nothing spawns until the respawn tick (5 + 10 = 15).
        for (int i = 0; i < 9; i++) world.Step();
        Assert.False(patch.Active);
        Assert.Equal(5, world.Food.Count);

        world.Step();
        Assert.True(patch.Active);
        Assert.NotEqual(start, patch.Position);
        Assert.Equal(6, world.Food.Count);
        Assert.Equal(4, patch.Remaining);
    }

    [Fact]
    public void DisabledDepletionKeepsPatchesForever()
    {
        var world = new World(OnePatch(depletion: false));
        var start = world.FoodPatches[0].Position;
        for (int i = 0; i < 50; i++) world.Step();
        Assert.True(world.FoodPatches[0].Active);
        Assert.Equal(start, world.FoodPatches[0].Position);
        Assert.Equal(50, world.Food.Count);
    }

    [Fact]
    public void DormantPatchesReduceInflowInsteadOfBoostingOthers()
    {
        var config = new SimConfig
        {
            Food =
            {
                PatchCount = 4,
                SpawnRate = 4,
                InitialFood = 0,
                MaxFood = 10_000,
                Depletion = { Enabled = true, Capacity = 1_000, RespawnDelay = 1_000, StaggerStart = false },
            },
            Organism = { InitialPopulation = 0 },
        };
        var world = new World(config);
        for (int i = 0; i < 3; i++)
        {
            world.FoodPatches[i].Active = false;
            world.FoodPatches[i].RespawnTick = 1_000;
        }

        for (int i = 0; i < 100; i++) world.Step();

        // One of four patches active: 1 food/tick, not the full 4.
        Assert.Equal(100, world.Food.Count);
        Assert.Equal(900, world.FoodPatches[3].Remaining);
    }

    [Fact]
    public void StaggerStartGivesPatchesDifferentSupplies()
    {
        var config = new SimConfig { Food = { PatchCount = 32, InitialFood = 0, Depletion = { Enabled = true } } };
        var world = new World(config);
        var supplies = world.FoodPatches.Select(p => p.Remaining).ToList();
        Assert.All(supplies, r => Assert.InRange(r, 1, config.Food.Depletion.Capacity));
        Assert.True(supplies.Distinct().Count() > 10);
    }
}
