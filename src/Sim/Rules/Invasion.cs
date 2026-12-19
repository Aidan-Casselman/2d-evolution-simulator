using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;

namespace EvolutionSim.Sim.Rules;

/// <summary>
/// Invasion test (see InvasionConfig): at one tick, a small group of invaders is added to the evolved population.
/// Each invader copies a random resident's genome and then has only the configured genes changed, so invaders
/// differ from residents only in the trait being tested. Invaders and all their descendants carry lineage 1, so
/// whether the strategy spreads or dies out can be followed in the logs. Does nothing unless invasion.enabled.
/// </summary>
public static class Invasion
{
    /// <summary>Gene names accepted in invasion.genes (the same names as the births.csv columns).</summary>
    public static readonly IReadOnlyList<string> GeneNames = new[]
    {
        "sensing", "speed", "hawkishness", "aggression", "size", "diet",
        "h_bias", "h_own_energy", "h_opp_energy", "h_owner", "h_duration",
        "c_bias", "c_own_energy", "c_opp_energy", "c_attacker", "c_duration",
        "tag", "tolerance", "hunger",
    };

    /// <summary>Lineage id carried by invaders and their descendants (residents are 0).</summary>
    public const int InvaderLineage = 1;

    internal static void ApplyIfDue(World world)
    {
        var cfg = world.Config.Invasion;
        if (!cfg.Enabled || world.Tick != cfg.Tick || world.IsExtinct) return;

        var residents = world.Organisms.Where(o => o.Alive).ToList();
        int count = Math.Max(1, (int)Math.Round(cfg.Fraction * residents.Count));
        var rng = world.Rng;
        for (int i = 0; i < count; i++)
        {
            var template = residents[rng.NextInt(residents.Count)];
            var genome = WithOverrides(template.Genome, cfg.Genes);
            var position = new Vec2(rng.Range(0, world.Space.Width), rng.Range(0, world.Space.Height));
            var invader = world.AddOrganism(position, rng.NextAngle(), world.Config.Organism.StartEnergy, genome, parent: null);
            invader.Lineage = InvaderLineage;
        }
        world.Stats.InvadersIntroduced += count;
    }

    /// <summary>The template genome with the named genes replaced.</summary>
    public static Genome WithOverrides(Genome g, IReadOnlyDictionary<string, double> genes)
    {
        double Get(string name, double current) => genes.TryGetValue(name, out double v) ? v : current;
        var h = g.Hold;
        var c = g.Combat;
        return g with
        {
            SensingRadius = Get("sensing", g.SensingRadius),
            Speed = Get("speed", g.Speed),
            Hawkishness = Get("hawkishness", g.Hawkishness),
            Aggression = Get("aggression", g.Aggression),
            Size = Get("size", g.Size),
            Diet = Get("diet", g.Diet),
            Tag = Get("tag", g.Tag),
            Tolerance = Get("tolerance", g.Tolerance),
            Hunger = Get("hunger", g.Hunger),
            Hold = new HoldWeights(Get("h_bias", h.Bias), Get("h_own_energy", h.OwnEnergy), Get("h_opp_energy", h.OpponentEnergy),
                Get("h_owner", h.Owner), Get("h_duration", h.Duration)),
            Combat = new HoldWeights(Get("c_bias", c.Bias), Get("c_own_energy", c.OwnEnergy), Get("c_opp_energy", c.OpponentEnergy),
                Get("c_attacker", c.Owner), Get("c_duration", c.Duration)),
        };
    }

    internal static void Validate(InvasionConfig cfg, GenesConfig genes, List<string> errors)
    {
        if (!cfg.Enabled) return;
        if (cfg.Tick < 1) errors.Add("invasion.tick must be >= 1");
        if (cfg.Fraction <= 0 || cfg.Fraction > 1) errors.Add("invasion.fraction must be in (0, 1]");
        ValidateGenes(cfg.Genes, "invasion.genes", genes, errors);
    }

    internal static void ValidateGenes(Dictionary<string, double> overrides, string path, GenesConfig genes, List<string> errors)
    {
        foreach (var (name, value) in overrides)
        {
            if (!GeneNames.Contains(name))
            {
                errors.Add($"{path}: unknown gene '{name}' (use {string.Join(", ", GeneNames)})");
                continue;
            }
            var range = name switch
            {
                "sensing" => genes.SensingRadius,
                "speed" => genes.Speed,
                "hawkishness" => genes.Hawkishness,
                "aggression" => genes.Aggression,
                "size" => genes.Size,
                "diet" => genes.Diet,
                "tag" => genes.Tag,
                "tolerance" => genes.Tolerance,
                "hunger" => genes.Hunger,
                _ when name.StartsWith("h_") => genes.HoldWeights,
                _ => genes.CombatWeights,
            };
            if (value < range.Min || value > range.Max)
                errors.Add($"{path}.{name} = {value} is outside its range [{range.Min}, {range.Max}]");
        }
    }
}
