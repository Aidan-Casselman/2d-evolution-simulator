using EvolutionSim.Sim.Config;

namespace EvolutionSim.Sim.Core;

/// <summary>The heritable part of an organism. Everything else (physics, metabolism) is shared.</summary>
/// <param name="SensingRadius">How far the organism can see food and others.</param>
/// <param name="Speed">Units moved per tick.</param>
/// <param name="Hawkishness">Probability of escalating in a food contest (matrix contest mode only).</param>
/// <param name="Aggression">How strongly the organism prefers hunting other organisms over food (aggression toggle). 0 = never hunts.</param>
/// <param name="Hold">Decision weights for physical contests (physical contest mode only).</param>
/// <param name="Combat">Fight-or-flee decision weights for attacks (aggression toggle only).</param>
/// <param name="Size">Body size relative to the standard organism (size toggle only; 1 otherwise).</param>
/// <param name="Diet">0 = herbivore, 1 = carnivore: efficiency on plants vs meat (diet toggle only; 0 otherwise).</param>
/// <param name="Tag">Species tag, a point on a circle of circumference 1 (species toggle only; 0 otherwise).</param>
/// <param name="Tolerance">Largest tag distance still counted as own species (species toggle only).</param>
/// <param name="Hunger">Hunts its own species below this fraction of the reproduction threshold (species toggle only).</param>
public readonly record struct Genome(
    double SensingRadius,
    double Speed,
    double Hawkishness,
    double Aggression,
    HoldWeights Hold = default,
    HoldWeights Combat = default,
    double Size = 1,
    double Diet = 0,
    double Tag = 0,
    double Tolerance = 0,
    double Hunger = 0)
{
    public static Genome CreateInitial(SimConfig config, SimRandom rng)
    {
        var genes = config.Genes;
        double hawkishness = genes.HawkishnessInit switch
        {
            HawkishnessInit.Uniform => rng.Range(genes.Hawkishness.Min, genes.Hawkishness.Max),
            HawkishnessInit.Fixed => genes.Hawkishness.Initial,
            HawkishnessInit.Binary => rng.Chance(genes.InitialHawkFraction) ? genes.Hawkishness.Max : genes.Hawkishness.Min,
            _ => throw new ArgumentOutOfRangeException(nameof(config), genes.HawkishnessInit, "Unknown hawkishness init"),
        };

        // Only draw weights in physical mode, so matrix-mode runs keep their exact RNG sequence.
        var hold = config.Contest.Mode == ContestMode.Physical
            ? HoldWeights.CreateInitial(genes.HoldWeights, rng)
            : default;
        // Same rule for the fight-or-flee weights: only drawn when predation is on.
        var combat = config.Aggression.Enabled
            ? HoldWeights.CreateInitial(genes.CombatWeights, rng)
            : default;

        // Drawn last and only with species on, so runs without species keep their exact RNG sequence.
        var species = config.Species;
        double tag = !species.Enabled ? 0
            : species.FounderSpecies > 0 ? rng.NextInt(species.FounderSpecies) / (double)species.FounderSpecies
            : rng.NextDouble();

        return new Genome(
            genes.SensingRadius.Initial,
            genes.Speed.Initial,
            hawkishness,
            genes.Aggression.Initial,
            hold,
            combat,
            config.Size.Enabled ? genes.Size.Initial : 1,
            config.Diet.Enabled ? genes.Diet.Initial : 0,
            tag,
            species.Enabled ? genes.Tolerance.Initial : 0,
            species.Enabled ? genes.Hunger.Initial : 0);
    }
}

/// <summary>
/// Weights of the evolved hold-or-leave rule used in physical contests. Each tick of a fight:
/// P(hold) = sigmoid(Bias + OwnEnergy * e_self + OpponentEnergy * e_opp + Owner * role + Duration * t),
/// where energies are divided by the reproduction threshold, role is +1 for the organism that reached
/// the food first and -1 for the intruder, and t is fight length in ticks / 10.
/// Nothing in the code says "Hawk", "Dove" or "Bourgeois": any such strategy has to evolve in these weights.
/// The same layout is reused for the fight-or-flee rule in attacks (Genome.Combat), where the role input
/// (the <c>Owner</c> weight) is +1 for the attacker and -1 for the defender.
/// </summary>
public readonly record struct HoldWeights(double Bias, double OwnEnergy, double OpponentEnergy, double Owner, double Duration)
{
    /// <summary>
    /// Founders start unconditional (only the bias differs, uniform over the gene range), like the mixed
    /// strategies of the matrix mode. Any conditioning on energy, role or time has to evolve.
    /// </summary>
    public static HoldWeights CreateInitial(GeneRange range, SimRandom rng) =>
        new(rng.Range(range.Min, range.Max), range.Initial, range.Initial, range.Initial, range.Initial);
}
