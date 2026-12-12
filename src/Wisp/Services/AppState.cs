using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Wisp.Data;
using Wisp.Engine.Model;
using Wisp.Engine.Overlay;

namespace Wisp.Services;

/// <summary>
/// The single source of truth for what is running: the active composition (with any unsaved
/// edits), whether trails are on, favourites, recents and live engine statistics.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    public static AppState Current { get; private set; } = null!;

    public SettingsService SettingsService { get; }
    public AppSettings Settings => SettingsService.Settings;
    public PresetStore Presets { get; }
    public TrailEngine Engine { get; }

    /// <summary>The working composition. Replace it (never mutate it) via <see cref="SetComposition"/>.</summary>
    public CompositionConfig Composition { get; private set; }

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private Preset? _activePreset;
    [ObservableProperty] private bool _hasUnsavedChanges;
    [ObservableProperty] private EngineStats _stats;
    [ObservableProperty] private string? _engineError;

    public ObservableCollection<Preset> Recent { get; } = new();
    public ObservableCollection<Preset> Favorites { get; } = new();

    /// <summary>Raised whenever the working composition changes; the sender is whoever changed it.</summary>
    public event Action<object?>? CompositionChanged;
    public event Action? FavoritesChanged;

    private readonly DispatcherTimer _statsTimer;

    public AppState(SettingsService settings, PresetStore presets)
    {
        Current = this;
        SettingsService = settings;
        Presets = presets;
        Engine = new TrailEngine();
        Engine.Faulted += ex =>
        {
            Log.Write("Engine fault: " + ex);
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => EngineError = ex.Message);
        };

        var s = Settings;
        _activePreset = presets.Find(s.ActivePresetId);
        Composition = s.ActiveComposition is { Layers.Count: > 0 } c ? Sanitize(c) : (_activePreset ?? PresetLibrary.BuiltIns[0]).Composition.Clone();
        _activePreset ??= s.ActiveComposition == null ? PresetLibrary.BuiltIns[0] : null;
        _hasUnsavedChanges = s.HasUnsavedChanges && _activePreset != null;
        _enabled = s.Enabled;
        RebuildLists();
        presets.Changed += () =>
        {
            if (ActivePreset != null && presets.Find(ActivePreset.Id) == null) { ActivePreset = null; HasUnsavedChanges = false; }
            RebuildLists();
        };

        _statsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        bool statsLog = Environment.GetEnvironmentVariable("WISP_STATSLOG") == "1";
        _statsTimer.Tick += (_, _) =>
        {
            Stats = Engine.Stats;
            if (statsLog)
            {
                var p = System.Diagnostics.Process.GetCurrentProcess();
                Log.Write($"stats idle={Stats.Idle} fps={Stats.Fps:0} particles={Stats.Particles} private={p.PrivateMemorySize64 / 1048576}MB");
            }
        };
    }

    private static CompositionConfig Sanitize(CompositionConfig c)
    {
        var copy = c.Clone();
        copy.Layers = copy.Layers.Where(l => Enum.IsDefined(l.Family)).Take(Wisp.Engine.EffectScene.MaxLayers).ToList();
        foreach (var l in copy.Layers) { l.Palette ??= EffectCatalog.Get(l.Family).DefaultPalette.Clone(); l.Values ??= new(); }
        if (copy.Layers.Count == 0) copy = PresetLibrary.BuiltIns[0].Composition.Clone();
        return copy;
    }

    public void StartEngine()
    {
        Engine.Start(Composition, Settings.Engine, Enabled);
        _statsTimer.Start();
    }

    partial void OnEnabledChanged(bool value)
    {
        Engine.SetEnabled(value);
        Settings.Enabled = value;
        SettingsService.Save();
    }

    public void ApplyPreset(Preset preset)
    {
        ActivePreset = preset;
        HasUnsavedChanges = false;
        Composition = preset.Composition.Clone();
        Push(null);
        Settings.RecentPresetIds.Remove(preset.Id);
        Settings.RecentPresetIds.Insert(0, preset.Id);
        if (Settings.RecentPresetIds.Count > 12) Settings.RecentPresetIds.RemoveRange(12, Settings.RecentPresetIds.Count - 12);
        RebuildLists();
        if (!Enabled) Enabled = true;
    }

    /// <summary>Applies an edited composition (from the Customize editor).</summary>
    public void SetComposition(CompositionConfig composition, object? source, bool markDirty = true)
    {
        Composition = composition;
        if (markDirty && ActivePreset != null) HasUnsavedChanges = true;
        Push(source);
    }

    /// <summary>Forgets unsaved edits and returns to the active preset as saved.</summary>
    public void RevertToPreset()
    {
        if (ActivePreset == null) return;
        ApplyPreset(ActivePreset);
    }

    private void Push(object? source)
    {
        Engine.SetComposition(Composition);
        Settings.ActivePresetId = ActivePreset?.Id;
        Settings.ActiveComposition = Composition;
        Settings.HasUnsavedChanges = HasUnsavedChanges;
        SettingsService.Save();
        CompositionChanged?.Invoke(source);
    }

    public void MarkSaved(Preset preset)
    {
        Settings.RecentPresetIds.Remove(preset.Id);
        Settings.RecentPresetIds.Insert(0, preset.Id);
        ActivePreset = preset;
        HasUnsavedChanges = false;
        Settings.ActivePresetId = preset.Id;
        Settings.HasUnsavedChanges = false;
        SettingsService.Save();
        RebuildLists();
    }

    public void ApplyEngineOptions()
    {
        Engine.SetOptions(Settings.Engine);
        SettingsService.Save();
        CompositionChanged?.Invoke(this); // previews pick up interaction changes too
    }

    public bool IsFavorite(Preset p) => Settings.FavoritePresetIds.Contains(p.Id);

    public void ToggleFavorite(Preset p)
    {
        if (!Settings.FavoritePresetIds.Remove(p.Id)) Settings.FavoritePresetIds.Insert(0, p.Id);
        SettingsService.Save();
        RebuildLists();
        FavoritesChanged?.Invoke();
    }

    private void RebuildLists()
    {
        Sync(Recent, Settings.RecentPresetIds.Select(id => Presets.Find(id)).OfType<Preset>().Take(8));
        Sync(Favorites, Settings.FavoritePresetIds.Select(id => Presets.Find(id)).OfType<Preset>());
    }

    private static void Sync(ObservableCollection<Preset> target, IEnumerable<Preset> items)
    {
        var list = items.ToList();
        if (target.SequenceEqual(list)) return;
        target.Clear();
        foreach (var p in list) target.Add(p);
    }

    /// <summary>Display name of what is running right now.</summary>
    public string ActiveName => ActivePreset == null ? "Custom composition" : ActivePreset.Name + (HasUnsavedChanges ? " (edited)" : "");
    partial void OnActivePresetChanged(Preset? value) => OnPropertyChanged(nameof(ActiveName));
    partial void OnHasUnsavedChangesChanged(bool value) => OnPropertyChanged(nameof(ActiveName));

    public void Shutdown()
    {
        _statsTimer.Stop();
        SettingsService.SaveNow();
        Engine.Dispose();
    }
}
