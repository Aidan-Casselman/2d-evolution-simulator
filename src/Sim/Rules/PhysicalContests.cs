using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Contest mode "physical": a fight over food that plays out tick by tick, with no payoff table.
///
/// Each tick, each fighter independently holds or leaves (its evolved rule, see <see cref="HoldWeights"/>):
/// - both hold: each takes damage scaled by the other's relative energy; anyone at 0 energy dies.
/// - one leaves: the one still holding eats the food; the leaver retreats with nothing.
/// - both leave: nobody eats, the food stays where it is.
/// The fighters cannot move, eat elsewhere or reproduce, but still pay metabolism, so time spent fighting
/// is a real cost. Whatever game this amounts to (Hawk-Dove, war of attrition, something else) has to be
/// read off the logged payoffs, not assumed.
/// </summary>
internal static class PhysicalContests
{
    public static void Start(World world, Organism owner, Organism intruder, Food food)
    {
        var fight = new Fight(FightKind.Food, owner, intruder, food, world.Tick);
        owner.Fight = fight;
        intruder.Fight = fight;
        food.Fight = fight;
        owner.LastFoodActionTick = world.Tick;
        intruder.LastFoodActionTick = world.Tick;
        world.FightList.Add(fight);
        world.Stats.FoodContests++;
        world.PatchCountersAt(food.Position).FoodContests++;
    }

    /// <summary>One round of every fight in progress, in the order they started (deterministic).</summary>
    public static void Advance(World world)
    {
        var fights = world.FightList;
        foreach (var fight in fights)
            if (fight.Kind == FightKind.Food) Round(world, fight);
        fights.RemoveAll(f => f.Ended);
    }

    private static void Round(World world, Fight fight)
    {
        var a = fight.Owner;
        var b = fight.Intruder;
        int elapsed = world.Tick - fight.StartTick - 1;

        // Someone died since last round (starvation or an attack): the survivor, if any, takes the food.
        if (!a.Alive || !b.Alive)
        {
            Finish(world, fight, a.Alive ? a : b.Alive ? b : null, a.Alive, b.Alive);
            return;
        }

        bool aHold = Behaviour.DecideHold(world, a, b, isOwner: true, elapsed);
        bool bHold = Behaviour.DecideHold(world, b, a, isOwner: false, elapsed);

        if (aHold && bHold)
        {
            var cfg = world.Config.Contest.Physical;
            double aEnergy = a.Energy, bEnergy = b.Energy;
            // a is the owner: with contest.physical.ownerDamageFactor != 1 it hits harder (or softer).
            double ownerFactor = cfg.OwnerDamageFactor;
            double toB = Damage(cfg, aEnergy, bEnergy) * BodySize.StrengthFactor(world, a, b);
            if (ownerFactor != 1) toB *= ownerFactor;
            b.TakeDamage(toB, world.Tick);
            a.TakeDamage(Damage(cfg, bEnergy, aEnergy) * BodySize.StrengthFactor(world, b, a), world.Tick);
            fight.Exchanges++;
            world.Stats.FightExchanges++;

            bool aDead = a.Energy <= 0, bDead = b.Energy <= 0;
            if (aDead) world.Kill(a, DeathCause.FoodFight);
            if (bDead) world.Kill(b, DeathCause.FoodFight);
            if (!aDead && !bDead) return; // fight goes on

            Finish(world, fight, aDead && bDead ? null : aDead ? b : a, true, true);
            return;
        }

        Finish(world, fight, aHold ? a : bHold ? b : null, aHold, bHold);
    }

    /// <summary>Damage dealt by an organism with energy <paramref name="attacker"/> to one with <paramref name="defender"/>.</summary>
    internal static double Damage(PhysicalContestConfig cfg, double attacker, double defender) =>
        Damage(cfg.DamagePerTick, cfg.EnergyStrength, attacker, defender);

    /// <summary>Shared with attacks (Aggression), which have their own damage settings.</summary>
    internal static double Damage(double damagePerTick, double energyStrength, double attacker, double defender)
    {
        if (energyStrength == 0) return damagePerTick;
        double ratio = Math.Clamp(attacker / Math.Max(defender, 1e-6), 0.1, 10);
        return damagePerTick * Math.Pow(ratio, energyStrength);
    }

    private static void Finish(World world, Fight fight, Organism? winner, bool aHeld, bool bHeld)
    {
        var a = fight.Owner;
        var b = fight.Intruder;
        var food = fight.Food!; // food fights always have one
        int tick = world.Tick;

        fight.Ended = true;
        food.Fight = null;
        a.Fight = null;
        b.Fight = null;

        var patch = world.PatchCountersAt(food.Position);
        if (winner != null)
        {
            food.Consumed = true;
            world.Stats.FoodEaten++;
            patch.FoodEaten++;
            double gain = Diet.PlantGain(world, winner, world.Config.Food.Value);
            winner.Energy += gain;
            DietStats.RecordPlantMeal(world, winner, gain);
            Sex.CapEnergy(world, winner);
            winner.LastFoodActionTick = tick;
            FoodContests.StartDigesting(world, winner, world.Config.Food.Value, meat: false);
        }
        foreach (var o in new[] { a, b })
            if (o.Alive && o != winner) Retreat(world, o, food);

        if (winner == a)
        {
            world.Stats.OwnerWins++;
            patch.OwnerWins++;
        }
        else if (winner == b)
        {
            world.Stats.IntruderWins++;
            patch.IntruderWins++;
        }
        else
        {
            world.Stats.NoWinner++;
            patch.NoWinner++;
        }

        double aPayoff = a.Alive ? a.Energy - fight.OwnerStartEnergy : -fight.OwnerStartEnergy;
        double bPayoff = b.Alive ? b.Energy - fight.IntruderStartEnergy : -fight.IntruderStartEnergy;
        var config = world.Config;
        world.RecordContest(new ContestRecord(
            tick, ContestKind.Fight, food.Id, food.Position,
            a.Id, b.Id, a.Genome.Hawkishness, b.Genome.Hawkishness,
            aHeld, bHeld, winner?.Id ?? -1, aPayoff, bPayoff, !a.Alive, !b.Alive,
            Duration: tick - fight.StartTick,
            AStartEnergy: fight.OwnerStartEnergy,
            BStartEnergy: fight.IntruderStartEnergy,
            AHold: Behaviour.FightTendency(config, a.Genome),
            BHold: Behaviour.FightTendency(config, b.Genome)));
    }

    /// <summary>Turn away from the food and ignore food for a few ticks, so the loser doesn't walk straight back.</summary>
    private static void Retreat(World world, Organism organism, Food food)
    {
        var away = world.Space.Delta(food.Position, organism.Position);
        organism.Heading = away.Length > 1e-9 ? Math.Atan2(away.Y, away.X) : world.Rng.NextAngle();
        organism.RetreatEndTick = world.Tick + world.Config.Contest.Physical.RetreatTicks;
        organism.TargetFoodId = -1;
    }
}
