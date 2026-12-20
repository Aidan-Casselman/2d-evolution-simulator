namespace EvolutionSim.Sim.Core;

/// <summary>
/// Every way an organism can die. Everything except Starvation counts as "killed" in the totals
/// (WorldStats.KilledDeaths), so the starvation/killed ratio stays available.
/// </summary>
public enum DeathCause
{
    /// <summary>Energy ran out from metabolism (also possible while locked in a fight).</summary>
    Starvation,
    /// <summary>Died fighting over food: a lost Hawk-Hawk contest (matrix) or damage in a physical food fight.</summary>
    FoodFight,
    /// <summary>Prey killed by a hunter, in an exchange or by the parting hit while fleeing.</summary>
    Predated,
    /// <summary>Hunter killed by the organism it attacked.</summary>
    KilledByPrey,
    /// <summary>Background mortality (organism.backgroundMortality): a death unrelated to food or fights.</summary>
    Background,
}

/// <summary>One death, for viewers and analysis. Position is where the organism died.</summary>
public readonly record struct DeathRecord(int Tick, int OrganismId, Vec2 Position, DeathCause Cause, int Age = 0, int ChildCount = 0);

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
    /// <summary>0 for founders. With sexual reproduction, the parent that initiated the mating.</summary>
    public int ParentId { get; }
    /// <summary>The second parent of a sexually produced child; 0 for founders and asexual (fission) children.</summary>
    public int MateId { get; internal set; }
    public int Generation { get; }
    public int BirthTick { get; }
    public Genome Genome { get; }

    public Vec2 Position { get; internal set; }
    /// <summary>Radians.</summary>
    public double Heading { get; internal set; }
    public double Energy { get; internal set; }
    public int Age { get; internal set; }
    /// <summary>Energy really paid to build this body (the reproduction cost its parent or parents paid).</summary>
    public double BodyEnergy { get; internal set; }
    /// <summary>Energy knocked out of it by the attack or fight it is in (bookkeeping for KillValueMode.Body).</summary>
    internal double Wounds { get; set; }
    /// <summary>Staying put to digest this tick (eating.restWhileDigesting): pays no movement cost.</summary>
    public bool Resting { get; internal set; }
    /// <summary>What it is digesting, or last digested (statistics and viewer only).</summary>
    public bool LastMealWasMeat { get; internal set; }
    public int ChildCount { get; internal set; }
    /// <summary>0 for residents; 1 for invasion-test invaders and all their descendants (inherited).</summary>
    public int Lineage { get; internal set; }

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

    /// <summary>Organism this one is heading for to mate this tick, or -1 (sex toggle). Used by the viewer.</summary>
    public int TargetMateId { get; internal set; } = -1;

    /// <summary>Tick this organism became ready to mate without having mated since, or -1 (sex toggle).</summary>
    public int ReadySinceTick { get; internal set; } = -1;

    /// <summary>First tick at which this organism may start another attack.</summary>
    public int AttackCooldownEndTick { get; internal set; }

    /// <summary>
    /// Parent, child or sibling (at least one shared parent). Founders (parent id 0) are unrelated. With sex off every
    /// MateId is 0, so the extra terms are always false and this is the original asexual rule.
    /// </summary>
    public bool IsDirectKin(Organism other) =>
        other.ParentId == Id || ParentId == other.Id || (ParentId != 0 && ParentId == other.ParentId)
        || other.MateId == Id || (MateId != 0 && MateId == other.Id)
        || (MateId != 0 && (MateId == other.MateId || MateId == other.ParentId))
        || (ParentId != 0 && ParentId == other.MateId);

    /// <summary>Tick this organism last took damage (fights, attacks, a lost Hawk-Hawk contest), or -1. Viewer feedback only.</summary>
    public int LastDamageTick { get; private set; } = -1;

    /// <summary>Amount of that most recent hit. Viewer feedback only.</summary>
    public double LastDamage { get; private set; }

    /// <summary>Lose energy to a hit and remember it. Same arithmetic as subtracting directly; no RNG, no feedback into the sim.</summary>
    internal void TakeDamage(double amount, int tick)
    {
        Wounds += Math.Min(amount, Math.Max(Energy, 0));
        Energy -= amount;
        MarkDamaged(amount, tick);
    }

    internal void MarkDamaged(double amount, int tick)
    {
        LastDamage = amount;
        LastDamageTick = tick;
    }

    // One food interaction per organism per tick.
    internal int LastFoodActionTick = -1;

    // One mating per organism per tick (sex toggle), as initiator or as mate.
    internal int LastMatedTick = -1;
}
