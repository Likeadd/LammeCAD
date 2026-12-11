using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Terminals;

/// <summary>Format des folios générés (mm) et hauteur de ligne.</summary>
public sealed record GeneratedFolioOptions(double Width = 420, double Height = 297, double RowHeight = 6)
{
    /// <summary>Lignes par page : ⌊(Height − 15 − 45) / RowHeight⌋, borné à [1, int.MaxValue] (hauteur extrême : pas de débordement).</summary>
    public int RowsPerPage => (int)Math.Clamp(Math.Floor((Height - FolioFrame.InnerMargin - 45) / RowHeight), 1, int.MaxValue);

    /// <summary>Nombre de pages pour <paramref name="lines"/> ≥ 1 lignes (sans débordement).</summary>
    internal int PagesFor(int lines) => ((lines - 1) / RowsPerPage) + 1;

    internal void Validate()
    {
        if (!(double.IsFinite(Width) && Width >= 100 && double.IsFinite(Height) && Height >= 100 && double.IsFinite(RowHeight) && RowHeight >= 2))
            throw new ArgumentException($"format de folio généré invalide : {Width} × {Height}, ligne {RowHeight}");
    }
}

/// <summary>
/// Plan de folios générés = diff avec l'existant (ADR-0006 § 11). Ordre d'application : <see cref="Removed"/> (contenu puis
/// folios), <see cref="Added"/> (folios puis contenu), <see cref="Updated"/>.
/// </summary>
public sealed record GeneratedFolioPlan(ValueList<Entity> Added, ValueList<Entity> Updated, ValueList<EntityId> Removed)
{
    public bool IsEmpty => Added.Count == 0 && Updated.Count == 0 && Removed.Count == 0;

    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var removed = Removed.ToHashSet();
        var updated = Updated.ToDictionary(e => e.Id);
        return entities.Where(e => !removed.Contains(e.Id)).Select(e => updated.GetValueOrDefault(e.Id) ?? e).Concat(Added).ToList();
    }
}

/// <summary>Construction de pages générées : identifiants dérivés de (propriétaire, page, case, partie), calque propriétaire.</summary>
internal sealed class PageBuilder
{
    private readonly EntityId _owner;
    private readonly string _layer;
    private readonly FolioKind _kind;
    private readonly GeneratedFolioOptions _o;

    public PageBuilder(EntityId owner, string layer, FolioKind kind, GeneratedFolioOptions o)
    {
        o.Validate();
        _owner = owner; _layer = layer; _kind = kind; _o = o;
    }

    public List<Folio> Folios { get; } = new();
    public List<FolioEntity> Content { get; } = new();
    public GeneratedFolioOptions Options => _o;
    public double X0 => FolioFrame.InnerMargin;
    public double UsableWidth => _o.Width - (2 * FolioFrame.InnerMargin);
    /// <summary>Ordonnée du haut de la ligne <paramref name="row"/> (0-based) d'une page.</summary>
    public double RowY(int row) => FolioFrame.InnerMargin + 30 + (row * _o.RowHeight);

    private Func<string, bool> _generatedTitle = _ => false;

    /// <summary>
    /// Reconnaît un titre produit par le générateur (toute version : repère, pagination) : seul un tel titre, ou un titre blanc,
    /// est réécrit à la régénération ; un titre saisi par l'utilisateur est conservé.
    /// </summary>
    public void TitlesLike(Func<string, bool> generated) => _generatedTitle = generated;

    public EntityId NewPage(string name, string title)
    {
        var id = DerivedId.Of(_owner, $"folio/{Folios.Count + 1}");
        Folios.Add(new Folio { Id = id, Name = name, Title = title, Kind = _kind, Width = _o.Width, Height = _o.Height });
        return id;
    }

    private EntityId Id(EntityId folio, string slot, string part) => DerivedId.Of(_owner, $"{folio}/{slot}/{part}");

    public void Text(EntityId folio, string slot, string part, double x, double y, string text, double height = 2.5, TextAnchor anchor = TextAnchor.MiddleLeft, double angle = 0,
        uint color = 0xFF000000)
    {
        if (string.IsNullOrEmpty(text)) return;
        Content.Add(new TextItem { Id = Id(folio, slot, part), FolioId = folio, Layer = _layer, Position = new Point2(x, y), Text = text, Height = height, Anchor = anchor, Angle = angle, Color = color });
    }

