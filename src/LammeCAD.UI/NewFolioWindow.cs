using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Dialogue « Nouveau folio » : tuiles des folios de dessin et des folios générés, nom (folios de dessin) et position.
/// Remplit un <see cref="NewFolioForm"/> ; la création reste dans le modèle de vue. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class NewFolioWindow : Window
{
    private readonly NewFolioForm _form;
    private readonly List<(Button Tile, Border Frame, string Id)> _tiles = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
    private readonly StackPanel _nameField;

    internal TextBox NameBox { get; } = new();
    internal ComboBox PositionBox { get; } = new();
    internal Button CreateButton { get; } = new() { IsDefault = true, MinWidth = 120, Padding = new Thickness(16, 7, 16, 7) };
    internal IReadOnlyList<Button> TypeTiles => _tiles.Select(t => t.Tile).ToList();
    internal string ErrorText => _error.Text;
    internal bool NameVisible => _nameField.Visibility == Visibility.Visible;

    public NewFolioWindow(NewFolioForm form)
    {
        _form = form;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("newfolio.title");
        Width = 720; SizeToContent = SizeToContent.Height; MaxHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");

        NameBox.Text = form.Name;
        AutomationProperties.SetName(NameBox, Text.Get("newfolio.name"));
        NameBox.TextChanged += (_, _) => Sync();
        PositionBox.Items.Add(Text.Get("newfolio.position.end"));
        if (form.CanInsertAfter) PositionBox.Items.Add(Text.Get("newfolio.position.after"));
        PositionBox.SelectedIndex = form.AfterActive && form.CanInsertAfter ? 1 : 0;
        PositionBox.IsEnabled = form.CanInsertAfter;
        AutomationProperties.SetName(PositionBox, Text.Get("newfolio.position"));
        PositionBox.SelectionChanged += (_, _) => Sync();

        var drawing = new UniformGrid3();
        var generated = new UniformGrid3();
        foreach (var type in NewFolioForm.Types) (type.Generated ? generated : drawing).Children.Add(Tile(type));

        _nameField = Field("newfolio.name", NameBox);
        var fields = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var position = Field("newfolio.position", PositionBox);
        position.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(position, 1);
        fields.Children.Add(_nameField);
        fields.Children.Add(position);

        var cancel = new Button { Content = Text.Get("newproj.cancel"), IsCancel = true, MinWidth = 100, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 10, 0) };
        CreateButton.Content = Text.Get("newfolio.create");
        AutomationProperties.SetName(CreateButton, Text.Get("newfolio.create"));
        CreateButton.Click += (_, _) => Create();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { cancel, CreateButton } };

        Content = new StackPanel
        {
            Margin = new Thickness(28, 22, 28, 20),
            Children =
            {
                Visuals.Title(Text.Get("newfolio.title"), 20),
                Group("newfolio.group.drawing"), drawing,
                Group("newfolio.group.generated"), Visuals.Muted(Text.Get("newfolio.generated.hint"), wrap: true), generated,
                fields, _error, buttons,
            },
        };
        Select(NewFolioForm.Find(form.Type)?.Id ?? NewFolioForm.Types[0].Id);
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    /// <summary>Grille de trois colonnes égales.</summary>
    private sealed class UniformGrid3 : System.Windows.Controls.Primitives.UniformGrid
    {
        public UniformGrid3() { Columns = 3; Margin = new Thickness(-4, 0, -4, 0); }
    }

    private static TextBlock Group(string key) => new() { Text = Text.Get(key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) };

    private static StackPanel Field(string key, FrameworkElement input) =>
        new() { Children = { new TextBlock { Text = Text.Get(key), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) }, input } };

    private Button Tile(NewFolioType type)
    {
        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), Padding = new Thickness(10, 8, 10, 8) };
        frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        var icon = Visuals.Icon(type.Icon, 20, "Volt.Accent");
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 10, 0);
        var text = new StackPanel { Children = { new TextBlock { Text = type.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
        var hint = Visuals.Muted(type.Hint);
        text.Children.Add(hint);
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        frame.Child = row;
        var tile = new Button { Content = frame, Padding = new Thickness(0), Margin = new Thickness(4), Tag = type.Id, ToolTip = type.Hint, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        tile.Style = (Style)Resources["Modern.Flat"];
        AutomationProperties.SetName(tile, type.Title);
        tile.Click += (_, _) => Select(type.Id);
        tile.MouseDoubleClick += (_, _) => Create();
        _tiles.Add((tile, frame, type.Id));
        return tile;
    }

    internal void Select(string id)
    {
        _form.Type = id;
        foreach (var (_, frame, tileId) in _tiles)
            frame.SetResourceReference(Border.BorderBrushProperty, tileId == id ? "Volt.Accent" : "Volt.Border");
        Sync();
    }

    private void Sync()
    {
        _form.Name = NameBox.Text;
        _form.AfterActive = PositionBox.SelectedIndex == 1;
        _nameField.Visibility = _form.IsGenerated ? Visibility.Hidden : Visibility.Visible;
        if (_error.Visibility == Visibility.Visible) ShowError(_form.Validate());
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? "";
        _error.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Valide puis ferme ; une saisie refusée laisse la fenêtre ouverte avec le message.</summary>
    internal void Create()
    {
        Sync();
        var message = _form.Validate();
        ShowError(message);
        if (message != null) return;
        if (IsVisible) DialogResult = true;
        else Created = true;
    }

    /// <summary>Vrai si la saisie a été acceptée hors affichage modal (tests).</summary>
    internal bool Created { get; private set; }
}
