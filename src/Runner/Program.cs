using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Logging;

namespace EvolutionSim.Runner;

/// <summary>
/// Headless batch runner: reads a config, runs the sim, writes CSVs. No Godot involved.
///
/// Usage:
///   dotnet run --project src/Runner -- &lt;config.json&gt; [--seed N] [--ticks N] [--out DIR]
///       [--set section.key=value ...] [--contest-log] [--quiet]
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        string configPath = args[0];
        var overrides = new List<string>();
        string? outDir = null;
        bool quiet = false;

        try
        {
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    // --seed / --ticks / --contest-log are shorthands for the matching --set.
                    case "--seed": overrides.Add("seed=" + NextArg(args, ref i)); break;
                    case "--ticks": overrides.Add("ticks=" + NextArg(args, ref i)); break;
                    case "--contest-log": overrides.Add("logging.contestLog=true"); break;
                    case "--set": overrides.Add(NextArg(args, ref i)); break;
                    case "--out": outDir = NextArg(args, ref i); break;
                    case "--quiet": quiet = true; break;
                    default: throw new ArgumentException($"Unknown argument: {args[i]}");
                }
            }
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            PrintUsage();
            return 1;
        }

        SimConfig config;
        try
        {
            config = ConfigOverrides.LoadWithOverrides(configPath, overrides);
            config.Validate();
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException
                                      or InvalidDataException or ArgumentException)
        {
            Console.Error.WriteLine($"Failed to load config '{configPath}': {e.Message}");
            return 1;
        }

        string configName = Path.GetFileNameWithoutExtension(configPath);
        outDir ??= Path.Combine("results", configName, $"seed_{config.Seed}");
        Directory.CreateDirectory(outDir);

        // Everything needed to regenerate this run sits next to its output.
        File.Copy(configPath, Path.Combine(outDir, "config.original.json"), overwrite: true);
        File.WriteAllText(Path.Combine(outDir, "config.resolved.json"), config.ToJson());

        var stopwatch = Stopwatch.StartNew();
        var world = new World(config);
        var log = config.Logging;
        bool audit = config.Aggression.Enabled && config.Aggression.KillValue == KillValueMode.Body && !config.Invasion.Enabled;
        double maxEnergyCreated = 0;

        using (var timeSeries = new TimeSeriesLogger(Path.Combine(outDir, "timeseries.csv")))
        using (var patches = log.PatchLog ? new PatchLogger(Path.Combine(outDir, "patches.csv")) : null)
        using (var snapshots = log.SnapshotInterval > 0 ? new SnapshotLogger(Path.Combine(outDir, "organisms.csv")) : null)
        using (var contests = log.ContestLog ? new ContestLogger(Path.Combine(outDir, "contests.csv")) : null)
        using (var life = log.LifeLog ? new LifeLogger(Path.Combine(outDir, "births.csv"), Path.Combine(outDir, "deaths.csv")) : null)
        {
            timeSeries.Write(world);
            patches?.Write(world);
            snapshots?.Write(world);
            life?.Write(world); // founders

            // Body mode promises that only plants add energy; check it on every tick of every run.
            while (world.Tick < config.Ticks && !world.IsExtinct)
            {
                double before = audit ? world.TotalEnergy() : 0;
                long grown = world.Stats.FoodSpawned;
                world.Step();
                if (audit)
                    maxEnergyCreated = Math.Max(maxEnergyCreated,
                        world.TotalEnergy() - before - (world.Stats.FoodSpawned - grown) * config.Food.Value);
                contests?.Write(world);
                life?.Write(world);

                bool last = world.Tick == config.Ticks || world.IsExtinct;
                if (world.Tick % log.Interval == 0 || last)
                {
                    timeSeries.Write(world);
                    patches?.Write(world);
                }
                if (snapshots != null && (world.Tick % log.SnapshotInterval == 0 || last))
                    snapshots.Write(world);

                if (!quiet && (world.Tick % 500 == 0 || last))
                    PrintProgress(world);
            }
        }

        stopwatch.Stop();
        var stats = world.Stats;
        var summary = PopulationSummary.Compute(world);
        var result = new
        {
            config = configName,
            overrides,
            seed = config.Seed,
            ticksRun = world.Tick,
            ticksRequested = config.Ticks,
            extinct = world.IsExtinct,
            finalPopulation = world.Population,
            finalMeanHawkishness = NullIfNaN(summary.Hawkishness.Mean),
            finalMeanSpeed = NullIfNaN(summary.Speed.Mean),
            finalMeanSensing = NullIfNaN(summary.Sensing.Mean),
            sizeEnabled = config.Size.Enabled,
            finalMeanSize = NullIfNaN(summary.Size.Mean),
            dietEnabled = config.Diet.Enabled,
            finalMeanDiet = NullIfNaN(summary.Diet.Mean),
            invasionEnabled = config.Invasion.Enabled,
            invadersIntroduced = stats.InvadersIntroduced,
            finalInvaders = summary.Invaders,
            finalInvaderShare = config.Invasion.Enabled && world.Population > 0 ? (double)summary.Invaders / world.Population : (double?)null,
            speciesEnabled = config.Species.Enabled,
            finalSpeciesCount = summary.SpeciesCount,
            finalMeanTolerance = NullIfNaN(summary.Tolerance.Mean),
            finalMeanHunger = NullIfNaN(summary.Hunger.Mean),
            attacksWithinSpecies = stats.AttacksWithinSpecies,
            withinSpeciesKills = stats.WithinSpeciesKills,
            sexEnabled = config.Sex.Enabled,
            sexualBirths = stats.SexualBirths,
            fallbackBirths = stats.FallbackBirths,
            energyWasted = stats.EnergyWasted,
            essPrediction = config.Contest.FightCost > 0 ? Math.Min(1.0, config.Food.Value / config.Contest.FightCost) : 1.0,
            births = stats.Births,
            starvationDeaths = stats.StarvationDeaths,
            killedDeaths = stats.KilledDeaths,
            foodFightDeaths = stats.FoodFightDeaths,
            predatedDeaths = stats.PredatedDeaths,
            killedByPreyDeaths = stats.KilledByPreyDeaths,
            backgroundDeaths = stats.BackgroundDeaths,
            foodEaten = stats.FoodEaten,
            foodContests = stats.FoodContests,
            hawkHawk = stats.HawkHawk,
            hawkDove = stats.HawkDove,
            doveDove = stats.DoveDove,
            attacks = stats.Attacks,
            aggressionEnabled = config.Aggression.Enabled,
            finalMeanAggression = NullIfNaN(summary.Aggression.Mean),
            predationKills = stats.PredationKills,
            ambushKills = stats.AmbushKills,
            oneShotKills = stats.OneShotKills,
            wallCrossings = stats.WallCrossings,
            maxEnergyCreatedInATick = audit ? maxEnergyCreated : (double?)null,
            dietGroups = config.Diet.Enabled ? stats.DietGroups : null,
            wallBumps = stats.WallBumps,
            defenderKills = stats.DefenderKills,
            escapes = stats.Escapes,
            attacksAbandoned = stats.AttacksAbandoned,
            patchesExhausted = stats.PatchesExhausted,
            contestMode = config.Contest.Mode.ToString(),
            finalMeanFightTendency = NullIfNaN(summary.FightTendency.Mean),
            ownerWins = stats.OwnerWins,
            intruderWins = stats.IntruderWins,
            noWinner = stats.NoWinner,
            fightExchanges = stats.FightExchanges,
            spatialIndex = config.Spatial.Index.ToString(),
            elapsedSeconds = stopwatch.Elapsed.TotalSeconds,
        };
        File.WriteAllText(Path.Combine(outDir, "summary.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));

        if (!quiet)
        {
            Console.WriteLine();
            Console.WriteLine($"Done in {stopwatch.Elapsed.TotalSeconds:F2}s. {(world.IsExtinct ? "EXTINCT. " : "")}Output: {Path.GetFullPath(outDir)}");
            string contests = config.Contest.Mode == ContestMode.Physical
                ? $"fights {stats.FoodContests} (owner won {stats.OwnerWins} / intruder won {stats.IntruderWins} / nobody {stats.NoWinner}, " +
                  $"{stats.FightExchanges} exchanges)"
                : $"contests {stats.FoodContests} (HH {stats.HawkHawk} / HD {stats.HawkDove} / DD {stats.DoveDove})";
            if (config.Aggression.Enabled)
                contests += $", attacks {stats.Attacks} (prey eaten {stats.PredationKills} / attacker eaten {stats.DefenderKills} / " +
                            $"escaped {stats.Escapes} / abandoned {stats.AttacksAbandoned})";
            Console.WriteLine($"Births {stats.Births}, starved {stats.StarvationDeaths}, killed {stats.KilledDeaths} " +
                              $"(food fight {stats.FoodFightDeaths} / predated {stats.PredatedDeaths} / hunter killed by prey {stats.KilledByPreyDeaths}), " + contests +
                              (config.Food.Depletion.Enabled ? $", patches exhausted {stats.PatchesExhausted}" : ""));
        }
        return 0;
    }

    private static string NextArg(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"{args[i]} needs a value.");
        return args[++i];
    }

    private static double? NullIfNaN(double v) => double.IsNaN(v) ? null : v;

    private static void PrintProgress(World world)
    {
        var p = PopulationSummary.Compute(world);
        var ic = CultureInfo.InvariantCulture;
        string line = string.Format(ic, "tick {0,6}  pop {1,4}  food {2,3}", world.Tick, p.Population, p.FoodCount);

        if (world.Config.Contest.Mode == ContestMode.Physical)
        {
            line += string.Format(ic, "  hold {0:F3}±{1:F3}  w[own {2} opp {3} owner {4} time {5}]",
                p.FightTendency.Mean, p.FightTendency.StdDev,
                TextFormat.Signed(p.HoldOwnEnergy.Mean), TextFormat.Signed(p.HoldOpponentEnergy.Mean),
                TextFormat.Signed(p.HoldOwner.Mean), TextFormat.Signed(p.HoldDuration.Mean));
        }
        else
        {
            line += string.Format(ic, "  hawk {0:F3}±{1:F3}", p.Hawkishness.Mean, p.Hawkishness.StdDev);
        }

        if (world.Config.Aggression.Enabled)
        {
            line += string.Format(ic, "  aggr {0:F3}±{1:F3}  hunting {2}  fightback {3:F3}",
                p.Aggression.Mean, p.Aggression.StdDev, p.Hunters, p.CombatTendency.Mean);
        }

        line += string.Format(ic, "  speed {0:F2}  sense {1:F1}  gen {2}", p.Speed.Mean, p.Sensing.Mean, p.MaxGeneration);
        Console.WriteLine(line);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: EvolutionSim.Runner <config.json> [--seed N] [--ticks N] [--out DIR]");
        Console.WriteLine("                           [--set section.key=value ...] [--contest-log] [--quiet]");
        Console.WriteLine("Example: --set food.spawnRate=2 --set genes.hawkishnessInit=Binary");
        Console.WriteLine("Default output folder: results/<config name>/seed_<seed>/");
    }
}
