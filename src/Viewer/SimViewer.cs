using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Logging;
using EvolutionSim.Sim.Rules;
using EvolutionSim.Sim.Strategies;
using Godot;

namespace EvolutionSim.Viewer;

/// <summary>
/// Runs a World and draws it. Read-only with respect to sim state: the viewer only calls Step() and reads.
/// All drawing happens in one _Draw() on this node (no node per organism).
/// </summary>
public partial class SimViewer : Node2D
{
    [Export] public string ConfigPath { get; set; } = "res://experiments/configs/default.json";

    private static readonly double[] SpeedLevels = { 1, 5, 15, 30, 60, 120, 240, 480, 1000, 2000, 5000 };
    private const int MaxStepsPerFrame = 5000;
    private const int FlashTicks = 30;
    private const int GraphSampleInterval = 10;

    private static readonly Color ArenaColor = new(0.07f, 0.08f, 0.10f);
    private static readonly Color BorderColor = new(0.35f, 0.38f, 0.45f);
    private static readonly Color PatchColor = new(0.3f, 0.8f, 0.4f, 0.06f);
    private static readonly Color PatchLabelColor = new(0.5f, 0.9f, 0.6f, 0.45f);
    private static readonly Color FoodColor = new(0.35f, 0.85f, 0.35f);
    private static readonly Color DoveColor = new(0.3f, 0.6f, 1.0f);
    private static readonly Color HawkColor = new(1.0f, 0.3f, 0.25f);
    private static readonly Color SelectColor = new(1.0f, 1.0f, 0.4f);

    private SimConfig _config = new();
    private World _world = null!;
    private int _seed;

    private Camera2D _camera = null!;
    /// <summary>Window size last frame; a resize rescales the zoom so the same part of the world stays in view.</summary>
    private Vector2 _lastViewportSize;
    private Label _hud = null!;
    private HudGraph _graph = null!;
    private SetupPanel _setup = null!;

    private int _speedIndex = 4; // 60 ticks/s
    private double _tickAccumulator;
    private bool _paused;
    private bool _showSensing;
    private bool _showPatches = true;
    private bool _showAttacks = true;
    /// <summary>Only genomes at least this aggressive get the hunter outline; below it nearly everyone would.</summary>
    private const double HunterOutlineThreshold = 0.2;
    private bool _showHelp = true;
    /// <summary>Colour bodies by species tag (hue) instead of fight tendency. On by default when species is on; C toggles.</summary>
    private bool _colorBySpecies;
    private bool ColoringBySpecies => _colorBySpecies && _config.Species.Enabled;
    private bool _showGraph = true;
    private bool _hideOverlay;
    private int _selectedId = -1;
    private string _configStatus = "";

    private readonly List<ContestRecord> _flashes = new();

    // Combat feedback (K toggles all of it). Lingering marks fade by whichever is slower, ticks or real
    // seconds, so they stay readable at high sim speed and stay put while paused.
    private const int DamageFlashTicks = 10;
    private const int ChaseLingerTicks = 30;
    private const double ChaseLingerSeconds = 0.5;
    private const int KillMarkerTicks = 60;
    private const double KillMarkerSeconds = 1.0;
    private static readonly Color HitColor = new(1f, 0.92f, 0.92f);
    private static readonly Color FoodFightColor = new(1f, 0.55f, 0.1f);

    private readonly record struct Mark(int Tick, double Time);
    private readonly record struct KillMark(Vec2 Position, DeathCause Cause, int Tick, double Time);
    private static readonly Color StarvationColor = new(0.6f, 0.6f, 0.65f);

    /// <summary>Attacker/prey pairs that attacked recently, with when the pair was last attacking or chasing.</summary>
    private readonly Dictionary<(int Attacker, int Prey), Mark> _chases = new();
    private readonly List<KillMark> _kills = new();
    private readonly Dictionary<int, Organism> _byId = new();

    private static double Now => Time.GetTicksMsec() / 1000.0;

    public override void _Ready()
    {
        _config = LoadConfig();
        _seed = _config.Seed;
        _colorBySpecies = _config.Species.Enabled;

        _camera = new Camera2D();
        AddChild(_camera);
        _camera.MakeCurrent();

        var layer = new CanvasLayer();
        AddChild(layer);

        _hud = new Label { Position = new Vector2(12, 10), MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.AddThemeFontSizeOverride("font_size", 12);
        _hud.AddThemeConstantOverride("outline_size", 4);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        layer.AddChild(_hud);

        _graph = new HudGraph { Size = new Vector2(380, 130), MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_graph);

        _setup = new SetupPanel();
        _setup.Configure(ListConfigs(), _configName,
            _config.Organism.InitialPopulation, _config.Food.PatchCount, _config.Organism.MaxPopulation);
        _setup.Applied += ApplySetup;
        _setup.ConfigSelected += SwitchConfig;
        layer.AddChild(_setup);

        ResetWorld(_seed);
        FitCamera();
        _lastViewportSize = GetViewportRect().Size;
    }

    /// <summary>Folder holding the startup config; the setup panel's dropdown lists every .json in it.</summary>
    private string ConfigDir => Path.GetDirectoryName(ProjectSettings.GlobalizePath(ConfigPath)) ?? "";
    /// <summary>File name of the config being simulated (as shown in the dropdown).</summary>
    private string _configName = "";

    /// <summary>The startup config; falls back to the built-in defaults so the viewer always opens.</summary>
    private SimConfig LoadConfig()
    {
        string path = ProjectSettings.GlobalizePath(ConfigPath);
        _configName = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            _configStatus = $"config not found, using defaults ({ConfigPath})";
            GD.PushWarning($"SimViewer: {path} not found, using default SimConfig.");
            return new SimConfig();
        }

        if (TryLoadConfig(path, out var config))
        {
            _configStatus = _configName;
            return config;
        }
        _configStatus = "CONFIG ERROR, using defaults (see Output)";
        return new SimConfig();
    }

