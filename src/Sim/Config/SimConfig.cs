using System.Text.Json;
using System.Text.Json.Serialization;

namespace EvolutionSim.Sim.Config;

/// <summary>
/// Every tuning value for a run. Loaded from JSON; anything missing from the file keeps the default below.
/// Nested sections are populated in place, so a JSON file only needs the values it changes.
/// </summary>
public sealed class SimConfig
{
    public int Seed { get; set; } = 1;
    public int Ticks { get; set; } = 5000;

    public WorldConfig World { get; set; } = new();
    public FoodConfig Food { get; set; } = new();
    public OrganismConfig Organism { get; set; } = new();
    public GenesConfig Genes { get; set; } = new();
    public EnergyConfig Energy { get; set; } = new();
    public ReproductionConfig Reproduction { get; set; } = new();
    public MutationConfig Mutation { get; set; } = new();
    public EatingConfig Eating { get; set; } = new();
    public ContestConfig Contest { get; set; } = new();
    public AggressionConfig Aggression { get; set; } = new();
    public SizeConfig Size { get; set; } = new();
    public DietConfig Diet { get; set; } = new();
    public InvasionConfig Invasion { get; set; } = new();
    public FoundersConfig Founders { get; set; } = new();
    public SpeciesConfig Species { get; set; } = new();
    public SexConfig Sex { get; set; } = new();
    public WallsConfig Walls { get; set; } = new();
    public SpatialConfig Spatial { get; set; } = new();
    public LoggingConfig Logging { get; set; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        // A typo in a config key should fail loudly, not silently fall back to a default.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
    };

    public static SimConfig FromJson(string json) =>
        JsonSerializer.Deserialize<SimConfig>(json, JsonOptions)
        ?? throw new InvalidDataException("Config JSON was empty.");

    public static SimConfig LoadFromFile(string path) => FromJson(File.ReadAllText(path));

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Distance between organism and food centres at which the food counts as eaten.</summary>
    [JsonIgnore]
    public double EatDistance => Eating.EatDistance(Organism.BodyRadius, Food.Radius);

