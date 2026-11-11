using EvolutionSim.Sim.Config;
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
        if (organism.Fight != null)
        {
            // Locked in a physical contest: stays put at the food.
            organism.TargetFoodId = organism.Fight.Food.Id;
            return;
        }

        double step = organism.Genome.Speed;
        // A digesting or retreating organism ignores food and wanders.
        var target = organism.IsForagingPaused(world.Tick)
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

    /// <summary>
    /// Physical contests: probability of holding this tick, from the organism's evolved weights and what it
    /// can observe (own energy, opponent's energy, whether it got there first, how long the fight has lasted).
    /// </summary>
    public static double HoldProbability(World world, Organism self, Organism opponent, bool isOwner, int ticksElapsed)
    {
        var w = self.Genome.Hold;
        double scale = world.Config.Reproduction.Threshold;
        double x = w.Bias
            + w.OwnEnergy * self.Energy / scale
            + w.OpponentEnergy * opponent.Energy / scale
            + w.Owner * (isOwner ? 1 : -1)
            + w.Duration * ticksElapsed / 10.0;
        return Sigmoid(x);
    }

    public static bool DecideHold(World world, Organism self, Organism opponent, bool isOwner, int ticksElapsed) =>
        world.Rng.Chance(HoldProbability(world, self, opponent, isOwner, ticksElapsed));

    /// <summary>
    /// One number per genome for colouring and summaries: hawkishness in matrix mode; in physical mode, the
    /// probability of holding at the start of an even fight (both at half the reproduction threshold, role-neutral).
    /// </summary>
    public static double FightTendency(SimConfig config, Genome genome)
    {
        if (config.Contest.Mode == ContestMode.Matrix) return genome.Hawkishness;
        var w = genome.Hold;
        return Sigmoid(w.Bias + 0.5 * (w.OwnEnergy + w.OpponentEnergy));
    }

    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));
}
