using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Formulaire générique (champs texte ou listes) : à la validation, recopie les champs puis valide ; l'erreur éventuelle reste affichée.</summary>
public sealed class FormWindow : Window
{
    private readonly IReadOnlyList<FormField> _fields;
    private readonly Func<string?> _validate;
    private readonly List<Control> _editors = new();

    /// <summary>Champs de saisie dans l'ordre des champs du formulaire (= ordre de tabulation).</summary>
    internal IReadOnlyList<Control> Editors => _editors;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

    public FormWindow(string title, IReadOnlyList<FormField> fields, Func<string?> validate)
    {
        _fields = fields; _validate = validate;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");
        Title = title;
        Width = 560; SizeToContent = SizeToContent.Height; MaxHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < fields.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = fields[i].Label, Margin = new Thickness(0, 3, 6, 3), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Control editor = fields[i].Choices is { } choices
                ? new ComboBox { IsEditable = true, ItemsSource = choices, Text = fields[i].Get(), Margin = new Thickness(0, 2, 0, 2) }
                : fields[i].Secret
                    ? new PasswordBox { Password = fields[i].Get(), Margin = new Thickness(0, 2, 0, 2) }
                    : new TextBox { Text = fields[i].Get(), Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(editor, fields[i].Label);
            AutomationProperties.SetLabeledBy(editor, label);
            editor.TabIndex = i;
            Grid.SetRow(label, i);
            Grid.SetRow(editor, i);
            Grid.SetColumn(editor, 1);
            grid.Children.Add(label);
            grid.Children.Add(editor);
            _editors.Add(editor);
        }
        var verb = DialogVerb.For(title);
        var ok = new Button { Content = verb, Padding = new Thickness(12, 2, 12, 2), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(ok, verb);
        ok.TabIndex = fields.Count;
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 80, TabIndex = fields.Count + 1 };
        AutomationProperties.SetName(cancel, Text.Get("dialogs.009"));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid, MaxHeight = 640 };
        Content = new StackPanel { Margin = new Thickness(12), Children = { scroll, _error, bar } };
    }

    private void Accept()
    {
        for (int i = 0; i < _fields.Count; i++)
            _fields[i].Set(_editors[i] switch { ComboBox cb => cb.Text, PasswordBox pb => pb.Password, TextBox tb => tb.Text, _ => "" });
        var error = _validate();
        if (error != null) { _error.Text = error; return; }
        DialogResult = true;
    }
}
