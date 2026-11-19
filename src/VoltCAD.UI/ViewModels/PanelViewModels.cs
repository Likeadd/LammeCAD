using VoltCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Tagging;
using VoltCAD.Infrastructure.Libraries;

namespace VoltCAD.UI.ViewModels;

public abstract class LibNode : ObservableObject
{
    private bool _expanded;
    public bool IsExpanded { get => _expanded; set => SetProperty(ref _expanded, value); }
}

public sealed class CategoryNode : LibNode
{
    public required string Name { get; init; }
    public required ObservableCollection<SymbolNode> Items { get; init; }
}

public sealed class SymbolNode : LibNode
{
    public required string Key { get; init; }
    public required string Display { get; init; }
}

/// <summary>Arbre catégories → symboles de la bibliothèque, filtré par la zone de recherche.</summary>
public sealed class LibraryViewModel : ObservableObject
{
    private SqliteSymbolCatalog? _catalog;
    private string _search = "";
    private string _status = Text.Get("panelvms.024");

    public ObservableCollection<CategoryNode> Categories { get; } = new();

    public string SearchText { get => _search; set { if (SetProperty(ref _search, value)) Rebuild(); } }
    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Clé du symbole sélectionné dans l'arbre (aperçu) ; nulle si une catégorie ou rien n'est sélectionné.</summary>
    public string? SelectedKey { get => _selected; set => SetProperty(ref _selected, value); }
    private string? _selected;

    public void SetCatalog(SqliteSymbolCatalog catalog) { _catalog = catalog; Rebuild(); }
    public void SetError(string message) => StatusText = message;

    private void Rebuild()
    {
        Categories.Clear();
        if (_catalog == null) return;
        bool searching = !string.IsNullOrWhiteSpace(_search);
        var found = _catalog.Search(_search);
        foreach (var g in found.GroupBy(s => s.Category).OrderBy(g => g.Key, StringComparer.CurrentCulture))
            Categories.Add(new CategoryNode
            {
                Name = $"{g.Key} ({g.Count()})", IsExpanded = searching,
                Items = new ObservableCollection<SymbolNode>(g.Select(s => new SymbolNode { Key = s.Key, Display = $"{s.Name}  [{s.Key}]" })),
            });
        StatusText = Text.Format("panelvms.023", found.Count, _catalog.Count);
    }
}

/// <summary>Une ligne du panneau Propriétés ; la saisie est appliquée par transaction par un délégué (retourne un message d'erreur ou nul).</summary>
public sealed class PropertyRow
{
    private readonly Func<string, string?>? _apply;
    private string _text;

    public PropertyRow(string name, string text, Func<string, string?>? apply) { Name = name; _text = text; _apply = apply; }

    public string Name { get; }
    public bool ReadOnly => _apply == null;

    public string Text
    {
        get => _text;
        set
        {
            if (_apply == null || value == _text) return;
            _text = value;
            _apply(value);
        }
    }
}

/// <summary>Panneau Propriétés : entité sélectionnée (ou folio courant). Les propriétés simples sont éditables par réflexion sur le record.</summary>
public sealed class PropertiesViewModel : ObservableObject
{
    private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly HashSet<string> Hidden = new() { "Id", "FolioId", "EqualityContract", "ComponentId", "StripId", "CableId", "PlcId", "ModuleId" };
    private static readonly HashSet<string> Fixed = new() { "SymbolKey", "Kind" };
    private readonly MainViewModel _main;
    private string _header = Text.Get("panelvms.022");

    public PropertiesViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<PropertyRow> Rows { get; } = new();
    public string Header { get => _header; private set => SetProperty(ref _header, value); }

    private EntityId? _logical;

    /// <summary>Affiche un objet logique (borne, âme, voie…) choisi dans l'explorateur ; un changement de sélection de folio le remplace.</summary>
    public void ShowLogical(EntityId id) { _logical = id; Refresh(); }

    public void ClearLogical() => _logical = null;

    private static bool IsLogical(Entity e) => e is TerminalStrip or Terminal or Cable or CableCore or PlcDevice or IoModule or IoPoint;

