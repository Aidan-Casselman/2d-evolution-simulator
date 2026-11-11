using System.Globalization;
using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Logging;

internal static class Csv
{
    // Invariant culture: a comma decimal separator would break every CSV reader.
    public static string F(double v) =>
        double.IsNaN(v) ? "" : v.ToString("G7", CultureInfo.InvariantCulture);

    public static string B(bool v) => v ? "1" : "0";
}

/// <summary>One row every <c>logging.interval</c> ticks: population, genes, cumulative births/deaths.</summary>
public sealed class TimeSeriesLogger : IDisposable
{
    public const string Header =
        "tick,population,food,"
        + "mean_sensing,sd_sensing,mean_speed,sd_speed,mean_hawkishness,sd_hawkishness,mean_aggression,sd_aggression,"
        + "mean_energy,max_generation,"
        + "births,starvation_deaths,killed_deaths,food_eaten,food_contests,hawk_hawk,hawk_dove,dove_dove,attacks";

    private readonly TextWriter _writer;

    public TimeSeriesLogger(TextWriter writer)
    {
        _writer = writer;
        _writer.WriteLine(Header);
    }

    public TimeSeriesLogger(string path) : this(new StreamWriter(path))
    {
    }

    public void Write(World world)
    {
        var p = PopulationSummary.Compute(world);
        var s = world.Stats;
        _writer.WriteLine(string.Join(',',
            world.Tick.ToString(CultureInfo.InvariantCulture),
            p.Population.ToString(CultureInfo.InvariantCulture),
            p.FoodCount.ToString(CultureInfo.InvariantCulture),
            Csv.F(p.Sensing.Mean), Csv.F(p.Sensing.StdDev),
            Csv.F(p.Speed.Mean), Csv.F(p.Speed.StdDev),
            Csv.F(p.Hawkishness.Mean), Csv.F(p.Hawkishness.StdDev),
            Csv.F(p.Aggression.Mean), Csv.F(p.Aggression.StdDev),
            Csv.F(p.MeanEnergy),
            p.MaxGeneration.ToString(CultureInfo.InvariantCulture),
            s.Births.ToString(CultureInfo.InvariantCulture),
            s.StarvationDeaths.ToString(CultureInfo.InvariantCulture),
            s.KilledDeaths.ToString(CultureInfo.InvariantCulture),
            s.FoodEaten.ToString(CultureInfo.InvariantCulture),
            s.FoodContests.ToString(CultureInfo.InvariantCulture),
            s.HawkHawk.ToString(CultureInfo.InvariantCulture),
            s.HawkDove.ToString(CultureInfo.InvariantCulture),
            s.DoveDove.ToString(CultureInfo.InvariantCulture),
            s.Attacks.ToString(CultureInfo.InvariantCulture)));
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>
/// One row per food patch (plus patch -1 = outside every patch) every interval.
/// Population and genes are a snapshot; event counters are cumulative, like timeseries.csv.
/// </summary>
public sealed class PatchLogger : IDisposable
{
    public const string Header =
        "tick,patch,x,y,population,food,"
        + "mean_sensing,sd_sensing,mean_speed,sd_speed,mean_hawkishness,sd_hawkishness,mean_aggression,sd_aggression,"
        + "mean_energy,births,starvation_deaths,killed_deaths,food_spawned,food_eaten,food_contests,hawk_hawk,hawk_dove,dove_dove";

    private readonly TextWriter _writer;
    private List<Organism>[] _buckets = Array.Empty<List<Organism>>();
    private int[] _foodCounts = Array.Empty<int>();

    public PatchLogger(TextWriter writer)
    {
        _writer = writer;
        _writer.WriteLine(Header);
    }

    public PatchLogger(string path) : this(new StreamWriter(path))
    {
    }

    public void Write(World world)
    {
        int patchCount = world.FoodPatches.Count;
        if (_buckets.Length != patchCount + 1)
        {
            _buckets = new List<Organism>[patchCount + 1];
            for (int i = 0; i < _buckets.Length; i++) _buckets[i] = new List<Organism>();
            _foodCounts = new int[patchCount + 1];
        }
        foreach (var bucket in _buckets) bucket.Clear();
        Array.Clear(_foodCounts);

        // Bucket index patchCount holds "outside".
        foreach (var o in world.Organisms)
        {
            int p = world.PatchIndexOf(o.Position);
            _buckets[p < 0 ? patchCount : p].Add(o);
        }
        foreach (var f in world.Food)
        {
            int p = world.PatchIndexOf(f.Position);
            _foodCounts[p < 0 ? patchCount : p]++;
        }

        for (int i = 0; i <= patchCount; i++)
        {
            bool outside = i == patchCount;
            var centre = outside ? (Vec2?)null : world.FoodPatches[i];
            var counters = outside ? world.Stats.Outside : world.Stats.Patches[i];
            WriteRow(world.Tick, outside ? -1 : i, centre, _buckets[i], _foodCounts[i], counters);
        }
    }

    private void WriteRow(int tick, int patch, Vec2? centre, List<Organism> organisms, int foodCount, PatchCounters c)
    {
        double energy = 0;
        foreach (var o in organisms) energy += o.Energy;
        var sensing = GeneStats.Compute(organisms, g => g.SensingRadius);
        var speed = GeneStats.Compute(organisms, g => g.Speed);
        var hawk = GeneStats.Compute(organisms, g => g.Hawkishness);
        var aggression = GeneStats.Compute(organisms, g => g.Aggression);

        _writer.WriteLine(string.Join(',',
            tick.ToString(CultureInfo.InvariantCulture),
            patch.ToString(CultureInfo.InvariantCulture),
            centre is Vec2 p ? Csv.F(p.X) : "", centre is Vec2 q ? Csv.F(q.Y) : "",
            organisms.Count.ToString(CultureInfo.InvariantCulture),
            foodCount.ToString(CultureInfo.InvariantCulture),
            Csv.F(sensing.Mean), Csv.F(sensing.StdDev),
            Csv.F(speed.Mean), Csv.F(speed.StdDev),
            Csv.F(hawk.Mean), Csv.F(hawk.StdDev),
            Csv.F(aggression.Mean), Csv.F(aggression.StdDev),
            Csv.F(organisms.Count == 0 ? double.NaN : energy / organisms.Count),
            c.Births.ToString(CultureInfo.InvariantCulture),
            c.StarvationDeaths.ToString(CultureInfo.InvariantCulture),
            c.KilledDeaths.ToString(CultureInfo.InvariantCulture),
            c.FoodSpawned.ToString(CultureInfo.InvariantCulture),
            c.FoodEaten.ToString(CultureInfo.InvariantCulture),
            c.FoodContests.ToString(CultureInfo.InvariantCulture),
            c.HawkHawk.ToString(CultureInfo.InvariantCulture),
            c.HawkDove.ToString(CultureInfo.InvariantCulture),
            c.DoveDove.ToString(CultureInfo.InvariantCulture)));
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>Every living organism, one row each, every snapshotInterval ticks (for trait scatter plots and lineages).</summary>
public sealed class SnapshotLogger : IDisposable
{
    public const string Header =
        "tick,id,parent_id,generation,birth_tick,age,children,x,y,heading,energy,patch,target_food_id,"
        + "sensing,speed,hawkishness,aggression";

    private readonly TextWriter _writer;

    public SnapshotLogger(TextWriter writer)
    {
        _writer = writer;
        _writer.WriteLine(Header);
    }

    public SnapshotLogger(string path) : this(new StreamWriter(path))
    {
    }

    public void Write(World world)
    {
        var ic = CultureInfo.InvariantCulture;
        foreach (var o in world.Organisms)
        {
            var g = o.Genome;
            _writer.WriteLine(string.Join(',',
                world.Tick.ToString(ic), o.Id.ToString(ic), o.ParentId.ToString(ic),
                o.Generation.ToString(ic), o.BirthTick.ToString(ic), o.Age.ToString(ic), o.ChildCount.ToString(ic),
                Csv.F(o.Position.X), Csv.F(o.Position.Y), Csv.F(o.Heading), Csv.F(o.Energy),
                world.PatchIndexOf(o.Position).ToString(ic), o.TargetFoodId.ToString(ic),
                Csv.F(g.SensingRadius), Csv.F(g.Speed), Csv.F(g.Hawkishness), Csv.F(g.Aggression)));
        }
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>One row per contest or attack: raw material for the empirical payoff matrix.</summary>
public sealed class ContestLogger : IDisposable
{
    public const string Header =
        "tick,kind,food_id,x,y,patch,a_id,b_id,a_hawkishness,b_hawkishness,a_strategy,b_strategy,"
        + "winner_id,a_payoff,b_payoff,a_died,b_died";

    private readonly TextWriter _writer;

    public ContestLogger(TextWriter writer)
    {
        _writer = writer;
        _writer.WriteLine(Header);
    }

    public ContestLogger(string path) : this(new StreamWriter(path))
    {
    }

    /// <summary>Writes the contests resolved during the world's most recent tick.</summary>
    public void Write(World world)
    {
        foreach (var r in world.ContestsThisTick)
        {
            string aStrategy = r.Kind == ContestKind.Attack ? "attack" : r.AEscalated ? "H" : "D";
            string bStrategy = r.Kind == ContestKind.Attack ? "defend" : r.BEscalated ? "H" : "D";
            _writer.WriteLine(string.Join(',',
                r.Tick.ToString(CultureInfo.InvariantCulture),
                r.Kind == ContestKind.Food ? "food" : "attack",
                r.FoodId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.Position.X), Csv.F(r.Position.Y),
                world.PatchIndexOf(r.Position).ToString(CultureInfo.InvariantCulture),
                r.AId.ToString(CultureInfo.InvariantCulture),
                r.BId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.AHawkishness), Csv.F(r.BHawkishness),
                aStrategy, bStrategy,
                r.WinnerId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.APayoff), Csv.F(r.BPayoff),
                Csv.B(r.ADied), Csv.B(r.BDied)));
        }
    }

    public void Dispose() => _writer.Dispose();
}
