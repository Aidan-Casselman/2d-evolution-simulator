namespace EvolutionSim.Sim.Core;

/// <summary>Cumulative counters since tick 0.</summary>
public sealed class WorldStats
{
    internal WorldStats(int patchCount)
    {
        var patches = new PatchCounters[patchCount];
        for (int i = 0; i < patchCount; i++) patches[i] = new PatchCounters();
        Patches = patches;
    }

    public long Births { get; internal set; }
    /// <summary>Births from a mating of two parents (sex toggle; part of Births).</summary>
    public long SexualBirths { get; internal set; }
    /// <summary>Asexual births by organisms that waited sex.asexualFallbackTicks without a mate (sex toggle; part of Births).</summary>
    public long FallbackBirths { get; internal set; }
    /// <summary>Energy gained above the storage cap and thrown away (sex toggle with sex.maxEnergyFactor > 0).</summary>
    public double EnergyWasted { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    /// <summary>Deaths from organism.backgroundMortality (not part of KilledDeaths or StarvationDeaths).</summary>
    public long BackgroundDeaths { get; internal set; }
    /// <summary>All non-starvation deaths: FoodFightDeaths + PredatedDeaths + KilledByPreyDeaths.</summary>
    public long KilledDeaths { get; internal set; }
    public long FoodFightDeaths { get; internal set; }
    public long PredatedDeaths { get; internal set; }
    public long KilledByPreyDeaths { get; internal set; }
    public long FoodSpawned { get; internal set; }
    public long FoodEaten { get; internal set; }
    /// <summary>Patches that ran out of food (patch depletion only).</summary>
    public long PatchesExhausted { get; internal set; }
    /// <summary>Invaders added by the invasion test (0 unless invasion.enabled).</summary>
    public long InvadersIntroduced { get; internal set; }

    // Physical contests (FoodContests counts every contest started, in either mode).
    public long OwnerWins { get; internal set; }
    public long IntruderWins { get; internal set; }
    /// <summary>Both left the same tick, or both died: nobody ate.</summary>
    public long NoWinner { get; internal set; }
    /// <summary>Total ticks in which both fighters held and took damage.</summary>
    public long FightExchanges { get; internal set; }

    public long FoodContests { get; internal set; }
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
    /// <summary>Attacks started (aggression toggle).</summary>
    public long Attacks { get; internal set; }
    /// <summary>Attacks that ended with the attacker killing and eating the defender.</summary>
    public long PredationKills { get; internal set; }
    /// <summary>Predation kills made by the ambush alone, before the prey could react (subset of PredationKills).</summary>
    public long AmbushKills { get; internal set; }
    /// <summary>Predation kills by a size-ratio one-shot (aggression.oneShotSizeRatio; subset of PredationKills).</summary>
    public long OneShotKills { get; internal set; }
    /// <summary>Moves from one side of a wall to the other (through a gap). Walls only.</summary>
    public long WallCrossings { get; internal set; }
    /// <summary>Moves that ran into a wall and slid or bounced. Walls only.</summary>
    public long WallBumps { get; internal set; }
    /// <summary>Attacks that ended with the defender killing and eating the attacker.</summary>
    public long DefenderKills { get; internal set; }
    /// <summary>Attacks the defender fled from alive.</summary>
    public long Escapes { get; internal set; }
    /// <summary>Attacks the attacker gave up on.</summary>
    public long AttacksAbandoned { get; internal set; }
    /// <summary>Attacks on an organism the attacker counts as its own species (species toggle; only when starving).</summary>
    public long AttacksWithinSpecies { get; internal set; }
    /// <summary>Predation kills of the attacker's own species (species toggle).</summary>
    public long WithinSpeciesKills { get; internal set; }

    /// <summary>What herbivores (diet below 0.2), mixed eaters and carnivores (above 0.8) did; see Rules/DietStats.</summary>
    public IReadOnlyList<DietGroupCounters> DietGroups { get; } = new DietGroupCounters[] { new(), new(), new() };

    /// <summary>
    /// Same counters split by food patch (index matches World.FoodPatches; a patch keeps its index when it
    /// respawns elsewhere). Attributed to active patches only, by their current position. See logging.patchRadius.
    /// </summary>
    public IReadOnlyList<PatchCounters> Patches { get; }
    /// <summary>Events farther than logging.patchRadius from every active patch.</summary>
    public PatchCounters Outside { get; } = new();
}

/// <summary>Totals over the second half of the run for one diet group (diet toggle; bookkeeping only).</summary>
public sealed class DietGroupCounters
{
    public long OrganismTicks { get; internal set; }
    /// <summary>Ticks spent eating / digesting plants, digesting meat, and chasing or fighting prey.</summary>
    public long PlantEatingTicks { get; internal set; }
    public long MeatDigestingTicks { get; internal set; }
    public long HuntingTicks { get; internal set; }
    public long PlantMeals { get; internal set; }
    /// <summary>Energy gained after digestion.</summary>
    public double PlantEnergy { get; internal set; }
    public double MeatEnergy { get; internal set; }
    public long Attacks { get; internal set; }
    /// <summary>Kills made as the attacker, by the prey's diet group (herbivore, mixed, carnivore).</summary>
    public long[] KillsByPreyGroup { get; } = new long[3];
    /// <summary>Killed by the prey it attacked.</summary>
    public long HuntingDeaths { get; internal set; }
    public long PredatedDeaths { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    public long FoodFightDeaths { get; internal set; }
}

/// <summary>Cumulative counters for one region of the arena, attributed by event position.</summary>
public sealed class PatchCounters
{
    public long Births { get; internal set; }
    public long StarvationDeaths { get; internal set; }
    public long KilledDeaths { get; internal set; }
    public long FoodFightDeaths { get; internal set; }
    public long PredatedDeaths { get; internal set; }
    public long KilledByPreyDeaths { get; internal set; }
    public long FoodSpawned { get; internal set; }
    public long FoodEaten { get; internal set; }
    /// <summary>Contests started at food here, in either contest mode.</summary>
    public long FoodContests { get; internal set; }
    // Matrix contest mode.
    public long HawkHawk { get; internal set; }
    public long HawkDove { get; internal set; }
    public long DoveDove { get; internal set; }
    // Physical contest mode, counted when the fight ends.
    public long OwnerWins { get; internal set; }
    public long IntruderWins { get; internal set; }
    public long NoWinner { get; internal set; }
}
