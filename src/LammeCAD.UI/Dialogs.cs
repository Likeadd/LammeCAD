using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LammeCAD.Application.Commands;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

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
        System.Windows.Automation.AutomationProperties.SetName(_box, label);   // le libellé affiché au-dessus du champ en est le nom accessible
        var ok = new Button { Content = DialogVerb.For(title), IsDefault = true, MinWidth = 70, Margin = new Thickness(0, 0, 6, 0) };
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

/// <summary>Boutons d'une boîte de message.</summary>
public enum MessageButtons { Ok, YesNo, YesNoCancel }

/// <summary>Type de message : choisit le pictogramme.</summary>
public enum MessageKind { Info, Warning, Error, Question }

/// <summary>
/// Boîte de message traduite dans la langue de l'interface (la boîte Windows standard prend ses boutons dans la langue du système).
/// </summary>
public sealed class MessageWindow : Window
{
    private bool? _result;

    private static readonly ControlTemplate PlainTextTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>" +
        "<ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden' /></ControlTemplate>");

    private MessageWindow(string text, string title, MessageButtons buttons, MessageKind kind) : this(text, title, buttons, kind, null) { }

    internal MessageWindow(string text, string title, MessageButtons buttons, MessageKind kind, (string Label, Action Run)? link)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        var (glyph, color) = kind switch
        {
            MessageKind.Warning => ("\u26A0", "Volt.Warning"),
            MessageKind.Error => ("\u2716", "Volt.Error"),
            _ => (kind == MessageKind.Question ? "?" : "i", "Volt.Accent"),
        };
        var icon = new TextBlock { Text = glyph, FontSize = 26, FontWeight = FontWeights.Bold, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        icon.SetResourceReference(TextBlock.ForegroundProperty, color);
        System.Windows.Automation.AutomationProperties.SetName(icon, Text.Get("msg.kind." + kind.ToString().ToLowerInvariant()));
        // texte sélectionnable (copier un message d'erreur) mais sans cadre de champ : gabarit réduit à la zone de texte
        var body = new TextBox { Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center, Template = PlainTextTemplate };
        System.Windows.Automation.AutomationProperties.SetName(body, title);
        var scroll = new ScrollViewer { Content = body, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(scroll);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button Add(string key, bool? result, bool isDefault, bool isCancel)
        {
            var b = new Button { Content = Text.Get(key), MinWidth = 80, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) => { _result = result; Close(); };
            panel.Children.Add(b);
            return b;
        }
        if (link is { } l)   // action facultative, à gauche des boutons ; la fenêtre reste ouverte
        {
            var b = new Button { Content = l.Label, MinWidth = 80, Padding = new Thickness(10, 3, 10, 3) };
            b.Click += (_, _) => l.Run();
            panel.Children.Add(b);
        }
        var first = buttons == MessageButtons.Ok ? Add("msg.ok", true, true, true) : Add("msg.yes", true, true, false);
        if (buttons == MessageButtons.YesNo) Add("msg.no", false, false, true);
        if (buttons == MessageButtons.YesNoCancel) { Add("msg.no", false, false, false); Add("msg.cancel", null, false, true); }
        Content = new StackPanel { Margin = new Thickness(16, 14, 16, 12), Children = { row, panel } };
        Loaded += (_, _) => first.Focus();
    }

    /// <summary>Libellés des boutons affichés, dans l'ordre (tests).</summary>
    internal static IReadOnlyList<string> ButtonLabels(MessageButtons buttons, System.Globalization.CultureInfo culture) => (buttons switch
    {
        MessageButtons.YesNo => new[] { "msg.yes", "msg.no" },
        MessageButtons.YesNoCancel => new[] { "msg.yes", "msg.no", "msg.cancel" },
        _ => new[] { "msg.ok" },
    }).Select(k => Text.Get(k, culture)).ToList();

    /// <summary>Affiche le message ; vrai pour OK/Oui, faux pour Non, nul pour Annuler ou la fermeture de la fenêtre.</summary>
    public static bool? Show(Window? owner, string text, MessageButtons buttons = MessageButtons.Ok, MessageKind kind = MessageKind.Info, string title = "LammeCAD", (string Label, Action Run)? link = null)
    {
        var w = new MessageWindow(text, title, buttons, kind, link);
        if (owner is { IsLoaded: true }) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.ShowDialog();
        return w._result;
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
        GridKit.Named(_list, Title);
        Content = new StackPanel { Margin = new Thickness(10), Children = { GridKit.Hinted(_query, Text.Get("palette.hint")), _list } };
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
            var sc = LammeCAD.Application.Commands.ShortcutRules.Display(_registry.ShortcutOf(d.Id));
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

/// <summary>Configuration des raccourcis : éditeur recherchable (capture de touche, conflits, réinitialisation, import/export), le même que la section « Raccourcis » des paramètres.</summary>
public sealed class ShortcutsWindow : Window
{
    internal ShortcutEditorView Editor { get; }

    public ShortcutsWindow(MainViewModel main)
    {
        Title = Text.Get("dialogs.016");
        Width = 760;
        Height = 620;
        MinWidth = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Editor = new ShortcutEditorView(new ShortcutEditorViewModel(main.Registry)) { Margin = new Thickness(10) };
        Content = Editor;
    }
}

/// <summary>Réglages de repérage : schéma des repères et des fils, fonction/localisation IEC 81346 du projet et du folio courant.</summary>
public sealed class TagSettingsWindow : Window
{
    private readonly TagSettingsDraft _draft;
    private readonly ComboBox _scheme = new() { ItemsSource = TagSettingsDraft.TagSchemeLabels, Margin = new Thickness(0, 2, 0, 8) };
    private readonly ComboBox _wire = new() { ItemsSource = TagSettingsDraft.WireSchemeLabels, Margin = new Thickness(0, 2, 0, 8) };
    private readonly ComboBox _xref = new() { ItemsSource = TagSettingsDraft.XrefFormatLabels, Margin = new Thickness(0, 2, 0, 8) };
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
        _xref.SelectedIndex = (int)draft.XrefFormat;
        _pf.Text = draft.ProjectFunction; _pl.Text = draft.ProjectLocation;
        _tt.Text = draft.TagTemplate; _wt.Text = draft.WireTemplate;
        void Hints()
        {
            _draft.TagScheme = (LammeCAD.Domain.Tagging.TagScheme)Math.Max(0, _scheme.SelectedIndex);
            _draft.WireScheme = (LammeCAD.Domain.Tagging.WireNumberScheme)Math.Max(0, _wire.SelectedIndex);
            _tth.Text = Text.Format("dialogs.010", _draft.TagTemplateHint);
            _wth.Text = Text.Format("dialogs.010", _draft.WireTemplateHint);
        }
        GridKit.Named(_scheme, Text.Get("dialogs.008"));
        GridKit.Named(_wire, Text.Get("dialogs.006"));
        GridKit.Named(_xref, Text.Get("dialogs.xref"));
        _scheme.SelectionChanged += (_, _) => Hints();
        _wire.SelectionChanged += (_, _) => Hints();
        Hints();
        _ff.Text = draft.FolioFunction; _fl.Text = draft.FolioLocation;
        var ok = new Button { Content = Text.Get("dialog.verb.apply"), IsDefault = true, MinWidth = 70, Margin = new Thickness(0, 0, 6, 0) };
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
                new TextBlock { Text = Text.Get("dialogs.xref"), Margin = new Thickness(0, 8, 0, 0) }, _xref,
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
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetLabeledBy(box, text);
        g.Children.Add(text);
        Grid.SetColumn(box, 1);
        g.Children.Add(box);
        return g;
    }

    private void Commit()
    {
        _draft.TagScheme = (LammeCAD.Domain.Tagging.TagScheme)Math.Max(0, _scheme.SelectedIndex);
        _draft.WireScheme = (LammeCAD.Domain.Tagging.WireNumberScheme)Math.Max(0, _wire.SelectedIndex);
        _draft.XrefFormat = (LammeCAD.Domain.CrossRef.CrossRefFormat)Math.Max(0, _xref.SelectedIndex);
        _draft.TagTemplate = _tt.Text; _draft.WireTemplate = _wt.Text;
        _draft.ProjectFunction = _pf.Text; _draft.ProjectLocation = _pl.Text;
        _draft.FolioFunction = _ff.Text; _draft.FolioLocation = _fl.Text;
    }
}