    private static bool TryLoadConfig(string path, out SimConfig config)
    {
        try
        {
            config = SimConfig.LoadFromFile(path);
            config.Validate();
            return true;
        }
        catch (Exception e)
        {
            GD.PushError($"SimViewer: failed to load {path}: {e.Message}");
            config = new SimConfig();
            return false;
        }
    }

    /// <summary>Every config next to the startup one, sorted, always including the one currently loaded.</summary>
    private List<string> ListConfigs()
    {
        var names = Directory.Exists(ConfigDir)
            ? Directory.GetFiles(ConfigDir, "*.json").Select(Path.GetFileName).OfType<string>().ToList()
            : new List<string>();
        if (!names.Contains(_configName)) names.Add(_configName);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>
    /// Dropdown pick: load that config and restart from its own seed and starting values. A config that fails to
    /// load or validate leaves the current simulation running and the dropdown on the current config.
    /// </summary>
    private void SwitchConfig(string name)
    {
        if (!TryLoadConfig(Path.Combine(ConfigDir, name), out var config))
        {
            _configStatus = $"{_configName} (could not load {name}, see Output)";
            _setup.SelectConfig(_configName);
            return;
        }

        _config = config;
        _configName = name;
        _configStatus = name;
        _colorBySpecies = config.Species.Enabled;
        _setup.SetDefaults(config.Organism.InitialPopulation, config.Food.PatchCount, config.Organism.MaxPopulation);
        ResetWorld(config.Seed);
        FitCamera(); // the world size can differ between configs
    }

    private void ResetWorld(int seed)
    {
        _seed = seed;
        _config.Seed = seed;
        _world = new World(_config);
        _flashes.Clear();
        _chases.Clear();
        _kills.Clear();
        _selectedId = -1;
        _tickAccumulator = 0;
        _graph.Configure(Physical ? double.NaN : EssPrediction(), Physical ? "hold" : "hawk", Predation);
        AddGraphSample();
        QueueRedraw();
    }

    /// <summary>New start values from the setup panel; R and N keep using them until changed again.</summary>
    private void ApplySetup(int population, int patches)
    {
        _config.Organism.InitialPopulation = population;
        _config.Food.PatchCount = patches;
        ResetWorld(_seed);
    }

    public override void _Process(double delta)
    {
        if (!_paused && !_world.IsExtinct)
        {
            _tickAccumulator += delta * SpeedLevels[_speedIndex];
            int steps = (int)_tickAccumulator;
            _tickAccumulator -= steps;
            if (steps > MaxStepsPerFrame)
            {
                steps = MaxStepsPerFrame;
                _tickAccumulator = 0;
            }
            for (int i = 0; i < steps && !_world.IsExtinct; i++)
                StepOnce();
        }

        PruneCombatMarks();
        PanWithKeyboard(delta);
        var viewport = GetViewportRect().Size;
        KeepViewOnResize(viewport);
        _graph.Position = new Vector2(12, viewport.Y - _graph.Size.Y - 12);
        _setup.Size = _setup.GetCombinedMinimumSize();
        _setup.Position = new Vector2(viewport.X - _setup.Size.X - 12, 10);
        _hud.Text = BuildHudText();
        QueueRedraw();
    }

    private void StepOnce()
    {
        _world.Step();
        _flashes.AddRange(_world.ContestsThisTick);
        _flashes.RemoveAll(f => _world.Tick - f.Tick > FlashTicks);
        if (Predation) TrackCombat();
        var now = Now;
        foreach (var death in _world.DeathsThisTick)
            _kills.Add(new KillMark(death.Position, death.Cause, death.Tick, now));
        if (_world.Tick % GraphSampleInterval == 0 || _world.IsExtinct)
            AddGraphSample();
    }

    private void AddGraphSample()
    {
        var p = PopulationSummary.Compute(_world);
        _graph.AddSample(_world.Population, p.FightTendency.Mean, p.Aggression.Mean);
    }

    /// <summary>Remember attacking pairs so their chase lines can linger on screen (most attacks last one tick).</summary>
    private void TrackCombat()
    {
        var mark = new Mark(_world.Tick, Now);
        foreach (var fight in _world.Fights)
            if (fight.Kind == FightKind.Attack)
                _chases[(fight.Owner.Id, fight.Intruder.Id)] = mark;

        foreach (var r in _world.ContestsThisTick)
        {
            if (r.Kind != ContestKind.Attack) continue;
            _chases[(r.AId, r.BId)] = mark;
        }

        // A hunter still chasing the prey it attacked keeps the line alive through flee-chase-reattack.
        foreach (var o in _world.Organisms)
            if (o.TargetPreyId >= 0 && _chases.ContainsKey((o.Id, o.TargetPreyId)))
                _chases[(o.Id, o.TargetPreyId)] = mark;
    }

    /// <summary>1 when fresh, 0 when gone: fades by whichever is slower, sim ticks or real seconds.</summary>
    private float Fade(int tick, double time, int lingerTicks, double lingerSeconds)
    {
        double byTicks = (_world.Tick - tick) / (double)lingerTicks;
        double bySeconds = (Now - time) / lingerSeconds;
        return 1f - (float)Math.Clamp(Math.Min(byTicks, bySeconds), 0, 1);
    }

    private void PruneCombatMarks()
    {
        var stale = new List<(int, int)>();
        foreach (var (key, mark) in _chases)
            if (Fade(mark.Tick, mark.Time, ChaseLingerTicks, ChaseLingerSeconds) <= 0) stale.Add(key);
        foreach (var key in stale) _chases.Remove(key);
        _kills.RemoveAll(k => Fade(k.Tick, k.Time, KillMarkerTicks, KillMarkerSeconds) <= 0);
    }

    /// <summary>Pure red is reserved for attacks; food fights are orange.</summary>
    private static readonly Color AttackColor = new(1, 0, 0);
    private static readonly Color MateColor = new(1.0f, 0.45f, 0.85f);

    private bool Physical => _config.Contest.Mode == ContestMode.Physical;
    private bool Predation => _config.Aggression.Enabled;

    private double EssPrediction() =>
        _config.Contest.FightCost > 0 ? Math.Min(1.0, _config.Food.Value / _config.Contest.FightCost) : 1.0;

    // ---------------------------------------------------------------- drawing

    private static readonly Color WallColor = new(0.55f, 0.5f, 0.45f);

    /// <summary>Walls (walls.enabled) as solid bars, with the gaps left open.</summary>
    private void DrawWalls(SimConfig cfg, float width, float height)
    {
        var walls = cfg.Walls;
        if (!walls.Enabled) return;
        float half = (float)walls.Thickness / 2;
        for (int i = 0; i < walls.Count; i++)
        {
            float x = (float)Walls.WallX(walls, width, i);
            float y = 0;
            for (int j = 0; j <= walls.Gaps; j++)
            {
                float end = j < walls.Gaps ? (float)(Walls.GapY(walls, height, j) - walls.GapWidth / 2) : height;
                if (end > y) DrawRect(new Rect2(x - half, y, 2 * half, end - y), WallColor);
                if (j < walls.Gaps) y = (float)(Walls.GapY(walls, height, j) + walls.GapWidth / 2);
            }
        }
    }

    public override void _Draw()
    {
        var cfg = _world.Config;
        float width = (float)cfg.World.Width;
        float height = (float)cfg.World.Height;
        float bodyRadius = (float)cfg.Organism.BodyRadius;
        float foodRadius = (float)cfg.Food.Radius;

        DrawRect(new Rect2(0, 0, width, height), ArenaColor);
        DrawRect(new Rect2(0, 0, width, height), BorderColor, false, 2f);
        DrawWalls(cfg, width, height);

        if (_showPatches)
        {
            float sigma = (float)cfg.Food.PatchSigma;
            float statsRadius = (float)cfg.Logging.PatchRadius;
            var depletion = cfg.Food.Depletion;
            for (int i = 0; i < _world.FoodPatches.Count; i++)
            {
                var patch = _world.FoodPatches[i];
                if (!patch.Active) continue;
                var centre = ToV(patch.Position);
                var color = PatchColor;
                // Fade as the patch runs out (never fully invisible while still active).
                if (depletion.Enabled)
                    color.A *= 0.25f + 0.75f * patch.Remaining / (float)depletion.Capacity;
                DrawCircle(centre, sigma * 2, color);
                DrawCircle(centre, sigma, color);
                // Boundary used for patches.csv attribution; outside every ring counts as patch -1.
                DrawArc(centre, statsRadius, 0, Mathf.Tau, 64, PatchLabelColor, 1f);
                DrawString(ThemeDB.FallbackFont, centre + new Vector2(-8, -statsRadius - 6), i.ToString(),
                    HorizontalAlignment.Left, -1, 18, PatchLabelColor);
            }
        }

        foreach (var food in _world.Food)
            DrawCircle(ToV(food.Position), Math.Max(foodRadius, 1f), FoodColor);

        Organism? selected = null;
        if (Predation && _showAttacks)
            DrawChaseLines();
        if (_config.Sex.Enabled)
            DrawMateLines();

        foreach (var organism in _world.Organisms)
        {
            var pos = ToV(organism.Position);
            // Species colouring: the tag is a hue, so the colour wheel matches the tag circle (0 and 1 look the same).
            var color = ColoringBySpecies
                ? Color.FromHsv((float)organism.Genome.Tag, 0.65f, 1f)
                : DoveColor.Lerp(HawkColor, (float)Behaviour.FightTendency(_config, organism.Genome));
            float radius = (float)BodySize.Radius(_world, organism); // grows with the size gene when size is on
            if (_showSensing)
                DrawArc(pos, (float)organism.Genome.SensingRadius, 0, Mathf.Tau, 48, new Color(color, 0.18f));

            // Damage flash: the body blanches towards white and gets a red rim, stronger for bigger hits.
            float hit = 0;
            int sinceHit = _world.Tick - organism.LastDamageTick;
            if (_showAttacks && organism.LastDamageTick >= 0 && sinceHit < DamageFlashTicks)
                hit = (1 - sinceHit / (float)DamageFlashTicks) * Mathf.Clamp((float)organism.LastDamage / 4f, 0.5f, 1f);
            DrawCircle(pos, radius, hit > 0 ? color.Lerp(HitColor, hit) : color);
            if (hit > 0)
                DrawArc(pos, radius + 1.5f, 0, Mathf.Tau, 20, new Color(AttackColor, hit), 2f);
            else if (Predation && _showAttacks && organism.Genome.Aggression >= HunterOutlineThreshold)
            {
                // Hunters: thin red outline, more opaque the more aggressive the genome.
                float a = (float)organism.Genome.Aggression;
                DrawArc(pos, radius + 1.5f, 0, Mathf.Tau, 20, new Color(AttackColor, 0.25f + 0.6f * a), 1f);
            }
            var heading = new Vector2(Mathf.Cos((float)organism.Heading), Mathf.Sin((float)organism.Heading));
            DrawLine(pos, pos + heading * radius * 1.6f, new Color(1, 1, 1, 0.7f), 1f);
            if (organism.Id == _selectedId) selected = organism;
        }

        // Food fights in progress: a pulsing orange ring on the contested food. (Attacks are drawn as chase lines.)
        foreach (var fight in _world.Fights)
        {
            if (fight.Kind != FightKind.Food) continue;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_world.Tick * 0.8f);
            DrawArc(ToV(fight.Position), bodyRadius * 2.2f, 0, Mathf.Tau, 24, new Color(FoodFightColor, 0.5f + 0.5f * pulse), 2f);
        }

        // Contest endings. Orange/yellow/cyan so red always means an attack.
        foreach (var flash in _flashes)
        {
            if (flash.Kind == ContestKind.Attack) continue; // shown by chase lines and kill markers
            float age = (_world.Tick - flash.Tick) / (float)FlashTicks;
            bool hawkHawk = flash.AEscalated && flash.BEscalated;
            var color = hawkHawk ? FoodFightColor
                : flash.AEscalated || flash.BEscalated ? new Color(1, 0.85f, 0.3f)
                : new Color(0.5f, 0.85f, 1);
            DrawArc(ToV(flash.Position), bodyRadius * (1.5f + 2.5f * age), 0, Mathf.Tau, 24,
                new Color(color, 1 - age), 1.5f);
        }

        if (_showAttacks)
            DrawKillMarkers(bodyRadius);

        if (selected != null)
            DrawSelected(selected, bodyRadius);
        else
            _selectedId = -1;
    }

