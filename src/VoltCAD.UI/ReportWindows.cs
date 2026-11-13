using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VoltCAD.Domain.Navigation;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>Fabrique de grilles en lecture seule pour les fenêtres P6 (colonnes liées aux listes de textes des ViewModels).</summary>
internal static class GridKit
{
    public static DataGrid Grid(System.Collections.IEnumerable? items = null) => new() { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = items, SelectionMode = DataGridSelectionMode.Extended };

    /// <summary>Colonnes dynamiques : une par en-tête, liée à <c>Cells[i]</c>.</summary>
    public static void Cells(DataGrid g, IReadOnlyList<string> headers)
    {
        g.Columns.Clear();
        for (int i = 0; i < headers.Count; i++)
            g.Columns.Add(new DataGridTextColumn { Header = headers[i], Binding = new Binding($"Cells[{i}]") });
    }

    public static void Columns(DataGrid g, params (string Header, string Path)[] cols)
    {
        foreach (var (h, path) in cols) g.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(path) });
    }

    /// <summary>Lignes en erreur (rouge), à vérifier (orange), groupes et totaux (gras).</summary>
    public static void StyleRows(DataGrid g)
    {
        var style = new Style(typeof(DataGridRow));
        void Trigger(string prop, Action<DataTrigger> set)
        {
            var t = new DataTrigger { Binding = new Binding(prop), Value = true };
            set(t);
            style.Triggers.Add(t);
        }
        Trigger(nameof(PreviewRow.IsWarning), t => t.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xFF, 0xF0, 0xC8)))));
        Trigger(nameof(PreviewRow.IsError), t => t.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0xC8)))));
        Trigger(nameof(PreviewRow.IsSummary), t => t.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold)));
        g.RowStyle = style;
    }

    public static TextBlock Notice(string path)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2), Foreground = Brushes.DarkOrange, FontWeight = FontWeights.SemiBold };
        t.SetBinding(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    public static TextBlock Bound(string path)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2) };
        t.SetBinding(TextBlock.TextProperty, new Binding(path));
        return t;
    }

    public static Button Btn(string text, Action click, ICommand? command = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(2), Padding = new Thickness(8, 2, 8, 2), Command = command };
        if (command == null) b.Click += (_, _) => click();
        return b;
    }

    public static TextBox Field(string path, double width)
    {
        var t = new TextBox { Width = width, Margin = new Thickness(2) };
        t.SetBinding(TextBox.TextProperty, new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Mode = BindingMode.TwoWay });
        return t;
    }
}

