using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Aide-mémoire des raccourcis EFFECTIFS (redéfinitions comprises) : une carte par menu, touches dessinées en touches de clavier, recherche par commande ou par
/// touche ; imprimable (document noir sur blanc quel que soit le thème). Touche Maj+F1. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class ShortcutSheetWindow : Window
{
    private readonly MainViewModel _main;
    private readonly WrapPanel _cards = new();
    private readonly TextBlock _empty = new() { Margin = new Thickness(4, 20, 0, 0), Visibility = Visibility.Collapsed };
    private readonly List<(Border Card, List<(FrameworkElement Row, string Text)> Rows)> _groups = new();

    internal TextBox Search { get; } = new() { Width = 280 };
    /// <summary>Cartes visibles (une par menu ayant au moins une commande correspondant à la recherche).</summary>
    internal IReadOnlyList<Border> VisibleCards => _groups.Where(g => g.Card.Visibility == Visibility.Visible).Select(g => g.Card).ToList();
    internal int VisibleRows => _groups.Sum(g => g.Card.Visibility == Visibility.Visible ? g.Rows.Count(r => r.Row.Visibility == Visibility.Visible) : 0);

    public ShortcutSheetWindow(MainViewModel main)
    {
        _main = main;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("keys.sheet.title");
        Width = 1080; Height = 740; MinWidth = 560; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");

        var title = Visuals.Title(Title, 22);
        title.Margin = new Thickness(12, 0, 0, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(Search, Text.Get("keys.sheet.search"));
        Search.TextChanged += (_, _) => Filter();
        var placeholder = new TextBlock { Text = Text.Get("keys.sheet.search"), IsHitTestVisible = false, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        Search.TextChanged += (_, _) => placeholder.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Grid { Children = { Search, placeholder } };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(searchBox, Dock.Right);
        head.Children.Add(searchBox);
        head.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { StartWindow.Logo(28), title } });
        var sub = Visuals.Muted(Text.Get("keys.sheet.sub"), wrap: true);
        sub.Margin = new Thickness(0, 0, 0, 16);
        _empty.Text = Text.Get("keys.sheet.none");
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");

        foreach (var group in ShortcutsDoc.Sheet(main.Registry)) _cards.Children.Add(Card(group));

        Button Make(string key, string style, bool cancel = false)
        {
            var b = new Button { Content = Text.Get(key), Padding = new Thickness(16, 7, 16, 7), MinWidth = 100, Margin = new Thickness(10, 0, 0, 0), IsCancel = cancel };
            b.Style = (Style)Resources[style];
            AutomationProperties.SetName(b, Text.Get(key));
            return b;
        }
        var customize = Make("keys.sheet.customize", "Modern.Outline");
        customize.Margin = new Thickness(0);
        customize.Click += (_, _) => { Close(); _main.Registry.Execute("env.shortcuts.config"); };
        var print = Make("keys.sheet.print", "Modern.Outline");
        print.Click += (_, _) => Print();
        var close = Make("set.close", "Modern.Primary", cancel: true);
        close.Click += (_, _) => Close();
        var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { print, close } };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { customize } });

        var body = new StackPanel { Children = { _cards, _empty } };
        var root = new DockPanel { Margin = new Thickness(28, 24, 28, 20) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(sub, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(sub);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = root;
        Loaded += (_, _) => Search.Focus();
    }

    private Border Card(ShortcutsDoc.SheetGroup group)
    {
        var rows = new List<(FrameworkElement, string)>();
        var stack = new StackPanel();
        var header = new TextBlock { Text = group.Menu, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 8) };
        stack.Children.Add(header);
        foreach (var e in group.Entries)
        {
            var shown = LammeCAD.Application.Commands.ShortcutRules.Display(e.Shortcut);
            var keys = Keys(shown);
            var name = new TextBlock { Text = e.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = e.Title, Margin = new Thickness(0, 0, 10, 0) };
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            DockPanel.SetDock(keys, Dock.Right);
            row.Children.Add(keys);
            row.Children.Add(name);
            AutomationProperties.SetName(row, $"{e.Title} : {shown}");
            stack.Children.Add(row);
            rows.Add((row, (e.Title + " " + shown).ToLowerInvariant()));
        }
        var card = Visuals.Card(stack, new Thickness(16, 14, 16, 12));
        card.Width = 318;
        card.Margin = new Thickness(0, 0, 14, 14);
        card.VerticalAlignment = VerticalAlignment.Top;
        _groups.Add((card, rows));
        return card;
    }

    /// <summary>Raccourci affiché en touches : « Ctrl+Maj+S » → [Ctrl] [Maj] [S] ; accords séparés par une virgule ; la touche « + » elle-même est conservée.</summary>
    internal static StackPanel Keys(string shown)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chords = shown.Split(", ", StringSplitOptions.RemoveEmptyEntries);
        for (int c = 0; c < chords.Length; c++)
        {
            if (c > 0) panel.Children.Add(new TextBlock { Text = Text.Get("keys.sheet.then"), Margin = new Thickness(4, 0, 4, 0), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            foreach (var key in KeyParts(chords[c])) panel.Children.Add(Cap(key));
        }
        return panel;
    }

    internal static List<string> KeyParts(string chord)
    {
        var parts = new List<string>();
        var current = "";
        for (int i = 0; i < chord.Length; i++)
        {
            char ch = chord[i];
            if (ch == '+' && current.Length > 0) { parts.Add(current); current = ""; }
            else current += ch;
        }
        if (current.Length > 0) parts.Add(current);
        return parts;
    }

    private static Border Cap(string key)
    {
        var text = new TextBlock { Text = key, FontSize = 11, FontWeight = FontWeights.SemiBold };
        var cap = new Border { Child = text, MinWidth = 22, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1, 1, 1, 2) };
        text.HorizontalAlignment = HorizontalAlignment.Center;
        cap.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        cap.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        return cap;
    }

    private void Filter()
    {
        var q = Search.Text.Trim().ToLowerInvariant();
        foreach (var (card, rows) in _groups)
        {
            int shown = 0;
            foreach (var (row, text) in rows)
            {
                bool on = q.Length == 0 || text.Contains(q);
                row.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (on) shown++;
            }
            card.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        _empty.Visibility = VisibleCards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Document de l'aide-mémoire : titre, un tableau (commande, raccourci) par menu. <paramref name="forPrint"/> : aucune couleur imposée (impression noir sur blanc).</summary>
    internal static FlowDocument BuildDocument(MainViewModel main, bool forPrint)
    {
        var doc = new FlowDocument { PagePadding = new Thickness(40), FontSize = forPrint ? 11 : 13 };
        doc.Blocks.Add(new Paragraph(new Run(Text.Get("keys.sheet.title"))) { FontSize = forPrint ? 18 : 20, FontWeight = FontWeights.Bold });
        foreach (var group in ShortcutsDoc.Sheet(main.Registry))
        {
            doc.Blocks.Add(new Paragraph(new Run(group.Menu)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2), KeepWithNext = true });
            var table = new Table { CellSpacing = 0 };
            table.Columns.Add(new TableColumn());   // largeur automatique : une colonne « * » s'effondre dans un FlowDocument
            table.Columns.Add(new TableColumn { Width = new GridLength(190) });
            var rows = new TableRowGroup();
            foreach (var e in group.Entries)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(e.Title)) { Margin = new Thickness(0, 1, 0, 1) }));
                row.Cells.Add(new TableCell(new Paragraph(new Run(LammeCAD.Application.Commands.ShortcutRules.Display(e.Shortcut))) { Margin = new Thickness(0, 1, 0, 1), FontFamily = new System.Windows.Media.FontFamily("Consolas") }));
                rows.Rows.Add(row);
            }
            table.RowGroups.Add(rows);
            doc.Blocks.Add(table);
        }
        return doc;
    }

    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var doc = BuildDocument(_main, forPrint: true);
        doc.PageHeight = dialog.PrintableAreaHeight;
        doc.PageWidth = dialog.PrintableAreaWidth;
        doc.ColumnWidth = dialog.PrintableAreaWidth;
        dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, Text.Get("keys.sheet.title"));
    }
}