    /// <summary>
    /// A red line from hunter to prey for every pair that attacked recently. It stays solid while they are
    /// fighting or the hunter is still chasing, then fades, so a chain of one-tick attacks reads as one hunt.
    /// Drawn under the bodies; bolder when the selected organism is involved.
    /// </summary>
    /// <summary>A pink line from every organism heading for a mate to that mate (sex toggle). Drawn under the bodies.</summary>
    private void DrawMateLines()
    {
        _byId.Clear();
        foreach (var o in _world.Organisms) _byId[o.Id] = o;
        foreach (var o in _world.Organisms)
        {
            if (o.TargetMateId < 0 || !_byId.TryGetValue(o.TargetMateId, out var mate)) continue;
            bool involvesSelected = o.Id == _selectedId || mate.Id == _selectedId;
            var from = ToV(o.Position);
            var delta = _world.Space.Delta(o.Position, mate.Position);
            DrawLine(from, from + new Vector2((float)delta.X, (float)delta.Y),
                new Color(MateColor, 0.8f), involvesSelected ? 2.5f : 1.5f);
        }
    }

    private void DrawChaseLines()
    {
        if (_chases.Count == 0) return;
        _byId.Clear();
        foreach (var o in _world.Organisms) _byId[o.Id] = o;

        foreach (var ((attackerId, preyId), mark) in _chases)
        {
            if (!_byId.TryGetValue(attackerId, out var attacker) || !_byId.TryGetValue(preyId, out var prey)) continue;
            float fade = Fade(mark.Tick, mark.Time, ChaseLingerTicks, ChaseLingerSeconds);
            if (fade <= 0) continue;
            bool involvesSelected = attackerId == _selectedId || preyId == _selectedId;
            var from = ToV(attacker.Position);
            var delta = _world.Space.Delta(attacker.Position, prey.Position);
            DrawLine(from, from + new Vector2((float)delta.X, (float)delta.Y),
                new Color(AttackColor, 0.9f * fade), involvesSelected ? 3f : 2f);
        }
    }