    /// <summary>Throws if the config is inconsistent. Called by World on construction.</summary>
    public void Validate()
    {
        var errors = new List<string>();
        void Check(bool ok, string message)
        {
            if (!ok) errors.Add(message);
        }

        Check(Ticks >= 0, "ticks must be >= 0");
        Check(World.Width > 0 && World.Height > 0, "world width/height must be > 0");
        Check(Food.SpawnRate >= 0, "food.spawnRate must be >= 0");
        Check(Food.PatchCount >= 0, "food.patchCount must be >= 0");
        Check(Food.PatchSigma > 0, "food.patchSigma must be > 0");
        Check(Food.MaxFood >= 0, "food.maxFood must be >= 0");
        Check(Food.InitialFood >= 0, "food.initialFood must be >= 0");
        Check(Food.Radius >= 0, "food.radius must be >= 0");
        Check(Food.Depletion.Capacity >= 1, "food.depletion.capacity must be >= 1");
        Check(Food.Depletion.RespawnDelay >= 0, "food.depletion.respawnDelay must be >= 0");
        Check(Organism.InitialPopulation >= 0, "organism.initialPopulation must be >= 0");
        Check(Organism.MaxPopulation >= Organism.InitialPopulation, "organism.maxPopulation must be >= initialPopulation");
        Check(Organism.MaxEnergyFactor == 0 || Organism.MaxEnergyFactor >= 1,
            "organism.maxEnergyFactor must be 0 (no cap) or >= 1 (below 1 nobody could reach the reproduction threshold)");
        Check(Organism.BackgroundMortality >= 0 && Organism.BackgroundMortality < 1, "organism.backgroundMortality must be in [0, 1)");
        Check(Organism.BodyRadius > 0, "organism.bodyRadius must be > 0");
        Check(Organism.StartEnergy > 0, "organism.startEnergy must be > 0");
        Check(Reproduction.Threshold > Reproduction.Cost, "reproduction.threshold must be > reproduction.cost");
        Check(Reproduction.Cost >= 0, "reproduction.cost must be >= 0");
        Check(Mutation.SigmaFraction >= 0, "mutation.sigmaFraction must be >= 0");
        Check(Eating.EnvelopFraction is >= 0 and <= 1, "eating.envelopFraction must be in [0, 1]");
        Check(EatDistance >= 0, "eating.envelopFraction too high for this body/food radius (eat distance < 0)");
        Check(Eating.ContestRange >= 0, "eating.contestRange must be >= 0");
        Check(Eating.DigestTicks >= 0, "eating.digestTicks must be >= 0");
        Check(Eating.PlantTicksPerEnergy >= 0 && Eating.MeatTicksPerEnergy >= 0, "eating.plantTicksPerEnergy and meatTicksPerEnergy must be >= 0");
        Check(Diet.MinEfficiency is >= 0 and <= 1, "diet.minEfficiency must be in [0, 1]");
        Check(Diet.MinEfficiency == 0 || Diet.Enabled, "diet.minEfficiency needs diet.enabled");
        Check(Contest.FightCost >= 0, "contest.fightCost must be >= 0");
        Check(Logging.Interval >= 1, "logging.interval must be >= 1");
        Check(Aggression.OneShotSizeRatio == 0 || Size.Enabled, "aggression.oneShotSizeRatio needs size.enabled");
        Check(Aggression.OneShotSizeRatio >= 0, "aggression.oneShotSizeRatio must be >= 0");
        Check(Diet.HuntingBonus == 0 || Diet.Enabled, "diet.huntingBonus needs diet.enabled");
        if (Food.Islands.Enabled)
        {
            Check(Food.Islands.Grid >= 1, "food.islands.grid must be >= 1");
            Check(Food.Islands.Radius > 0, "food.islands.radius must be > 0");
            Check(2 * Food.Islands.Radius <= Math.Min(World.Width, World.Height) / Food.Islands.Grid,
                "food.islands.radius is too large: neighbouring islands would overlap");
            Check(!Food.Depletion.Enabled, "food.islands needs food.depletion off (islands never run out)");
        }
        if (Walls.Enabled)
        {
            Check(Walls.Count >= 1, "walls.count must be >= 1");
            Check(Walls.Gaps >= 0, "walls.gaps must be >= 0");
            Check(Walls.GapWidth >= 0, "walls.gapWidth must be >= 0");
            Check(Walls.Thickness > Genes.Speed.Max, "walls.thickness must exceed genes.speed.max, or a fast organism could step over a wall");
            Check(Walls.Count < 1 || Walls.Thickness < World.Width / Walls.Count, "walls.thickness must be less than the spacing between walls");
            Check(Walls.Gaps < 1 || Walls.GapWidth < World.Height / Walls.Gaps, "walls.gapWidth must be less than the spacing between gaps");
        }
        Check(Logging.PatchRadius > 0, "logging.patchRadius must be > 0");
        Check(Logging.SnapshotInterval >= 0, "logging.snapshotInterval must be >= 0 (0 = off)");
        Check(Spatial.CellSize > 0, "spatial.cellSize must be > 0");
        Check(Genes.InitialHawkFraction is >= 0 and <= 1, "genes.initialHawkFraction must be in [0, 1]");
        Genes.SensingRadius.Validate("genes.sensingRadius", errors);
        Genes.Speed.Validate("genes.speed", errors);
        Genes.Hawkishness.Validate("genes.hawkishness", errors);
        Genes.Aggression.Validate("genes.aggression", errors);
        Genes.HoldWeights.Validate("genes.holdWeights", errors);
        Genes.CombatWeights.Validate("genes.combatWeights", errors);
        Genes.Size.Validate("genes.size", errors);
        Genes.Diet.Validate("genes.diet", errors);
        Check(Genes.Diet.Min >= 0 && Genes.Diet.Max <= 1, "genes.diet range must lie in [0, 1]");
        Check(Diet.Shape > 0, "diet.shape must be > 0");
        EvolutionSim.Sim.Rules.Invasion.Validate(Invasion, Genes, errors);
        Check(Founders.Fraction is >= 0 and <= 1, "founders.fraction must be in [0, 1]");
        EvolutionSim.Sim.Rules.Invasion.ValidateGenes(Founders.Genes, "founders.genes", Genes, errors);
        Genes.Tag.Validate("genes.tag", errors);
        Genes.Tolerance.Validate("genes.tolerance", errors);
        Genes.Hunger.Validate("genes.hunger", errors);
        if (Species.Enabled)
        {
            Check(Genes.Tag.Min == 0 && Genes.Tag.Max == 1, "genes.tag range must be [0, 1] (tags live on a circle of circumference 1)");
            Check(Genes.Tolerance.Min >= 0 && Genes.Tolerance.Max <= 0.5,
                "genes.tolerance range must lie in [0, 0.5] (0.5 is the largest possible tag distance)");
            Check(Genes.Hunger.Min >= 0 && Genes.Hunger.Max <= 1, "genes.hunger range must lie in [0, 1]");
            Check(Species.FounderSpecies >= 0, "species.founderSpecies must be >= 0 (0 = every founder gets a random tag)");
            Check(Species.ClusterGap > 0 && Species.ClusterGap < 1, "species.clusterGap must be in (0, 1)");
            Check(Species.MinSpeciesSize >= 1, "species.minSpeciesSize must be >= 1");
        }
        if (Sex.Enabled)
        {
            Check(Sex.MateRange > 0, "sex.mateRange must be > 0");
            Check(Sex.MaxTagDistance >= 0 && Sex.MaxTagDistance <= 0.5,
                "sex.maxTagDistance must be in [0, 0.5] (0.5 = every tag is compatible)");
            Check(Sex.AsexualFallbackTicks >= 0, "sex.asexualFallbackTicks must be >= 0 (0 = sex is obligate)");
            Check(Sex.MaxEnergyFactor == 0 || Sex.MaxEnergyFactor >= 1,
                "sex.maxEnergyFactor must be 0 (no cap) or >= 1 (below 1 nobody could reach the reproduction threshold)");
        }
        if (Size.Enabled)
        {
            Check(Genes.Size.Min > 0, "genes.size.min must be > 0");
            Check(Eating.EatDistance(Organism.BodyRadius * Genes.Size.Min, Food.Radius) >= 0,
                "genes.size.min too small: the smallest body could not envelop food (raise it or lower eating.envelopFraction)");
            Check(Size.StrengthExponent >= 0 && Size.MetabolicExponent >= 0, "size exponents must be >= 0");
        }
        Check(Aggression.Range >= 0, "aggression.range must be >= 0");
        Check(Aggression.DamagePerTick >= 0, "aggression.damagePerTick must be >= 0");
        Check(Aggression.EnergyStrength >= 0, "aggression.energyStrength must be >= 0");
        Check(Aggression.KillEnergyMultiplier >= 0, "aggression.killEnergyMultiplier must be >= 0");
        Check(Aggression.KillValue == KillValueMode.Fixed || Aggression.KillEnergyMultiplier <= 1,
            "aggression.killEnergyMultiplier is an efficiency in Prey and Body mode and must be <= 1 (more would create energy)");
        Check(Aggression.AttackCooldown >= 0, "aggression.attackCooldown must be >= 0");
        Check(Aggression.FleeTicks >= 0, "aggression.fleeTicks must be >= 0");
        Check(Contest.Physical.DamagePerTick >= 0, "contest.physical.damagePerTick must be >= 0");
        Check(Contest.Physical.EnergyStrength >= 0, "contest.physical.energyStrength must be >= 0");
        Check(Contest.Physical.RetreatTicks >= 0, "contest.physical.retreatTicks must be >= 0");
        Check(Genes.Hawkishness.Min >= 0 && Genes.Hawkishness.Max <= 1, "genes.hawkishness range must lie in [0, 1]");
        Check(Genes.Aggression.Min >= 0 && Genes.Aggression.Max <= 1, "genes.aggression range must lie in [0, 1]");
        Check(Genes.SensingRadius.Min >= 0, "genes.sensingRadius.min must be >= 0");
        Check(Genes.Speed.Min >= 0, "genes.speed.min must be >= 0");

        if (errors.Count > 0)
            throw new InvalidOperationException("Invalid SimConfig:\n  " + string.Join("\n  ", errors));
    }
}

