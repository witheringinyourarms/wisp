using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wisp.Controls;
using Wisp.Engine.Model;
using Wisp.ViewModels;

namespace Wisp.Views;

public partial class CustomizeView : UserControl
{
    private CustomizeViewModel Vm => (CustomizeViewModel)DataContext;

    public CustomizeView()
    {
        InitializeComponent();
        Gradient.EditCommitted += () => Vm.CommitSoon();
    }

    private static LayerViewModel Layer(object sender) => (LayerViewModel)((FrameworkElement)sender).DataContext;

    private void OnMoveUp(object sender, RoutedEventArgs e) => Vm.MoveUpCommand.Execute(Layer(sender));
    private void OnMoveDown(object sender, RoutedEventArgs e) => Vm.MoveDownCommand.Execute(Layer(sender));
    private void OnDuplicate(object sender, RoutedEventArgs e) => Vm.DuplicateLayerCommand.Execute(Layer(sender));
    private void OnRemove(object sender, RoutedEventArgs e) => Vm.RemoveLayerCommand.Execute(Layer(sender));
    private void OnToggle(object sender, RoutedEventArgs e) => Vm.ToggleLayerCommand.Execute(Layer(sender));
    private void OnSliderReleased(object sender, MouseButtonEventArgs e) => Vm.CommitSoon();
    private void OnPalette(object sender, MouseButtonEventArgs e) => Vm.UsePaletteCommand.Execute((PaletteChoice)((FrameworkElement)sender).DataContext);

    private void OnValueKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb) return;
        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        tb.SelectAll();
    }

    /// <summary>Menu of all twenty families, grouped by category.</summary>
    private void OnAddLayer(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddLayerButton, Placement = PlacementMode.Top };
        foreach (var cat in EffectCatalog.Categories)
        {
            var group = new MenuItem { Header = cat };
            foreach (var info in Vm.Families.Where(f => f.Category == cat))
            {
                var item = new MenuItem { Header = info.Name, ToolTip = info.Description };
                var chosen = info;
                item.Click += (_, _) => Vm.AddLayerCommand.Execute(chosen);
                group.Items.Add(item);
            }
            menu.Items.Add(group);
        }
        menu.IsOpen = true;
    }
}
