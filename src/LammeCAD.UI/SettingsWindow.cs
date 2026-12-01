using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Éditeur de raccourcis (liste recherchable, capture de touche, conflit, réinitialisation, import/export). Aucune couleur posée à la main : tout vient des jetons <c>Volt.*</c>.
/// </summary>
public sealed class ShortcutEditorView : UserControl
{
    private readonly ShortcutEditorViewModel _model;
    private readonly Func<string?>? _pickOpen;
    private readonly Func<string, string?>? _pickSave;

    internal TextBox SearchBox { get; } = new() { Margin = new Thickness(0, 0, 0, 6) };
    internal ListBox List { get; } = new() { BorderThickness = new Thickness(0) };
    internal TextBlock StatusText { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    internal Border ConflictBar { get; } = new() { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    internal Button ReplaceButton { get; } = new() { MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };
    internal Button CancelButton { get; } = new() { MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };

    /// <param name="model">Modèle de l'éditeur.</param>
    /// <param name="pickOpen">Choix d'un fichier à importer (nul : boîte de dialogue du système).</param>
    /// <param name="pickSave">Choix d'un fichier d'export (nul : boîte de dialogue du système).</param>
    public ShortcutEditorView(ShortcutEditorViewModel model, Func<string?>? pickOpen = null, Func<string, string?>? pickSave = null)
    {
        _model = model;
        _pickOpen = pickOpen;
        _pickSave = pickSave;
        AutomationProperties.SetName(SearchBox, Text.Get("keys.search"));
        SearchBox.TextChanged += (_, _) => { _model.Search = SearchBox.Text; List.ItemsSource = _model.Filtered; };
        AutomationProperties.SetName(List, Text.Get("keys.list"));
        List.ItemTemplate = RowTemplate();
        List.ItemsSource = _model.Filtered;
        List.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(List, true);

        var import = Button(Text.Get("keys.import"), Import);
        var export = Button(Text.Get("keys.export"), Export);
        var resetAll = Button(Text.Get("keys.resetall.button"), () => _model.ResetAll());
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { import, export, resetAll } };

        ReplaceButton.Content = Text.Get("keys.replace");
        CancelButton.Content = Text.Get("dialogs.009");
        AutomationProperties.SetName(ReplaceButton, Text.Get("keys.replace"));
        AutomationProperties.SetName(CancelButton, Text.Get("dialogs.009"));
        ReplaceButton.Click += (_, _) => _model.ConfirmReplace();
        CancelButton.Click += (_, _) => _model.CancelPending();
        var conflictText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        conflictText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutEditorViewModel.Status)) { Source = _model });
        conflictText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.WarningText");
        var conflictRow = new DockPanel();
        DockPanel.SetDock(CancelButton, Dock.Right);
        DockPanel.SetDock(ReplaceButton, Dock.Right);
        conflictRow.Children.Add(CancelButton);
        conflictRow.Children.Add(ReplaceButton);
        conflictRow.Children.Add(conflictText);
        ConflictBar.Child = conflictRow;
        ConflictBar.SetResourceReference(Border.BackgroundProperty, "Volt.WarningBg");

        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        StatusText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutEditorViewModel.Status)) { Source = _model });
        AutomationProperties.SetLiveSetting(StatusText, AutomationLiveSetting.Polite);

        var footer = new StackPanel { Children = { ConflictBar, StatusText, bar } };
        var root = new DockPanel();
        DockPanel.SetDock(SearchBox, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(SearchBox);
        root.Children.Add(footer);
        root.Children.Add(List);
        Content = root;
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShortcutEditorViewModel.HasPending))
            {
                ConflictBar.Visibility = _model.HasPending ? Visibility.Visible : Visibility.Collapsed;
                StatusText.Visibility = _model.HasPending ? Visibility.Collapsed : Visibility.Visible;
            }
        };
    }

    private static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0), MinWidth = 70 };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private DataTemplate RowTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(Grid.MarginProperty, new Thickness(0, 1, 0, 1));
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(110), new GridLength(170), GridLength.Auto, GridLength.Auto })
        {
            var c = new FrameworkElementFactory(typeof(ColumnDefinition));
            c.SetValue(ColumnDefinition.WidthProperty, w);
            grid.AppendChild(c);
        }
        FrameworkElementFactory Cell(Type type, int column)
        {
            var f = new FrameworkElementFactory(type);
            f.SetValue(Grid.ColumnProperty, column);
            grid.AppendChild(f);
            return f;
        }
        var title = Cell(typeof(TextBlock), 0);
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutRow.Title)));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var menu = Cell(typeof(TextBlock), 1);
        menu.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutRow.Menu)));
        menu.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        menu.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        menu.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var key = Cell(typeof(TextBox), 2);
        key.SetValue(TextBox.IsReadOnlyProperty, true);
        key.SetValue(TextBox.IsReadOnlyCaretVisibleProperty, false);
        key.SetBinding(TextBox.TextProperty, new Binding(nameof(ShortcutRow.Display)) { Mode = BindingMode.OneWay });
        key.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(ShortcutRow.Title)));
        key.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.capture.tip"));
        key.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnCaptureKey));
        var clear = Cell(typeof(Button), 3);
        clear.SetValue(ContentControl.ContentProperty, "✕");
        clear.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.clear"));
        clear.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
        clear.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
        clear.SetValue(AutomationProperties.NameProperty, Text.Get("keys.clear"));
        clear.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, _) => { if (((FrameworkElement)s).DataContext is ShortcutRow r) _model.Clear(r.Id); }));
        var reset = Cell(typeof(Button), 4);
        reset.SetValue(ContentControl.ContentProperty, "↺");
        reset.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.reset.tip"));
        reset.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 0, 0));
        reset.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
        reset.SetValue(AutomationProperties.NameProperty, Text.Get("keys.reset.tip"));
        reset.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ShortcutRow.IsCustomized)) { Converter = new BooleanToVisibilityConverter() });
        reset.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, _) => { if (((FrameworkElement)s).DataContext is ShortcutRow r) _model.Reset(r.Id); }));
        return new DataTemplate { VisualTree = grid };
    }

    /// <summary>Capture : la combinaison pressée dans la case devient le raccourci ; Retour arrière le retire ; Échap abandonne.</summary>
    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is not ShortcutRow row) return;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { List.Focus(); return; }
        if (k == Key.Back && Keyboard.Modifiers == ModifierKeys.None) { _model.Clear(row.Id); return; }
        CaptureGesture(row.Id, Gestures.From(e));
    }

    /// <summary>Capture d'une combinaison (nulle pour une touche de modification seule : rien ne se passe).</summary>
    internal void CaptureGesture(string id, string? gesture)
    {
        if (gesture != null) _model.Capture(id, gesture);
    }

    private void Export()
    {
        var file = _pickSave?.Invoke("lammecad-raccourcis.json") ?? new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", DefaultExt = ".json", FileName = "lammecad-raccourcis" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try { File.WriteAllText(file, _model.Export()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(ex.Message, "LammeCAD", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Import()
    {
        var file = _pickOpen?.Invoke() ?? new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try
        {
            if (new FileInfo(file).Length > LammeCAD.Application.Commands.CommandRegistry.MaxProfileChars * 4L) { _model.Import(null); return; }
            _model.Import(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _model.Import(null); }
    }
}

internal static class ControlExtensions
{
    /// <summary>Applique <paramref name="f"/> à l'objet et rend son résultat (écriture compacte des boîtes de dialogue).</summary>
    public static R Also<T, R>(this T value, Func<T, R> f) => f(value);
}

/// <summary>
/// Fenêtre « Paramètres » (P19/c) : sections, recherche, effet immédiat. Non modale et unique par fenêtre principale ; se met à jour quand un réglage change ailleurs.
/// Aucune couleur posée à la main : tout vient des jetons <c>Volt.*</c>.
/// </summary>
public sealed class SettingsWindow : Window
{
    private static SettingsWindow? _current;

    private readonly StackPanel _panel = new() { Margin = new Thickness(12, 8, 12, 8) };
    private readonly List<Action> _syncs = new();
    private readonly Func<string?>? _pickOpen;
    private readonly Func<string, string?>? _pickSave;
    private bool _syncing;

    public SettingsViewModel Model { get; }
    internal TextBox SearchBox { get; } = new() { Margin = new Thickness(0, 0, 0, 8) };
    internal ListBox SectionList { get; } = new() { BorderThickness = new Thickness(0), Width = 170, Margin = new Thickness(0, 0, 8, 0) };
    internal Button ResetSectionButton { get; } = new();
    internal Button ImportButton { get; } = new();
    internal Button ExportButton { get; } = new();
    internal TextBlock MessageText { get; } = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    internal ShortcutEditorView? ShortcutsView { get; private set; }
    internal IReadOnlyList<FrameworkElement> Editors => _editors;
    private readonly List<FrameworkElement> _editors = new();

    public SettingsWindow(MainViewModel main, Func<string?>? pickOpen = null, Func<string, string?>? pickSave = null)
    {
        _pickOpen = pickOpen;
        _pickSave = pickSave;
        Model = new SettingsViewModel(main);
        Title = Text.Get("set.title");
        Width = 900; Height = 680; MinWidth = 720; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Text.Get("set.title"));

        AutomationProperties.SetName(SearchBox, Text.Get("set.search"));
        SearchBox.ToolTip = Text.Get("set.search");
        SearchBox.TextChanged += (_, _) => { Model.Search = SearchBox.Text; Rebuild(); };

        SectionList.ItemsSource = Model.Sections;
        SectionList.DisplayMemberPath = nameof(SettingsSection.Title);
        AutomationProperties.SetName(SectionList, Text.Get("set.sections"));
        SectionList.SelectedItem = Model.Sections.First(s => s.Id == Model.SelectedSectionId);
        SectionList.SelectionChanged += (_, _) =>
        {
            if (SectionList.SelectedItem is SettingsSection s) { Model.SelectedSectionId = s.Id; Rebuild(); }
        };

        SetButton(ResetSectionButton, Text.Get("set.resetsection"), () => { Model.ResetSection(Model.SelectedSectionId); Rebuild(); Say(Text.Get("set.reset.done"), false); });
        SetButton(ImportButton, Text.Get("set.import"), Import);
        SetButton(ExportButton, Text.Get("set.export"), Export);
        var close = new Button { Content = Text.Get("set.close"), MinWidth = 80, IsCancel = true, Padding = new Thickness(8, 2, 8, 2) };
        AutomationProperties.SetName(close, Text.Get("set.close"));
        close.Click += (_, _) => Close();
        MessageText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");

        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { ResetSectionButton, ImportButton, ExportButton } };
        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(left, Dock.Left);
        footer.Children.Add(close);
        footer.Children.Add(left);
        footer.Children.Add(MessageText);

        var scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = new DockPanel();
        DockPanel.SetDock(SectionList, Dock.Left);
        body.Children.Add(SectionList);
        body.Children.Add(scroll);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(SearchBox, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(SearchBox);
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;

        Model.Changed += SyncAll;
        main.Registry.Executed += OnExecuted;
        Closed += (_, _) =>
        {
            Model.Changed -= SyncAll;
            main.Registry.Executed -= OnExecuted;
            if (ReferenceEquals(_current, this)) _current = null;
        };
        Loaded += (_, _) => SearchBox.Focus();
        Rebuild();
    }

    /// <summary>Ouvre la fenêtre (ou ramène celle qui existe).</summary>
    internal static void ShowSingle(MainViewModel vm, Window? owner)
    {
        if (_current != null) { _current.Activate(); return; }
        _current = new SettingsWindow(vm) { Owner = owner };
        _current.Show();
    }

    private void OnExecuted(string id)
    {
        if (id == "settings.open") return;
        Dispatcher.BeginInvoke(new Action(() => { Model.Refresh(); }));
    }

    private void SetButton(Button b, string text, Action click)
    {
        b.Content = text; b.Padding = new Thickness(8, 2, 8, 2); b.Margin = new Thickness(0, 0, 6, 0); b.MinWidth = 70;
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
    }

    private void Say(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.SetResourceReference(TextBlock.ForegroundProperty, error ? "Volt.ErrorText" : "Volt.TextMuted");
    }

    // ---------- contenu ----------

    private void SyncAll()
    {
        _syncing = true;
        try { foreach (var s in _syncs) s(); }
        finally { _syncing = false; }
    }

    private void Rebuild()
    {
        _panel.Children.Clear();
        _syncs.Clear();
        _editors.Clear();
        ShortcutsView = null;
        var views = Model.Visible;
        bool multiple = views.Count > 1 || Model.Search.Trim().Length > 0;
        foreach (var view in views)
        {
            if (multiple || view.Section.IsShortcuts)
            {
                var header = new TextBlock { Text = view.Section.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
                header.SetResourceReference(TextBlock.FontSizeProperty, "Volt.FontSection");
                AutomationProperties.SetName(header, view.Section.Title);
                _panel.Children.Add(header);
            }
            if (view.Section.IsShortcuts)
            {
                ShortcutsView = new ShortcutEditorView(Model.Shortcuts, _pickOpen, _pickSave) { MinHeight = 380 };
                _panel.Children.Add(ShortcutsView);
                continue;
            }
            foreach (var item in view.Items) _panel.Children.Add(Row(item));
        }
        if (views.Count == 0)
        {
            var none = new TextBlock { Text = Text.Get("set.nomatch"), Margin = new Thickness(0, 12, 0, 0) };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
            _panel.Children.Add(none);
        }
        SyncAll();
    }

    private UIElement Row(SettingItem item)
    {
        var def = item.Def;
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock { Text = def.Kind == SettingKind.Action ? "" : item.Label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };
        grid.Children.Add(label);

        FrameworkElement editor;
        switch (def.Kind)
        {
            case SettingKind.Toggle:
            {
                var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                cb.Click += (_, _) => { if (!_syncing) Model.Set(item.Key, cb.IsChecked == true ? "true" : "false"); };
                _syncs.Add(() => cb.IsChecked = item.BoolValue);
                editor = cb;
                break;
            }
            case SettingKind.Choice:
            {
                var combo = new ComboBox { DisplayMemberPath = nameof(SettingChoice.Label), SelectedValuePath = nameof(SettingChoice.Value), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 180 };
                combo.ItemsSource = def.Choices!();
                combo.SelectionChanged += (_, _) => { if (!_syncing && combo.SelectedValue is string v && v != item.Value) Model.Set(item.Key, v); };
                _syncs.Add(() => combo.SelectedValue = item.Value);
                editor = combo;
                break;
            }
            case SettingKind.Number or SettingKind.Text or SettingKind.Path:
            {
                var box = new TextBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = def.Kind == SettingKind.Number ? 100 : 360 };
                void Commit() { if (!_syncing && box.Text != item.Value) Model.Set(item.Key, box.Text); }
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                _syncs.Add(() => box.Text = item.Value);
                editor = box;
                break;
            }
            case SettingKind.Info:
            {
                var info = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                info.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
                _syncs.Add(() => info.Text = item.Value);
                editor = info;
                break;
            }
            default:
            {
                var button = new Button { Content = item.Label, Padding = new Thickness(8, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Left };
                button.Click += (_, _) => Model.RunAction(item.Key);
                editor = button;
                break;
            }
        }
        AutomationProperties.SetName(editor, item.Label);
        AutomationProperties.SetAutomationId(editor, item.Key);
        if (item.Hint.Length > 0) { editor.ToolTip = item.Hint; AutomationProperties.SetHelpText(editor, item.Hint); }
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        _editors.Add(editor);

        if (def.IsEditable)
        {
            var reset = new Button { Content = "↺", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(6, 0, 0, 0), ToolTip = Text.Get("set.reset") };
            AutomationProperties.SetName(reset, Text.Get("set.reset") + " : " + item.Label);
            reset.Click += (_, _) => Model.Reset(item.Key);
            Grid.SetColumn(reset, 2);
            grid.Children.Add(reset);
        }

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");
        Grid.SetRow(error, 1);
        Grid.SetColumn(error, 1);
        grid.Children.Add(error);
        _syncs.Add(() => { error.Text = item.Error ?? ""; error.Visibility = item.Error == null ? Visibility.Collapsed : Visibility.Visible; });
        return grid;
    }

    // ---------- import / export ----------

    private void Export()
    {
        var file = _pickSave?.Invoke("lammecad-parametres.json") ?? new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", DefaultExt = ".json", FileName = "lammecad-parametres" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try { File.WriteAllText(file, Model.Export()); Say(Text.Format("set.export.done", file), false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message, true); }
    }

    private void Import()
    {
        var file = _pickOpen?.Invoke() ?? new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        string? text = null;
        try { if (new FileInfo(file).Length <= SettingsViewModel.MaxImportChars * 4L) text = File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message, true); return; }
        var r = Model.Import(text);
        Rebuild();
        Say(r.Error ?? Text.Format("set.import.done", r.Applied, r.Ignored.Count + r.Invalid.Count) + (r.Shortcuts is { } sc ? " " + ShortcutEditorViewModel.ImportSummary(sc) : ""), r.Error != null);
    }
}
