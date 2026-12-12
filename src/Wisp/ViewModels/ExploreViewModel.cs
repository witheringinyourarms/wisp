using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wisp.Data;
using Wisp.Engine.Model;
using Wisp.Services;

namespace Wisp.ViewModels;

/// <summary>One effect family on the Explore page, represented by its signature preset.</summary>
public sealed partial class EffectCardViewModel : ObservableObject
{
    public EffectInfo Info { get; }
    public Preset Signature { get; }
    public IReadOnlyList<Preset> Variants { get; }
    public string Name => Info.Name;
    public string Description => Info.Description;
    public string Category => Info.Category;
    public CompositionConfig Composition => Signature.Composition;
    public System.Windows.Media.Color Surface => ThumbnailService.SurfaceFor(Signature.Composition);

    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isHovered;

    public EffectCardViewModel(EffectInfo info)
    {
        Info = info;
        Signature = PresetLibrary.Signature(info.Family);
        Variants = PresetLibrary.BuiltIns.Where(p => p.Composition.Layers.Count == 1 && p.Composition.Layers[0].Family == info.Family).ToList();
    }
}

public sealed partial class ExploreViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    public AppState App => AppState.Current;
    public ObservableCollection<EffectCardViewModel> Cards { get; } = new();
    public ICollectionView View { get; }
    public string[] Filters { get; } = { "All", EffectCatalog.Light, EffectCatalog.ParticlesCat, EffectCatalog.Elements, EffectCatalog.DigitalCat, "Favorites" };

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _filter = "All";

    public ExploreViewModel(MainViewModel main)
    {
        _main = main;
        foreach (var cat in EffectCatalog.Categories)
            foreach (var info in EffectCatalog.All.Where(i => i.Category == cat))
                Cards.Add(new EffectCardViewModel(info));
        View = CollectionViewSource.GetDefaultView(Cards);
        View.Filter = o => Matches((EffectCardViewModel)o);
        View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EffectCardViewModel.Category)));
        Refresh();
        App.FavoritesChanged += Refresh;
        App.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(AppState.ActivePreset)) Refresh(); };
        App.CompositionChanged += _ => Refresh();
    }

    private bool Matches(EffectCardViewModel c)
    {
        if (Filter == "Favorites" && !c.IsFavorite) return false;
        if (Filter != "All" && Filter != "Favorites" && c.Category != Filter) return false;
        if (string.IsNullOrWhiteSpace(Search)) return true;
        var q = Search.Trim();
        return c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
               || c.Variants.Any(v => v.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    partial void OnSearchChanged(string value) => View.Refresh();
    partial void OnFilterChanged(string value) => View.Refresh();

    private void Refresh()
    {
        var active = App.Composition.Layers.Where(l => l.Enabled).Select(l => l.Family).ToHashSet();
        foreach (var c in Cards)
        {
            c.IsFavorite = App.IsFavorite(c.Signature);
            c.IsActive = active.Contains(c.Info.Family);
        }
        if (Filter == "Favorites") View.Refresh();
    }

    [RelayCommand] private void Apply(EffectCardViewModel card) => App.ApplyPreset(card.Signature);
    [RelayCommand] private void ApplyVariant(Preset preset) => App.ApplyPreset(preset);
    [RelayCommand] private void ToggleFavorite(EffectCardViewModel card) => App.ToggleFavorite(card.Signature);

    [RelayCommand]
    private void Customize(EffectCardViewModel card)
    {
        App.ApplyPreset(card.Signature);
        _main.Navigate(Page.Customize);
    }

    /// <summary>Adds the family as an extra layer on top of what is running (effect combination).</summary>
    [RelayCommand]
    private void AddAsLayer(EffectCardViewModel card)
    {
        if (App.Composition.Layers.Count >= Wisp.Engine.EffectScene.MaxLayers)
        {
            DialogService.Instance.ShowToast($"A composition can hold up to {Wisp.Engine.EffectScene.MaxLayers} layers");
            return;
        }
        var comp = App.Composition.Clone();
        var layer = card.Signature.Composition.Layers[0].Clone();
        layer.Id = Guid.NewGuid();
        comp.Layers.Add(layer);
        App.SetComposition(comp, this);
        DialogService.Instance.ShowToast($"Added {card.Name} as a layer");
    }
}
