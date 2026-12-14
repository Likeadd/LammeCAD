using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Plc;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI;

/// <summary>
/// Configurateur d'automate : automate, cartes saisies par référence (voies complétées depuis la base), mnémoniques des voies
/// (saisie ou collage depuis un tableur). La logique est dans <see cref="PlcConfigurator"/> ; la fenêtre ne fait que lire et écrire.
/// </summary>
public sealed class PlcConfiguratorWindow : Window
{
    private readonly PlcConfigurator _c;
    private readonly TextBox _tag = new(), _cpu = new(), _maker = new(), _in = new(), _out = new();
    private readonly ComboBox _format = new();
    private readonly DataGrid _cards = Grid(), _channels = Grid();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TabControl _tabs = new() { Margin = new Thickness(0, 8, 0, 0) };

    public PlcConfiguratorWindow(PlcConfigurator configurator)
    {
        _c = configurator;
        Title = Text.Get(_c.IsNew ? "plccfg.title.new" : "plccfg.title");
        // taille et police suivent l'échelle d'interface (jetons Volt.*), bornées par l'écran
        double scale = System.Windows.Application.Current?.TryFindResource("Volt.Scale") is double sc && sc > 0 ? sc : 1;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(960 * scale, area.Width * 0.95); Height = Math.Min(700 * scale, area.Height * 0.95);
        MinWidth = Math.Min(700 * scale, Width); MinHeight = Math.Min(480 * scale, Height);
        ResizeMode = ResizeMode.CanResize;
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        SetResourceReference(BackgroundProperty, "Volt.Surface");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _tag.Text = _c.Tag; _cpu.Text = _c.CpuReference; _maker.Text = _c.Manufacturer;
        _in.Text = _c.InputStart.ToString(); _out.Text = _c.OutputStart.ToString();
        _format.ItemsSource = PlcIoWizard.FormatPresets.Select(p => p.Name).ToList();
        _format.SelectedIndex = Math.Max(0, PlcIoWizard.FormatPresets.ToList().FindIndex(p => p.Format == _c.Format));

        var head = new WrapPanel();
        head.Children.Add(Field("plccfg.tag", _tag, 90));
        head.Children.Add(Field("plccfg.cpu", _cpu, 170));
        head.Children.Add(Field("plccfg.maker", _maker, 130));
        head.Children.Add(Field("plccfg.format", _format, 0));
        head.Children.Add(Field("plccfg.in", _in, 70));
        head.Children.Add(Field("plccfg.out", _out, 70));

        // cartes
        _cards.Columns.Add(Col("plccfg.col.rack", nameof(PlcCardRow.Rack), 60));
        _cards.Columns.Add(Col("plccfg.col.slot", nameof(PlcCardRow.Slot), 70));
        _cards.Columns.Add(Col("plccfg.col.ref", nameof(PlcCardRow.Reference), 170));
        _cards.Columns.Add(Col("plccfg.col.des", nameof(PlcCardRow.Designation), 330));
        _cards.Columns.Add(Col("plccfg.col.ch", nameof(PlcCardRow.Channels), 150));
        _cards.CellEditEnding += (_, e) =>
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not PlcCardRow row || e.Column.SortMemberPath != nameof(PlcCardRow.Reference)) return;
            var tb = e.EditingElement as TextBox;
            row.Reference = tb?.Text ?? row.Reference;
            var src = _c.Complete(row);
            _status.Text = src != null ? Text.Format("plccfg.found", row.Reference, src) : Text.Format("plccfg.unknown", row.Reference);
            Dispatcher.BeginInvoke(() => _cards.Items.Refresh());
        };
        var add = Btn("plccfg.add", () =>
        {
            Commit(_cards);
            _cards.SelectedItem = _c.AddCard();
            _cards.Items.Refresh();
        });
        var remove = Btn("plccfg.remove", () =>
        {
            Commit(_cards);
            if (_cards.SelectedItem is PlcCardRow r) { _c.Cards.Remove(r); _cards.Items.Refresh(); }
        });
        var complete = Btn("plccfg.complete", () =>
        {
            Commit(_cards);
            int n = _c.Cards.Count(r => _c.Complete(r) != null);
            _status.Text = Text.Format("plccfg.completed", n, _c.Cards.Count);
            _cards.Items.Refresh();
        });
        _cards.ItemsSource = _c.Cards;
        System.Windows.Automation.AutomationProperties.SetName(_cards, Text.Get("plccfg.tab.cards"));
        System.Windows.Automation.AutomationProperties.SetName(_channels, Text.Get("plccfg.tab.mn"));
        var cardsTab = Dock(Bar(add, remove, complete), Hint("plccfg.cards.hint"), _cards);

        // voies et mnémoniques
        _channels.Columns.Add(Col("plccfg.col.card", nameof(PlcChannelRow.Card), 150, true));
        _channels.Columns.Add(Col("plccfg.col.channel", nameof(PlcChannelRow.Name), 60, true));
        _channels.Columns.Add(Col("plccfg.col.addr", nameof(PlcChannelRow.Address), 90, true));
        _channels.Columns.Add(Col("plccfg.col.mn", nameof(PlcChannelRow.Mnemonic), 220));
        _channels.Columns.Add(Col("plccfg.col.comment", nameof(PlcChannelRow.Comment), 300));
        var paste = Btn("plccfg.paste", Paste);
        var channelsTab = Dock(Bar(paste), Hint("plccfg.mn.hint"), _channels);

        _tabs.Items.Add(new TabItem { Header = Text.Get("plccfg.tab.cards"), Content = cardsTab });
        _tabs.Items.Add(new TabItem { Header = Text.Get("plccfg.tab.mn"), Content = channelsTab });
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _tabs) return;
            Commit(_cards); Commit(_channels);
            Read();
            _c.RefreshChannels();
            _channels.ItemsSource = null;
            _channels.ItemsSource = _c.Channels;
        };

        var apply = new Button { Content = Text.Get("plccfg.apply"), MinWidth = 200, Margin = new Thickness(0, 0, 6, 0), IsDefault = true, Padding = new Thickness(10, 3, 10, 3) };
        apply.Click += (_, _) =>
        {
            Commit(_cards); Commit(_channels);
            Read();
            _c.RefreshChannels();
            if (_c.Error is { } err) { _status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText"); _status.Text = err; return; }
            DialogResult = true;
        };
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 90, Padding = new Thickness(10, 3, 10, 3) };
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { apply, cancel } };

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
        DockPanel.SetDock(bottom, System.Windows.Controls.Dock.Bottom);
        DockPanel.SetDock(_status, System.Windows.Controls.Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bottom);
        root.Children.Add(_status);
        root.Children.Add(_tabs);
        Content = root;
        if (_c.Cards.Count == 0) _c.AddCard();
    }

    private void Read()
    {
        _c.Tag = _tag.Text;
        _c.CpuReference = _cpu.Text;
        _c.Manufacturer = _maker.Text;
        _c.InputStart = int.TryParse(_in.Text, out var i) ? i : -1;
        _c.OutputStart = int.TryParse(_out.Text, out var o) ? o : -1;
        if (_format.SelectedIndex >= 0) _c.Format = PlcIoWizard.FormatPresets[_format.SelectedIndex].Format;
    }

    /// <summary>Colle depuis le presse-papiers (copie d'un tableur) : une ligne par voie, « mnémonique » ou « mnémonique ⇥ commentaire », à partir de la voie sélectionnée.</summary>
    private void Paste()
    {
        Commit(_channels);
        if (!Clipboard.ContainsText()) return;
        var lines = Clipboard.GetText().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        int start = Math.Max(0, _channels.SelectedIndex);
        int n = PasteInto(_c.Channels, start, lines);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Volt.Text");
        _status.Text = Text.Format("plccfg.pasted", n);
        _channels.Items.Refresh();
    }

    /// <summary>Recopie les lignes collées dans les voies à partir de <paramref name="start"/> ; retourne le nombre de voies écrites.</summary>
    public static int PasteInto(IList<PlcChannelRow> rows, int start, IReadOnlyList<string> lines)
    {
        int n = 0;
        for (int k = 0; k < lines.Count && start + k < rows.Count; k++)
        {
            var cells = lines[k].Split('\t');
            rows[start + k].Mnemonic = cells[0].Trim();
            if (cells.Length > 1) rows[start + k].Comment = cells[1].Trim();
            n++;
        }
        return n;
    }

    private static void Commit(DataGrid g)
    {
        g.CommitEdit(DataGridEditingUnit.Cell, true);
        g.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private static DataGrid Grid() => new()
    {
        AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single,
        HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
    };

    private static DataGridTextColumn Col(string key, string path, double width, bool readOnly = false) => new()
    {
        Header = Text.Get(key), Binding = new Binding(path) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
        Width = width, IsReadOnly = readOnly, SortMemberPath = path,
    };

    private static FrameworkElement Field(string key, Control box, double width)
    {
        if (width > 0) box.MinWidth = width;
        System.Windows.Automation.AutomationProperties.SetName(box, Text.Get(key));
        return new StackPanel { Margin = new Thickness(0, 0, 12, 4), Children = { new TextBlock { Text = Text.Get(key), Margin = new Thickness(0, 0, 0, 2) }, box } };
    }

    private static Button Btn(string key, Action click)
    {
        var b = new Button { Content = Text.Get(key), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        b.Click += (_, _) => click();
        return b;
    }

    private static StackPanel Bar(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
        foreach (var x in items) p.Children.Add(x);
        return p;
    }

    private static TextBlock Hint(string key) => new() { Text = Text.Get(key), TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 4) };

    private static DockPanel Dock(UIElement top, UIElement hint, UIElement fill)
    {
        var d = new DockPanel { Margin = new Thickness(4) };
        DockPanel.SetDock(top, System.Windows.Controls.Dock.Top);
        DockPanel.SetDock(hint, System.Windows.Controls.Dock.Top);
        d.Children.Add(top);
        d.Children.Add(hint);
        d.Children.Add(fill);
        return d;
    }
}
