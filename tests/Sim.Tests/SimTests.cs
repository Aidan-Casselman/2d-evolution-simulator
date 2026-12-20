using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Rules;
using EvolutionSim.Sim.Spatial;
using EvolutionSim.Sim.Strategies;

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

    /// <summary>
    /// Hunting queries organisms mid-movement, while the grid still holds start-of-tick cells.
    /// The one-cell padding must cover that, so runs with every mechanic on stay identical.
    /// </summary>
    [Fact]
    public void GridMatchesBruteForceWithDepletionPhysicalContestsAndPredation()
    {
        static List<(int, double, double, double)> Run(SpatialIndexKind kind)
        {
            var config = new SimConfig { Seed = 13 };
            config.Spatial.Index = kind;
            config.Food.Depletion.Enabled = true;
            config.Eating.DigestTicks = 10;
            config.Contest.Mode = ContestMode.Physical;
            config.Aggression.Enabled = true;
            config.Genes.Aggression.Initial = 0.5;
            var world = new World(config);
            for (int i = 0; i < 1500; i++) world.Step();
            Assert.True(world.Stats.Attacks > 0 && world.Stats.FoodContests > 0);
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
        var patch = world.FoodPatches[2].Position;
        Assert.Equal(2, world.PatchIndexOf(patch));
        Assert.Equal(-1, new World(new SimConfig { Food = { PatchCount = 0 } }).PatchIndexOf(patch));
    }

    [Fact]
    public void DormantPatchAttractsNothing()
    {
        var world = new World(new SimConfig { Seed = 5 });
        var patch = world.FoodPatches[2];
        patch.Active = false;
        Assert.NotEqual(2, world.PatchIndexOf(patch.Position));
    }

    [Fact]
    public void PatchCountersAddUpWithDepletionPhysicalContestsAndPredation()
    {
        var config = new SimConfig { Seed = 7 };
        config.Food.Depletion.Enabled = true;
        config.Contest.Mode = ContestMode.Physical;
        config.Aggression.Enabled = true;
        config.Genes.Aggression.Initial = 0.4;
        var world = new World(config);
        for (int i = 0; i < 1500; i++) world.Step();

        var s = world.Stats;
        var all = s.Patches.Append(s.Outside).ToList();
        Assert.True(s.PatchesExhausted > 0 && s.FoodContests > 0 && s.Attacks > 0); // all mechanics exercised
        Assert.Equal(s.Births, all.Sum(p => p.Births));
        Assert.Equal(s.StarvationDeaths, all.Sum(p => p.StarvationDeaths));
        Assert.Equal(s.KilledDeaths, all.Sum(p => p.KilledDeaths));
        Assert.Equal(s.FoodSpawned, all.Sum(p => p.FoodSpawned));
        Assert.Equal(s.FoodEaten, all.Sum(p => p.FoodEaten));
        Assert.Equal(s.FoodContests, all.Sum(p => p.FoodContests));
        Assert.Equal(s.OwnerWins, all.Sum(p => p.OwnerWins));
        Assert.Equal(s.IntruderWins, all.Sum(p => p.IntruderWins));
        Assert.Equal(s.NoWinner, all.Sum(p => p.NoWinner));
        Assert.Equal(s.FoodFightDeaths, all.Sum(p => p.FoodFightDeaths));
        Assert.Equal(s.PredatedDeaths, all.Sum(p => p.PredatedDeaths));
        Assert.Equal(s.KilledByPreyDeaths, all.Sum(p => p.KilledByPreyDeaths));
        // Every non-starvation death has exactly one specific cause.
        Assert.Equal(s.KilledDeaths, s.FoodFightDeaths + s.PredatedDeaths + s.KilledByPreyDeaths);
        Assert.True(s.FoodFightDeaths > 0 && s.PredatedDeaths > 0);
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
        Assert.Equal(new SimConfig().Food.PatchCount, config.Food.PatchCount); // untouched values keep their defaults
    }

    [Fact]
    public void OverrideWithTypoFailsLoudly()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse("{}")!.AsObject();
        ConfigOverrides.Apply(root, "food.spawnRat=2");
        Assert.ThrowsAny<Exception>(() => SimConfig.FromJson(root.ToJsonString()));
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

public class PhysicalContestTests
{
    // Sigmoid(+50) is 1 and Sigmoid(-50) is ~0, so these weights make the hold/leave choice certain.
    private static readonly HoldWeights AlwaysHold = new(50, 0, 0, 0, 0);
    private static readonly HoldWeights AlwaysLeave = new(-50, 0, 0, 0, 0);

    private static SimConfig Config()
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Contest.Mode = ContestMode.Physical;
        c.Contest.Physical.EnergyStrength = 0; // symmetric damage keeps the arithmetic easy
        c.Contest.Physical.DamagePerTick = 5;
        return c;
    }

    /// <summary>Owner sits on the food; intruder is 4 units away (outside eat distance, inside contest range).</summary>
    private static (World World, Food Food, Organism Owner, Organism Intruder) Setup(
        HoldWeights owner, HoldWeights intruder, double ownerEnergy = 50, double intruderEnergy = 50)
    {
        var world = new World(Config());
        var food = world.AddFood(new Vec2(500, 500));
        var o = world.AddOrganism(new Vec2(500, 500), 0, ownerEnergy, new Genome(60, 0.5, 0, 0, owner), parent: null);
        var i = world.AddOrganism(new Vec2(504, 500), Math.PI, intruderEnergy, new Genome(60, 0.5, 0, 0, intruder), parent: null);
        world.Step(); // tick 1: owner reaches the food, intruder is there too -> fight starts, nobody eats yet
        return (world, food, o, i);
    }

    [Fact]
    public void ArrivingTogetherStartsAFightAndReservesTheFood()
    {
        var (world, food, owner, intruder) = Setup(AlwaysHold, AlwaysHold);
        Assert.Single(world.Fights);
        Assert.Same(owner, world.Fights[0].Owner);
        Assert.Same(intruder, world.Fights[0].Intruder);
        Assert.Contains(food, world.Food);
        Assert.Null(world.NearestFood(food.Position, 50)); // nobody else can target it
    }

    [Fact]
    public void WhoeverHoldsWhenTheOtherLeavesEats()
    {
        var (world, food, owner, intruder) = Setup(AlwaysLeave, AlwaysHold);
        double before = intruder.Energy;
        world.Step();

        Assert.Empty(world.Fights);
        Assert.DoesNotContain(food, world.Food);
        Assert.Equal(1, world.Stats.IntruderWins);
        Assert.True(owner.IsRetreating(world.Tick));
        Assert.True(intruder.Energy > before + 15); // +20 food, minus one tick of metabolism
    }

    [Fact]
    public void BothLeavingLeavesTheFoodUneaten()
    {
        var (world, food, owner, intruder) = Setup(AlwaysLeave, AlwaysLeave);
        world.Step();

        Assert.Empty(world.Fights);
        Assert.Contains(food, world.Food);
        Assert.Null(food.Fight);
        Assert.Equal(1, world.Stats.NoWinner);
        Assert.True(owner.IsRetreating(world.Tick) && intruder.IsRetreating(world.Tick));
    }

    [Fact]
    public void BothHoldingFightUntilTheWeakerDies()
    {
        var (world, food, owner, intruder) = Setup(AlwaysHold, AlwaysHold, ownerEnergy: 50, intruderEnergy: 12);
        for (int i = 0; i < 10 && world.Fights.Count > 0; i++) world.Step();

        Assert.False(intruder.Alive);
        Assert.True(owner.Alive);
        Assert.DoesNotContain(food, world.Food);
        Assert.Equal(1, world.Stats.OwnerWins);
        Assert.True(world.Stats.FightExchanges >= 2);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(0.5)]
    public void OwnerDamageFactorScalesOnlyTheOwnersHits(double factor)
    {
        var (world, _, owner, intruder) = Setup(AlwaysHold, AlwaysHold);
        world.Config.Contest.Physical.OwnerDamageFactor = factor;
        double ownerBefore = owner.Energy, intruderBefore = intruder.Energy;
        world.Step(); // one round: both hold, both hit

        // Same metabolism on both sides, so the difference in losses is all damage: 5 * factor vs 5.
        double ownerLoss = ownerBefore - owner.Energy, intruderLoss = intruderBefore - intruder.Energy;
        Assert.Equal(5 * factor - 5, intruderLoss - ownerLoss, 6);
        Assert.Single(world.Fights);
    }

    [Fact]
    public void MatrixModeNeverStartsFights()
    {
        var config = new SimConfig { Seed = 5 };
        var world = new World(config);
        for (int i = 0; i < 300; i++) world.Step();
        Assert.True(world.Stats.FoodContests > 0);
        Assert.Empty(world.Fights);
        Assert.Equal(0, world.Stats.FightExchanges);
    }

    [Fact]
    public void PhysicalModeIsDeterministic()
    {
        static (int, long, long, long) Run()
        {
            var config = new SimConfig { Seed = 9 };
            config.Contest.Mode = ContestMode.Physical;
            var world = new World(config);
            for (int i = 0; i < 400; i++) world.Step();
            return (world.Population, world.Stats.OwnerWins, world.Stats.IntruderWins, world.Stats.FightExchanges);
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void StrongerOrganismHitsHarderWhenEnergyStrengthIsOn()
    {
        var cfg = new PhysicalContestConfig { DamagePerTick = 2, EnergyStrength = 1 };
        Assert.Equal(4, PhysicalContests.Damage(cfg, 80, 40), 6);
        Assert.Equal(1, PhysicalContests.Damage(cfg, 40, 80), 6);
    }
}

public class PredationTests
{
    private static readonly HoldWeights AlwaysFight = new(50, 0, 0, 0, 0);
    private static readonly HoldWeights NeverFight = new(-50, 0, 0, 0, 0);

    private static SimConfig Config()
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Aggression.Enabled = true;
        c.Aggression.EnergyStrength = 0; // symmetric damage keeps the arithmetic easy
        c.Aggression.DamagePerTick = 5;
        c.Eating.DigestTicks = 10;
        return c;
    }

    private static Genome Hunter(HoldWeights combat, double speed = 2) => new(60, speed, 0.5, 1.0, default, combat);
    private static Genome Grazer(HoldWeights combat, double speed = 2) => new(60, speed, 0.5, 0.0, default, combat);

    [Theory]
    [InlineData(0.0, false)]
    [InlineData(0.2, false)]
    [InlineData(0.6, false)]
    [InlineData(0.7, true)]
    [InlineData(1.0, true)]
    public void AggressionSetsThePreferenceBetweenPreyAndFood(double aggression, bool hunts)
    {
        // Prey 20 away, food 10 away: hunt only if 20 * (1 - a) < 10 * a, i.e. a > 2/3.
        var world = new World(Config());
        var food = world.AddFood(new Vec2(510, 500));
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0.5, aggression), null);
        var prey = world.AddOrganism(new Vec2(500, 520), 0, 50, Grazer(default), null);

        Assert.Equal(hunts ? prey : null, Behaviour.ChoosePrey(world, hunter, food));
    }

    [Fact]
    public void DirectKinAreSpared()
    {
        var world = new World(Config());
        var parent = world.AddOrganism(new Vec2(500, 500), 0, 50, Hunter(AlwaysFight), null);
        var child = world.AddOrganism(new Vec2(505, 500), 0, 50, Hunter(AlwaysFight), parent);
        Assert.Null(Behaviour.ChoosePrey(world, parent, null));
        Assert.Null(Behaviour.ChoosePrey(world, child, null));

        world.Config.Aggression.SpareDirectKin = false;
        Assert.Same(child, Behaviour.ChoosePrey(world, parent, null));
    }

    [Fact]
    public void HunterKillsAndEatsPreyThatFightsBackAndLoses()
    {
        var world = new World(Config());
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 12, Grazer(AlwaysFight), null);

        for (int i = 0; i < 10 && prey.Alive; i++) world.Step();

        Assert.False(prey.Alive);
        Assert.True(hunter.Alive);
        Assert.Equal(1, world.Stats.PredationKills);
        Assert.Equal(DeathCause.Predated, prey.DeathCause);
        Assert.Equal(1, world.Stats.PredatedDeaths);
        Assert.True(hunter.IsDigesting(world.Tick));
        // Took ~3 hits of 5 and ate 2 x 20: clearly ahead of where it started despite the damage.
        Assert.True(hunter.Energy > 60 + 2 * 20 - 3 * 5 - 2);
    }

    [Fact]
    public void AmbushKillsWeakPreyBeforeItCanReact()
    {
        var world = new World(Config());
        world.Config.Aggression.AmbushHits = 3; // 3 x 5 = 15 > 12
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 12, Grazer(AlwaysFight), null);

        world.Step(); // the attack starts, and the ambush kills at once

        Assert.False(prey.Alive);
        Assert.Equal(DeathCause.Predated, prey.DeathCause);
        Assert.Equal(1, world.Stats.PredationKills);
        Assert.Equal(1, world.Stats.AmbushKills);
        Assert.Null(hunter.Fight);
        Assert.True(hunter.IsDigesting(world.Tick));
        Assert.True(hunter.Energy > 60 + 2 * 20 - 1); // no damage taken, ate 2 x 20
        world.Step(); // the ended fight is cleared and nothing else happens
        Assert.Empty(world.Fights);
    }

    [Fact]
    public void AmbushHurtsStrongPreyAndTheFightGoesOn()
    {
        var world = new World(Config());
        world.Config.Aggression.AmbushHits = 2;
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);
        var control = new World(Config());
        control.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight), null);
        var controlPrey = control.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);

        world.Step();
        control.Step();

        Assert.True(prey.Alive);
        Assert.NotNull(prey.Fight);
        Assert.Equal(controlPrey.Energy - 2 * 5, prey.Energy, 6); // exactly the two free hits
        Assert.Equal(0, world.Stats.AmbushKills);
        Assert.Equal(60 - hunter.Energy, 60 - control.Organisms.First(o => o.Id == hunter.Id).Energy, 6);
    }

    [Theory]
    [InlineData(0.0, 1.0, 5.0)]   // no bonus: one ambush hit of 5
    [InlineData(1.0, 1.0, 10.0)]  // carnivore with bonus 1 hits twice as hard
    [InlineData(1.0, 0.5, 7.5)]   // half-carnivore: 1 + 0.5
    [InlineData(3.0, 0.0, 5.0)]   // a herbivore gets nothing from the bonus
    public void HuntingBonusScalesAttackDamageWithDiet(double bonus, double diet, double expected)
    {
        var config = Config();
        config.Diet.Enabled = true;
        config.Diet.HuntingBonus = bonus;
        config.Aggression.AmbushHits = 1; // one measurable hit the moment the attack starts
        var world = new World(config);
        world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0.5, 1.0, default, AlwaysFight, Diet: diet), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);
        var control = new World(Config());
        control.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight), null);
        var controlPrey = control.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);

        world.Step();
        control.Step(); // same metabolism, no ambush: the difference is the hit

        Assert.Equal(expected, controlPrey.Energy - prey.Energy, 6);
    }

    [Theory]
    [InlineData(2.0, 1.0, true)]   // twice the prey's size: overpowered at once
    [InlineData(1.5, 1.0, true)]   // exactly the ratio
    [InlineData(1.5, 1.2, false)]  // only 1.25 x: an ordinary fight
    public void BigHunterOneShotsMuchSmallerPrey(double hunterSize, double preySize, bool killed)
    {
        var config = Config();
        config.Size.Enabled = true;
        config.Aggression.OneShotSizeRatio = 1.5;
        var world = new World(config);
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0.5, 1.0, default, AlwaysFight, Size: hunterSize), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 200, new Genome(60, 2, 0.5, 0.0, default, AlwaysFight, Size: preySize), null);

        world.Step();

        Assert.Equal(!killed, prey.Alive);
        Assert.Equal(killed ? 1 : 0, world.Stats.OneShotKills);
        if (killed) Assert.True(hunter.IsDigesting(world.Tick));
        else Assert.NotNull(prey.Fight);
    }

    [Fact]
    public void OneShotNeedsSizeAndHuntingBonusNeedsDiet()
    {
        var a = Config();
        a.Aggression.OneShotSizeRatio = 1.5;
        Assert.Throws<InvalidOperationException>(() => new World(a));
        var b = Config();
        b.Diet.HuntingBonus = 1;
        Assert.Throws<InvalidOperationException>(() => new World(b));
    }

    [Fact]
    public void DefenderCanKillAndEatTheAttacker()
    {
        var world = new World(Config());
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 12, Hunter(AlwaysFight), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);

        for (int i = 0; i < 10 && hunter.Alive; i++) world.Step();

        Assert.False(hunter.Alive);
        Assert.Equal(1, world.Stats.DefenderKills);
        Assert.True(prey.Energy > 60);
    }

    [Fact]
    public void FleeingPreyTakesOneHitThenRunsAndFasterPreyGetsAway()
    {
        var world = new World(Config());
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(AlwaysFight, speed: 1), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(NeverFight, speed: 4), null);

        world.Step(); // attack starts
        Assert.NotNull(prey.Fight);
        world.Step(); // prey flees, takes the parting hit
        Assert.Null(prey.Fight);
        Assert.True(prey.IsFleeing(world.Tick));
        Assert.Equal(1, world.Stats.Escapes);
        Assert.True(prey.Energy < 60 - 5 + 0.01 && prey.Energy > 60 - 5 - 1); // one hit plus metabolism

        for (int i = 0; i < 10; i++) world.Step();
        Assert.True(prey.Alive);
        Assert.Equal(1, world.Stats.Attacks); // never caught again
        Assert.True(world.Space.DistanceSquared(hunter.Position, prey.Position) > 20 * 20);
    }

    [Fact]
    public void AttackerThatGivesUpDoesNoDamage()
    {
        var world = new World(Config());
        world.AddOrganism(new Vec2(500, 500), 0, 60, Hunter(NeverFight), null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 60, Grazer(AlwaysFight), null);

        world.Step();
        world.Step();
        Assert.Equal(1, world.Stats.AttacksAbandoned);
        Assert.Equal(0, world.Stats.FightExchanges);
        Assert.True(prey.Energy > 59);
    }

    [Fact]
    public void DisabledAggressionNeverHunts()
    {
        var config = new SimConfig { Seed = 4 };
        config.Genes.Aggression.Initial = 1.0; // everyone maximally aggressive, but the toggle is off
        var world = new World(config);
        for (int i = 0; i < 200; i++) world.Step();
        Assert.Equal(0, world.Stats.Attacks);
        Assert.All(world.Organisms, o => Assert.Equal(-1, o.TargetPreyId));
    }

    [Fact]
    public void PredationIsDeterministic()
    {
        static (int, long, long, long) Run()
        {
            var config = new SimConfig { Seed = 11 };
            config.Aggression.Enabled = true;
            config.Genes.Aggression.Initial = 0.6;
            var world = new World(config);
            for (int i = 0; i < 300; i++) world.Step();
            return (world.Population, world.Stats.Attacks, world.Stats.PredationKills, world.Stats.Escapes);
        }
        var first = Run();
        Assert.True(first.Item2 > 0); // attacks actually happened
        Assert.Equal(first, Run());
    }
}

