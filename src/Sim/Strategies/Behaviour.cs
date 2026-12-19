using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Rules;

namespace EvolutionSim.Sim.Strategies;

/// <summary>
/// The genome-driven decisions an organism makes. Kept in one place so a different controller
/// (human, RL, LLM) can later replace it behind a common interface.
/// </summary>
public static class Behaviour
{
    /// <summary>Chase prey or head for the nearest visible food (see <see cref="ChoosePrey"/>), otherwise wander.</summary>
    public static void Move(World world, Organism organism)
    {
        organism.TargetMateId = -1;
        organism.Resting = false;
        if (organism.Fight is { } fight)
        {
            // Locked in a food fight or an attack: stays put.
            organism.TargetFoodId = fight.Food?.Id ?? -1;
            organism.TargetPreyId = fight.Kind == FightKind.Attack && fight.Owner == organism ? fight.Intruder.Id : -1;
            return;
        }

        organism.TargetPreyId = -1;
        double step = organism.Genome.Speed;

        if (organism.IsFleeing(world.Tick))
        {
            // Running from an attacker: straight line, ignores everything.
            organism.TargetFoodId = -1;
            Walls.MoveTo(world, organism, organism.Position + Vec2.FromAngle(organism.Heading) * step);
            return;
        }

        // Sex toggle: a ready organism that sees a ready, compatible mate heads for it, ahead of food and prey.
        // Always null with sex off (no draws), so asexual runs are unchanged.
        var mate = Sex.ChooseMate(world, organism);
        if (mate != null)
        {
            organism.TargetMateId = mate.Id;
            organism.TargetFoodId = -1;
            var delta = world.Space.Delta(organism.Position, mate.Position);
            double distance = delta.Length;
            if (distance > 1e-9)
                organism.Heading = Math.Atan2(delta.Y, delta.X);
            Walls.MoveTo(world, organism, organism.Position + Vec2.FromAngle(organism.Heading) * Math.Min(step, distance));
            return;
        }

        if (world.Config.Eating.RestWhileDigesting && organism.IsDigesting(world.Tick) && !organism.IsRetreating(world.Tick))
        {
            organism.Resting = true; // chewing or sleeping it off: stays put, pays no movement cost
            organism.TargetFoodId = -1;
            return;
        }

        // A digesting or retreating organism ignores food and prey and wanders.
        bool paused = organism.IsForagingPaused(world.Tick);
        var target = paused || !Diet.EatsPlants(world, organism) ? null : world.NearestFood(organism.Position, organism.Genome.SensingRadius);
        var prey = paused ? null : ChoosePrey(world, organism, target);

        if (prey != null)
        {
            organism.TargetFoodId = -1;
            organism.TargetPreyId = prey.Id;
            var delta = world.Space.Delta(organism.Position, prey.Position);
            double distance = delta.Length;
            if (distance > 1e-9)
                organism.Heading = Math.Atan2(delta.Y, delta.X);
            step = Math.Min(step, distance);
        }
        else if (target != null)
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

        Walls.MoveTo(world, organism, organism.Position + Vec2.FromAngle(organism.Heading) * step);
    }

    /// <summary>
    /// Hunt or forage? Aggression a in [0, 1] sets the preference: the nearest eligible organism is chosen over
    /// the nearest food when prey distance * (1 - a) is less than food distance * a. With no food in sight, the
    /// sensing radius stands in for the food distance. So a = 0 never hunts, a = 0.5 goes for whichever is
    /// closer, and a = 1 hunts anything in sight. Deterministic: no random draw, no dithering between targets.
    /// </summary>
    public static Organism? ChoosePrey(World world, Organism organism, Food? nearestFood)
    {
        var cfg = world.Config.Aggression;
        double a = organism.Genome.Aggression;
        if (!cfg.Enabled || a <= 0 || !Diet.EatsMeat(world, organism)) return null;

        double radius = organism.Genome.SensingRadius;
        var prey = world.NearestOrganism(organism.Position, radius, other =>
            other != organism
            && other.Fight == null
            && !(cfg.SpareDirectKin && organism.IsDirectKin(other))
            && !Species.Spares(world, organism, other)); // own species, unless starving (species toggle)
        if (prey == null) return null;

        double preyDistance = world.Space.Delta(organism.Position, prey.Position).Length;
        double foodDistance = nearestFood != null
            ? world.Space.Delta(organism.Position, nearestFood.Position).Length
            : radius;
        return preyDistance * (1 - a) < foodDistance * a ? prey : null;
    }

    /// <summary>Hawk (true) or Dove (false) for this one contest.</summary>
    public static bool DecideEscalate(World world, Organism organism) =>
        world.Rng.Chance(organism.Genome.Hawkishness);

    /// <summary>
    /// Physical contests: probability of holding this tick, from the organism's evolved weights and what it
    /// can observe (own energy, opponent's energy, whether it got there first, how long the fight has lasted).
    /// </summary>
    public static double HoldProbability(World world, Organism self, Organism opponent, bool isOwner, int ticksElapsed)
        => Decide(world, self.Genome.Hold, self, opponent, isOwner, ticksElapsed);

    /// <summary>
    /// Attacks: probability of fighting this tick (attacker: keep attacking; defender: fight back instead of
    /// fleeing). Same inputs as <see cref="HoldProbability"/>, with the role input +1 attacker / -1 defender.
    /// </summary>
    public static double CombatProbability(World world, Organism self, Organism opponent, bool isAttacker, int ticksElapsed)
        => Decide(world, self.Genome.Combat, self, opponent, isAttacker, ticksElapsed);

    public static bool DecideCombat(World world, Organism self, Organism opponent, bool isAttacker, int ticksElapsed) =>
        world.Rng.Chance(CombatProbability(world, self, opponent, isAttacker, ticksElapsed));

    /// <summary>P(fight) at the start of an even attack, role-neutral: one number per genome for summaries.</summary>
    public static double CombatTendency(Genome genome) =>
        Sigmoid(genome.Combat.Bias + 0.5 * (genome.Combat.OwnEnergy + genome.Combat.OpponentEnergy));

    private static double Decide(World world, HoldWeights w, Organism self, Organism opponent, bool role, int ticksElapsed)
    {
        double scale = world.Config.Reproduction.Threshold;
        double x = w.Bias
            + w.OwnEnergy * self.Energy / scale
            + w.OpponentEnergy * opponent.Energy / scale
            + w.Owner * (role ? 1 : -1)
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
