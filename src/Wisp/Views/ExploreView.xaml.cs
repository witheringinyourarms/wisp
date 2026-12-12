using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wisp.Data;
using Wisp.ViewModels;

namespace Wisp.Views;

public partial class ExploreView : UserControl
{
    private ExploreViewModel Vm => (ExploreViewModel)DataContext;

    public ExploreView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Vm.View.CollectionChanged += (_, _) => UpdateEmpty();
            UpdateEmpty();
            Dispatcher.BeginInvoke(SyncChips, System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    private void UpdateEmpty() => EmptyText.Visibility = Vm.View.IsEmpty ? Visibility.Visible : Visibility.Collapsed;

    private void SyncChips()
    {
        // RadioButton IsChecked can't bind ConverterParameter to data, so check the current filter here
        foreach (var rb in FindChildren<RadioButton>(this))
            rb.IsChecked = Equals(rb.Content, Vm.Filter);
    }

    private static IEnumerable<T> FindChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in FindChildren<T>(c)) yield return d;
        }
    }

    private void OnFilterChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Content: string f }) { Vm.Filter = f; UpdateEmpty(); }
    }

    private static EffectCardViewModel Card(object sender) => (EffectCardViewModel)((FrameworkElement)sender).DataContext;

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindAncestor<Button>(d) != null) return; // a button inside the card handled it
        Vm.ApplyCommand.Execute(Card(sender));
    }

    private static T? FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private void OnFavorite(object sender, RoutedEventArgs e) => Vm.ToggleFavoriteCommand.Execute(Card(sender));
    private void OnCustomize(object sender, RoutedEventArgs e) => Vm.CustomizeCommand.Execute(Card(sender));
    private void OnAddLayer(object sender, RoutedEventArgs e) => Vm.AddAsLayerCommand.Execute(Card(sender));
    private void OnVariant(object sender, RoutedEventArgs e) => Vm.ApplyVariantCommand.Execute((Preset)((FrameworkElement)sender).DataContext);
}
