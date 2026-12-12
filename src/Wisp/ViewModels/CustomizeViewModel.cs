using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wisp.Data;
using Wisp.Engine;
using Wisp.Engine.Model;
using Wisp.Services;

namespace Wisp.ViewModels;

/// <summary>One tweakable parameter of a layer, generated from the family's <see cref="ParamDef"/>.</summary>
public sealed partial class ParamViewModel : ObservableObject
{
    public ParamDef Def { get; }
    private readonly LayerViewModel _layer;
    public ParamViewModel(ParamDef def, LayerViewModel layer) { Def = def; _layer = layer; }

    public string Label => Def.Label;
    public string Group => Def.Group;
    public string? Hint => Def.Hint;
    public double Min => Def.Min;
    public double Max => Def.Max;
    public double Step => Def.Step;
    public bool IsSlider => Def.Kind == ParamKind.Slider;
    public bool IsToggle => Def.Kind == ParamKind.Toggle;
    public bool IsChoice => Def.Kind == ParamKind.Choice;
    public string[] Choices => Def.Choices ?? Array.Empty<string>();

    public double Value
    {
        get => _layer.Model.Get(Def.Key);
        set
        {
            float v = (float)Math.Clamp(value, Def.Min, Def.Max);
            if (Def.Step > 0 && Def.Unit is "int" or "px" && Def.Step >= 1) v = MathF.Round(v / Def.Step) * Def.Step;
            if (MathF.Abs(v - _layer.Model.Get(Def.Key)) < 1e-6f) return;
            _layer.Model.Values[Def.Key] = v;
            NotifyAll();
            _layer.Changed();
        }
    }

    /// <summary>Text shown next to the slider; typing a number here sets the value precisely.</summary>
    public string Display
    {
        get => Def.Format((float)Value);
        set
        {
            var s = new string((value ?? "").Where(ch => char.IsDigit(ch) || ch is '.' or '-' or ',').ToArray()).Replace(',', '.');
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) { OnPropertyChanged(); return; }
            Value = Def.Unit == "%" ? d / 100.0 : d;
            _layer.Owner.CommitSoon();
        }
    }

    public bool On { get => Value >= 0.5; set { Value = value ? 1 : 0; _layer.Owner.CommitSoon(); } }
    public int Choice { get => (int)Math.Round(Value); set { Value = value; _layer.Owner.CommitSoon(); } }
    public bool IsDefault => Math.Abs(Value - Def.Default) < 1e-4;

    [RelayCommand]
    private void Reset() { Value = Def.Default; _layer.Owner.CommitSoon(); }

    public void NotifyAll()
    {
        OnPropertyChanged(nameof(Value)); OnPropertyChanged(nameof(Display)); OnPropertyChanged(nameof(On));
        OnPropertyChanged(nameof(Choice)); OnPropertyChanged(nameof(IsDefault));
    }
}

/// <summary>A layer in the editor. Wraps a private working copy of the layer's config.</summary>
public sealed partial class LayerViewModel : ObservableObject
{
    public LayerConfig Model { get; }
    public CustomizeViewModel Owner { get; }
    public EffectInfo Info { get; }
    public ObservableCollection<ParamViewModel> Params { get; } = new();
    public ICollectionView GroupedParams { get; }

