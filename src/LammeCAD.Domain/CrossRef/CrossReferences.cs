using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.CrossRef;

/// <summary>Genre de contact (ordre d'affichage des tableaux de contacts).</summary>
public enum ContactKind { Power, NormallyOpen, NormallyClosed, Changeover }

/// <summary>Capacité de contacts d'un équipement (attribut <c>contacts</c>, ex. « 3P+1NO+1NC »).</summary>
public sealed record ContactCapacity(int Power, int NormallyOpen, int NormallyClosed, int Changeover)
{
    public int Of(ContactKind k) => k switch
    {
        ContactKind.Power => Power,
        ContactKind.NormallyOpen => NormallyOpen,
        ContactKind.NormallyClosed => NormallyClosed,
        _ => Changeover,
    };

    /// <summary>
    /// Termes <c>&lt;n&gt;&lt;genre&gt;</c> séparés par + , ; ou espaces ; genre P, NO, NC/NF, CO/OF (casse indifférente), n ∈ [0, 999],
    /// genres répétés additionnés. Texte vide, blanc ou sans aucun terme (« + ») : faux, capacité nulle. « P » compte des pôles.
    /// </summary>
    public static bool TryParse(string? text, out ContactCapacity? capacity)
    {
        capacity = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var n = new int[4];
        bool any = false;
        foreach (var term in text.Split(new[] { '+', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int d = 0;
            while (d < term.Length && char.IsAsciiDigit(term[d])) d++;
            if (d == 0 || d > 3) return false;
            int count = int.Parse(term.AsSpan(0, d), NumberStyles.None, CultureInfo.InvariantCulture);
            int k = term[d..].ToUpperInvariant() switch
            {
                "P" => 0,
                "NO" => 1,
                "NC" or "NF" => 2,
                "CO" or "OF" => 3,
                _ => -1,
            };
            if (k < 0) return false;
            n[k] += count;
            any = true;
        }
        if (!any) return false;
        capacity = new ContactCapacity(n[0], n[1], n[2], n[3]);
        return true;
    }
}

/// <summary>Contact d'un équipement à bobine : broches (libellés, ordre de définition) et emplacement.</summary>
public sealed record ContactEntry(EntityId Symbol, ContactKind Kind, ValueList<string> Pins, GridLocation Location)
{
    /// <summary>
    /// Pôles occupés dans la capacité : contact de puissance = attribut <c>poles</c> de la définition (entier ≥ 1),
    /// à défaut nombre de broches / 2 (au moins 1) ; autres contacts : 1.
    /// </summary>
    public int Poles { get; init; } = 1;
}

/// <summary>Renvois d'un équipement à bobine : la bobine, ses contacts, la capacité déclarée.</summary>
public sealed record CoilEntry(EntityId DeviceId, string Tag, EntityId Coil, GridLocation Location, ValueList<ContactEntry> Contacts, ContactCapacity? Capacity)
{
    /// <summary>Contacts utilisés du genre ; en <see cref="ContactKind.Power"/> : somme des pôles.</summary>
    public int Used(ContactKind k) => Contacts.Where(c => c.Kind == k).Sum(c => c.Poles);

    /// <summary>Contacts libres (≥ 0) ; nul sans capacité déclarée.</summary>
    public int? Free(ContactKind k) => Capacity is { } c ? Math.Max(0, c.Of(k) - Used(k)) : null;
}

public sealed record OffPageEnd(EntityId Symbol, GridLocation Location);

/// <summary>Renvoi de potentiel entre folios : sorties (sources) et entrées (destinations) d'un même label.</summary>
public sealed record OffPageLink(string Label, NodeRef? Potential, ValueList<OffPageEnd> Sources, ValueList<OffPageEnd> Destinations);

/// <summary>Renvois croisés d'un instantané (immuable).</summary>
public sealed class CrossReferences
{
    private readonly Dictionary<EntityId, CoilEntry> _bySymbol;
    private readonly Dictionary<string, CoilEntry> _byTag;
    private readonly Dictionary<string, OffPageLink> _byLabel;
    private readonly Dictionary<EntityId, (OffPageLink Link, bool IsSource)> _byOffPage;

    internal CrossReferences(List<CoilEntry> coils, List<OffPageLink> offPages, List<TagIssue> issues, IEnumerable<(EntityId Coil, CoilEntry Entry)> otherCoils)
    {
        Coils = coils.AsReadOnly();
        OffPages = offPages.AsReadOnly();
        Issues = issues.AsReadOnly();
        _bySymbol = new();
        _byTag = new(StringComparer.Ordinal);
        foreach (var c in coils)
        {
            _bySymbol[c.Coil] = c;
            foreach (var k in c.Contacts) _bySymbol[k.Symbol] = c;
            if (c.Tag.Length > 0) _byTag.TryAdd(c.Tag, c);
        }
        foreach (var (id, e) in otherCoils) _bySymbol[id] = e;
        _byLabel = offPages.ToDictionary(o => o.Label, StringComparer.Ordinal);
        _byOffPage = new();
        foreach (var o in offPages)
        {
            foreach (var e in o.Sources) _byOffPage[e.Symbol] = (o, true);
            foreach (var e in o.Destinations) _byOffPage[e.Symbol] = (o, false);
        }
    }

    /// <summary>Format d'affichage des emplacements (réglage du projet de l'instantané).</summary>
    public CrossRefFormat Format { get; init; }

    /// <summary>Numéros affichés des folios (textes de renvoi) ; vide : numéros d'ordre.</summary>
    public LammeCAD.Domain.Dossier.FolioLabels Labels { get; init; } = LammeCAD.Domain.Dossier.FolioLabels.Empty;

    /// <summary>Triés par (repère ordinal, emplacement de la bobine, Id de bobine).</summary>
    public IReadOnlyList<CoilEntry> Coils { get; }
    /// <summary>Triés par label ordinal.</summary>
    public IReadOnlyList<OffPageLink> OffPages { get; }
    /// <summary>Anomalies des équipements + capacité ; triées (type, sujet, détail).</summary>
    public IReadOnlyList<TagIssue> Issues { get; }

    /// <summary>Entrée de l'équipement de ce repère (en cas de doublon : la première dans l'ordre de <see cref="Coils"/>) ; nul si <paramref name="tag"/> est nul.</summary>
    public CoilEntry? ForTag(string? tag) => tag == null ? null : _byTag.GetValueOrDefault(tag.Trim());
    /// <summary>
    /// Entrée d'une bobine (y compris la 2e d'un équipement à bobines multiples : entrée de l'équipement), ou de la bobine
    /// d'un contact ; nul pour un contact orphelin ou un autre symbole.
    /// </summary>
    public CoilEntry? ForSymbol(EntityId symbol) => _bySymbol.GetValueOrDefault(symbol);
    /// <summary>Nul si <paramref name="label"/> est nul ou inconnu.</summary>
    public OffPageLink? ForLabel(string? label) => label == null ? null : _byLabel.GetValueOrDefault(label.Trim());

    /// <summary>Extrémités d'en face d'un renvoi : destinations d'une sortie, sources d'une entrée ; vide si inconnu.</summary>
    public ValueList<OffPageEnd> OppositeEnds(EntityId offPageSymbol) =>
        _byOffPage.TryGetValue(offPageSymbol, out var o) ? (o.IsSource ? o.Link.Destinations : o.Link.Sources) : ValueList<OffPageEnd>.Empty;
}

/// <summary>Renvois croisés (spec phase 4). <b>Recalcul complet</b> à chaque appel (ADR-0005 § 9). Fonction pure.</summary>
public static class CrossReferenceEngine
{
    /// <summary>Attribut de capacité de contacts (composant, instance de bobine ou définition de bobine).</summary>
    public const string CapacityAttribute = "contacts";

    /// <param name="entities">Tout le document.</param>
    /// <param name="catalog">Définitions de symboles.</param>
    /// <param name="potentials">Facultatif : renseigne <see cref="OffPageLink.Potential"/>.</param>
    public static CrossReferences Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult? potentials = null) =>
        Build(entities, catalog, potentials, null);

    // model : équipements déjà calculés sur les mêmes entités (nul : calculés ici)
    internal static CrossReferences Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult? potentials, DeviceModel? model)
    {
        var list = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
        model ??= DeviceModel.Build(list, catalog);
        var issues = model.Issues.ToList();

        var coils = new List<CoilEntry>();
        var otherCoils = new List<(EntityId, CoilEntry)>();
        foreach (var d in model.Devices.Where(d => d.Coils.Count > 0))
        {
            var coil = d.Coils[0];
            var contacts = d.Contacts
                .Select(m => (m, e: new ContactEntry(m.Symbol.Id, KindOf(m.Role), PinsOf(PinLabelOverrides.Apply(m.Definition!, m.Symbol)), m.Location) { Poles = PolesOf(m) }))
                .OrderBy(x => x.e.Kind).ThenBy(x => x.m, Comparer<DeviceMember>.Create(DeviceMember.Compare))
                .Select(x => x.e).ToValueList();
            var raw = Attr(d.Component?.Attributes) ?? Attr(coil.Symbol.Attributes) ?? Attr(coil.Definition?.Attributes);
            ContactCapacity? cap = null;
            if (raw != null && !ContactCapacity.TryParse(raw, out cap))
                issues.Add(new TagIssue(TagIssueKind.InvalidContactCapacity, coil.Symbol.Id, raw));
            var entry = new CoilEntry(d.Id, d.Tag, coil.Symbol.Id, coil.Location, contacts, cap);
            if (cap != null)
                foreach (var k in Enum.GetValues<ContactKind>())
                    if (entry.Used(k) > cap.Of(k))
                        issues.Add(new TagIssue(TagIssueKind.ContactOverCapacity, coil.Symbol.Id,
                            $"{Code(k)} {entry.Used(k).ToString(CultureInfo.InvariantCulture)}/{cap.Of(k).ToString(CultureInfo.InvariantCulture)}"));
            coils.Add(entry);
            foreach (var other in d.Coils.Skip(1)) otherCoils.Add((other.Symbol.Id, entry));
        }
        coils.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.Tag, b.Tag);
            if (c == 0) c = a.Location.CompareTo(b.Location);
            return c != 0 ? c : a.Coil.Value.CompareTo(b.Coil.Value);
        });

        var ends = new List<(string Label, bool IsSource, DeviceMember M)>();
        foreach (var s in list.OfType<SymbolInstance>())
        {
            var def = catalog.Find(s.SymbolKey);
            if (def?.Role is not (SymbolRole.OffPageIn or SymbolRole.OffPageOut)) continue;
            var label = s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var l) ? l.Trim() : "";
            if (label.Length == 0) continue;
            ends.Add((label, def.Role == SymbolRole.OffPageOut,
                new DeviceMember(s, def, FolioGrid.Locate(model.Folios.GetValueOrDefault(s.FolioId), s.FolioId, s.Position))));
        }
        var cmp = Comparer<DeviceMember>.Create(DeviceMember.Compare);
        var offPages = ends.GroupBy(e => e.Label, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var sorted = g.OrderBy(e => e.M, cmp).ToList();
            NodeRef? pot = potentials == null ? null : sorted
                .SelectMany(e => e.M.Definition!.ConnectionPoints.Select(p => potentials.OfPin(e.M.Symbol.Id, p.Id)))
                .FirstOrDefault(p => p != null)?.Id;
            ValueList<OffPageEnd> Side(bool src) => sorted.Where(e => e.IsSource == src).Select(e => new OffPageEnd(e.M.Symbol.Id, e.M.Location)).ToValueList();
            return new OffPageLink(g.Key, pot, Side(true), Side(false));
        }).ToList();

        DeviceModel.SortIssues(issues);
        return new CrossReferences(coils, offPages, issues, otherCoils) { Format = CrossRefFormats.Of(list), Labels = LammeCAD.Domain.Dossier.FolioNumbering.LabelsOf(list) };
    }

    /// <summary>Attribut de définition donnant le nombre de pôles d'un contact de puissance.</summary>
    public const string PolesAttribute = "poles";

    private static int PolesOf(DeviceMember m)
    {
        if (m.Role != SymbolRole.PowerContact) return 1;
        var def = m.Definition!;
        if (def.Attributes.TryGetValue(PolesAttribute, out var v)
            && int.TryParse(v.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p >= 1) return p;
        return Math.Max(1, def.ConnectionPoints.Count / 2);
    }

    private static string? Attr(ValueMap? a) =>
        a is { } m && m.TryGetValue(CapacityAttribute, out var v) && v.Trim().Length > 0 ? v.Trim() : null;

    private static ContactKind KindOf(SymbolRole r) => r switch
    {
        SymbolRole.PowerContact => ContactKind.Power,
        SymbolRole.ContactNo => ContactKind.NormallyOpen,
        SymbolRole.ContactNc => ContactKind.NormallyClosed,
        _ => ContactKind.Changeover,
    };

    internal static string Code(ContactKind k) => k switch
    {
        ContactKind.Power => "P",
        ContactKind.NormallyOpen => "NO",
        ContactKind.NormallyClosed => "NC",
        _ => "CO",
    };

    private static ValueList<string> PinsOf(SymbolDefinition def) =>
        def.ConnectionPoints.Select(p => p.Label.Trim().Length > 0 ? p.Label.Trim() : p.Id).ToValueList();
}

