using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Projects;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;

namespace LammeCAD.UI.ViewModels;

/// <summary>Vues de l'explorateur (spec 18 § 5), dans l'ordre des onglets.</summary>
public enum ExplorerView { Project, Folios, Components, Terminals, Cables, Plcs, Layers }

public enum ExplorerKind { FolioGroup, Folio, Device, Symbol, UnusedComponent, Strip, Terminal, Cable, Core, Plc, Module, IoPoint, Layer }

/// <summary>Entrée du menu contextuel d'un nœud : toujours une commande existante du registre.</summary>
public sealed record ExplorerMenuItem(string CommandId, string Title, string Gesture, bool Enabled, object? Parameter);

/// <summary>Commandes existantes proposées par genre de nœud ; un genre sans commande n'affiche aucune action.</summary>
public static class ExplorerActions
{
    private static readonly Dictionary<ExplorerKind, string[]> Map = new()
    {
        [ExplorerKind.FolioGroup] = new[] { "folio.add" },
        [ExplorerKind.Folio] = new[] { "folio.properties", "folio.rename", "folio.delete", "folio.add", "folio.renumber", "folio.renumber.from", "folio.insert.before", "folio.insert.after", "folio.duplicate", "folio.move.up", "folio.move.down", "folio.section.set", "folio.number.set", "variant.assign" },
        [ExplorerKind.Device] = new[] { "component.rename", "component.edit.properties", "component.attribute.edit" },
        [ExplorerKind.Symbol] = new[] { "component.rename", "component.edit.properties", "component.attribute.edit", "edit.delete" },
        [ExplorerKind.Strip] = new[] { "terminal.add", "terminal.diagram.view", "terminal.strip.generate", "terminal.strip.report", "terminal.strip.delete" },
        [ExplorerKind.Terminal] = new[] { "terminal.bridge", "terminal.assign-symbols" },
        [ExplorerKind.Cable] = new[] { "cable.properties", "cable.wire.assign", "cable.conductors.report", "cable.delete" },
        [ExplorerKind.Core] = new[] { "cable.properties" },
        [ExplorerKind.Plc] = new[] { "plc.module.add", "plc.io.generate", "plc.delete" },
        [ExplorerKind.Module] = new[] { "plc.module.move", "plc.module.remove" },
        [ExplorerKind.IoPoint] = new[] { "plc.io.edit", "plc.assign-symbols" },
        [ExplorerKind.Layer] = new[] { "layer.current", "layer.rename", "layer.delete", "layer.assign", "layer.new" },
    };

    public static IReadOnlyList<string> For(ExplorerKind kind) => Map.TryGetValue(kind, out var ids) ? ids : Array.Empty<string>();

    /// <summary>Commande de la touche F2, ou nul.</summary>
    public static string? Rename(ExplorerKind kind) => kind switch
    {
        ExplorerKind.Folio => "folio.rename",
        ExplorerKind.Device or ExplorerKind.Symbol => "component.rename",
        ExplorerKind.Layer => "layer.rename",
        _ => null,
    };

    /// <summary>Commande de la touche Suppr, ou nul.</summary>
    public static string? Delete(ExplorerKind kind) => kind switch
    {
        ExplorerKind.Folio => "folio.delete",
        ExplorerKind.Symbol => "edit.delete",
        ExplorerKind.Strip => "terminal.strip.delete",
        ExplorerKind.Cable => "cable.delete",
        ExplorerKind.Plc => "plc.delete",
        ExplorerKind.Module => "plc.module.remove",
        ExplorerKind.Layer => "layer.delete",
        _ => null,
    };
}

/// <summary>Liste observable mise à jour par différence ; au-delà de quelques écarts, une seule notification « réinitialisation ».</summary>
public sealed class ExplorerNodeList : ObservableCollection<ExplorerNode>
{
    private const int IncrementalLimit = 32;

