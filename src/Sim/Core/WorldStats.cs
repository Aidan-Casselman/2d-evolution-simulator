namespace EvolutionSim.Sim.Core;

/// <summary>Cumulative counters since tick 0.</summary>
public sealed class WorldStats
{
    internal WorldStats(int patchCount)
    {
        var patches = new PatchCounters[patchCount];
        for (int i = 0; i < patchCount; i++) patches[i] = new PatchCounters();
        Patches = patches;
    }

    public long Births { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    public long KilledDeaths { get; internal set; }
    public long FoodSpawned { get; internal set; }
    public long FoodEaten { get; internal set; }

    public long FoodContests { get; internal set; }
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
    public long Attacks { get; internal set; }

    /// <summary>Same counters split by food patch (index matches World.FoodPatches). See logging.patchRadius.</summary>
    public IReadOnlyList<PatchCounters> Patches { get; }
    /// <summary>Events farther than logging.patchRadius from every patch.</summary>
    public PatchCounters Outside { get; } = new();
}

/// <summary>Cumulative counters for one region of the arena, attributed by event position.</summary>
public sealed class PatchCounters
{
    public long Births { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    public long KilledDeaths { get; internal set; }
    public long FoodSpawned { get; internal set; }
    public long FoodEaten { get; internal set; }
    public long FoodContests { get; internal set; }
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
}