    /// <summary>
    /// An X where an organism died, held for about a second, coloured by cause: red = eaten by a hunter,
    /// red in a ring = hunter killed by its prey, orange = food fight, small faint grey = starvation
    /// (the most common death, so it stays quiet).
    /// </summary>
    private void DrawKillMarkers(float bodyRadius)
    {
        foreach (var kill in _kills)
        {
            float fade = Fade(kill.Tick, kill.Time, KillMarkerTicks, KillMarkerSeconds);
            if (fade <= 0) continue;
            var c = ToV(kill.Position);
            switch (kill.Cause)
            {
                case DeathCause.Starvation:
                    DrawX(c, bodyRadius * 0.8f, new Color(StarvationColor, 0.55f * fade), 1.5f);
                    break;
                case DeathCause.FoodFight:
                    DrawX(c, bodyRadius * 1.4f, new Color(FoodFightColor, fade), 2.5f);
                    break;
                case DeathCause.Predated:
                    DrawX(c, bodyRadius * 1.6f, new Color(AttackColor, fade), 3f);
                    break;
                case DeathCause.KilledByPrey:
                    DrawX(c, bodyRadius * 1.3f, new Color(AttackColor, fade), 3f);
                    DrawArc(c, bodyRadius * 2.3f, 0, Mathf.Tau, 24, new Color(AttackColor, fade), 2f);
                    break;
            }
        }
    }

