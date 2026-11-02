using EvolutionSim.Sim.Config;

namespace EvolutionSim.Sim.Core;

/// <summary>The heritable part of an organism. Everything else (physics, metabolism) is shared.</summary>
/// <param name="SensingRadius">How far the organism can see food and others.</param>
/// <param name="Speed">Units moved per tick.</param>
/// <param name="Hawkishness">Probability of escalating in a food contest.</param>
/// <param name="Aggression">Probability of an unprovoked attack on a nearby organism (toggle).</param>
public readonly record struct Genome(double SensingRadius, double Speed, double Hawkishness, double Aggression)
{
    public static Genome CreateInitial(GenesConfig genes, SimRandom rng)
    {
        double hawkishness = genes.HawkishnessInit switch
        {
            HawkishnessInit.Uniform => rng.Range(genes.Hawkishness.Min, genes.Hawkishness.Max),
            HawkishnessInit.Fixed => genes.Hawkishness.Initial,
            HawkishnessInit.Binary => rng.Chance(genes.InitialHawkFraction) ? genes.Hawkishness.Max : genes.Hawkishness.Min,
            _ => throw new ArgumentOutOfRangeException(nameof(genes), genes.HawkishnessInit, "Unknown hawkishness init"),
        };

        return new Genome(
            genes.SensingRadius.Initial,
            genes.Speed.Initial,
            hawkishness,
            genes.Aggression.Initial);
    }
}
