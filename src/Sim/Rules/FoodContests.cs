using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Eating and Hawk-Dove contests. The payoff matrix is not hard-coded anywhere else:
/// it emerges from V (food value) and C (fight cost) applied here.
/// </summary>
internal static class FoodContests
{
    public static void Resolve(World world, List<Organism> order)
    {
        var config = world.Config;
        double eatDistance = config.EatDistance;
        int tick = world.Tick;

        foreach (var eater in order)
        {
            if (!eater.Alive || eater.LastFoodActionTick == tick) continue;

            // Must have enveloped the food (see EatingConfig.EnvelopFraction), not just touched it.
            var food = world.NearestFood(eater.Position, eatDistance);
            if (food == null) continue;

            food.Consumed = true;
            world.Stats.FoodEaten++;
            world.PatchCountersAt(food.Position).FoodEaten++;
            eater.LastFoodActionTick = tick;

            Organism? rival = null;
            if (config.Contest.Enabled)
            {
                rival = world.NearestOrganism(food.Position, config.Eating.ContestRange, other =>
                    other != eater
                    && other.LastFoodActionTick != tick
                    && (!config.Eating.ContestRequiresTarget || other.TargetFoodId == food.Id));
            }

            if (rival == null)
            {
                eater.Energy += config.Food.Value;
                continue;
            }

            rival.LastFoodActionTick = tick;
            Contest(world, eater, rival, food);
        }
    }

    private static void Contest(World world, Organism a, Organism b, Food food)
    {
        double v = world.Config.Food.Value;
        double c = world.Config.Contest.FightCost;
        var stats = world.Stats;
        var patch = world.PatchCountersAt(food.Position);

        bool aHawk = Behaviour.DecideEscalate(world, a);
        bool bHawk = Behaviour.DecideEscalate(world, b);

        double aPayoff, bPayoff;
        int winnerId;
        if (!aHawk && !bHawk)
        {
            aPayoff = bPayoff = v / 2;
            winnerId = -1; // shared
            stats.DoveDove++;
            patch.DoveDove++;
        }
        else if (aHawk && !bHawk)
        {
            aPayoff = v;
            bPayoff = 0;
            winnerId = a.Id;
            stats.HawkDove++;
            patch.HawkDove++;
        }
        else if (!aHawk && bHawk)
        {
            aPayoff = 0;
            bPayoff = v;
            winnerId = b.Id;
            stats.HawkDove++;
            patch.HawkDove++;
        }
        else
        {
            bool aWins = world.Rng.Chance(0.5);
            aPayoff = aWins ? v : -c;
            bPayoff = aWins ? -c : v;
            winnerId = aWins ? a.Id : b.Id;
            stats.HawkHawk++;
            patch.HawkHawk++;
        }
        stats.FoodContests++;
        patch.FoodContests++;

        a.Energy += aPayoff;
        b.Energy += bPayoff;
        bool aDied = a.Energy <= 0;
        bool bDied = b.Energy <= 0;
        if (aDied) world.Kill(a, DeathCause.Killed);
        if (bDied) world.Kill(b, DeathCause.Killed);

        world.RecordContest(new ContestRecord(
            world.Tick, ContestKind.Food, food.Id, food.Position,
            a.Id, b.Id, a.Genome.Hawkishness, b.Genome.Hawkishness,
            aHawk, bHawk, winnerId, aPayoff, bPayoff, aDied, bDied));
    }
}
