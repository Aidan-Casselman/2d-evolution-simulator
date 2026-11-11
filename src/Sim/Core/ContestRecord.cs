namespace EvolutionSim.Sim.Core;

public enum ContestKind
{
    /// <summary>Two organisms at the same food (Hawk-Dove).</summary>
    Food,
    /// <summary>Unprovoked attack (aggression toggle). A is the attacker.</summary>
    Attack,
    /// <summary>Physical contest over food, recorded when it ends. A is the owner (arrived first), B the intruder.</summary>
    Fight,
}

/// <summary>
/// One pairwise interaction. Matrix contests and attacks: payoffs are the net energy change from the
/// interaction itself (V, V/2, 0, or -C), not including metabolism. Physical fights: payoffs are the full
/// energy change from the start of the fight to its end (food gained, damage taken, metabolism while
/// fighting), and -start energy for an organism that died. AEscalated/BEscalated mean "was still holding
/// at the end" for fights.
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
    bool BDied,
    int Duration = 0,
    double AStartEnergy = double.NaN,
    double BStartEnergy = double.NaN,
    double AHold = double.NaN,
    double BHold = double.NaN);
