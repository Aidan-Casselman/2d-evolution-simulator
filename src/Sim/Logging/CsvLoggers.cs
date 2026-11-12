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
        + "births,starvation_deaths,killed_deaths,food_eaten,food_contests,hawk_hawk,hawk_dove,dove_dove,attacks,"
        // Physical contest mode (appended so older column positions are unchanged).
        + "mean_fight_tendency,sd_fight_tendency,mean_w_bias,sd_w_bias,mean_w_own_energy,mean_w_opp_energy,mean_w_owner,mean_w_duration,"
        + "owner_wins,intruder_wins,no_winner,fight_exchanges,patches_exhausted,"
        // Predation (aggression toggle), also appended.
        + "hunters,mean_combat_tendency,sd_combat_tendency,mean_c_bias,mean_c_own_energy,mean_c_opp_energy,mean_c_attacker,"
        + "predation_kills,defender_kills,escapes,attacks_abandoned";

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
            s.Attacks.ToString(CultureInfo.InvariantCulture),
            Csv.F(p.FightTendency.Mean), Csv.F(p.FightTendency.StdDev),
            Csv.F(p.HoldBias.Mean), Csv.F(p.HoldBias.StdDev),
            Csv.F(p.HoldOwnEnergy.Mean), Csv.F(p.HoldOpponentEnergy.Mean),
            Csv.F(p.HoldOwner.Mean), Csv.F(p.HoldDuration.Mean),
            s.OwnerWins.ToString(CultureInfo.InvariantCulture),
            s.IntruderWins.ToString(CultureInfo.InvariantCulture),
            s.NoWinner.ToString(CultureInfo.InvariantCulture),
            s.FightExchanges.ToString(CultureInfo.InvariantCulture),
            s.PatchesExhausted.ToString(CultureInfo.InvariantCulture),
            p.Hunters.ToString(CultureInfo.InvariantCulture),
            Csv.F(p.CombatTendency.Mean), Csv.F(p.CombatTendency.StdDev),
            Csv.F(p.CombatBias.Mean), Csv.F(p.CombatOwnEnergy.Mean),
            Csv.F(p.CombatOpponentEnergy.Mean), Csv.F(p.CombatAttacker.Mean),
            s.PredationKills.ToString(CultureInfo.InvariantCulture),
            s.DefenderKills.ToString(CultureInfo.InvariantCulture),
            s.Escapes.ToString(CultureInfo.InvariantCulture),
            s.AttacksAbandoned.ToString(CultureInfo.InvariantCulture)));
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>One row per contest or attack: raw material for the empirical payoff matrix.</summary>
public sealed class ContestLogger : IDisposable
{
    public const string Header =
        "tick,kind,food_id,x,y,a_id,b_id,a_hawkishness,b_hawkishness,a_strategy,b_strategy,"
        + "winner_id,a_payoff,b_payoff,a_died,b_died,"
        // Fights: a = owner, b = intruder; strategy = held/left at the end; payoff = energy change over the fight.
        // Attacks: a = attacker, b = defender; strategy = fought / gave_up / fled in the last round; winner = killer.
        + "duration,a_start_energy,b_start_energy,a_fight_tendency,b_fight_tendency,a_aggression,b_aggression";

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
            string aStrategy = r.Kind switch
            {
                ContestKind.Attack => r.AEscalated ? "fought" : "gave_up",
                ContestKind.Fight => r.AEscalated ? "held" : "left",
                _ => r.AEscalated ? "H" : "D",
            };
            string bStrategy = r.Kind switch
            {
                ContestKind.Attack => r.BEscalated ? "fought" : "fled",
                ContestKind.Fight => r.BEscalated ? "held" : "left",
                _ => r.BEscalated ? "H" : "D",
            };
            _writer.WriteLine(string.Join(',',
                r.Tick.ToString(CultureInfo.InvariantCulture),
                r.Kind switch { ContestKind.Food => "food", ContestKind.Fight => "fight", _ => "attack" },
                r.FoodId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.Position.X), Csv.F(r.Position.Y),
                r.AId.ToString(CultureInfo.InvariantCulture),
                r.BId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.AHawkishness), Csv.F(r.BHawkishness),
                aStrategy, bStrategy,
                r.WinnerId.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.APayoff), Csv.F(r.BPayoff),
                Csv.B(r.ADied), Csv.B(r.BDied),
                r.Duration.ToString(CultureInfo.InvariantCulture),
                Csv.F(r.AStartEnergy), Csv.F(r.BStartEnergy),
                Csv.F(r.AHold), Csv.F(r.BHold),
                Csv.F(r.AAggression), Csv.F(r.BAggression)));
        }
    }

    public void Dispose() => _writer.Dispose();
}
