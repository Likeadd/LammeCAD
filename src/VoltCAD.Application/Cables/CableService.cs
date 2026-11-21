using System.Globalization;
using System.Text.RegularExpressions;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Potentials;
using VoltCAD.Application.Terminals;
using VoltCAD.Domain;
using VoltCAD.Domain.Cables;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Application.Cables;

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

    public IEnumerable<Cable> Cables => _doc.All<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).ThenBy(c => c.Id.Value);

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
    public IReadOnlyList<CableIssue> Check()
    {
        var s = ElectricalSnapshot.Take(_doc, _catalog, _potentials);
        return CableCheck.Run(s.Entities, s.Potentials);
    }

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
        var after = c with
        {
            Tag = tag, Reference = reference, Type = type, CoreCount = p.CoreCount, CrossSection = p.CrossSection,
            HasProtectiveCore = p.HasProtectiveCore, Length = p.Length, From = p.From, To = p.To,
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
public sealed record CableProperties(string Tag, string Reference, string Type, int CoreCount, double CrossSection, bool HasProtectiveCore, double Length, EntityId? From, EntityId? To)
{
    public static CableProperties Of(Cable c) => new(c.Tag, c.Reference, c.Type, c.CoreCount, c.CrossSection, c.HasProtectiveCore, c.Length, c.From, c.To);
}
