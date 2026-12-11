using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Tagging;

/// <summary>Case de la grille de repérage d'un folio. Ordre total : numéro de folio, Id de folio, colonne, rangée.</summary>
public readonly record struct GridLocation(EntityId FolioId, int FolioNumber, int Column, int Row) : IComparable<GridLocation>
{
    /// <summary>Rangée affichée : A…Z, puis AA, AB… (<see cref="FolioFrame.RowLabel"/>, identique au cadre imprimé).</summary>
    public string RowLetter => FolioFrame.RowLabel(Row);

    public int CompareTo(GridLocation o)
    {
        int c = FolioNumber.CompareTo(o.FolioNumber);
        if (c == 0) c = FolioId.Value.CompareTo(o.FolioId.Value);
        if (c == 0) c = Column.CompareTo(o.Column);
        return c != 0 ? c : Row.CompareTo(o.Row);
    }
}

public static class FolioGrid
{
    /// <summary>
    /// Case contenant <paramref name="p"/> selon le cadre imprimé (<see cref="FolioFrame"/>) : point hors zone de repérage →
    /// colonne/rangée la plus proche. Folio absent : cadre par défaut, numéro 0. Valeur non finie ou cadre dégénéré : case 1.
    /// </summary>
    public static GridLocation Locate(Folio? folio, EntityId folioId, Point2 p)
    {
        var (col, row) = FolioFrame.Of(folio ?? new Folio { Id = folioId }).Locate(p);
        return new GridLocation(folioId, folio?.Number ?? 0, col, row);
    }
}

public enum TagIssueKind
{
    /// <summary>≥ 2 équipements de même repère non vide.</summary>
    DuplicateTag,
    /// <summary>≥ 2 bobines dans un équipement.</summary>
    MultipleCoils,
    /// <summary>Contact à lettre de bobine (K, Y…) dans un équipement sans bobine.</summary>
    OrphanContact,
    /// <summary><c>ComponentId</c> désignant un composant absent.</summary>
    MissingComponent,
    /// <summary>Plus de contacts utilisés que la capacité déclarée (attribut <c>contacts</c>).</summary>
    ContactOverCapacity,
    /// <summary>Attribut <c>contacts</c> illisible.</summary>
    InvalidContactCapacity,
    /// <summary>Plusieurs numéros verrouillés distincts dans un potentiel.</summary>
    WireNumberConflict,
    /// <summary>Même numéro verrouillé sur plusieurs potentiels.</summary>
    WireNumberDuplicate,
    /// <summary>Symbole sur un folio absent de l'instantané (emplacement « /0.x »).</summary>
    MissingFolio,
    /// <summary>≥ 2 folios de même numéro (renvois ambigus).</summary>
    DuplicateFolioNumber,
}

public sealed record TagIssue(TagIssueKind Kind, EntityId Subject, string Detail);

/// <summary>Représentation d'un équipement sur un folio.</summary>
public sealed record DeviceMember(SymbolInstance Symbol, SymbolDefinition? Definition, GridLocation Location)
{
    public SymbolRole Role => Definition?.Role ?? SymbolRole.Generic;
    public bool IsContact => Role is SymbolRole.ContactNo or SymbolRole.ContactNc or SymbolRole.ContactCo or SymbolRole.PowerContact;

    internal static int Compare(DeviceMember a, DeviceMember b)
    {
        int c = a.Location.CompareTo(b.Location);
        if (c == 0) c = a.Symbol.Position.Y.CompareTo(b.Symbol.Position.Y);
        if (c == 0) c = a.Symbol.Position.X.CompareTo(b.Symbol.Position.X);
        return c != 0 ? c : a.Symbol.Id.Value.CompareTo(b.Symbol.Id.Value);
    }
}