    public void Sync(IReadOnlyList<ExplorerNode> target)
    {
        if (Count == target.Count)
        {
            bool same = true;
            for (int i = 0; same && i < Count; i++) same = ReferenceEquals(Items[i], target[i]);
            if (same) return;
        }
        var wanted = new HashSet<ExplorerNode>(target, ReferenceEqualityComparer.Instance);
        int removals = Items.Count(x => !wanted.Contains(x));
        int additions = target.Count - (Count - removals);
        if (removals + additions > IncrementalLimit)
        {
            Items.Clear();
            foreach (var n in target) Items.Add(n);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            return;
        }
        for (int i = Count - 1; i >= 0; i--)
            if (!wanted.Contains(this[i])) RemoveAt(i);
        for (int i = 0; i < target.Count; i++)
        {
            if (i < Count && ReferenceEquals(this[i], target[i])) continue;
            int at = IndexOf(target[i]);
            if (at >= 0) Move(at, i); else Insert(i, target[i]);
        }
    }
}

/// <summary>Nœud d'explorateur. <see cref="Children"/> = enfants affichés (après recherche) ; l'objet est conservé d'une mise à jour à l'autre.</summary>
public sealed class ExplorerNode : ObservableObject
{
    private string _text = "";
    private bool _modified, _expanded, _selected, _generated;

    internal ExplorerNode(string id, ExplorerKind kind) { Id = id; Kind = kind; }

    /// <summary>Clé stable dans sa vue.</summary>
    public string Id { get; }
    public ExplorerKind Kind { get; }
    /// <summary>Objet du document représenté (nul : groupe, calque implicite).</summary>
    public EntityId? Entity { get; internal set; }
    /// <summary>Symbole dessiné vers lequel naviguer.</summary>
    public EntityId? Target { get; internal set; }
    /// <summary>Nom brut (calque).</summary>
    public string Name { get; internal set; } = "";
    public string Text { get => _text; internal set { if (SetProperty(ref _text, value)) OnPropertyChanged(nameof(AccessibleText)); } }
    public bool IsModified { get => _modified; internal set { if (SetProperty(ref _modified, value)) OnPropertyChanged(nameof(AccessibleText)); } }
    /// <summary>Folio généré de fin de dossier (régénéré par « Mettre à jour les folios générés »).</summary>
    public bool IsGenerated { get => _generated; internal set { if (SetProperty(ref _generated, value)) OnPropertyChanged(nameof(AccessibleText)); } }
    public bool IsExpanded { get => _expanded; set => SetProperty(ref _expanded, value); }
    public bool IsSelected { get => _selected; set => SetProperty(ref _selected, value); }
    public string AccessibleText => (IsModified ? Text + LammeCAD.Application.Localization.Text.Get("explorer.modified.suffix") : Text)
        + (IsGenerated ? LammeCAD.Application.Localization.Text.Get("p20b.indicator.suffix") : "");
    public IReadOnlyList<string> Actions => ExplorerActions.For(Kind);
    internal IReadOnlyList<ExplorerNode> All { get; set; } = Array.Empty<ExplorerNode>();
    public ExplorerNodeList Children { get; } = new();
}

/// <summary>Une vue : racines affichées, nombre d'éléments (hors recherche) et mention « vide ».</summary>
public sealed class ExplorerBranch : ObservableObject
{
    private int _count;
    private bool _noMatch;

    internal ExplorerBranch(ExplorerView view) => View = view;

