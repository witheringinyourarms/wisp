using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Wisp.Controls;
using Wisp.ViewModels;

namespace Wisp.Views;

public partial class PresetsView : UserControl
{
    private PresetsViewModel Vm => (PresetsViewModel)DataContext;

    public PresetsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PresetsViewModel.Count)) UpdateEmpty(); };
            UpdateEmpty();
            Dispatcher.BeginInvoke(() =>
            {
                foreach (var rb in Find<RadioButton>(Chips)) rb.IsChecked = Equals(rb.Content, Vm.Filter);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    private void UpdateEmpty() => EmptyState.Visibility = Vm.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Find<T>(c)) yield return d;
        }
    }

    private void OnFilterChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Content: string f }) Vm.Filter = f;
    }

    private static PresetCardViewModel Card(object sender) => (PresetCardViewModel)((FrameworkElement)sender).DataContext;

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != sender; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        Vm.ApplyCommand.Execute(Card(sender));
    }

    private void OnFavorite(object sender, RoutedEventArgs e) => Vm.ToggleFavoriteCommand.Execute(Card(sender));

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var card = Card(sender);
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        MenuItem Item(string header, string icon, Action action, bool enabled = true)
        {
            var ic = new Icon { Width = 15, Height = 15 };
            ic.SetResourceReference(Icon.DataProperty, icon);
            ic.SetResourceReference(Control.ForegroundProperty, "B.TextSecondary");
            var mi = new MenuItem { Header = header, Icon = ic, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }
        menu.Items.Add(Item("Apply", "I.Play", () => Vm.ApplyCommand.Execute(card)));
        menu.Items.Add(Item("Edit in Customize", "I.Customize", () => Vm.EditCommand.Execute(card)));
        menu.Items.Add(Item(card.IsFavorite ? "Remove from favorites" : "Add to favorites", "I.Star", () => Vm.ToggleFavoriteCommand.Execute(card)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Duplicate", "I.Copy", () => Vm.DuplicateCommand.Execute(card)));
        menu.Items.Add(Item("Rename…", "I.Edit", () => Vm.RenameCommand.Execute(card), !card.IsBuiltIn));
        menu.Items.Add(Item("Export…", "I.Export", () => Vm.ExportCommand.Execute(card)));
        menu.Items.Add(new Separator());
        var del = Item("Delete", "I.Trash", () => Vm.DeleteCommand.Execute(card), !card.IsBuiltIn);
        del.Foreground = (Brush)FindResource("B.Danger");
        menu.Items.Add(del);
        menu.IsOpen = true;
    }
}