/// <summary>Format d'affichage d'un emplacement de renvoi (réglage du projet <see cref="CrossRefFormats.SettingKey"/>).</summary>
public enum CrossRefFormat
{
    /// <summary><c>/folio.colonne</c> (ex. <c>/6.9</c>) : format d'origine, défaut des projets existants.</summary>
    SlashDot,
    /// <summary><c>folio-colonne</c> (ex. <c>6-9</c>).</summary>
    Dash,
    /// <summary><c>folio.colonne</c> sans barre (ex. <c>6.9</c>).</summary>
    Dot,
}

/// <summary>Lecture du réglage de format des renvois dans les propriétés du projet.</summary>
public static class CrossRefFormats
{
    public const string SettingKey = "xref.format";

    /// <summary>Format du réglage ; clé absente, vide ou inconnue : <see cref="CrossRefFormat.SlashDot"/> (projets existants inchangés).</summary>
    public static CrossRefFormat From(ValueMap? settings) =>
        settings is { } m && m.TryGetValue(SettingKey, out var v) && v.Trim() is { Length: > 0 } t && char.IsAsciiLetter(t[0])
        && Enum.TryParse<CrossRefFormat>(t, ignoreCase: true, out var f) && Enum.IsDefined(f) ? f : CrossRefFormat.SlashDot;