/// <summary>Équipement logique (calculé) : un <see cref="Entities.Component"/> ou un groupe implicite de symboles de même repère, ou un symbole seul.</summary>
public sealed class Device
{
    internal Device(Component? component, string tag, List<DeviceMember> members)
    {
        members.Sort(DeviceMember.Compare);
        Component = component;
        Tag = tag;
        Members = members.AsReadOnly();
        Coils = members.Where(m => m.Role == SymbolRole.Coil).ToList().AsReadOnly();
        Contacts = members.Where(m => m.IsContact).ToList().AsReadOnly();
        Anchor = Coils.Count > 0 ? Coils[0] : members[0];
        Id = component?.Id ?? members.Select(m => m.Symbol.Id).MinBy(i => i.Value);
        FunctionCode = component?.FunctionCode.Trim() ?? "";
        DefinitionLetter = Anchor.Definition?.FunctionLetter.Trim() is { Length: > 0 } l ? l
            : members.Select(m => m.Definition?.FunctionLetter.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";
        Locked = IsLocked(component?.Attributes) || members.Any(m => IsLocked(m.Symbol.Attributes));
    }

    /// <summary><c>Component.Id</c>, sinon plus petit Id de symbole membre.</summary>
    public EntityId Id { get; }
    public Component? Component { get; }
    /// <summary>Repère courant (<c>Trim</c>) : celui du composant, sinon du groupe ; vide pour un symbole seul non repéré.</summary>
    public string Tag { get; }
    /// <summary>Triés par (emplacement, Y, X, Id).</summary>
    public IReadOnlyList<DeviceMember> Members { get; }
    public IReadOnlyList<DeviceMember> Coils { get; }
    public IReadOnlyList<DeviceMember> Contacts { get; }
    /// <summary>Première bobine, sinon premier membre : fixe l'emplacement de l'équipement.</summary>
    public DeviceMember Anchor { get; }
    /// <summary><c>Component.FunctionCode</c> (utilisé tel quel, jamais traduit).</summary>
    public string FunctionCode { get; }
    /// <summary>Lettre de la définition de l'ancre, sinon du premier membre qui en a une.</summary>
    public string DefinitionLetter { get; }
    /// <summary>Attribut <c>tagLocked</c> vrai sur le composant ou sur l'un des symboles.</summary>
    public bool Locked { get; }

    private static bool IsLocked(ValueMap? attributes) =>
        attributes is { } a && a.TryGetValue(TagEngine.LockedAttribute, out var v)
        && (string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase) || v.Trim() == "1");
}

/// <summary>Équipements d'un instantané (règles de rattachement : spec phase 4 § Composants multi-symboles).</summary>
public sealed class DeviceModel
{
    private readonly Dictionary<EntityId, Device> _bySymbol;

    private readonly ILookup<EntityId, GraphicShape> _frames;

    private DeviceModel(ProjectInfo? info, Dictionary<EntityId, Folio> folios, List<Device> devices, Dictionary<EntityId, Device> bySymbol, List<TagIssue> issues, List<Component> unused,
        ILookup<EntityId, GraphicShape> frames)
    {
        _frames = frames;
        Info = info;
        Folios = folios.AsReadOnly();
        Devices = devices.AsReadOnly();
        _bySymbol = bySymbol;
        Issues = issues.AsReadOnly();
        UnusedComponents = unused.AsReadOnly();
    }

    public ProjectInfo? Info { get; }
    public IReadOnlyDictionary<EntityId, Folio> Folios { get; }
    /// <summary>Triés par ancre (emplacement, Y, X, Id).</summary>
    public IReadOnlyList<Device> Devices { get; }
    /// <summary>Anomalies triées (type, sujet, détail).</summary>
    public IReadOnlyList<TagIssue> Issues { get; }
    /// <summary>Composants sans symbole (pas des équipements), triés par Id ; leur repère reste réservé au repérage.</summary>
    public IReadOnlyList<Component> UnusedComponents { get; }
    public Device? DeviceOf(EntityId symbol) => _bySymbol.GetValueOrDefault(symbol);

    /// <summary>Localisation du cadre (le plus petit) qui contient <paramref name="p"/> sur le folio, ou nul.</summary>
    public string? FrameLocation(EntityId folio, Point2 p) => LocationFrames.Find(_frames[folio], p)?.Location!.Trim();

    /// <summary>Rôles qui ne sont pas des équipements (bornes, ponts, renvois, terre).</summary>
    public static bool IsDeviceRole(SymbolRole r) =>
        r is not (SymbolRole.Terminal or SymbolRole.Jumper or SymbolRole.OffPageIn or SymbolRole.OffPageOut or SymbolRole.Earth);

