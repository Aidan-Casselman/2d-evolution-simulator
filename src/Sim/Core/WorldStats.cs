namespace EvolutionSim.Sim.Core;

/// <summary>Cumulative counters since tick 0.</summary>
public sealed class WorldStats
{
    public long Births { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    public long KilledDeaths { get; internal set; }
    public long FoodSpawned { get; internal set; }
    public long FoodEaten { get; internal set; }
    /// <summary>Patches that ran out of food (patch depletion only).</summary>
    public long PatchesExhausted { get; internal set; }

    // Physical contests (FoodContests counts every contest started, in either mode).
    public long OwnerWins { get; internal set; }
    public long IntruderWins { get; internal set; }
    /// <summary>Both left the same tick, or both died: nobody ate.</summary>
    public long NoWinner { get; internal set; }
    /// <summary>Total ticks in which both fighters held and took damage.</summary>
    public long FightExchanges { get; internal set; }

    public long FoodContests { get; internal set; }
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
    /// <summary>Attacks started (aggression toggle).</summary>
    public long Attacks { get; internal set; }
    /// <summary>Attacks that ended with the attacker killing and eating the defender.</summary>
    public long PredationKills { get; internal set; }
    /// <summary>Attacks that ended with the defender killing and eating the attacker.</summary>
    public long DefenderKills { get; internal set; }
    /// <summary>Attacks the defender fled from alive.</summary>
    public long Escapes { get; internal set; }
    /// <summary>Attacks the attacker gave up on.</summary>
    public long AttacksAbandoned { get; internal set; }
}
