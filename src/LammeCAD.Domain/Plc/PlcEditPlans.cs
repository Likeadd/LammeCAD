using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

public sealed record PlcEdit(EntityId Id, Entity Before, Entity After);

/// <summary>
/// Plan d'édition d'automate (spec P13 § 6). Un plan refusé n'a aucune modification. <see cref="Issues"/> décrit l'état obtenu après application
/// (<see cref="PlcAddressing.Check"/>) ; l'application détecte un plan périmé par comparaison des états « avant » (aucune écriture sinon).
/// </summary>
public sealed record PlcEditPlan(ValueList<PlcEdit> Edits, ValueList<PlcIssue> Issues, ValueList<string> Refusals)
{
    public bool IsRefused => Refusals.Count > 0;
    /// <summary>Révision du document au calcul (rempli par le service, ADR-0017 § 1 + spec 14 I7) ; nul = plan pur, seules les entités visées sont comparées.</summary>
    public int? Revision { get; init; }
    public bool IsEmpty => Edits.Count == 0;

    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Edits.ToDictionary(e => e.Id);
        return entities.Select(e => map.TryGetValue(e.Id, out var x) ? x.After : e);
    }
}

/// <summary>Plans de déplacement de carte, d'édition et d'affectation de voie. Fonctions pures ; aucune adresse non verrouillée n'est recalculée en silence.</summary>
public static class PlcEditPlans
{
    public const int MaxText = 256, MaxAddress = 64, MaxPosition = 999;

    private static PlcEditPlan Refuse(string message) => new(ValueList<PlcEdit>.Empty, ValueList<PlcIssue>.Empty, ValueList.Of(message));

    private static PlcEditPlan Done(IReadOnlyList<Entity> all, ISymbolCatalog? catalog, List<PlcEdit> edits, IEnumerable<PlcIssue>? extra = null)
    {
        var map = edits.ToDictionary(e => e.Id);
        var after = all.Select(e => map.TryGetValue(e.Id, out var x) ? x.After : e).ToList();
        var issues = PlcAddressing.Check(after, catalog).Concat(extra ?? Enumerable.Empty<PlcIssue>())
            .OrderBy(i => i.Kind).ThenBy(i => i.Subject.Value).ThenBy(i => i.Detail, StringComparer.Ordinal).ToValueList();
        return new PlcEditPlan(edits.OrderBy(e => e.Id.Value).ToValueList(), issues, ValueList<string>.Empty);
    }

    private static bool Bad(string s, int max) => s.Length > max || s.Any(char.IsControl);

