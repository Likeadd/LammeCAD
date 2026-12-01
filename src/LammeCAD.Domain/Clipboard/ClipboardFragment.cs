using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Clipboard;

/// <summary>Contenu remappé d'un fragment, prêt à être ajouté au document cible (ADR-0016 § 5).</summary>
/// <param name="Items">Entités de folio (nouveaux Id, folio cible).</param>
/// <param name="Components">Nouveaux composants (un par composant copié).</param>
/// <param name="IdMap">Id d'origine → nouvel Id.</param>
public sealed record PastedContent(ValueList<FolioEntity> Items, ValueList<Component> Components, IReadOnlyDictionary<EntityId, EntityId> IdMap);

/// <summary>
/// Fragment de presse-papiers (spec P12 § 3.1, ADR-0016) : entités de folio copiées (formes, textes, symboles, fils, hors contenu
/// généré) et composants qu'elles référencent (données seules). Jamais copiés : folios, projet, objets logiques, potentiels.
/// </summary>
/// <param name="Version">Version du format (<see cref="CurrentVersion"/>).</param>
/// <param name="Items">Entités de folio, Id d'origine.</param>
/// <param name="Components">Composants référencés par les symboles copiés.</param>
/// <param name="Anchor">Coin bas-gauche de l'enveloppe, accroché à la grille source.</param>
/// <param name="SourceGridSpacing">Pas de grille du folio source (mm).</param>
/// <param name="SourceProject">Identifiant du <see cref="ProjectInfo"/> source (avertissement inter-projets seulement).</param>
public sealed record ClipboardFragment(int Version, ValueList<FolioEntity> Items, ValueList<Component> Components, Point2 Anchor, double SourceGridSpacing, string SourceProject)
{
    public const int CurrentVersion = 1;

    /// <summary>Jeton de la copie (enveloppe) : même jeton que la copie interne = la copie interne est utilisée.</summary>
    public Guid Token { get; init; }

    /// <summary>Entité copiable : forme, texte, symbole ou fil, hors calque généré <c>gen.*</c>.</summary>
    public static bool IsCopyable(Entity e) => e is GraphicShape or TextItem or SymbolInstance or Wire && !GeneratedContent.IsGenerated(e);

