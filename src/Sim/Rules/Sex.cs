using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Every effect of sexual reproduction, in one place (see SexConfig). An organism at its reproduction threshold is
/// ready; two ready, compatible organisms within sex.mateRange have one child. Nothing here is reached when sex is
/// off, so runs with sex off are bit-identical to runs from before it existed.
/// </summary>
public static class Sex
{
    /// <summary>At or above its reproduction threshold, and not locked in a fight.</summary>
    public static bool IsReady(World world, Organism organism) =>
        organism.Alive && organism.Fight == null && organism.Energy >= BodySize.ReproductionThreshold(world, organism);

    /// <summary>
    /// An organism can store at most a factor x its reproduction threshold; anything gained beyond that is wasted (and
    /// counted in WorldStats.EnergyWasted). With sex on the factor is sex.maxEnergyFactor: without it, organisms waiting
    /// for a mate keep eating and pile up energy, and a rich pair later turns it all into a burst of children. With sex
    /// off it is organism.maxEnergyFactor, for the same problem under a low population cap (E15). Called after every
    /// energy gain; does nothing with a factor of 0, so asexual runs without the cap are unchanged.
    /// </summary>
    internal static void CapEnergy(World world, Organism organism)
    {
        double factor = world.Config.Sex.Enabled ? world.Config.Sex.MaxEnergyFactor : world.Config.Organism.MaxEnergyFactor;
        if (factor <= 0) return;
        double cap = factor * BodySize.ReproductionThreshold(world, organism);
        if (organism.Energy <= cap) return;
        world.Stats.EnergyWasted += organism.Energy - cap;
        organism.Energy = cap;
    }

    /// <summary>Tags close enough to interbreed (symmetric). With species off every tag is 0, so everyone is compatible.</summary>
    public static bool Compatible(World world, Organism a, Organism b) =>
        Species.TagDistance(a.Genome.Tag, b.Genome.Tag) <= world.Config.Sex.MaxTagDistance;

    /// <summary>Another ready, compatible organism, alive and not already a parent this tick.</summary>
    private static bool IsPossibleMate(World world, Organism self, Organism other) =>
        other != self && other.LastMatedTick != world.Tick && IsReady(world, other) && Compatible(world, self, other);

    /// <summary>
    /// The nearest ready, compatible organism a ready organism can see (within its sensing radius), or null.
    /// Always null with sex off or when the organism itself is not ready. No random draws.
    /// </summary>
    public static Organism? ChooseMate(World world, Organism organism)
    {
        if (!world.Config.Sex.Enabled || !IsReady(world, organism)) return null;
        return world.NearestOrganism(organism.Position, organism.Genome.SensingRadius,
            other => IsPossibleMate(world, organism, other));
    }

    /// <summary>
    /// Uniform crossover: every gene (each hold and combat weight separately) comes from parent a or b with
    /// probability 1/2. Always draws one random number per gene, in a fixed order, whatever toggles are on.
    /// </summary>
    public static Genome Recombine(Genome a, Genome b, SimRandom rng)
    {
        double Pick(double x, double y) => rng.Chance(0.5) ? x : y;
        HoldWeights PickWeights(HoldWeights x, HoldWeights y) => new(
            Pick(x.Bias, y.Bias),
            Pick(x.OwnEnergy, y.OwnEnergy),
            Pick(x.OpponentEnergy, y.OpponentEnergy),
            Pick(x.Owner, y.Owner),
            Pick(x.Duration, y.Duration));

        return new Genome(
            Pick(a.SensingRadius, b.SensingRadius),
            Pick(a.Speed, b.Speed),
            Pick(a.Hawkishness, b.Hawkishness),
            Pick(a.Aggression, b.Aggression),
            PickWeights(a.Hold, b.Hold),
            PickWeights(a.Combat, b.Combat),
            Pick(a.Size, b.Size),
            Pick(a.Diet, b.Diet),
            Pick(a.Tag, b.Tag),
            Pick(a.Tolerance, b.Tolerance),
            Pick(a.Hunger, b.Hunger));
    }

    /// <summary>
    /// Sex-mode reproduction for one organism (called in the shuffled processing order). A ready organism mates
    /// with the nearest ready, compatible organism within mateRange; failing that, it splits asexually once it has
    /// waited asexualFallbackTicks (if that is > 0). Returns whether a child was born.
    /// </summary>
    internal static bool TryReproduce(World world, Organism organism)
    {
        var config = world.Config.Sex;
        if (!IsReady(world, organism))
        {
            organism.ReadySinceTick = -1;
            return false;
        }
        if (organism.ReadySinceTick < 0) organism.ReadySinceTick = world.Tick;
        if (organism.LastMatedTick == world.Tick) return false; // already a mate this tick

        var mate = world.NearestOrganism(organism.Position, config.MateRange, other => IsPossibleMate(world, organism, other));
        if (mate != null)
        {
            Mate(world, organism, mate);
            return true;
        }

        if (config.AsexualFallbackTicks > 0 && world.Tick - organism.ReadySinceTick >= config.AsexualFallbackTicks)
        {
            Reproduction.Fission(world, organism);
            organism.ReadySinceTick = -1;
            world.Stats.FallbackBirths++;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Each parent pays half its reproduction cost and gives the child a quarter of what is left, i.e. half of what
    /// a fission would take from it. Two equal parents at energy E keep (3E - C) / 4 each and the child gets
    /// (E - C) / 2, exactly what a fission child gets. The child appears next to the initiating parent.
    /// </summary>
    private static void Mate(World world, Organism a, Organism b)
    {
        double costA = BodySize.ReproductionCost(world, a);
        double costB = BodySize.ReproductionCost(world, b);
        double giftA = (a.Energy - costA) / 4;
        double giftB = (b.Energy - costB) / 4;
        a.Energy -= costA / 2 + giftA;
        b.Energy -= costB / 2 + giftB;

        var genome = Mutation.Mutate(Recombine(a.Genome, b.Genome, world.Rng), world);
        double angle = world.Rng.NextAngle();
        var position = a.Position + Vec2.FromAngle(angle) * world.Config.Reproduction.ChildOffset;
        world.AddOrganism(position, angle, giftA + giftB, genome, a, mate: b, bodyEnergy: (costA + costB) / 2);
        world.Stats.SexualBirths++;
        a.ReadySinceTick = -1;
        b.ReadySinceTick = -1;
        a.LastMatedTick = world.Tick;
        b.LastMatedTick = world.Tick;
    }
}