public sealed class WorldConfig
{
    public double Width { get; set; } = 2000;
    public double Height { get; set; } = 2000;
}

public sealed class FoodConfig
{
    /// <summary>Items per tick. Fractional rates accumulate deterministically (1.5 = 1, 2, 1, 2, ...).</summary>
    public double SpawnRate { get; set; } = 6;
    /// <summary>Number of fixed Gaussian food patches. 0 = uniform spawning.</summary>
    public int PatchCount { get; set; } = 32;
    public double PatchSigma { get; set; } = 50;
    public int MaxFood { get; set; } = 2000;
    public int InitialFood { get; set; } = 800;
    /// <summary>V in the Hawk-Dove game.</summary>
    public double Value { get; set; } = 20;
    public double Radius { get; set; } = 3;
    /// <summary>Patches run out and move. Off = fixed, inexhaustible patches.</summary>
    public PatchDepletionConfig Depletion { get; set; } = new();
    /// <summary>Food islands surrounded by desert (E14). Replaces the patches when on.</summary>
    public FoodIslandsConfig Islands { get; set; } = new();
}

/// <summary>
/// Food islands (E14, after the island biogeography idea): grid x grid round islands on a regular lattice, spaced
/// world size / grid apart so every island is equally isolated on the wrap-around arena. Food grows only on islands,
/// uniformly inside each one (a hard shore, not a Gaussian), and islands never run out. Between them is desert: no
/// food, but organisms can cross it. Founders start on islands. The islands are the food patches, so per-patch
/// logging works per island (set logging.patchRadius to the island radius). OFF by default, and bit-identical when off.
/// </summary>
public sealed class FoodIslandsConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Islands per row and per column (grid x grid in all).</summary>
    public int Grid { get; set; } = 2;
    /// <summary>Island radius. The desert between neighbouring shores is world width / grid - 2 x radius.</summary>
    public double Radius { get; set; } = 200;
}

