using System;
using System.Collections.Generic;
using Godot;

namespace EvolutionSim.Viewer;

/// <summary>
/// Small rolling plot of population (green) and mean fight tendency (orange): hawkishness with the V/C line
/// in matrix mode, P(hold) with no prediction line in physical mode.
/// </summary>
public partial class HudGraph : Control
{
    private const int MaxSamples = 500;

    private static readonly Color Background = new(0, 0, 0, 0.6f);
    private static readonly Color PopulationColor = new(0.4f, 0.9f, 0.4f);
    private static readonly Color HawkColor = new(1.0f, 0.6f, 0.2f);
    private static readonly Color EssColor = new(1.0f, 0.6f, 0.2f, 0.35f);

    private readonly List<float> _population = new();
    private readonly List<float> _hawkishness = new();
    private double _ess = 0.667;
    private string _label = "hawk";

    /// <param name="essPrediction">Theory line to draw, or NaN for none.</param>
    public void Configure(double essPrediction, string label)
    {
        _ess = essPrediction;
        _label = label;
        _population.Clear();
        _hawkishness.Clear();
        QueueRedraw();
    }

    public void AddSample(int population, double meanHawkishness)
    {
        _population.Add(population);
        _hawkishness.Add(double.IsNaN(meanHawkishness) ? 0f : (float)meanHawkishness);
        if (_population.Count > MaxSamples)
        {
            _population.RemoveAt(0);
            _hawkishness.RemoveAt(0);
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Background);

        const float pad = 6;
        var plot = new Rect2(pad, pad + 14, Size.X - 2 * pad, Size.Y - 2 * pad - 14);

        if (!double.IsNaN(_ess))
        {
            float essY = plot.End.Y - (float)_ess * plot.Size.Y;
            DrawLine(new Vector2(plot.Position.X, essY), new Vector2(plot.End.X, essY), EssColor, 1f);
        }

        float maxPop = 10;
        foreach (float p in _population) maxPop = Math.Max(maxPop, p);

        DrawSeries(_population, plot, maxPop, PopulationColor);
        DrawSeries(_hawkishness, plot, 1f, HawkColor);

        var font = ThemeDB.FallbackFont;
        string popNow = _population.Count > 0 ? _population[^1].ToString("0") : "-";
        string hawkNow = _hawkishness.Count > 0 ? _hawkishness[^1].ToString("0.000") : "-";
        DrawString(font, new Vector2(pad, pad + 10), $"pop {popNow} (max {maxPop:0})", HorizontalAlignment.Left, -1, 12, PopulationColor);
        string theory = double.IsNaN(_ess) ? "" : $" (V/C {_ess:0.000})";
        DrawString(font, new Vector2(Size.X / 2, pad + 10), $"{_label} {hawkNow}{theory}", HorizontalAlignment.Left, -1, 12, HawkColor);
    }

    private void DrawSeries(List<float> values, Rect2 plot, float max, Color color)
    {
        if (values.Count < 2) return;
        var points = new Vector2[values.Count];
        float dx = plot.Size.X / (MaxSamples - 1);
        for (int i = 0; i < values.Count; i++)
        {
            float x = plot.Position.X + i * dx;
            float y = plot.End.Y - Math.Clamp(values[i] / max, 0f, 1f) * plot.Size.Y;
            points[i] = new Vector2(x, y);
        }
        DrawPolyline(points, color, 1.5f);
    }
}
