using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Every effect of the body-size gene, in one place (see SizeConfig). Each method branches on size.enabled
/// rather than multiplying by 1, so runs with size off are bit-identical to runs from before size existed.
/// </summary>
public static class BodySize
{
    /// <summary>The organism's size z (1 when size is off).</summary>
    public static double Of(World world, Organism organism) =>
        world.Config.Size.Enabled ? organism.Genome.Size : 1;

    /// <summary>Body radius: organism.bodyRadius * z.</summary>
    public static double Radius(World world, Organism organism) =>
        world.Config.Size.Enabled ? world.Config.Organism.BodyRadius * organism.Genome.Size : world.Config.Organism.BodyRadius;

    /// <summary>Centre distance at which this organism has enveloped a food item (grows with its radius).</summary>
    public static double EatDistance(World world, Organism organism) =>
        world.Config.Size.Enabled
            ? world.Config.Eating.EatDistance(Radius(world, organism), world.Config.Food.Radius)
            : world.Config.EatDistance;

    /// <summary>Largest radius any organism can have; query radii are scaled by this, then filtered per organism.</summary>
    public static double MaxScale(World world) => world.Config.Size.Enabled ? world.Config.Genes.Size.Max : 1;

    /// <summary>Factor on damage dealt by <paramref name="attacker"/> to <paramref name="defender"/>: (z_a / z_d)^strength.</summary>
    public static double StrengthFactor(World world, Organism attacker, Organism defender) =>
        world.Config.Size.Enabled
            ? Math.Pow(attacker.Genome.Size / defender.Genome.Size, world.Config.Size.StrengthExponent)
            : 1;

    /// <summary>Energy needed to reproduce: threshold * z.</summary>
    public static double ReproductionThreshold(World world, Organism organism) =>
        world.Config.Size.Enabled
            ? world.Config.Reproduction.Threshold * organism.Genome.Size
            : world.Config.Reproduction.Threshold;

    /// <summary>Energy paid to reproduce: cost * z.</summary>
    public static double ReproductionCost(World world, Organism organism) =>
        world.Config.Size.Enabled
            ? world.Config.Reproduction.Cost * organism.Genome.Size
            : world.Config.Reproduction.Cost;

    /// <summary>Energy gained by eating a killed organism: killEnergyMultiplier * V * z_prey.</summary>
    public static double KillValue(World world, Organism prey)
    {
        double value = world.Config.Aggression.KillEnergyMultiplier * world.Config.Food.Value;
        return world.Config.Size.Enabled ? value * prey.Genome.Size : value;
    }
}