public sealed class PatchDepletionConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Food items a patch produces before it is exhausted (initial food counts too).</summary>
    public int Capacity { get; set; } = 200;
    /// <summary>Ticks an exhausted patch stays dormant before reappearing at a new random position.</summary>
    public int RespawnDelay { get; set; } = 300;
    /// <summary>Start each patch with a random supply in [1, capacity] instead of full, so exhaustion is staggered.</summary>
    public bool StaggerStart { get; set; } = true;
}

public sealed class OrganismConfig
{
    public int InitialPopulation { get; set; } = 200;
    /// <summary>
    /// Safety cap by default, so a bug cannot freeze batch runs. Set low (E15) it holds the population below what the
    /// food supports, so food is abundant per organism: at the cap nobody can reproduce until someone dies.
    /// </summary>
    public int MaxPopulation { get; set; } = 4000;
    /// <summary>
    /// Asexual runs only (sex has its own, sex.maxEnergyFactor): an organism stores at most this x its reproduction
    /// threshold and wastes anything it gains beyond that. 0 = no cap (the default, bit-identical to before). Without
    /// it, organisms blocked by a low maxPopulation keep eating and pile up energy without limit.
    /// </summary>
    public double MaxEnergyFactor { get; set; } = 0;
    /// <summary>
    /// Chance per tick that an organism dies of something unrelated to food or fights (a constant hazard, so lifespans
    /// average 1 / this). 0 = off (the default, bit-identical to before). E15 needs it: under a low maxPopulation with
    /// plenty of food almost nobody dies, so nobody can be born and nothing evolves.
    /// </summary>
    public double BackgroundMortality { get; set; } = 0;
    public double BodyRadius { get; set; } = 5;
    public double StartEnergy { get; set; } = 50;
    /// <summary>Std dev (radians) of the random heading change per tick while wandering.</summary>
    public double WanderTurnSigma { get; set; } = 0.3;
}

public enum HawkishnessInit
{
    /// <summary>Uniform random in [min, max].</summary>
    Uniform,
    /// <summary>Everyone starts at <see cref="GeneRange.Initial"/>.</summary>
    Fixed,
    /// <summary>Pure strategies: max with probability InitialHawkFraction, else min. Used for validation.</summary>
    Binary,
}

public sealed class GeneRange
{
    public double Min { get; set; }
    public double Max { get; set; }
    public double Initial { get; set; }
    public bool Mutate { get; set; } = true;
    /// <summary>Mutation std dev for this gene as a fraction of its range; null = use mutation.sigmaFraction.</summary>
    public double? SigmaFraction { get; set; }

    public double Clamp(double value) => Math.Clamp(value, Min, Max);

    internal void Validate(string name, List<string> errors)
    {
        if (Max < Min) errors.Add($"{name}: max must be >= min");
        if (Initial < Min || Initial > Max) errors.Add($"{name}: initial must lie in [min, max]");
        if (SigmaFraction is < 0) errors.Add($"{name}: sigmaFraction must be >= 0");
    }
}

