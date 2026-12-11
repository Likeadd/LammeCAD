using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Propriétés du composant (double-clic sur un symbole) : nom, références de matériel avec « Ajouter… », puis code fonction et aspects.
/// « Enregistrer » écrit tout en une fois ; en cas de refus, le message s'affiche et la fenêtre reste ouverte.
/// </summary>
public sealed class ComponentPropertiesWindow : Window
{
    private readonly ComponentPropertiesForm _form;
    private readonly StackPanel _references = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };

    internal TextBox TagBox { get; } = new();
    internal Button AddButton { get; } = new();
    internal Button SaveButton { get; } = new() { IsDefault = true };
    internal StackPanel ReferenceList => _references;
    internal string ErrorText => _error.Visibility == Visibility.Visible ? _error.Text : "";

    public ComponentPropertiesWindow(ComponentPropertiesForm form)
    {
        _form = form;
        Title = Text.Get("equip.props.title");
        Resources.MergedDictionaries.Add(Visuals.Styles());
        EquipmentPickerWindow.Modal(this, 620, 600, 460, 420);
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.Error");

        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Visuals.Title(_form.Title, 17));
        titles.Children.Add(Visuals.Muted(Text.Get("equip.props.title")));
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        head.Children.Add(Visuals.Tile("component.edit.properties"));
        head.Children.Add(titles);

        AddButton.Content = Visuals.IconText("dock.add", Text.Get("equip.props.add"));
        AddButton.Style = (Style)Resources["Modern.Outline"];
        AddButton.ToolTip = Text.Get("equip.props.add.hint");
        AutomationProperties.SetName(AddButton, Text.Get("equip.props.add"));
        AddButton.Click += (_, _) => { if (_form.AddReference()) FillReferences(); };
        var refLabel = new TextBlock { Text = Text.Get("equip.props.references"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var refHead = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        DockPanel.SetDock(AddButton, Dock.Right);
        refHead.Children.Add(AddButton);
        refHead.Children.Add(refLabel);

        var aspects = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < 3; i++) aspects.ColumnDefinitions.Add(new ColumnDefinition());
        Put(aspects, Field("equip.props.code", nameof(ComponentPropertiesForm.FunctionCode), new TextBox()), 0, 8);
        Put(aspects, Field("equip.props.function", nameof(ComponentPropertiesForm.Function), new TextBox()), 1, 8);
        Put(aspects, Field("equip.props.location", nameof(ComponentPropertiesForm.Location), new TextBox()), 2, 0);

        var stack = new StackPanel { Children = { Field("equip.props.tag", nameof(ComponentPropertiesForm.Tag), TagBox), refHead, _references, aspects } };

        SaveButton.Content = Text.Get("equip.props.save");
        SaveButton.Style = (Style)Resources["Modern.Primary"];
        SaveButton.Click += (_, _) => { if (TrySave()) DialogResult = true; };
        var cancel = new Button { Content = Text.Get("equip.cancel"), IsCancel = true, Style = (Style)Resources["Modern.Outline"], Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, SaveButton } };
        var foot = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { _error, buttons } };

        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 16) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(foot);
        root.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        FillReferences();
        Loaded += (_, _) => { TagBox.Focus(); Keyboard.Focus(TagBox); TagBox.SelectAll(); };
    }

    private static void Put(Grid g, FrameworkElement e, int column, double gap)
    {
        Grid.SetColumn(e, column);
        e.Margin = new Thickness(0, 0, gap, 0);
        g.Children.Add(e);
    }

    private StackPanel Field(string key, string path, TextBox box)
    {
        box.SetBinding(TextBox.TextProperty, new Binding(path) { Source = _form, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        AutomationProperties.SetName(box, Text.Get(key));
        return new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { new TextBlock { Text = Text.Get(key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) }, box } };
    }

    private void FillReferences()
    {
        _references.Children.Clear();
        foreach (var r in _form.References) _references.Children.Add(Row(r));
        string? note = _form.IsMixed ? Text.Get("equip.props.mixed") : _form.InvalidReference.Length > 0 ? Text.Format("equip.props.invalid", _form.InvalidReference)
            : _form.References.Count == 0 ? Text.Get("equip.props.empty") : null;
        if (note != null) _references.Children.Add(Visuals.Card(Visuals.Muted(note, wrap: true), new Thickness(12, 10, 12, 10)));
    }

    private Border Row(ComponentReferenceRow r)
    {
        var quantity = new TextBox { Width = 52, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), ToolTip = Text.Get("equip.quantity") };
        quantity.SetBinding(TextBox.TextProperty, new Binding(nameof(ComponentReferenceRow.Quantity)) { Source = r, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        AutomationProperties.SetName(quantity, Text.Get("equip.quantity") + " " + r.Reference);
        var remove = new Button { Content = Text.Get("equip.props.remove"), Style = (Style)Resources["Modern.Flat"], VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(remove, Text.Get("equip.props.remove") + " " + r.Reference);
        remove.Click += (_, _) => { _form.RemoveReference(r); FillReferences(); AddButton.Focus(); };
        var detail = Visuals.Muted(r.Detail, wrap: true);
        if (!r.IsKnown) detail.SetResourceReference(TextBlock.ForegroundProperty, "Volt.Warning");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = r.Reference, FontWeight = FontWeights.SemiBold }, detail } };
        if (r.Specs.Length > 0) texts.Children.Add(new TextBlock { Text = r.Specs, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var dock = new DockPanel();
        DockPanel.SetDock(quantity, Dock.Left);
        DockPanel.SetDock(remove, Dock.Right);
        dock.Children.Add(quantity);
        dock.Children.Add(remove);
        dock.Children.Add(texts);
        var card = Visuals.Card(dock, new Thickness(10, 8, 6, 8));
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    /// <summary>Enregistre ; vrai si la fenêtre peut se fermer.</summary>
    internal bool TrySave()
    {
        var error = _form.Apply();
        _error.Text = error ?? "";
        _error.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        return error == null;
    }
}
