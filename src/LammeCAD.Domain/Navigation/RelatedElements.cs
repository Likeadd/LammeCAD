using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Navigation;

/// <summary>Vue d'un élément lié : schéma (symbole ou fil dessiné), bornier (borne), implantation (élément d'armoire). Ordre = ordre d'affichage.</summary>
public enum RelatedKind { Schematic, Terminal, Layout }

/// <summary>Élément lié : <see cref="Label"/> = donnée du projet (repère, désignation de borne, n° de fil), jamais un texte d'interface.</summary>
public sealed record RelatedTarget(RelatedKind Kind, EntityId Entity, string Label);

/// <summary>
/// « Aller à l'élément lié » (spec P12 § 6, <c>window.goto.related</c>) : depuis un symbole, une borne, un bornier, un câble ou un élément
/// d'implantation, liste les autres vues du même objet — schéma (représentations du même équipement, symboles liés aux bornes, fils des
/// âmes) ↔ bornier (bornes dont un <see cref="SymbolLink"/> vise le symbole) ↔ implantation (<see cref="LayoutItem.Target"/> = composant,
/// symbole d'un équipement sans composant, ou bornier). Le contenu généré est ignoré. Fonction pure, sans transaction.
/// </summary>
public static class RelatedElements
{
    public static IReadOnlyList<RelatedTarget> Of(IEnumerable<Entity> entities, ISymbolCatalog catalog, EntityId source)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(catalog);
        var all = Snapshot.Index(entities).Values.Where(e => !GeneratedContent.IsGenerated(e)).ToDictionary(e => e.Id);
        if (!all.TryGetValue(source, out var src)) return Array.Empty<RelatedTarget>();
        var model = DeviceModel.Build(all.Values, catalog);
        var strips = TerminalNumbering.Strips(all);
        var items = all.Values.OfType<LayoutItem>().ToList();
        var result = new List<RelatedTarget>();
        var seen = new HashSet<EntityId> { source };

        var designation = new Dictionary<EntityId, string>();
        foreach (var (strip, terms) in strips)
            foreach (var t in terms)
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                    if (t.Levels[lv - 1]?.Symbol is { } link) designation.TryAdd(link.Symbol, TerminalNumbering.Designation(strip, t, lv));
        string SymbolLabel(SymbolInstance s) =>
            model.DeviceOf(s.Id)?.Tag is { Length: > 0 } t ? t
            : designation.TryGetValue(s.Id, out var d) ? d
            : s.Tag.Trim().Length > 0 ? s.Tag.Trim() : s.SymbolKey;
        void Add(RelatedKind k, Entity e, string label)
        {
            if (seen.Add(e.Id)) result.Add(new RelatedTarget(k, e.Id, label));
        }
        void Symbol(EntityId id)
        {
            if (all.GetValueOrDefault(id) is SymbolInstance s) Add(RelatedKind.Schematic, s, SymbolLabel(s));
        }
        IEnumerable<(TerminalStrip S, Terminal T, int Level)> Levels(Func<TerminalStrip, Terminal, bool> where) =>
            strips.SelectMany(x => x.Terminals.Where(t => where(x.Strip, t)).SelectMany(t => Enumerable.Range(1, t.Levels.Count).Select(lv => (x.Strip, t, lv))));
        void LayoutOf(IEnumerable<EntityId> targets)
        {
            var set = targets.ToHashSet();
            foreach (var i in items.Where(i => i.Target is { } t && set.Contains(t)))
                Add(RelatedKind.Layout, i, i.Target is { } t && all.GetValueOrDefault(t) is { } target ? TargetLabel(target) : i.Label);
        }
        string TargetLabel(Entity e) => e switch
        {
            Component c => c.Tag.Trim(),
            TerminalStrip s => s.Tag.Trim(),
            PlcDevice p => p.Tag.Trim(),
            SymbolInstance s => SymbolLabel(s),
            _ => "",
        };
        void StripSymbols(EntityId strip)
        {
            foreach (var (_, t, lv) in Levels((s, _) => s.Id == strip))
                if (t.Levels[lv - 1]?.Symbol is { } l) Symbol(l.Symbol);
        }

        switch (src)
        {
            case SymbolInstance s:
                var dev = model.DeviceOf(s.Id);
                foreach (var m in dev?.Members ?? Array.Empty<DeviceMember>()) Symbol(m.Symbol.Id);
                var linked = Levels((_, t) => t.Levels.Any(l => l?.Symbol?.Symbol == s.Id)).Where(x => x.T.Levels[x.Level - 1]?.Symbol?.Symbol == s.Id).ToList();
                foreach (var (strip, t, lv) in linked) Add(RelatedKind.Terminal, t, TerminalNumbering.Designation(strip, t, lv));
                var targets = new List<EntityId>();
                if (dev?.Component is { } comp) targets.Add(comp.Id);
                else if (dev != null) targets.AddRange(dev.Members.Select(m => m.Symbol.Id));
                else targets.Add(s.Id);
                targets.AddRange(linked.Select(x => x.S.Id));
                LayoutOf(targets);
                break;
            case Terminal t:
                foreach (var l in t.Levels) if (l?.Symbol is { } link) Symbol(link.Symbol);
                LayoutOf(new[] { t.StripId });
                break;
            case TerminalStrip st:
                StripSymbols(st.Id);
                LayoutOf(new[] { st.Id });
                break;
            case Cable c:
                foreach (var k in all.Values.OfType<CableCore>().Where(k => k.CableId == c.Id).OrderBy(k => k.Index).ThenBy(k => k.Id.Value))
                    if (k.Wire is { } wid && all.GetValueOrDefault(wid) is Wire w) Add(RelatedKind.Schematic, w, w.Number?.Trim() ?? "");
                LayoutOf(new[] { c.From, c.To }.Where(x => x != null).Select(x => x!.Value));
                break;
            case LayoutItem i when i.Target is { } target:
                switch (all.GetValueOrDefault(target))
                {
                    case Component comp2:
                        foreach (var sym in all.Values.OfType<SymbolInstance>().Where(x => x.ComponentId == comp2.Id)) Symbol(sym.Id);
                        break;
                    case SymbolInstance sym2:
                        foreach (var m in model.DeviceOf(sym2.Id)?.Members ?? Array.Empty<DeviceMember>()) Symbol(m.Symbol.Id);
                        Symbol(sym2.Id);
                        break;
                    case TerminalStrip st2:
                        StripSymbols(st2.Id);
                        break;
                }
                break;
        }
        return result.OrderBy(r => r.Kind).ThenBy(r => r.Label, StringComparer.Ordinal).ThenBy(r => r.Entity.Value).ToList().AsReadOnly();
    }
}
