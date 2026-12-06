using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Logging;

public readonly record struct GeneStats(double Mean, double StdDev)
{
    public static GeneStats Compute(IReadOnlyList<Organism> organisms, Func<Genome, double> gene)
        => Compute(organisms, o => gene(o.Genome));

    public static GeneStats Compute(IReadOnlyList<Organism> organisms, Func<Organism, double> value)
    {
        if (organisms.Count == 0) return new GeneStats(double.NaN, double.NaN);

        double sum = 0;
        foreach (var o in organisms) sum += value(o);
        double mean = sum / organisms.Count;

        double sumSq = 0;
        foreach (var o in organisms)
        {
            double d = value(o) - mean;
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
    int MaxGeneration,
    /// <summary>Hawkishness in matrix mode; P(hold) at the start of an even fight in physical mode.</summary>
    GeneStats FightTendency,
    GeneStats HoldBias,
    GeneStats HoldOwnEnergy,
    GeneStats HoldOpponentEnergy,
    GeneStats HoldOwner,
    GeneStats HoldDuration,
    /// <summary>P(fight) at the start of an even attack (aggression toggle).</summary>
    GeneStats CombatTendency,
    GeneStats CombatBias,
    GeneStats CombatOwnEnergy,
    GeneStats CombatOpponentEnergy,
    GeneStats CombatAttacker,
    /// <summary>Organisms hunting another organism this tick.</summary>
    int Hunters,
    /// <summary>Body size z (1 for everyone unless size is enabled).</summary>
    GeneStats Size,
    /// <summary>Diet d (0 for everyone unless diet is enabled).</summary>
    GeneStats Diet,
    /// <summary>Living members of the invader lineage (invasion test; 0 otherwise).</summary>
    int Invaders,
    /// <summary>Tag clusters with at least species.minSpeciesSize members (species toggle; 0 otherwise).</summary>
    int SpeciesCount,
    /// <summary>Tolerance and hunger genes (0 for everyone unless species is enabled).</summary>
    GeneStats Tolerance,
    GeneStats Hunger,
    /// <summary>Ready to mate but not yet mated (sex toggle; 0 otherwise).</summary>
    int WaitingForMate)
{
    public static PopulationSummary Compute(World world)
    {
        var organisms = world.Organisms;
        double energy = 0;
        int maxGeneration = 0;
        int hunters = 0;
        foreach (var o in organisms)
        {
            if (o.TargetPreyId >= 0) hunters++;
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
            maxGeneration,
            GeneStats.Compute(organisms, g => Behaviour.FightTendency(world.Config, g)),
            GeneStats.Compute(organisms, g => g.Hold.Bias),
            GeneStats.Compute(organisms, g => g.Hold.OwnEnergy),
            GeneStats.Compute(organisms, g => g.Hold.OpponentEnergy),
            GeneStats.Compute(organisms, g => g.Hold.Owner),
            GeneStats.Compute(organisms, g => g.Hold.Duration),
            GeneStats.Compute(organisms, g => Behaviour.CombatTendency(g)),
            GeneStats.Compute(organisms, g => g.Combat.Bias),
            GeneStats.Compute(organisms, g => g.Combat.OwnEnergy),
            GeneStats.Compute(organisms, g => g.Combat.OpponentEnergy),
            GeneStats.Compute(organisms, g => g.Combat.Owner),
            hunters,
            GeneStats.Compute(organisms, g => g.Size),
            GeneStats.Compute(organisms, g => g.Diet),
            organisms.Count(o => o.Lineage != 0),
            Rules.Species.Count(world),
            GeneStats.Compute(organisms, g => g.Tolerance),
            GeneStats.Compute(organisms, g => g.Hunger),
            organisms.Count(o => o.ReadySinceTick >= 0));
    }
}

/// <summary>Formatting shared by the Runner console and the viewer HUD.</summary>
public static class TextFormat
{
    /// <summary>Always-signed, two decimals, and never "-0.00" for values that round to zero.</summary>
    public static string Signed(double value)
    {
        double rounded = Math.Round(value, 2) + 0.0; // + 0.0 turns -0 into +0
        return rounded.ToString("+0.00;-0.00;+0.00", System.Globalization.CultureInfo.InvariantCulture);
    }
}
