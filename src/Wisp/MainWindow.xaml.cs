using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wisp.Interop;
using Wisp.Services;
using Wisp.ViewModels;

namespace Wisp;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        var s = AppState.Current.Settings;
        Width = Math.Max(MinWidth, s.WindowWidth);
        Height = Math.Max(MinHeight, s.WindowHeight);
        SourceInitialized += (_, _) => DwmHelper.UseDarkFrame(this);
        StateChanged += (_, _) => OnStateChanged();
        SizeChanged += (_, _) =>
        {
            if (WindowState != WindowState.Normal) return;
            s.WindowWidth = ActualWidth; s.WindowHeight = ActualHeight;
            AppState.Current.SettingsService.Save();
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.PropertyChanged += OnVmChanged;
                vm.Dialogs.PropertyChanged += OnDialogChanged;
            }
        };
        Closed += (_, _) =>
        {
            if (DataContext is MainViewModel vm) { vm.PropertyChanged -= OnVmChanged; vm.Dialogs.PropertyChanged -= OnDialogChanged; }
        };
        PreviewKeyDown += OnPreviewKey;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.CurrentView)) return;
        // gentle page transition: fade and settle upward
        var host = PageHost;
        var tt = new TranslateTransform(0, 8);
        host.RenderTransform = tt;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DialogService.IsOpen) || !Vm.Dialogs.IsOpen) return;
        // take keyboard focus so Enter/Esc work immediately (focus may still be on a closed menu)
        Activate();
        Dispatcher.BeginInvoke(() =>
        {
            if (Vm.Dialogs.HasInput) { DialogInput.Focus(); DialogInput.SelectAll(); }
            else DialogAccept.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnDialogKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Vm.Dialogs.AcceptCommand.Execute(null); e.Handled = true; }
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // shortcut recorder in Settings captures keys first
        if (Vm.Settings.IsRecordingHotkey)
        {
            if (Vm.Settings.OnRecordKey(key, Keyboard.Modifiers)) e.Handled = true;
            return;
        }
        if (Vm.Dialogs.IsOpen) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && key == Key.Z && Vm.Page == Page.Customize) { Vm.Customize.UndoCommand.Execute(null); e.Handled = true; }
        else if (ctrl && key == Key.Y && Vm.Page == Page.Customize) { Vm.Customize.RedoCommand.Execute(null); e.Handled = true; }
        else if (ctrl && key == Key.S && Vm.Page == Page.Customize)
        {
            if (Vm.Customize.CanUpdatePreset) Vm.Customize.UpdatePresetCommand.Execute(null);
            else Vm.Customize.SaveAsNewCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && key >= Key.D1 && key <= Key.D5) { Vm.Navigate((Page)(key - Key.D1)); e.Handled = true; }
    }

    private void OnStateChanged()
    {
        // a maximized chrome-less window overhangs the screen by the resize border; pad it back
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "I.Restore" : "I.Maximize");
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
