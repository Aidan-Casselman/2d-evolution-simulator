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

    public long FoodContests { get; internal set; }
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
    public long Attacks { get; internal set; }
}