    public void Shape(EntityId folio, string slot, string part, ShapeKind kind, double radius, bool filled, params Point2[] pts) =>
        Content.Add(new GraphicShape { Id = Id(folio, slot, part), FolioId = folio, Layer = _layer, Kind = kind, Points = pts.ToValueList(), Radius = radius, Filled = filled });

    /// <summary>Forme avec trait imposé (couleur, épaisseur) : folios générés mis en forme par le thème du projet.</summary>
    public void Shape(EntityId folio, string slot, string part, ShapeKind kind, Stroke stroke, bool filled, params Point2[] pts) =>
        Content.Add(new GraphicShape { Id = Id(folio, slot, part), FolioId = folio, Layer = _layer, Kind = kind, Points = pts.ToValueList(), Stroke = stroke, Filled = filled });

    /// <summary>Symbole généré d'identifiant imposé (stable d'une régénération à l'autre, même s'il change de page : les liens vers lui restent valides).</summary>
    public SymbolInstance Symbol(EntityId id, EntityId folio, string symbolKey, double x, double y, string tag, ValueMap? attributes = null)
    {
        var s = new SymbolInstance { Id = id, FolioId = folio, Layer = _layer, SymbolKey = symbolKey, Position = new Point2(x, y), Tag = tag, Attributes = attributes ?? ValueMap.Empty };
        Content.Add(s);
        return s;
    }

    /// <summary>
    /// Diff avec l'existant. Folio généré = folio dont l'Id est un Id dérivé <c>folio/k</c> du propriétaire (marque explicite,
    /// indépendante du calque) ; seuls ceux-là et les entités du calque qu'ils portent sont gérés. Un folio existant ne reçoit
    /// que les champs du générateur (nom, type, format, titre s'il est généré) : numéro, révision, grille, titre saisi conservés.
    /// </summary>
    public GeneratedFolioPlan Diff(Dictionary<EntityId, Entity> all)
    {
        var wanted = Folios.Select(f => f.Id).ToHashSet();
        var folioList = all.Values.OfType<Folio>().ToList();
        // ponytail: balayage k = 1…(nombre de folios du projet) : une page générée isolée au-delà (pages précédentes supprimées à la main) n'est plus reconnue, donc conservée
        var generated = Enumerable.Range(1, folioList.Count).Select(k => DerivedId.Of(_owner, $"folio/{k}"))
            .Where(id => all.GetValueOrDefault(id) is Folio).ToHashSet();
        var existingGen = all.Values.OfType<FolioEntity>().Where(e => e.Layer == _layer && generated.Contains(e.FolioId)).ToDictionary(e => e.Id);
        int max = folioList.Select(f => f.Number).DefaultIfEmpty(0).Max();
        int rank = 0;
        var folios = Folios.Select(f => all.GetValueOrDefault(f.Id) is Folio ex
            ? ex with { Name = f.Name, Kind = f.Kind, Width = f.Width, Height = f.Height, Title = ex.Title.Trim().Length == 0 || _generatedTitle(ex.Title) ? f.Title : ex.Title }
            : f with { Number = max + ++rank }).ToList();

        var added = new List<Entity>();
        var updated = new List<Entity>();
        foreach (var e in folios.Cast<Entity>().Concat(Content))
        {
            var ex = all.GetValueOrDefault(e.Id);
            if (ex == null) added.Add(e);
            else if (!ex.Equals(e)) updated.Add(e);
        }
        var wantedContent = Content.Select(c => c.Id).ToHashSet();
        var removed = existingGen.Keys.Where(id => !wantedContent.Contains(id)).OrderBy(id => id.Value).ToList();
        var userContent = all.Values.OfType<FolioEntity>().Where(e => e.Layer != _layer).Select(e => e.FolioId).ToHashSet();
        removed.AddRange(generated.Where(f => !wanted.Contains(f) && !userContent.Contains(f)).OrderBy(f => f.Value));
        return new GeneratedFolioPlan(added.ToValueList(), updated.ToValueList(), removed.ToValueList());
    }
}