    public void Refresh()
    {
        Rows.Clear();
        if (_logical is { } lid)
        {
            if (_main.Doc.Get(lid) is { } le && IsLogical(le)) { Header = ElectricalIssueRow.Describe(lid, _main.Doc); AddReflected(le); AddLogicalRows(le); return; }
            _logical = null;
        }
        var f = _main.ActiveFolio;
        if (f == null) { Header = Text.Get("panelvms.021"); return; }
        Entity? e;
        if (f.Selection.Count > 1) { Header = Text.Format("panelvms.020", f.Selection.Count); return; }
        if (f.Selection.Count == 1) { e = _main.Doc.Get(f.Selection.Ids.First()); Header = e == null ? "" : Describe(e); }
        else { e = _main.Doc.Get<Folio>(f.FolioId); Header = Text.Get("revisionwindow.006"); }
        if (e == null) return;
        AddReflected(e);
        if (e is SymbolInstance sym) AddComponentRows(sym);
    }

    private void AddReflected(Entity e)
    {
        foreach (var p in e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => !Hidden.Contains(p.Name)))
        {
            var text = Format(p.GetValue(e));
            if (text == null) continue;
            bool editable = p.SetMethod != null && !Fixed.Contains(p.Name) && IsEditable(p.PropertyType);
            var captured = e; var prop = p;
            if (!editable && p.PropertyType.IsEnum && Text.Has($"enum.{p.PropertyType.Name}.{text}", Text.French)) text = Text.Get($"enum.{p.PropertyType.Name}.{text}");
            Rows.Add(new PropertyRow(Label(p.Name), text, editable ? s => Edit(captured, prop, s) : null));
        }
    }

    /// <summary>Libellé localisé d'une propriété (clé <c>prop.&lt;Nom&gt;</c>), repli sur le nom de la propriété.</summary>
    private static string Label(string name) => Text.Has("prop." + name, Text.French) ? Text.Get("prop." + name) : name;

    private string? UpdateLogical<T>(EntityId id, string name, Func<T, T> change) where T : Entity =>
        Apply(name, () =>
        {
            using var tx = _main.Doc.Begin(name);
            tx.Update(change(_main.Doc.Get<T>(id) ?? throw new InvalidOperationException(Text.Get("panelvms.019"))));
            tx.Commit();
        });

    /// <summary>Niveaux, ponts, fil et symbole : valeurs imbriquées que la réflexion n'affiche pas.</summary>
    private void AddLogicalRows(Entity e)
    {
        switch (e)
        {
            case Terminal t:
                Rows.Add(new PropertyRow(Text.Get("panelvms.018"), t.Levels.Count.ToString(CultureInfo.InvariantCulture), s => UpdateLogical<Terminal>(t.Id, Text.Get("panelvms.017"), x =>
                {
                    int n = int.Parse(s.Trim(), CultureInfo.InvariantCulture);
                    if (n is < 1 or > 16) throw new ArgumentException(Text.Get("panelvms.016"));
                    return x with { Levels = Enumerable.Range(0, n).Select(i => i < x.Levels.Count ? x.Levels[i] : new TerminalLevel()).ToValueList() };
                })));
                for (int i = 0; i < t.Levels.Count; i++)
                {
                    int k = i;
                    Rows.Add(new PropertyRow(Text.Format("panelvms.015", k + 1), t.Levels[k].Name, s => UpdateLogical<Terminal>(t.Id, Text.Get("panelvms.014"), x => x with { Levels = x.Levels.SetItem(k, x.Levels[k] with { Name = s.Trim() }) })));
                    Rows.Add(new PropertyRow(Text.Format("panelvms.013", k + 1), t.Levels[k].Bridge, s => UpdateLogical<Terminal>(t.Id, Text.Get("panelvms.012"), x => x with { Levels = x.Levels.SetItem(k, x.Levels[k] with { Bridge = s.Trim() }) })));
                    Rows.Add(new PropertyRow(Text.Format("panelvms.011", k + 1), SymbolText(t.Levels[k].Symbol), null));
                }
                break;
            case CableCore c:
                Rows.Add(new PropertyRow(Text.Get("electricalvms.002"), c.Wire is { } w ? (_main.Doc.Get<Wire>(w) is { } wi ? (string.IsNullOrWhiteSpace(wi.Number) ? w.ToString() : wi.Number) : "introuvable") : "", null));
                break;
            case IoPoint p:
                Rows.Add(new PropertyRow(Text.Get("panelvms.010"), SymbolText(p.Symbol), null));
                break;
        }
    }

    private string SymbolText(SymbolLink? l) => l == null ? "" : _main.Doc.Get<SymbolInstance>(l.Symbol) is { } s ? (s.Tag.Length > 0 ? s.Tag : s.SymbolKey) : "introuvable";

    /// <summary>Repère du composant (renommage propagé), verrou, fonction et localisation (IEC 81346) de l'équipement du symbole.</summary>
    private void AddComponentRows(SymbolInstance sym)
    {
        var comp = sym.ComponentId is { } cid ? _main.Doc.Get<Component>(cid) : null;
        string Attr(string key) =>
            comp != null && comp.Attributes.TryGetValue(key, out var c) ? c
            : sym.Attributes.TryGetValue(key, out var v) ? v : "";
        bool locked = new[] { comp?.Attributes, sym.Attributes }.Any(a => a is { } m && m.TryGetValue(TagEngine.LockedAttribute, out var l)
            && (l.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || l.Trim() == "1"));
        Rows.Add(new PropertyRow(Text.Get("panelvms.009"), _main.TagOf(sym), t => Apply(Text.Get("panelvms.009"), () => _main.Tagging.RenameComponent(sym.Id, t))));
        Rows.Add(new PropertyRow(Text.Get("panelvms.008"), locked ? "true" : "false", t =>
            Apply(Text.Get("panelvms.008"), () => _main.Tagging.SetLocked(new[] { sym.Id }, bool.Parse(t.Trim().ToLowerInvariant())))));
        Rows.Add(new PropertyRow(Text.Get("panelvms.007"), Attr(TagEngine.FunctionAttribute), t => Apply(Text.Get("dialogs.002"), () => _main.Tagging.SetAspect(sym.Id, TagEngine.FunctionAttribute, t))));
        Rows.Add(new PropertyRow(Text.Get("panelvms.006"), Attr(TagEngine.LocationAttribute), t => Apply(Text.Get("dialogs.001"), () => _main.Tagging.SetAspect(sym.Id, TagEngine.LocationAttribute, t))));
    }

    private string? Apply(string name, Action action)
    {
        try { action(); return null; }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            _main.Log($"{name} : {ex.Message}");
            Refresh();
            return ex.Message;
        }
    }

    private static string Describe(Entity e) => e switch
    {
        SymbolInstance s => Text.Format("panelvms.005", s.Tag, s.SymbolKey),
        Wire => Text.Get("electricalvms.002"),
        TextItem => Text.Get("mainviewmodel.003"),
        GraphicShape g => Text.Format("panelvms.004", g.Kind),
        _ => e.GetType().Name,
    };

    private static bool IsEditable(Type t) => t == typeof(string) || t == typeof(double) || t == typeof(int) || t == typeof(bool)
        || t == typeof(uint) || t == typeof(Point2) || t.IsEnum;

    private static string? Format(object? v) => v switch
    {
        null => "",
        string s => s,
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        uint u => "#" + u.ToString("X8", CultureInfo.InvariantCulture),
        Point2 p => FormattableString.Invariant($"{p.X:0.###} ; {p.Y:0.###}"),
        Enum or int => Convert.ToString(v, CultureInfo.InvariantCulture),
        _ => null,   // collections, objets imbriqués : non affichés
    };

    private static object Parse(Type t, string s)
    {
        if (t == typeof(string)) return s;
        if (t.IsEnum) return Enum.Parse(t, s, true);
        if (t == typeof(bool)) return bool.Parse(s);
        if (t == typeof(double)) return double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);
        if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
        if (t == typeof(uint)) return uint.Parse(s.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var xy = s.Replace(',', '.').Split(';', StringSplitOptions.TrimEntries);
        if (xy.Length != 2) throw new FormatException(Text.Get("panelvms.003"));
        return new Point2(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture));
    }

    private string? Edit(Entity e, PropertyInfo p, string text)
    {
        string? error = null;
        try
        {
            var clone = (Entity)Clone.Invoke(e, null)!;
            p.SetValue(clone, Parse(p.PropertyType, text));
            using var tx = _main.Doc.Begin(Text.Get("panelvms.002") + p.Name);
            tx.Update(clone);
            tx.Commit();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException or TargetInvocationException)
        {
            error = (ex.InnerException ?? ex).Message;
            _main.Log(Text.Format("panelvms.001", p.Name, error));
            Refresh();
        }
        return error;
    }
}