    /// <summary>Format du <see cref="ProjectInfo"/> de plus petit Id (même sélection que le contexte de rapport).</summary>
    public static CrossRefFormat Of(IEnumerable<Entity> entities) => From(entities.OfType<ProjectInfo>().MinBy(p => p.Id.Value)?.Settings);
}

public static class CrossRefText
{
    public static string Location(GridLocation l) => Location(l, CrossRefFormat.SlashDot);
    public static string Contact(ContactEntry c) => Contact(c, CrossRefFormat.SlashDot);
    public static string Ends(IEnumerable<OffPageEnd> ends) => Ends(ends, CrossRefFormat.SlashDot);

    /// <summary>
    /// Selon le format : <c>/3.5</c> (défaut), <c>3-5</c> ou <c>3.5</c>. <paramref name="labels"/> : numéro <b>affiché</b> du folio
    /// (préfixe, indice, libre) au lieu du numéro d'ordre ; nul : numéro d'ordre.
    /// </summary>
    public static string Location(GridLocation l, CrossRefFormat format, LammeCAD.Domain.Dossier.FolioLabels? labels = null)
    {
        var f = labels?.Of(l) ?? l.FolioNumber.ToString(CultureInfo.InvariantCulture);
        var c = l.Column.ToString(CultureInfo.InvariantCulture);
        return format switch { CrossRefFormat.Dash => f + "-" + c, CrossRefFormat.Dot => f + "." + c, _ => "/" + f + "." + c };
    }

    /// <summary>Broches jointes par « - », espace, emplacement : <c>13-14 /3.5</c> ; sans broche : l'emplacement seul.</summary>
    public static string Contact(ContactEntry c, CrossRefFormat format, LammeCAD.Domain.Dossier.FolioLabels? labels = null) =>
        c.Pins.Count == 0 ? Location(c.Location, format, labels) : string.Join("-", c.Pins) + " " + Location(c.Location, format, labels);

    /// <summary>Emplacements distincts triés par (folio, colonne), joints par une espace : <c>/4.2 /5.1</c>.</summary>
    public static string Ends(IEnumerable<OffPageEnd> ends, CrossRefFormat format, LammeCAD.Domain.Dossier.FolioLabels? labels = null) =>
        string.Join(" ", ends.GroupBy(e => (e.Location.FolioNumber, e.Location.Column)).OrderBy(g => g.Key)
            .Select(g => Location(new GridLocation(g.First().Location.FolioId, g.Key.FolioNumber, g.Key.Column, 1), format, labels)));
}
