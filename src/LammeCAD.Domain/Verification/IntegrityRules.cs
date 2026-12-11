using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Verification;

/// <summary>
/// Règles nouvelles de la phase 9 (spec § 3.3) : elles réutilisent les résultats existants (potentiels fournis, équipements,
/// articles d'équipement) et ne recalculent rien. Repères comparés comme les détections de doublons existantes de chaque famille :
/// <c>Trim()</c> puis égalité ordinale.
/// </summary>
internal static class IntegrityRules
{
    private static string Norm(string? tag) => tag?.Trim() ?? "";

    public static IReadOnlyList<RuleGroup> Groups { get; } = new RuleGroup[]
    {
        new("terminal-wiring",
            new[] { BuiltInAdapters.Spec(BuiltInAdapters.Terminal, "Unwired", needsPotentials: true), BuiltInAdapters.Spec(BuiltInAdapters.Terminal, nameof(TerminalIssueKind.ReservedTerminalWired), needsPotentials: true) },
            Wiring),
        new("cable-cores", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Cable, "NoCores") }, NoCores),
        new("wire-colors", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Cable, "WireProtectiveColor", needsPotentials: true) }, WireProtectiveColor),
        new("device-articles", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Device, "NoArticle") }, NoArticle),
        new("potential-voltages", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Potential, "VoltageConflict", needsPotentials: true) }, VoltageConflict),
        new("delivery", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Cable, "MissingLength"), BuiltInAdapters.Spec(BuiltInAdapters.Plc, "NoComment") }, Delivery),
        new("tag-families", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Tag, "DuplicateAcrossKinds") }, AcrossKinds),
        new("check-settings", new[] { BuiltInAdapters.Spec(BuiltInAdapters.Check, "InvalidSetting") }, InvalidSettings),
    };

    // ---- terminal.unwired / terminal.reserved-terminal-wired ----

    private static IEnumerable<Finding> Wiring(VerificationContext ctx, ISet<string> active)
    {
        var all = ctx.Report.All;
        var potentials = ctx.Potentials!;
        // liens (symbole, broche) désignés par une extrémité d'âme de câble
        var coreLinks = new HashSet<SymbolLink>();
        foreach (var k in all.Values.OfType<CableCore>())
        {
            if (k.From != null) coreLinks.Add(k.From);
            if (k.To != null) coreLinks.Add(k.To);
        }
        bool unwired = active.Contains(BuiltInAdapters.RuleId(BuiltInAdapters.Terminal, "Unwired"));
        bool reserved = active.Contains(BuiltInAdapters.RuleId(BuiltInAdapters.Terminal, nameof(TerminalIssueKind.ReservedTerminalWired)));
        foreach (var (strip, terms) in ctx.Report.Strips)
            foreach (var t in terms)
            {
                bool wired = t.Levels.Any(l => l?.Symbol is { } link && LevelWired(ctx, potentials, link, coreLinks));
                var designation = TerminalNumbering.Designation(strip, t);
                if (t.Reserved)
                {
                    if (wired && reserved) yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Terminal, nameof(TerminalIssueKind.ReservedTerminalWired), t.Id, designation);
                }
                else if (!wired && unwired) yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Terminal, "Unwired", t.Id, designation);
            }
    }

    /// <summary>Niveau raccordé : une broche du lien a un potentiel portant autre chose que le symbole lui-même, ou une âme désigne ce lien.</summary>
    private static bool LevelWired(VerificationContext ctx, PotentialResult potentials, SymbolLink link, HashSet<SymbolLink> coreLinks)
    {
        if (coreLinks.Contains(link)) return true;
        var target = Links.Resolve(link, ctx.Report.All, ctx.Symbols, out _);
        if (target == null) return false;
        foreach (var pin in target.Pins)
            if (potentials.OfPin(target.Symbol.Id, pin) is { } p && p.Members.Any(m => m.Entity != target.Symbol.Id)) return true;
        return false;
    }

    // ---- cable.no-cores ----

    private static IEnumerable<Finding> NoCores(VerificationContext ctx, ISet<string> active)
    {
        var withCores = ctx.Report.All.Values.OfType<CableCore>().Select(k => k.CableId).ToHashSet();
        foreach (var c in ctx.Report.All.Values.OfType<Cable>().OrderBy(c => c.Id.Value))
            if (!withCores.Contains(c.Id)) yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Cable, "NoCores", c.Id, Norm(c.Tag));
    }

    // ---- cable.wire-protective-color (spec P12 § 6) ----

    /// <summary>Fil vert-jaune (<see cref="WireColors.Protective"/>) dont le potentiel ne porte pas le nom PE : avertissement.</summary>
    private static IEnumerable<Finding> WireProtectiveColor(VerificationContext ctx, ISet<string> active)
    {
        if (ctx.Potentials is not { } potentials) yield break;
        foreach (var w in ctx.Report.All.Values.OfType<Wire>().Where(w => w.Color == WireColors.Protective && !ctx.Report.GeneratedIds.Contains(w.Id)).OrderBy(w => w.Id.Value))
            if (potentials.OfWire(w.Id)?.Names.Contains(PotentialEngine.EarthName) != true)
                yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Cable, "WireProtectiveColor", w.Id, Norm(w.Number));
    }

    // ---- device.no-article ----

    // ---- potential.voltage-conflict : deux tensions nommées réunies sur un même potentiel ----

    private static IEnumerable<Finding> VoltageConflict(VerificationContext ctx, ISet<string> active)
    {
        if (ctx.Potentials is not { } potentials) yield break;
        foreach (var p in potentials.Potentials)
        {
            var voltages = Projects.PotentialVoltages.Of(ctx.Info, p.Names);
            if (voltages.Count < 2) continue;
            var subject = p.Members.Where(m => m.IsWire && ctx.Report.All.ContainsKey(m.Entity)).Select(m => m.Entity).OrderBy(e => e.Value).FirstOrDefault();
            if (subject == default) continue;
            yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Potential, "VoltageConflict", subject, $"{string.Join(" / ", p.Names)} : {string.Join(" / ", voltages)}");
        }
    }

    // ---- contrôles avant livraison : cable.missing-length, plc.no-comment (information) ----

    private static IEnumerable<Finding> Delivery(VerificationContext ctx, ISet<string> active)
    {
        if (active.Contains(BuiltInAdapters.RuleId(BuiltInAdapters.Cable, "MissingLength")))
            foreach (var c in ctx.Report.All.Values.OfType<Cable>().Where(c => !(c.Length > 0)).OrderBy(c => c.Id.Value))
                yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Cable, "MissingLength", c.Id, c.Tag.Trim());
        if (active.Contains(BuiltInAdapters.RuleId(BuiltInAdapters.Plc, "NoComment")))
            foreach (var p in ctx.Report.All.Values.OfType<IoPoint>().Where(p => p.Symbol != null && p.Comment.Trim().Length == 0).OrderBy(p => p.Id.Value))
                yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Plc, "NoComment", p.Id, p.Address.Trim().Length > 0 ? p.Address.Trim() : $"{p.Type} {p.Channel}");
    }

    private static IEnumerable<Finding> NoArticle(VerificationContext ctx, ISet<string> active)
    {
        foreach (var d in ctx.Report.Devices.Devices)
        {
            if (!string.IsNullOrWhiteSpace(d.Component?.ArticleRef)) continue;
            if (ChannelLinker.DeviceArticles(d).Count > 0) continue;
            yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Device, "NoArticle", d.Id, d.Tag.Length > 0 ? d.Tag : d.Anchor.Symbol.SymbolKey);
        }
    }

    // ---- tag.duplicate-across-kinds ----

    private sealed record Owner(string Family, EntityId Id);

    private static IEnumerable<Finding> AcrossKinds(VerificationContext ctx, ISet<string> active)
    {
        var byTag = new Dictionary<string, List<Owner>>(StringComparer.Ordinal);
        void Add(string family, EntityId id, string? tag)
        {
            var key = Norm(tag);
            if (key.Length == 0) return;
            if (!byTag.TryGetValue(key, out var l)) byTag[key] = l = new List<Owner>();
            l.Add(new Owner(family, id));
        }
        foreach (var d in ctx.Report.Devices.Devices) Add("device", d.Id, d.Tag);
        foreach (var e in ctx.Report.All.Values)
            switch (e)
            {
                case TerminalStrip s: Add("strip", s.Id, s.Tag); break;
                case Cable c: Add("cable", c.Id, c.Tag); break;
                case PlcDevice p: Add("plc", p.Id, p.Tag); break;
                case Board b: Add("board", b.Id, b.Tag); break;
            }
        foreach (var (tag, owners) in byTag.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (owners.Select(o => o.Family).Distinct().Count() < 2) continue;
            foreach (var o in owners.OrderBy(o => o.Id.Value))
                yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Tag, "DuplicateAcrossKinds", o.Id, tag, owners.Where(x => x.Family != o.Family).Select(x => x.Id));
        }
    }

    // ---- check.invalid-setting ----

    private static IEnumerable<Finding> InvalidSettings(VerificationContext ctx, ISet<string> active)
    {
        var info = ctx.Info;
        if (info == null) yield break;
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in BuiltInAdapters.Groups) foreach (var r in g.Rules) known.Add(r.Descriptor.Id);
        foreach (var r in ctx.ExtraRules) known.Add(r.Descriptor.Id);
        foreach (var (id, value) in ctx.Settings.Invalid(known.Contains))
            yield return BuiltInAdapters.Make(ctx, BuiltInAdapters.Check, "InvalidSetting", info.Id, $"{VerificationSettings.KeyPrefix}{id} = {value}");
    }
}