    private void DrawX(Vector2 c, float size, Color color, float width)
    {
        DrawLine(c + new Vector2(-size, -size), c + new Vector2(size, size), color, width);
        DrawLine(c + new Vector2(-size, size), c + new Vector2(size, -size), color, width);
    }

    private void DrawSelected(Organism organism, float bodyRadius)
    {
        var pos = ToV(organism.Position);
        DrawArc(pos, (float)BodySize.Radius(_world, organism) + 4, 0, Mathf.Tau, 32, SelectColor, 2f);
        DrawArc(pos, (float)organism.Genome.SensingRadius, 0, Mathf.Tau, 64, new Color(SelectColor, 0.5f), 1f);
        DrawArc(pos, (float)BodySize.EatDistance(_world, organism), 0, Mathf.Tau, 24, new Color(SelectColor, 0.8f), 1f);

        if (organism.TargetPreyId >= 0)
        {
            foreach (var prey in _world.Organisms)
            {
                if (prey.Id != organism.TargetPreyId) continue;
                var toPrey = _world.Space.Delta(organism.Position, prey.Position);
                DrawLine(pos, pos + new Vector2((float)toPrey.X, (float)toPrey.Y), AttackColor, 1.5f);
                break;
            }
        }

        if (organism.TargetFoodId < 0) return;
        foreach (var food in _world.Food)
        {
            if (food.Id != organism.TargetFoodId) continue;
            // Draw along the shortest wrapped path.
            var delta = _world.Space.Delta(organism.Position, food.Position);
            DrawLine(pos, pos + new Vector2((float)delta.X, (float)delta.Y), SelectColor, 1f);
            break;
        }
    }

    private static Vector2 ToV(Vec2 v) => new((float)v.X, (float)v.Y);

    // ---------------------------------------------------------------- HUD

