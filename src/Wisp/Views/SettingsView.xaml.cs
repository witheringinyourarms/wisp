using System.Windows.Controls;
using Wisp.ViewModels;

namespace Wisp.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // refresh GPU name / monitor count shown in About when the page opens
        Loaded += (_, _) => (DataContext as SettingsViewModel)?.Refresh();
    }
}
