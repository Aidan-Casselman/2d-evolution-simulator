using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Strategies;

/// <summary>
/// The genome-driven decisions an organism makes. Kept in one place so a different controller
/// (human, RL, LLM) can later replace it behind a common interface.
/// </summary>
public static class Behaviour
{
    /// <summary>Head for the nearest visible food, otherwise wander.</summary>
    public static void Move(World world, Organism organism)
    {
        double step = organism.Genome.Speed;
        // A digesting organism ignores food and wanders.
        var target = organism.IsDigesting(world.Tick)
            ? null
            : world.NearestFood(organism.Position, organism.Genome.SensingRadius);

        if (target != null)
        {
            organism.TargetFoodId = target.Id;
            var delta = world.Space.Delta(organism.Position, target.Position);
            double distance = delta.Length;
            if (distance > 1e-9)
                organism.Heading = Math.Atan2(delta.Y, delta.X);
            // Don't overshoot: stop on top of the food so it can be enveloped.
            step = Math.Min(step, distance);
        }
        else
        {
            organism.TargetFoodId = -1;
            double turn = world.Rng.NextGaussian() * world.Config.Organism.WanderTurnSigma;
            organism.Heading = Math.IEEERemainder(organism.Heading + turn, 2 * Math.PI);
        }

        organism.Position = world.Space.Wrap(organism.Position + Vec2.FromAngle(organism.Heading) * step);
    }

    /// <summary>Hawk (true) or Dove (false) for this one contest.</summary>
    public static bool DecideEscalate(World world, Organism organism) =>
        world.Rng.Chance(organism.Genome.Hawkishness);

    public static bool DecideAttack(World world, Organism organism) =>
        world.Rng.Chance(organism.Genome.Aggression);
}
