using System.Globalization;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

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
        + "predation_kills,defender_kills,escapes,attacks_abandoned,"
        // Deaths split by cause (appended); food_fight + predated + killed_by_prey = killed_deaths.
        + "food_fight_deaths,predated_deaths,killed_by_prey_deaths,"
        // Body size (appended; 1 everywhere unless size is enabled).
        + "mean_size,sd_size,mean_diet,sd_diet,"
        // Invasion test: living members of the invader lineage (appended).
        + "invaders,"
        // Species recognition (appended; 0 everywhere unless species is enabled).
        + "species_count,mean_tolerance,sd_tolerance,mean_hunger,sd_hunger,attacks_within_species,within_species_kills,"
        // Sexual reproduction (appended; 0 everywhere unless sex is enabled). Births are cumulative like births.
        + "sexual_births,fallback_births,waiting_for_mate";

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
            s.AttacksAbandoned.ToString(CultureInfo.InvariantCulture),
            s.FoodFightDeaths.ToString(CultureInfo.InvariantCulture),
            s.PredatedDeaths.ToString(CultureInfo.InvariantCulture),
            s.KilledByPreyDeaths.ToString(CultureInfo.InvariantCulture),
            Csv.F(p.Size.Mean), Csv.F(p.Size.StdDev),
            Csv.F(p.Diet.Mean), Csv.F(p.Diet.StdDev),
            p.Invaders.ToString(CultureInfo.InvariantCulture),
            p.SpeciesCount.ToString(CultureInfo.InvariantCulture),
            Csv.F(p.Tolerance.Mean), Csv.F(p.Tolerance.StdDev),
            Csv.F(p.Hunger.Mean), Csv.F(p.Hunger.StdDev),
            s.AttacksWithinSpecies.ToString(CultureInfo.InvariantCulture),
            s.WithinSpeciesKills.ToString(CultureInfo.InvariantCulture),
            s.SexualBirths.ToString(CultureInfo.InvariantCulture),
            s.FallbackBirths.ToString(CultureInfo.InvariantCulture),
            p.WaitingForMate.ToString(CultureInfo.InvariantCulture)));
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>
/// One row per food patch (plus patch -1 = outside every active patch) every interval.
/// Population and genes are a snapshot; event counters are cumulative, like timeseries.csv.
/// With patch depletion, a patch keeps its index when it respawns elsewhere, so x/y can change between
/// rows; while dormant it attracts nothing (everything near it counts as outside).
/// </summary>
public sealed class PatchLogger : IDisposable
{
    public const string Header =
        "tick,patch,x,y,population,food,"
        + "mean_sensing,sd_sensing,mean_speed,sd_speed,mean_hawkishness,sd_hawkishness,mean_aggression,sd_aggression,"
        + "mean_energy,births,starvation_deaths,killed_deaths,food_spawned,food_eaten,food_contests,hawk_hawk,hawk_dove,dove_dove,"
        // Patch depletion and physical contest mode (appended).
        + "active,remaining,owner_wins,intruder_wins,no_winner,mean_fight_tendency,sd_fight_tendency,"
        // Deaths split by cause (appended).
        + "food_fight_deaths,predated_deaths,killed_by_prey_deaths,"
        + "mean_size,sd_size,mean_diet,sd_diet";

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
            var patch = outside ? null : world.FoodPatches[i];
            var counters = outside ? world.Stats.Outside : world.Stats.Patches[i];
            WriteRow(world, outside ? -1 : i, patch, _buckets[i], _foodCounts[i], counters);
        }
    }

    private void WriteRow(World world, int index, FoodPatch? patch, List<Organism> organisms, int foodCount, PatchCounters c)
    {
        double energy = 0;
        foreach (var o in organisms) energy += o.Energy;
        var sensing = GeneStats.Compute(organisms, g => g.SensingRadius);
        var speed = GeneStats.Compute(organisms, g => g.Speed);
        var hawk = GeneStats.Compute(organisms, g => g.Hawkishness);
        var aggression = GeneStats.Compute(organisms, g => g.Aggression);
        var config = world.Config;
        var fightTendency = GeneStats.Compute(organisms, g => Behaviour.FightTendency(config, g));
        var size = GeneStats.Compute(organisms, g => g.Size);
        var diet = GeneStats.Compute(organisms, g => g.Diet);
        bool depletion = config.Food.Depletion.Enabled;

        _writer.WriteLine(string.Join(',',
            world.Tick.ToString(CultureInfo.InvariantCulture),
            index.ToString(CultureInfo.InvariantCulture),
            patch != null ? Csv.F(patch.Position.X) : "", patch != null ? Csv.F(patch.Position.Y) : "",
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
            c.DoveDove.ToString(CultureInfo.InvariantCulture),
            patch == null ? "" : Csv.B(patch.Active),
            patch == null || !depletion ? "" : patch.Remaining.ToString(CultureInfo.InvariantCulture),
            c.OwnerWins.ToString(CultureInfo.InvariantCulture),
            c.IntruderWins.ToString(CultureInfo.InvariantCulture),
            c.NoWinner.ToString(CultureInfo.InvariantCulture),
            Csv.F(fightTendency.Mean), Csv.F(fightTendency.StdDev),
            c.FoodFightDeaths.ToString(CultureInfo.InvariantCulture),
            c.PredatedDeaths.ToString(CultureInfo.InvariantCulture),
            c.KilledByPreyDeaths.ToString(CultureInfo.InvariantCulture),
            Csv.F(size.Mean), Csv.F(size.StdDev),
            Csv.F(diet.Mean), Csv.F(diet.StdDev)));
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>Every living organism, one row each, every snapshotInterval ticks (for trait scatter plots and lineages).</summary>
public sealed class SnapshotLogger : IDisposable
{
    public const string Header =
        "tick,id,parent_id,generation,birth_tick,age,children,x,y,heading,energy,patch,target_food_id,"
        + "sensing,speed,hawkishness,aggression,"
        // Physical contests, predation and foraging state (appended). h_* = hold weights, c_* = combat weights.
        + "target_prey_id,in_fight,foraging_paused,fight_tendency,combat_tendency,"
        + "h_bias,h_own_energy,h_opp_energy,h_owner,h_duration,c_bias,c_own_energy,c_opp_energy,c_attacker,c_duration,size,diet,lineage,"
        + "tag,tolerance,hunger,"
        // Second parent of a sexually produced organism (0 for founders and fission children).
        + "mate_id";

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
        var config = world.Config;
        foreach (var o in world.Organisms)
        {
            var g = o.Genome;
            var h = g.Hold;
            var c = g.Combat;
            _writer.WriteLine(string.Join(',',
                world.Tick.ToString(ic), o.Id.ToString(ic), o.ParentId.ToString(ic),
                o.Generation.ToString(ic), o.BirthTick.ToString(ic), o.Age.ToString(ic), o.ChildCount.ToString(ic),
                Csv.F(o.Position.X), Csv.F(o.Position.Y), Csv.F(o.Heading), Csv.F(o.Energy),
                world.PatchIndexOf(o.Position).ToString(ic), o.TargetFoodId.ToString(ic),
                Csv.F(g.SensingRadius), Csv.F(g.Speed), Csv.F(g.Hawkishness), Csv.F(g.Aggression),
                o.TargetPreyId.ToString(ic), Csv.B(o.Fight != null), Csv.B(o.IsForagingPaused(world.Tick)),
                Csv.F(Behaviour.FightTendency(config, g)), Csv.F(Behaviour.CombatTendency(g)),
                Csv.F(h.Bias), Csv.F(h.OwnEnergy), Csv.F(h.OpponentEnergy), Csv.F(h.Owner), Csv.F(h.Duration),
                Csv.F(c.Bias), Csv.F(c.OwnEnergy), Csv.F(c.OpponentEnergy), Csv.F(c.Owner), Csv.F(c.Duration), Csv.F(g.Size), Csv.F(g.Diet), o.Lineage.ToString(ic),
                Csv.F(g.Tag), Csv.F(g.Tolerance), Csv.F(g.Hunger), o.MateId.ToString(ic)));
        }
    }

    public void Dispose() => _writer.Dispose();
}

