using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wisp.Data;
using Wisp.Engine.Model;
using Wisp.Services;

namespace Wisp.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public AppState App => AppState.Current;

    public DashboardViewModel(MainViewModel main)
    {
        _main = main;
        App.PropertyChanged += OnAppChanged;
        App.CompositionChanged += _ => { OnPropertyChanged(nameof(Composition)); OnPropertyChanged(nameof(LayerSummary)); OnPropertyChanged(nameof(Surface)); };
    }

    private void OnAppChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Stats))
        {
            OnPropertyChanged(nameof(FpsText)); OnPropertyChanged(nameof(ParticlesText)); OnPropertyChanged(nameof(LayersText));
            OnPropertyChanged(nameof(QualityText)); OnPropertyChanged(nameof(StatusText)); OnPropertyChanged(nameof(FrameText));
            OnPropertyChanged(nameof(AdapterText));
        }
        if (e.PropertyName is nameof(AppState.Enabled)) OnPropertyChanged(nameof(StatusText));
    }

    public CompositionConfig Composition => App.Composition;
    public System.Windows.Media.Color Surface => ThumbnailService.SurfaceFor(App.Composition);

    public string LayerSummary
    {
        get
        {
            var names = App.Composition.Layers.Where(l => l.Enabled).Select(l => EffectCatalog.Get(l.Family).Name).ToList();
            return names.Count switch { 0 => "No layers", 1 => names[0], _ => string.Join(" + ", names) };
        }
    }

    public string FpsText => App.Stats.Enabled && !App.Stats.Paused && !App.Stats.Idle ? $"{App.Stats.Fps:0}" : "—";
    public string FrameText => App.Stats.Enabled && !App.Stats.Idle && App.Stats.Fps > 0 ? $"{App.Stats.FrameMs:0.0} ms CPU per frame" : "Rendering only while you move";
    public string ParticlesText => $"{App.Stats.Particles:N0}";
    public string LayersText => $"{App.Stats.Layers}";
    public string QualityText => App.Settings.Engine.Quality.ToString();
    public string AdapterText => string.IsNullOrEmpty(App.Stats.Adapter) ? "" : App.Stats.Adapter;
    public string StatusText => !App.Enabled ? "Trails are off"
        : App.Stats.Paused ? $"Paused · {App.Stats.PauseReason}"
        : App.Stats.Idle ? "Active · resting" : "Active";

    public string HotkeyText => App.Settings.Hotkey.Enabled ? App.Settings.Hotkey.ToString() : "No shortcut";
    public void RefreshHotkey() => OnPropertyChanged(nameof(HotkeyText));

    [RelayCommand] private void Apply(Preset preset) => App.ApplyPreset(preset);
    [RelayCommand] private void Customize() => _main.Navigate(Page.Customize);
    [RelayCommand] private void Explore() => _main.Navigate(Page.Explore);
    [RelayCommand] private void BrowsePresets() => _main.Navigate(Page.Presets);
}