    /// <summary>
    /// Fragment de la sélection : entités copiables seulement (triées par ZOrder puis Id), composants référencés (par Id), ancre = coin
    /// bas-gauche (Y vers le bas : X minimal, Y maximal) de l'enveloppe, accroché à la grille <paramref name="gridSpacing"/>.
    /// </summary>
    public static ClipboardFragment Create(IEnumerable<Entity> selection, Func<EntityId, Component?> componentOf, ISymbolCatalog? catalog,
        double gridSpacing, string sourceProject, Guid token)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(componentOf);
        var items = selection.Where(e => e != null && IsCopyable(e)).Cast<FolioEntity>().DistinctBy(e => e.Id)
            .OrderBy(e => e.ZOrder).ThenBy(e => e.Id.Value).ToList();
        var comps = items.OfType<SymbolInstance>().Select(s => s.ComponentId).Where(c => c != null).Distinct()
            .Select(c => componentOf(c!.Value)).Where(c => c != null).Select(c => c!).OrderBy(c => c.Id.Value).ToValueList();
        var box = Rect2.Empty;
        foreach (var e in items) box = box.Union(EntityGeometry.Bounds(e, catalog));
        var anchor = box.IsEmpty ? Point2.Origin : Snap(new Point2(box.X, box.Bottom), gridSpacing);
        return new ClipboardFragment(CurrentVersion, items.ToValueList(), comps, anchor, gridSpacing, sourceProject ?? "") { Token = token };
    }

    /// <summary>Arrondi au pas de grille (pas non fini ou ≤ 0 : point inchangé).</summary>
    public static Point2 Snap(Point2 p, double spacing) =>
        !(double.IsFinite(spacing) && spacing > 0) ? p : new Point2(Math.Round(p.X / spacing) * spacing, Math.Round(p.Y / spacing) * spacing);

    /// <summary>
    /// Remappage pur (spec § 3.3) : nouveaux Id pour tout, folio cible, <c>ComponentId</c> vers le nouveau composant (nul si le composant
    /// n'est pas dans le fragment), <c>ZOrder</c> relatif conservé au-dessus du maximum du folio cible, calque conservé (vide → « 0 »),
    /// fils sans numéro ni verrou. Géométrie : miroir (axe vertical de l'ancre) si demandé, puis <paramref name="quarterTurns"/> quarts
    /// de tour horaires autour de l'ancre, puis translation <paramref name="offset"/>.
    /// </summary>
    public PastedContent Instantiate(IEnumerable<Entity> target, EntityId folioId, Vector2 offset, int quarterTurns, bool mirror, Func<EntityId> idFactory)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(idFactory);
        long zMax = target.OfType<FolioEntity>().Where(e => e.FolioId == folioId).Select(e => (long)e.ZOrder).DefaultIfEmpty(0).Max();
        long zMin = Items.Select(e => (long)e.ZOrder).DefaultIfEmpty(0).Min();
        var map = new Dictionary<EntityId, EntityId>();
        var compMap = new Dictionary<EntityId, EntityId>();
        var comps = new List<Component>(Components.Count);
        foreach (var c in Components)
        {
            var id = idFactory();
            map[c.Id] = compMap[c.Id] = id;
            comps.Add(c with { Id = id });
        }
        var items = new List<FolioEntity>(Items.Count);
        foreach (var e in Items)
        {
            var id = idFactory();
            map[e.Id] = id;
            long z = Math.Clamp(zMax + 1 + (e.ZOrder - zMin), int.MinValue, int.MaxValue);
            FolioEntity x = e with { Id = id, FolioId = folioId, ZOrder = (int)z, Layer = string.IsNullOrWhiteSpace(e.Layer) ? "0" : e.Layer };
            x = x switch
            {
                SymbolInstance s => s with { ComponentId = s.ComponentId is { } cid && compMap.TryGetValue(cid, out var nc) ? nc : null },
                Wire w => w with { Number = null, NumberLocked = false },
                _ => x,
            };
            Entity t = x;
            if (mirror) t = t.MirrorAcross(Anchor.X);
            t = t.RotateAround(Anchor, quarterTurns).Translate(offset);
            items.Add((FolioEntity)t);
        }
        return new PastedContent(items.ToValueList(), comps.ToValueList(), map);
    }

    /// <summary>
    /// Liens logiques que le collage ne reproduit pas (spec § 3.1) : niveaux de borne, extrémités et fil d'âme de câble, voies d'E/S du
    /// document <paramref name="target"/> qui visent un symbole ou un fil d'origine du fragment.
    /// </summary>
    public int CountLostLinks(IEnumerable<Entity> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var ids = Items.Select(i => i.Id).ToHashSet();
        int n = 0;
        bool Hit(SymbolLink? l) => l != null && ids.Contains(l.Symbol);
        foreach (var e in target)
        {
            switch (e)
            {
                case Terminal t: n += t.Levels.Count(l => l != null && Hit(l.Symbol)); break;
                case CableCore k: n += (Hit(k.From) ? 1 : 0) + (Hit(k.To) ? 1 : 0) + (k.Wire is { } w && ids.Contains(w) ? 1 : 0); break;
                case IoPoint p: n += Hit(p.Symbol) ? 1 : 0; break;
            }
        }
        return n;
    }

    /// <summary>Texte brut joint (<c>CF_UNICODETEXT</c>) : repères des composants et des symboles puis textes, une ligne chacun ; jamais relu.</summary>
    public string PlainText()
    {
        var lines = new List<string>();
        lines.AddRange(Components.Select(c => c.Tag.Trim()).Where(t => t.Length > 0));
        lines.AddRange(Items.OfType<SymbolInstance>().Where(s => s.ComponentId == null).Select(s => s.Tag.Trim()).Where(t => t.Length > 0));
        lines.AddRange(Items.OfType<TextItem>().Select(t => t.Text.ReplaceLineEndings(" ")));
        return string.Join(Environment.NewLine, lines.Distinct(StringComparer.Ordinal));
    }
}