    public LayerViewModel(LayerConfig model, CustomizeViewModel owner)
    {
        Model = model;
        Owner = owner;
        Info = EffectCatalog.Get(model.Family);
        foreach (var d in Info.Params.Where(p => p.Key != "glow" || true)) Params.Add(new ParamViewModel(d, this));
        GroupedParams = new ListCollectionView(Params);
        GroupedParams.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ParamViewModel.Group)));
    }

    public string Name => Info.Name;
    public string Description => Info.Description;
    public Gradient PaletteSwatch => Model.Palette;

    public bool Enabled
    {
        get => Model.Enabled;
        set { if (Model.Enabled == value) return; Model.Enabled = value; OnPropertyChanged(); Changed(); Owner.CommitSoon(); }
    }

    /// <summary>Layer opacity in percent.</summary>
    public double Opacity
    {
        get => Math.Round(Model.Opacity * 100);
        set { Model.Opacity = (float)Math.Clamp(value / 100.0, 0, 1); OnPropertyChanged(); OnPropertyChanged(nameof(OpacityText)); Changed(); }
    }
    public string OpacityText => $"{Opacity:0}%";

    public LayerBlend Blend
    {
        get => Model.Blend;
        set { if (Model.Blend == value) return; Model.Blend = value; OnPropertyChanged(); Changed(); Owner.CommitSoon(); }
    }

    public Gradient Palette
    {
        get => Model.Palette;
        set { Model.Palette = value; OnPropertyChanged(); OnPropertyChanged(nameof(PaletteSwatch)); Changed(); }
    }

    public void Changed() => Owner.OnLayerEdited(this);

    public void ApplyPalette(Gradient g) { Palette = g.Clone(); Owner.CommitSoon(); }

    public void ResetToDefaults()
    {
        var def = Info.CreateLayer();
        foreach (var p in Info.Params) Model.Values[p.Key] = def.Values[p.Key];
        Model.Palette = PresetLibrary.Signature(Model.Family).Composition.Layers[0].Palette.Clone();
        Model.Blend = Info.DefaultBlend;
        Model.Opacity = 1;
        foreach (var p in Params) p.NotifyAll();
        OnPropertyChanged(string.Empty);
        Changed();
    }
}

/// <summary>A curated palette offered as a one-click starting point in the editor.</summary>
public sealed record PaletteChoice(string Name, Gradient Gradient);