    public ExplorerView View { get; }
    public string Title => Text.Get("explorer.view." + View.ToString().ToLowerInvariant());
    public int Count { get => _count; internal set { if (SetProperty(ref _count, value)) OnPropertyChanged(nameof(Header)); } }
    public string Header => Text.Format("explorer.count", Title, Count);
    public ExplorerNodeList Roots { get; } = new();
    internal IReadOnlyList<ExplorerNode> All { get; set; } = Array.Empty<ExplorerNode>();
    internal Dictionary<string, ExplorerNode> Cache { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Message affiché quand la vue ne montre rien.</summary>
    public string EmptyText => Text.Get(_noMatch ? "explorer.nomatch" : "explorer.empty");
    public bool IsEmpty => Roots.Count == 0;
    /// <summary>Vide à cause de la recherche, et non parce que le projet n'a rien à montrer.</summary>
    public bool NoMatch => _noMatch && IsEmpty;

    internal void Shown(bool filtering)
    {
        _noMatch = filtering && All.Count > 0;
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(NoMatch));
    }
}

/// <summary>
/// Explorateur de projet (spec 18 § 5) : sept vues reconstruites par différence depuis le document, indicateurs de modification, recherche commune,
/// actions par commandes existantes, réordonnancement des folios. Hors document : aucune écriture propre (tout passe par une commande ou un service).
/// Panneau masqué : la reconstruction est différée jusqu'à son affichage ou jusqu'à la première lecture d'une vue.
/// </summary>
public sealed class ProjectExplorerViewModel : ObservableObject
{
    private readonly record struct Spec(string Key, ExplorerKind Kind, string Text, bool Modified, EntityId? Entity, EntityId? Target = null, string Name = "", List<Spec>? Children = null, bool Generated = false);

    private readonly MainViewModel _main;
    private readonly ModificationTracker _tracker = new();
    private ProjectDocument? _doc;
    private LammeCAD.Application.Tagging.CrossReferenceService? _refs;
    private Dictionary<string, bool>? _expansionBeforeSearch;
    private string _query = "";

    /// <summary>Les composants suivent les renvois croisés (différés) ; les autres vues suivent le document.</summary>
    [Flags]
    private enum Part { None = 0, Views = 1, Components = 2, All = Views | Components }

    private readonly IReadOnlyList<ExplorerBranch> _branches;
    private Part _stale;
    private bool _shown = true;

    public ProjectExplorerViewModel(MainViewModel main)
    {
        _main = main;
        _branches = Enum.GetValues<ExplorerView>().Select(v => new ExplorerBranch(v)).ToList();
    }

    public IReadOnlyList<ExplorerBranch> Branches
    {
        get { Flush(); return _branches; }
    }
    public ExplorerBranch Project => Branches[(int)ExplorerView.Project];
    public ExplorerBranch Folios => Branches[(int)ExplorerView.Folios];
    public ExplorerBranch Components => Branches[(int)ExplorerView.Components];
    public ExplorerBranch Terminals => Branches[(int)ExplorerView.Terminals];
    public ExplorerBranch Cables => Branches[(int)ExplorerView.Cables];
    public ExplorerBranch Plcs => Branches[(int)ExplorerView.Plcs];
    public ExplorerBranch Layers => Branches[(int)ExplorerView.Layers];

    /// <summary>Folio actif dans la liste des folios.</summary>
    public ExplorerNode? SelectedFolioNode
    {
        get => _main.ActiveFolio is { } f ? Folios.Roots.FirstOrDefault(n => n.Entity == f.FolioId) : null;
        set { if (value != null) Select(value); }
    }

    // ---------- suivi du document ----------

    /// <summary>Réagit aux notifications du modèle principal : le titre est notifié après tout changement de document et tout enregistrement.</summary>
    internal void OnMainPropertyChanged(string? name)
    {
        switch (name)
        {
            case nameof(MainViewModel.Title):
                if (!ReferenceEquals(_doc, _main.Doc)) Attach(_main.Doc);
                // « non modifié » = état égal au dernier enregistrement : la base peut être reprise sans risque
                else if (!_doc.IsDirty && _tracker.HasModifications) { _tracker.Reset(_doc.Entities); Rebuild(); }
                break;
            case nameof(MainViewModel.ActiveFolio):
                if (ReferenceEquals(_doc, _main.Doc)) SyncSelection();
                break;
            case nameof(MainViewModel.ExplorerFilter):
                Search(_main.ExplorerFilter);
                break;
        }
    }

