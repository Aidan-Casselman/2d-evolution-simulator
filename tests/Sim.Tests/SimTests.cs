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

public class SpatialIndexTests
{
    [Fact]
    public void GridQueriesMatchBruteForce()
    {
        var config = new SimConfig { Seed = 3 };
        config.Spatial.CellSize = 40;
        var world = new World(config);
        for (int i = 0; i < 200; i++) world.Step();

        var grid = new SpatialHashGrid(world, 40);
        var brute = new BruteForceIndex(world);
        grid.Rebuild();

        var rng = new SimRandom(99);
        var gridOrganisms = new List<Organism>();
        var bruteOrganisms = new List<Organism>();
        var gridFood = new List<Food>();
        var bruteFood = new List<Food>();
        for (int i = 0; i < 2000; i++)
        {
            // Include points near and on the wrap edges, and radii up to larger than the arena.
            var p = new Vec2(rng.Range(-1, 1001), rng.Range(-1, 1001));
            p = world.Space.Wrap(p);
            double r = i % 50 == 0 ? 700 : rng.Range(0, 160);

            grid.QueryOrganisms(p, r, gridOrganisms);
            brute.QueryOrganisms(p, r, bruteOrganisms);
            Assert.Equal(bruteOrganisms.Select(o => o.Id).Order(), gridOrganisms.Select(o => o.Id).Order());

            grid.QueryFood(p, r, gridFood);
            brute.QueryFood(p, r, bruteFood);
            Assert.Equal(bruteFood.Select(f => f.Id).Order(), gridFood.Select(f => f.Id).Order());
        }
    }

    [Fact]
    public void GridAndBruteForceProduceIdenticalRuns()
    {
        static List<(int, double, double, double)> Run(SpatialIndexKind kind)
        {
            var config = new SimConfig { Seed = 11 };
            config.Spatial.Index = kind;
            var world = new World(config);
            for (int i = 0; i < 600; i++) world.Step();
            return world.Organisms.Select(o => (o.Id, o.Position.X, o.Position.Y, o.Energy)).ToList();
        }

        Assert.Equal(Run(SpatialIndexKind.BruteForce), Run(SpatialIndexKind.Grid));
    }
}

public class PatchAttributionTests
{
    [Fact]
    public void PatchCountersAddUpToGlobalCounters()
    {
        var world = new World(new SimConfig { Seed = 5 });
        for (int i = 0; i < 1000; i++) world.Step();

        var s = world.Stats;
        var all = s.Patches.Append(s.Outside).ToList();
        Assert.Equal(s.Births, all.Sum(p => p.Births));
        Assert.Equal(s.StarvationDeaths, all.Sum(p => p.StarvationDeaths));
        Assert.Equal(s.KilledDeaths, all.Sum(p => p.KilledDeaths));
        Assert.Equal(s.FoodSpawned, all.Sum(p => p.FoodSpawned));
        Assert.Equal(s.FoodEaten, all.Sum(p => p.FoodEaten));
        Assert.Equal(s.FoodContests, all.Sum(p => p.FoodContests));
        Assert.Equal(s.HawkHawk + s.HawkDove + s.DoveDove, all.Sum(p => p.HawkHawk + p.HawkDove + p.DoveDove));
    }

    [Fact]
    public void PatchIndexIsNearestPatchWithinRadius()
    {
        var world = new World(new SimConfig { Seed = 5 });
        var patch = world.FoodPatches[2];
        Assert.Equal(2, world.PatchIndexOf(patch));
        Assert.Equal(-1, new World(new SimConfig { Food = { PatchCount = 0 } }).PatchIndexOf(patch));
    }
}

public class ConfigOverrideTests
{
    [Fact]
    public void OverridesSetNestedValuesAndEnums()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse("""{ "food": { "spawnRate": 1.5 } }""")!.AsObject();
        ConfigOverrides.Apply(root, "food.SPAWNRATE=2.5");
        ConfigOverrides.Apply(root, "genes.hawkishnessInit=Binary");
        ConfigOverrides.Apply(root, "seed=9");
        var config = SimConfig.FromJson(root.ToJsonString());

        Assert.Equal(2.5, config.Food.SpawnRate);
        Assert.Equal(HawkishnessInit.Binary, config.Genes.HawkishnessInit);
        Assert.Equal(9, config.Seed);
        Assert.Equal(8, config.Food.PatchCount); // untouched values keep their defaults
    }

    [Fact]
    public void OverrideWithTypoFailsLoudly()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse("{}")!.AsObject();
        ConfigOverrides.Apply(root, "food.spawnRat=2");
        Assert.ThrowsAny<Exception>(() => SimConfig.FromJson(root.ToJsonString()));
    }
}