    /// <summary>Déplace la carte : (rack, emplacement) dans [0, 999], emplacement libre dans l'automate. Adresses devenues périmées signalées dans <c>Issues</c>.</summary>
    public static PlcEditPlan MoveModule(IReadOnlyList<Entity> all, EntityId module, int rack, int slot)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (all.OfType<IoModule>().FirstOrDefault(m => m.Id == module) is not { } m) return Refuse($"carte introuvable : {module}");
        if (rack is < 0 or > MaxPosition || slot is < 0 or > MaxPosition) return Refuse($"rack et emplacement doivent être dans [0, {MaxPosition}]");
        if (all.OfType<IoModule>().Any(o => o.Id != m.Id && o.PlcId == m.PlcId && o.Rack == rack && o.Slot == slot))
            return Refuse(string.Create(CultureInfo.InvariantCulture, $"emplacement {rack}.{slot} déjà occupé par une autre carte du même automate"));
        if (m.Rack == rack && m.Slot == slot) return Done(all, null, new List<PlcEdit>());
        var edits = new List<PlcEdit> { new(m.Id, m, m with { Rack = rack, Slot = slot }) };
        var plan = Done(all, null, edits);
        var stale = Stale(plan.ApplyTo(all).ToList()).Except(Stale(all));
        var extra = stale.Select(s => new PlcIssue(PlcIssueKind.Unaddressed, s.Id, s.Detail)).ToList();
        return extra.Count == 0 ? plan : Done(all, null, edits, extra);
    }

    /// <summary>Voies non verrouillées dont l'adresse enregistrée diffère de l'adresse que calculerait le plan d'adressage (adresse non vide seulement).</summary>
    private static IEnumerable<(EntityId Id, string Detail)> Stale(IReadOnlyList<Entity> state)
    {
        var plan = PlcAddressing.Plan(state);
        var byId = state.OfType<IoPoint>().ToDictionary(p => p.Id);
        return plan.Changes.Where(c => c.OldAddress.Trim().Length > 0 && byId[c.Point].AddressLocked == false)
            .Select(c => (c.Point, $"{PointName(state, byId[c.Point])} : adresse périmée {c.OldAddress} → {c.NewAddress}"));
    }

    private static string PointName(IReadOnlyList<Entity> all, IoPoint p)
    {
        var m = all.OfType<IoModule>().FirstOrDefault(x => x.Id == p.ModuleId);
        var plc = m == null ? null : all.OfType<PlcDevice>().FirstOrDefault(x => x.Id == m.PlcId);
        return PlcAddressing.Name(plc, m, p);
    }

    /// <summary>
    /// Édite signal, commentaire et adresse. <paramref name="manualAddress"/> : texte non vide (≤ 64) → adresse + verrou ; nul ou vide → verrou levé
    /// (adresse conservée jusqu'au prochain adressage automatique). Adresse déjà verrouillée sur une autre voie du même automate → refus ;
    /// adresse non conforme au format de l'automate → avertissement dans <c>Issues</c> (<see cref="PlcIssueKind.InvalidAddressFormat"/>), pas de refus.
    /// </summary>
    public static PlcEditPlan EditPoint(IReadOnlyList<Entity> all, EntityId point, string signal, string comment, string? manualAddress)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (all.OfType<IoPoint>().FirstOrDefault(p => p.Id == point) is not { } p) return Refuse($"voie introuvable : {point}");
        signal = signal?.Trim() ?? "";
        comment = comment?.Trim() ?? "";
        if (Bad(signal, MaxText) || Bad(comment, MaxText)) return Refuse($"signal et commentaire : {MaxText} caractères au plus, sans caractère de contrôle");
        var addr = manualAddress?.Trim() ?? "";
        if (Bad(addr, MaxAddress)) return Refuse($"adresse : {MaxAddress} caractères au plus, sans caractère de contrôle");
        var module = all.OfType<IoModule>().FirstOrDefault(m => m.Id == p.ModuleId);
        var plc = module == null ? null : all.OfType<PlcDevice>().FirstOrDefault(d => d.Id == module.PlcId);
        var extra = new List<PlcIssue>();
        IoPoint after;
        if (addr.Length == 0) after = p with { Signal = signal, Comment = comment, AddressLocked = false };
        else
        {
            if (plc != null)
            {
                var sameModules = all.OfType<IoModule>().Where(m => m.PlcId == plc.Id).Select(m => m.Id).ToHashSet();
                if (all.OfType<IoPoint>().Any(o => o.Id != p.Id && sameModules.Contains(o.ModuleId) && o.AddressLocked && string.Equals(o.Address.Trim(), addr, StringComparison.Ordinal)))
                    return Refuse($"l'adresse « {addr} » est déjà verrouillée sur une autre voie de l'automate {plc.Tag}");
                if (!Conforms(plc.Addressing, p.Type, addr))
                    extra.Add(new PlcIssue(PlcIssueKind.InvalidAddressFormat, p.Id, $"{PlcAddressing.Name(plc, module, p)} : « {addr} » ne suit pas le format d'adresse de l'automate"));
            }
            after = p with { Signal = signal, Comment = comment, Address = addr, AddressLocked = true };
        }
        var edits = new List<PlcEdit>();
        if (after != p) edits.Add(new PlcEdit(p.Id, p, after));
        return Done(all, null, edits, extra);
    }

    /// <summary>Vrai si l'adresse suit le gabarit du type (littéraux exacts, champs numériques) ; format invalide : vrai (déjà signalé par le contrôle).</summary>
    private static bool Conforms(PlcAddressFormat? f, IoType t, string address)
    {
        if (f == null || f.Error() != null) return true;
        var pattern = Regex.Escape(f.Pattern(t))
            .Replace(Regex.Escape("{B}"), "\\d+", StringComparison.Ordinal)
            .Replace(Regex.Escape("{b}"), "\\d+", StringComparison.Ordinal)
            .Replace(Regex.Escape("{N}"), "\\d+", StringComparison.Ordinal)
            .Replace(Regex.Escape("{R}"), "\\d+", StringComparison.Ordinal)
            .Replace(Regex.Escape("{M}"), "\\d+", StringComparison.Ordinal)
            .Replace(Regex.Escape("{C}"), "\\d+", StringComparison.Ordinal);
        return Regex.IsMatch(address, "^" + pattern + "$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// Affecte (ou, si <paramref name="link"/> est nul, libère) la voie. Rôle incompatible ou entrée/sortie inversée : refus sauf <paramref name="force"/>
    /// (l'écart reste listé dans <c>Issues</c>). Symbole déjà désigné par une autre voie : refus (non forçable).
    /// </summary>
    public static PlcEditPlan AssignPoint(IReadOnlyList<Entity> all, ISymbolCatalog catalog, EntityId point, SymbolLink? link, bool force)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(catalog);
        if (all.OfType<IoPoint>().FirstOrDefault(p => p.Id == point) is not { } p) return Refuse($"voie introuvable : {point}");
        var edits = new List<PlcEdit>();
        if (link != null)
        {
            var index = Snapshot.Index(all);
            var target = Links.Resolve(link, index, catalog, out var error);
            if (target == null) return Refuse(error);
            var module = index.GetValueOrDefault(p.ModuleId) as IoModule;
            var name = PlcAddressing.Name(module == null ? null : index.GetValueOrDefault(module.PlcId) as PlcDevice, module, p);
            var nodes = target.Pins.Select(pin => new NodeRef(target.Symbol.Id, pin)).ToHashSet();
            foreach (var o in all.OfType<IoPoint>().Where(o => o.Id != p.Id && o.Symbol != null).OrderBy(o => o.Id.Value))
            {
                var t = Links.Resolve(o.Symbol!, index, catalog, out _);
                if (t != null && t.Pins.Any(pin => nodes.Contains(new NodeRef(t.Symbol.Id, pin))))
                    return Refuse($"{name} : le symbole {target.Symbol.Id} est déjà désigné par une autre voie ({SymbolLinkedTwiceName(index, o)})");
            }
            var role = target.Definition.Role;
            bool wrongRole = role is not (SymbolRole.PlcInput or SymbolRole.PlcOutput or SymbolRole.PlcModule);
            bool mismatch = !wrongRole && ((role == SymbolRole.PlcOutput && PlcAddressFormat.IsInput(p.Type)) || (role == SymbolRole.PlcInput && !PlcAddressFormat.IsInput(p.Type)));
            if ((wrongRole || mismatch) && !force)
                return Refuse($"{name} : le symbole est de rôle {role} ({(wrongRole ? PlcIssueKind.WrongSymbolRole : PlcIssueKind.TypeMismatch)}) ; forcer pour l'affecter malgré tout");
        }
        if (p.Symbol != link) edits.Add(new PlcEdit(p.Id, p, p with { Symbol = link }));
        return Done(all, catalog, edits);
    }

    private static string SymbolLinkedTwiceName(Dictionary<EntityId, Entity> index, IoPoint o)
    {
        var m = index.GetValueOrDefault(o.ModuleId) as IoModule;
        return PlcAddressing.Name(m == null ? null : index.GetValueOrDefault(m.PlcId) as PlcDevice, m, o);
    }
}
