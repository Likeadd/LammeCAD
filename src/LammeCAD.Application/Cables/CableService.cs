using LammeCAD.Application.Variants;
using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Cables;

/// <summary>Désignation de câble saisie : « W1 4G2,5 », « W2 3x1.5 ».</summary>
public sealed record CableSpec(string Tag, int CoreCount, double CrossSection, bool Protective)
{
    private static readonly Regex Rx = new(@"^\s*(?<tag>\S+)\s+(?<n>\d{1,4})\s*(?<g>[GgXx×])\s*(?<s>\d{1,4}(?:[.,]\d{1,3})?)\s*$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static bool TryParse(string? text, out CableSpec spec)
    {
        spec = null!;
        if (text == null) return false;
        var m = Rx.Match(text);
        if (!m.Success) return false;
        int n = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        double s = double.Parse(m.Groups["s"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        if (n is < 1 or > 1000) return false;
        spec = new CableSpec(m.Groups["tag"].Value, n, s, m.Groups["g"].Value is "G" or "g");
        return true;
    }
}

/// <summary>Câbles et âmes (F-06) : création avec ses âmes, affectation aux fils et aux bornes, contrôle. Une opération = UNE transaction.</summary>
public sealed class CableService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public CableService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
    }

    public IEnumerable<Cable> Cables => _doc.Indexed<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).ThenBy(c => c.Id.Value);

    public IReadOnlyList<CableCore> CoresOf(EntityId cable) =>
        _doc.All<CableCore>().Where(k => k.CableId == cable).OrderBy(k => k.Index).ThenBy(k => k.Id.Value).ToList();

