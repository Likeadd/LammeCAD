using VoltCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VoltCAD.Application.Commands;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>Saisie d'une ligne de texte.</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox _box = new() { Margin = new Thickness(0, 6, 0, 10), MinWidth = 300 };

    private PromptWindow(string title, string label, string initial)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        _box.Text = initial;
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 70, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 70 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        Content = new StackPanel { Margin = new Thickness(12), Children = { new TextBlock { Text = label }, _box, buttons } };
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    /// <summary>Retourne le texte saisi, ou nul si annulé.</summary>
    public static string? Ask(Window? owner, string title, string label, string initial = "")
    {
        var w = new PromptWindow(title, label, initial) { Owner = owner };
        return w.ShowDialog() == true ? w._box.Text : null;
    }
}

/// <summary>Palette de commandes (Ctrl+Maj+P) : recherche dans le registre.</summary>
public sealed class PaletteWindow : Window
{
    private readonly CommandRegistry _registry;
    private readonly TextBox _query = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly ListBox _list = new() { Height = 320 };

    public PaletteWindow(CommandRegistry registry)
    {
        _registry = registry;
        Title = Text.Get("dialogs.017");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _list.DisplayMemberPath = nameof(Row.Text);
        Content = new StackPanel { Margin = new Thickness(10), Children = { _query, _list } };
        _query.TextChanged += (_, _) => Fill();
        _query.PreviewKeyDown += OnKey;
        _list.MouseDoubleClick += (_, _) => Accept();
        Loaded += (_, _) => _query.Focus();
        Fill();
    }

    public string? Chosen { get; private set; }

    private sealed record Row(string Id, string Text);

    private void Fill()
    {
        _list.ItemsSource = _registry.Search(_query.Text).Select(d =>
        {
            var sc = _registry.ShortcutOf(d.Id);
            return new Row(d.Id, $"{_registry.MenuTitle(d.Menu)} › {_registry.Title(d.Id)}" + (sc == null ? "" : $"   [{sc}]"));
        }).ToList();
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: _list.SelectedIndex = Math.Min(_list.SelectedIndex + 1, _list.Items.Count - 1); e.Handled = true; break;
            case Key.Up: _list.SelectedIndex = Math.Max(_list.SelectedIndex - 1, 0); e.Handled = true; break;
            case Key.Enter: Accept(); e.Handled = true; break;
            case Key.Escape: DialogResult = false; e.Handled = true; break;
        }
    }

    private void Accept()
    {
        if (_list.SelectedItem is not Row r) return;
        Chosen = r.Id;
        DialogResult = true;
    }
}