public class DeathCauseTests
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
    public void StarvationIsRecordedWithPosition()
    {
        var world = new World(EmptyWorldConfig());
        var o = world.AddOrganism(new Vec2(300, 300), 0, 0.01, new Genome(60, 2, 0, 0), parent: null);

        world.Step();

        Assert.False(o.Alive);
        Assert.Equal(DeathCause.Starvation, o.DeathCause);
        var death = Assert.Single(world.DeathsThisTick);
        Assert.Equal((o.Id, DeathCause.Starvation, o.Position), (death.OrganismId, death.Cause, death.Position));
        Assert.Equal(0, world.Stats.KilledDeaths);
    }

    [Fact]
    public void LosingAHawkHawkContestToDeathIsAFoodFightDeath()
    {
        var world = new World(EmptyWorldConfig()); // matrix mode by default, C = 30
        world.AddFood(new Vec2(500, 500));
        var a = world.AddOrganism(new Vec2(500, 500), 0, 20, new Genome(60, 2, 1, 0), parent: null);
        var b = world.AddOrganism(new Vec2(500, 500), 0, 20, new Genome(60, 2, 1, 0), parent: null);

        world.Step();

        var loser = a.Alive ? b : a;
        Assert.False(loser.Alive);
        Assert.Equal(DeathCause.FoodFight, loser.DeathCause);
        Assert.Equal(1, world.Stats.FoodFightDeaths);
        Assert.Equal(1, world.Stats.KilledDeaths);
        Assert.Equal(loser.Id, Assert.Single(world.DeathsThisTick).OrganismId);
    }

    [Fact]
    public void DeathsThisTickIsClearedEachTick()
    {
        var world = new World(EmptyWorldConfig());
        world.AddOrganism(new Vec2(300, 300), 0, 0.01, new Genome(60, 2, 0, 0), parent: null);
        world.Step();
        Assert.Single(world.DeathsThisTick);
        world.Step();
        Assert.Empty(world.DeathsThisTick);
    }
}