public sealed class GenesConfig
{
    public GeneRange SensingRadius { get; set; } = new() { Min = 20, Max = 150, Initial = 60 };
    public GeneRange Speed { get; set; } = new() { Min = 0.5, Max = 4, Initial = 2 };
    public GeneRange Hawkishness { get; set; } = new() { Min = 0, Max = 1, Initial = 0.5 };
    public HawkishnessInit HawkishnessInit { get; set; } = HawkishnessInit.Uniform;
    /// <summary>Only used with <see cref="HawkishnessInit.Binary"/>.</summary>
    public double InitialHawkFraction { get; set; } = 0.5;
    public GeneRange Aggression { get; set; } = new() { Min = 0, Max = 1, Initial = 0 };
    /// <summary>
    /// Range of every physical-contest decision weight (see HoldWeights). Founders get a uniform random bias
    /// and all other weights at Initial. Physical contest mode only.
    /// </summary>
    public GeneRange HoldWeights { get; set; } = new() { Min = -4, Max = 4, Initial = 0 };
    /// <summary>
    /// Range of every fight-or-flee decision weight used in attacks (same layout as HoldWeights; the role
    /// input is +1 attacker / -1 defender). Only drawn and mutated when aggression is enabled.
    /// </summary>
    public GeneRange CombatWeights { get; set; } = new() { Min = -4, Max = 4, Initial = 0 };
    /// <summary>
    /// Body size z relative to organism.bodyRadius (see SizeConfig). Only drawn and mutated when size is enabled.
    /// Min 0.7 keeps the smallest body able to envelop food (radius 3.5 > food radius 3).
    /// </summary>
    public GeneRange Size { get; set; } = new() { Min = 0.7, Max = 2, Initial = 1 };
    /// <summary>Diet d: 0 = pure herbivore, 1 = pure carnivore (see DietConfig). Only drawn and mutated when diet is enabled.</summary>
    public GeneRange Diet { get; set; } = new() { Min = 0, Max = 1, Initial = 0 };
    /// <summary>
    /// Species tag: a position on a circle of circumference 1 (0 and 1 are the same tag). Mutation wraps around
    /// instead of clamping, so no tag value is special. Mutates slowly by default (0.5% of the circle per birth),
    /// so lineages keep a recognisable tag for many generations. Initial is ignored: founders' tags come from
    /// species.founderSpecies. Only drawn and mutated when species is enabled.
    /// </summary>
    public GeneRange Tag { get; set; } = new() { Min = 0, Max = 1, Initial = 0, SigmaFraction = 0.005 };
    /// <summary>
    /// How different another organism's tag may be (circular distance, 0 to 0.5) for this organism to count it as
    /// its own species and spare it. 0 = only an identical tag; 0.5 = everyone. Only used when species is enabled.
    /// </summary>
    public GeneRange Tolerance { get; set; } = new() { Min = 0, Max = 0.5, Initial = 0.05 };
    /// <summary>
    /// Starvation override: below hunger x the reproduction threshold in energy, an organism hunts its own species
    /// too. 0 = never; 1 = whenever it could not reproduce yet. Only used when species is enabled.
    /// </summary>
    public GeneRange Hunger { get; set; } = new() { Min = 0, Max = 1, Initial = 0 };
}

public sealed class EnergyConfig
{
    public double BaselineDrain { get; set; } = 0.05;
    /// <summary>Per-tick cost = coeff * speed^2.</summary>
    public double MoveCostCoeff { get; set; } = 0.01;
    /// <summary>Per-tick cost = coeff * sensing radius.</summary>
    public double SenseCostCoeff { get; set; } = 0.0005;
}

public sealed class ReproductionConfig
{
    public double Threshold { get; set; } = 100;
    public double Cost { get; set; } = 10;
    /// <summary>Distance from the parent at which the child spawns.</summary>
    public double ChildOffset { get; set; } = 10;
}

public sealed class MutationConfig
{
    /// <summary>Gaussian nudge std dev as a fraction of each gene's range.</summary>
    public double SigmaFraction { get; set; } = 0.05;
}

public sealed class EatingConfig
{
    /// <summary>
    /// How far the organism must cover the food before eating it.
    /// 0 = bodies just touch, 0.5 = organism edge reaches the food's centre, 1 = food fully enveloped.
    /// </summary>
    public double EnvelopFraction { get; set; } = 1.0;
    /// <summary>
    /// When an organism eats, another organism whose centre is within this distance of the food
    /// is also "at" the food and contests it. Default = body radius + food radius (bodies touching the food).
    /// </summary>
    public double ContestRange { get; set; } = 8;
    /// <summary>If true, a contender must also be heading for that food this tick (not just passing by).</summary>
    public bool ContestRequiresTarget { get; set; } = true;
    /// <summary>
    /// Digestion pause (handling time): after gaining energy from food, an organism ignores food for this many ticks
    /// and wanders instead. Caps intake at Value / DigestTicks per tick. 0 = off.
    /// </summary>
    public int DigestTicks { get; set; } = 0;
    /// <summary>
    /// Realistic food (E13): extra digestion ticks per unit of plant energy eaten, divided by body size. Grass is
    /// poor food: it has to be eaten in small bites, each taking its time, so a grazer's intake per tick is capped
    /// at 1 / plantTicksPerEnergy however much grass there is. 0 (the default) = off, bit-identical to before.
    /// </summary>
    public double PlantTicksPerEnergy { get; set; } = 0;
    /// <summary>The same for meat: a big kill takes longer to digest than a small one. 0 (the default) = off.</summary>
    public double MeatTicksPerEnergy { get; set; } = 0;
    /// <summary>
    /// If true, a digesting organism stays where it is and pays no movement cost (baseline and sensing costs stay),
    /// instead of wandering. It can still be attacked. False (the default) = bit-identical to before.
    /// </summary>
    public bool RestWhileDigesting { get; set; } = false;

    public double EatDistance(double bodyRadius, double foodRadius) =>
        bodyRadius + foodRadius - 2 * foodRadius * EnvelopFraction;
}