/// <summary>Configuration des raccourcis : appuyer sur la combinaison dans la zone de saisie ; Retour arrière retire le raccourci.</summary>
public sealed class ShortcutsWindow : Window
{
    private readonly MainViewModel _main;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    public ShortcutsWindow(MainViewModel main)
    {
        _main = main;
        Title = Text.Get("dialogs.016");
        Width = 560;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var import = new Button { Content = Text.Get("dialogs.015"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        import.Click += (_, _) => { main.ImportShortcuts(); Fill(); };
        var export = new Button { Content = Text.Get("dialogs.014"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        export.Click += (_, _) => main.ExportShortcuts();
        var reset = new Button { Content = Text.Get("dialogs.013"), Padding = new Thickness(8, 2, 8, 2) };
        reset.Click += (_, _) => { main.Registry.ResetShortcuts(); Fill(); };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Children = { import, export, reset } };
        var scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dock = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(bar);
        dock.Children.Add(_status);
        dock.Children.Add(scroll);
        Content = dock;
        Fill();
    }

    private void Fill()
    {
        _rows.Children.Clear();
        foreach (var d in _main.Registry.All)
        {
            var box = new TextBox { Text = _main.Registry.ShortcutOf(d.Id) ?? "", IsReadOnly = true, Width = 180, Tag = d.Id };
            box.PreviewKeyDown += OnKey;
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = $"{_main.Registry.MenuTitle(d.Menu)} › {_main.Registry.Title(d.Id)}", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            _rows.Children.Add(grid);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var box = (TextBox)sender;
        var id = (string)box.Tag;
        string? gesture = e.Key == Key.Back && Keyboard.Modifiers == ModifierKeys.None ? "" : Gestures.From(e);
        if (gesture == null) return;
        var conflict = _main.Registry.SetShortcut(id, gesture);
        box.Text = gesture;
        _status.Text = conflict == null ? "" : Text.Format("dialogs.012", gesture, conflict);
    }
}

/// <summary>Réglages de repérage : schéma des repères et des fils, fonction/localisation IEC 81346 du projet et du folio courant.</summary>
public sealed class TagSettingsWindow : Window
{
    private readonly TagSettingsDraft _draft;
    private readonly ComboBox _scheme = new() { ItemsSource = TagSettingsDraft.TagSchemeLabels, Margin = new Thickness(0, 2, 0, 8) };
    private readonly ComboBox _wire = new() { ItemsSource = TagSettingsDraft.WireSchemeLabels, Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBox _pf = new(), _pl = new(), _ff = new(), _fl = new(), _tt = new(), _wt = new();
    private readonly TextBlock _tth = new() { Opacity = 0.7 }, _wth = new() { Opacity = 0.7 };

    public TagSettingsWindow(TagSettingsDraft draft)
    {
        _draft = draft;
        Title = Text.Get("dialogs.011");
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        _scheme.SelectedIndex = (int)draft.TagScheme;
        _wire.SelectedIndex = (int)draft.WireScheme;
        _pf.Text = draft.ProjectFunction; _pl.Text = draft.ProjectLocation;
        _tt.Text = draft.TagTemplate; _wt.Text = draft.WireTemplate;
        void Hints()
        {
            _draft.TagScheme = (VoltCAD.Domain.Tagging.TagScheme)Math.Max(0, _scheme.SelectedIndex);
            _draft.WireScheme = (VoltCAD.Domain.Tagging.WireNumberScheme)Math.Max(0, _wire.SelectedIndex);
            _tth.Text = Text.Format("dialogs.010", _draft.TagTemplateHint);
            _wth.Text = Text.Format("dialogs.010", _draft.WireTemplateHint);
        }
        _scheme.SelectionChanged += (_, _) => Hints();
        _wire.SelectionChanged += (_, _) => Hints();
        Hints();
        _ff.Text = draft.FolioFunction; _fl.Text = draft.FolioLocation;
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 70, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) => { Commit(); DialogResult = true; };
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 70 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } };
        var panel = new StackPanel
        {
            Margin = new Thickness(12), MinWidth = 380,
            Children =
            {
                new TextBlock { Text = Text.Get("dialogs.008") }, _scheme,
                Row(Text.Get("dialogs.007"), _tt), _tth,
                new TextBlock { Text = Text.Get("dialogs.006"), Margin = new Thickness(0, 8, 0, 0) }, _wire,
                Row(Text.Get("dialogs.005"), _wt), _wth,
                new TextBlock { Text = Text.Get("dialogs.004"), FontWeight = FontWeights.SemiBold },
                Row(Text.Get("dialogs.002"), _pf), Row(Text.Get("dialogs.001"), _pl),
            },
        };
        if (draft.FolioId != null)
        {
            panel.Children.Add(new TextBlock { Text = Text.Format("dialogs.003", draft.FolioName), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            panel.Children.Add(Row(Text.Get("dialogs.002"), _ff));
            panel.Children.Add(Row(Text.Get("dialogs.001"), _fl));
        }
        panel.Children.Add(buttons);
        Content = panel;
    }

    private static Grid Row(string label, TextBox box)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(box, 1);
        g.Children.Add(box);
        return g;
    }

    private void Commit()
    {
        _draft.TagScheme = (VoltCAD.Domain.Tagging.TagScheme)Math.Max(0, _scheme.SelectedIndex);
        _draft.WireScheme = (VoltCAD.Domain.Tagging.WireNumberScheme)Math.Max(0, _wire.SelectedIndex);
        _draft.TagTemplate = _tt.Text; _draft.WireTemplate = _wt.Text;
        _draft.ProjectFunction = _pf.Text; _draft.ProjectLocation = _pl.Text;
        _draft.FolioFunction = _ff.Text; _draft.FolioLocation = _fl.Text;
    }
}
