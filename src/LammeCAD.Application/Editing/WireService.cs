using System.Globalization;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Editing;

/// <summary>
/// Résultat d'une opération sur les fils : <see cref="Ok"/> faux = refus (aucun <c>ChangeSet</c>, document inchangé). <see cref="Changed"/> :
/// fils écrits ; <see cref="Created"/> : fil créé (2e partie d'une coupure) ; <see cref="Warnings"/> : avertissements non bloquants.
/// </summary>
public sealed record WireOpResult(bool Ok, string Message, int Changed = 0, EntityId? Created = null)
{
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    internal static WireOpResult Refused(string message) => new(false, message);
}

/// <summary>Tracé d'un potentiel (<c>wire.trace</c>) : membres (triés), fils et broches ; état de vue, jamais écrit dans le document.</summary>
public sealed record WireTrace(EntityId Wire, IReadOnlyList<NodeRef> Members, IReadOnlySet<EntityId> Wires, IReadOnlyList<NodeRef> Pins);

/// <summary>
/// Fils au quotidien (spec P12 § 6-7) : repère manuel par potentiel, coupure, couleur, tracé, longueur indicative. Chaque écriture = une
/// transaction nommée (une étape d'annulation) ; les potentiels sont lus dans le résultat calculé (<see cref="PotentialService"/>), jamais
/// écrits ni copiés (I2). Les refus ne laissent aucun <c>ChangeSet</c> (I1).
/// </summary>
public sealed class WireService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;

    public WireService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
    }

    /// <summary>Potentiels de l'état courant : résultat du service hors transaction, sinon recalcul sur l'état en cours.</summary>
    private PotentialResult Current() =>
        !_doc.InTransaction && _potentials != null ? _potentials.Result : new PotentialEngine(_catalog).Compute(_doc.All<FolioEntity>());

    // ---------- repère manuel ----------

    /// <summary>
    /// <c>wire.number.manual</c> : <paramref name="value"/> non blanche → numéro verrouillé sur tous les fils du potentiel du fil ; blanche →
    /// numéro effacé et verrou levé. Numéro déjà verrouillé sur un autre potentiel → refus (I3).
    /// </summary>
    public WireOpResult SetManualNumber(EntityId wire, string? value)
    {
        var plan = ManualWireNumber.Plan(_doc.Entities, Current(), wire, value);
        if (plan.Refusal is { } r)
            return WireOpResult.Refused(r switch
            {
                ManualWireNumberRefusal.MissingWire => Text.Get("p12.l2.wire.missing"),
                ManualWireNumberRefusal.Generated => Text.Get("p12.edit.generated"),
                ManualWireNumberRefusal.InvalidValue => Text.Format("p12.l2.number.invalid", ManualWireNumber.MaxLength),
                _ => Text.Format("p12.l2.number.taken", value?.Trim() ?? ""),
            });
        if (plan.Updated.Count == 0) return new WireOpResult(true, Text.Get("p12.l2.number.unchanged"));
        using var tx = _doc.Begin(Text.Get("p12.tx.wire.number"));
        foreach (var w in plan.Updated) tx.Update(w);
        tx.Commit();
        var v = value?.Trim() ?? "";
        return new WireOpResult(true, v.Length > 0 ? Text.Format("p12.l2.number.done", v, plan.Updated.Count) : Text.Format("p12.l2.number.cleared", plan.Updated.Count), plan.Updated.Count);
    }

    // ---------- coupure ----------

    /// <summary>
    /// <c>wire.break</c> : coupe le fil au point <paramref name="at"/> (sur le fil). Sans écart : même potentiel, 2e partie avec les mêmes
    /// valeurs. Avec écart (<paramref name="withGap"/>, un pas de grille du folio) : 2e partie sans numéro ni verrou. Les âmes qui visent le
    /// fil restent sur la 1re partie (signalé). Les potentiels sont recalculés sur l'état coupé avant d'écrire : (a) refus si la coupure
    /// crée une connexion (point de coupure ou extrémité de l'écart sur une broche ou un fil non reliés) ; (b) numéro et verrou levés, dans
    /// la même transaction, sur tous les fils qui ne sont plus dans le potentiel de la 1re partie (I3 : aucun numéro dupliqué).
    /// </summary>
    public WireOpResult Break(EntityId wire, Point2 at, bool withGap)
    {
        if (_doc.Get<Wire>(wire) is not { } w) return WireOpResult.Refused(Text.Get("p12.l2.wire.missing"));
        if (GeneratedContent.IsGenerated(w)) return WireOpResult.Refused(Text.Get("p12.edit.generated"));
        double gap = withGap ? Math.Max(_doc.Get<Folio>(w.FolioId)?.GridSpacing ?? 5, Point2.Tolerance * 10) : 0;
        var r = WireBreak.Split(w, at, gap, EntityId.New());
        if (!r.IsOk)
            return WireOpResult.Refused(r.Error switch
            {
                WireBreakRefusal.AtEndpoint => Text.Get("p12.l2.break.endpoint"),
                WireBreakRefusal.AtBend => Text.Get("p12.l2.break.bend"),
                WireBreakRefusal.SegmentTooShort => Text.Get("p12.l2.break.short"),
                _ => Text.Get("p12.l2.break.notonwire"),
            });
        var parts = r.Value!;
        var before = Current();
        var after = new PotentialEngine(_catalog).Compute(_doc.All<FolioEntity>().Where(e => e.Id != wire).Append(parts.First).Append(parts.Second));
        if (CreatesContact(before, after, parts)) return WireOpResult.Refused(Text.Get("p12.l2.break.contact"));
        var cleared = NumbersToClear(before, after, parts);
        if (cleared.Any(GeneratedContent.IsGenerated)) return WireOpResult.Refused(Text.Get("p12.edit.generated"));
        using (var tx = _doc.Begin(Text.Get("p12.tx.wire.break")))
        {
            tx.Update(parts.First);
            tx.Add(cleared.FirstOrDefault(c => c.Id == parts.Second.Id) ?? parts.Second);
            foreach (var c in cleared.Where(c => c.Id != parts.Second.Id)) tx.Update(c);
            tx.Commit();
        }
        var warnings = new List<string>();
        int cores = _doc.All<CableCore>().Count(k => k.Wire == wire);
        if (cores > 0) warnings.Add(Text.Format("p12.l2.break.core", cores));
        return new WireOpResult(true, Text.Get(withGap ? "p12.l2.break.donegap" : "p12.l2.break.done"), 2 + cleared.Count(c => c.Id != parts.Second.Id), parts.Second.Id) { Warnings = warnings };
    }

    /// <summary>
    /// Vrai si la coupure relie le fil à un nœud (broche ou autre fil) qui n'était pas dans son potentiel : point de coupure ou extrémité
    /// créée par l'écart posé sur un croisement sans jonction ou sur une broche que le fil ne faisait que traverser.
    /// </summary>
    private static bool CreatesContact(PotentialResult before, PotentialResult after, WireBreakResult parts)
    {
        var cut = before.OfWire(parts.First.Id)?.Id;
        bool Foreign(NodeRef m) =>
            !(m.IsWire && (m.Entity == parts.First.Id || m.Entity == parts.Second.Id))
            && (cut is not { } c || before.ByNode.GetValueOrDefault(m)?.Id != c);
        return new[] { parts.First.Id, parts.Second.Id }.Any(id => after.OfWire(id)?.Members.Any(Foreign) == true);
    }

    /// <summary>
    /// I3 : fils du potentiel coupé (2e partie comprise) qui ne sont plus dans le potentiel de la 1re partie et portent un numéro ou un
    /// verrou, avec numéro et verrou levés. Ils passent dans un autre potentiel : garder le numéro le dupliquerait.
    /// </summary>
    private List<Wire> NumbersToClear(PotentialResult before, PotentialResult after, WireBreakResult parts)
    {
        var keep = after.OfWire(parts.First.Id)?.Id;
        var ids = before.OfWire(parts.First.Id)?.Members.Where(m => m.IsWire).Select(m => m.Entity).ToHashSet() ?? new HashSet<EntityId>();
        ids.Remove(parts.First.Id);
        ids.Add(parts.Second.Id);
        var result = new List<Wire>();
        foreach (var id in ids.OrderBy(i => i.Value))
        {
            if (keep is { } k && after.OfWire(id)?.Id == k) continue;
            var w = id == parts.Second.Id ? parts.Second : _doc.Get<Wire>(id);
            if (w != null && (w.Number != null || w.NumberLocked)) result.Add(w with { Number = null, NumberLocked = false });
        }
        return result;
    }

    // ---------- couleur ----------

    /// <summary>
    /// <c>wire.color.assign</c> : code IEC 60757 (<see cref="WireColors"/>, vide = retirer) sur les fils, ou sur tous les fils de leurs potentiels
    /// (<paramref name="wholePotential"/>). Vert-jaune sur un potentiel non PE : avertissement (la règle de vérification le signale aussi).
    /// </summary>
    public WireOpResult AssignColor(IEnumerable<EntityId> wires, string? color, bool wholePotential)
    {
        var code = WireColors.Normalize(color);
        if (code == null) return WireOpResult.Refused(Text.Format("p12.l2.color.invalid", string.Join(" ", WireColors.Codes)));
        var targets = wires.Distinct().Select(_doc.Get<Wire>).OfType<Wire>().ToList();
        if (targets.Count == 0) return WireOpResult.Refused(Text.Get("p12.l2.wire.none"));
        if (targets.Any(GeneratedContent.IsGenerated)) return WireOpResult.Refused(Text.Get("p12.edit.generated"));
        var potentials = Current();
        var ids = targets.Select(w => w.Id).ToHashSet();
        if (wholePotential)
            foreach (var w in targets)
                if (potentials.OfWire(w.Id) is { } p)
                    foreach (var m in p.Members.Where(m => m.IsWire)) ids.Add(m.Entity);
        var all = ids.Select(_doc.Get<Wire>).OfType<Wire>().Where(w => !GeneratedContent.IsGenerated(w)).OrderBy(w => w.Id.Value).ToList();
        var changed = all.Where(w => w.Color != code).ToList();
        var warnings = new List<string>();
        if (code == WireColors.Protective)
        {
            int notPe = all.Count(w => potentials.OfWire(w.Id)?.Names.Contains(PotentialEngine.EarthName) != true);
            if (notPe > 0) warnings.Add(Text.Format("p12.l2.color.gnye", notPe));
        }
        if (changed.Count == 0) return new WireOpResult(true, Text.Get("p12.l2.color.unchanged")) { Warnings = warnings };
        using var tx = _doc.Begin(Text.Get("p12.tx.wire.color"));
        foreach (var w in changed) tx.Update(w with { Color = code });
        tx.Commit();
        return new WireOpResult(true, Text.Format("p12.l2.color.done", code.Length > 0 ? code : "—", changed.Count), changed.Count) { Warnings = warnings };
    }

    // ---------- tracé ----------

    /// <summary><c>wire.trace</c> : membres du potentiel du fil (le fil seul s'il n'a pas de potentiel calculé) ; nul si le fil n'existe pas. Aucune transaction.</summary>
    public WireTrace? Trace(EntityId wire)
    {
        if (_doc.Get<Wire>(wire) == null) return null;
        var members = Current().OfWire(wire)?.Members.ToList() ?? new List<NodeRef> { new(wire) };
        return new WireTrace(wire, members.AsReadOnly(), members.Where(m => m.IsWire).Select(m => m.Entity).ToHashSet(), members.Where(m => !m.IsWire).ToList().AsReadOnly());
    }

    // ---------- longueur indicative ----------

    /// <summary>Réserve par extrémité du projet (mm, <see cref="WireLengthSettings"/>) ; <see cref="FormatException"/> si le réglage est illisible.</summary>
    public double EndReserve => WireLengthSettings.FromSettings(_doc.Info?.Settings ?? ValueMap.Empty);

    /// <summary>Modifie la réserve par extrémité (réglage projet, une transaction) ; valeur hors [0, 10 000] mm → <see cref="ArgumentOutOfRangeException"/>.</summary>
    public bool SetEndReserve(double mm)
    {
        if (!double.IsFinite(mm) || mm < 0 || mm > WireLengthSettings.MaxReserve) throw new ArgumentOutOfRangeException(nameof(mm), mm, Text.Get("p12.l2.length.reserve.invalid"));
        var info = _doc.Info ?? throw new InvalidOperationException(Text.Get("p12.l2.length.noinfo"));
        var text = mm.ToString("0.###", CultureInfo.InvariantCulture);
        bool readable = WireLengthSettings.TryParse(info.Settings.TryGetValue(WireLengthSettings.Key, out var cur) ? cur : null, out var current) || cur == null;
        if (readable && (cur == null ? WireLengthSettings.DefaultReserve : current) == mm) return false;   // valeur effective inchangée : aucune étape

        using var tx = _doc.Begin(Text.Get("p12.tx.wire.reserve"));
        tx.Update(info with { Settings = info.Settings.With(WireLengthSettings.Key, text) });
        tx.Commit();
        return true;
    }

    /// <summary><c>wire.length.calc</c> : estimation indicative sur un instantané cohérent (implantation et listes du même état), jamais stockée.</summary>
    public WireLengthReport EstimateLengths(LayoutContext layout, ConnectionReport connections) => WireLengths.Estimate(layout, connections, EndReserve);
}
