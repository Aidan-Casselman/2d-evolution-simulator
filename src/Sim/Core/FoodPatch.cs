namespace EvolutionSim.Sim.Core;

/// <summary>
/// A Gaussian food source. With patch depletion on, it yields a fixed number of items, then goes
/// dormant and later reappears somewhere else with full capacity.
/// </summary>
public sealed class FoodPatch
{
    internal FoodPatch(Vec2 position, int capacity)
    {
        Position = position;
        Remaining = capacity;
    }

    public Vec2 Position { get; internal set; }

    /// <summary>Food items this patch can still produce. Unused while depletion is off.</summary>
    public int Remaining { get; internal set; }

    /// <summary>False while exhausted and waiting to respawn.</summary>
    public bool Active { get; internal set; } = true;

    /// <summary>Tick at which a dormant patch reappears. Only meaningful while inactive.</summary>
    public int RespawnTick { get; internal set; }
}
