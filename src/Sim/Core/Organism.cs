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

    /// <summary>First tick at which an organism that fled an attack stops running.</summary>
    public int FleeEndTick { get; internal set; }

    public bool IsFleeing(int tick) => tick < FleeEndTick;

    /// <summary>Digesting, retreating or fleeing: ignores food (and prey).</summary>
    public bool IsForagingPaused(int tick) => IsDigesting(tick) || IsRetreating(tick) || IsFleeing(tick);

    /// <summary>The food fight or attack this organism is locked in, or null.</summary>
    public Fight? Fight { get; internal set; }

    /// <summary>Organism this one is hunting this tick, or -1. Used by attacks and the viewer.</summary>
    public int TargetPreyId { get; internal set; } = -1;

    /// <summary>First tick at which this organism may start another attack.</summary>
    public int AttackCooldownEndTick { get; internal set; }

    /// <summary>Parent, child or sibling (shared parent). Founders (parent id 0) are unrelated.</summary>
    public bool IsDirectKin(Organism other) =>
        other.ParentId == Id || ParentId == other.Id || (ParentId != 0 && ParentId == other.ParentId);

    // One food interaction per organism per tick.
    internal int LastFoodActionTick = -1;
}
