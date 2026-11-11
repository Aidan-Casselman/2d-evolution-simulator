namespace EvolutionSim.Sim.Core;

/// <summary>
/// A physical contest in progress (contest mode "physical"). Both organisms stay at the food; each tick
/// each one holds or leaves. The food is reserved for the two of them until the fight ends.
/// </summary>
public sealed class Fight
{
    internal Fight(Organism owner, Organism intruder, Food food, int startTick)
    {
        Owner = owner;
        Intruder = intruder;
        Food = food;
        StartTick = startTick;
        OwnerStartEnergy = owner.Energy;
        IntruderStartEnergy = intruder.Energy;
    }

    /// <summary>The organism that reached the food first.</summary>
    public Organism Owner { get; }
    /// <summary>The organism that arrived while the owner was eating.</summary>
    public Organism Intruder { get; }
    public Food Food { get; }
    public int StartTick { get; }
    /// <summary>Ticks in which both held and took damage.</summary>
    public int Exchanges { get; internal set; }

    internal double OwnerStartEnergy { get; }
    internal double IntruderStartEnergy { get; }
    internal bool Ended { get; set; }

    public Organism Opponent(Organism organism) => organism == Owner ? Intruder : Owner;
}