public class LifeLogTests
{
    [Fact]
    public void BirthsAndDeathsAccountForEveryOrganism()
    {
        var config = new SimConfig { Seed = 9 };
        config.Contest.Mode = ContestMode.Physical;
        config.Aggression.Enabled = true;
        config.Genes.Aggression.Initial = 0.3;
        var world = new World(config);

        var born = new HashSet<int>(world.BirthsThisTick.Select(o => o.Id));
        Assert.Equal(config.Organism.InitialPopulation, born.Count); // founders
        var died = new HashSet<int>();
        for (int i = 0; i < 1500; i++)
        {
            world.Step();
            foreach (var o in world.BirthsThisTick)
            {
                Assert.True(born.Add(o.Id));
                Assert.True(born.Contains(o.ParentId)); // every parent was logged before its child
            }
            foreach (var d in world.DeathsThisTick)
                Assert.True(died.Add(d.OrganismId) && born.Contains(d.OrganismId));
        }

        Assert.Equal(config.Organism.InitialPopulation + world.Stats.Births, born.Count);
        Assert.Equal(world.Stats.StarvationDeaths + world.Stats.KilledDeaths, died.Count);
        // Everyone born is either dead or alive now.
        Assert.Equal(born.Count, died.Count + world.Population);
    }
}

public class BodySizeTests
{
    private static SimConfig SizedEmptyWorld()
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Size.Enabled = true;
        return c;
    }

    private static readonly HoldWeights AlwaysHold = new(50, 0, 0, 0, 0);

    [Fact]
    public void SizeOffMeansSizeOneEverywhere()
    {
        var config = new SimConfig { Seed = 4 };
        config.Genes.Size.Initial = 1.5; // ignored while size is off
        var world = new World(config);
        Assert.All(world.Organisms, o => Assert.Equal(1.0, o.Genome.Size));
        Assert.All(world.Organisms, o => Assert.Equal(config.Organism.BodyRadius, BodySize.Radius(world, o)));
    }

    [Fact]
    public void BiggerOrganismHitsHarderInAFoodFight()
    {
        var config = SizedEmptyWorld();
        config.Contest.Mode = ContestMode.Physical;
        config.Contest.Physical.EnergyStrength = 0; // isolate size: damage = 2 * (z_self / z_opp)
        var world = new World(config);
        world.AddFood(new Vec2(500, 500));
        var big = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0, 0, AlwaysHold, default, 2.0), parent: null);
        var small = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0, 0, AlwaysHold, default, 1.0), parent: null);

        world.Step(); // fight starts
        world.Step(); // first exchange

        double bigCost = Metabolism.CostPerTick(world, big.Genome), smallCost = Metabolism.CostPerTick(world, small.Genome);
        Assert.Equal(1.0, 50 - 2 * bigCost - big.Energy, 6);     // took 2 * (1/2)
        Assert.Equal(4.0, 50 - 2 * smallCost - small.Energy, 6); // took 2 * (2/1)
    }

    [Fact]
    public void MetabolismScalesWithSize()
    {
        var world = new World(SizedEmptyWorld());
        var g = new Genome(60, 2, 0, 0, default, default, 2.0);
        double expected = 0.05 * Math.Pow(2, 0.75) + 0.01 * 2 * 2 * 2 + 0.0005 * 60;
        Assert.Equal(expected, Metabolism.CostPerTick(world, g), 12);
    }

    [Fact]
    public void BiggerBodyEnvelopsFoodFromFurtherAway()
    {
        var world = new World(SizedEmptyWorld());
        var big = world.AddOrganism(new Vec2(0, 0), 0, 50, new Genome(60, 2, 0, 0, default, default, 2.0), parent: null);
        var normal = world.AddOrganism(new Vec2(0, 0), 0, 50, new Genome(60, 2, 0, 0, default, default, 1.0), parent: null);
        Assert.Equal(2.0, BodySize.EatDistance(world, normal), 12); // 5 + 3 - 6
        Assert.Equal(7.0, BodySize.EatDistance(world, big), 12);    // 10 + 3 - 6
    }

    [Fact]
    public void ReproductionThresholdAndCostScaleWithSize()
    {
        var config = SizedEmptyWorld();
        config.Mutation.SigmaFraction = 0;
        var world = new World(config);
        var parent = world.AddOrganism(new Vec2(500, 500), 0, 190, new Genome(60, 2, 0, 0, default, default, 2.0), parent: null);

        world.Step(); // 190 - metabolism < 200: no split yet
        Assert.Equal(1, world.Population);

        parent.Energy = 230;
        world.Step();
        Assert.Equal(2, world.Population);
        double afterMetabolism = 230 - Metabolism.CostPerTick(world, parent.Genome);
        Assert.Equal((afterMetabolism - 20) / 2, parent.Energy, 9); // cost 10 * 2
    }

    [Fact]
    public void SizeRangeThatCannotEatIsRejected()
    {
        var config = new SimConfig();
        config.Size.Enabled = true;
        config.Genes.Size.Min = 0.5; // radius 2.5 < food radius 3: can never envelop food
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class PerGeneMutationTests
{
    [Fact]
    public void GeneSigmaOverridesGlobalRate()
    {
        var config = new SimConfig();
        config.Organism.InitialPopulation = 0;
        config.Food.InitialFood = 0;
        config.Food.SpawnRate = 0;
        config.Mutation.SigmaFraction = 0.05;
        config.Genes.Speed.SigmaFraction = 0;       // frozen despite the 5% global rate
        config.Genes.Hawkishness.SigmaFraction = 0.2; // much larger than global
        var world = new World(config);
        var parent = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0.5, 0), parent: null);

        var children = Enumerable.Range(0, 400).Select(_ => Mutation.Mutate(parent.Genome, world)).ToList();

        Assert.All(children, c => Assert.Equal(2.0, c.Speed));
        double hawkSd = Math.Sqrt(children.Average(c => (c.Hawkishness - 0.5) * (c.Hawkishness - 0.5)));
        double sensingSd = Math.Sqrt(children.Average(c => (c.SensingRadius - 60) * (c.SensingRadius - 60)));
        Assert.InRange(hawkSd, 0.15, 0.25);          // ~0.2 * range 1 (a little less from clamping)
        Assert.InRange(sensingSd / 130, 0.04, 0.06); // global 5% of range 130
    }
}

