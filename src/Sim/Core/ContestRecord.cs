namespace EvolutionSim.Sim.Core;

public enum ContestKind
{
    /// <summary>Two organisms at the same food (Hawk-Dove).</summary>
    Food,
    /// <summary>Unprovoked attack (aggression toggle). A is the attacker.</summary>
    Attack,
}

/// <summary>
/// One pairwise interaction. Payoffs are the net energy change from the interaction itself
/// (V, V/2, 0, or -C), not including metabolism.
/// </summary>
public readonly record struct ContestRecord(
    int Tick,
    ContestKind Kind,
    int FoodId,
    Vec2 Position,
    int AId,
    int BId,
    double AHawkishness,
    double BHawkishness,
    bool AEscalated,
    bool BEscalated,
    int WinnerId,
    double APayoff,
    double BPayoff,
    bool ADied,
    bool BDied);
