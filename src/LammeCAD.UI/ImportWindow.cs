using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Import;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Ligne de l'aperçu d'import : ligne du fichier, action, clé, changements, messages.</summary>
public sealed record ImportRowView(int Line, string Action, string Key, string Changes, string Messages, bool HasError);

/// <summary>
/// Import de listes : nature, fichier, feuille, encodage et séparateur (détectés, forçables), correspondance des colonnes, mode, politique ; aperçu ligne par ligne,
/// résumé, « Appliquer » grisé si le plan est inapplicable. Le fichier n'est lu qu'une fois par choix de fichier/feuille/encodage/séparateur ; les autres réglages
/// replanifient sur la même table. Articles : mention « non annulable ». La logique est dans <see cref="ImportService"/>.
/// </summary>
public sealed class ImportWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ComboBox _kind = new() { Width = 140 }, _sheet = new() { Width = 140 }, _encoding = new() { Width = 110 }, _delimiter = new() { Width = 90 },
        _mode = new() { Width = 170 }, _policy = new() { Width = 220 };
    private readonly TextBox _path = new() { Width = 420 };
    private readonly CheckBox _strips = new() { Content = Text.Get("importwindow.040"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _errorsOnly = new() { Content = Text.Get("importwindow.039"), Margin = new Thickness(8, 0, 0, 0) };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true };
    private readonly StackPanel _mapping = new();
    private readonly TextBlock _summary = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warning = new() { Margin = new Thickness(4), Foreground = Brushes.DarkOrange, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { Content = Text.Get("importwindow.038"), IsEnabled = false, MinWidth = 90, Margin = new Thickness(4) };
    private readonly CheckBox _obsolete = new() { Content = Text.Get("p15.l5b.obsolete.option"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly ComboBox _profiles = new() { Width = 200 };
    private readonly Button _profileLoad = new() { Content = Text.Get("p15.l5b.profile.load"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) },
        _profileSave = new() { Content = Text.Get("p15.l5b.profile.save"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) },
        _profileDelete = new() { Content = Text.Get("p15.l5b.profile.delete"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
    private string _profileName = "";
    private ImportPreview? _preview;
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);
    private bool _loading;

    private static (string Label, ExchangeKind Kind)[] Kinds =>
        new (string Label, ExchangeKind Kind)[] { (Text.Get("importwindow.037"), ExchangeKind.Components), (Text.Get("importwindow.036"), ExchangeKind.Terminals), (Text.Get("importwindow.035"), ExchangeKind.Cables), (Text.Get("importwindow.034"), ExchangeKind.Articles) };

    public ImportWindow(MainViewModel vm, ExchangeKind? kind)
    {
        _vm = vm;
        Title = Text.Get("importwindow.033");
        Width = 1150; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        foreach (var (l, _) in Kinds) _kind.Items.Add(l);
        _kind.SelectedIndex = kind is { } k ? Array.FindIndex(Kinds, x => x.Kind == k) : 0;
        foreach (var e in new[] { Text.Get("importwindow.032"), "utf-8", "utf-16le", "utf-16be", "windows-1252" }) _encoding.Items.Add(e);
        foreach (var d in new[] { Text.Get("importwindow.032"), ";", ",", Text.Get("importwindow.031") }) _delimiter.Items.Add(d);
        _encoding.SelectedIndex = 0; _delimiter.SelectedIndex = 0;
        foreach (var m in new[] { Text.Get("importwindow.030"), Text.Get("importwindow.029"), Text.Get("importwindow.028") }) _mode.Items.Add(m);
        foreach (var p in new[] { Text.Get("importwindow.027"), Text.Get("importwindow.026") }) _policy.Items.Add(p);
        _mode.SelectedIndex = 0; _policy.SelectedIndex = 0;

        var browse = new Button { Content = Text.Get("importwindow.025"), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
        browse.Click += (_, _) =>
        {
            var f = _vm.Ui.PickOpenFile(Text.Get("importwindow.024"), Text.Get("importwindow.023"));
            if (f != null) { _path.Text = f; ResetMapping(); Refresh(true); }
        };
        var top = new WrapPanel { Margin = new Thickness(4) };
        foreach (var (label, c) in new (string, FrameworkElement)[]
        {
            (Text.Get("importwindow.022"), _kind), (Text.Get("importwindow.021"), _path), ("", browse), (Text.Get("importwindow.020"), _sheet), (Text.Get("importwindow.019"), _encoding), (Text.Get("importwindow.018"), _delimiter),
        })
        {
            // libellé et champ groupés : le retour à la ligne ne les sépare pas ; le libellé nomme le champ (lecteur d'écran)
            if (label.Length == 0) { top.Children.Add(c); continue; }
            var text = new TextBlock { Text = label, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetLabeledBy(c, text);
            top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { text, c } });
        }
        GridKit.Named(_mode, Text.Get("import.mode"));
        GridKit.Named(_policy, Text.Get("import.policy"));
        GridKit.Named(_grid, Text.Get("importwindow.033"));
        var options = new WrapPanel { Margin = new Thickness(4) };
        foreach (FrameworkElement c in new FrameworkElement[] { _mode, _policy, _strips, _obsolete, _errorsOnly }) { if (c is ComboBox) c.Margin = new Thickness(4, 0, 0, 0); options.Children.Add(c); }
        var profileBar = new WrapPanel { Margin = new Thickness(4) };
        profileBar.Children.Add(new TextBlock { Text = Text.Get("p15.l5b.profile.label"), Margin = new Thickness(8, 4, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        GridKit.Named(_profiles, Text.Get("p15.l5b.profile.label"));
        foreach (var c in new FrameworkElement[] { _profiles, _profileLoad, _profileSave, _profileDelete }) profileBar.Children.Add(c);
        _profileLoad.Click += (_, _) => LoadProfile();
        _profileSave.Click += (_, _) => SaveProfile();
        _profileDelete.Click += (_, _) => DeleteProfile();
        _obsolete.Click += (_, _) => Refresh(false);
        ReloadProfiles();

        _kind.SelectionChanged += (_, _) => { if (!_loading) { ResetMapping(); ReloadProfiles(); Refresh(true); } };
        _sheet.SelectionChanged += (_, _) => { if (!_loading) { ResetMapping(); Refresh(true); } };
        _encoding.SelectionChanged += (_, _) => { if (!_loading) Refresh(true); };
        _delimiter.SelectionChanged += (_, _) => { if (!_loading) Refresh(true); };
        _mode.SelectionChanged += (_, _) => { if (!_loading) Refresh(false); };
        _policy.SelectionChanged += (_, _) => { if (!_loading) Refresh(false); };
        _strips.Click += (_, _) => Refresh(false);
        _errorsOnly.Click += (_, _) => ShowRows();
        _path.LostFocus += (_, _) => { if (_preview == null || _preview.Path != _path.Text) { ResetMapping(); Refresh(true); } };

        foreach (var (h, p, w) in new[] { (Text.Get("importwindow.017"), nameof(ImportRowView.Line), 55.0), (Text.Get("importwindow.016"), nameof(ImportRowView.Action), 100.0), (Text.Get("importwindow.015"), nameof(ImportRowView.Key), 150.0), (Text.Get("importwindow.014"), nameof(ImportRowView.Changes), 360.0) })
            _grid.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(p), Width = w });
        _grid.Columns.Add(new DataGridTextColumn { Header = Text.Get("importwindow.013"), Binding = new Binding(nameof(ImportRowView.Messages)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var rowStyle = new Style(typeof(DataGridRow));
        var err = new DataTrigger { Binding = new Binding(nameof(ImportRowView.HasError)), Value = true };
        err.Setters.Add(new Setter(Control.BackgroundProperty, new System.Windows.DynamicResourceExtension("Volt.ErrorBg")));
        err.Setters.Add(new Setter(Control.ForegroundProperty, new System.Windows.DynamicResourceExtension("Volt.ErrorText")));
        rowStyle.Triggers.Add(err);
        _grid.RowStyle = rowStyle;

        _apply.Click += (_, _) => Apply();
        var close = new Button { Content = Text.Get("importwindow.012"), IsCancel = true, MinWidth = 90, Margin = new Thickness(4) };
        close.Click += (_, _) => Close();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { _apply, close } };

        var mappingBox = new GroupBox { Header = Text.Get("importwindow.011"), Content = new ScrollViewer { Content = _mapping, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        var head = new StackPanel { Children = { top, options, profileBar, mappingBox, _warning, _summary } };
        var root = new DockPanel { Margin = new Thickness(6) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bar);
        root.Children.Add(_grid);
        Content = root;
    }

    private ExchangeKind SelectedKind => Kinds[Math.Max(0, _kind.SelectedIndex)].Kind;

    private ImportOptions Options() => new(SelectedKind,
        _mode.SelectedIndex switch { 1 => ImportMode.CreateOnly, 2 => ImportMode.UpdateOnly, _ => ImportMode.CreateAndUpdate },
        _policy.SelectedIndex == 1 ? ImportPolicy.SkipInvalidRows : ImportPolicy.AllOrNothing, _strips.IsChecked == true,
        new ValueMap(_overrides.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))), _preview?.Options.Seed ?? default,
        ObsoleteMissingOfManufacturer: SelectedKind == ExchangeKind.Articles && _obsolete.IsChecked == true);

    private TabularReadOptions ReadOptions() => new(_sheet.SelectedItem as string,
        _encoding.SelectedIndex > 0 ? (string)_encoding.SelectedItem : null,
        _delimiter.SelectedIndex switch { 1 => ';', 2 => ',', 3 => '\t', _ => null });

    private void Refresh(bool reread)
    {
        if (string.IsNullOrWhiteSpace(_path.Text)) return;
        try
        {
            _warning.Text = SelectedKind == ExchangeKind.Articles ? Text.Get("importwindow.010") : "";
            _obsolete.Visibility = SelectedKind == ExchangeKind.Articles ? Visibility.Visible : Visibility.Collapsed;
            if (reread || _preview == null)
            {
                var read = reread && _preview != null && _preview.Path == _path.Text ? ReadOptions() : new TabularReadOptions(null, _encoding.SelectedIndex > 0 ? (string)_encoding.SelectedItem : null, ReadOptions().Delimiter);
                _preview = _vm.ImportSvc.Preview(_path.Text.Trim(), Options(), read) with { Profile = _profileName };
                _loading = true;
                _sheet.Items.Clear();
                foreach (var s in _preview.Sheets) _sheet.Items.Add(s);
                _sheet.SelectedItem = _preview.Table.Source.Sheet;
                _loading = false;
            }
            else _preview = _vm.ImportSvc.Replan(_preview, Options());
            BuildMapping();
            ShowRows();
        }
        catch (Exception ex) when (ex is ImportException or IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            _preview = null;
            _grid.ItemsSource = null;
            _apply.IsEnabled = false;
            _summary.Text = ex.Message;
        }
    }

    private void ResetMapping() { _overrides.Clear(); _profileName = ""; }

    private void ReloadProfiles()
    {
        _profiles.Items.Clear();
        foreach (var m in _vm.MappingStore.List().Where(m => m.Kind == SelectedKind)) _profiles.Items.Add(m.Name);
        if (_profiles.Items.Count > 0) _profiles.SelectedIndex = 0;
    }

    /// <summary>Applique le profil choisi à la table lue : remplace la correspondance courante ; les saisies faites ensuite priment. En-têtes absents : signalés.</summary>
    private void LoadProfile()
    {
        if (_profiles.SelectedItem is not string name) return;
        if (_preview == null) { _vm.Ui.Warn(Text.Get("p15.l5b.profile.nofile")); return; }
        var r = _vm.MappingStore.Load(name);
        if (!r.IsOk) { _vm.Ui.Warn(r.Error!); return; }
        var applied = r.Value!.Apply(_preview.Table);
        _overrides.Clear();
        foreach (var kv in applied.Overrides) _overrides[kv.Key] = kv.Value;
        _profileName = name;
        _preview = _preview with { Profile = name };
        Refresh(false);
        var missing = applied.MissingHeaders.Count > 0 ? " " + Text.Format("p15.l5b.profile.missing", string.Join(", ", applied.MissingHeaders)) : "";
        _warning.Text = (_warning.Text.Length > 0 ? _warning.Text + Environment.NewLine : "") + Text.Format("p15.l5b.profile.loaded", name, applied.Overrides.Count) + missing;
    }

    /// <summary>Enregistre la correspondance effective (en-tête du fichier → champ) sous un nom choisi.</summary>
    private void SaveProfile()
    {
        if (_preview == null) { _vm.Ui.Warn(Text.Get("p15.l5b.profile.nofile")); return; }
        var name = _vm.Ui.PromptText(Text.Get("p15.l5b.profile.save"), Text.Get("p15.l5b.profile.saveprompt"), _profileName);
        if (name == null) return;
        var kind = _preview.Options.Kind;
        var cols = ExchangeSchema.Columns(kind);
        var map = ExchangeSchema.Map(kind, _preview.Table.Header, _preview.Options.ColumnOverrides);
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int j = 0; j < cols.Count; j++)
            if (map.FieldToColumn[j] is { } col && !string.IsNullOrWhiteSpace(_preview.Table.Header[col])) pairs[_preview.Table.Header[col]] = cols[j].Field;
        var saved = _vm.MappingStore.Save(new ImportMapping(name.Trim(), kind, new ValueMap(pairs)));
        if (!saved.IsOk) { _vm.Ui.Warn(saved.Error!); return; }
        _profileName = name.Trim();
        _preview = _preview with { Profile = _profileName };
        ReloadProfiles();
        _profiles.SelectedItem = _profileName;
        _vm.Ui.Info(Text.Format("p15.l5b.profile.saved", _profileName));
    }

    private void DeleteProfile()
    {
        if (_profiles.SelectedItem is not string name) return;
        if (!_vm.Ui.AskYesNo(Text.Format("p15.l5b.profile.deleteconfirm", name), warning: true)) return;
        _vm.MappingStore.Delete(name);
        ReloadProfiles();
    }

    private void BuildMapping()
    {
        _mapping.Children.Clear();
        var p = _preview!;
        var cols = ExchangeSchema.Columns(p.Options.Kind);
        var map = ExchangeSchema.Map(p.Options.Kind, p.Table.Header, p.Options.ColumnOverrides);
        for (int i = 0; i < p.Table.Header.Count; i++)
        {
            var h = p.Table.Header[i];
            if (string.IsNullOrWhiteSpace(h)) continue;
            var combo = GridKit.Named(new ComboBox { Width = 220, IsEditable = false }, h);
            combo.Items.Add("(ignorer)");
            foreach (var c in cols) combo.Items.Add(c.Header);
            string key = ExchangeText.Fold(h);
            int fi = Enumerable.Range(0, cols.Count).FirstOrDefault(j => map.FieldToColumn[j] == i, -1);
            combo.SelectedIndex = fi >= 0 ? fi + 1 : 0;
            if (fi < 0 && map.Attributes.Any(a => a.Column == i)) { combo.Items.Add(ExchangeSchema.AttributeHeaderPrefix + map.Attributes.First(a => a.Column == i).Name); combo.SelectedIndex = combo.Items.Count - 1; }
            // catalogue d'articles : toute colonne peut devenir une caractéristique libre (nom = en-tête du fichier)
            if (p.Options.Kind == ExchangeKind.Articles && combo.Items.Count <= cols.Count + 1 && ExchangeSchema.AttributeName("attr." + h.Trim()) is { } free)
                combo.Items.Add(ExchangeSchema.AttributeHeaderPrefix + free);
            combo.SelectionChanged += (_, _) =>
            {
                if (_loading) return;
                _overrides[key] = combo.SelectedIndex <= 0 ? "" : combo.SelectedIndex <= cols.Count ? cols[combo.SelectedIndex - 1].Field : "attr." + ((string)combo.SelectedItem)[ExchangeSchema.AttributeHeaderPrefix.Length..];
                Refresh(false);
            };
            _mapping.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = h, Width = 220, VerticalAlignment = VerticalAlignment.Center }, combo } });
        }
    }

    private void ShowRows()
    {
        var p = _preview?.Plan;
        if (p == null) return;
        var byLine = p.Messages.Where(m => m.Line > 0).GroupBy(m => m.Line).ToDictionary(g => g.Key, g => g.ToList());
        var rows = p.Rows.Select(r =>
        {
            var ms = byLine.GetValueOrDefault(r.Line) ?? new List<ImportMessage>();
            return new ImportRowView(r.Line, ActionText(r.Action), r.Key, string.Join(" ; ", r.Changes.Select(c => $"{c.Field}: « {c.Old} » → « {c.New} »")),
                string.Join(" | ", ms.Select(m => $"[{m.Code}] {m.Text}")), ms.Any(m => m.Severity == ImportSeverity.Error));
        });
        if (_errorsOnly.IsChecked == true) rows = rows.Where(r => r.HasError);
        _grid.ItemsSource = rows.ToList();
        var s = p.Summary;
        var fileMsgs = string.Join("\n", p.Messages.Where(m => m.Line == 0).Select(m => $"{m.Severity} [{m.Code}] {m.Text}"));
        _summary.Text = Text.Format("importwindow.009", s.Created, s.Updated, s.Unchanged, s.Skipped, s.Rejected, s.BlankLines, s.Errors, s.Warnings)
            + (fileMsgs.Length > 0 ? "\n" + fileMsgs : "");
        _apply.IsEnabled = p.CanApply;
    }

    private static string ActionText(RowAction a) => a switch
    {
        RowAction.Create => Text.Get("importwindow.008"), RowAction.Update => Text.Get("importwindow.007"), RowAction.Unchanged => Text.Get("importwindow.006"), RowAction.Skipped => Text.Get("importwindow.005"), _ => Text.Get("importwindow.004"),
    };

    private void Apply()
    {
        if (_preview == null) return;
        try
        {
            if (_preview.Plan.Kind == ExchangeKind.Articles && !_vm.Ui.AskYesNo(Text.Get("importwindow.003"), warning: true)) return;
            _vm.ApplyImport(_preview);
            _vm.Ui.Info(Text.Get("importwindow.002"));
            _preview = null;
            Refresh(true);
        }
        catch (StalePlanException)
        {
            _vm.Ui.Warn(Text.Get("importwindow.001"));
            if (_preview != null) { _preview = _vm.ImportSvc.Replan(_preview, Options()); ShowRows(); }
        }
        catch (StaleCatalogException ex)
        {
            _vm.Ui.Warn(ex.Message);
            Refresh(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            _vm.Ui.Warn(ex.Message);
        }
    }
}
