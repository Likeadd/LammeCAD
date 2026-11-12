using System.Collections.ObjectModel;
using System.Globalization;
using VoltCAD.Application.Documents;
using VoltCAD.Domain;
using VoltCAD.Domain.Cables;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Terminals;
using VoltCAD.Domain.Plc;

namespace VoltCAD.UI.ViewModels;

/// <summary>Arbres « Borniers », « Câbles » et « Automates/E/S » de l'explorateur (nœuds = <see cref="ComponentNode"/>, <c>Id</c> = objet logique).</summary>
public sealed class ElectricalTreesViewModel
{
    private readonly MainViewModel _main;

    public ElectricalTreesViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<ComponentNode> Strips { get; } = new();
    public ObservableCollection<ComponentNode> Cables { get; } = new();
    public ObservableCollection<ComponentNode> Plcs { get; } = new();

    /// <summary>Vrai si le changement touche un objet logique (ou retire une entité dessinée alors qu'il en existe).</summary>
    public static bool Affects(ProjectDocument doc, DocumentChangedEventArgs e)
    {
        if (e.Kind == ChangeKind.Load) return true;
        static bool Logical(Entity? x) => x is TerminalStrip or Terminal or Cable or CableCore or PlcDevice or IoModule or IoPoint;
        if (e.Effective.Changes.Any(c => Logical(c.Before) || Logical(c.After))) return true;
        return e.Effective.Changes.Any(c => c.After == null && c.Before is FolioEntity) && doc.Entities.Any(Logical);
    }

    public void Rebuild()
    {
        var doc = _main.Doc;
        var entities = doc.Entities.ToList();
        Fill(Strips, BuildStrips(doc, entities));
        Fill(Cables, BuildCables(doc));
        Fill(Plcs, BuildPlcs(doc));
    }

    private static void Fill(ObservableCollection<ComponentNode> target, List<ComponentNode> nodes)
    {
        var open = new HashSet<EntityId>();
        void Collect(IEnumerable<ComponentNode> ns) { foreach (var n in ns) { if (n.IsExpanded) open.Add(n.Id); Collect(n.Children); } }
        Collect(target);
        void Restore(IEnumerable<ComponentNode> ns) { foreach (var n in ns) { n.IsExpanded = open.Contains(n.Id); Restore(n.Children); } }
        Restore(nodes);
        target.Clear();
        foreach (var n in nodes) target.Add(n);
    }

    private static ComponentNode Node(EntityId id, string text) => new() { Id = id, Target = null, Text = text };

    private static List<ComponentNode> BuildStrips(ProjectDocument doc, List<Entity> entities)
    {
        var result = new List<ComponentNode>();
        foreach (var s in doc.All<TerminalStrip>().OrderBy(s => s.Tag, StringComparer.Ordinal).ThenBy(s => s.Id.Value))
        {
            var terms = TerminalNumbering.Ordered(entities, s.Id);
            var node = Node(s.Id, $"{(s.Tag.Length > 0 ? s.Tag : "?")} — {(s.Kind == TerminalStripKind.Connector ? "connecteur" : "bornier")}, {terms.Count} borne(s)");
            foreach (var t in terms)
            {
                var bridges = t.Levels.Select(l => l.Bridge).Where(b => b.Trim().Length > 0).Distinct().ToList();
                bool drawn = t.Levels.Any(l => l.Symbol is { } k && doc.Get(k.Symbol) != null);
                var extras = new List<string> { t.Kind.ToString() };
                if (t.Levels.Count > 1) extras.Add($"{t.Levels.Count} niveaux");
                if (bridges.Count > 0) extras.Add("pont " + string.Join("/", bridges));
                if (t.Reserved) extras.Add("réserve");
                if (!drawn) extras.Add("non dessinée");
                node.Children.Add(Node(t.Id, $"{TerminalNumbering.Designation(s, t)} — {string.Join(", ", extras)}"));
            }
            result.Add(node);
        }
        return result;
    }