public class DietTests
{
    private static SimConfig DietEmptyWorld(double shape = 1)
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Diet.Enabled = true;
        c.Diet.Shape = shape;
        return c;
    }

    [Fact]
    public void DietOffMeansNoTradeOff()
    {
        var config = new SimConfig { Seed = 4 };
        config.Genes.Diet.Initial = 0.8; // ignored while diet is off
        var world = new World(config);
        Assert.All(world.Organisms, o => Assert.Equal(0.0, o.Genome.Diet));
        var o = world.Organisms[0];
        Assert.Equal(20.0, Diet.PlantGain(world, o, 20));
        Assert.Equal(40.0, Diet.MeatGain(world, o, 40));
    }

    [Theory]
    [InlineData(0.0, 1.0, 20.0, 0.0)]   // herbivore: all of the plant, none of the meat
    [InlineData(1.0, 1.0, 0.0, 40.0)]   // carnivore: the reverse
    [InlineData(0.5, 1.0, 10.0, 20.0)]  // linear trade-off: half of each
    [InlineData(0.5, 2.0, 5.0, 10.0)]   // convex trade-off: generalists get a quarter of each
    public void GainsFollowTheTradeOff(double diet, double shape, double plant, double meat)
    {
        var world = new World(DietEmptyWorld(shape));
        var o = world.AddOrganism(new Vec2(0, 0), 0, 50, new Genome(60, 2, 0, 0, Diet: diet), parent: null);
        Assert.Equal(plant, Diet.PlantGain(world, o, 20), 12);
        Assert.Equal(meat, Diet.MeatGain(world, o, 40), 12);
    }

    [Fact]
    public void EatingFoodUsesPlantEfficiency()
    {
        var world = new World(DietEmptyWorld());
        world.AddFood(new Vec2(500, 500));
        var o = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0, 0, Diet: 0.75), parent: null);
        world.Step();
        double cost = 0.05 + 0.01 * 4 + 0.0005 * 60;
        Assert.Equal(50 - cost + 20 * 0.25, o.Energy, 9);
    }

    [Fact]
    public void CarnivoreGainsMeatFromAKill()
    {
        var config = DietEmptyWorld();
        config.Contest.Mode = ContestMode.Physical;
        config.Aggression.Enabled = true;
        var world = new World(config);
        var alwaysFight = new HoldWeights(50, 0, 0, 0, 0);
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0, 1, default, alwaysFight, Diet: 1.0), parent: null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 3, new Genome(60, 2, 0, 0, default, alwaysFight), parent: null);

        double before = 0;
        for (int i = 0; i < 10 && prey.Alive; i++)
        {
            before = hunter.Energy;
            world.Step();
        }

        Assert.False(prey.Alive);
        Assert.Equal(DeathCause.Predated, prey.DeathCause);
        // The tick of the kill: lost some energy to damage/metabolism, gained the full 2V = 40 of meat.
        Assert.InRange(hunter.Energy - before, 30, 40);
    }

    [Fact]
    public void DietRangeOutsideZeroOneIsRejected()
    {
        var config = new SimConfig();
        config.Genes.Diet.Max = 1.5;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class KillValueTests
{
    private static World PredationWorld(KillValueMode mode, double multiplier, bool size = false)
    {
        var config = new SimConfig();
        config.Organism.InitialPopulation = 0;
        config.Food.InitialFood = 0;
        config.Food.SpawnRate = 0;
        config.Contest.Mode = ContestMode.Physical;
        config.Aggression.Enabled = true;
        config.Aggression.KillValue = mode;
        config.Aggression.KillEnergyMultiplier = multiplier;
        config.Size.Enabled = size;
        return new World(config);
    }

    [Theory]
    [InlineData(KillValueMode.Fixed, 2.0, 40.0)] // 2 x V, whatever the prey carried
    [InlineData(KillValueMode.Prey, 1.0, 22.0)]  // 1 x (12 energy when the attack began + reproduction cost 10)
    [InlineData(KillValueMode.Prey, 0.5, 11.0)]
    public void MeatValueFollowsTheMode(KillValueMode mode, double multiplier, double meat)
    {
        var world = PredationWorld(mode, multiplier);
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0, 1), parent: null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 12, new Genome(60, 2, 0, 0), parent: null);
        var fight = new Fight(FightKind.Attack, hunter, prey, food: null, startTick: 0);
        prey.Energy = 0; // dead: the value comes from what it carried when the attack began

        Assert.Equal(meat, Aggression.MeatValue(world, fight, prey), 9);
    }

    [Fact]
    public void BigPreyIsWorthMoreInPreyMode()
    {
        var world = PredationWorld(KillValueMode.Prey, 1.0, size: true);
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0, 1), parent: null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 30, new Genome(60, 2, 0, 0, Size: 2.0), parent: null);
        var fight = new Fight(FightKind.Attack, hunter, prey, food: null, startTick: 0);
        Assert.Equal(30 + 20.0, Aggression.MeatValue(world, fight, prey), 9); // 30 carried + reproduction cost 10 x size 2
    }

    [Fact]
    public void HunterGainsPreyModeMeatInARealKill()
    {
        var world = PredationWorld(KillValueMode.Prey, 1.0);
        var alwaysFight = new HoldWeights(50, 0, 0, 0, 0);
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 30, new Genome(60, 2, 0, 1, default, alwaysFight), parent: null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 12, new Genome(60, 2, 0, 0, default, alwaysFight), parent: null);

        double gained = 0;
        for (int i = 0; i < 20 && prey.Alive; i++)
        {
            double before = hunter.Energy;
            world.Step();
            if (!prey.Alive) gained = hunter.Energy - before;
        }

        Assert.False(prey.Alive);
        // The prey had about 12 when the attack began (less a tick of metabolism): meat is about 12 + 10,
        // minus at most one hit of damage and one tick of metabolism on the kill tick.
        Assert.InRange(gained, 10, 22);
    }
}

public class EnergyConservationTests
{
    /// <summary>
    /// Prey mode must never create energy: on every kill, the hunter's net energy change over the attack
    /// (meat minus the damage and metabolism it paid while fighting) can be at most what the prey actually
    /// held, i.e. its energy when the attack began plus the reproduction cost paid to build its body.
    /// (A global "total energy <= founders + plants" bound is too loose to catch this: metabolism destroys
    /// far more energy than a flawed meat rule creates.)
    /// </summary>
    [Theory]
    [InlineData(1.0, true, true)]
    [InlineData(1.0, false, false)]
    [InlineData(0.5, true, false)]
    public void PreyModeNeverCreatesEnergy(double efficiency, bool diet, bool size)
    {
        var config = new SimConfig { Seed = 21 };
        config.Contest.Mode = ContestMode.Physical;
        config.Aggression.Enabled = true;
        config.Aggression.KillValue = KillValueMode.Prey;
        config.Aggression.KillEnergyMultiplier = efficiency;
        config.Genes.Aggression.Initial = 0.6;
        config.Diet.Enabled = diet;
        config.Genes.Diet.Initial = diet ? 1.0 : 0; // carnivores digest meat fully: the strictest case
        config.Size.Enabled = size;
        var world = new World(config);

        var genomes = world.BirthsThisTick.ToDictionary(o => o.Id, o => o.Genome);
        int kills = 0;
        for (int i = 0; i < 3000; i++)
        {
            world.Step();
            foreach (var o in world.BirthsThisTick) genomes[o.Id] = o.Genome;
            foreach (var r in world.ContestsThisTick)
            {
                if (r.Kind != ContestKind.Attack || r.WinnerId < 0) continue;
                bool attackerWon = r.WinnerId == r.AId;
                double killerGain = attackerWon ? r.APayoff : r.BPayoff;
                double preyStart = attackerWon ? r.BStartEnergy : r.AStartEnergy;
                double preySize = size ? genomes[attackerWon ? r.BId : r.AId].Size : 1;
                double held = preyStart + config.Reproduction.Cost * preySize;
                Assert.True(killerGain <= held + 1e-9, $"tick {r.Tick}: hunter gained {killerGain:F2} > prey held {held:F2}");
                kills++;
            }
        }
        Assert.True(kills > 0); // the rule was actually exercised
    }