    private void Attach(ProjectDocument doc)
    {
        if (_doc != null) _doc.Changed -= OnDocChanged;
        if (_refs != null) _refs.Updated -= OnRefsUpdated;
        _doc = doc;
        _refs = _main.CrossRefs;
        _tracker.Reset(doc.Entities);
        // abonnés après le modèle principal : arbres et renvois sont déjà reconstruits quand ces gestionnaires s'exécutent
        doc.Changed += OnDocChanged;
        _refs.Updated += OnRefsUpdated;
        foreach (var b in _branches) b.Cache.Clear();
        _expansionBeforeSearch = null;
        Rebuild();
    }

    private void OnDocChanged(object? sender, DocumentChangedEventArgs e)
    {
        bool load = e.Kind == ChangeKind.Load;
        if (load) _tracker.Reset(_doc!.Entities);
        else _tracker.Apply(e.Effective);
        // renvois en retard : leur recalcul reconstruira les composants ; à jour : seules leurs marques peuvent avoir changé
        bool components = load || (!_refs!.IsStale && e.Effective.Changes.Any(c => (c.After ?? c.Before) is LammeCAD.Domain.Entities.Component or SymbolInstance));
        Invalidate(components ? Part.All : Part.Views);
    }

    private void OnRefsUpdated(object? sender, EventArgs e) => Invalidate(Part.Components);

    /// <summary>Visibilité du panneau (signalée par la vue).</summary>
    internal void SetShown(bool shown)
    {
        _shown = shown;
        if (shown) Flush();
    }

    private void Invalidate(Part parts)
    {
        _stale |= parts;
        if (_shown) Flush();
        else MarkLayerRows();   // le panneau des calques peut être visible quand l'explorateur ne l'est pas
    }

    private void Flush()
    {
        if (_stale == Part.None || _doc == null) return;
        var parts = _stale;
        _stale = Part.None;
        Build(parts);
    }

    private void MarkLayerRows()
    {
        if (_doc == null) return;
        var table = _main.CurrentLayers;
        foreach (var row in _main.Layers.Rows)
            row.IsModified = table.Get(row.Name).Definition is { } d && _tracker.IsModified(d);
    }

    // ---------- construction ----------

    /// <summary>Nombre de constructions de la vue des composants et des autres vues (tests de performance).</summary>
    internal int ComponentBuilds, ViewBuilds;

    public void Rebuild() => Invalidate(Part.All);

    private void Build(Part parts)
    {
        if (parts.HasFlag(Part.Components))
        {
            ComponentBuilds++;
            var components = _main.Components.Nodes.Select(DeviceSpec).ToList();
            Apply(_branches[(int)ExplorerView.Components], components, components.Count);
        }
        if (parts.HasFlag(Part.Views)) BuildViews();
        ApplySearch(expand: false, parts);
        SyncSelection();
    }