    private static List<ComponentNode> BuildCables(ProjectDocument doc)
    {
        var result = new List<ComponentNode>();
        var cores = doc.All<CableCore>().GroupBy(k => k.CableId).ToDictionary(g => g.Key, g => g.OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList());
        foreach (var c in doc.All<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).ThenBy(c => c.Id.Value))
        {
            var mine = cores.GetValueOrDefault(c.Id) ?? new List<CableCore>();
            var node = Node(c.Id, $"{(c.Tag.Length > 0 ? c.Tag : "?")} {CableCheck.Designation(c)} — {mine.Count} âme(s)");
            foreach (var k in mine)
            {
                string wire = k.Wire is { } w ? (doc.Get<Wire>(w) is { } wi ? (string.IsNullOrWhiteSpace(wi.Number) ? "fil" : "fil " + wi.Number) : "fil introuvable")
                    : k.From != null || k.To != null ? "bornes" : "non affectée";
                node.Children.Add(Node(k.Id, $"âme {k.Index} {(k.Color.Length > 0 ? k.Color : "(sans couleur)")} — {wire}"));
            }
            result.Add(node);
        }
        return result;
    }

    private static List<ComponentNode> BuildPlcs(ProjectDocument doc)
    {
        var result = new List<ComponentNode>();
        var points = doc.All<IoPoint>().GroupBy(p => p.ModuleId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Type).ThenBy(p => p.Channel).ThenBy(p => p.Id.Value).ToList());
        var modules = doc.All<IoModule>().GroupBy(m => m.PlcId).ToDictionary(g => g.Key, g => g.OrderBy(m => m.Rack).ThenBy(m => m.Slot).ThenBy(m => m.Id.Value).ToList());
        foreach (var p in doc.All<PlcDevice>().OrderBy(p => p.Tag, StringComparer.Ordinal).ThenBy(p => p.Id.Value))
        {
            var node = Node(p.Id, $"{(p.Tag.Length > 0 ? p.Tag : "?")} — {(p.Family.Length > 0 ? p.Family : "automate")}");
            foreach (var m in modules.GetValueOrDefault(p.Id) ?? new List<IoModule>())
            {
                var pts = points.GetValueOrDefault(m.Id) ?? new List<IoPoint>();
                var counts = string.Join(", ", pts.GroupBy(x => x.Type).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"));
                var mn = Node(m.Id, $"Rack {m.Rack} / Slot {m.Slot} — {(m.Designation.Length > 0 ? m.Designation : m.Tag.Length > 0 ? m.Tag : "carte")} ({counts})");
                foreach (var x in pts)
                {
                    bool drawn = x.Symbol is { } k && doc.Get(k.Symbol) != null;
                    mn.Children.Add(Node(x.Id, $"{x.Type} {x.Channel} — {(x.Address.Length > 0 ? x.Address : "(sans adresse)")}{(x.Signal.Length > 0 ? "  " + x.Signal : "")}{(drawn ? "" : "  [non affectée]")}"));
                }
                node.Children.Add(mn);
            }
            result.Add(node);
        }
        return result;
    }

    /// <summary>Double-clic : navigation vers l'objet dessiné. Faux (sans effet) si l'objet n'est pas dessiné.</summary>
    public bool Navigate(ComponentNode node)
    {
        _main.SelectLogical(node.Id);
        return ElectricalNavigationFor(node.Id) is { } target && _main.NavigateTo(target);
    }

    private EntityId? ElectricalNavigationFor(EntityId id) => VoltCAD.Application.ElectricalNavigation.DrawingTarget(_main.Doc, id);
}

