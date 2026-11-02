using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

internal static class Metabolism
{
    /// <summary>Per-tick energy cost. Every useful trait has a cost, otherwise evolution maxes it out.</summary>
    public static double CostPerTick(World world, Genome genome)
    {
        var e = world.Config.Energy;
        return e.BaselineDrain
            + e.MoveCostCoeff * genome.Speed * genome.Speed
            + e.SenseCostCoeff * genome.SensingRadius;
    }

    public static void Apply(World world, Organism organism)
    {
        organism.Energy -= CostPerTick(world, organism.Genome);
        organism.Age++;
        if (organism.Energy <= 0)
            world.Kill(organism, DeathCause.Starvation);
    }
}
