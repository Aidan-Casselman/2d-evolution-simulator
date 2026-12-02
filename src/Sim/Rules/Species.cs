using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Every effect of species recognition, in one place (see SpeciesConfig). Tags live on a circle of circumference 1,
/// so distances wrap (0.95 and 0.05 are 0.1 apart) and no tag value is special. A hunter spares any organism within
/// its own tolerance of its tag unless it is starving. Each method branches on species.enabled, so runs with species
/// off are bit-identical to runs from before species existed.
/// </summary>
public static class Species
{
    /// <summary>Circular distance between two tags, from 0 (same) to 0.5 (opposite sides of the circle).</summary>
    public static double TagDistance(double a, double b)
    {
        double d = Math.Abs(a - b) % 1.0;
        return Math.Min(d, 1.0 - d);
    }

    /// <summary>Whether <paramref name="self"/> counts <paramref name="other"/> as its own species (self's tolerance).</summary>
    public static bool Recognises(World world, Organism self, Organism other) =>
        world.Config.Species.Enabled && TagDistance(self.Genome.Tag, other.Genome.Tag) <= self.Genome.Tolerance;

    /// <summary>Starving enough to hunt its own species: energy below hunger x its reproduction threshold.</summary>
    public static bool IsStarving(World world, Organism organism) =>
        organism.Energy < organism.Genome.Hunger * BodySize.ReproductionThreshold(world, organism);

    /// <summary>Whether a hunter holds back from <paramref name="prey"/>: same species and not starving.</summary>
    public static bool Spares(World world, Organism hunter, Organism prey) =>
        Recognises(world, hunter, prey) && !IsStarving(world, hunter);

    /// <summary>A tag plus a Gaussian step, wrapped back onto the circle [0, 1).</summary>
    public static double Wrap(double tag)
    {
        double t = tag % 1.0;
        return t < 0 ? t + 1.0 : t;
    }

    /// <summary>
    /// Number of species among these tags: sort them round the circle, cut wherever neighbouring tags are more than
    /// <paramref name="gap"/> apart, and count the pieces with at least <paramref name="minSize"/> members. For logs
    /// and the HUD only; nothing in the simulation uses it.
    /// </summary>
    public static int Count(IEnumerable<double> tags, double gap, int minSize)
    {
        var sorted = tags.Select(Wrap).OrderBy(t => t).ToList();
        if (sorted.Count == 0) return 0;

        // Sizes of the runs between gaps, going once round the circle.
        var runs = new List<int>();
        int current = 1;
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] - sorted[i - 1] > gap)
            {
                runs.Add(current);
                current = 0;
            }
            current++;
        }
        runs.Add(current);

        // The circle closes: if the last and first tags are within the gap, the last run joins the first.
        bool wraps = sorted[0] + 1.0 - sorted[^1] <= gap;
        if (runs.Count == 1)
            return current >= minSize ? 1 : 0; // no gap anywhere, or a single tight cluster
        if (wraps)
        {
            runs[0] += runs[^1];
            runs.RemoveAt(runs.Count - 1);
        }
        return runs.Count(n => n >= minSize);
    }

    /// <summary>Species count for the living population with the configured clustering (0 when species is off).</summary>
    public static int Count(World world) =>
        world.Config.Species.Enabled
            ? Count(world.Organisms.Select(o => o.Genome.Tag), world.Config.Species.ClusterGap, world.Config.Species.MinSpeciesSize)
            : 0;
}
