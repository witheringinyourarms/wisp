using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Wisp.Data;
using Wisp.Services;

namespace Wisp.ViewModels;

public sealed partial class PresetCardViewModel : ObservableObject
{
    public Preset Preset { get; }
    public PresetCardViewModel(Preset p) { Preset = p; }
    public string Name => Preset.Name;
    public string Description => Preset.Description;
    public string Summary => Preset.FamilySummary;
    public bool IsBuiltIn => Preset.IsBuiltIn;
    public bool IsCombination => Preset.Composition.Layers.Count > 1;
    public string Origin => Preset.IsBuiltIn ? "Built-in" : "Yours";
    public Wisp.Engine.Model.CompositionConfig Composition => Preset.Composition;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isActive;
    public void NotifyName() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Composition)); OnPropertyChanged(nameof(Summary)); }
}

public sealed partial class PresetsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public AppState App => AppState.Current;
    public ObservableCollection<PresetCardViewModel> Cards { get; } = new();
    public ICollectionView View { get; }
    public string[] Filters { get; } = { "All", "Favorites", "Yours", "Built-in", "Combinations" };

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CountText))] private int _count;
    public string CountText => Count == 1 ? "1 preset" : $"{Count} presets";

    public PresetsViewModel(MainViewModel main)
    {
        _main = main;
        View = CollectionViewSource.GetDefaultView(Cards);
        View.Filter = o => Matches((PresetCardViewModel)o);
        Rebuild();
        App.Presets.Changed += Rebuild;
        App.FavoritesChanged += UpdateFlags;
        App.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(AppState.ActivePreset)) UpdateFlags(); };
    }

    private void Rebuild()
    {
        Cards.Clear();
        foreach (var p in App.Presets.All) Cards.Add(new PresetCardViewModel(p));
        UpdateFlags();
        View.Refresh();
        Count = View.Cast<object>().Count();
    }

    private void UpdateFlags()
    {
        foreach (var c in Cards) { c.IsFavorite = App.IsFavorite(c.Preset); c.IsActive = App.ActivePreset?.Id == c.Preset.Id; }
        if (Filter == "Favorites") { View.Refresh(); Count = View.Cast<object>().Count(); }
    }

    private bool Matches(PresetCardViewModel c)
    {
        bool ok = Filter switch
        {
            "Favorites" => c.IsFavorite,
            "Yours" => !c.IsBuiltIn,
            "Built-in" => c.IsBuiltIn,
            "Combinations" => c.IsCombination,
            _ => true,
        };
        if (!ok) return false;
        if (string.IsNullOrWhiteSpace(Search)) return true;
        var q = Search.Trim();
        return c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Summary.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnSearchChanged(string value) { View.Refresh(); Count = View.Cast<object>().Count(); }
    partial void OnFilterChanged(string value) { View.Refresh(); Count = View.Cast<object>().Count(); }

    [RelayCommand] private void Apply(PresetCardViewModel c) => App.ApplyPreset(c.Preset);
    [RelayCommand] private void ToggleFavorite(PresetCardViewModel c) => App.ToggleFavorite(c.Preset);

    [RelayCommand]
    private void Edit(PresetCardViewModel c)
    {
        App.ApplyPreset(c.Preset);
        _main.Navigate(Page.Customize);
    }

    [RelayCommand]
    private void Duplicate(PresetCardViewModel c)
    {
        var copy = App.Presets.Duplicate(c.Preset);
        DialogService.Instance.ShowToast($"Created “{copy.Name}”");
    }

    [RelayCommand]
    private async Task Rename(PresetCardViewModel c)
    {
        if (c.IsBuiltIn) return;
        var name = await DialogService.Instance.Prompt("Rename preset", "Choose a new name.", c.Name, "Rename");
        if (name == null) return;
        App.Presets.Rename(c.Preset, name);
    }

    [RelayCommand]
    private async Task Delete(PresetCardViewModel c)
    {
        if (c.IsBuiltIn) return;
        if (!await DialogService.Instance.Confirm($"Delete “{c.Name}”?", "This preset will be removed. Exported copies are not affected.", "Delete", destructive: true)) return;
        App.Presets.Delete(c.Preset);
        DialogService.Instance.ShowToast("Preset deleted");
    }

    [RelayCommand]
    private void Export(PresetCardViewModel c)
    {
        var dlg = new SaveFileDialog { Title = "Export preset", Filter = "Wisp preset (*.wisp)|*.wisp|JSON (*.json)|*.json", FileName = Sanitize(c.Name) + ".wisp" };
        if (dlg.ShowDialog() != true) return;
        try { PresetStore.Export(dlg.FileName, new[] { c.Preset }); DialogService.Instance.ShowToast("Preset exported"); }
        catch (Exception ex) { DialogService.Instance.ShowToast("Export failed: " + ex.Message); }
    }

    [RelayCommand]
    private void ExportMine()
    {
        if (App.Presets.User.Count == 0) { DialogService.Instance.ShowToast("You have no presets of your own yet"); return; }
        var dlg = new SaveFileDialog { Title = "Export your presets", Filter = "Wisp presets (*.wisp)|*.wisp", FileName = "My Wisp presets.wisp" };
        if (dlg.ShowDialog() != true) return;
        try { PresetStore.Export(dlg.FileName, App.Presets.User); DialogService.Instance.ShowToast($"Exported {App.Presets.User.Count} presets"); }
        catch (Exception ex) { DialogService.Instance.ShowToast("Export failed: " + ex.Message); }
    }

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Title = "Import presets", Filter = "Wisp presets (*.wisp;*.json)|*.wisp;*.json", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        int total = 0;
        foreach (var f in dlg.FileNames)
        {
            try { total += App.Presets.Import(f); }
            catch (Exception ex) { Log.Write($"Import of {f} failed: {ex.Message}"); }
        }
        DialogService.Instance.ShowToast(total == 0 ? "No valid presets found in that file" : $"Imported {total} preset{(total == 1 ? "" : "s")}");
        if (total > 0) Filter = "Yours";
    }

    [RelayCommand]
    private async Task ResetLibrary()
    {
        if (!await DialogService.Instance.Confirm("Reset preset library?", "This deletes all of your own presets and clears favourites. Built-in presets stay. Export first if you want to keep them.", "Delete my presets", destructive: true)) return;
        App.Presets.DeleteAllUser();
        App.Settings.FavoritePresetIds.Clear();
        App.SettingsService.Save();
        UpdateFlags();
        DialogService.Instance.ShowToast("Preset library reset");
    }

    private static string Sanitize(string name) => string.Concat(name.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
}
