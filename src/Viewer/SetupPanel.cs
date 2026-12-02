using System;
using System.Collections.Generic;
using Godot;

namespace EvolutionSim.Viewer;

/// <summary>
/// Start-of-run settings: which config to simulate, initial population and food patch count. Pure UI; the viewer
/// loads the chosen config when ConfigSelected fires, applies the numbers and rebuilds the world when Applied
/// fires, and calls SetDefaults so the number boxes show the loaded config's values.
/// </summary>
public partial class SetupPanel : PanelContainer
{
    /// <summary>Raised with (initialPopulation, patchCount) when the user asks to restart with new values.</summary>
    public event Action<int, int>? Applied;

    /// <summary>Raised with the chosen config's name (as given to Configure) when a different one is picked.</summary>
    public event Action<string>? ConfigSelected;

    private OptionButton _configs = null!;
    private SpinBox _population = null!;
    private SpinBox _patches = null!;
    private int _defaultPopulation;
    private int _defaultPatches;

    /// <param name="configNames">Configs to offer in the dropdown, in display order.</param>
    /// <param name="selected">The config currently loaded (must be one of configNames to be shown selected).</param>
    /// <param name="maxPopulation">Upper bound for the population box (config's maxPopulation).</param>
    public void Configure(IReadOnlyList<string> configNames, string selected, int population, int patches, int maxPopulation)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        AddChild(box);

        var title = new Label { Text = "Start setup (O hides all overlays)" };
        title.AddThemeFontSizeOverride("font_size", 13);
        box.AddChild(title);

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 10);
        box.AddChild(grid);

        grid.AddChild(new Label { Text = "Config" });
        // No keyboard focus: a focused button would swallow Space (pause) and Enter.
        _configs = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(110, 0) };
        foreach (var name in configNames)
            _configs.AddItem(name);
        _configs.Selected = IndexOf(configNames, selected);
        _configs.ItemSelected += index => ConfigSelected?.Invoke(_configs.GetItemText((int)index));
        grid.AddChild(_configs);

        _population = AddRow(grid, "Organisms", population, maxPopulation);
        _patches = AddRow(grid, "Food patches", patches, 1000);
        SetDefaults(population, patches, maxPopulation);

        var hint = new Label { Text = "Picking a config restarts with it.\n0 patches = food spawns anywhere" };
        hint.AddThemeFontSizeOverride("font_size", 11);
        hint.AddThemeColorOverride("font_color", new Color(1, 1, 1, 0.6f));
        box.AddChild(hint);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 6);
        box.AddChild(buttons);

        var apply = new Button { Text = "Apply & restart", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        apply.Pressed += Apply;
        buttons.AddChild(apply);

        var defaults = new Button { Text = "Defaults", FocusMode = FocusModeEnum.None };
        defaults.Pressed += () =>
        {
            _population.Value = _defaultPopulation;
            _patches.Value = _defaultPatches;
        };
        buttons.AddChild(defaults);
    }

    /// <summary>Show a newly loaded config's values in the number boxes, and use them for the Defaults button.</summary>
    public void SetDefaults(int population, int patches, int maxPopulation)
    {
        _defaultPopulation = population;
        _defaultPatches = patches;
        _population.MaxValue = maxPopulation; // before Value, so a larger default is not clamped to the old cap
        _population.Value = population;
        _patches.Value = patches;
    }

    /// <summary>Select a config in the dropdown without raising ConfigSelected (e.g. to undo a failed switch).</summary>
    public void SelectConfig(string name)
    {
        for (int i = 0; i < _configs.ItemCount; i++)
            if (_configs.GetItemText(i) == name) _configs.Selected = i;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
            if (names[i] == name) return i;
        return -1;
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