    public static DeviceModel Build(IEnumerable<Entity> entities, ISymbolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(catalog);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities)
            if (!all.TryAdd(e.Id, e)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", nameof(entities));

        var info = all.Values.OfType<ProjectInfo>().MinBy(p => p.Id.Value);
        var folios = all.Values.OfType<Folio>().ToDictionary(f => f.Id);
        var components = all.Values.OfType<Component>().ToDictionary(c => c.Id);
        var compByTag = new Dictionary<string, Component>(StringComparer.Ordinal);
        foreach (var c in components.Values.OrderBy(c => c.Id.Value))
            if (c.Tag.Trim() is { Length: > 0 } t) compByTag.TryAdd(t, c);

        var issues = new List<TagIssue>();
        var byComponent = new Dictionary<EntityId, List<DeviceMember>>();
        var byTag = new Dictionary<string, List<DeviceMember>>(StringComparer.Ordinal);
        var singles = new List<DeviceMember>();
        foreach (var s in all.Values.OfType<SymbolInstance>().OrderBy(s => s.Id.Value))
        {
            if (!folios.ContainsKey(s.FolioId)) issues.Add(new TagIssue(TagIssueKind.MissingFolio, s.Id, s.FolioId.ToString()));
            var def = catalog.Find(s.SymbolKey);
            if (def != null && !IsDeviceRole(def.Role)) continue;
            var m = new DeviceMember(s, def, FolioGrid.Locate(folios.GetValueOrDefault(s.FolioId), s.FolioId, s.Position));
            if (s.ComponentId is { } cid)
            {
                if (components.ContainsKey(cid)) { Add(byComponent, cid, m); continue; }
                issues.Add(new TagIssue(TagIssueKind.MissingComponent, s.Id, cid.ToString()));
            }
            var tag = s.Tag.Trim();
            if (tag.Length == 0) singles.Add(m);
            else if (compByTag.TryGetValue(tag, out var c)) Add(byComponent, c.Id, m);
            else Add(byTag, tag, m);
        }

        var devices = new List<Device>();
        foreach (var (cid, ms) in byComponent) devices.Add(new Device(components[cid], components[cid].Tag.Trim(), ms));
        foreach (var (tag, ms) in byTag) devices.Add(new Device(null, tag, ms));
        foreach (var m in singles) devices.Add(new Device(null, "", new List<DeviceMember> { m }));
        devices.Sort((a, b) => DeviceMember.Compare(a.Anchor, b.Anchor));

        var bySymbol = new Dictionary<EntityId, Device>();
        foreach (var d in devices) foreach (var m in d.Members) bySymbol[m.Symbol.Id] = d;

        foreach (var g in folios.Values.GroupBy(f => f.Number).Where(g => g.Count() > 1))
            foreach (var f in g) issues.Add(new TagIssue(TagIssueKind.DuplicateFolioNumber, f.Id, g.Key.ToString(CultureInfo.InvariantCulture)));
        var coilLetters = catalog.All.Where(d => d.Role == SymbolRole.Coil && d.FunctionLetter.Trim().Length > 0)
            .Select(d => d.FunctionLetter.Trim()).ToHashSet(StringComparer.Ordinal);
        foreach (var g in devices.Where(d => d.Tag.Length > 0).GroupBy(d => d.Tag, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var d in g) issues.Add(new TagIssue(TagIssueKind.DuplicateTag, d.Id, d.Tag));
        foreach (var d in devices)
        {
            if (d.Coils.Count > 1) issues.Add(new TagIssue(TagIssueKind.MultipleCoils, d.Id, d.Tag));
            if (d.Coils.Count == 0)
                foreach (var c in d.Contacts)
                    if (coilLetters.Contains(c.Definition!.FunctionLetter.Trim()))
                        issues.Add(new TagIssue(TagIssueKind.OrphanContact, c.Symbol.Id, d.Tag));
        }
        SortIssues(issues);
        var unused = components.Values.Where(c => !byComponent.ContainsKey(c.Id)).OrderBy(c => c.Id.Value).ToList();
        var frames = all.Values.OfType<GraphicShape>().Where(g => g.IsLocationFrame).ToLookup(g => g.FolioId);
        return new DeviceModel(info, folios, devices, bySymbol, issues, unused, frames);
    }

    internal static void SortIssues(List<TagIssue> issues) => issues.Sort((a, b) =>
    {
        int c = a.Kind.CompareTo(b.Kind);
        if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
        return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
    });

    private static void Add<TK>(Dictionary<TK, List<DeviceMember>> d, TK k, DeviceMember m) where TK : notnull
    {
        if (!d.TryGetValue(k, out var l)) d[k] = l = new List<DeviceMember>();
        l.Add(m);
    }
}
