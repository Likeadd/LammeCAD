using LammeCAD.Application.Localization;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Domain.Navigation;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Champ d'édition en masse : libellé traduit à l'écran, identifiant (« tag », « attr.x ») dans le modèle ; une saisie libre passe telle quelle.</summary>
internal sealed class BulkFieldLabel : IValueConverter
{
    public static string Of(string id) => Text.Get("bulk.field." + id) is var s && s != "bulk.field." + id ? s : id;
    public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => value is string id ? Of(id) : "";
    public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) =>
        value is string s ? BulkEdit.Fields.FirstOrDefault(f => Of(f) == s) ?? s : "";
}

/// <summary>Fabrique de grilles en lecture seule pour les fenêtres P6 (colonnes liées aux listes de textes des ViewModels).</summary>
internal static class GridKit
{
    public static DataGrid Grid(System.Collections.IEnumerable? items = null) => NumericColumns.Track(new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = items, SelectionMode = DataGridSelectionMode.Extended });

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
        Trigger(nameof(PreviewRow.IsWarning), t => { t.Setters.Add(new Setter(Control.BackgroundProperty, new System.Windows.DynamicResourceExtension("Volt.WarningBg"))); t.Setters.Add(new Setter(Control.ForegroundProperty, new System.Windows.DynamicResourceExtension("Volt.WarningText"))); });
        Trigger(nameof(PreviewRow.IsError), t => { t.Setters.Add(new Setter(Control.BackgroundProperty, new System.Windows.DynamicResourceExtension("Volt.ErrorBg"))); t.Setters.Add(new Setter(Control.ForegroundProperty, new System.Windows.DynamicResourceExtension("Volt.ErrorText"))); });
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

    /// <summary>Nom lu par le lecteur d'écran (le champ n'a pas de libellé associé).</summary>
    public static T Named<T>(T e, string name) where T : UIElement
    {
        System.Windows.Automation.AutomationProperties.SetName(e, name.TrimEnd(' ', ':', '\u00a0'));
        return e;
    }

    /// <summary>Champ de saisie avec son texte d'aide (estompé, masqué dès la saisie) ; le texte d'aide sert aussi de nom d'automatisation.</summary>
    public static Grid Hinted(TextBox box, string hint)
    {
        Named(box, hint);
        var placeholder = new TextBlock { Text = hint, IsHitTestVisible = false, Margin = new Thickness(box.Margin.Left + 7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        placeholder.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        void Sync() => placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Sync();
        Sync();
        return new Grid { Children = { box, placeholder } };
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
        Title = Text.Get("reportwindows.050");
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
        tools.Children.Add(new TextBlock { Text = Text.Get("reportwindows.049"), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Named(combo, Text.Get("reportwindows.049")));
        tools.Children.Add(GridKit.Btn(Text.Get("outputwindows.004"), () => vm.Guard(p.Run)));
        tools.Children.Add(GridKit.Btn(Text.Get("reportwindows.048"), () => { }, vm.Cmd["report.definition.load"]));
        tools.Children.Add(GridKit.Btn(Text.Get("dialogs.014"), () => { }, vm.Cmd["report.export"]));
        tools.Children.Add(GridKit.Btn(Text.Get("reportwindows.047"), () => { }, vm.Cmd["report.insert"]));

        var warning = new TextBlock { Text = p.Warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2) };
        warning.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");

        var rows = GridKit.Named(GridKit.Grid(p.Rows), Text.Get("reportwindows.034"));
        GridKit.StyleRows(rows);
        void Headers() => GridKit.Cells(rows, p.Headers);
        p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ReportsViewModel.Headers)) Headers(); };

        var preview = new DockPanel();
        var status = GridKit.Bound(nameof(ReportsViewModel.Status));
        DockPanel.SetDock(status, Dock.Bottom);
        preview.Children.Add(status);
        preview.Children.Add(rows);

        var diff = GridKit.Named(GridKit.Grid(p.Diff), Text.Get("reportwindows.039"));
        GridKit.Columns(diff, (Text.Get("reportwindows.024"), nameof(DiffRow.Reference)), (Text.Get("reportwindows.046"), nameof(DiffRow.Kind)), (Text.Get("reportwindows.045"), nameof(DiffRow.OldQuantity)),
            (Text.Get("reportwindows.044"), nameof(DiffRow.NewQuantity)), (Text.Get("reportwindows.043"), nameof(DiffRow.DeltaTotal)), (Text.Get("reportwindows.042"), nameof(DiffRow.Tags)));
        var cmpTools = new WrapPanel { Margin = new Thickness(4) };
        cmpTools.Children.Add(GridKit.Btn(Text.Get("reportwindows.041"), () => { }, vm.Cmd["report.bom.reference"]));
        cmpTools.Children.Add(GridKit.Btn(Text.Get("reportwindows.040"), () => vm.Guard(p.Compare)));
        var cmpSummary = GridKit.Bound(nameof(ReportsViewModel.DiffSummary));
        var cmp = new DockPanel();
        DockPanel.SetDock(cmpTools, Dock.Top);
        DockPanel.SetDock(cmpSummary, Dock.Top);
        cmp.Children.Add(cmpTools);
        cmp.Children.Add(cmpSummary);
        cmp.Children.Add(diff);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = Text.Get("reportwindows.034"), Content = preview });
        tabs.Items.Add(new TabItem { Header = Text.Get("reportwindows.039"), Content = cmp });

        var head = new StackPanel { Children = { tools, GridKit.Notice(nameof(ReportsViewModel.Notice)), warning } };
        var root = new DockPanel { Margin = new Thickness(8) };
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
        Title = Text.Get("reportwindows.038");
        Width = 1150; Height = 740;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new ComboBox { ItemsSource = ExplorerViewModel.Lists, MinWidth = 150, Margin = new Thickness(2) };
        list.ItemTemplate = new DataTemplate { VisualTree = Label() };
        list.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(ExplorerViewModel.SelectedList)) { Mode = BindingMode.TwoWay });
        var search = GridKit.Field(nameof(ExplorerViewModel.Search), 240);
        var top = new WrapPanel { Margin = new Thickness(4) };
        top.Children.Add(new TextBlock { Text = Text.Get("reportwindows.037"), VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(GridKit.Named(list, Text.Get("reportwindows.037")));
        top.Children.Add(new TextBlock { Text = Text.Get("reportwindows.032"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        top.Children.Add(GridKit.Named(search, Text.Get("reportwindows.032")));

        var grid = GridKit.Named(GridKit.Grid(p.Rows), Text.Get("reportwindows.038"));
        GridKit.StyleRows(grid);
        p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExplorerViewModel.Headers)) GridKit.Cells(grid, p.Headers); };
        grid.SelectionChanged += (_, _) => p.SelectedRows = grid.SelectedItems.Cast<PreviewRow>().ToList();
        grid.Sorting += (_, e) => { e.Handled = true; vm.Guard(() => p.SortBy(e.Column.DisplayIndex)); };
        grid.MouseDoubleClick += (_, _) => { if (grid.SelectedItem is PreviewRow r) vm.Guard(() => p.Open(r)); };

        var field = new ComboBox { IsEditable = true, ItemsSource = p.BulkFields.Select(BulkFieldLabel.Of).ToList(), Width = 160, Margin = new Thickness(2) };
        field.SetBinding(ComboBox.TextProperty, new Binding(nameof(ExplorerViewModel.BulkField)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Converter = new BulkFieldLabel() });
        var bulk = new WrapPanel { Margin = new Thickness(4) };
        bulk.Children.Add(new TextBlock { Text = Text.Get("reportwindows.036"), VerticalAlignment = VerticalAlignment.Center });
        bulk.Children.Add(GridKit.Named(field, Text.Get("reportwindows.036")));
        bulk.Children.Add(new TextBlock { Text = Text.Get("reportwindows.035"), VerticalAlignment = VerticalAlignment.Center });
        bulk.Children.Add(GridKit.Named(GridKit.Field(nameof(ExplorerViewModel.BulkValue), 200), Text.Get("reportwindows.035")));
        bulk.Children.Add(GridKit.Btn(Text.Get("reportwindows.034"), () => vm.Guard(p.PlanBulk)));
        bulk.Children.Add(GridKit.Btn(Text.Get("importwindow.038"), () => vm.Guard(p.ApplyBulk)));
        var plan = GridKit.Named(new ListBox { ItemsSource = p.PlanLines, Height = 130 }, Text.Get("reportwindows.034"));
        var status = GridKit.Bound(nameof(ExplorerViewModel.Status));
        var bottom = new StackPanel { Children = { bulk, plan, status } };

        var root = new DockPanel { Margin = new Thickness(8) };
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
        Title = Text.Get("reportwindows.033");
        Width = 1200; Height = 760;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var tools = new WrapPanel { Margin = new Thickness(4) };
        tools.Children.Add(new TextBlock { Text = Text.Get("reportwindows.032"), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Named(GridKit.Field(nameof(CatalogViewModel.Text), 200), Text.Get("reportwindows.032")));
        tools.Children.Add(new TextBlock { Text = Text.Get("plcwizardwindow.012"), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Named(Filter(nameof(CatalogViewModel.Family), nameof(CatalogViewModel.Families)), Text.Get("plcwizardwindow.012")));
        tools.Children.Add(new TextBlock { Text = Text.Get("reportwindows.031"), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Named(Filter(nameof(CatalogViewModel.Manufacturer), nameof(CatalogViewModel.Manufacturers)), Text.Get("reportwindows.031")));
        tools.Children.Add(new TextBlock { Text = Text.Get("etim.filter"), VerticalAlignment = VerticalAlignment.Center });
        var etimFilter = Filter(nameof(CatalogViewModel.EtimClass), nameof(CatalogViewModel.EtimClasses));
        etimFilter.Width = 220;
        GridKit.Named(etimFilter, Text.Get("etim.filter"));
        tools.Children.Add(etimFilter);
        tools.Children.Add(new TextBlock { Text = Text.Get("reportwindows.030"), VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(GridKit.Named(GridKit.Field(nameof(CatalogViewModel.Supplier), 110), Text.Get("reportwindows.030")));
        var obsolete = new CheckBox { Content = Text.Get("reportwindows.029"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        obsolete.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(CatalogViewModel.IncludeObsolete)) { Mode = BindingMode.TwoWay });
        tools.Children.Add(obsolete);
        tools.Children.Add(GridKit.Btn(Text.Get("reportwindows.028"), () => vm.Guard(p.Search)));

        var actions = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (id, text) in new[] { ("catalog.new", Text.Get("reportwindows.027")), ("catalog.edit", Text.Get("importwindow.007")), ("catalog.duplicate", Text.Get("p19.db.duplicate")), ("catalog.delete", Text.Get("reportwindows.026")), ("catalog.import", Text.Get("dialogs.015")), ("catalog.export", Text.Get("dialogs.014")) })
            actions.Children.Add(GridKit.Btn(text, () => { }, vm.Cmd[id]));
        actions.Children.Add(GridKit.Btn(Text.Get("reportwindows.025"), () => vm.Registry.Execute("component.article.assign", p.Selected?.Reference)));
        actions.Children.Add(GridKit.Btn(Text.Get("cmd.catalog.import.etim"), () => { }, vm.Cmd["catalog.import.etim"]));

        var articles = GridKit.Named(GridKit.Grid(p.Articles), Text.Get("importwindow.034"));
        articles.SelectionMode = DataGridSelectionMode.Single;
        GridKit.Columns(articles, (Text.Get("reportwindows.024"), nameof(ArticleRow.Reference)), (Text.Get("reportwindows.023"), nameof(ArticleRow.Designation)), (Text.Get("reportwindows.022"), nameof(ArticleRow.Manufacturer)),
            (Text.Get("reportwindows.021"), nameof(ArticleRow.Family)), (Text.Get("reportwindows.020"), nameof(ArticleRow.Supplier)), (Text.Get("reportwindows.019"), nameof(ArticleRow.Unit)), (Text.Get("reportwindows.018"), nameof(ArticleRow.Price)), (Text.Get("etim.column"), nameof(ArticleRow.EtimClass)), (Text.Get("pluginwindow.009"), nameof(ArticleRow.State)));
        articles.SelectionChanged += (_, _) => p.Selected = articles.SelectedItem as ArticleRow;
        var list = new DockPanel();
        var etimNotice = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 2), FontStyle = FontStyles.Italic };
        etimNotice.SetBinding(TextBlock.TextProperty, new Binding(nameof(CatalogViewModel.EtimNotice)) { Mode = BindingMode.OneWay });
        var listHead = new StackPanel { Children = { tools, actions, etimNotice } };
        DockPanel.SetDock(listHead, Dock.Top);
        var listStatus = GridKit.Bound(nameof(CatalogViewModel.Status));
        DockPanel.SetDock(listStatus, Dock.Bottom);
        var sheet = GridKit.Named(new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 170 }, Text.Get("p22.sheet.label"));
        sheet.SetBinding(TextBox.TextProperty, new Binding(nameof(CatalogViewModel.Detail)) { Mode = BindingMode.OneWay });
        var sheetBox = new GroupBox { Header = Text.Get("p22.sheet.label"), Content = sheet };
        DockPanel.SetDock(sheetBox, Dock.Bottom);
        list.Children.Add(listHead);
        list.Children.Add(listStatus);
        list.Children.Add(sheetBox);
        list.Children.Add(articles);

        var issues = GridKit.Named(GridKit.Grid(p.Issues), Text.Get("reportwindows.006"));
        GridKit.Columns(issues, (Text.Get("reportwindows.014"), nameof(ArticleIssueRow.Kind)), (Text.Get("reportwindows.011"), nameof(ArticleIssueRow.Subject)), (Text.Get("layoutwindow.001"), nameof(ArticleIssueRow.Detail)));
        var check = Tab(GridKit.Btn(Text.Get("reportwindows.017"), () => vm.Guard(p.Check)), nameof(CatalogViewModel.CheckStatus), issues);

        var changes = GridKit.Named(GridKit.Grid(p.PlanRows), Text.Get("reportwindows.005"));
        GridKit.Columns(changes, (Text.Get("reportwindows.011"), nameof(UpdateRow.Subject)), (Text.Get("reportwindows.016"), nameof(UpdateRow.Old)), (Text.Get("reportwindows.015"), nameof(UpdateRow.New)));
        var planIssues = GridKit.Named(GridKit.Grid(p.PlanIssues), Text.Get("reportwindows.006"));
        GridKit.Columns(planIssues, (Text.Get("reportwindows.014"), nameof(ArticleIssueRow.Kind)), (Text.Get("reportwindows.011"), nameof(ArticleIssueRow.Subject)), (Text.Get("layoutwindow.001"), nameof(ArticleIssueRow.Detail)));
        var planBody = new Grid();
        planBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        planBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(planIssues, 1);
        planBody.Children.Add(changes);
        planBody.Children.Add(planIssues);
        var planButtons = new WrapPanel { Children = { GridKit.Btn(Text.Get("reportwindows.013"), () => vm.Guard(p.PlanUpdate)), GridKit.Btn(Text.Get("importwindow.038"), () => vm.Guard(() => vm.Log(Text.Format("reportwindows.012", p.ApplyUpdate())))) } };
        var update = Tab(planButtons, nameof(CatalogViewModel.PlanStatus), planBody);

        var channels = GridKit.Named(GridKit.Grid(p.Channels), Text.Get("reportwindows.004"));
        GridKit.Columns(channels, (Text.Get("importwindow.022"), nameof(ChannelRow.Kind)), (Text.Get("reportwindows.011"), nameof(ChannelRow.Subject)), (Text.Get("reportwindows.010"), nameof(ChannelRow.Article)), (Text.Get("reportwindows.009"), nameof(ChannelRow.Channel)), (Text.Get("reportwindows.008"), nameof(ChannelRow.Count)));
        var link = Tab(GridKit.Btn(Text.Get("reportwindows.007"), () => vm.Guard(p.LinkChannels)), nameof(CatalogViewModel.ChannelStatus), channels);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = Text.Get("importwindow.034"), Content = list });
        tabs.Items.Add(new TabItem { Header = Text.Get("reportwindows.006"), Content = check });
        tabs.Items.Add(new TabItem { Header = Text.Get("reportwindows.005"), Content = update });
        tabs.Items.Add(new TabItem { Header = Text.Get("reportwindows.004"), Content = link });

        var root = new DockPanel { Margin = new Thickness(8) };
        var notice = GridKit.Notice(nameof(CatalogViewModel.Notice));
        DockPanel.SetDock(notice, Dock.Top);
        root.Children.Add(notice);
        root.Children.Add(tabs);
        Content = root;
        Loaded += (_, _) => vm.Guard(p.Refresh);
    }


    /// <summary>Filtre par liste déroulante (valeur vide = tous) : la recherche se relance au changement.</summary>
    private static ComboBox Filter(string selectedPath, string itemsPath)
    {
        var c = new ComboBox { Width = 140, Margin = new Thickness(2) };
        c.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(itemsPath));
        c.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(selectedPath) { Mode = BindingMode.TwoWay });
        return c;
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
        Title = Text.Get("reportwindows.003");
        Width = 620; Height = 460;
        DataContext = p;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var input = GridKit.Field(nameof(GoToViewModel.Text), 580);
        var results = GridKit.Named(GridKit.Grid(p.Results), Text.Get("reportwindows.003"));
        results.SelectionMode = DataGridSelectionMode.Single;
        GridKit.Columns(results, (Text.Get("importwindow.022"), nameof(TargetRow.Kind)), (Text.Get("reportwindows.002"), nameof(TargetRow.Label)));
        input.TextChanged += (_, _) => vm.Guard(p.Search);

        void Go()
        {
            if ((results.SelectedItem ?? results.Items.Cast<object>().FirstOrDefault()) is not TargetRow row) return;
            if (p.Open(row)) Close();
            else vm.Ui.Warn(Text.Get("reportwindows.001"));
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        results.MouseDoubleClick += (_, _) => Go();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var head = new StackPanel { Children = { new TextBlock { Text = p.Hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) }, GridKit.Hinted(input, Text.Get("goto.hint")) } };
        var status = GridKit.Bound(nameof(GoToViewModel.Status));
        var root = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(status);
        root.Children.Add(results);
        Content = root;
        Loaded += (_, _) => input.Focus();
    }
}