    private void BuildViews()
    {
        var doc = _doc!;
        ViewBuilds++;
        var titles = _main.Folios.ToDictionary(f => f.FolioId, f => f.Title);
        var folios = doc.Folios.Select(f => (f, Spec: new Spec(f.Id.ToString(), ExplorerKind.Folio,
            titles.TryGetValue(f.Id, out var t) ? t : $"{f.Number} - {f.Name}", _tracker.IsFolioContentModified(f.Id), f.Id,
            Generated: LammeCAD.Domain.Reports.EndFolioGenerator.IsGeneratedFolio(f)))).ToList();

        // sections du dossier (garde, sommaire, schémas, borniers, câbles, implantation, nomenclature ; sections libres parmi les schémas)
        var bySection = folios.GroupBy(x => LammeCAD.Domain.Dossier.FolioSections.Of(x.f)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        Apply(_branches[(int)ExplorerView.Project], LammeCAD.Domain.Dossier.FolioSections.Order(folios.Select(x => x.f)).Select(key =>
        {
            var children = bySection[key].Select(x => x.Spec).ToList();
            return new Spec("group:" + key, ExplorerKind.FolioGroup, Text.Format("explorer.count", LammeCAD.Application.Reports.EndFolioService.SectionName(key), children.Count),
                children.Any(c => c.Modified), null, Children: children);
        }).ToList(), folios.Count);
        Apply(_branches[(int)ExplorerView.Folios], folios.Select(x => x.Spec).ToList(), folios.Count);

        var strips = _main.Trees.Strips.Select(n => LogicalSpec(n, 0, ExplorerKind.Strip, ExplorerKind.Terminal)).ToList();
        Apply(_branches[(int)ExplorerView.Terminals], strips, strips.Count);
        var cables = _main.Trees.Cables.Select(n => LogicalSpec(n, 0, ExplorerKind.Cable, ExplorerKind.Core)).ToList();
        Apply(_branches[(int)ExplorerView.Cables], cables, cables.Count);
        var plcs = _main.Trees.Plcs.Select(n => LogicalSpec(n, 0, ExplorerKind.Plc, ExplorerKind.Module, ExplorerKind.IoPoint)).ToList();
        Apply(_branches[(int)ExplorerView.Plcs], plcs, plcs.Count);

        var table = _main.CurrentLayers;
        var layers = table.All.Select(s =>
        {
            var flags = new List<string>();
            if (string.Equals(s.Name, table.Current, StringComparison.OrdinalIgnoreCase)) flags.Add(Text.Get("explorer.layer.current"));
            if (!s.Visible) flags.Add(Text.Get("explorer.layer.hidden"));
            if (s.Locked) flags.Add(Text.Get("explorer.layer.locked"));
            string text = Text.Format("explorer.layer", s.Name, s.Count) + (flags.Count == 0 ? "" : " — " + string.Join(", ", flags));
            return new Spec("layer:" + s.Name.ToUpperInvariant(), ExplorerKind.Layer, text, s.Definition is { } d && _tracker.IsModified(d), s.Definition, Name: s.Name);
        }).ToList();
        Apply(_branches[(int)ExplorerView.Layers], layers, layers.Count);
        MarkLayerRows();
    }

    private Spec DeviceSpec(ComponentNode node)
    {
        var children = node.Children.Select(c => new Spec(c.Id.ToString(), ExplorerKind.Symbol, c.Text, _tracker.IsModified(c.Id), c.Id, c.Target)).ToList();
        return new Spec(node.Id.ToString(), node.Target == null ? ExplorerKind.UnusedComponent : ExplorerKind.Device, node.Text,
            _tracker.IsModified(node.Id) || children.Any(c => c.Modified), node.Id, node.Target, Children: children);
    }

    private Spec LogicalSpec(ComponentNode node, int depth, params ExplorerKind[] kinds)
    {
        var children = node.Children.Select(c => LogicalSpec(c, depth + 1, kinds)).ToList();
        return new Spec(node.Id.ToString(), kinds[Math.Min(depth, kinds.Length - 1)], node.Text,
            _tracker.IsModified(node.Id) || children.Any(c => c.Modified), node.Id, Children: children);
    }

    private static void Apply(ExplorerBranch branch, List<Spec> specs, int count)
    {
        var next = new Dictionary<string, ExplorerNode>(StringComparer.Ordinal);
        ExplorerNode Node(Spec s)
        {
            if (!branch.Cache.TryGetValue(s.Key, out var n) || n.Kind != s.Kind)
                n = new ExplorerNode(s.Key, s.Kind) { IsExpanded = s.Kind == ExplorerKind.FolioGroup };
            next[s.Key] = n;
            n.Text = s.Text;
            n.IsModified = s.Modified;
            n.IsGenerated = s.Generated;
            n.Entity = s.Entity;
            n.Target = s.Target;
            n.Name = s.Name;
            n.All = s.Children == null || s.Children.Count == 0 ? Array.Empty<ExplorerNode>() : s.Children.Select(Node).ToList();
            return n;
        }
        branch.All = specs.Select(Node).ToList();
        branch.Cache = next;
        branch.Count = count;
    }

    // ---------- recherche ----------

    private void Search(string text)
    {
        var query = (text ?? "").Trim();
        if (query == _query) return;
        Flush();
        if (_query.Length == 0)
            _expansionBeforeSearch = AllNodes().ToDictionary(x => x.Key, x => x.Node.IsExpanded);
        _query = query;
        ApplySearch(expand: true);
        if (query.Length == 0 && _expansionBeforeSearch is { } saved)
        {
            foreach (var (key, node) in AllNodes())
                if (saved.TryGetValue(key, out var open)) node.IsExpanded = open;
            _expansionBeforeSearch = null;
        }
        OnPropertyChanged(nameof(SelectedFolioNode));
    }

    private void ApplySearch(bool expand, Part parts = Part.All)
    {
        var compare = Text.Current.CompareInfo;
        bool filtering = _query.Length > 0;

        void ShowAll(ExplorerNode n)
        {
            foreach (var c in n.All) ShowAll(c);
            n.Children.Sync(n.All);
        }

        bool Keep(ExplorerNode n)
        {
            if (compare.IndexOf(n.Text, _query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0) { ShowAll(n); return true; }
            var visible = Filter(n.All);
            n.Children.Sync(visible);
            if (visible.Count > 0 && expand) n.IsExpanded = true;
            return visible.Count > 0;
        }

        List<ExplorerNode> Filter(IReadOnlyList<ExplorerNode> nodes)
        {
            var kept = new List<ExplorerNode>();
            foreach (var n in nodes)
                if (Keep(n)) kept.Add(n);
            return kept;
        }

        foreach (var branch in _branches)
        {
            if (!parts.HasFlag(branch.View == ExplorerView.Components ? Part.Components : Part.Views)) continue;
            if (filtering) branch.Roots.Sync(Filter(branch.All));
            else
            {
                foreach (var n in branch.All) ShowAll(n);
                branch.Roots.Sync(branch.All);
            }
            branch.Shown(filtering);
        }
    }

    private IEnumerable<(string Key, ExplorerNode Node)> AllNodes() =>
        _branches.SelectMany(b => b.Cache.Select(p => (b.View + "/" + p.Key, p.Value)));

    // ---------- développement ----------

    public void ExpandAll(ExplorerBranch branch) => SetExpanded(branch, true);

    public void CollapseAll(ExplorerBranch branch) => SetExpanded(branch, false);

    private static void SetExpanded(ExplorerBranch branch, bool open)
    {
        foreach (var n in branch.Cache.Values)
            if (n.All.Count > 0) n.IsExpanded = open;
    }

    // ---------- sélection et actions ----------

    private void SyncSelection()
    {
        if (_stale.HasFlag(Part.Views)) return;   // différé : la reconstruction rappellera cette méthode
        var active = _main.ActiveFolio?.FolioId;
        foreach (var n in _branches[(int)ExplorerView.Project].Cache.Values.Concat(_branches[(int)ExplorerView.Folios].Cache.Values))
        {
            if (n.Kind != ExplorerKind.Folio) continue;
            // une sélection d'une autre nature dans l'arbre n'est pas déplacée ; seul le repère du folio actif suit
            n.IsSelected = n.Entity == active;
        }
        OnPropertyChanged(nameof(SelectedFolioNode));
    }

    /// <summary>Sélection d'un nœud dans une vue : folio activé, objet logique affiché dans les propriétés, calque désigné.</summary>
    public void Select(ExplorerNode node)
    {
        switch (node.Kind)
        {
            case ExplorerKind.Folio:
                if (_main.Folios.FirstOrDefault(f => f.FolioId == node.Entity) is { } folio) _main.ActiveFolio = folio;
                break;
            case ExplorerKind.Strip or ExplorerKind.Terminal or ExplorerKind.Cable or ExplorerKind.Core or ExplorerKind.Plc or ExplorerKind.Module or ExplorerKind.IoPoint:
                _main.SelectLogical(node.Entity);
                break;
            case ExplorerKind.Layer:
                _main.Layers.Selected = _main.Layers.Rows.FirstOrDefault(r => string.Equals(r.Name, node.Name, StringComparison.OrdinalIgnoreCase));
                break;
        }
    }

    /// <summary>Double clic ou Entrée : navigation vers l'objet dessiné ; calque : devient courant.</summary>
    public void Activate(ExplorerNode node)
    {
        switch (node.Kind)
        {
            case ExplorerKind.Folio:
                Select(node);
                break;
            case ExplorerKind.Device or ExplorerKind.Symbol:
                if (node.Target is { } target) _main.NavigateTo(target);
                break;
            case ExplorerKind.Strip or ExplorerKind.Terminal or ExplorerKind.Cable or ExplorerKind.Core or ExplorerKind.Plc or ExplorerKind.Module or ExplorerKind.IoPoint:
                if (node.Entity is { } id && !_main.Trees.Navigate(new ComponentNode { Id = id, Target = null, Text = node.Text }))
                    _main.Log(Text.Get("mainwindowxaml.001"));
                break;
            case ExplorerKind.Layer:
                _main.Registry.Execute("layer.current", new LayerCurrentArgs(node.Name));
                break;
        }
    }

    /// <summary>Met le nœud dans le contexte attendu par les commandes (qui agissent sur le folio actif, la sélection ou le calque désigné).</summary>
    /// <returns>Faux si le symbole visé n'existe plus : aucune commande ne doit alors agir sur une autre sélection.</returns>
    private bool Prepare(ExplorerNode node)
    {
        if (node.Kind is ExplorerKind.Device or ExplorerKind.Symbol)
        {
            if (node.Target is not { } id || _main.Doc.Get<FolioEntity>(id) is not { } entity) return false;
            if (_main.Folios.FirstOrDefault(f => f.FolioId == entity.FolioId) is not { } folio) return false;
            _main.ActiveFolio = folio;
            folio.Selection.Set(new[] { id });
            return true;
        }
        Select(node);
        return true;
    }

    private static object? Parameter(ExplorerNode node, string commandId) => commandId switch
    {
        "layer.current" => new LayerCurrentArgs(node.Name),
        "layer.assign" => new LayerAssignArgs(node.Name),
        "variant.assign" => node.Entity,
        _ => null,
    };

    /// <summary>Symbole dessiné visé par un nœud Device/Symbol, s'il existe encore.</summary>
    private FolioEntity? Drawn(ExplorerNode node) =>
        node.Target is { } id && _main.Doc.Get<FolioEntity>(id) is { } e && _main.Folios.Any(f => f.FolioId == e.FolioId) ? e : null;

    /// <summary>État d'une entrée tel qu'il sera une fois le nœud mis en contexte, sans rien modifier.</summary>
    private bool Enabled(ExplorerNode node, string commandId, object? parameter)
    {
        // le clic sélectionnera le seul objet visé : suppression possible, commandes de composant pour un symbole seulement
        if (node.Kind is ExplorerKind.Device or ExplorerKind.Symbol) return commandId == "edit.delete" || Drawn(node) is SymbolInstance;
        // objet logique : son identifiant désigne la cible des commandes (une âme désigne son câble)
        var target = node.Kind switch
        {
            ExplorerKind.Strip or ExplorerKind.Terminal or ExplorerKind.Cable or ExplorerKind.Plc or ExplorerKind.Module or ExplorerKind.IoPoint => node.Entity,
            ExplorerKind.Core => node.Entity is { } core ? _main.Doc.Get<CableCore>(core)?.CableId : null,
            _ => null,
        };
        return _main.Registry.CanExecute(commandId, parameter ?? target);
    }

    /// <summary>Entrées du menu contextuel. Ouvrir le menu ne change ni le folio actif ni aucune sélection : le nœud n'est mis en contexte qu'au clic (<see cref="Run"/>).</summary>
    public IReadOnlyList<ExplorerMenuItem> Menu(ExplorerNode node)
    {
        if (node.Actions.Count == 0 || (node.Kind is ExplorerKind.Device or ExplorerKind.Symbol && Drawn(node) == null)) return Array.Empty<ExplorerMenuItem>();
        return node.Actions.Where(id => _main.Registry.Find(id) != null).Select(id =>
        {
            var parameter = Parameter(node, id);
            string gesture = id == ExplorerActions.Rename(node.Kind) ? Text.Get("explorer.key.rename")
                : id == ExplorerActions.Delete(node.Kind) ? Text.Get("explorer.key.delete") : "";
            return new ExplorerMenuItem(id, _main.Registry.Title(id), gesture, Enabled(node, id, parameter), parameter);
        }).ToList();
    }

    public bool Run(ExplorerNode node, string commandId)
    {
        if (!node.Actions.Contains(commandId) || !Prepare(node)) return false;
        return _main.Registry.Execute(commandId, Parameter(node, commandId));
    }

    /// <summary>F2 et Suppr sur un nœud. Faux si le genre de nœud n'a pas de commande pour la touche.</summary>
    public bool HandleKey(ExplorerNode node, Key key)
    {
        var id = key == Key.F2 ? ExplorerActions.Rename(node.Kind) : key == Key.Delete ? ExplorerActions.Delete(node.Kind) : null;
        return id != null && Run(node, id);
    }

    /// <summary>Nœud d'un calque (même masqué par la recherche) : le panneau des calques partage les actions de l'explorateur.</summary>
    public ExplorerNode? LayerNode(string name) => Layers.All.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---------- glisser-déposer (folios seulement) ----------

    /// <summary>Donnée glissée (<c>DragFormats.FolioId</c>) ; nul pour tout autre nœud.</summary>
    public static string? DragData(ExplorerNode node) => node.Kind == ExplorerKind.Folio ? node.Entity?.ToString() : null;

    private const string GroupPrefix = "group:";

    /// <summary>Un folio se dépose sur un folio (il prend sa place et sa section) ou sur une section (en fin de section).</summary>
    public bool CanDrop(string? dragged, ExplorerNode? target)
    {
        if (!Guid.TryParse(dragged, out var from) || _main.Doc.Get<Folio>(new EntityId(from)) == null) return false;
        if (target is { Kind: ExplorerKind.FolioGroup } g) return g.Id.StartsWith(GroupPrefix, StringComparison.Ordinal) && g.Id.Length > GroupPrefix.Length;
        return target is { Kind: ExplorerKind.Folio, Entity: { } to } && new EntityId(from) != to;
    }

    /// <summary>Une étape d'annulation (<c>FolioService</c>) ; le folio garde le sens de la glisse : vers le bas il passe après la cible, vers le haut avant.</summary>
    public bool Drop(string? dragged, ExplorerNode? target)
    {
        if (!CanDrop(dragged, target)) return false;
        var id = EntityId.Parse(dragged!);
        try
        {
            if (target!.Kind == ExplorerKind.FolioGroup)
                return _main.FolioSvc.MoveToSection(id, target.Id[GroupPrefix.Length..]);
            var order = _main.Doc.Folios.ToList();
            bool after = order.FindIndex(f => f.Id == id) < order.FindIndex(f => f.Id == target.Entity);
            return _main.FolioSvc.MoveTo(id, target.Entity!.Value, after);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _main.Log(ex.Message);
            return false;
        }
    }
}
