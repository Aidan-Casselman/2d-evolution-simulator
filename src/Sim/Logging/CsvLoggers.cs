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

/// <summary>One row per contest or attack: raw material for the empirical payoff matrix.</summary>
public sealed class ContestLogger : IDisposable
{
    public const string Header =
        "tick,kind,food_id,x,y,a_id,b_id,a_hawkishness,b_hawkishness,a_strategy,b_strategy,"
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

    public void Write(IEnumerable<ContestRecord> records)
    {
        foreach (var r in records)
        {
            string aStrategy = r.Kind == ContestKind.Attack ? "attack" : r.AEscalated ? "H" : "D";
            string bStrategy = r.Kind == ContestKind.Attack ? "defend" : r.BEscalated ? "H" : "D";
            _writer.WriteLine(string.Join(',',
                r.Tick.ToString(CultureInfo.InvariantCulture),
                r.Kind == ContestKind.Food ? "food" : "attack",
                r.FoodId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.Position.X), Csv.F(r.Position.Y),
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
