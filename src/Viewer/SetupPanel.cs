using System;
using Godot;

namespace EvolutionSim.Viewer;

/// <summary>
/// Start-of-run settings: initial population and food patch count. Pure UI; the viewer applies the values
/// to its SimConfig and rebuilds the world when Applied fires. Defaults are the values the config loaded with.
/// </summary>
public partial class SetupPanel : PanelContainer
{
    /// <summary>Raised with (initialPopulation, patchCount) when the user asks to restart with new values.</summary>
    public event Action<int, int>? Applied;

    private SpinBox _population = null!;
    private SpinBox _patches = null!;
    private int _defaultPopulation;
    private int _defaultPatches;

    /// <param name="maxPopulation">Upper bound for the population box (config's maxPopulation).</param>
    public void Configure(int population, int patches, int maxPopulation)
    {
        _defaultPopulation = population;
        _defaultPatches = patches;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        AddChild(box);

        var title = new Label { Text = "Start setup (O hides all overlays)" };
        title.AddThemeFontSizeOverride("font_size", 13);
        box.AddChild(title);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 10);
        box.AddChild(grid);

        _population = AddRow(grid, "Organisms", population, maxPopulation);
        _patches = AddRow(grid, "Food patches", patches, 1000);

        var hint = new Label { Text = "0 patches = food spawns anywhere" };
        hint.AddThemeFontSizeOverride("font_size", 11);
        hint.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
        box.AddChild(hint);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 6);
        box.AddChild(buttons);

        var apply = new Button { Text = "Apply & restart", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        apply.Pressed += Apply;
        buttons.AddChild(apply);

        var defaults = new Button { Text = "Defaults" };
        defaults.Pressed += () =>
        {
            _population.Value = _defaultPopulation;
            _patches.Value = _defaultPatches;
        };
        buttons.AddChild(defaults);
    }

    private SpinBox AddRow(GridContainer grid, string label, int value, int max)
    {
        grid.AddChild(new Label { Text = label });
        var spin = new SpinBox
        {
            MinValue = 0,
            MaxValue = max,
            Step = 1,
            Rounded = true,
            Value = value,
            SelectAllOnFocus = true,
            CustomMinimumSize = new Vector2(110, 0),
        };
        // Enter in the text field restarts straight away.
        spin.GetLineEdit().TextSubmitted += _ => Apply();
        grid.AddChild(spin);
        return spin;
    }

    private void Apply()
    {
        // Commit anything typed but not yet confirmed with Enter.
        _population.Apply();
        _patches.Apply();
        GetViewport().GuiReleaseFocus(); // hand the keyboard back to the sim shortcuts
        Applied?.Invoke((int)_population.Value, (int)_patches.Value);
    }
}
