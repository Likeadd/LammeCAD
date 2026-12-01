using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Layout;

/// <summary>Origine d'un encombrement : surcharge de l'élément, article, somme des bornes, ou inconnu (jamais de valeur par défaut).</summary>
public enum SizeSource { Override, Article, Computed, Unknown }

/// <summary>Encombrement résolu (mm, avant rotation). <see cref="Detail"/> : la raison d'un encombrement inconnu, ou la source.</summary>
public sealed record ResolvedSize(double Width, double Height, double Depth, SizeSource Source, string Detail)
{
    public bool IsKnown => Source != SizeSource.Unknown;
    public static ResolvedSize Unknown(string detail) => new(0, 0, 0, SizeSource.Unknown, detail);
}

/// <summary>
/// Résolution de l'encombrement d'un élément, par les mêmes entrées que la nomenclature (ADR-0010 § 3) : surcharge, sinon articles
/// du catalogue, sinon somme des bornes. Rien n'est recopié dans le projet ; une dimension absente est signalée (<see cref="SizeSource.Unknown"/>).
/// </summary>
public static class LayoutSizes
{
    public static ResolvedSize Resolve(LayoutItem item, LayoutContext ctx)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(ctx);
        if (item.Size is { } s)
        {
            if (!Positive(s.Width) || !Positive(s.Height) || !(Positive(s.Depth) || (item.Kind == LayoutItemKind.Zone && s.Depth == 0))) return ResolvedSize.Unknown("dimensions de l'élément invalides");
            return new ResolvedSize(s.Width, s.Height, s.Depth, SizeSource.Override, "dimensions saisies");
        }
        if (item.Target is not { } id) return ResolvedSize.Unknown("dimensions absentes");
        var key = (item.Kind, id);
        if (ctx.CachedSize(key) is { } cached) return cached;
        var r = ctx.Resolve(item);
        var size = !r.Info.Valid ? ResolvedSize.Unknown("cible absente ou de type invalide") : r.Class switch
        {
            TargetClass.Device or TargetClass.UnusedComponent or TargetClass.Plc => FromEntries(r.Entries, ctx, SizeSource.Article),
            TargetClass.Strip => FromStrip((TerminalStrip)r.Entity!, r.Entries, ctx),
            TargetClass.IoModule => ResolvedSize.Unknown("carte d'E/S sans article"),
            _ => ResolvedSize.Unknown("cible inconnue"),
        };
        ctx.CacheSize(key, size);
        return size;
    }

    /// <summary>Emprise (mm de face) : coin haut-gauche = <see cref="LayoutItem.Position"/> ; largeur et hauteur échangées en rotation 90/270. Vide si inconnu.</summary>
    public static Rect2 Footprint(LayoutItem item, ResolvedSize size)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(size);
        if (!size.IsKnown) return Rect2.Empty;
        bool swap = item.Rotation is Rotation90.R90 or Rotation90.R270;
        return new Rect2(item.Position.X, item.Position.Y, swap ? size.Height : size.Width, swap ? size.Width : size.Height);
    }

    private static bool Positive(double v) => double.IsFinite(v) && v > 0;

    /// <summary>Dimensions d'un article (nul si absent du catalogue ou sans dimension exploitable) ; message dans <paramref name="why"/>.</summary>
    private static Dimensions? SizeOf(IArticleCatalog catalog, string reference, out string why)
    {
        why = "";
        var a = catalog.Find(reference);
        if (a == null) { why = $"{reference} : article inconnu"; return null; }
        if (a.Size is not { } d || !Positive(d.Width) || !Positive(d.Height) || !Positive(d.Depth)) { why = $"{reference} : dimensions absentes"; return null; }
        return d;
    }

    /// <summary>L = Σ (Lᵢ × quantité arrondie à l'entier supérieur), H et P = maximum ; les accessoires d'article et les articles au mètre sont ignorés (aucun autre article : inconnu).</summary>
    private static ResolvedSize FromEntries(IReadOnlyList<ArticleRefEntry> entries, LayoutContext ctx, SizeSource source)
    {
        if (entries.Count == 0) return ResolvedSize.Unknown("aucun article");
        double w = 0, h = 0, p = 0;
        foreach (var x in entries)
        {
            // Article au mètre (câble, rail…) : sa longueur n'est pas un encombrement d'appareil, comme un accessoire d'article.
            if (ctx.Articles.Find(x.Reference)?.Unit == ArticleUnit.Meter) continue;
            if (SizeOf(ctx.Articles, x.Reference, out var why) is not { } d) return ResolvedSize.Unknown(why);
            w += d.Width * (double)Math.Ceiling(x.Quantity);
            h = Math.Max(h, d.Height);
            p = Math.Max(p, d.Depth);
        }
        if (w <= 0) return ResolvedSize.Unknown("aucun article à l'unité");
        return new ResolvedSize(w, h, p, source, "articles du catalogue");
    }

    /// <summary>L = Σ des L des articles des bornes (ordre de la numérotation) + L de l'article du bornier ; H et P = maximum.</summary>
    private static ResolvedSize FromStrip(TerminalStrip strip, IReadOnlyList<ArticleRefEntry> stripEntries, LayoutContext ctx)
    {
        var terminals = ctx.TerminalsOf(strip.Id);
        if (terminals.Count == 0) return ResolvedSize.Unknown("bornier sans borne");
        double w = 0, h = 0, p = 0;
        foreach (var t in terminals)
        {
            var entries = ArticleRefText.Parse(BomBuilder.TerminalArticleText(ctx.Report, t)).Entries;
            if (entries.Count == 0) return ResolvedSize.Unknown($"borne {t.Number.Trim()} sans article");
            var s = FromEntries(entries, ctx, SizeSource.Computed);
            if (!s.IsKnown) return ResolvedSize.Unknown($"borne {t.Number.Trim()} : {s.Detail}");
            w += s.Width; h = Math.Max(h, s.Height); p = Math.Max(p, s.Depth);
        }
        if (stripEntries.Count > 0)
        {
            var s = FromEntries(stripEntries, ctx, SizeSource.Computed);
            if (!s.IsKnown) return ResolvedSize.Unknown($"bornier : {s.Detail}");
            w += s.Width; h = Math.Max(h, s.Height); p = Math.Max(p, s.Depth);
        }
        return new ResolvedSize(w, h, p, SizeSource.Computed, "somme des bornes");
    }
}
