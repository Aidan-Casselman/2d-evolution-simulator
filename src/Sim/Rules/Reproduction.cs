using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Asexual fission by default: pay the cost, split the remainder evenly, child spawns adjacent with a mutated genome.
/// With sex.enabled, ready organisms mate instead (see <see cref="Sex"/>).
/// </summary>
internal static class Reproduction
{
    public static void Apply(World world, List<Organism> order)
    {
        int cap = world.Config.Organism.MaxPopulation;
        bool sex = world.Config.Sex.Enabled;

        foreach (var parent in order)
        {
            if (sex)
            {
                if (!parent.Alive) continue;
                if (world.Population >= cap) return;
                Sex.TryReproduce(world, parent);
                continue;
            }

            // No splitting mid-fight: it would change the fight's energy accounting.
            // With size on, threshold and cost scale with the parent's size (a bigger child costs more to build).
            if (!parent.Alive || parent.Fight != null || parent.Energy < BodySize.ReproductionThreshold(world, parent)) continue;
            if (world.Population >= cap) return;
            Fission(world, parent);
        }
    }

    /// <summary>One asexual child: the parent pays the cost and splits what is left evenly with the child.</summary>
    internal static void Fission(World world, Organism parent)
    {
        double cost = BodySize.ReproductionCost(world, parent);
        double share = (parent.Energy - cost) / 2;
        parent.Energy = share;

        var genome = Mutation.Mutate(parent.Genome, world);
        double angle = world.Rng.NextAngle();
        var position = parent.Position + Vec2.FromAngle(angle) * world.Config.Reproduction.ChildOffset;
        world.AddOrganism(position, angle, share, genome, parent, bodyEnergy: cost);
    }
}
