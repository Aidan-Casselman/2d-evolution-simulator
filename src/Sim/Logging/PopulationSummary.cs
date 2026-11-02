using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Logging;

public readonly record struct GeneStats(double Mean, double StdDev)
{
    public static GeneStats Compute(IReadOnlyList<Organism> organisms, Func<Genome, double> gene)
    {
        if (organisms.Count == 0) return new GeneStats(double.NaN, double.NaN);

        double sum = 0;
        foreach (var o in organisms) sum += gene(o.Genome);
        double mean = sum / organisms.Count;

        double sumSq = 0;
        foreach (var o in organisms)
        {
            double d = gene(o.Genome) - mean;
            sumSq += d * d;
        }
        return new GeneStats(mean, Math.Sqrt(sumSq / organisms.Count));
    }
}

/// <summary>Snapshot of the population's genome distribution. Shared by the CSV logger and the viewer HUD.</summary>
public sealed record PopulationSummary(
    int Population,
    int FoodCount,
    GeneStats Sensing,
    GeneStats Speed,
    GeneStats Hawkishness,
    GeneStats Aggression,
    double MeanEnergy,
    int MaxGeneration)
{
    public static PopulationSummary Compute(World world)
    {
        var organisms = world.Organisms;
        double energy = 0;
        int maxGeneration = 0;
        foreach (var o in organisms)
        {
            energy += o.Energy;
            maxGeneration = Math.Max(maxGeneration, o.Generation);
        }

        return new PopulationSummary(
            organisms.Count,
            world.Food.Count,
            GeneStats.Compute(organisms, g => g.SensingRadius),
            GeneStats.Compute(organisms, g => g.Speed),
            GeneStats.Compute(organisms, g => g.Hawkishness),
            GeneStats.Compute(organisms, g => g.Aggression),
            organisms.Count == 0 ? double.NaN : energy / organisms.Count,
            maxGeneration);
    }
}
