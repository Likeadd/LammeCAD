using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>
/// Fenêtre d'aide : pages installées (<c>docs/user/&lt;langue&gt;</c>) à gauche, page choisie à droite, recherche dans toutes les pages. Les liens entre
/// pages restent dans la fenêtre ; seules les adresses https s'ouvrent dans le navigateur. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class HelpWindow : Window
{
    /// <summary>Taille maximale d'une page lue (fichiers installés, modifiables sur le disque).</summary>
    private const long MaxPageBytes = 2 * 1024 * 1024;

    private static HelpWindow? _current;

    private readonly string _directory;
    private readonly Action<string> _openExternal;
    private readonly Dictionary<string, string> _pages;
    private readonly FlowDocumentScrollViewer _viewer = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _none = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8, 10, 0), Visibility = Visibility.Collapsed };

    internal ListBox Pages { get; } = new();
    internal TextBox Search { get; } = new();
    internal string? CurrentPage { get; private set; }
    internal FlowDocument? Document => _viewer.Document;

    /// <summary>Une seule fenêtre d'aide : déjà ouverte sur le même dossier, elle change de page.</summary>
    internal static void ShowSingle(string path, Window? owner, Action<string> openExternal)
    {
        var dir = Path.GetDirectoryName(path)!;
        if (_current != null && !string.Equals(_current._directory, dir, StringComparison.OrdinalIgnoreCase)) _current.Close();
        if (_current == null)
        {
            _current = new HelpWindow(dir, openExternal) { Owner = owner };
            _current.Closed += (_, _) => _current = null;
            _current.Show();
        }
        else _current.Activate();
        _current.Open(Path.GetFileName(path));
    }

    internal HelpWindow(string directory, Action<string> openExternal)
    {
        _directory = directory;
        _openExternal = openExternal;
        _pages = Directory.EnumerateFiles(directory, "*.md").Take(500).Where(f => new FileInfo(f).Length <= MaxPageBytes)
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllText, StringComparer.OrdinalIgnoreCase);

        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("help.window.title");
        Width = 1040; Height = 760; MinWidth = 560; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");

        var label = Visuals.Muted(Text.Get("help.window.search"));
        label.Margin = new Thickness(2, 0, 0, 4);
        AutomationProperties.SetName(Search, Text.Get("help.window.search"));
        Search.TextChanged += (_, _) => FillPages();
        AutomationProperties.SetName(Pages, Text.Get("help.window.pages"));
        Pages.BorderThickness = new Thickness(0);
        Pages.Background = Brushes.Transparent;
        Pages.Margin = new Thickness(0, 10, 0, 0);
        Pages.ItemContainerStyle = (Style)Resources["Modern.NavItem"];
        ScrollViewer.SetHorizontalScrollBarVisibility(Pages, ScrollBarVisibility.Disabled);
        Pages.SelectionChanged += (_, _) => { if (Pages.SelectedItem is ListBoxItem { Tag: string page } && page != CurrentPage) Open(page); };

        var side = new DockPanel { Width = 250, Margin = new Thickness(16, 16, 8, 16) };
        foreach (var top in new UIElement[] { label, Search, _none })
        {
            DockPanel.SetDock(top, Dock.Top);
            side.Children.Add(top);
        }
        side.Children.Add(Pages);
        var sheet = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 16, 16, 16), Child = _viewer, ClipToBounds = true };
        sheet.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        AutomationProperties.SetName(_viewer, Title);
        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(sheet);
        Content = root;
        FillPages();
    }

    /// <summary>Titre d'une page : son premier titre, à défaut le nom du fichier.</summary>
    private static string TitleOf(string file, string text) =>
        HelpMarkdown.Parse(text).FirstOrDefault(b => b.Kind == HelpBlockKind.Heading) is { } h ? string.Concat(h.Spans.Select(s => s.Text)) : Path.GetFileNameWithoutExtension(file);

    /// <summary>Ordre des pages : celui du sommaire (liens de <c>index.md</c>), puis les autres.</summary>
    private IEnumerable<string> Ordered()
    {
        var linked = _pages.TryGetValue("index.md", out var index)
            ? HelpMarkdown.Parse(index).SelectMany(b => b.Spans).Select(s => s.Link?.Split('#')[0]).OfType<string>().Where(_pages.ContainsKey)
            : Enumerable.Empty<string>();
        return new[] { "index.md" }.Where(_pages.ContainsKey).Concat(linked).Concat(_pages.Keys.OrderBy(k => k, StringComparer.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void FillPages()
    {
        var query = Search.Text.Trim();
        var shown = query.Length == 0 ? Ordered() : HelpSearch.Find(_pages, query).Select(h => h.File).Distinct(StringComparer.OrdinalIgnoreCase);
        Pages.Items.Clear();
        foreach (var page in shown)
        {
            var title = TitleOf(page, _pages[page]);
            var item = new ListBoxItem { Tag = page, Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap } };
            AutomationProperties.SetName(item, title);
            Pages.Items.Add(item);
            if (string.Equals(page, CurrentPage, StringComparison.OrdinalIgnoreCase)) Pages.SelectedItem = item;
        }
        _none.Text = Text.Format("help.window.none", query);
        _none.Visibility = Pages.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Affiche une page installée ; un nom inconnu est ignoré (aucun chemin n'est ouvert).</summary>
    internal bool Open(string page)
    {
        if (!_pages.TryGetValue(page, out var text)) return false;
        CurrentPage = page;
        _viewer.Document = Render(HelpMarkdown.Parse(text));
        Pages.SelectedItem = Pages.Items.OfType<ListBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, page, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    /// <summary>Lien d'une page : autre page installée, ou adresse https dans le navigateur ; le reste est ignoré.</summary>
    internal void Follow(string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) _openExternal(uri.AbsoluteUri);
        else Open(link.Split('#')[0]);
    }

    // ---------- rendu ----------

    private FlowDocument Render(IReadOnlyList<HelpBlock> blocks)
    {
        var doc = new FlowDocument { PagePadding = new Thickness(32, 26, 32, 32), TextAlignment = TextAlignment.Left, LineHeight = 21, ColumnWidth = double.PositiveInfinity };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Volt.Text");
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "Volt.FontFamily");
        doc.FontSize = FontSize + 1;
        foreach (var b in blocks) doc.Blocks.Add(BlockOf(b));
        return doc;
    }

    private Block BlockOf(HelpBlock b)
    {
        if (b.Kind == HelpBlockKind.Table) return TableOf(b.Rows!);
        var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
        switch (b.Kind)
        {
            case HelpBlockKind.Heading:
                p.FontSize = b.Level switch { 1 => 26, 2 => 19, _ => 16 };
                p.LineHeight = p.FontSize * 1.3;
                p.FontWeight = FontWeights.SemiBold;
                p.Margin = new Thickness(0, b.Level == 1 ? 0 : 18, 0, 8);
                break;
            case HelpBlockKind.Bullet or HelpBlockKind.Numbered:
                // retrait suspendu : la puce ou le numéro dans la marge, sans imbriquer de listes
                p.Margin = new Thickness(26 + 20 * b.Level, 0, 0, 7);
                p.TextIndent = -20;
                p.Inlines.Add(new Run(b.Kind == HelpBlockKind.Bullet ? "•\u2002" : b.Number.ToString(Text.Current) + ".\u2002"));
                break;
            case HelpBlockKind.Code:
                p.Padding = new Thickness(12, 8, 12, 8);
                p.SetResourceReference(System.Windows.Documents.Block.BackgroundProperty, "Volt.Field");
                break;
        }
        AddSpans(p.Inlines, b.Spans);
        return p;
    }

    private void AddSpans(InlineCollection target, IReadOnlyList<HelpSpan> spans)
    {
        foreach (var s in spans)
        {
            var run = new Run(s.Text);
            if (s.Bold) run.FontWeight = FontWeights.SemiBold;
            if (s.Code) run.FontFamily = new FontFamily("Consolas");
            if (s.Link is not { } link) { target.Add(run); continue; }
            var a = new Hyperlink(run);
            a.SetResourceReference(TextElement.ForegroundProperty, "Volt.Highlight");
            a.Click += (_, _) => Follow(link);
            target.Add(a);
        }
    }

    private Table TableOf(IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpSpan>>> rows)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 14) };
        var group = new TableRowGroup();
        for (int r = 0; r < rows.Count; r++)
        {
            var row = new TableRow();
            if (r == 0) row.FontWeight = FontWeights.SemiBold;
            foreach (var spans in rows[r])
            {
                var p = new Paragraph();
                AddSpans(p.Inlines, spans);
                var cell = new TableCell(p) { Padding = new Thickness(0, 6, 14, 6), BorderThickness = new Thickness(0, 0, 0, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Volt.Border");
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }
}
