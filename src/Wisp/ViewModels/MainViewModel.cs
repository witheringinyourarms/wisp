using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wisp.Services;

namespace Wisp.ViewModels;

public enum Page { Dashboard, Explore, Customize, Presets, Settings }

public sealed partial class MainViewModel : ObservableObject
{
    public AppState App => AppState.Current;
    public DialogService Dialogs => DialogService.Instance;

    public DashboardViewModel Dashboard { get; }
    public ExploreViewModel Explore { get; }
    public CustomizeViewModel Customize { get; }
    public PresetsViewModel Presets { get; }
    public SettingsViewModel Settings { get; }

    [ObservableProperty] private Page _page = Page.Dashboard;
    [ObservableProperty] private object? _currentView;

    public MainViewModel()
    {
        Dashboard = new DashboardViewModel(this);
        Explore = new ExploreViewModel(this);
        Customize = new CustomizeViewModel(this);
        Presets = new PresetsViewModel(this);
        Settings = new SettingsViewModel();
        _currentView = Dashboard;
    }

    partial void OnPageChanged(Page value)
    {
        CurrentView = value switch
        {
            Page.Dashboard => Dashboard,
            Page.Explore => Explore,
            Page.Customize => Customize,
            Page.Presets => Presets,
            _ => Settings,
        };
    }

    [RelayCommand] public void Navigate(Page page) => Page = page;

    [RelayCommand] private void ToggleEnabled() => App.Enabled = !App.Enabled;
}
