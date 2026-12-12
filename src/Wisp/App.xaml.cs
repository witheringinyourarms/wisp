using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wisp.Data;
using Wisp.Engine.Model;
using Wisp.Interop;
using Wisp.Services;
using Wisp.ViewModels;

namespace Wisp;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private MessageWindow? _messages;
    private HotkeyService? _hotkeys;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private bool _exiting;
    private bool _toldAboutTray;

    public AppState State { get; private set; } = null!;
    public MainViewModel Shell { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        // ----- single instance: a second launch just brings the first one forward -----
        _instanceMutex = new Mutex(true, @"Local\Wisp.SingleInstance", out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(@"Local\Wisp.Activate").Set(); } catch { }
            Shutdown();
            return;
        }
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Wisp.Activate");
        new Thread(() =>
        {
            while (_activateEvent.WaitOne())
            {
                if (_exiting) return;
                Dispatcher.BeginInvoke(ShowMainWindow);
            }
        }) { IsBackground = true, Name = "Wisp activation" }.Start();

        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Write("UI exception: " + ex.Exception);
            DialogService.Instance.ShowToast("Something went wrong: " + ex.Exception.Message);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.Write("Fatal: " + ex.ExceptionObject);

        base.OnStartup(e);

        var settings = new SettingsService();
        var presets = new PresetStore();
        State = new AppState(settings, presets);
        State.StartEngine();
        Shell = new MainViewModel();

        // keep the stored startup flag honest if the Run key was removed elsewhere
        try { settings.Settings.LaunchAtStartup = StartupService.IsEnabled(); } catch { }

        _messages = new MessageWindow();
        _hotkeys = new HotkeyService(_messages);
        _hotkeys.Pressed += () => State.Enabled = !State.Enabled;
        ApplyHotkey();

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "wisp.ico");
        _tray = new TrayIcon(_messages, icon);
        _tray.LeftClick += ShowMainWindow;
        _tray.RightClick += ShowTrayMenu;
        UpdateTrayTooltip();
        State.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(AppState.Enabled) or nameof(AppState.ActivePreset) or nameof(AppState.HasUnsavedChanges)) UpdateTrayTooltip();
        };

        int ri = Array.IndexOf(e.Args, "--render-presets");
        if (ri >= 0 && ri + 1 < e.Args.Length)
        {
            try { PresetSheet.Render(e.Args[ri + 1]); } catch (Exception ex) { Log.Write("Preset sheet failed: " + ex); }
            ExitApp();
            return;
        }

        bool fromStartup = e.Args.Contains("--startup");
        bool minimized = e.Args.Contains("--minimized") || (fromStartup && settings.Settings.StartMinimized);
        if (!minimized) ShowMainWindow();
        // developer aid: --page explore|customize|presets|settings opens straight to a page
        int pi = Array.IndexOf(e.Args, "--page");
        if (pi >= 0 && pi + 1 < e.Args.Length && Enum.TryParse<ViewModels.Page>(e.Args[pi + 1], true, out var page)) Shell.Navigate(page);
        _toldAboutTray = !settings.Settings.ShowTrayHint;
    }

    /// <summary>(Re)registers the global shortcut. Returns an error message when it is taken.</summary>
    public string? ApplyHotkey()
    {
        if (_hotkeys == null) return null;
        _hotkeys.Apply(State.Settings.Hotkey);
        Shell?.Dashboard.RefreshHotkey();
        return _hotkeys.LastError;
    }

    private void UpdateTrayTooltip() =>
        _tray?.SetTooltip(State.Enabled ? $"Wisp — {State.ActiveName}" : "Wisp — trails off");

    public void ShowMainWindow()
    {
        if (_exiting) return;
        if (_window == null)
        {
            _window = new MainWindow { DataContext = Shell };
            _window.Closing += OnWindowClosing;
            _window.Closed += (_, _) =>
            {
                _window = null;
                // running from the tray: release the UI's caches so the background footprint stays small
                ThumbnailService.Instance.Clear();
                Dispatcher.BeginInvoke(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true; _window.Topmost = false; // reliably come to the front
        _window.Focus();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting) return;
        if (State.Settings.MinimizeToTrayOnClose)
        {
            // The window is destroyed (not just hidden) so its previews and visuals free their
            // resources; trails keep running from the tray.
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                State.Settings.ShowTrayHint = false;
                State.SettingsService.Save();
                _tray?.ShowBalloon("Wisp is still running", "Your trails stay on. Open Wisp or switch presets from the tray icon.");
            }
            return;
        }
        e.Cancel = true;
        Dispatcher.BeginInvoke(ExitApp);
    }

    private void ShowTrayMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, StaysOpen = false };
        var open = new MenuItem { Header = "Open Wisp", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => ShowMainWindow();
        menu.Items.Add(open);
        var toggle = new MenuItem { Header = "Trails on", IsCheckable = true, IsChecked = State.Enabled, InputGestureText = State.Settings.Hotkey.Enabled ? State.Settings.Hotkey.ToString() : "" };
        toggle.Click += (_, _) => State.Enabled = !State.Enabled;
        menu.Items.Add(toggle);
        menu.Items.Add(new Separator());

        var presets = new MenuItem { Header = "Presets" };
        void AddPreset(Preset p)
        {
            var item = new MenuItem { Header = p.Name, IsCheckable = true, IsChecked = State.ActivePreset?.Id == p.Id };
            item.Click += (_, _) => State.ApplyPreset(p);
            presets.Items.Add(item);
        }
        var shown = new HashSet<Guid>();
        foreach (var p in State.Favorites) if (shown.Add(p.Id)) AddPreset(p);
        if (shown.Count > 0) presets.Items.Add(new Separator());
        foreach (var p in State.Recent) if (shown.Add(p.Id)) AddPreset(p);
        if (shown.Count == 0) foreach (var p in PresetLibrary.BuiltIns.Where(p => p.SignatureOf != null).Take(10)) if (shown.Add(p.Id)) AddPreset(p);
        presets.Items.Add(new Separator());
        var browse = new MenuItem { Header = "Browse all presets…" };
        browse.Click += (_, _) => { ShowMainWindow(); Shell.Navigate(ViewModels.Page.Presets); };
        presets.Items.Add(browse);
        menu.Items.Add(presets);

        var quality = new MenuItem { Header = "Performance mode" };
        foreach (var q in Enum.GetValues<QualityMode>())
        {
            var qi = new MenuItem { Header = q.ToString(), IsCheckable = true, IsChecked = State.Settings.Engine.Quality == q };
            qi.Click += (_, _) => { State.Settings.Engine.Quality = q; State.ApplyEngineOptions(); Shell.Settings.Refresh(); };
            quality.Items.Add(qi);
        }
        menu.Items.Add(quality);
        menu.Items.Add(new Separator());
        var quit = new MenuItem { Header = "Quit Wisp" };
        quit.Click += (_, _) => ExitApp();
        menu.Items.Add(quit);
        menu.IsOpen = true;
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _activateEvent?.Set();
        try { _window?.Close(); } catch { }
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _messages?.Dispose();
        State.Shutdown();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_exiting && State != null)
        {
            _exiting = true;
            _tray?.Dispose();
            _hotkeys?.Dispose();
            State.Shutdown();
        }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