/// <summary>One row per contest or attack: raw material for the empirical payoff matrix.</summary>
public sealed class ContestLogger : IDisposable
{
    public const string Header =
        "tick,kind,food_id,x,y,patch,a_id,b_id,a_hawkishness,b_hawkishness,a_strategy,b_strategy,"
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

    /// <summary>Writes the contests resolved during the world's most recent tick.</summary>
    public void Write(World world)
    {
        foreach (var r in world.ContestsThisTick)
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
                world.PatchIndexOf(r.Position).ToString(CultureInfo.InvariantCulture),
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

/// <summary>
/// births.csv: one row per organism when it is created (founders at tick 0), with its full genome.
/// deaths.csv: one row per death with cause, age and number of children.
/// Together they give every organism's genome and lifetime, so contest participants can be typed by id.
/// </summary>
public sealed class LifeLogger : IDisposable
{
    public const string BirthHeader =
        "tick,id,parent_id,generation,x,y,energy,sensing,speed,hawkishness,aggression,"
        + "h_bias,h_own_energy,h_opp_energy,h_owner,h_duration,c_bias,c_own_energy,c_opp_energy,c_attacker,c_duration,size,diet,lineage,"
        + "tag,tolerance,hunger,"
        // Second parent of a sexually produced organism (0 for founders and fission children).
        + "mate_id";

    public const string DeathHeader = "tick,id,cause,age,children,x,y";

    private readonly TextWriter _births;
    private readonly TextWriter _deaths;

    public LifeLogger(TextWriter births, TextWriter deaths)
    {
        _births = births;
        _deaths = deaths;
        _births.WriteLine(BirthHeader);
        _deaths.WriteLine(DeathHeader);
    }

    public LifeLogger(string birthsPath, string deathsPath) : this(new StreamWriter(birthsPath), new StreamWriter(deathsPath))
    {
    }

    /// <summary>Writes the births and deaths of the world's most recent tick (or the founders before the first Step).</summary>
    public void Write(World world)
    {
        var ic = CultureInfo.InvariantCulture;
        foreach (var o in world.BirthsThisTick)
        {
            var g = o.Genome;
            var h = g.Hold;
            var c = g.Combat;
            _births.WriteLine(string.Join(',',
                o.BirthTick.ToString(ic), o.Id.ToString(ic), o.ParentId.ToString(ic), o.Generation.ToString(ic),
                Csv.F(o.Position.X), Csv.F(o.Position.Y), Csv.F(o.Energy),
                Csv.F(g.SensingRadius), Csv.F(g.Speed), Csv.F(g.Hawkishness), Csv.F(g.Aggression),
                Csv.F(h.Bias), Csv.F(h.OwnEnergy), Csv.F(h.OpponentEnergy), Csv.F(h.Owner), Csv.F(h.Duration),
                Csv.F(c.Bias), Csv.F(c.OwnEnergy), Csv.F(c.OpponentEnergy), Csv.F(c.Owner), Csv.F(c.Duration), Csv.F(g.Size), Csv.F(g.Diet), o.Lineage.ToString(ic),
                Csv.F(g.Tag), Csv.F(g.Tolerance), Csv.F(g.Hunger), o.MateId.ToString(ic)));
        }

        foreach (var d in world.DeathsThisTick)
        {
            _deaths.WriteLine(string.Join(',',
                d.Tick.ToString(ic), d.OrganismId.ToString(ic), d.Cause.ToString(), d.Age.ToString(ic),
                d.ChildCount.ToString(ic), Csv.F(d.Position.X), Csv.F(d.Position.Y)));
        }
    }

    public void Dispose()
    {
        _births.Dispose();
        _deaths.Dispose();
    }
}