public enum ContestMode
{
    /// <summary>
    /// Textbook Hawk-Dove: each organism rolls its hawkishness gene, the payoff comes from Maynard Smith's
    /// matrix (V/2, V/0, V or -C). Hard-codes the game; kept as the validation baseline.
    /// </summary>
    Matrix,
    /// <summary>
    /// Multi-tick fight with no payoff table: each tick each organism holds (both take damage) or leaves
    /// (gets nothing). Whoever is left eats. The game structure has to be measured, not assumed.
    /// </summary>
    Physical,
}

public sealed class ContestConfig
{
    /// <summary>If false, a second organism at the food never contests; the first one just eats.</summary>
    public bool Enabled { get; set; } = true;
    public ContestMode Mode { get; set; } = ContestMode.Matrix;
    /// <summary>C in the Hawk-Dove game: paid by the loser of a Hawk-Hawk fight. Matrix mode only.</summary>
    public double FightCost { get; set; } = 30;
    public PhysicalContestConfig Physical { get; set; } = new();
}

public sealed class PhysicalContestConfig
{
    /// <summary>Energy each organism loses per tick while both hold, before the strength scaling below.</summary>
    public double DamagePerTick { get; set; } = 2;
    /// <summary>
    /// Damage dealt = damagePerTick * (own energy / opponent energy)^energyStrength.
    /// 0 = symmetric fights; 1 = a healthier organism hits proportionally harder.
    /// </summary>
    public double EnergyStrength { get; set; } = 1;
    /// <summary>Ticks an organism that left a fight ignores food and moves away.</summary>
    public int RetreatTicks { get; set; } = 5;
    /// <summary>
    /// Owner advantage (E11): damage dealt by the owner (the fighter that reached the food first) is multiplied by
    /// this, as if owners know the ground. It makes ownership a real asymmetry in fighting ability (resource-holding
    /// power, Maynard Smith &amp; Parker 1976) instead of an arbitrary cue. 1 (the default) = no advantage,
    /// bit-identical to before.
    /// </summary>
    public double OwnerDamageFactor { get; set; } = 1;
}

public sealed class AggressionConfig
{
    /// <summary>Predation: organisms hunt, attack, kill and eat each other. OFF for validation.</summary>
    public bool Enabled { get; set; } = false;
    /// <summary>Centre-to-centre distance within which a hunter can start an attack on its prey.</summary>
    public double Range { get; set; } = 10;
    /// <summary>Energy lost per tick while both sides fight, before the strength scaling below. Also the one hit a fleeing defender takes.</summary>
    public double DamagePerTick { get; set; } = 2;
    /// <summary>Damage dealt = damagePerTick * (own energy / opponent energy)^energyStrength. 0 = symmetric.</summary>
    public double EnergyStrength { get; set; } = 1;
    /// <summary>Energy gained for eating a kill, as a multiple of one food item's value.</summary>
    public double KillEnergyMultiplier { get; set; } = 2;
    /// <summary>How a kill is valued; see KillValueMode. Fixed (the default) keeps runs bit-identical to before.</summary>
    public KillValueMode KillValue { get; set; } = KillValueMode.Fixed;
    /// <summary>Ticks after an attack ends before the attacker can start another one (it can still chase).</summary>
    public int AttackCooldown { get; set; } = 5;
    /// <summary>Ticks a defender that fled runs straight away from its attacker, ignoring food.</summary>
    public int FleeTicks { get; set; } = 10;
    /// <summary>If true, organisms never hunt their own parent, children or siblings.</summary>
    public bool SpareDirectKin { get; set; } = true;
    /// <summary>
    /// Ambush (E10): free hits the attacker lands when an attack starts, before the prey can react (fight back or
    /// flee). Each is one normal hit (damagePerTick, scaled by energy and size). A prey that drops to 0 energy is
    /// killed and eaten at once. 0 (the default) = no ambush, bit-identical to before.
    /// </summary>
    public double AmbushHits { get; set; } = 0;
    /// <summary>
    /// Size-ratio one-shot kill (E10b): when an attack starts and the attacker is at least this many times the
    /// prey's size, the prey dies at once (a big predator overpowers small prey before it can react). Needs
    /// size.enabled. 0 (the default) = off, bit-identical to before.
    /// </summary>
    public double OneShotSizeRatio { get; set; } = 0;
}