    /// <summary>Crée le câble et ses âmes (couleurs HD 308 S2 par défaut) ; extrémités : bornier, composant ou automate.</summary>
    public Cable Create(CableSpec spec, string type = "", EntityId? from = null, EntityId? to = null, double length = 0)
    {
        var tag = spec.Tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("repère de câble vide", nameof(spec));
        if (spec.CoreCount is < 1 or > 1000) throw new ArgumentException($"nombre d'âmes hors [1, 1000] : {spec.CoreCount}", nameof(spec));
        if (_doc.All<Cable>().Any(c => c.Tag.Trim() == tag)) throw new InvalidOperationException($"le câble « {tag} » existe déjà");
        var cable = new Cable
        {
            Id = EntityId.New(), Tag = tag, Type = type ?? "", CoreCount = spec.CoreCount, CrossSection = spec.CrossSection,
            HasProtectiveCore = spec.Protective, Length = length, From = from, To = to,
        };
        var colors = CoreColors.DefaultSequence(spec.CoreCount, spec.Protective);
        using var tx = _doc.Begin("Nouveau câble");
        tx.Add(cable);
        for (int i = 0; i < spec.CoreCount; i++)
            tx.Add(new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = i + 1, Color = colors[i] });
        tx.Commit();
        return cable;
    }

    public void Remove(EntityId cable)
    {
        if (_doc.Get<Cable>(cable) == null) throw new InvalidOperationException("câble introuvable");
        using var tx = _doc.Begin("Supprimer le câble");
        tx.RemoveCascade(cable);
        tx.Commit();
    }

    /// <summary>Repère « origine/destination » des câbles donnés (tous si nul), en une étape d'annulation ; retourne le nombre de câbles renommés.</summary>
    public int TagFromEnds(IReadOnlySet<EntityId>? cables = null)
    {
        var plan = CableNaming.FromEnds(_doc.All<Entity>(), cables);
        if (plan.Count == 0) return 0;
        using var tx = _doc.Begin(Localization.Text.Get("cable.tag.ends.tx"));
        foreach (var (id, tag) in plan) tx.Update(_doc.Get<Cable>(id)! with { Tag = tag });
        tx.Commit();
        return plan.Count;
    }

    public void SetEnds(EntityId cable, EntityId? from, EntityId? to)
    {
        var c = _doc.Get<Cable>(cable) ?? throw new InvalidOperationException("câble introuvable");
        using var tx = _doc.Begin("Extrémités du câble");
        tx.Update(c with { From = from, To = to });
        tx.Commit();
    }

    /// <summary>Affecte les fils aux âmes dans l'ordre des indices (nombre d'affectations = min des deux listes) ; retourne ce nombre.</summary>
    public int AssignWires(EntityId cable, IReadOnlyList<EntityId> wires)
    {
        if (_doc.Get<Cable>(cable) == null) throw new InvalidOperationException("câble introuvable");
        var cores = CoresOf(cable);
        int n = Math.Min(cores.Count, wires.Count);
        if (n == 0) return 0;
        if (wires.Take(n).Any(w => _doc.Get<Wire>(w) == null)) throw new InvalidOperationException("fil introuvable");
        using var tx = _doc.Begin("Affecter les âmes aux fils");
        for (int i = 0; i < n; i++) tx.Update(cores[i] with { Wire = wires[i] });
        tx.Commit();
        return n;
    }

    /// <summary>Affecte (ou libère, avec <c>null</c>) le fil d'une âme.</summary>
    public void SetWire(EntityId core, EntityId? wire)
    {
        var k = _doc.Get<CableCore>(core) ?? throw new InvalidOperationException("âme introuvable");
        if (wire is { } w && _doc.Get<Wire>(w) == null) throw new InvalidOperationException("fil introuvable");
        using var tx = _doc.Begin("Affecter l'âme");
        tx.Update(k with { Wire = wire });
        tx.Commit();
    }

    /// <summary>Raccorde les extrémités d'une âme à des broches (bornes ou composants).</summary>
    public void SetCoreEnds(EntityId core, SymbolLink? from, SymbolLink? to)
    {
        var k = _doc.Get<CableCore>(core) ?? throw new InvalidOperationException("âme introuvable");
        using var tx = _doc.Begin("Extrémités de l'âme");
        tx.Update(k with { From = from, To = to });
        tx.Commit();
    }

    /// <summary>Contrôle des câbles à la demande (potentiels calculés sur le même instantané).</summary>
    /// <summary>
    /// Raccorde un câble sur une plage de bornes d'un bornier (« W2 de la borne 13 à la 16 ») en UNE transaction : une âme par borne dans l'ordre du
    /// bornier, l'âme vert-jaune sur la borne de protection, extrémité « origine » (<paramref name="atOrigin"/>) ou « destination » ; l'extrémité du câble
    /// côté bornier devient ce bornier. Les âmes non utilisées ne sont pas touchées.
    /// Refus (rien n'écrit) : borne absente, borne non dessinée sur le schéma (sans symbole lié), plus de bornes que d'âmes, borne PE sans âme vert-jaune.
    /// </summary>
    public TerminalCableResult AssignTerminalRange(EntityId cableId, EntityId stripId, string from, string to, bool atOrigin)
    {
        var cable = _doc.Get<Cable>(cableId) ?? throw new InvalidOperationException("câble introuvable");
        var strip = _doc.Get<TerminalStrip>(stripId) ?? throw new InvalidOperationException("bornier introuvable");
        var range = TerminalDesignation.Range(TerminalNumbering.Ordered(_doc.Entities, stripId), from ?? "", to ?? "")
            ?? throw new ArgumentException(Localization.Text.Format("cable.range.unknown", strip.Tag, from, to));
        var cores = CoresOf(cableId).OrderBy(k => k.Index).ToList();
        var protective = cores.Where(IsProtective).ToList();
        var normal = cores.Where(k => !IsProtective(k)).ToList();
        int pe = range.Count(t => t.Kind == TerminalKind.Protective);
        if (pe > protective.Count) throw new InvalidOperationException(Localization.Text.Format("cable.range.nope", cable.Tag));
        if (range.Count - pe > normal.Count)
            throw new InvalidOperationException(Localization.Text.Format("cable.range.cores", cable.Tag, cores.Count, range.Count));
        var plan = new List<(CableCore Core, Terminal Terminal, SymbolLink Link)>();
        int ni = 0, pi = 0;
        foreach (var t in range)
        {
            var link = t.Levels.Select(l => l.Symbol).FirstOrDefault(l => l != null && _doc.Get<SymbolInstance>(l.Symbol) != null)
                ?? throw new InvalidOperationException(Localization.Text.Format("cable.range.undrawn", TerminalNumbering.Designation(strip, t)));
            plan.Add((t.Kind == TerminalKind.Protective ? protective[pi++] : normal[ni++], t, link));
        }
        using var tx = _doc.Begin(Localization.Text.Format("cable.range.tx", cable.Tag, strip.Tag, from, to));
        foreach (var (core, _, link) in plan) tx.Update(atOrigin ? core with { From = link } : core with { To = link });
        var updated = atOrigin ? cable with { From = stripId } : cable with { To = stripId };
        if (updated != cable) tx.Update(updated);
        tx.Commit();
        return new TerminalCableResult(plan.Select(p => (p.Core.Index, TerminalNumbering.Designation(strip, p.Terminal))).ToList(), cores.Count - plan.Count);
    }

    private static bool IsProtective(CableCore k) => string.Equals(k.Color, WireColors.Protective, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<CableIssue> Check()
    {
        var s = ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials);
        return CableCheck.Run(s.Entities, s.Potentials);
    }

    // ---------- P13 L3-c : affectation multiconducteurs ----------

    /// <summary>
    /// Calcule (sans écrire) l'affectation de fils aux âmes d'un câble existant, sur un instantané des entités et des potentiels
    /// (<see cref="CableAssignment.Plan"/>). <paramref name="releaseOtherCables"/> : confirmation de libérer les âmes d'autres câbles.
    /// </summary>
    public CableAssignmentPlan PlanAssign(EntityId cable, IReadOnlyList<EntityId> wires, bool wholePotential,
        IReadOnlyDictionary<EntityId, EntityId>? explicitCores = null, bool releaseOtherCables = false)
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return CableAssignment.Plan(s.Entities, s.Potentials, cable, wires, wholePotential, explicitCores, releaseOtherCables) with { Revision = _doc.Revision };
    }

    /// <summary>Plan de libération d'âmes (<see cref="CableAssignment.Unassign"/>).</summary>
    public CableAssignmentPlan PlanUnassign(EntityId cable, IReadOnlyList<EntityId> cores) =>
        CableAssignment.Unassign(_doc.Entities.ToList(), cable, cores) with { Revision = _doc.Revision };

    /// <summary>
    /// Applique un plan d'affectation en UNE transaction « Affecter des fils au câble » ; retourne le nombre d'âmes écrites (0 = rien à faire,
    /// aucune transaction). Plan refusé → <see cref="InvalidOperationException"/> (messages) ; document modifié depuis le calcul (ou âme visée modifiée) → <see cref="StalePlanException"/>.
    /// Seules les âmes sont écrites (jamais un fil, un potentiel ni une couleur).
    /// </summary>
    public int Apply(CableAssignmentPlan plan) => Write(plan, Localization.Text.Get("p13.tx.cable.assign"));

    /// <summary>Libère les âmes désignées en UNE transaction « Libérer les âmes » ; retourne le nombre d'âmes libérées.</summary>
    public int Unassign(EntityId cable, IReadOnlyList<EntityId> cores) => Write(PlanUnassign(cable, cores), Localization.Text.Get("p13.tx.cable.unassign"));

    private int Write(CableAssignmentPlan plan, string name)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Refusals.Count > 0) throw new InvalidOperationException(string.Join(" ", plan.Refusals));
        if (plan.Changes.Count == 0) return 0;
        var current = plan.Changes.Select(c => (Change: c, Core: _doc.Get<CableCore>(c.Core))).ToList();
        int stale = plan.Revision is { } rev && rev != _doc.Revision ? current.Count : current.Count(x => x.Core == null || x.Core.Wire != x.Change.OldWire);
        if (stale > 0) throw new StalePlanException(stale);
        using var tx = _doc.Begin(name);
        foreach (var (change, core) in current) tx.Update(core! with { Wire = change.NewWire });
        tx.Commit();
        return current.Count;
    }

    /// <summary>Liste des conducteurs d'un câble (<see cref="ConductorList"/>), potentiels et raccordements calculés sur l'état courant.</summary>
    public ConductorList BuildConductorList(EntityId cable)
    {
        if (_doc.Get<Cable>(cable) == null) throw new InvalidOperationException(Localization.Text.Get("p12.l2.cable.missing"));
        var s = _doc.Get<Cable>(cable) is { } && VariantProjection.Current(_doc).Contains(cable) ? ElectricalSnapshot.TakeOutput(_doc, _catalog, _potentials) : ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return ConductorList.Build(s.Entities, cable, ConnectionLists.Build(s.Entities, _catalog, s.Potentials));
    }

    /// <summary>Lignes de la liste des câbles : repère, désignation, type, origine, destination, longueur (m), nombre d'âmes utilisées / déclarées.</summary>
    public IReadOnlyList<IReadOnlyList<string>> BuildCableList()
    {
        var rows = new List<IReadOnlyList<string>>();
        var view = VariantProjection.Current(_doc);
        foreach (var c in Cables.Where(c => view.Contains(c.Id)))
        {
            var cores = CoresOf(c.Id);
            int used = cores.Count(k => k.Wire != null || k.From != null || k.To != null);
            string End(EntityId? id) => id is { } i ? _doc.Get(i) switch { TerminalStrip x => x.Tag, Component x => x.Tag, PlcDevice x => x.Tag, _ => "" } : "";
            rows.Add(new[]
            {
                c.Tag, CableCheck.Designation(c), c.Type, End(c.From), End(c.To),
                c.Length.ToString("0.##", CultureInfo.InvariantCulture), $"{used}/{c.CoreCount}",
            });
        }
        return rows;
    }

    public static readonly IReadOnlyList<string> CableListColumns = new[] { "Repère", "Désignation", "Type", "Origine", "Destination", "Longueur (m)", "Âmes utilisées" };

    public const int MaxText = 256;
    public const double MaxCrossSection = 1000, MaxLength = 1_000_000;

    /// <summary>
    /// <c>cable.properties</c> (spec P12 § 6) : écrit les propriétés en UNE transaction « Propriétés du câble » après validation de l'entrée
    /// (non fiable) : repère non vide et unique parmi les câbles ; référence et type sans caractère de contrôle (≤ <see cref="MaxText"/>) ;
    /// nombre d'âmes dans [1, 1000] et ≥ âmes affectées (fil ou extrémité, et plus grand indice affecté) ; section finie &gt; 0 ; longueur
    /// finie ≥ 0 m ; origine/destination nulles ou bornier, composant ou automate. Refus → <see cref="ArgumentException"/> ou
    /// <see cref="InvalidOperationException"/>, aucun <c>ChangeSet</c>. Retourne les anomalies <see cref="CableCheck"/> du câble après écriture.
    /// </summary>
    public IReadOnlyList<CableIssue> UpdateProperties(EntityId cable, CableProperties p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var c = _doc.Get<Cable>(cable) ?? throw new InvalidOperationException(Localization.Text.Get("p12.l2.cable.missing"));
        var tag = p.Tag?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException(Localization.Text.Get("p12.l2.cable.tag.empty"));
        string Txt(string? v, string field)
        {
            var t = v?.Trim() ?? "";
            if (t.Length > MaxText || t.Any(char.IsControl)) throw new ArgumentException(Localization.Text.Format("p12.l2.props.invalid", field, MaxText));
            return t;
        }
        tag = Txt(tag, Localization.Text.Get("p12.l2.cable.f.tag"));
        var reference = Txt(p.Reference, Localization.Text.Get("p12.l2.cable.f.reference"));
        var type = Txt(p.Type, Localization.Text.Get("p12.l2.cable.f.type"));
        if (_doc.All<Cable>().Any(x => x.Id != cable && x.Tag.Trim() == tag)) throw new InvalidOperationException(Localization.Text.Format("p12.l2.cable.tag.taken", tag));
        var assigned = CoresOf(cable).Where(k => k.Wire != null || k.From != null || k.To != null).ToList();
        int needed = Math.Max(assigned.Count, assigned.Select(k => k.Index).DefaultIfEmpty(0).Max());
        if (p.CoreCount is < 1 or > 1000) throw new ArgumentException(Localization.Text.Format("p12.l2.cable.cores.range", p.CoreCount));
        if (p.CoreCount < needed) throw new InvalidOperationException(Localization.Text.Format("p12.l2.cable.cores.assigned", p.CoreCount, needed));
        if (!double.IsFinite(p.CrossSection) || p.CrossSection <= 0 || p.CrossSection > MaxCrossSection)
            throw new ArgumentException(Localization.Text.Format("p12.l2.cable.section", MaxCrossSection));
        if (!double.IsFinite(p.Length) || p.Length < 0 || p.Length > MaxLength) throw new ArgumentException(Localization.Text.Format("p12.l2.cable.length", MaxLength));
        foreach (var end in new[] { p.From, p.To })
            if (end is { } id && _doc.Get(id) is not (TerminalStrip or Component or PlcDevice))
                throw new InvalidOperationException(Localization.Text.Get("p12.l2.cable.end"));
        var attributes = c.Attributes;
        if (p.Construction is { } construction)
        {
            if (!Domain.Projects.CableConstruction.All.Contains(construction)) throw new ArgumentException($"construction de câble inconnue : {construction}");
            attributes = construction.Length == 0 ? attributes.Without(Domain.Projects.CableConstruction.Attribute) : attributes.With(Domain.Projects.CableConstruction.Attribute, construction);
        }
        var after = c with
        {
            Tag = tag, Reference = reference, Type = type, CoreCount = p.CoreCount, CrossSection = p.CrossSection,
            HasProtectiveCore = p.HasProtectiveCore, Length = p.Length, From = p.From, To = p.To, Attributes = attributes,
        };
        if (after != c)
        {
            using var tx = _doc.Begin(Localization.Text.Get("p12.tx.cable.properties"));
            tx.Update(after);
            tx.Commit();
        }
        var cores = CoresOf(cable).Select(k => k.Id).ToHashSet();
        return Check().Where(i => i.Subject == cable || cores.Contains(i.Subject)).ToList().AsReadOnly();
    }
}

/// <summary>Propriétés éditables d'un câble (<c>cable.properties</c>) : section en mm², longueur en m, extrémités = bornier, composant ou automate.</summary>
/// <summary>Résultat d'un raccordement sur plage de bornes : âme → borne, et nombre d'âmes restées libres (réserve).</summary>
public sealed record TerminalCableResult(IReadOnlyList<(int Core, string Terminal)> Pairs, int Spare);

public sealed record CableProperties(string Tag, string Reference, string Type, int CoreCount, double CrossSection, bool HasProtectiveCore, double Length, EntityId? From, EntityId? To)
{
    /// <summary>Construction (<see cref="Domain.Projects.CableConstruction"/>) ; nulle : inchangée.</summary>
    public string? Construction { get; init; }

    public static CableProperties Of(Cable c) => new(c.Tag, c.Reference, c.Type, c.CoreCount, c.CrossSection, c.HasProtectiveCore, c.Length, c.From, c.To)
    {
        Construction = Domain.Projects.CableConstruction.Of(c),
    };
}