/// <summary>Rapports : choix du modèle, aperçu, export, insertion en folios, comparaison de nomenclature. Logique dans <see cref="ReportsViewModel"/>.</summary>
public sealed class ReportsWindow : Window
{
    public ReportsWindow(MainViewModel vm)
    {
        var p = vm.ReportPanel;
        Title = "Rapports et nomenclature";
        Width = 1100; Height = 700;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var combo = new ComboBox { DisplayMemberPath = nameof(Domain.Reports.ReportDefinition.Title), MinWidth = 280, Margin = new Thickness(2) };
        void Fill() { combo.ItemsSource = p.Templates.Concat(p.Loaded).ToList(); combo.SelectedItem = ((IEnumerable<Domain.Reports.ReportDefinition>)combo.ItemsSource).FirstOrDefault(d => d.Key == p.Definition.Key); }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Domain.Reports.ReportDefinition d && d.Key != p.Definition.Key) vm.Guard(() => p.Select(d));
        };
        p.Loaded.CollectionChanged += (_, _) => Fill();

        var tools = new WrapPanel { Margin = new Thickness(4) };
        tools.Children.Add(new TextBlock { Text = "Rapport :", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(combo);
        tools.Children.Add(GridKit.Btn("Actualiser", () => vm.Guard(p.Run)));
        tools.Children.Add(GridKit.Btn("Charger une définition…", () => { }, vm.Cmd["report.definition.load"]));
        tools.Children.Add(GridKit.Btn("Exporter…", () => { }, vm.Cmd["report.export"]));
        tools.Children.Add(GridKit.Btn("Insérer dans des folios", () => { }, vm.Cmd["report.insert"]));

        var warning = new TextBlock { Text = p.Warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2), Foreground = Brushes.Firebrick };

        var rows = GridKit.Grid(p.Rows);
        GridKit.StyleRows(rows);
        void Headers() => GridKit.Cells(rows, p.Headers);
        p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ReportsViewModel.Headers)) Headers(); };

        var preview = new DockPanel();
        var status = GridKit.Bound(nameof(ReportsViewModel.Status));
        DockPanel.SetDock(status, Dock.Bottom);
        preview.Children.Add(status);
        preview.Children.Add(rows);

        var diff = GridKit.Grid(p.Diff);
        GridKit.Columns(diff, ("Référence", nameof(DiffRow.Reference)), ("Écart", nameof(DiffRow.Kind)), ("Quantité avant", nameof(DiffRow.OldQuantity)),
            ("Quantité après", nameof(DiffRow.NewQuantity)), ("Écart de prix", nameof(DiffRow.DeltaTotal)), ("Repères", nameof(DiffRow.Tags)));
        var cmpTools = new WrapPanel { Margin = new Thickness(4) };
        cmpTools.Children.Add(GridKit.Btn("Mémoriser la référence", () => { }, vm.Cmd["report.bom.reference"]));
        cmpTools.Children.Add(GridKit.Btn("Comparer à la référence", () => vm.Guard(p.Compare)));
        var cmpSummary = GridKit.Bound(nameof(ReportsViewModel.DiffSummary));
        var cmp = new DockPanel();
        DockPanel.SetDock(cmpTools, Dock.Top);
        DockPanel.SetDock(cmpSummary, Dock.Top);
        cmp.Children.Add(cmpTools);
        cmp.Children.Add(cmpSummary);
        cmp.Children.Add(diff);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Aperçu", Content = preview });
        tabs.Items.Add(new TabItem { Header = "Comparaison de nomenclature", Content = cmp });

        var head = new StackPanel { Children = { tools, GridKit.Notice(nameof(ReportsViewModel.Notice)), warning } };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(tabs);
        Content = root;
        Loaded += (_, _) => { vm.Guard(p.Run); Fill(); Headers(); };
    }
}

/// <summary>Explorateur de données : listes, recherche, tri par colonne, double-clic = navigation, modification en masse avec aperçu.</summary>
public sealed class ExplorerWindow : Window
{
    public ExplorerWindow(MainViewModel vm)
    {
        var p = vm.ExplorerPanel;
        Title = "Explorateur de données";
        Width = 1150; Height = 740;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new ComboBox { ItemsSource = ExplorerViewModel.Lists, MinWidth = 150, Margin = new Thickness(2) };
        list.ItemTemplate = new DataTemplate { VisualTree = Label() };
        list.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(ExplorerViewModel.SelectedList)) { Mode = BindingMode.TwoWay });
        var search = GridKit.Field(nameof(ExplorerViewModel.Search), 240);
        var top = new WrapPanel { Margin = new Thickness(4) };
        top.Children.Add(new TextBlock { Text = "Liste :", VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(list);
        top.Children.Add(new TextBlock { Text = "Recherche :", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        top.Children.Add(search);

        var grid = GridKit.Grid(p.Rows);
        GridKit.StyleRows(grid);
        p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExplorerViewModel.Headers)) GridKit.Cells(grid, p.Headers); };
        grid.SelectionChanged += (_, _) => p.SelectedRows = grid.SelectedItems.Cast<PreviewRow>().ToList();
        grid.Sorting += (_, e) => { e.Handled = true; vm.Guard(() => p.SortBy(e.Column.DisplayIndex)); };
        grid.MouseDoubleClick += (_, _) => { if (grid.SelectedItem is PreviewRow r) vm.Guard(() => p.Open(r)); };

        var field = new ComboBox { IsEditable = true, ItemsSource = p.BulkFields, Width = 160, Margin = new Thickness(2) };
        field.SetBinding(ComboBox.TextProperty, new Binding(nameof(ExplorerViewModel.BulkField)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        var bulk = new WrapPanel { Margin = new Thickness(4) };
        bulk.Children.Add(new TextBlock { Text = "Modifier en masse — champ :", VerticalAlignment = VerticalAlignment.Center });
        bulk.Children.Add(field);
        bulk.Children.Add(new TextBlock { Text = "valeur :", VerticalAlignment = VerticalAlignment.Center });
        bulk.Children.Add(GridKit.Field(nameof(ExplorerViewModel.BulkValue), 200));
        bulk.Children.Add(GridKit.Btn("Aperçu", () => vm.Guard(p.PlanBulk)));
        bulk.Children.Add(GridKit.Btn("Appliquer", () => vm.Guard(p.ApplyBulk)));
        var plan = new ListBox { ItemsSource = p.PlanLines, Height = 130 };
        var status = GridKit.Bound(nameof(ExplorerViewModel.Status));
        var bottom = new StackPanel { Children = { bulk, plan, status } };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(grid);
        Content = root;
        Loaded += (_, _) => { vm.Guard(p.Refresh); GridKit.Cells(grid, p.Headers); };
    }

    private static FrameworkElementFactory Label()
    {
        var f = new FrameworkElementFactory(typeof(TextBlock));
        f.SetBinding(TextBlock.TextProperty, new Binding { Converter = new LabelConverter() });
        return f;
    }

    private sealed class LabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => ExplorerViewModel.Label((ExplorerList)value);
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }
}

