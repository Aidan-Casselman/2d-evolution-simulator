namespace EvolutionSim.Sim.Core;

public enum DeathCause
{
    Starvation,
    Killed,
}

public sealed class Organism
{
    internal Organism(int id, int parentId, int generation, int birthTick, Genome genome, Vec2 position, double heading, double energy)
    {
        Id = id;
        ParentId = parentId;
        Generation = generation;
        BirthTick = birthTick;
        Genome = genome;
        Position = position;
        Heading = heading;
        Energy = energy;
    }

    public int Id { get; }
    /// <summary>0 for founders.</summary>
    public int ParentId { get; }
    public int Generation { get; }
    public int BirthTick { get; }
    public Genome Genome { get; }

    public Vec2 Position { get; internal set; }
    /// <summary>Radians.</summary>
    public double Heading { get; internal set; }
    public double Energy { get; internal set; }
    public int Age { get; internal set; }
    public int ChildCount { get; internal set; }

    public bool Alive { get; internal set; } = true;
    public DeathCause? DeathCause { get; internal set; }

    /// <summary>Food this organism steered toward this tick, or -1 when wandering. Used by contests and the viewer.</summary>
    public int TargetFoodId { get; internal set; } = -1;

    /// <summary>First tick at which this organism may eat again (see EatingConfig.DigestTicks).</summary>
    public int DigestEndTick { get; internal set; }

    public bool IsDigesting(int tick) => tick < DigestEndTick;

    /// <summary>First tick at which an organism that left a physical fight may seek food again.</summary>
    public int RetreatEndTick { get; internal set; }

    public bool IsRetreating(int tick) => tick < RetreatEndTick;

    /// <summary>Digesting or retreating: ignores food and wanders.</summary>
    public bool IsForagingPaused(int tick) => IsDigesting(tick) || IsRetreating(tick);

    /// <summary>The physical contest this organism is locked in, or null.</summary>
    public Fight? Fight { get; internal set; }

    // One food interaction and one attack per organism per tick.
    internal int LastFoodActionTick = -1;
    internal int LastAttackTick = -1;
}
