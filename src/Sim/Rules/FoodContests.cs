using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Strategies;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Eating, and starting contests when a second organism is at the same food.
/// Contest mode "matrix" resolves the contest instantly with the textbook Hawk-Dove payoffs (validation
/// baseline). Contest mode "physical" hands it to <see cref="PhysicalContests"/>, which has no payoff table.
/// </summary>
internal static class FoodContests
{
    public static void Resolve(World world, List<Organism> order)
    {
        var config = world.Config;
        bool sized = config.Size.Enabled;
        int tick = world.Tick;
        bool physical = config.Contest.Mode == ContestMode.Physical;

        if (physical)
            PhysicalContests.Advance(world);

        foreach (var eater in order)
        {
            if (!eater.Alive || eater.Fight != null || eater.LastFoodActionTick == tick || eater.IsForagingPaused(tick))
                continue;
            if (!Diet.EatsPlants(world, eater)) continue;

            // Must have enveloped the food (see EatingConfig.EnvelopFraction), not just touched it.
            // A bigger body envelops from further away (BodySize.EatDistance).
            var food = world.NearestFood(eater.Position, BodySize.EatDistance(world, eater));
            if (food == null) continue;

            Organism? rival = null;
            if (config.Contest.Enabled)
            {
                // With size on, a rival counts as touching the food within contestRange * its own size.
                rival = world.NearestOrganism(food.Position, config.Eating.ContestRange * BodySize.MaxScale(world), other =>
                    other != eater
                    && (!sized || world.Space.Distance(other.Position, food.Position) <= config.Eating.ContestRange * other.Genome.Size)
                    && other.Fight == null
                    && other.LastFoodActionTick != tick
                    && !other.IsForagingPaused(tick)
                    && (!config.Eating.ContestRequiresTarget || other.TargetFoodId == food.Id));
            }

            if (rival != null && physical)
            {
                // The eater got there first: it is the owner, the rival the intruder. Nobody eats yet.
                PhysicalContests.Start(world, eater, rival, food);
                continue;
            }

            food.Consumed = true;
            world.Stats.FoodEaten++;
            world.PatchCountersAt(food.Position).FoodEaten++;
            eater.LastFoodActionTick = tick;

            if (rival == null)
            {
                double gain = Diet.PlantGain(world, eater, config.Food.Value);
                eater.Energy += gain;
                Sex.CapEnergy(world, eater);
                DietStats.RecordPlantMeal(world, eater, gain);
                StartDigesting(world, eater, config.Food.Value, meat: false);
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

        double aAte = Math.Max(aPayoff, 0), bAte = Math.Max(bPayoff, 0);
        // With diet on, food gains are scaled by each organism's plant efficiency (losses are not).
        if (aPayoff > 0) aPayoff = Diet.PlantGain(world, a, aPayoff);
        if (bPayoff > 0) bPayoff = Diet.PlantGain(world, b, bPayoff);
        a.Energy += aPayoff;
        b.Energy += bPayoff;
        Sex.CapEnergy(world, a);
        Sex.CapEnergy(world, b);
        if (aPayoff < 0) a.MarkDamaged(-aPayoff, world.Tick); // lost a Hawk-Hawk fight
        if (bPayoff < 0) b.MarkDamaged(-bPayoff, world.Tick);
        if (aPayoff > 0) { DietStats.RecordPlantMeal(world, a, aPayoff); StartDigesting(world, a, aAte, meat: false); }
        if (bPayoff > 0) { DietStats.RecordPlantMeal(world, b, bPayoff); StartDigesting(world, b, bAte, meat: false); }
        bool aDied = a.Energy <= 0;
        bool bDied = b.Energy <= 0;
        if (aDied) world.Kill(a, DeathCause.FoodFight);
        if (bDied) world.Kill(b, DeathCause.FoodFight);

        world.RecordContest(new ContestRecord(
            world.Tick, ContestKind.Food, food.Id, food.Position,
            a.Id, b.Id, a.Genome.Hawkishness, b.Genome.Hawkishness,
            aHawk, bHawk, winnerId, aPayoff, bPayoff, aDied, bDied));
    }

    /// <summary>
    /// Only organisms that actually got food digest; a contest loser can eat again straight away. The pause is
    /// digestTicks, plus (plant|meat)TicksPerEnergy x the energy eaten / body size, whatever the eater could digest of it.
    /// </summary>
    internal static void StartDigesting(World world, Organism organism, double eaten, bool meat)
    {
        var cfg = world.Config.Eating;
        double perEnergy = meat ? cfg.MeatTicksPerEnergy : cfg.PlantTicksPerEnergy;
        int extra = perEnergy == 0 ? 0 : (int)Math.Round(perEnergy * eaten / BodySize.Of(world, organism));
        organism.DigestEndTick = world.Tick + cfg.DigestTicks + extra;
        organism.LastMealWasMeat = meat;
    }
}
