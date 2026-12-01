using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Aide-mémoire des raccourcis EFFECTIFS (redéfinitions comprises), par menu, imprimable (noir sur blanc quel que soit le thème). Touche Maj+F1.</summary>
public sealed class ShortcutSheetWindow : Window
{
    private readonly MainViewModel _main;

    internal FlowDocumentScrollViewer Viewer { get; } = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    public ShortcutSheetWindow(MainViewModel main)
    {
        _main = main;
        Title = Text.Get("keys.sheet.title");
        Width = 640; Height = 720; MinWidth = 420; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Text.Get("keys.sheet.title"));
        var doc = BuildDocument(main, forPrint: false);
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Volt.Text");
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "Volt.FontFamily");
        Viewer.Document = doc;
        Viewer.SetResourceReference(BackgroundProperty, "Volt.Surface");
        AutomationProperties.SetName(Viewer, Text.Get("keys.sheet.title"));
        var print = new Button { Content = Text.Get("keys.sheet.print"), Padding = new Thickness(8, 2, 8, 2), MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(print, Text.Get("keys.sheet.print"));
        print.Click += (_, _) => Print();
        var close = new Button { Content = Text.Get("set.close"), Padding = new Thickness(8, 2, 8, 2), MinWidth = 80, IsCancel = true };
        AutomationProperties.SetName(close, Text.Get("set.close"));
        close.Click += (_, _) => Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { print, close } };
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(Viewer);
        Content = root;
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
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            table.Columns.Add(new TableColumn { Width = new GridLength(190) });
            var rows = new TableRowGroup();
            foreach (var e in group.Entries)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(e.Title)) { Margin = new Thickness(0, 1, 0, 1) }));
                row.Cells.Add(new TableCell(new Paragraph(new Run(e.Shortcut)) { Margin = new Thickness(0, 1, 0, 1), FontFamily = new System.Windows.Media.FontFamily("Consolas") }));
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
