using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

internal static class Metabolism
{
    /// <summary>Per-tick energy cost. Every useful trait has a cost, otherwise evolution maxes it out.</summary>
    public static double CostPerTick(World world, Genome genome)
    {
        var e = world.Config.Energy;
        if (world.Config.Size.Enabled)
        {
            // Bigger bodies cost more to run (baseline * z^0.75 by default) and to move (* z).
            double z = genome.Size;
            return e.BaselineDrain * Math.Pow(z, world.Config.Size.MetabolicExponent)
                + e.MoveCostCoeff * z * genome.Speed * genome.Speed
                + e.SenseCostCoeff * genome.SensingRadius;
        }
        return e.BaselineDrain
            + e.MoveCostCoeff * genome.Speed * genome.Speed
            + e.SenseCostCoeff * genome.SensingRadius;
    }

    /// <summary>The movement part of <see cref="CostPerTick"/>.</summary>
    internal static double MoveCost(World world, Genome genome) =>
        world.Config.Energy.MoveCostCoeff * genome.Speed * genome.Speed * (world.Config.Size.Enabled ? genome.Size : 1);

    public static void Apply(World world, Organism organism)
    {
        double cost = CostPerTick(world, organism.Genome);
        if (organism.Resting) cost -= MoveCost(world, organism.Genome); // eating.restWhileDigesting
        organism.Energy -= cost;
        organism.Age++;
        if (organism.Energy <= 0)
            world.Kill(organism, DeathCause.Starvation);
        // organism.backgroundMortality: one draw per organism per tick, only when it is on (bit-identical when off).
        else if (world.Config.Organism.BackgroundMortality > 0 && world.Rng.Chance(world.Config.Organism.BackgroundMortality))
            world.Kill(organism, DeathCause.Background);
    }
}