    private string BuildHudText()
    {
        var p = PopulationSummary.Compute(_world);
        var s = _world.Stats;
        var sb = new StringBuilder();
        var ic = CultureInfo.InvariantCulture;

        sb.AppendLine(string.Format(ic, "{0}   seed {1}   tick {2}   {3} ticks/s{4}{5}",
            _configStatus, _seed, _world.Tick, SpeedLevels[_speedIndex],
            _paused ? "   [PAUSED]" : "", _world.IsExtinct ? "   [EXTINCT]" : ""));
        sb.AppendLine(string.Format(ic, "population {0}   food {1}   max gen {2}   mean energy {3:F1}",
            p.Population, p.FoodCount, p.MaxGeneration, p.MeanEnergy));
        if (Physical)
        {
            sb.AppendLine(string.Format(ic, "contest mode PHYSICAL   P(hold) {0:F3} ± {1:F3}   (no payoff table, no prediction)",
                p.FightTendency.Mean, p.FightTendency.StdDev));
            sb.AppendLine(string.Format(ic, "mean weights: bias {0}  own energy {1}  opp energy {2}  owner {3}  duration {4}",
                TextFormat.Signed(p.HoldBias.Mean), TextFormat.Signed(p.HoldOwnEnergy.Mean), TextFormat.Signed(p.HoldOpponentEnergy.Mean), TextFormat.Signed(p.HoldOwner.Mean), TextFormat.Signed(p.HoldDuration.Mean)));
        }
        else
        {
            sb.AppendLine(string.Format(ic, "contest mode MATRIX   hawkishness {0:F3} ± {1:F3}   (ESS V/C = {2:F3})",
                p.Hawkishness.Mean, p.Hawkishness.StdDev, EssPrediction()));
        }
        sb.AppendLine(string.Format(ic, "speed {0:F2} ± {1:F2}   sensing {2:F1} ± {3:F1}{4}",
            p.Speed.Mean, p.Speed.StdDev, p.Sensing.Mean, p.Sensing.StdDev,
            (_config.Size.Enabled ? string.Format(ic, "   size {0:F2} ± {1:F2}", p.Size.Mean, p.Size.StdDev) : "")
            + (_config.Diet.Enabled ? string.Format(ic, "   diet {0:F2} ± {1:F2} (0 plants, 1 meat)", p.Diet.Mean, p.Diet.StdDev) : "")));
        if (Predation)
        {
            sb.AppendLine(string.Format(ic, "predation ON   aggression {0:F3} ± {1:F3}   hunting now {2}   P(fight back) {3:F3} ± {4:F3}",
                p.Aggression.Mean, p.Aggression.StdDev, p.Hunters, p.CombatTendency.Mean, p.CombatTendency.StdDev));
            sb.AppendLine(string.Format(ic, "attacks {0}   prey eaten {1}   attacker eaten {2}   escaped {3}   abandoned {4}",
                s.Attacks, s.PredationKills, s.DefenderKills, s.Escapes, s.AttacksAbandoned));
        }
        if (_config.Species.Enabled)
            sb.AppendLine(string.Format(ic, "species ON   {0} species   tolerance {1:F3} ± {2:F3}   hunger {3:F2} ± {4:F2}   attacks on own species {5} (kills {6})",
                p.SpeciesCount, p.Tolerance.Mean, p.Tolerance.StdDev, p.Hunger.Mean, p.Hunger.StdDev,
                s.AttacksWithinSpecies, s.WithinSpeciesKills));
        if (_config.Sex.Enabled)
            sb.AppendLine(string.Format(ic, "sex ON   sexual births {0}   asexual fallback {1}   waiting for a mate {2}   mates if tags within {3:F3}{4}",
                s.SexualBirths, s.FallbackBirths, p.WaitingForMate, _config.Sex.MaxTagDistance,
                _config.Sex.AsexualFallbackTicks > 0 ? string.Format(ic, "   splits alone after {0} ticks", _config.Sex.AsexualFallbackTicks) : "   (obligate)"));
        sb.AppendLine(string.Format(ic, "births {0}   eaten {1}   deaths: starved {2}   food fight {3}   predated {4}   hunter killed by prey {5}",
            s.Births, s.FoodEaten, s.StarvationDeaths, s.FoodFightDeaths, s.PredatedDeaths, s.KilledByPreyDeaths));
        if (_config.Food.Depletion.Enabled && _world.FoodPatches.Count > 0)
            sb.AppendLine(string.Format(ic, "patches active {0}/{1}   exhausted so far {2}",
                _world.FoodPatches.Count(fp => fp.Active), _world.FoodPatches.Count, s.PatchesExhausted));
        if (Physical)
            sb.AppendLine(string.Format(ic, "food fights {0} (now {1})   owner won {2}   intruder won {3}   nobody {4}",
                s.FoodContests, _world.Fights.Count(f => f.Kind == FightKind.Food), s.OwnerWins, s.IntruderWins, s.NoWinner));
        else
            sb.AppendLine(string.Format(ic, "contests {0}   HH {1}   HD {2}   DD {3}",
                s.FoodContests, s.HawkHawk, s.HawkDove, s.DoveDove));

        Organism? selected = null;
        foreach (var o in _world.Organisms)
        {
            if (o.Id == _selectedId)
            {
                selected = o;
                break;
            }
        }
        if (selected != null)
        {
            var g = selected.Genome;
            sb.AppendLine();
            sb.AppendLine(string.Format(ic, "#{0}  parent {1}  gen {2}  age {3}  children {4}{5}",
                selected.Id,
                selected.MateId != 0 ? string.Format(ic, "#{0} x #{1}", selected.ParentId, selected.MateId) : "#" + selected.ParentId.ToString(ic),
                selected.Generation, selected.Age, selected.ChildCount,
                (_config.Size.Enabled ? string.Format(ic, "  size {0:F2}", g.Size) : "")
                + (_config.Diet.Enabled ? string.Format(ic, "  diet {0:F2}", g.Diet) : "")
                + (_config.Species.Enabled ? string.Format(ic, "  tag {0:F3}  tolerance {1:F3}  hunger {2:F2}{3}",
                    g.Tag, g.Tolerance, g.Hunger, EvolutionSim.Sim.Rules.Species.IsStarving(_world, selected) ? " (STARVING: hunts own species)" : "") : "")));
            int patch = _world.PatchIndexOf(selected.Position);
            sb.AppendLine(string.Format(ic, "energy {0:F1}   patch {1}   target {2}",
                selected.Energy,
                patch >= 0 ? patch.ToString(ic) : "outside",
                selected.Fight is { } fight
                    ? string.Format(ic, "{0} #{1}{2} ({3} ticks, {4} exchanges)",
                        fight.Kind == FightKind.Attack ? (fight.Owner == selected ? "ATTACKING" : "ATTACKED BY") : "FIGHTING",
                        fight.Opponent(selected).Id,
                        fight.Kind == FightKind.Attack ? "" : fight.Owner == selected ? " as owner" : " as intruder",
                        _world.Tick - fight.StartTick, fight.Exchanges)
                : selected.IsFleeing(_world.Tick) ? string.Format(ic, "FLEEING ({0} ticks)", selected.FleeEndTick - _world.Tick)
                : selected.TargetMateId >= 0 ? "SEEKING MATE #" + selected.TargetMateId
                : selected.TargetPreyId >= 0 ? "HUNTING #" + selected.TargetPreyId
                : selected.IsRetreating(_world.Tick) ? string.Format(ic, "retreating ({0} ticks)", selected.RetreatEndTick - _world.Tick)
                : selected.IsDigesting(_world.Tick) ? string.Format(ic, "digesting ({0} ticks)", selected.DigestEndTick - _world.Tick)
                : selected.TargetFoodId >= 0 ? "food #" + selected.TargetFoodId : "wandering")
                + (selected.ReadySinceTick >= 0 ? string.Format(ic, "   ready to mate ({0} ticks waiting)", _world.Tick - selected.ReadySinceTick) : ""));
            if (Physical)
            {
                var w = g.Hold;
                sb.AppendLine(string.Format(ic, "sensing {0:F1}  speed {1:F2}  P(hold) {2:F3}  aggr {3:F3}",
                    g.SensingRadius, g.Speed, Behaviour.FightTendency(_config, g), g.Aggression));
                sb.AppendLine(string.Format(ic, "weights: bias {0}  own {1}  opp {2}  owner {3}  duration {4}",
                    TextFormat.Signed(w.Bias), TextFormat.Signed(w.OwnEnergy), TextFormat.Signed(w.OpponentEnergy), TextFormat.Signed(w.Owner), TextFormat.Signed(w.Duration)));
            }
            else
            {
                sb.AppendLine(string.Format(ic, "sensing {0:F1}  speed {1:F2}  hawk {2:F3}  aggr {3:F3}",
                    g.SensingRadius, g.Speed, g.Hawkishness, g.Aggression));
            }
            if (Predation)
            {
                var c = g.Combat;
                sb.AppendLine(string.Format(ic, "P(fight back) {0:F3}   combat weights: bias {1}  own {2}  opp {3}  attacker {4}  duration {5}",
                    Behaviour.CombatTendency(g), TextFormat.Signed(c.Bias), TextFormat.Signed(c.OwnEnergy),
                    TextFormat.Signed(c.OpponentEnergy), TextFormat.Signed(c.Owner), TextFormat.Signed(c.Duration)));
            }
        }

        if (_showHelp)
        {
            sb.AppendLine();
            sb.AppendLine("Space pause   .  step   +/- speed   R reset   N next seed");
            sb.AppendLine("Click select   Esc deselect   V sensing   P patches   G graph   K combat");
            sb.AppendLine("Wheel zoom   Right/middle drag or WASD pan   F fit   F11 fullscreen   H hide help   O hide all overlays"
                + (_config.Species.Enabled ? "   C colour by species/fight" : ""));
            if (ColoringBySpecies)
                sb.AppendLine("Colour: species tag (similar colour = similar tag; hunters spare tags within their tolerance unless starving)");
            sb.AppendLine(ColoringBySpecies
                ? "Pulsing orange ring: food fight in progress.  Rings when it ends: orange someone died, yellow one left, cyan both left"
                : Physical
                ? "Colour: blue = tends to leave, red = tends to hold.  Pulsing orange ring: food fight in progress.\nRings when it ends: orange someone died, yellow one left, cyan both left"
                : "Colour: blue = dove, red = hawk.  Rings: contests (orange HH, yellow HD, cyan DD)");
            if (_config.Sex.Enabled)
                sb.AppendLine("Pink line = ready to mate, heading for a ready, compatible mate");
            if (!_showAttacks)
                sb.AppendLine("Combat visuals hidden (K to show)");
            else
            {
                if (Predation)
                    sb.AppendLine($"Red line = hunter attacking/chasing its prey.  Red outline = aggression >= {HunterOutlineThreshold:0.0}.  Flash + red rim = took damage");
                else
                    sb.AppendLine("Flash + red rim = took damage");
                sb.AppendLine(Predation
                    ? "X = death: red eaten by hunter, red + ring hunter killed by prey, orange food fight, grey starved"
                    : "X = death: orange food fight, grey starved");
            }
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- input / camera

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                HandleKey(key.Keycode);
                break;
            case InputEventMouseButton { Pressed: true } button:
                GetViewport().GuiReleaseFocus(); // clicking the arena leaves any setup text field
                if (button.ButtonIndex == MouseButton.WheelUp) ZoomAtMouse(1.15f);
                else if (button.ButtonIndex == MouseButton.WheelDown) ZoomAtMouse(1 / 1.15f);
                else if (button.ButtonIndex == MouseButton.Left) SelectAt(ScreenToWorld(button.Position));
                break;
            case InputEventMouseMotion motion
                when (motion.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0:
                _camera.Position -= motion.Relative / _camera.Zoom;
                break;
        }
    }

    private void HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Space: _paused = !_paused; break;
            case Key.Period:
                if (!_world.IsExtinct) StepOnce();
                _paused = true;
                break;
            case Key.Equal or Key.KpAdd: _speedIndex = Math.Min(_speedIndex + 1, SpeedLevels.Length - 1); break;
            case Key.Minus or Key.KpSubtract: _speedIndex = Math.Max(_speedIndex - 1, 0); break;
            case Key.R: ResetWorld(_seed); break;
            case Key.N: ResetWorld(_seed + 1); break;
            case Key.V: _showSensing = !_showSensing; break;
            case Key.P: _showPatches = !_showPatches; break;
            case Key.K: _showAttacks = !_showAttacks; break; // A is taken by WASD panning
            case Key.G:
                _showGraph = !_showGraph;
                ApplyOverlayVisibility();
                break;
            case Key.H: _showHelp = !_showHelp; break;
            case Key.C: _colorBySpecies = !_colorBySpecies; break;
            case Key.O:
                _hideOverlay = !_hideOverlay;
                ApplyOverlayVisibility();
                break;
            case Key.F: FitCamera(); break;
            case Key.F11: ToggleFullscreen(); break;
            case Key.Escape: _selectedId = -1; break;
        }
    }

    /// <summary>
    /// O hides every screen overlay (HUD text, graph, setup panel) for a clean view of the arena.
    /// G's own graph toggle is remembered, so showing the overlay again restores the graph as it was.
    /// </summary>
    private void ApplyOverlayVisibility()
    {
        _hud.Visible = !_hideOverlay;
        _setup.Visible = !_hideOverlay;
        _graph.Visible = !_hideOverlay && _showGraph;
        if (_hideOverlay) GetViewport().GuiReleaseFocus(); // a hidden text field must not keep the keyboard
    }

    private void PanWithKeyboard(double delta)
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return; // typing in the setup panel
        var dir = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Y -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Y += 1;
        if (dir != Vector2.Zero)
            _camera.Position += dir * (float)(700 * delta) / _camera.Zoom.X;
    }

    private Vector2 ScreenToWorld(Vector2 screen)
    {
        var viewport = GetViewportRect().Size;
        return _camera.Position + (screen - viewport / 2) / _camera.Zoom.X;
    }

    private void ZoomAtMouse(float factor)
    {
        var mouse = GetViewport().GetMousePosition();
        var viewport = GetViewportRect().Size;
        var worldUnderMouse = ScreenToWorld(mouse);
        float zoom = Mathf.Clamp(_camera.Zoom.X * factor, 0.1f, 40f);
        _camera.Zoom = new Vector2(zoom, zoom);
        _camera.Position = worldUnderMouse - (mouse - viewport / 2) / zoom;
    }

    /// <summary>
    /// The viewport is the real window size (no stretch), so maximizing or going fullscreen shows the
    /// arena at a higher resolution instead of enlarging a fixed 1600x900 picture. When the window size
    /// changes, scale the zoom by the same factor so the view keeps covering the same part of the world.
    /// </summary>
    private void KeepViewOnResize(Vector2 viewport)
    {
        if (viewport == _lastViewportSize || viewport.X < 1 || viewport.Y < 1) return;
        if (_lastViewportSize.X >= 1 && _lastViewportSize.Y >= 1)
        {
            float factor = Math.Min(viewport.X / _lastViewportSize.X, viewport.Y / _lastViewportSize.Y);
            float zoom = Mathf.Clamp(_camera.Zoom.X * factor, 0.1f, 40f);
            _camera.Zoom = new Vector2(zoom, zoom);
        }
        _lastViewportSize = viewport;
    }

    private static void ToggleFullscreen()
    {
        bool full = DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;
        DisplayServer.WindowSetMode(full ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);
    }

    private void FitCamera()
    {
        var viewport = GetViewportRect().Size;
        float width = (float)_config.World.Width;
        float height = (float)_config.World.Height;
        float zoom = Math.Min(viewport.X / width, viewport.Y / height) * 0.95f;
        _camera.Zoom = new Vector2(zoom, zoom);
        _camera.Position = new Vector2(width / 2, height / 2);
    }

    private void SelectAt(Vector2 worldPos)
    {
        var point = new Vec2(worldPos.X, worldPos.Y);
        double radius = Math.Max(_config.Organism.BodyRadius * 2, 12 / _camera.Zoom.X);
        var nearest = _world.NearestOrganism(point, radius, _ => true);
        _selectedId = nearest?.Id ?? -1;
    }
}