/// <summary>
/// Evolvable body size (gene z, 1 = the standard organism). Benefits: radius = bodyRadius * z (envelops food and
/// reaches prey from further), damage dealt * (z_self / z_opp)^strengthExponent, and a kill is worth
/// z_prey times as much. Costs: baseline metabolism * z^metabolicExponent, movement cost * z, and reproduction
/// threshold and cost * z (a bigger child costs more to build). OFF by default: with it off every organism has
/// z = 1, the gene is never drawn or mutated, and runs are bit-identical to before.
/// </summary>
/// <summary>What eating a kill is worth (before the killer's diet efficiency).</summary>
public enum KillValueMode
{
    /// <summary>killEnergyMultiplier x food value x prey size (2 x 20 = 40 for a standard prey).</summary>
    Fixed,
    /// <summary>
    /// Energy-conserving: killEnergyMultiplier (an efficiency, at most 1) x what the prey actually held, i.e. its
    /// energy when the attack began plus the reproduction cost paid to build its body (cost x size). A standard prey
    /// with 50 energy is worth 60 at efficiency 1. Energy at death is always ~0, so the start of the attack is
    /// what it carried. Unlike Fixed, a kill can never return more energy than the prey cost the world.
    /// </summary>
    Prey,
    /// <summary>
    /// Strictly energy-conserving (E13): killEnergyMultiplier (an efficiency, at most 1) x (the energy the prey has
    /// left + the energy the attack knocked out of it + the energy really paid to build its body). Unlike Prey,
    /// energy the prey burned on metabolism during the fight is gone, and the body is worth what its parent paid,
    /// not what its own (mutated) size would cost. World.TotalEnergy can then only rise through plants.
    /// </summary>
    Body,
}

/// <summary>
/// Invasion test: at <see cref="Tick"/>, add Fraction x the current population as invaders. Each copies a random
/// resident's genome with only <see cref="Genes"/> changed (names as in births.csv: sensing, speed, hawkishness,
/// aggression, size, diet, h_bias ... c_duration), and it and its descendants carry lineage 1. No overrides =
/// a neutral control. OFF by default: no extra random draws, runs bit-identical to before.
/// </summary>
public sealed class InvasionConfig
{
    public bool Enabled { get; set; } = false;
    public int Tick { get; set; } = 10000;
    public double Fraction { get; set; } = 0.05;
    public Dictionary<string, double> Genes { get; set; } = new();
}

/// <summary>
/// Species by tag-based recognition (after Riolo, Cohen and Axelrod 2001). Each organism carries an evolvable tag
/// (genes.tag), a tolerance (genes.tolerance) and a hunger threshold (genes.hunger). A hunter treats another
/// organism as its own species when their tags differ by at most its own tolerance, and does not hunt it unless
/// it is starving (energy below hunger x the reproduction threshold). Recognition is one-sided (it is the hunter's
/// tolerance that counts) and only affects who is hunted. Species are not defined anywhere in the code: they are
/// whatever clusters of tags evolve. OFF by default: the genes are never drawn or mutated and runs are
/// bit-identical to before.
/// </summary>
public sealed class SpeciesConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>
    /// Founders are split at random between this many species with evenly spaced tags (0, 1/k, 2/k, ...).
    /// 1 = everyone starts as one species (any split has to evolve); 0 = every founder gets a random tag.
    /// </summary>
    public int FounderSpecies { get; set; } = 4;
    /// <summary>For counting species only (logs and HUD): tags further apart than this start a new species.</summary>
    public double ClusterGap { get; set; } = 0.03;
    /// <summary>For counting species only: a tag cluster needs this many members to count as a species.</summary>
    public int MinSpeciesSize { get; set; } = 5;
}

/// <summary>
/// Sexual reproduction between compatible organisms. An organism at its reproduction threshold is ready to mate:
/// it heads for the nearest ready, compatible organism it can see, and when the two are within mateRange they
/// have one child together. Compatible = tags at most maxTagDistance apart, so with species on, distant species
/// cannot interbreed (with species off every tag is 0 and everyone is compatible). Each parent pays half of what a
/// fission would cost it (half the reproduction cost, and a quarter of what remains goes to the child), so a pair
/// gives its child what a fission child gets, and each parent can breed twice as often for half a child each time.
/// The child's genes are a uniform crossover of its parents' genes (each gene from either parent with probability
/// 1/2), then mutated as usual. OFF by default: reproduction stays asexual fission and runs are bit-identical.
/// </summary>
public sealed class SexConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Two ready organisms this close (centre to centre) mate.</summary>
    public double MateRange { get; set; } = 10;
    /// <summary>Largest tag distance at which two organisms can still mate (reproductive isolation). 0.5 = anyone.</summary>
    public double MaxTagDistance { get; set; } = 0.05;
    /// <summary>
    /// An organism that has been ready for this many ticks without finding a mate splits asexually instead
    /// (facultative sex). 0 = never: sex is obligate.
    /// </summary>
    public int AsexualFallbackTicks { get; set; } = 0;
    /// <summary>
    /// Most energy an organism can store, as a multiple of its reproduction threshold; food or meat beyond it is
    /// wasted. Stops organisms waiting for a mate from piling up energy. 0 = no cap. Only applies with sex on
    /// (asexual organisms split as soon as they reach the threshold, so they never pile up energy).
    /// </summary>
    public double MaxEnergyFactor { get; set; } = 1.5;
}

