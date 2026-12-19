using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Every effect of the diet gene, in one place (see DietConfig). Diet d in [0, 1]: 0 = pure herbivore,
/// 1 = pure carnivore. Energy from food items is scaled by (1 - d)^shape and energy from a kill by d^shape,
/// so being better at one costs efficiency at the other. Each method branches on diet.enabled, so runs with
/// diet off are bit-identical to runs from before diet existed (everyone digests both fully).
/// </summary>
public static class Diet
{
    /// <summary>The organism's diet d (0 = herbivore when diet is off; it is not used then).</summary>
    public static double Of(World world, Organism organism) =>
        world.Config.Diet.Enabled ? organism.Genome.Diet : 0;

    /// <summary>Digests plants well enough to bother eating them (diet.minEfficiency; always true when that is 0).</summary>
    public static bool EatsPlants(World world, Organism organism) =>
        world.Config.Diet.MinEfficiency == 0 || PlantGain(world, organism, 1) >= world.Config.Diet.MinEfficiency;

    /// <summary>Digests meat well enough to bother hunting (diet.minEfficiency; always true when that is 0).</summary>
    public static bool EatsMeat(World world, Organism organism) =>
        world.Config.Diet.MinEfficiency == 0 || MeatGain(world, organism, 1) >= world.Config.Diet.MinEfficiency;

    /// <summary>Energy actually gained from <paramref name="amount"/> of plant food: amount * (1 - d)^shape.</summary>
    public static double PlantGain(World world, Organism organism, double amount) =>
        world.Config.Diet.Enabled
            ? amount * Math.Pow(1 - organism.Genome.Diet, world.Config.Diet.Shape)
            : amount;

    /// <summary>Energy actually gained from <paramref name="amount"/> of meat (a kill): amount * d^shape.</summary>
    public static double MeatGain(World world, Organism organism, double amount) =>
        world.Config.Diet.Enabled
            ? amount * Math.Pow(organism.Genome.Diet, world.Config.Diet.Shape)
            : amount;
}
