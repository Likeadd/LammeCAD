using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Grille clé/valeur « Modifier les attributs » : composant (s'il existe) puis symbole ; à « OK », valide puis ferme, l'erreur reste affichée.</summary>
public sealed class AttributesWindow : Window
{
    private readonly Func<string?> _validate;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<DataGrid> _grids = new();

    public AttributesWindow(AttributeGridViewModel grid, Func<string?> validate)
    {
        _validate = validate;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");
        Title = Text.Get("cmd.component.attribute.edit");
        Width = 620; SizeToContent = SizeToContent.Height; MaxHeight = 760;   // hauteur du contenu : boutons au pied, sans vide sous les grilles
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(12) };
        if (grid.HasComponent) Section(panel, Text.Get("p12.l2.attr.component"), grid.ComponentRows);
        Section(panel, Text.Get("p12.l2.attr.symbol"), grid.SymbolRows);
        panel.Children.Add(new TextBlock { Text = Text.Get("p12.l2.attr.hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(_error);
        var ok = new Button { Content = Text.Get("dialog.verb.apply"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 80 };
        AutomationProperties.SetName(ok, Text.Get("dialog.verb.apply"));
        AutomationProperties.SetName(cancel, Text.Get("dialogs.009"));
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } });
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }

    private void Section(Panel panel, string title, System.Collections.ObjectModel.ObservableCollection<AttributeRow> rows)
    {
        var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) };
        var dg = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 120, MaxHeight = 180,
        };
        dg.Columns.Add(new DataGridTextColumn { Header = Text.Get("p12.l2.attr.key"), Binding = new Binding(nameof(AttributeRow.Key)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = Text.Get("p12.l2.attr.value"), Binding = new Binding(nameof(AttributeRow.Value)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        AutomationProperties.SetName(dg, title);
        AutomationProperties.SetLabeledBy(dg, label);
        panel.Children.Add(label);
        panel.Children.Add(dg);
        _grids.Add(dg);
    }

    private void Accept()
    {
        foreach (var g in _grids) { g.CommitEdit(DataGridEditingUnit.Row, true); }
        var error = _validate();
        if (error != null) { _error.Text = error; return; }
        DialogResult = true;
    }
}