    [Fact]
    public void PreyModeEfficiencyAboveOneIsRejected()
    {
        var config = new SimConfig();
        config.Aggression.KillValue = KillValueMode.Prey;
        config.Aggression.KillEnergyMultiplier = 2;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class InvasionTests
{
    private static SimConfig InvasionConfig(int tick = 200)
    {
        var config = new SimConfig { Seed = 31 };
        config.Contest.Mode = ContestMode.Physical;
        config.Invasion.Enabled = true;
        config.Invasion.Tick = tick;
        config.Invasion.Fraction = 0.05;
        return config;
    }

    [Fact]
    public void InvadersArriveOnceWithOnlyTheConfiguredGenesChanged()
    {
        var config = InvasionConfig();
        config.Invasion.Genes["h_bias"] = 4;
        config.Invasion.Genes["h_owner"] = 2;
        var world = new World(config);

        for (int i = 0; i < 199; i++) world.Step();
        int before = world.Population;
        world.Step(); // tick 200: invasion after the tick's own births and deaths
        var residentGenomes = world.Organisms.Where(o => o.Lineage == 0).Select(o => o.Genome).ToList();

        var invaders = world.BirthsThisTick.Where(o => o.Lineage == Invasion.InvaderLineage).ToList();
        Assert.NotEmpty(invaders);
        Assert.Equal(invaders.Count, world.Stats.InvadersIntroduced);
        Assert.InRange(invaders.Count, (int)(0.04 * before), (int)(0.06 * before) + 1);
        Assert.All(invaders, inv =>
        {
            Assert.Equal(4.0, inv.Genome.Hold.Bias);
            Assert.Equal(2.0, inv.Genome.Hold.Owner);
            Assert.Equal(0, inv.ParentId);
            // Everything else is copied, unmutated, from a resident present at the invasion.
            Assert.Contains(residentGenomes, r => r.Speed == inv.Genome.Speed && r.SensingRadius == inv.Genome.SensingRadius
                && r.Hold.OwnEnergy == inv.Genome.Hold.OwnEnergy && r.Hold.Duration == inv.Genome.Hold.Duration);
        });

        for (int i = 0; i < 1000; i++) world.Step();
        Assert.Equal(invaders.Count, world.Stats.InvadersIntroduced); // only once
    }

    [Fact]
    public void DescendantsInheritTheInvaderLineage()
    {
        var world = new World(InvasionConfig(tick: 100));
        var lineage = new Dictionary<int, int>(world.BirthsThisTick.ToDictionary(o => o.Id, o => o.Lineage));
        int invaderChildren = 0;
        for (int i = 0; i < 2000; i++)
        {
            world.Step();
            foreach (var o in world.BirthsThisTick)
            {
                lineage[o.Id] = o.Lineage;
                if (o.ParentId != 0)
                {
                    Assert.Equal(lineage[o.ParentId], o.Lineage);
                    if (o.Lineage == Invasion.InvaderLineage) invaderChildren++;
                }
            }
        }
        Assert.True(invaderChildren > 0); // neutral invaders do reproduce
    }

    [Fact]
    public void InvasionOffMeansNoInvaders()
    {
        var world = new World(new SimConfig { Seed = 31 });
        for (int i = 0; i < 300; i++) world.Step();
        Assert.Equal(0, world.Stats.InvadersIntroduced);
        Assert.All(world.Organisms, o => Assert.Equal(0, o.Lineage));
    }

    [Theory]
    [InlineData("hawkishnes", 1.0)] // typo
    [InlineData("diet", 1.5)]       // out of range
    [InlineData("tolerance", 0.6)]  // out of range (tag distances never exceed 0.5)
    public void BadInvasionGenesAreRejected(string gene, double value)
    {
        var config = InvasionConfig();
        config.Invasion.Genes[gene] = value;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class SpeciesTests
{
    private static readonly HoldWeights AlwaysFight = new(50, 0, 0, 0, 0);

    /// <summary>Empty world with predation and species on; symmetric damage of 5 for easy arithmetic.</summary>
    private static SimConfig Config()
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Aggression.Enabled = true;
        c.Aggression.EnergyStrength = 0;
        c.Aggression.DamagePerTick = 5;
        c.Species.Enabled = true;
        return c;
    }

    private static Genome Hunter(double tag, double tolerance, double hunger) =>
        new(60, 2, 0.5, 1.0, default, AlwaysFight, Tag: tag, Tolerance: tolerance, Hunger: hunger);

    private static Genome Grazer(double tag) => new(60, 2, 0.5, 0.0, default, AlwaysFight, Tag: tag);

    [Fact]
    public void SpeciesOffMeansNoTagsAndNobodyIsSpared()
    {
        var config = new SimConfig { Seed = 6 };
        config.Aggression.Enabled = true;
        config.Genes.Tolerance.Initial = 0.5; // would make everyone one species, but species is off
        config.Genes.Hunger.Initial = 0.3;
        var world = new World(config);
        Assert.All(world.Organisms, o => Assert.Equal((0.0, 0.0, 0.0), (o.Genome.Tag, o.Genome.Tolerance, o.Genome.Hunger)));
        var a = world.Organisms[0];
        var b = world.Organisms[1];
        Assert.False(Species.Recognises(world, a, b));
        Assert.False(Species.Spares(world, a, b));
        Assert.Equal(0, Species.Count(world));
    }

    [Theory]
    [InlineData(0.1, 0.2, 0.1)]
    [InlineData(0.95, 0.05, 0.1)] // across the 0/1 seam
    [InlineData(0.0, 0.5, 0.5)]   // furthest apart
    [InlineData(0.3, 0.3, 0.0)]
    [InlineData(0.0, 1.0, 0.0)]   // 0 and 1 are the same tag
    public void TagDistanceWrapsRoundTheCircle(double a, double b, double distance)
    {
        Assert.Equal(distance, Species.TagDistance(a, b), 9);
        Assert.Equal(distance, Species.TagDistance(b, a), 9);
    }

    [Fact]
    public void HunterSparesItsOwnSpeciesUntilStarving()
    {
        var world = new World(Config());
        // Threshold 100, hunger 0.5: starving below 50 energy.
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 80, Hunter(tag: 0.2, tolerance: 0.05, hunger: 0.5), null);
        var kin = world.AddOrganism(new Vec2(505, 500), 0, 50, Grazer(tag: 0.23), null);

        Assert.Null(Behaviour.ChoosePrey(world, hunter, null)); // fed: spares its own species

        hunter.Energy = 40;
        Assert.Same(kin, Behaviour.ChoosePrey(world, hunter, null)); // starving: hunts it

        hunter.Energy = 80;
        var stranger = world.AddOrganism(new Vec2(510, 500), 0, 50, Grazer(tag: 0.6), null);
        Assert.Same(stranger, Behaviour.ChoosePrey(world, hunter, null)); // other species: hunted even when fed
    }

    [Fact]
    public void RecognitionUsesTheHuntersOwnTolerance()
    {
        var world = new World(Config());
        var narrow = world.AddOrganism(new Vec2(500, 500), 0, 80, Hunter(tag: 0.20, tolerance: 0.01, hunger: 0), null);
        var broad = world.AddOrganism(new Vec2(505, 500), 0, 80, Hunter(tag: 0.25, tolerance: 0.10, hunger: 0), null);

        Assert.Same(broad, Behaviour.ChoosePrey(world, narrow, null)); // 0.05 apart is a stranger to the narrow one
        Assert.Null(Behaviour.ChoosePrey(world, broad, null));        // but kin to the broad one
    }

    [Fact]
    public void StarvingHunterKillingItsOwnSpeciesIsCounted()
    {
        var world = new World(Config());
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 40, Hunter(tag: 0.5, tolerance: 0.05, hunger: 0.5), null);
        var kin = world.AddOrganism(new Vec2(505, 500), 0, 12, Grazer(tag: 0.5), null);

        for (int i = 0; i < 10 && kin.Alive; i++) world.Step();

        Assert.False(kin.Alive);
        Assert.True(hunter.Alive);
        Assert.Equal(1, world.Stats.AttacksWithinSpecies);
        Assert.Equal(1, world.Stats.WithinSpeciesKills);
    }

    [Fact]
    public void KillingAnotherSpeciesIsNotCountedAsWithinSpecies()
    {
        var world = new World(Config());
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 80, Hunter(tag: 0.5, tolerance: 0.05, hunger: 0), null);
        var stranger = world.AddOrganism(new Vec2(505, 500), 0, 12, Grazer(tag: 0.0), null);

        for (int i = 0; i < 10 && stranger.Alive; i++) world.Step();

        Assert.False(stranger.Alive);
        Assert.Equal(1, world.Stats.PredationKills);
        Assert.Equal(0, world.Stats.AttacksWithinSpecies);
        Assert.Equal(0, world.Stats.WithinSpeciesKills);
    }

    [Fact]
    public void FoundersSplitIntoEvenlySpacedSpecies()
    {
        var config = new SimConfig { Seed = 8 };
        config.Species.Enabled = true;
        config.Species.FounderSpecies = 4;
        var world = new World(config);

        var tags = world.Organisms.Select(o => o.Genome.Tag).Distinct().OrderBy(t => t).ToList();
        Assert.Equal(new[] { 0.0, 0.25, 0.5, 0.75 }, tags);
        Assert.Equal(4, Species.Count(world));
        Assert.All(world.Organisms, o => Assert.Equal(config.Genes.Tolerance.Initial, o.Genome.Tolerance));
    }

    [Fact]
    public void RandomFounderTagsWhenFounderSpeciesIsZero()
    {
        var config = new SimConfig { Seed = 8 };
        config.Species.Enabled = true;
        config.Species.FounderSpecies = 0;
        var world = new World(config);
        Assert.True(world.Organisms.Select(o => o.Genome.Tag).Distinct().Count() > 150);
    }

    [Fact]
    public void TagMutationWrapsInsteadOfClamping()
    {
        var config = new SimConfig { Seed = 9 };
        config.Species.Enabled = true;
        config.Species.FounderSpecies = 1; // everyone starts at tag 0, right on the seam
        config.Genes.Tag.SigmaFraction = 0.05;
        var world = new World(config);
        for (int i = 0; i < 1500; i++) world.Step();

        var tags = world.Organisms.Select(o => o.Genome.Tag).ToList();
        Assert.All(tags, t => Assert.InRange(t, 0.0, 0.999999999));
        // Descendants of tag 0 drift both ways: some just above 0, some just below 1. Clamping would pile them at 0.
        Assert.Contains(tags, t => t > 0.5);
        Assert.Contains(tags, t => t is > 0 and < 0.5);
    }

    [Theory]
    [InlineData(new[] { 0.98, 0.99, 0.01, 0.02 }, 0.03, 1, 1)] // one species straddling the seam
    [InlineData(new[] { 0.10, 0.11, 0.50, 0.51 }, 0.03, 1, 2)]
    [InlineData(new[] { 0.10, 0.11, 0.12, 0.50 }, 0.03, 2, 1)] // the lone 0.50 is too small to count
    [InlineData(new[] { 0.0, 0.25, 0.5, 0.75 }, 0.03, 1, 4)]
    [InlineData(new double[0], 0.03, 1, 0)]
    public void SpeciesAreCountedAsTagClusters(double[] tags, double gap, int minSize, int expected)
    {
        Assert.Equal(expected, Species.Count(tags, gap, minSize));
    }

    [Fact]
    public void SpeciesRunsAreDeterministic()
    {
        static (int, long, long, double) Run()
        {
            var config = new SimConfig { Seed = 12 };
            config.Contest.Mode = ContestMode.Physical;
            config.Aggression.Enabled = true;
            config.Species.Enabled = true;
            config.Genes.Hunger.Initial = 0.4;
            config.Genes.Aggression.Initial = 0.4;
            var world = new World(config);
            for (int i = 0; i < 1500; i++) world.Step();
            return (world.Population, world.Stats.Attacks, world.Stats.AttacksWithinSpecies, world.Organisms.Sum(o => o.Genome.Tag));
        }

        var first = Run();
        Assert.Equal(first, Run());
        Assert.True(first.Item2 > 0); // predation actually happened
    }

    [Theory]
    [InlineData(0, 0.6)]  // tolerance above 0.5
    [InlineData(1, 1.5)]  // hunger above 1
    [InlineData(2, 2.0)]  // tag range not [0, 1]
    public void BadSpeciesGeneRangesAreRejected(int gene, double max)
    {
        var config = new SimConfig();
        config.Species.Enabled = true;
        var range = gene switch { 0 => config.Genes.Tolerance, 1 => config.Genes.Hunger, _ => config.Genes.Tag };
        range.Max = max;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class SexTests
{
    /// <summary>Empty world with sex on and no metabolism, so energies can be checked exactly. Threshold 100, cost 10.</summary>
    private static SimConfig Config(int fallbackTicks = 0)
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Energy.BaselineDrain = 0;
        c.Energy.MoveCostCoeff = 0;
        c.Energy.SenseCostCoeff = 0;
        c.Sex.Enabled = true;
        c.Sex.AsexualFallbackTicks = fallbackTicks;
        return c;
    }

    private static Genome Body(double tag = 0, double speed = 2) => new(60, speed, 0.5, 0.0, Tag: tag);

    [Fact]
    public void SexOffMeansFissionAndNoMateSeeking()
    {
        var config = Config();
        config.Sex.Enabled = false;
        var world = new World(config);
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(), null);
        world.AddOrganism(new Vec2(530, 500), 0, 120, Body(), null);

        Assert.Null(Sex.ChooseMate(world, a));
        world.Step();
        Assert.Equal(2, world.Stats.Births); // each split on its own
        Assert.Equal(0, world.Stats.SexualBirths);
        Assert.All(world.Organisms, o => Assert.Equal(0, o.MateId));
    }

    [Fact]
    public void TwoReadyCompatibleOrganismsHaveOneChildAndShareTheCost()
    {
        var world = new World(Config());
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(), null);
        var b = world.AddOrganism(new Vec2(505, 500), 0, 100, Body(), null);

        world.Step();

