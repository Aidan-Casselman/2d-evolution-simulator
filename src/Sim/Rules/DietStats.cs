using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Counts what herbivores, mixed eaters and carnivores live on and how they spend their time (E13), over the second
/// half of the run so founders do not dominate. Bookkeeping only: no random draws and nothing reads it back, so it
/// never changes a run. Does nothing with diet off.
/// </summary>
internal static class DietStats
{
    /// <summary>0 = herbivore (diet below 0.2), 2 = carnivore (above 0.8), 1 = in between; same cut-offs as analysis/niche.py.</summary>
    internal static int Group(double diet) => diet < 0.2 ? 0 : diet > 0.8 ? 2 : 1;

    private static bool On(World world) => world.Config.Diet.Enabled && world.Tick * 2L > world.Config.Ticks;

    private static DietGroupCounters Of(World world, Organism o) => world.Stats.DietGroups[Group(o.Genome.Diet)];

    internal static void RecordTick(World world, Organism o)
    {
        if (!On(world)) return;
        var c = Of(world, o);
        c.OrganismTicks++;
        if (o.Fight is { Kind: FightKind.Attack } fight)
        {
            if (fight.Owner == o) c.HuntingTicks++;
        }
        else if (o.TargetPreyId >= 0) c.HuntingTicks++;
        else if (o.IsDigesting(world.Tick))
        {
            if (o.LastMealWasMeat) c.MeatDigestingTicks++;
            else c.PlantEatingTicks++;
        }
    }

    internal static void RecordPlantMeal(World world, Organism o, double gained)
    {
        if (!On(world)) return;
        var c = Of(world, o);
        c.PlantMeals++;
        c.PlantEnergy += gained;
    }

    internal static void RecordMeat(World world, Organism killer, Organism prey, double gained, bool killerAttacked)
    {
        if (!On(world)) return;
        var c = Of(world, killer);
        c.MeatEnergy += gained;
        if (killerAttacked) c.KillsByPreyGroup[Group(prey.Genome.Diet)]++;
    }

    internal static void RecordAttack(World world, Organism attacker)
    {
        if (On(world)) Of(world, attacker).Attacks++;
    }

    internal static void RecordDeath(World world, Organism o, DeathCause cause)
    {
        if (!On(world)) return;
        var c = Of(world, o);
        switch (cause)
        {
            case DeathCause.Starvation: c.StarvationDeaths++; break;
            case DeathCause.FoodFight: c.FoodFightDeaths++; break;
            case DeathCause.Predated: c.PredatedDeaths++; break;
            case DeathCause.KilledByPrey: c.HuntingDeaths++; break;
        }
    }
}
