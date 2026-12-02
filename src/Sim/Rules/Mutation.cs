using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

internal static class Mutation
{
    /// <summary>Gaussian nudge per gene (sigma = fraction of the gene's range), clamped to the range.</summary>
    public static Genome Mutate(Genome parent, World world)
    {
        var genes = world.Config.Genes;
        double sigmaFraction = world.Config.Mutation.SigmaFraction;
        var rng = world.Rng;

        return new Genome(
            MutateGene(parent.SensingRadius, genes.SensingRadius, sigmaFraction, rng),
            MutateGene(parent.Speed, genes.Speed, sigmaFraction, rng),
            MutateGene(parent.Hawkishness, genes.Hawkishness, sigmaFraction, rng),
            MutateGene(parent.Aggression, genes.Aggression, sigmaFraction, rng),
            // Matrix mode skips these draws so its RNG sequence (and results) are unchanged.
            world.Config.Contest.Mode == ContestMode.Physical
                ? MutateHold(parent.Hold, genes.HoldWeights, sigmaFraction, rng)
                : parent.Hold,
            world.Config.Aggression.Enabled
                ? MutateHold(parent.Combat, genes.CombatWeights, sigmaFraction, rng)
                : parent.Combat,
            // Drawn last and only with size on, so runs without size keep their exact RNG sequence.
            world.Config.Size.Enabled
                ? MutateGene(parent.Size, genes.Size, sigmaFraction, rng)
                : parent.Size,
            // Also drawn only when enabled, after size, so runs without diet keep their RNG sequence.
            world.Config.Diet.Enabled
                ? MutateGene(parent.Diet, genes.Diet, sigmaFraction, rng)
                : parent.Diet,
            // Species genes last, only with species on (tag, then tolerance, then hunger).
            world.Config.Species.Enabled ? MutateTag(parent.Tag, genes.Tag, sigmaFraction, rng) : parent.Tag,
            world.Config.Species.Enabled ? MutateGene(parent.Tolerance, genes.Tolerance, sigmaFraction, rng) : parent.Tolerance,
            world.Config.Species.Enabled ? MutateGene(parent.Hunger, genes.Hunger, sigmaFraction, rng) : parent.Hunger);
    }

    /// <summary>Like MutateGene, but the tag wraps round its circle instead of being clamped at 0 and 1.</summary>
    private static double MutateTag(double tag, GeneRange range, double sigmaFraction, SimRandom rng)
    {
        double fraction = range.SigmaFraction ?? sigmaFraction;
        if (!range.Mutate || fraction <= 0) return tag;
        return Species.Wrap(tag + rng.NextGaussian() * fraction);
    }

    private static HoldWeights MutateHold(HoldWeights w, GeneRange range, double sigmaFraction, SimRandom rng) => new(
        MutateGene(w.Bias, range, sigmaFraction, rng),
        MutateGene(w.OwnEnergy, range, sigmaFraction, rng),
        MutateGene(w.OpponentEnergy, range, sigmaFraction, rng),
        MutateGene(w.Owner, range, sigmaFraction, rng),
        MutateGene(w.Duration, range, sigmaFraction, rng));

    private static double MutateGene(double value, GeneRange range, double sigmaFraction, SimRandom rng)
    {
        // A gene's own sigmaFraction, if set, overrides the global one (per-gene mutation rates).
        double fraction = range.SigmaFraction ?? sigmaFraction;
        if (!range.Mutate || fraction <= 0) return value;
        double sigma = fraction * (range.Max - range.Min);
        return range.Clamp(value + rng.NextGaussian() * sigma);
    }
}
