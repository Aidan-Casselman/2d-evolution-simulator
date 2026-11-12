using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Logging;

namespace EvolutionSim.Runner;

/// <summary>
/// Headless batch runner: reads a config, runs the sim, writes CSVs. No Godot involved.
///
/// Usage:
///   dotnet run --project src/Runner -- &lt;config.json&gt; [--seed N] [--ticks N] [--out DIR] [--contest-log] [--quiet]
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        string configPath = args[0];
        int? seed = null;
        int? ticks = null;
        string? outDir = null;
        bool contestLog = false;
        bool quiet = false;

        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seed": seed = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--ticks": ticks = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--out": outDir = args[++i]; break;
                case "--contest-log": contestLog = true; break;
                case "--quiet": quiet = true; break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {args[i]}");
                    PrintUsage();
                    return 1;
            }
        }

        SimConfig config;
        try
        {
            config = SimConfig.LoadFromFile(configPath);
            if (seed.HasValue) config.Seed = seed.Value;
            if (ticks.HasValue) config.Ticks = ticks.Value;
            if (contestLog) config.Logging.ContestLog = true;
            config.Validate();
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or InvalidDataException)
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
        int interval = config.Logging.Interval;

        using (var timeSeries = new TimeSeriesLogger(Path.Combine(outDir, "timeseries.csv")))
        using (var contests = config.Logging.ContestLog ? new ContestLogger(Path.Combine(outDir, "contests.csv")) : null)
        {
            timeSeries.Write(world);
            while (world.Tick < config.Ticks && !world.IsExtinct)
            {
                world.Step();
                contests?.Write(world.ContestsThisTick);

                bool last = world.Tick == config.Ticks || world.IsExtinct;
                if (world.Tick % interval == 0 || last)
                    timeSeries.Write(world);

                if (!quiet && (world.Tick % 500 == 0 || last))
                    PrintProgress(world);
            }
        }

        stopwatch.Stop();
        var stats = world.Stats;
        var summary = PopulationSummary.Compute(world);
        var result = new
        {
            seed = config.Seed,
            ticksRun = world.Tick,
            ticksRequested = config.Ticks,
            extinct = world.IsExtinct,
            finalPopulation = world.Population,
            finalMeanHawkishness = double.IsNaN(summary.Hawkishness.Mean) ? (double?)null : summary.Hawkishness.Mean,
            essPrediction = config.Contest.FightCost > 0 ? Math.Min(1.0, config.Food.Value / config.Contest.FightCost) : 1.0,
            births = stats.Births,
            starvationDeaths = stats.StarvationDeaths,
            killedDeaths = stats.KilledDeaths,
            foodEaten = stats.FoodEaten,
            foodContests = stats.FoodContests,
            hawkHawk = stats.HawkHawk,
            hawkDove = stats.HawkDove,
            doveDove = stats.DoveDove,
            attacks = stats.Attacks,
            aggressionEnabled = config.Aggression.Enabled,
            finalMeanAggression = double.IsNaN(summary.Aggression.Mean) ? (double?)null : summary.Aggression.Mean,
            predationKills = stats.PredationKills,
            defenderKills = stats.DefenderKills,
            escapes = stats.Escapes,
            attacksAbandoned = stats.AttacksAbandoned,
            patchesExhausted = stats.PatchesExhausted,
            contestMode = config.Contest.Mode.ToString(),
            finalMeanFightTendency = double.IsNaN(summary.FightTendency.Mean) ? (double?)null : summary.FightTendency.Mean,
            ownerWins = stats.OwnerWins,
            intruderWins = stats.IntruderWins,
            noWinner = stats.NoWinner,
            fightExchanges = stats.FightExchanges,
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
            Console.WriteLine($"Births {stats.Births}, starved {stats.StarvationDeaths}, killed {stats.KilledDeaths}, " + contests +
                              (config.Food.Depletion.Enabled ? $", patches exhausted {stats.PatchesExhausted}" : ""));
        }
        return 0;
    }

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
        Console.WriteLine("Usage: EvolutionSim.Runner <config.json> [--seed N] [--ticks N] [--out DIR] [--contest-log] [--quiet]");
        Console.WriteLine("Default output folder: results/<config name>/seed_<seed>/");
    }
}
