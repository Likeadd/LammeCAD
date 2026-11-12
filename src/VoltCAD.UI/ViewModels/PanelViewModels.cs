using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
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
    private string _status = "Bibliothèque en cours de chargement…";

    public ObservableCollection<CategoryNode> Categories { get; } = new();

    public string SearchText { get => _search; set { if (SetProperty(ref _search, value)) Rebuild(); } }
    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }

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
        StatusText = $"{found.Count} / {_catalog.Count} symboles — double-clic pour insérer";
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
    private static readonly HashSet<string> Hidden = new() { "Id", "FolioId", "EqualityContract", "ComponentId" };
    private static readonly HashSet<string> Fixed = new() { "SymbolKey", "Kind" };
    private readonly MainViewModel _main;
    private string _header = "Aucune sélection";

    public PropertiesViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<PropertyRow> Rows { get; } = new();
    public string Header { get => _header; private set => SetProperty(ref _header, value); }

    public void Refresh()
    {
        Rows.Clear();
        var f = _main.ActiveFolio;
        if (f == null) { Header = "Aucun folio"; return; }
        Entity? e;
        if (f.Selection.Count > 1) { Header = $"{f.Selection.Count} objets sélectionnés"; return; }
        if (f.Selection.Count == 1) { e = _main.Doc.Get(f.Selection.Ids.First()); Header = e == null ? "" : Describe(e); }
        else { e = _main.Doc.Get<Folio>(f.FolioId); Header = "Folio"; }
        if (e == null) return;
        foreach (var p in e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => !Hidden.Contains(p.Name)))
        {
            var text = Format(p.GetValue(e));
            if (text == null) continue;
            bool editable = p.SetMethod != null && !Fixed.Contains(p.Name) && IsEditable(p.PropertyType);
            var captured = e; var prop = p;
            Rows.Add(new PropertyRow(p.Name, text, editable ? s => Edit(captured, prop, s) : null));
        }
        if (e is SymbolInstance sym) AddComponentRows(sym);
    }

    /// <summary>Repère du composant (renommage propagé), verrou, fonction et localisation (IEC 81346) de l'équipement du symbole.</summary>
    private void AddComponentRows(SymbolInstance sym)
    {
        var comp = sym.ComponentId is { } cid ? _main.Doc.Get<Component>(cid) : null;
        string Attr(string key) =>
            comp != null && comp.Attributes.TryGetValue(key, out var c) ? c
            : sym.Attributes.TryGetValue(key, out var v) ? v : "";
        bool locked = new[] { comp?.Attributes, sym.Attributes }.Any(a => a is { } m && m.TryGetValue(TagEngine.LockedAttribute, out var l)
            && (l.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || l.Trim() == "1"));
        Rows.Add(new PropertyRow("Repère du composant", _main.TagOf(sym), t => Apply("Repère du composant", () => _main.Tagging.RenameComponent(sym.Id, t))));
        Rows.Add(new PropertyRow("Repère verrouillé", locked ? "true" : "false", t =>
            Apply("Repère verrouillé", () => _main.Tagging.SetLocked(new[] { sym.Id }, bool.Parse(t.Trim().ToLowerInvariant())))));
        Rows.Add(new PropertyRow("Fonction (IEC 81346)", Attr(TagEngine.FunctionAttribute), t => Apply("Fonction", () => _main.Tagging.SetAspect(sym.Id, TagEngine.FunctionAttribute, t))));
        Rows.Add(new PropertyRow("Localisation (IEC 81346)", Attr(TagEngine.LocationAttribute), t => Apply("Localisation", () => _main.Tagging.SetAspect(sym.Id, TagEngine.LocationAttribute, t))));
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
        SymbolInstance s => $"Symbole {s.Tag} ({s.SymbolKey})",
        Wire => "Fil",
        TextItem => "Texte",
        GraphicShape g => $"Forme : {g.Kind}",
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
        if (xy.Length != 2) throw new FormatException("format attendu : x ; y");
        return new Point2(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture));
    }

    private string? Edit(Entity e, PropertyInfo p, string text)
    {
        string? error = null;
        try
        {
            var clone = (Entity)Clone.Invoke(e, null)!;
            p.SetValue(clone, Parse(p.PropertyType, text));
            using var tx = _main.Doc.Begin("Modifier " + p.Name);
            tx.Update(clone);
            tx.Commit();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException or TargetInvocationException)
        {
            error = (ex.InnerException ?? ex).Message;
            _main.Log($"Propriété {p.Name} : {error}");
            Refresh();
        }
        return error;
    }
}
