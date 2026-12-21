using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Microsoft.Win32;

namespace LammeCAD.UI;

/// <summary>
/// Dialogue « Nouveau projet » : formulaire (nom, client, emplacement), tuiles de modèles, aperçu du projet à droite (feuille avec cartouche, fichier créé).
/// Remplit un <see cref="NewProjectForm"/> ; la création elle-même reste dans le modèle de vue. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class NewProjectWindow : Window
{
    private readonly NewProjectForm _form;
    private readonly List<(Button Tile, Border Frame, string Id)> _tiles = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _previewName = new() { FontWeight = FontWeights.SemiBold, FontSize = 9, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _previewClient = new() { FontSize = 7, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _summaryTemplate = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summaryPath = new() { TextWrapping = TextWrapping.Wrap };

    internal TextBox NameBox { get; } = new();
    internal TextBox ClientBox { get; } = new();
    internal TextBox FolderBox { get; } = new();
    internal Button CreateButton { get; } = new() { IsDefault = true, MinWidth = 140, Padding = new Thickness(16, 7, 16, 7) };
    internal IReadOnlyList<Button> TemplateTiles => _tiles.Select(t => t.Tile).ToList();
    internal string ErrorText => _error.Text;

    public NewProjectWindow(NewProjectForm form)
    {
        _form = form;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("newproj.title");
        Width = 920; Height = 640; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResize;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");

        NameBox.Text = form.Name;
        ClientBox.Text = form.Client;
        FolderBox.Text = form.Folder;
        foreach (var box in new[] { NameBox, ClientBox, FolderBox }) box.TextChanged += (_, _) => Sync();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        var left = FormColumn();
        var right = PreviewColumn();
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Content = grid;

        Select(form.Templates.Any(t => t.Id == form.TemplateId) ? form.TemplateId : form.Templates.FirstOrDefault().Id ?? "");
        Sync();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private FrameworkElement FormColumn()
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(StartWindow.Logo(28));
        var title = Visuals.Title(Text.Get("newproj.title"), 22);
        title.Margin = new Thickness(12, 0, 0, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        var sub = Visuals.Muted(Text.Get("newproj.sub"), wrap: true);
        sub.Margin = new Thickness(0, 0, 0, 18);

        var browse = new Button { Content = Text.Get("newproj.browse"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0) };
        browse.Style = (Style)Resources["Modern.Outline"];
        AutomationProperties.SetName(browse, Text.Get("newproj.browse"));
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = Text.Get("newproj.location") };
            if (Directory.Exists(FolderBox.Text.Trim())) dlg.InitialDirectory = FolderBox.Text.Trim();
            if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
        };
        var folderRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        folderRow.Children.Add(browse);
        AutomationProperties.SetName(FolderBox, Text.Get("newproj.location"));
        folderRow.Children.Add(FolderBox);

        var tiles = new WrapPanel { Margin = new Thickness(-4, 0, 0, 0) };
        foreach (var (id, label) in _form.Templates) tiles.Children.Add(TemplateTile(id, label));

        var cancel = new Button { Content = Text.Get("newproj.cancel"), IsCancel = true, MinWidth = 100, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 10, 0) };
        CreateButton.Content = Text.Get("newproj.create");
        AutomationProperties.SetName(CreateButton, Text.Get("newproj.create"));
        CreateButton.Click += (_, _) => Create();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, CreateButton } };

        var stack = new StackPanel
        {
            Children =
            {
                head, sub,
                Field("newproj.name", NameBox), Field("newproj.client", ClientBox), Field("newproj.location", folderRow),
                Visuals.Muted(Text.Get("newproj.location.hint"), wrap: true),
                Label("newproj.template", new Thickness(0, 18, 0, 6)), tiles, _error,
            },
        };
        var dock = new DockPanel { Margin = new Thickness(32, 28, 28, 22) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14) });
        return dock;
    }

    private TextBlock Label(string key, Thickness margin)
    {
        var label = new TextBlock { Text = Text.Get(key), FontWeight = FontWeights.SemiBold, Margin = margin };
        return label;
    }

    private FrameworkElement Field(string key, FrameworkElement input)
    {
        if (input is TextBox box) AutomationProperties.SetName(box, Text.Get(key));
        return new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { Label(key, new Thickness(0, 0, 0, 5)), input } };
    }

    private Button TemplateTile(string id, string label)
    {
        var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), Padding = new Thickness(10), Width = 120, Height = 86 };
        frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        var icon = Visuals.Icon(id.Length == 0 ? "dock.add" : "shell.template", 22, "Volt.Accent");
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        frame.Child = new StackPanel { Children = { icon, text } };
        var tile = new Button { Content = frame, Padding = new Thickness(0), Margin = new Thickness(4), Tag = id, ToolTip = label };
        tile.Style = (Style)Resources["Modern.Flat"];
        AutomationProperties.SetName(tile, label);
        tile.Click += (_, _) => Select(id);
        _tiles.Add((tile, frame, id));
        return tile;
    }

    private FrameworkElement PreviewColumn()
    {
        var caption = new TextBlock { Text = Text.Get("newproj.preview"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");

        // feuille A3 paysage stylisée : cadre, bandeau de repères, cartouche portant le nom et le client saisis
        var sheet = new Grid { Width = 252, Height = 178 };
        var paper = new Border { BorderThickness = new Thickness(1) };
        paper.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        paper.SetResourceReference(Border.BorderBrushProperty, "Volt.BorderStrong");
        sheet.Children.Add(paper);
        var frame = new Rectangle { Margin = new Thickness(8), StrokeThickness = 0.8 };
        frame.SetResourceReference(Shape.StrokeProperty, "Volt.TextMuted");
        sheet.Children.Add(frame);
        var lines = new Canvas { Margin = new Thickness(8) };
        for (int k = 0; k < 3; k++)
        {
            var bus = new Line { X1 = 24, X2 = 210, Y1 = 22 + 6 * k, Y2 = 22 + 6 * k, StrokeThickness = 1 };
            bus.SetResourceReference(Shape.StrokeProperty, "Volt.Accent");
            lines.Children.Add(bus);
        }
        for (int c = 0; c < 4; c++)
        {
            var drop = new Line { X1 = 44 + 46 * c, X2 = 44 + 46 * c, Y1 = 22, Y2 = 86, StrokeThickness = 1 };
            drop.SetResourceReference(Shape.StrokeProperty, "Volt.Accent");
            var box = new Rectangle { Width = 12, Height = 10, StrokeThickness = 1 };
            box.SetResourceReference(Shape.StrokeProperty, "Volt.Text");
            Canvas.SetLeft(box, 38 + 46 * c); Canvas.SetTop(box, 86);
            lines.Children.Add(drop);
            lines.Children.Add(box);
        }
        sheet.Children.Add(lines);
        var block = new Border { Width = 118, Height = 34, BorderThickness = new Thickness(0.8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(4, 2, 4, 2) };
        block.SetResourceReference(Border.BorderBrushProperty, "Volt.TextMuted");
        _previewClient.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        block.Child = new StackPanel { Children = { _previewName, _previewClient } };
        sheet.Children.Add(block);

        var templateLabel = Visuals.Muted(Text.Get("newproj.template"));
        var pathLabel = Visuals.Muted(Text.Get("newproj.file"));
        pathLabel.Margin = new Thickness(0, 10, 0, 0);
        _summaryPath.FontSize = 11;
        var info = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Children = { templateLabel, _summaryTemplate, pathLabel, _summaryPath } };

        var card = Visuals.Card(new StackPanel { Children = { caption, new Viewbox { Child = sheet, Stretch = System.Windows.Media.Stretch.Uniform, MaxWidth = 252 }, info } }, new Thickness(18));
        var column = new Border { Padding = new Thickness(0, 28, 28, 22), Child = card };
        return column;
    }

    private void Select(string id)
    {
        _form.TemplateId = id;
        foreach (var (_, frame, tileId) in _tiles)
        {
            bool on = tileId == id;
            frame.SetResourceReference(Border.BorderBrushProperty, on ? "Volt.Accent" : "Volt.Border");
        }
        Sync();
    }

    private void Sync()
    {
        _form.Name = NameBox.Text;
        _form.Client = ClientBox.Text;
        _form.Folder = FolderBox.Text;
        _previewName.Text = _form.Name.Trim().Length == 0 ? "—" : _form.Name.Trim();
        _previewClient.Text = _form.Client.Trim();
        _summaryTemplate.Text = _form.Templates.FirstOrDefault(t => t.Id == _form.TemplateId).Label ?? "";
        _summaryPath.Text = _form.TargetPath ?? Text.Get("newproj.file.none");
        if (_error.Visibility == Visibility.Visible) ShowError(_form.Validate());
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? "";
        _error.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Valide puis ferme ; une saisie refusée laisse la fenêtre ouverte avec le message sous le formulaire.</summary>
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
