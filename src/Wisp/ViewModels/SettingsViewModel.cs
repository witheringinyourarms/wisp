using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wisp.Data;
using Wisp.Engine.Model;
using Wisp.Interop;
using Wisp.Services;

namespace Wisp.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    public AppState App => AppState.Current;
    private AppSettings S => App.Settings;
    private EngineOptions E => S.Engine;
    private InteractionSettings I => S.Engine.Interactions;

    private void Engine() => App.ApplyEngineOptions();

    // ---------- General ----------
    public bool LaunchAtStartup
    {
        get => S.LaunchAtStartup;
        set
        {
            try { StartupService.Set(value); S.LaunchAtStartup = value; }
            catch (Exception ex) { DialogService.Instance.ShowToast("Could not change startup: " + ex.Message); }
            App.SettingsService.Save(); OnPropertyChanged();
        }
    }
    public bool StartMinimized { get => S.StartMinimized; set { S.StartMinimized = value; App.SettingsService.Save(); OnPropertyChanged(); } }
    public bool MinimizeToTrayOnClose { get => S.MinimizeToTrayOnClose; set { S.MinimizeToTrayOnClose = value; App.SettingsService.Save(); OnPropertyChanged(); } }

    // ---------- Shortcut ----------
    [ObservableProperty] private bool _isRecordingHotkey;
    [ObservableProperty] private string? _hotkeyError;
    public string HotkeyText => IsRecordingHotkey ? "Press a combination…" : S.Hotkey.ToString();
    public bool HotkeyEnabled
    {
        get => S.Hotkey.Enabled;
        set { S.Hotkey.Enabled = value; ApplyHotkey(); OnPropertyChanged(); }
    }

    partial void OnIsRecordingHotkeyChanged(bool value) => OnPropertyChanged(nameof(HotkeyText));

    [RelayCommand] private void RecordHotkey() { IsRecordingHotkey = true; HotkeyError = null; }

    /// <summary>Called by the window while recording. Returns true when the key was consumed.</summary>
    public bool OnRecordKey(Key key, ModifierKeys mods)
    {
        if (!IsRecordingHotkey) return false;
        if (key == Key.Escape) { IsRecordingHotkey = false; return true; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System) return true;
        if (mods == ModifierKeys.None || mods == ModifierKeys.Shift) { HotkeyError = "Use at least Ctrl, Alt or Win so the shortcut doesn't clash with typing."; return true; }
        uint m = 0;
        if (mods.HasFlag(ModifierKeys.Control)) m |= HotkeySetting.ModControl;
        if (mods.HasFlag(ModifierKeys.Alt)) m |= HotkeySetting.ModAlt;
        if (mods.HasFlag(ModifierKeys.Shift)) m |= HotkeySetting.ModShift;
        if (mods.HasFlag(ModifierKeys.Windows)) m |= HotkeySetting.ModWin;
        S.Hotkey.Modifiers = m;
        S.Hotkey.Key = (uint)KeyInterop.VirtualKeyFromKey(key);
        S.Hotkey.Enabled = true;
        IsRecordingHotkey = false;
        ApplyHotkey();
        OnPropertyChanged(nameof(HotkeyEnabled));
        return true;
    }

    private void ApplyHotkey()
    {
        App.SettingsService.Save();
        HotkeyError = ((Wisp.App)System.Windows.Application.Current).ApplyHotkey();
        OnPropertyChanged(nameof(HotkeyText));
    }

    // ---------- Performance ----------
    public QualityMode Quality { get => E.Quality; set { E.Quality = value; Engine(); OnPropertyChanged(); } }
    public int FrameRateCap { get => E.FrameRateCap; set { E.FrameRateCap = value; Engine(); OnPropertyChanged(); } }
    public bool LatencyCompensation { get => E.LatencyCompensation; set { E.LatencyCompensation = value; Engine(); OnPropertyChanged(); } }

    // ---------- Interactions ----------
    public bool ClickBursts { get => I.ClickBursts; set { I.ClickBursts = value; Engine(); OnPropertyChanged(); } }
    public bool RightClickReaction { get => I.RightClickReaction; set { I.RightClickReaction = value; Engine(); OnPropertyChanged(); } }
    public bool DoubleClickReaction { get => I.DoubleClickReaction; set { I.DoubleClickReaction = value; Engine(); OnPropertyChanged(); } }
    public bool WheelReaction { get => I.WheelReaction; set { I.WheelReaction = value; Engine(); OnPropertyChanged(); } }
    public bool IdleAnimation { get => I.IdleAnimation; set { I.IdleAnimation = value; Engine(); OnPropertyChanged(); } }
    public bool DirectionChangeAccents { get => I.DirectionChangeAccents; set { I.DirectionChangeAccents = value; Engine(); OnPropertyChanged(); } }
    public double SpeedSensitivity { get => I.SpeedSensitivity; set { I.SpeedSensitivity = (float)value; Engine(); OnPropertyChanged(); OnPropertyChanged(nameof(SpeedSensitivityText)); } }
    public string SpeedSensitivityText => $"{I.SpeedSensitivity * 100:0}%";
    public double BurstIntensity { get => I.BurstIntensity; set { I.BurstIntensity = (float)value; Engine(); OnPropertyChanged(); OnPropertyChanged(nameof(BurstIntensityText)); } }
    public string BurstIntensityText => $"{I.BurstIntensity * 100:0}%";
    public double IdleDelay { get => I.IdleDelay; set { I.IdleDelay = (float)value; Engine(); OnPropertyChanged(); OnPropertyChanged(nameof(IdleDelayText)); } }
    public string IdleDelayText => $"{I.IdleDelay:0.0} s";

    // ---------- Display ----------
    public MonitorMode Monitors { get => E.Monitors; set { E.Monitors = value; Engine(); OnPropertyChanged(); } }
    public ScalingMode Scaling { get => E.Scaling; set { E.Scaling = value; Engine(); OnPropertyChanged(); } }
    public bool HideWhenCursorHidden { get => E.HideWhenCursorHidden; set { E.HideWhenCursorHidden = value; Engine(); OnPropertyChanged(); } }
    public bool PauseInFullscreen { get => E.PauseInFullscreen; set { E.PauseInFullscreen = value; Engine(); OnPropertyChanged(); } }
    public bool ContrastOnLight { get => E.ContrastOnLight; set { E.ContrastOnLight = value; Engine(); OnPropertyChanged(); } }
    public string MonitorSummary => App.Stats.Monitors > 0 ? $"Drawing on {App.Stats.Monitors} display{(App.Stats.Monitors == 1 ? "" : "s")}" : "";

    // ---------- About ----------
    public string Version => "Version " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    public string DataFolder => AppPaths.DataDir;
    public string Adapter => string.IsNullOrEmpty(App.Stats.Adapter) ? "Starting…" : App.Stats.Adapter;
    public string Runtime => $".NET {Environment.Version.ToString(2)} · Direct2D + DirectComposition";

    [RelayCommand]
    private void OpenDataFolder()
    {
        System.IO.Directory.CreateDirectory(AppPaths.DataDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDir}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task ResetSettings()
    {
        if (!await DialogService.Instance.Confirm("Reset all settings?", "Performance, interaction, display and shortcut settings return to their defaults. Your presets and favourites are kept.", "Reset settings", destructive: true)) return;
        bool startup = S.LaunchAtStartup;
        App.SettingsService.Reset();
        if (startup) { try { StartupService.Set(false); } catch { } }
        App.Settings.ActiveComposition = App.Composition;
        App.Settings.ActivePresetId = App.ActivePreset?.Id;
        App.ApplyEngineOptions();
        ApplyHotkey();
        OnPropertyChanged(string.Empty);
        DialogService.Instance.ShowToast("Settings reset");
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}