/// <summary>Anomalie P5 du panneau Résultats : <see cref="Target"/> = entité dessinée où naviguer (nul : objet non dessiné).</summary>
public sealed record ElectricalIssueRow(string Origin, string KindText, string Subject, string Detail, EntityId SubjectId, EntityId? Target)
{
    public const string TerminalOrigin = "Bornes", CableOrigin = "Câbles", PlcOrigin = "Automates";

    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["MissingStrip"] = "Bornier introuvable", ["DuplicateStripTag"] = "Repère de bornier en double", ["DuplicateNumber"] = "Numéro de borne en double",
        ["Unnumbered"] = "Borne sans numéro", ["InvalidBridge"] = "Pont invalide", ["MissingSymbol"] = "Symbole introuvable",
        ["WrongSymbolRole"] = "Symbole de mauvais type", ["SymbolLinkedTwice"] = "Symbole lié deux fois", ["ReservedTerminalWired"] = "Borne de réserve raccordée",
        ["BridgeJoinsPotentials"] = "Pont non dessiné entre potentiels",
        ["MissingCable"] = "Câble introuvable", ["CoreUnassigned"] = "Âme non affectée", ["CoreAssignedTwice"] = "Âme affectée deux fois",
        ["CoreIndexDuplicate"] = "Indice d'âme en double", ["CoreIndexOutOfRange"] = "Indice d'âme hors câble", ["MissingWire"] = "Fil introuvable",
        ["SectionMismatch"] = "Section incohérente", ["CableWithoutEnds"] = "Câble sans extrémités", ["InvalidColor"] = "Couleur invalide",
        ["ProtectiveColorMisuse"] = "Vert-jaune hors potentiel PE", ["ProtectiveCoreMissing"] = "Âme de protection incohérente", ["DuplicateCableTag"] = "Repère de câble en double",
        ["MissingPlc"] = "Automate introuvable", ["MissingModule"] = "Carte introuvable", ["DuplicatePlcTag"] = "Repère d'automate en double",
        ["InvalidAddressFormat"] = "Format d'adresse invalide", ["DuplicateChannel"] = "Voie en double", ["ChannelOutOfRange"] = "Voie hors capacité",
        ["ModuleOverlap"] = "Cartes qui se recouvrent", ["DuplicateAddress"] = "Adresse en double", ["Unaddressed"] = "Voie sans adresse",
        ["Unassigned"] = "Voie non affectée", ["TypeMismatch"] = "Type de voie incohérent", ["UnlinkedPlcSymbol"] = "Symbole d'automate non lié",
    };

    public static string Label(string kind) => Labels.GetValueOrDefault(kind, kind);

    public static ElectricalIssueRow From(string origin, string kind, EntityId subject, string detail, ProjectDocument doc) =>
        new(origin, Label(kind), Describe(subject, doc), detail, subject, VoltCAD.Application.ElectricalNavigation.DrawingTarget(doc, subject));

    public static string Describe(EntityId id, ProjectDocument doc)
    {
        switch (doc.Get(id))
        {
            case TerminalStrip s: return s.Tag.Length > 0 ? s.Tag : "bornier";
            case Terminal t: return TerminalNumbering.Designation(doc.Get<TerminalStrip>(t.StripId), t);
            case Cable c: return $"{(c.Tag.Length > 0 ? c.Tag : "câble")} {CableCheck.Designation(c)}";
            case CableCore k: return $"{(doc.Get<Cable>(k.CableId) is { Tag.Length: > 0 } c2 ? c2.Tag : "câble")} âme {k.Index}";
            case PlcDevice p: return p.Tag.Length > 0 ? p.Tag : "automate";
            case IoModule m: return $"{(doc.Get<PlcDevice>(m.PlcId)?.Tag ?? "?")} slot {m.Slot}";
            case IoPoint x:
                var mod = doc.Get<IoModule>(x.ModuleId);
                return $"{(mod == null ? "?" : doc.Get<PlcDevice>(mod.PlcId)?.Tag ?? "?")} {x.Type} {x.Channel}{(x.Address.Length > 0 ? " (" + x.Address + ")" : "")}";
            case SymbolInstance sym: return sym.Tag.Length > 0 ? sym.Tag : sym.SymbolKey;
            case Wire w: return string.IsNullOrWhiteSpace(w.Number) ? "Fil" : $"Fil {w.Number}";
            case null: return id.ToString();
            default: return doc.Get(id)!.GetType().Name;
        }
    }
}

/// <summary>Ligne du tableau « Raccordement » (liste de bornier, de câble ou de composant).</summary>
public sealed record ConnectionTableRow(string Kind, string List, int Level, string Side, string From, string To, string Wire, string Potential, string Cable, string Core, string Color, string Section)
{
    public static ConnectionTableRow Of(string kind, string list, ConnectionRow r) =>
        new(kind, list, r.Level, r.Side, r.From, r.To, r.WireNumber, r.Potential, r.Cable, r.Core, r.Color,
            r.Section > 0 ? r.Section.ToString("0.###", CultureInfo.GetCultureInfo("fr-FR")) : "");
}
