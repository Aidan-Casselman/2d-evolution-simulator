using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>Asexual fission: pay the cost, split the remainder evenly, child spawns adjacent with a mutated genome.</summary>
internal static class Reproduction
{
    public static void Apply(World world, List<Organism> order)
    {
        var config = world.Config.Reproduction;
        int cap = world.Config.Organism.MaxPopulation;

        foreach (var parent in order)
        {
            // No splitting mid-fight: it would change the fight's energy accounting.
            if (!parent.Alive || parent.Fight != null || parent.Energy < config.Threshold) continue;
            if (world.Population >= cap) return;

            double share = (parent.Energy - config.Cost) / 2;
            parent.Energy = share;

            var genome = Mutation.Mutate(parent.Genome, world);
            double angle = world.Rng.NextAngle();
            var position = parent.Position + Vec2.FromAngle(angle) * config.ChildOffset;
            world.AddOrganism(position, angle, share, genome, parent);
        }
    }
}