public sealed partial class CustomizeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public AppState App => AppState.Current;

    /// <summary>Layers in visual order: the first item is drawn on top.</summary>
    public ObservableCollection<LayerViewModel> Layers { get; } = new();
    [ObservableProperty] private LayerViewModel? _selected;
    [ObservableProperty] private CompositionConfig _previewComposition;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;

    private readonly List<CompositionConfig> _undo = new();
    private readonly List<CompositionConfig> _redo = new();
    private CompositionConfig _baseline;
    private readonly DispatcherTimer _commitTimer;
    private bool _loading;

    public IReadOnlyList<EffectInfo> Families { get; } = EffectCatalog.Categories.SelectMany(c => EffectCatalog.All.Where(i => i.Category == c)).ToList();

    public IReadOnlyList<PaletteChoice> Palettes { get; } = new List<PaletteChoice>
    {
        new("Violet", new Gradient((0, "#F0E4FF"), (0.5f, "#A35CFF"), (1, "#5B2BFF"))),
        new("Arctic", new Gradient((0, "#FFFFFF"), (0.5f, "#5CE1FF"), (1, "#2E7BFF"))),
        new("Sunset", new Gradient((0, "#FFE3A8"), (0.4f, "#FF7A59"), (1, "#FF2E88"))),
        new("Ember", new Gradient((0, "#FFF7D6"), (0.3f, "#FFC53D"), (0.65f, "#FF5A1F"), (1, "#7A1010"))),
        new("Toxic", new Gradient((0, "#F4FFC2"), (0.5f, "#7CFF4D"), (1, "#00B37A"))),
        new("Rose", new Gradient((0, "#FFE1EC"), (0.5f, "#FF7AAE"), (1, "#C2185B"))),
        new("Gold", new Gradient((0, "#FFF3C4"), (0.5f, "#F2B33D"), (1, "#8A5A12"))),
        new("Mono", new Gradient((0, "#FFFFFF"), (1, "#8A8F99"))),
        new("Spectrum", new Gradient((0, "#FF3B3B"), (0.2f, "#FFB01C"), (0.4f, "#E5FF3B"), (0.6f, "#2BFF88"), (0.8f, "#2B9BFF"), (1, "#B03BFF"))),
        new("Pastel", new Gradient((0, "#FFB3BA"), (0.33f, "#FFFFBA"), (0.66f, "#BAE1FF"), (1, "#D7BAFF"))),
    };

    public CustomizeViewModel(MainViewModel main)
    {
        _main = main;
        _previewComposition = App.Composition;
        _baseline = App.Composition.Clone();
        _commitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _commitTimer.Tick += (_, _) => { _commitTimer.Stop(); Snapshot(); };
        Load(App.Composition, keepSelection: false);
        App.CompositionChanged += src =>
        {
            if (src == this) return;
            if (src == App) { PreviewComposition = App.Composition; return; } // option change only
            Load(App.Composition, keepSelection: false);
            ResetHistory();
        };
        App.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppState.ActivePreset) or nameof(AppState.HasUnsavedChanges))
            {
                OnPropertyChanged(nameof(CanUpdatePreset)); OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Subtitle));
            }
        };
    }

    public string Title => App.ActivePreset?.Name ?? "Custom composition";
    public string Subtitle => App.ActivePreset == null ? "Not saved as a preset yet"
        : App.HasUnsavedChanges ? (App.ActivePreset.IsBuiltIn ? "Edited · save as a new preset to keep it" : "Edited · unsaved changes")
        : App.ActivePreset.IsBuiltIn ? "Built-in preset" : "Your preset";
    public bool CanUpdatePreset => App.ActivePreset is { IsBuiltIn: false } && App.HasUnsavedChanges;
    public bool CanAddLayer => Layers.Count < EffectScene.MaxLayers;
    public string LayerCountText => $"{Layers.Count} of {EffectScene.MaxLayers} layers";

    public System.Windows.Media.Color Surface =>
        App.Settings.PreviewBackground == PreviewSurface.Light ? System.Windows.Media.Color.FromRgb(0xEC, 0xEA, 0xE4) : System.Windows.Media.Color.FromRgb(0x10, 0x11, 0x14);

    public PreviewSurface PreviewBackground
    {
        get => App.Settings.PreviewBackground;
        set { App.Settings.PreviewBackground = value; App.SettingsService.Save(); OnPropertyChanged(); OnPropertyChanged(nameof(Surface)); }
    }

    private void Load(CompositionConfig comp, bool keepSelection)
    {
        _loading = true;
        int selIndex = Selected != null ? Layers.IndexOf(Selected) : 0;
        Layers.Clear();
        foreach (var l in comp.Layers.AsEnumerable().Reverse()) Layers.Add(new LayerViewModel(l.Clone(), this));
        Selected = Layers.Count == 0 ? null : Layers[Math.Clamp(keepSelection ? selIndex : 0, 0, Layers.Count - 1)];
        PreviewComposition = comp;
        _loading = false;
        OnPropertyChanged(nameof(CanAddLayer)); OnPropertyChanged(nameof(LayerCountText));
    }

    private CompositionConfig Build() => new() { Layers = Layers.Reverse().Select(l => l.Model.Clone()).ToList() };

    /// <summary>Called on every edit (including mid-drag): updates the desktop and previews immediately.</summary>
    public void OnLayerEdited(LayerViewModel layer)
    {
        if (_loading) return;
        var comp = Build();
        PreviewComposition = comp;
        App.SetComposition(comp, this);
        CommitSoon();
    }

    /// <summary>Schedules an undo snapshot once the user pauses editing.</summary>
    public void CommitSoon() { _commitTimer.Stop(); _commitTimer.Start(); }

    private void Snapshot()
    {
        var now = Build();
        if (Same(now, _baseline)) return;
        _undo.Add(_baseline);
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
        _baseline = now;
        UpdateHistoryFlags();
    }

    private static bool Same(CompositionConfig a, CompositionConfig b) =>
        System.Text.Json.JsonSerializer.Serialize(a) == System.Text.Json.JsonSerializer.Serialize(b);

    private void ResetHistory()
    {
        _undo.Clear(); _redo.Clear();
        _baseline = App.Composition.Clone();
        UpdateHistoryFlags();
    }

    private void UpdateHistoryFlags() { CanUndo = _undo.Count > 0; CanRedo = _redo.Count > 0; }

    private void Restore(CompositionConfig comp)
    {
        Load(comp, keepSelection: true);
        App.SetComposition(comp.Clone(), this);
    }

    [RelayCommand]
    private void Undo()
    {
        _commitTimer.Stop(); Snapshot();
        if (_undo.Count == 0) return;
        _redo.Add(_baseline);
        _baseline = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Restore(_baseline.Clone());
        UpdateHistoryFlags();
    }

    [RelayCommand]
    private void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(_baseline);
        _baseline = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        Restore(_baseline.Clone());
        UpdateHistoryFlags();
    }

    // ---------- layer operations ----------
    private void StructureChanged(LayerViewModel? select)
    {
        if (select != null) Selected = select;
        OnPropertyChanged(nameof(CanAddLayer)); OnPropertyChanged(nameof(LayerCountText));
        OnLayerEdited(Selected!);
        _commitTimer.Stop(); Snapshot();
    }

    [RelayCommand]
    private void AddLayer(EffectInfo info)
    {
        if (!CanAddLayer) { DialogService.Instance.ShowToast($"A composition can hold up to {EffectScene.MaxLayers} layers"); return; }
        var layer = PresetLibrary.Signature(info.Family).Composition.Layers[0].Clone();
        layer.Id = Guid.NewGuid();
        var vm = new LayerViewModel(layer, this);
        Layers.Insert(0, vm);
        StructureChanged(vm);
    }

    [RelayCommand]
    private void RemoveLayer(LayerViewModel layer)
    {
        if (Layers.Count <= 1) { DialogService.Instance.ShowToast("A composition needs at least one layer"); return; }
        int i = Layers.IndexOf(layer);
        Layers.Remove(layer);
        StructureChanged(Layers[Math.Clamp(i, 0, Layers.Count - 1)]);
    }

    [RelayCommand]
    private void DuplicateLayer(LayerViewModel layer)
    {
        if (!CanAddLayer) { DialogService.Instance.ShowToast($"A composition can hold up to {EffectScene.MaxLayers} layers"); return; }
        var copy = layer.Model.Clone();
        copy.Id = Guid.NewGuid();
        var vm = new LayerViewModel(copy, this);
        Layers.Insert(Layers.IndexOf(layer), vm);
        StructureChanged(vm);
    }

    [RelayCommand]
    private void MoveUp(LayerViewModel layer)
    {
        int i = Layers.IndexOf(layer);
        if (i <= 0) return;
        Layers.Move(i, i - 1);
        StructureChanged(layer);
    }

    [RelayCommand]
    private void MoveDown(LayerViewModel layer)
    {
        int i = Layers.IndexOf(layer);
        if (i < 0 || i >= Layers.Count - 1) return;
        Layers.Move(i, i + 1);
        StructureChanged(layer);
    }

    [RelayCommand]
    private void ToggleLayer(LayerViewModel layer) => layer.Enabled = !layer.Enabled;

    [RelayCommand]
    private void ResetLayer()
    {
        if (Selected == null) return;
        Selected.ResetToDefaults();
        _commitTimer.Stop(); Snapshot();
    }

    [RelayCommand]
    private void UsePalette(PaletteChoice choice) => Selected?.ApplyPalette(choice.Gradient);

    // ---------- saving ----------
    [RelayCommand]
    private async Task SaveAsNew()
    {
        string suggestion = App.ActivePreset != null ? App.Presets.UniqueName(App.ActivePreset.Name + (App.ActivePreset.IsBuiltIn ? " remix" : " copy"))
            : App.Presets.UniqueName(string.Join(" + ", Layers.Reverse().Select(l => l.Name).Distinct()));
        var name = await DialogService.Instance.Prompt("Save as new preset", "Give this look a name. It will appear under Presets → Yours.", suggestion);
        if (name == null) return;
        var preset = App.Presets.Add(name, Build(), DescribeLayers());
        App.MarkSaved(preset);
        // the stored preset has fresh layer ids; adopt them so particles carry on seamlessly
        App.SetComposition(preset.Composition.Clone(), null, markDirty: false);
        DialogService.Instance.ShowToast($"Saved “{preset.Name}”");
    }

    [RelayCommand]
    private void UpdatePreset()
    {
        if (App.ActivePreset is not { IsBuiltIn: false } p) return;
        App.Presets.Update(p, Build());
        App.MarkSaved(p);
        DialogService.Instance.ShowToast($"Updated “{p.Name}”");
    }

    [RelayCommand]
    private async Task Revert()
    {
        if (App.ActivePreset == null || !App.HasUnsavedChanges) return;
        if (!await DialogService.Instance.Confirm("Discard changes?", $"Return to “{App.ActivePreset.Name}” as it was saved.", "Discard")) return;
        App.RevertToPreset();
    }

    private string DescribeLayers() => "Custom: " + string.Join(" + ", Layers.Reverse().Select(l => l.Name));
}
