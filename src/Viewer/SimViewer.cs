using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EvolutionSim.Sim.Config;
using EvolutionSim.Sim.Core;
using EvolutionSim.Sim.Logging;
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
    private Label _hud = null!;
    private HudGraph _graph = null!;

    private int _speedIndex = 4; // 60 ticks/s
    private double _tickAccumulator;
    private bool _paused;
    private bool _showSensing;
    private bool _showPatches = true;
    private bool _showHelp = true;
    private int _selectedId = -1;
    private string _configStatus = "";

    private readonly List<ContestRecord> _flashes = new();

    public override void _Ready()
    {
        _config = LoadConfig();
        _seed = _config.Seed;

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

        ResetWorld(_seed);
        FitCamera();
    }

    private SimConfig LoadConfig()
    {
        string path = ProjectSettings.GlobalizePath(ConfigPath);
        if (!File.Exists(path))
        {
            _configStatus = $"config not found, using defaults ({ConfigPath})";
            GD.PushWarning($"SimViewer: {path} not found, using default SimConfig.");
            return new SimConfig();
        }

        try
        {
            var config = SimConfig.LoadFromFile(path);
            config.Validate();
            _configStatus = Path.GetFileName(path);
            return config;
        }
        catch (Exception e)
        {
            _configStatus = "CONFIG ERROR, using defaults (see Output)";
            GD.PushError($"SimViewer: failed to load {path}: {e.Message}");
            return new SimConfig();
        }
    }

    private void ResetWorld(int seed)
    {
        _seed = seed;
        _config.Seed = seed;
        _world = new World(_config);
        _flashes.Clear();
        _selectedId = -1;
        _tickAccumulator = 0;
        _graph.Configure(Physical ? double.NaN : EssPrediction(), Physical ? "hold" : "hawk");
        _graph.AddSample(_world.Population, PopulationSummary.Compute(_world).FightTendency.Mean);
        QueueRedraw();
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

        PanWithKeyboard(delta);
        var viewport = GetViewportRect().Size;
        _graph.Position = new Vector2(12, viewport.Y - _graph.Size.Y - 12);
        _hud.Text = BuildHudText();
        QueueRedraw();
    }

    private void StepOnce()
    {
        _world.Step();
        _flashes.AddRange(_world.ContestsThisTick);
        _flashes.RemoveAll(f => _world.Tick - f.Tick > FlashTicks);
        if (_world.Tick % GraphSampleInterval == 0 || _world.IsExtinct)
            _graph.AddSample(_world.Population, PopulationSummary.Compute(_world).FightTendency.Mean);
    }

    private static readonly Color AttackColor = new(1, 0.2f, 1);

    private bool Physical => _config.Contest.Mode == ContestMode.Physical;
    private bool Predation => _config.Aggression.Enabled;

    private double EssPrediction() =>
        _config.Contest.FightCost > 0 ? Math.Min(1.0, _config.Food.Value / _config.Contest.FightCost) : 1.0;

    // ---------------------------------------------------------------- drawing

    public override void _Draw()
    {
        var cfg = _world.Config;
        float width = (float)cfg.World.Width;
        float height = (float)cfg.World.Height;
        float bodyRadius = (float)cfg.Organism.BodyRadius;
        float foodRadius = (float)cfg.Food.Radius;

        DrawRect(new Rect2(0, 0, width, height), ArenaColor);
        DrawRect(new Rect2(0, 0, width, height), BorderColor, false, 2f);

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
        foreach (var organism in _world.Organisms)
        {
            var pos = ToV(organism.Position);
            var color = DoveColor.Lerp(HawkColor, (float)Behaviour.FightTendency(_config, organism.Genome));
            if (_showSensing)
                DrawArc(pos, (float)organism.Genome.SensingRadius, 0, Mathf.Tau, 48, new Color(color, 0.18f));
            DrawCircle(pos, bodyRadius, color);
            if (Predation && organism.Genome.Aggression > 0.02)
            {
                // Hunters: magenta outline, thicker and more opaque the more aggressive the genome.
                float a = (float)organism.Genome.Aggression;
                DrawArc(pos, bodyRadius + 1.5f, 0, Mathf.Tau, 20, new Color(AttackColor, 0.35f + 0.65f * a), 1f + 2.5f * a);
            }
            var heading = new Vector2(Mathf.Cos((float)organism.Heading), Mathf.Sin((float)organism.Heading));
            DrawLine(pos, pos + heading * bodyRadius * 1.6f, new Color(1, 1, 1, 0.7f), 1f);
            if (organism.Id == _selectedId) selected = organism;
        }

        // Fights in progress: a pulsing ring, red on a contested food, magenta around an attack.
        foreach (var fight in _world.Fights)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(_world.Tick * 0.8f);
            bool attack = fight.Kind == FightKind.Attack;
            var ringColor = attack ? AttackColor : new Color(1, 0.25f, 0.2f);
            DrawArc(ToV(fight.Position), bodyRadius * 2.2f, 0, Mathf.Tau, 24, new Color(ringColor, 0.5f + 0.5f * pulse), 2f);
            if (attack)
            {
                // Shortest wrapped path from attacker to defender.
                var delta = _world.Space.Delta(fight.Owner.Position, fight.Intruder.Position);
                var from = ToV(fight.Owner.Position);
                DrawLine(from, from + new Vector2((float)delta.X, (float)delta.Y), new Color(AttackColor, 0.8f), 1.5f);
            }
        }

        foreach (var flash in _flashes)
        {
            float age = (_world.Tick - flash.Tick) / (float)FlashTicks;
            bool hawkHawk = flash.AEscalated && flash.BEscalated;
            var color = flash.Kind == ContestKind.Attack ? AttackColor
                : hawkHawk ? new Color(1, 0.25f, 0.2f)
                : flash.AEscalated || flash.BEscalated ? new Color(1, 0.65f, 0.2f)
                : new Color(0.5f, 0.85f, 1);
            DrawArc(ToV(flash.Position), bodyRadius * (1.5f + 2.5f * age), 0, Mathf.Tau, 24,
                new Color(color, 1 - age), 1.5f);
        }

        if (selected != null)
            DrawSelected(selected, bodyRadius);
        else
            _selectedId = -1;
    }

    private void DrawSelected(Organism organism, float bodyRadius)
    {
        var pos = ToV(organism.Position);
        DrawArc(pos, bodyRadius + 4, 0, Mathf.Tau, 32, SelectColor, 2f);
        DrawArc(pos, (float)organism.Genome.SensingRadius, 0, Mathf.Tau, 64, new Color(SelectColor, 0.5f), 1f);
        DrawArc(pos, (float)_world.Config.EatDistance, 0, Mathf.Tau, 24, new Color(SelectColor, 0.8f), 1f);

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
        sb.AppendLine(string.Format(ic, "speed {0:F2} ± {1:F2}   sensing {2:F1} ± {3:F1}",
            p.Speed.Mean, p.Speed.StdDev, p.Sensing.Mean, p.Sensing.StdDev));
        if (Predation)
        {
            sb.AppendLine(string.Format(ic, "predation ON   aggression {0:F3} ± {1:F3}   hunting now {2}   P(fight back) {3:F3} ± {4:F3}",
                p.Aggression.Mean, p.Aggression.StdDev, p.Hunters, p.CombatTendency.Mean, p.CombatTendency.StdDev));
            sb.AppendLine(string.Format(ic, "attacks {0}   prey eaten {1}   attacker eaten {2}   escaped {3}   abandoned {4}",
                s.Attacks, s.PredationKills, s.DefenderKills, s.Escapes, s.AttacksAbandoned));
        }
        sb.AppendLine(string.Format(ic, "births {0}   starved {1}   killed {2}   eaten {3}",
            s.Births, s.StarvationDeaths, s.KilledDeaths, s.FoodEaten));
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
            sb.AppendLine(string.Format(ic, "#{0}  parent #{1}  gen {2}  age {3}  children {4}",
                selected.Id, selected.ParentId, selected.Generation, selected.Age, selected.ChildCount));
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
                : selected.TargetPreyId >= 0 ? "HUNTING #" + selected.TargetPreyId
                : selected.IsRetreating(_world.Tick) ? string.Format(ic, "retreating ({0} ticks)", selected.RetreatEndTick - _world.Tick)
                : selected.IsDigesting(_world.Tick) ? string.Format(ic, "digesting ({0} ticks)", selected.DigestEndTick - _world.Tick)
                : selected.TargetFoodId >= 0 ? "food #" + selected.TargetFoodId : "wandering"));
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
            sb.AppendLine("Click select   Esc deselect   V sensing   P patches   G graph");
            sb.AppendLine("Wheel zoom   Right/middle drag or WASD pan   F fit   H hide help");
            sb.AppendLine(Physical
                ? "Colour: blue = tends to leave, red = tends to hold.  Pulsing ring: fight in progress.\nRings when it ends: red someone died, orange one left, cyan both left"
                : "Colour: blue = dove, red = hawk.  Rings: contests (red HH, orange HD, cyan DD)");
            if (Predation)
                sb.AppendLine("Magenta outline = aggressive genome (thicker = more).  Magenta ring and line = attack in progress");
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
            case Key.G: _graph.Visible = !_graph.Visible; break;
            case Key.H: _showHelp = !_showHelp; break;
            case Key.F: FitCamera(); break;
            case Key.Escape: _selectedId = -1; break;
        }
    }

    private void PanWithKeyboard(double delta)
    {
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