/// <summary>Catalogue d'articles : recherche, édition, vérification, mise à jour des références du projet, liaison des canaux (lecture seule).</summary>
public sealed class CatalogWindow : Window
{
    public CatalogWindow(MainViewModel vm)
    {
        var p = vm.CatalogPanel;
        Title = "Catalogue d'articles";
        Width = 1200; Height = 760;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var tools = new WrapPanel { Margin = new Thickness(4) };
        tools.Children.Add(new TextBlock { Text = "Recherche :", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Field(nameof(CatalogViewModel.Text), 200));
        tools.Children.Add(new TextBlock { Text = "Famille :", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Field(nameof(CatalogViewModel.Family), 110));
        tools.Children.Add(new TextBlock { Text = "Fabricant :", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Field(nameof(CatalogViewModel.Manufacturer), 110));
        tools.Children.Add(new TextBlock { Text = "Fournisseur :", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Field(nameof(CatalogViewModel.Supplier), 110));
        var obsolete = new CheckBox { Content = "Obsolètes", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        obsolete.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(CatalogViewModel.IncludeObsolete)) { Mode = BindingMode.TwoWay });
        tools.Children.Add(obsolete);
        tools.Children.Add(GridKit.Btn("Rechercher", () => vm.Guard(p.Search)));

        var actions = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[] { ("catalog.new", "Nouvel article"), ("catalog.edit", "Modifier"), ("catalog.delete", "Supprimer"), ("catalog.import", "Importer…"), ("catalog.export", "Exporter…") })
            actions.Children.Add(GridKit.Btn(text, () => { }, vm.Cmd[id]));
        actions.Children.Add(GridKit.Btn("Affecter à la sélection", () => vm.Registry.Execute("component.article.assign", p.Selected?.Reference)));

        var articles = GridKit.Grid(p.Articles);
        articles.SelectionMode = DataGridSelectionMode.Single;
        GridKit.Columns(articles, ("Référence", nameof(ArticleRow.Reference)), ("Désignation", nameof(ArticleRow.Designation)), ("Fabricant", nameof(ArticleRow.Manufacturer)),
            ("Famille", nameof(ArticleRow.Family)), ("Fournisseur", nameof(ArticleRow.Supplier)), ("Unité", nameof(ArticleRow.Unit)), ("Prix", nameof(ArticleRow.Price)), ("État", nameof(ArticleRow.State)));
        articles.SelectionChanged += (_, _) => p.Selected = articles.SelectedItem as ArticleRow;
        var list = new DockPanel();
        var listHead = new StackPanel { Children = { tools, actions } };
        DockPanel.SetDock(listHead, Dock.Top);
        var listStatus = GridKit.Bound(nameof(CatalogViewModel.Status));
        DockPanel.SetDock(listStatus, Dock.Bottom);
        list.Children.Add(listHead);
        list.Children.Add(listStatus);
        list.Children.Add(articles);

        var issues = GridKit.Grid(p.Issues);
        GridKit.Columns(issues, ("Problème", nameof(ArticleIssueRow.Kind)), ("Objet", nameof(ArticleIssueRow.Subject)), ("Détail", nameof(ArticleIssueRow.Detail)));
        var check = Tab(GridKit.Btn("Vérifier le projet", () => vm.Guard(p.Check)), nameof(CatalogViewModel.CheckStatus), issues);

        var changes = GridKit.Grid(p.PlanRows);
        GridKit.Columns(changes, ("Objet", nameof(UpdateRow.Subject)), ("Référence actuelle", nameof(UpdateRow.Old)), ("Nouvelle référence", nameof(UpdateRow.New)));
        var planIssues = GridKit.Grid(p.PlanIssues);
        GridKit.Columns(planIssues, ("Problème", nameof(ArticleIssueRow.Kind)), ("Objet", nameof(ArticleIssueRow.Subject)), ("Détail", nameof(ArticleIssueRow.Detail)));
        var planBody = new Grid();
        planBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        planBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(planIssues, 1);
        planBody.Children.Add(changes);
        planBody.Children.Add(planIssues);
        var planButtons = new WrapPanel { Children = { GridKit.Btn("Calculer l'aperçu", () => vm.Guard(p.PlanUpdate)), GridKit.Btn("Appliquer", () => vm.Guard(() => vm.Log($"Mise à jour : {p.ApplyUpdate()} entité(s)."))) } };
        var update = Tab(planButtons, nameof(CatalogViewModel.PlanStatus), planBody);

        var channels = GridKit.Grid(p.Channels);
        GridKit.Columns(channels, ("Nature", nameof(ChannelRow.Kind)), ("Objet", nameof(ChannelRow.Subject)), ("Article", nameof(ChannelRow.Article)), ("Canal", nameof(ChannelRow.Channel)), ("Nombre / détail", nameof(ChannelRow.Count)));
        var link = Tab(GridKit.Btn("Lier les canaux", () => vm.Guard(p.LinkChannels)), nameof(CatalogViewModel.ChannelStatus), channels);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Articles", Content = list });
        tabs.Items.Add(new TabItem { Header = "Vérification", Content = check });
        tabs.Items.Add(new TabItem { Header = "Mise à jour du projet", Content = update });
        tabs.Items.Add(new TabItem { Header = "Canaux", Content = link });

        var root = new DockPanel();
        var notice = GridKit.Notice(nameof(CatalogViewModel.Notice));
        DockPanel.SetDock(notice, Dock.Top);
        root.Children.Add(notice);
        root.Children.Add(tabs);
        Content = root;
        Loaded += (_, _) => vm.Guard(p.Refresh);
    }


    private static DockPanel Tab(UIElement buttons, string statusPath, UIElement body)
    {
        var d = new DockPanel();
        var status = GridKit.Bound(statusPath);
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(status, Dock.Top);
        d.Children.Add(buttons);
        d.Children.Add(status);
        d.Children.Add(body);
        return d;
    }
}

/// <summary>« Aller à » : saisie, liste de cibles, Entrée ou double-clic pour y aller.</summary>
public sealed class GoToWindow : Window
{
    public GoToWindow(MainViewModel vm)
    {
        var p = vm.GoToPanel;
        Title = "Aller à";
        Width = 620; Height = 460;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var input = GridKit.Field(nameof(GoToViewModel.Text), 580);
        var results = GridKit.Grid(p.Results);
        results.SelectionMode = DataGridSelectionMode.Single;
        GridKit.Columns(results, ("Nature", nameof(TargetRow.Kind)), ("Élément", nameof(TargetRow.Label)));
        input.TextChanged += (_, _) => vm.Guard(p.Search);

        void Go()
        {
            if ((results.SelectedItem ?? results.Items.Cast<object>().FirstOrDefault()) is not TargetRow row) return;
            if (p.Open(row)) Close();
            else vm.Ui.Warn("Cet élément n'est plus dans le projet : relancez la recherche.");
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        results.MouseDoubleClick += (_, _) => Go();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var head = new StackPanel { Children = { new TextBlock { Text = p.Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) }, input } };
        var status = GridKit.Bound(nameof(GoToViewModel.Status));
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(status);
        root.Children.Add(results);
        Content = root;
        Loaded += (_, _) => input.Focus();
    }
}