public sealed class SizeConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>How strongly relative size scales damage (resource-holding potential). 0 = size does not affect fights.</summary>
    public double StrengthExponent { get; set; } = 1;
    /// <summary>Baseline metabolism scales with z^this (0.75 = Kleiber's law).</summary>
    public double MetabolicExponent { get; set; } = 0.75;
}

/// <summary>
/// Evolvable diet (gene d in [0, 1], 0 = herbivore, 1 = carnivore): energy from a food item is scaled by
/// (1 - d)^shape and energy from a kill by d^shape. shape 1 = linear trade-off (a generalist gets half of
/// each); shape > 1 favours specialists, shape < 1 generalists. OFF by default: with it off nobody pays a
/// trade-off, the gene is never drawn or mutated, and runs are bit-identical to before.
/// </summary>
public sealed class DietConfig
{
    public bool Enabled { get; set; } = false;
    public double Shape { get; set; } = 1;
    /// <summary>
    /// Hunting skill from diet (E10b): in attacks (not food fights) an organism with diet d deals damage
    /// * (1 + huntingBonus * d), as if meat-eaters had claws and teeth. Makes carnivory pay twice: better digestion
    /// of meat and better at getting it. 0 (the default) = diet only affects digestion, bit-identical to before.
    /// </summary>
    public double HuntingBonus { get; set; } = 0;
    /// <summary>
    /// An organism ignores food it can barely digest (E13): no grazing when (1 - d)^shape is below this, and no
    /// hunting when d^shape is below it. Stops carnivores from filling up on grass that gives them nothing, and
    /// herbivores from hunting. They still defend themselves. 0 (the default) = off, bit-identical to before.
    /// </summary>
    public double MinEfficiency { get; set; } = 0;
}

/// <summary>
/// A second founding lineage (E13): this share of the founders has the given genes replaced (names as in
/// invasion.genes) and carries lineage 1, e.g. grazers and hunters that both exist from tick 0. Unlike an invasion
/// it adds no organisms, so no energy. Fraction 0 (the default) = one kind of founder, bit-identical to before.
/// </summary>
public sealed class FoundersConfig
{
    public double Fraction { get; set; } = 0;
    public Dictionary<string, double> Genes { get; set; } = new();
}

public enum SpatialIndexKind
{
    /// <summary>Spatial hash grid. Same results as brute force, faster with many organisms.</summary>
    Grid,
    /// <summary>Checks everything. Reference implementation.</summary>
    BruteForce,
}

/// <summary>
/// Terrain walls (E12; see Rules/Walls.cs). OFF by default, and bit-identical when off. Two walls split the
/// wrap-around arena into two halves, joined only through the gaps.
/// </summary>
public sealed class WallsConfig
{
    public bool Enabled { get; set; } = false;
    /// <summary>Number of vertical walls, evenly spaced; 2 makes two halves on the wrap-around arena.</summary>
    public int Count { get; set; } = 2;
    /// <summary>Wall width. Must exceed the maximum speed so a single step can't cross a wall.</summary>
    public double Thickness { get; set; } = 30;
    /// <summary>Openings ("bridges") per wall, evenly spaced along it. 0 = the halves are sealed off.</summary>
    public int Gaps { get; set; } = 1;
    /// <summary>Height of each opening.</summary>
    public double GapWidth { get; set; } = 100;
}

public sealed class SpatialConfig
{
    public SpatialIndexKind Index { get; set; } = SpatialIndexKind.Grid;
    /// <summary>Target grid cell size. Rounded so cells tile the arena exactly. Affects speed only, never results.</summary>
    public double CellSize { get; set; } = 75;
}

public sealed class LoggingConfig
{
    /// <summary>Ticks between time-series and patch rows.</summary>
    public int Interval { get; set; } = 10;
    /// <summary>Write one row per contest (raw material for the empirical payoff matrix).</summary>
    public bool ContestLog { get; set; } = false;
    /// <summary>Write per-patch rows (patches.csv) every interval.</summary>
    public bool PatchLog { get; set; } = true;
    /// <summary>
    /// Organisms, food and events within this distance of a patch centre are attributed to the nearest patch;
    /// anything farther from every patch counts as "outside" (patch -1). Analysis only; does not affect the sim.
    /// </summary>
    public double PatchRadius { get; set; } = 100;
    /// <summary>Ticks between full per-organism snapshots (organisms.csv). 0 = off.</summary>
    public int SnapshotInterval { get; set; } = 500;
    /// <summary>
    /// Write births.csv (every organism's full genome and parent, founders included) and deaths.csv (cause, age,
    /// children). Lets any contest participant's genome be looked up by id, and gives complete lineages.
    /// </summary>
    public bool LifeLog { get; set; } = true;
}