        Assert.Equal(1, world.Stats.Births);
        Assert.Equal(1, world.Stats.SexualBirths);
        var child = world.Organisms.Single(o => o != a && o != b);
        Assert.Equal(new[] { a.Id, b.Id }.Order(), new[] { child.ParentId, child.MateId }.Order());
        Assert.Equal(1, child.Generation);
        // Each parent pays half the cost (5) and gives a quarter of what is left: (120-10)/4 = 27.5, (100-10)/4 = 22.5.
        Assert.Equal(50, child.Energy, 9);
        Assert.Equal(120 - 5 - 27.5, a.Energy, 9);
        Assert.Equal(100 - 5 - 22.5, b.Energy, 9);
        Assert.Equal((1, 1), (a.ChildCount, b.ChildCount));
        // Energy is conserved apart from the cost actually paid.
        Assert.Equal(220 - 10, a.Energy + b.Energy + child.Energy, 9);
    }

    [Fact]
    public void PairOfEqualParentsGivesTheChildWhatAFissionChildGets()
    {
        var world = new World(Config());
        world.AddOrganism(new Vec2(500, 500), 0, 100, Body(), null);
        world.AddOrganism(new Vec2(505, 500), 0, 100, Body(), null);
        world.Step();
        var child = world.Organisms.Single(o => o.MateId != 0);
        Assert.Equal((100 - 10) / 2.0, child.Energy, 9); // the fission share
    }

    [Fact]
    public void IncompatibleTagsDoNotMate()
    {
        var world = new World(Config()); // maxTagDistance 0.05
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(tag: 0.0), null);
        var b = world.AddOrganism(new Vec2(505, 500), 0, 120, Body(tag: 0.25), null);

        Assert.False(Sex.Compatible(world, a, b));
        Assert.Null(Sex.ChooseMate(world, a));
        for (int i = 0; i < 20; i++) world.Step();
        Assert.Equal(0, world.Stats.Births);
        Assert.Equal(2, Logging.PopulationSummary.Compute(world).WaitingForMate);
    }

    [Fact]
    public void CompatibilityWrapsRoundTheTagCircle()
    {
        var world = new World(Config());
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(tag: 0.98), null);
        var b = world.AddOrganism(new Vec2(505, 500), 0, 120, Body(tag: 0.02), null);
        Assert.True(Sex.Compatible(world, a, b)); // 0.04 apart across the seam
    }

    [Fact]
    public void LoneOrganismWaitsThenFallsBackToFission()
    {
        var world = new World(Config(fallbackTicks: 5));
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(), null);

        for (int i = 0; i < 5; i++) world.Step(); // ready since tick 1, waited 4 ticks by tick 5
        Assert.Equal(0, world.Stats.Births);
        world.Step();                               // tick 6: waited 5
        Assert.Equal(1, world.Stats.Births);
        Assert.Equal(1, world.Stats.FallbackBirths);
        var child = world.Organisms.Single(o => o != a);
        Assert.Equal((a.Id, 0), (child.ParentId, child.MateId));
        Assert.Equal((120 - 10) / 2.0, child.Energy, 9);
    }

    [Fact]
    public void ObligateSexNeverFallsBack()
    {
        var world = new World(Config(fallbackTicks: 0));
        world.AddOrganism(new Vec2(500, 500), 0, 500, Body(), null);
        for (int i = 0; i < 200; i++) world.Step();
        Assert.Equal(0, world.Stats.Births);
    }

    [Fact]
    public void EachGeneComesFromOneParentWithEvenOdds()
    {
        var a = new Genome(50, 1, 0.1, 0.2, new HoldWeights(1, 2, 3, 4, 5), new HoldWeights(6, 7, 8, 9, 10), 0.8, 0.1, 0.1, 0.05, 0.1);
        var b = new Genome(70, 3, 0.9, 0.8, new HoldWeights(-1, -2, -3, -4, -5), new HoldWeights(-6, -7, -8, -9, -10), 1.6, 0.9, 0.12, 0.2, 0.7);
        var rng = new SimRandom(5);
        int fromA = 0, genes = 0;
        for (int i = 0; i < 2000; i++)
        {
            var c = Sex.Recombine(a, b, rng);
            double[] va = Flatten(a), vb = Flatten(b), vc = Flatten(c);
            for (int k = 0; k < vc.Length; k++)
            {
                Assert.True(vc[k] == va[k] || vc[k] == vb[k]);
                if (vc[k] == va[k]) fromA++;
                genes++;
            }
        }
        Assert.InRange(fromA / (double)genes, 0.48, 0.52);
    }

    private static double[] Flatten(Genome g) =>
    [
        g.SensingRadius, g.Speed, g.Hawkishness, g.Aggression,
        g.Hold.Bias, g.Hold.OwnEnergy, g.Hold.OpponentEnergy, g.Hold.Owner, g.Hold.Duration,
        g.Combat.Bias, g.Combat.OwnEnergy, g.Combat.OpponentEnergy, g.Combat.Owner, g.Combat.Duration,
        g.Size, g.Diet, g.Tag, g.Tolerance, g.Hunger,
    ];

    [Fact]
    public void ChildOfMutationFreeParentsCarriesOnlyParentalGenes()
    {
        var config = Config();
        config.Mutation.SigmaFraction = 0;
        var world = new World(config);
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, new Genome(50, 1.5, 0.2, 0.1), null);
        var b = world.AddOrganism(new Vec2(505, 500), 0, 120, new Genome(80, 2.5, 0.7, 0.3), null);
        world.Step();
        var g = world.Organisms.Single(o => o.MateId != 0).Genome;
        Assert.Contains(g.SensingRadius, new[] { 50.0, 80.0 });
        Assert.Contains(g.Speed, new[] { 1.5, 2.5 });
        Assert.Contains(g.Hawkishness, new[] { 0.2, 0.7 });
        Assert.Contains(g.Aggression, new[] { 0.1, 0.3 });
    }

    [Fact]
    public void ReadyOrganismHeadsForAVisibleMateOnlyWhenReady()
    {
        var world = new World(Config());
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(), null);
        var b = world.AddOrganism(new Vec2(540, 500), 0, 120, Body(speed: 0), null);
        var food = world.AddFood(new Vec2(490, 500)); // closer than the mate, but a ready organism wants a mate
        world.Index.Rebuild();

        Assert.Same(b, Sex.ChooseMate(world, a));
        Behaviour.Move(world, a);
        Assert.Equal(b.Id, a.TargetMateId);
        Assert.Equal(-1, a.TargetFoodId);
        Assert.Equal(502, a.Position.X, 9);

        a.Energy = 50; // no longer ready: forages instead
        Assert.Null(Sex.ChooseMate(world, a));
        Behaviour.Move(world, a);
        Assert.Equal((-1, food.Id), (a.TargetMateId, a.TargetFoodId));
    }

    [Fact]
    public void AnOrganismMatesAtMostOncePerTick()
    {
        var world = new World(Config());
        // Speed 0, so nobody moves; b and c are 16 apart (out of mate range) but both within range of a.
        // a stays ready after one mating (260 - 5 - 62.5 = 192.5) but its child (62.5 + 27.5 = 90) is not.
        world.AddOrganism(new Vec2(500, 500), 0, 260, Body(speed: 0), null);
        world.AddOrganism(new Vec2(500, 492), 0, 120, Body(speed: 0), null);
        world.AddOrganism(new Vec2(500, 508), 0, 120, Body(speed: 0), null);
        world.Step();
        Assert.Equal(1, world.Stats.Births);
        world.Step();
        Assert.Equal(2, world.Stats.Births); // the rich one mates with the other next tick
    }

    [Fact]
    public void BothParentsCountAsDirectKin()
    {
        var world = new World(Config());
        var a = world.AddOrganism(new Vec2(500, 500), 0, 120, Body(speed: 0), null);
        var b = world.AddOrganism(new Vec2(505, 500), 0, 120, Body(speed: 0), null);
        world.Step();
        var child = world.Organisms.Single(o => o.MateId != 0);
        Assert.True(child.IsDirectKin(a) && a.IsDirectKin(child));
        Assert.True(child.IsDirectKin(b) && b.IsDirectKin(child));
        Assert.False(a.IsDirectKin(b)); // founders are unrelated
    }

    [Fact]
    public void SexRunsAreDeterministic()
    {
        static List<(int, double, double, double, int)> Run()
        {
            var config = new SimConfig { Seed = 11 };
            config.Sex.Enabled = true;
            config.Sex.AsexualFallbackTicks = 100;
            config.Species.Enabled = true;
            var world = new World(config);
            for (int i = 0; i < 400; i++) world.Step();
            return world.Organisms.Select(o => (o.Id, o.Position.X, o.Position.Y, o.Energy, o.MateId)).ToList();
        }
        var first = Run();
        Assert.Equal(first, Run());
        Assert.Contains(first, o => o.Item5 != 0); // some sexual children exist
    }

    [Theory]
    [InlineData(true, 145, 150, 15)]   // food value 20: 165 capped at 1.5 x 100, 15 wasted
    [InlineData(true, 100, 120, 0)]    // under the cap: nothing wasted
    [InlineData(false, 145, 165, 0)]   // sex off: no cap
    public void StoredEnergyIsCappedOnlyWithSexOn(bool sex, double start, double expected, double wasted)
    {
        var config = Config();
        config.Sex.Enabled = sex;
        var world = new World(config);
        // A lone organism (no mate in sight) sitting on food; speed 0 so it stays put.
        var a = world.AddOrganism(new Vec2(500, 500), 0, start, Body(speed: 0), null);
        world.AddFood(new Vec2(500, 500));
        world.Step();
        if (!sex && start >= 100)
        {
            // Asexual: it ate (165) and then split, so check the gain through the pair instead.
            Assert.Equal(expected - 10, a.Energy + world.Organisms.Single(o => o != a).Energy, 9);
            return;
        }
        Assert.Equal(expected, a.Energy, 9);
        Assert.Equal(wasted, world.Stats.EnergyWasted, 9);
    }

    [Fact]
    public void CapStopsALateMeetingFromBecomingABurst()
    {
        var world = new World(Config());
        // Both at the cap: two matings at most, and no child is born ready to mate.
        world.AddOrganism(new Vec2(500, 500), 0, 150, Body(speed: 0), null);
        world.AddOrganism(new Vec2(505, 500), 0, 150, Body(speed: 0), null);
        for (int i = 0; i < 20; i++) world.Step();
        Assert.Equal(2, world.Stats.Births);
        Assert.All(world.Organisms.Where(o => o.MateId != 0), c => Assert.True(c.Energy < 100));
    }

    [Theory]
    [InlineData(1.5, 150, 15)] // asexual cap: 165 capped at 1.5 x 100, 15 wasted
    [InlineData(0, 165, 0)]    // no cap (the default): it keeps everything
    public void AsexualStorageCapUnderAFullPopulation(double factor, double expected, double wasted)
    {
        var config = Config();
        config.Sex.Enabled = false;
        config.Organism.InitialPopulation = 0;
        config.Organism.MaxPopulation = 1; // full: it cannot split, so it keeps eating
        config.Organism.MaxEnergyFactor = factor;
        var world = new World(config);
        var a = world.AddOrganism(new Vec2(500, 500), 0, 145, Body(speed: 0), null);
        world.AddFood(new Vec2(500, 500));
        world.Step();
        Assert.Single(world.Organisms);
        Assert.Equal(expected, a.Energy, 9);
        Assert.Equal(wasted, world.Stats.EnergyWasted, 9);
    }

    [Fact]
    public void BackgroundMortalityKillsAtItsRateAndOpensPlacesUnderTheCap()
    {
        var config = Config();
        config.Sex.Enabled = false;
        config.Organism.InitialPopulation = 0;
        config.Organism.MaxPopulation = 200;
        config.Organism.MaxEnergyFactor = 1.5;
        config.Organism.BackgroundMortality = 0.01;
        var world = new World(config);
        for (int i = 0; i < 200; i++)
            world.AddOrganism(new Vec2(5 * i, 500), 0, 150, Body(speed: 0), null); // full, so only background deaths
        bool logged = false;
        for (int t = 0; t < 100; t++)
        {
            world.Step();
            logged |= world.DeathsThisTick.Any(d => d.Cause == DeathCause.Background);
        }
        // 200 organisms x 100 ticks x 0.01 = about 200 deaths; every death frees a place that a full organism refills.
        Assert.InRange(world.Stats.BackgroundDeaths, 150, 250);
        Assert.Equal(0, world.Stats.StarvationDeaths + world.Stats.KilledDeaths);
        Assert.True(world.Stats.Births >= world.Stats.BackgroundDeaths - 200);
        Assert.True(logged); // the deaths log names the cause
    }

    [Fact]
    public void NoBackgroundMortalityByDefault()
    {
        var config = Config();
        var world = new World(config);
        for (int t = 0; t < 200; t++) world.Step();
        Assert.Equal(0, world.Stats.BackgroundDeaths);
        Assert.Throws<InvalidOperationException>(() => new World(new SimConfig { Organism = { BackgroundMortality = 1 } }));
    }

    [Fact]
    public void AsexualStorageCapBelowTheThresholdIsRejected()
    {
        var config = new SimConfig();
        config.Organism.MaxEnergyFactor = 0.5;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }

    [Theory]
    [InlineData(0, 0.05, 0)]
    [InlineData(10, 0.6, 0)]
    [InlineData(10, -0.1, 0)]
    [InlineData(10, 0.05, -1)]
    [InlineData(10, 0.05, 0, 0.5)] // a cap below the threshold
    public void BadSexConfigIsRejected(double mateRange, double maxTagDistance, int fallback, double maxEnergyFactor = 1.5)
    {
        var config = new SimConfig();
        config.Sex.Enabled = true;
        config.Sex.MaxEnergyFactor = maxEnergyFactor;
        config.Sex.MateRange = mateRange;
        config.Sex.MaxTagDistance = maxTagDistance;
        config.Sex.AsexualFallbackTicks = fallback;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class WallTests
{
    // Default arena 2000 x 2000: walls at x = 500 and 1500, 30 thick (solid for 485 < x < 515), one gap at
    // y = 1000 (open for 950 < y < 1050).
    private static SimConfig Config(int gaps = 1)
    {
        var c = new SimConfig();
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        c.Organism.WanderTurnSigma = 0; // walk straight unless a wall turns you
        c.Walls.Enabled = true;
        c.Walls.Gaps = gaps;
        return c;
    }

    private static Genome Walker(double speed = 4) => new(60, speed, 0.5, 0);

    [Fact]
    public void SolidOutsideGapsOpenInside()
    {
        var world = new World(Config());
        Assert.True(Walls.IsSolid(world, new Vec2(500, 200)));
        Assert.True(Walls.IsSolid(world, new Vec2(1490, 1900)));
        Assert.False(Walls.IsSolid(world, new Vec2(500, 1000)));  // the gap
        Assert.False(Walls.IsSolid(world, new Vec2(480, 200)));   // beside the wall
        Assert.Equal(0, Walls.Side(world, 100));
        Assert.Equal(1, Walls.Side(world, 1000));
        Assert.Equal(0, Walls.Side(world, 1900));                 // region 0 wraps round the arena's edge
    }

    [Fact]
    public void WalkerBouncesOffAWallAndNeverCrossesIt()
    {
        var world = new World(Config());
        var o = world.AddOrganism(new Vec2(470, 200), 0, 95, Walker(), null); // below the reproduction threshold; heading east, straight at the wall
        for (int i = 0; i < 300; i++)
        {
            world.Step();
            Assert.False(Walls.IsSolid(world, o.Position));
            Assert.Equal(0, Walls.Side(world, o.Position.X));
        }
        Assert.Equal(0, world.Stats.WallCrossings);
        Assert.True(world.Stats.WallBumps > 0);
    }

    [Fact]
    public void WalkerPassesThroughAGap()
    {
        var world = new World(Config());
        var o = world.AddOrganism(new Vec2(470, 1000), 0, 95, Walker(), null);
        for (int i = 0; i < 20; i++) world.Step();
        Assert.Equal(1, Walls.Side(world, o.Position.X));
        Assert.Equal(1, world.Stats.WallCrossings);
    }

    [Fact]
    public void FoodBehindAWallIsInvisibleButVisibleThroughAGap()
    {
        var world = new World(Config());
        world.AddFood(new Vec2(530, 200));
        world.AddFood(new Vec2(530, 1000));
        Assert.Null(world.NearestFood(new Vec2(470, 200), 100));
        Assert.NotNull(world.NearestFood(new Vec2(470, 1000), 100));
        Assert.True(Walls.Blocked(world, new Vec2(470, 200), new Vec2(530, 200)));
        Assert.False(Walls.Blocked(world, new Vec2(470, 1000), new Vec2(530, 1010)));
        Assert.True(Walls.Blocked(world, new Vec2(1990, 200), new Vec2(10, 200)) == false); // no wall at the arena's edge
    }

    [Fact]
    public void OrganismsBehindAWallAreInvisible()
    {
        var world = new World(Config());
        var near = world.AddOrganism(new Vec2(530, 200), 0, 50, Walker(), null);
        Assert.Null(world.NearestOrganism(new Vec2(470, 200), 100, _ => true));
        Assert.Same(near, world.NearestOrganism(new Vec2(540, 200), 100, _ => true));
    }

    [Fact]
    public void NothingSpawnsOrStaysInsideAWallAndSealedHalvesNeverMix()
    {
        var config = new SimConfig { Seed = 4 };
        config.Contest.Mode = ContestMode.Physical;
        config.Walls.Enabled = true;
        config.Walls.Gaps = 0;
        var world = new World(config);
        for (int t = 0; t < 1500; t++)
        {
            world.Step();
            if (t % 100 != 0) continue;
            Assert.All(world.Food, f => Assert.False(Walls.IsSolid(world, f.Position)));
            Assert.All(world.Organisms.Where(o => o.Alive), o => Assert.False(Walls.IsSolid(world, o.Position)));
        }
        Assert.True(world.Population > 0);
        Assert.Equal(0, world.Stats.WallCrossings);
    }

    [Fact]
    public void OpenWallsLetPopulationsMixAndStayDeterministic()
    {
        static (int, long, long) Run()
        {
            var config = new SimConfig { Seed = 6 };
            config.Walls.Enabled = true;
            config.Walls.Gaps = 2;
            var world = new World(config);
            for (int t = 0; t < 1500; t++) world.Step();
            return (world.Population, world.Stats.WallCrossings, world.Stats.FoodEaten);
        }
        var a = Run();
        Assert.Equal(a, Run());
        Assert.True(a.Item2 > 0);
    }

    [Fact]
    public void WallThinnerThanTheTopSpeedIsRejected()
    {
        var config = new SimConfig();
        config.Walls.Enabled = true;
        config.Walls.Thickness = 3; // max speed is 4
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}

public class RealisticFoodTests
{
    private static readonly HoldWeights AlwaysFight = new(50, 0, 0, 0, 0);

    private static SimConfig Realistic(bool sex = false, bool size = true, double efficiency = 1)
    {
        var c = new SimConfig { Seed = 5, Ticks = 3000 };
        c.Food.Value = 4;
        c.Food.SpawnRate = 20;
        c.Contest.Mode = ContestMode.Physical;
        c.Reproduction.Cost = 40;
        c.Size.Enabled = size;
        c.Sex.Enabled = sex;
        c.Diet.Enabled = true;
        c.Diet.HuntingBonus = 3;
        c.Diet.MinEfficiency = 0.05;
        c.Eating.PlantTicksPerEnergy = 1;
        c.Eating.MeatTicksPerEnergy = 0.5;
        c.Eating.RestWhileDigesting = true;
        c.Aggression.Enabled = true;
        c.Aggression.KillValue = KillValueMode.Body;
        c.Aggression.KillEnergyMultiplier = efficiency;
        c.Founders.Fraction = 0.2;
        c.Founders.Genes["diet"] = 1;
        c.Founders.Genes["aggression"] = 1;
        c.Founders.Genes["c_bias"] = 4;
        return c;
    }

    private static World Empty(Action<SimConfig>? change = null)
    {
        var c = Realistic(size: false);
        c.Organism.InitialPopulation = 0;
        c.Food.InitialFood = 0;
        c.Food.SpawnRate = 0;
        change?.Invoke(c);
        return new World(c);
    }

    /// <summary>The whole arena's energy, tick by tick: nothing but growing plants may ever add to it.</summary>
    [Theory]
    [InlineData(false, true, 1.0)]
    [InlineData(false, false, 1.0)]
    [InlineData(true, true, 1.0)]
    [InlineData(false, true, 0.7)]
    public void OnlyPlantsAddEnergy(bool sex, bool size, double efficiency)
    {
        var world = new World(Realistic(sex, size, efficiency));
        for (int i = 0; i < 3000 && !world.IsExtinct; i++)
        {
            double before = world.TotalEnergy();
            long grown = world.Stats.FoodSpawned;
            world.Step();
            double plants = (world.Stats.FoodSpawned - grown) * world.Config.Food.Value;
            Assert.True(world.TotalEnergy() <= before + plants + 1e-6, $"energy created at tick {world.Tick}");
        }
        Assert.True(world.Stats.PredationKills > 20, $"only {world.Stats.PredationKills} kills, the test proves little");
        Assert.True(world.Stats.Births > 20);
    }

    /// <summary>
    /// The strict version: with metabolism off, nothing burns energy in the background that could hide a small leak.
    /// Body mode must still never create any, and the same check must catch Prey mode, whose leak is tiny (it values
    /// a body at the prey's own mutated size instead of what its parent paid).
    /// </summary>
    [Theory]
    [InlineData(KillValueMode.Body, false, false)]
    [InlineData(KillValueMode.Body, true, false)]
    [InlineData(KillValueMode.Prey, false, true)]
    public void NoLeakEvenWithoutMetabolism(KillValueMode mode, bool sex, bool leaks)
    {
        var c = Realistic(sex);
        c.Aggression.KillValue = mode;
        c.Energy.BaselineDrain = c.Energy.MoveCostCoeff = c.Energy.SenseCostCoeff = 0;
        var world = new World(c);
        double worst = 0;
        for (int i = 0; i < 2000 && !world.IsExtinct; i++)
        {
            double before = world.TotalEnergy();
            long grown = world.Stats.FoodSpawned;
            world.Step();
            worst = Math.Max(worst, world.TotalEnergy() - before - (world.Stats.FoodSpawned - grown) * c.Food.Value);
        }
        Assert.True(world.Stats.PredationKills > 50, $"only {world.Stats.PredationKills} kills");
        if (leaks) Assert.True(worst > 1e-3, $"largest rise {worst}");
        else Assert.True(worst < 1e-6, $"largest rise {worst}");
    }

    /// <summary>The ledger must be able to fail: the old fixed kill value creates energy and is caught.</summary>
    [Fact]
    public void LedgerCatchesTheFixedKillValue()
    {
        var c = Realistic();
        c.Aggression.KillValue = KillValueMode.Fixed;
        c.Aggression.KillEnergyMultiplier = 50;
        var world = new World(c);
        bool caught = false;
        for (int i = 0; i < 1000 && !caught; i++)
        {
            double before = world.TotalEnergy();
            long grown = world.Stats.FoodSpawned;
            world.Step();
            caught = world.TotalEnergy() > before + (world.Stats.FoodSpawned - grown) * c.Food.Value + 1e-6;
        }
        Assert.True(caught);
    }

    [Fact]
    public void ChildBodyIsWhatTheParentPaid()
    {
        var world = new World(Realistic());
        for (int i = 0; i < 1500; i++) world.Step();
        Assert.Contains(world.Organisms, o => o.ParentId != 0);
        Assert.All(world.Organisms, o => Assert.InRange(o.BodyEnergy, 40 * 0.7, 40 * 2.0));
        Assert.Contains(world.Organisms, o => Math.Abs(o.BodyEnergy - 40 * o.Genome.Size) > 1e-9); // mutated size, same price
    }

    [Fact]
    public void GrazerChewsInPlaceAndPaysNoMovement()
    {
        var world = Empty();
        var grazer = world.AddOrganism(new Vec2(500, 500), 0, 30, new Genome(60, 2, 0, 0), parent: null);
        world.AddFood(new Vec2(500, 500));
        world.Step();
        Assert.Equal(1 + 4, grazer.DigestEndTick); // 4 energy x 1 tick
        var place = grazer.Position;
        double before = grazer.Energy;
        world.Step();
        Assert.True(grazer.Resting);
        Assert.Equal(place, grazer.Position);
        Assert.Equal(0.05 + 0.0005 * 60, before - grazer.Energy, 9); // baseline + sensing only
        for (int i = 0; i < 3; i++) world.Step();
        Assert.False(grazer.Resting);
    }

    [Fact]
    public void BigKillMeansALongRest()
    {
        var world = Empty(c => c.Reproduction.Threshold = 1000); // so the meal isn't split with a child
        var hunter = world.AddOrganism(new Vec2(500, 500), 0, 60, new Genome(60, 2, 0, 1, default, AlwaysFight, Diet: 1), parent: null);
        var prey = world.AddOrganism(new Vec2(505, 500), 0, 12, new Genome(60, 2, 0, 0, default, AlwaysFight), parent: null);
        double start = world.TotalEnergy();
        int kill = 0;
        while (prey.Alive && kill < 50) { world.Step(); kill = world.Tick; }
        Assert.False(prey.Alive);
        Assert.InRange(hunter.DigestEndTick - kill, 24, 26); // about (12 + 40) x 0.5
        Assert.True(hunter.Energy > 60);
        Assert.True(world.TotalEnergy() < start);
    }

    [Fact]
    public void NobodyEatsWhatTheyCannotDigest()
    {
        var world = Empty();
        var carnivore = world.AddOrganism(new Vec2(500, 500), 0, 50, new Genome(60, 2, 0, 1, Diet: 1), parent: null);
        world.AddFood(new Vec2(500, 500));
        var herbivore = world.AddOrganism(new Vec2(1500, 1500), 0, 50, new Genome(60, 2, 0, 1, Diet: 0), parent: null);
        world.AddOrganism(new Vec2(1520, 1500), 0, 50, new Genome(60, 0.5, 0, 0, Diet: 0), parent: null);
        world.Step();
        Assert.Equal(0, world.Stats.FoodEaten);
        Assert.Equal(-1, carnivore.TargetFoodId);
        Assert.Equal(-1, herbivore.TargetPreyId);
    }

    [Fact]
    public void TwoFoundingLineages()
    {
        var world = new World(Realistic());
        int n = world.Config.Organism.InitialPopulation;
        Assert.Equal(n / 5, world.Organisms.Count(o => o.Lineage == 1));
        Assert.All(world.Organisms, o => Assert.Equal(o.Lineage == 1 ? 1 : 0, o.Genome.Diet));
    }
}

public class IslandTests
{
    private static SimConfig Config(int grid = 2, double radius = 150)
    {
        var c = new SimConfig { Seed = 7 };
        c.World.Width = 1000;
        c.World.Height = 1000;
        c.Food.Islands.Enabled = true;
        c.Food.Islands.Grid = grid;
        c.Food.Islands.Radius = radius;
        c.Food.Depletion.Enabled = false;
        c.Food.InitialFood = 300;
        c.Food.SpawnRate = 3;
        c.Organism.InitialPopulation = 60;
        return c;
    }

    private static double NearestIsland(World world, Vec2 p) =>
        world.FoodPatches.Min(island => world.Space.Distance(p, island.Position));

    [Fact]
    public void IslandsSitOnARegularLattice()
    {
        var world = new World(Config(grid: 2));
        var centres = world.FoodPatches.Select(p => (p.Position.X, p.Position.Y)).ToList();
        Assert.Equal(new[] { (250.0, 250.0), (750.0, 250.0), (250.0, 750.0), (750.0, 750.0) }, centres);
    }

    [Fact]
    public void FoodGrowsOnlyOnIslandsAndFoundersStartThere()
    {
        var world = new World(Config(grid: 4, radius: 60));
        Assert.Equal(16, world.FoodPatches.Count);
        Assert.All(world.Organisms, o => Assert.True(NearestIsland(world, o.Position) <= 60 + 1e-9));
        for (int i = 0; i < 300; i++)
        {
            world.Step();
            Assert.All(world.Food, f => Assert.True(NearestIsland(world, f.Position) <= 60 + 1e-9));
        }
        Assert.True(world.Stats.FoodSpawned > 300 + 500); // still growing: islands never run out
    }

    [Fact]
    public void FoodCoversTheWholeIslandEvenly()
    {
        var config = Config(grid: 1, radius: 400);
        config.Food.InitialFood = 4000;
        config.Food.MaxFood = 4000;
        config.Organism.InitialPopulation = 0;
        var world = new World(config);
        var centre = world.FoodPatches.Single().Position;
        // Uniform over a disc: a quarter of the items lie within half the radius.
        double inner = world.Food.Count(f => world.Space.Distance(f.Position, centre) <= 200) / (double)world.Food.Count;
        Assert.InRange(inner, 0.22, 0.28);
    }

    [Fact]
    public void IslandRunsAreDeterministic()
    {
        List<(int, double, double)> Run()
        {
            var world = new World(Config());
            for (int i = 0; i < 300; i++) world.Step();
            return world.Organisms.Select(o => (o.Id, o.Position.X, o.Position.Y)).ToList();
        }
        Assert.Equal(Run(), Run());
    }

    [Theory]
    [InlineData(2, 300, false)] // overlapping: 2 x 300 > 1000 / 2
    [InlineData(0, 100, false)]
    [InlineData(2, 100, true)]  // islands never run out
    public void BadIslandConfigIsRejected(int grid, double radius, bool depletion)
    {
        var config = Config(grid, radius);
        config.Food.Depletion.Enabled = depletion;
        Assert.Throws<InvalidOperationException>(() => new World(config));
    }
}
