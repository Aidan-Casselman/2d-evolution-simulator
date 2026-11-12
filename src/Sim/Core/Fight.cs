namespace EvolutionSim.Sim.Core;

public enum FightKind
{
    /// <summary>Physical contest over a food item (contest mode "physical").</summary>
    Food,
    /// <summary>Predation attempt (aggression toggle). Owner = attacker, Intruder = defender, no food.</summary>
    Attack,
}

/// <summary>
/// A multi-tick fight in progress. Both organisms stay where they are; each tick each one decides whether
/// to keep going.
/// Food fights: Owner reached the food first, Intruder arrived second; the food is reserved for the two.
/// Attacks: Owner is the attacker and Intruder the defender; there is no food, the prize is the loser's body.
/// </summary>
public sealed class Fight
{
    internal Fight(FightKind kind, Organism owner, Organism intruder, Food? food, int startTick)
    {
        Kind = kind;
        Owner = owner;
        Intruder = intruder;
        Food = food;
        StartTick = startTick;
        OwnerStartEnergy = owner.Energy;
        IntruderStartEnergy = intruder.Energy;
    }

    public FightKind Kind { get; }
    /// <summary>The organism that reached the food first, or the attacker.</summary>
    public Organism Owner { get; }
    /// <summary>The organism that arrived while the owner was eating, or the defender.</summary>
    public Organism Intruder { get; }
    /// <summary>The contested food. Null for attacks.</summary>
    public Food? Food { get; }
    public int StartTick { get; }
    /// <summary>Ticks in which both fought and took damage.</summary>
    public int Exchanges { get; internal set; }

    internal double OwnerStartEnergy { get; }
    internal double IntruderStartEnergy { get; }
    internal bool Ended { get; set; }

    public Organism Opponent(Organism organism) => organism == Owner ? Intruder : Owner;

    /// <summary>Where to draw it: the food, or the midpoint between attacker and defender.</summary>
    public Vec2 Position => Food?.Position ?? Intruder.Position;
}
