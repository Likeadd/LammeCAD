using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Occurrence d'un article dans le projet (avant regroupement). <see cref="Folio"/> : numéro (« » si non dessiné) ;
/// <see cref="Section"/>/<see cref="Location"/> : aspects IEC 81346 sans préfixe.
/// </summary>
public sealed record BomOccurrence(EntityId Source, string Tag, string Reference, decimal Quantity, bool Accessory,
    string Folio, string Location, string Section)
{
    public string Key => CatalogText.Key(Reference);
    /// <summary>Anomalie de l'occurrence (« » : aucune), p. ex. longueur de câble hors bornes ; la ligne est alors en erreur.</summary>
    public string Error { get; init; } = "";
}

public enum BomStatus { Ok, Unknown, Obsolete }

/// <summary>
/// Ligne de nomenclature = un article (clé). Prix et poids nuls si inconnus. <see cref="TotalPrice"/> = prix unitaire × quantité
/// arrondi au centime (2 décimales, demi loin de zéro) : c'est la valeur affichée, et le total est la somme exacte de ces valeurs.
/// <see cref="Error"/> non vide : quantité hors bornes (&gt; <see cref="BomBuilder.MaxLineQuantity"/>) ou occurrence en erreur ;
/// la quantité est alors saturée et le prix total nul (ligne non chiffrée).
/// </summary>
public sealed record BomLine(string Key, string Reference, Article? Article, decimal Quantity, ArticleUnit Unit, ValueList<string> Tags,
    ValueList<EntityId> Sources, BomStatus Status, decimal? UnitPrice, decimal? TotalPrice,
    ValueList<string> Folios, ValueList<string> Locations, ValueList<string> Sections)
{
    public string Error { get; init; } = "";
}

/// <summary>
/// Nomenclature : lignes triées par clé ordinale ; <see cref="Total"/> = somme exacte des prix totaux connus.
/// <see cref="Currency"/> = devise du catalogue utilisé (« » : non précisée).
/// </summary>
public sealed record Bom(ValueList<BomLine> Lines)
{
    public string Currency { get; init; } = "";
    public decimal Total => Lines.Sum(l => l.TotalPrice ?? 0);
    /// <summary>Lignes sans prix (article inconnu, prix absent ou ligne en erreur) : le total est alors incomplet.</summary>
    public int UnpricedLines => Lines.Count(l => l.TotalPrice == null);
}

/// <summary>Nomenclature générale (spec phase 6 § Nomenclature). Fonction pure, déterministe.</summary>
public static class BomBuilder
{
    /// <summary>Quantité maximale d'une ligne (pièces ou mètres) ; au-delà : ligne en erreur, jamais de débordement.</summary>
    public const decimal MaxLineQuantity = 1_000_000_000m;

    /// <summary>Longueur de câble maximale prise en compte (m) ; au-delà : occurrence en erreur.</summary>
    public const double MaxCableLength = 1e9;

    public static Bom Build(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog articles, Func<BomOccurrence, bool>? filter = null)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var ctx = new ReportContext(entities, symbols, articles, null, null);
        var occ = Occurrences(ctx);
        return Aggregate(filter == null ? occ : occ.Where(filter), articles);
    }

    public static IReadOnlyList<BomOccurrence> Occurrences(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        return Occurrences(new ReportContext(entities, symbols, articles, null, null)).AsReadOnly();
    }

    /// <summary>Texte de référence d'une borne : sa référence, sinon (repli) l'attribut article du premier symbole lié qui en porte un.</summary>
    internal static string? TerminalArticleText(ReportContext ctx, Terminal t) =>
        t.ArticleRef is { } r && r.Trim().Length > 0 ? r
        : t.Levels.Select(l => l?.Symbol is { } sl ? ctx.All.GetValueOrDefault(sl.Symbol) as SymbolInstance : null)
            .Select(s => s == null ? null : ProjectArticleRefs.Read(s)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>
    /// Règle unique de métrage (nomenclature ET liste d'implantation) : longueur en mètres arrondie au millimètre (arrondi bancaire, comme
    /// pour les câbles depuis P6) ; longueur non finie, ≤ 0 ou &gt; <see cref="MaxCableLength"/> → 0. La quantité d'une entrée = n × ce métrage.
    /// </summary>
    public static decimal MetreQuantity(double metres) =>
        double.IsFinite(metres) && metres > 0 && metres <= MaxCableLength ? Math.Round(StableDecimal.From(metres), 3) : 0m;

    /// <summary>Occurrences, triées par (Id de source, clé, accessoire, référence) : ordre indépendant de l'entrée.</summary>
    internal static List<BomOccurrence> Occurrences(ReportContext ctx)
    {
        var list = new List<BomOccurrence>();
        void Add(EntityId src, string tag, IEnumerable<ArticleRefEntry> entries, string folio, string location, string section, double? length = null, bool own = false)
        // length : longueur du câble (article au mètre : quantité = n × longueur arrondie au mm ; longueur non finie ou négative → 0 ;
        // > MaxCableLength → occurrence en erreur)
        {
            foreach (var x in entries)
            {
                var a = ctx.Articles.Find(x.Reference);
                string error = "";
                decimal q = x.Quantity;
                if (length is { } l && a?.Unit == ArticleUnit.Meter)
                {
                    var what = own ? "d'élément d'implantation" : "de câble";
                    if (l > MaxCableLength) error = $"longueur {what} hors bornes : {l.ToString("G", System.Globalization.CultureInfo.InvariantCulture)}";
                    else if (own && !(double.IsFinite(l) && l > 0)) error = $"longueur {what} non valide : {l.ToString("G", System.Globalization.CultureInfo.InvariantCulture)}";
                    q *= MetreQuantity(l);
                }
                list.Add(new BomOccurrence(src, tag.Trim(), x.Reference, q, false, folio, location, section) { Error = error });
                if (a == null) continue;
                foreach (var acc in a.Accessories)
                    list.Add(new BomOccurrence(src, tag.Trim(), acc.Reference.Trim(), x.Quantity * acc.Quantity, true, folio, location, section));
            }
        }
        static IReadOnlyList<ArticleRefEntry> Parse(string? t) => ArticleRefText.Parse(t).Entries;

        foreach (var d in ctx.Devices.Devices)
        {
            var anchor = d.Anchor.Symbol;
            var (sec, loc) = ctx.Aspects(d.Component?.Attributes, anchor.Attributes, d.Tag, anchor.FolioId);
            Add(d.Id, d.Tag, ChannelLinker.DeviceArticles(d), ctx.FolioNumber(anchor.FolioId), loc, sec);
        }
        foreach (var c in ctx.Devices.UnusedComponents)
        {
            var (sec, loc) = ctx.Aspects(c.Attributes, null, c.Tag, null);
            Add(c.Id, c.Tag, Parse(c.ArticleRef), "", loc, sec);
        }
        var terminalSymbols = ctx.All.Values.OfType<Terminal>().SelectMany(t => t.Levels).Where(l => l?.Symbol != null)
            .Select(l => l.Symbol!.Symbol).ToHashSet();
        // Borne : sa référence, sinon (repli) l'attribut article du premier symbole lié qui en porte un.
        SymbolInstance? Linked(TerminalLevel? l) => l?.Symbol is { } sl ? ctx.All.GetValueOrDefault(sl.Symbol) as SymbolInstance : null;
        string? TerminalRef(Terminal t) => TerminalArticleText(ctx, t);
        SymbolInstance? Drawn(Terminal t) => t.Levels.Select(Linked).FirstOrDefault(s => s != null);
        foreach (var s in ctx.All.Values.OfType<SymbolInstance>())
            if (ctx.Symbols.Find(s.SymbolKey) is { } def && !DeviceModel.IsDeviceRole(def.Role) && !terminalSymbols.Contains(s.Id))
            {
                var (sec, loc) = ctx.Aspects(null, s.Attributes, s.Tag, s.FolioId);
                Add(s.Id, s.Tag, Parse(ProjectArticleRefs.Read(s)), ctx.FolioNumber(s.FolioId), loc, sec);
            }
        foreach (var (strip, terms) in ctx.Strips)
        {
            Add(strip.Id, strip.Tag, Parse(ProjectArticleRefs.Read(strip)), "", strip.Location.Trim(), "");
            // accessoires automatiques (butées, flasques…) : une fois par bornier garni
            if (terms.Count > 0)
                foreach (var x in Parse(Projects.StripAccessories.Text(strip, ctx.Info)))
                    list.Add(new BomOccurrence(strip.Id, strip.Tag.Trim(), x.Reference, x.Quantity, true, "", strip.Location.Trim(), ""));
            foreach (var t in terms)
            {
                var drawn = Drawn(t);
                Add(t.Id, $"{strip.Tag.Trim()}:{t.Number.Trim()}", Parse(TerminalRef(t)), drawn == null ? "" : ctx.FolioNumber(drawn.FolioId), strip.Location.Trim(), "");
            }
        }
        // Bornes dont le bornier est absent (anomalie signalée par TerminalNumbering) : comptées quand même, repère « ?:n ».
        foreach (var t in ctx.All.Values.OfType<Terminal>().Where(t => ctx.All.GetValueOrDefault(t.StripId) is not TerminalStrip))
        {
            var drawn = Drawn(t);
            Add(t.Id, $"?:{t.Number.Trim()}", Parse(TerminalRef(t)), drawn == null ? "" : ctx.FolioNumber(drawn.FolioId), "", "");
        }
        foreach (var c in ctx.All.Values.OfType<Cable>())
        {
            var (sec, loc) = ctx.Aspects(c.Attributes, null, c.Tag, null);
            Add(c.Id, c.Tag, Parse(c.Reference), "", loc, sec, c.Length);
        }
        // Implantation (P8) : l'armoire et les éléments propres (rail, goulotte, accessoire) ; un élément ciblé ne produit rien (sa cible est déjà comptée).
        foreach (var enc in ctx.All.Values.OfType<Enclosure>())
        {
            var loc = LayoutText.NormalizeLocation(enc.Location);
            Add(enc.Id, loc.Length > 0 ? "+" + loc : "", Parse(enc.ArticleRef), "", loc, "");
        }
        foreach (var li in ctx.All.Values.OfType<LayoutItem>())
        {
            if (li.Target != null || li.Kind == LayoutItemKind.Zone) continue;   // une zone est un repère de dessin : aucune nomenclature
            var loc = ctx.All.GetValueOrDefault(li.EnclosureId) is Enclosure en ? LayoutText.NormalizeLocation(en.Location) : "";
            Add(li.Id, li.Label ?? "", Parse(li.ArticleRef), "", loc, "", (li.Size?.Width ?? 0) / 1000.0, own: true);
        }
        foreach (var p in ctx.All.Values.OfType<PlcDevice>())
        {
            var (sec, loc) = ctx.Aspects(p.Attributes, null, p.Tag, null);
            Add(p.Id, p.Tag, Parse(ProjectArticleRefs.Read(p)), "", loc, sec);
        }
        // Cartes d'E/S : leur référence commerciale (configurateur d'automate), repère « automate:carte », lieu de l'automate.
        foreach (var m in ctx.All.Values.OfType<IoModule>())
        {
            if (string.IsNullOrWhiteSpace(m.ArticleRef)) continue;
            var plc = ctx.All.GetValueOrDefault(m.PlcId) as PlcDevice;
            var (sec, loc) = plc == null ? ("", "") : ctx.Aspects(plc.Attributes, null, plc.Tag, null);
            var tag = (plc?.Tag.Trim() ?? "?") + ":" + (m.Tag.Trim().Length > 0 ? m.Tag.Trim() : $"R{m.Rack}S{m.Slot}");
            Add(m.Id, tag, Parse(m.ArticleRef), "", loc, sec);
        }
        list.Sort((a, b) =>
        {
            int c = a.Source.Value.CompareTo(b.Source.Value);
            if (c == 0) c = string.CompareOrdinal(a.Key, b.Key);
            if (c == 0) c = a.Accessory.CompareTo(b.Accessory);
            if (c == 0) c = string.CompareOrdinal(a.Reference, b.Reference);
            return c != 0 ? c : a.Quantity.CompareTo(b.Quantity);
        });
        return list;
    }

    /// <summary>
    /// Regroupe des occurrences par clé d'article. Prix total de ligne arrondi au centime (règle unique, voir <see cref="BomLine"/>) ;
    /// quantité &gt; <see cref="MaxLineQuantity"/> ou occurrence en erreur → ligne en erreur, non chiffrée.
    /// </summary>
    public static Bom Aggregate(IEnumerable<BomOccurrence> occurrences, IArticleCatalog articles)
    {
        ArgumentNullException.ThrowIfNull(articles);
        var lines = new List<BomLine>();
        foreach (var g in occurrences.GroupBy(o => o.Key, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var a = articles.Find(g.Key);
            // Somme saturée : aucune occurrence ne dépasse 1e6 × 1e9, l'addition ne peut donc pas déborder avant la saturation.
            decimal q = 0;
            foreach (var o in g) q = Math.Min(q + Math.Min(o.Quantity, MaxLineQuantity + 1), MaxLineQuantity + 1);
            var error = q > MaxLineQuantity ? $"quantité > {MaxLineQuantity}" : g.Select(o => o.Error).Where(e => e.Length > 0).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
            if (q > MaxLineQuantity) q = MaxLineQuantity;
            var status = a == null ? BomStatus.Unknown : a.Obsolete ? BomStatus.Obsolete : BomStatus.Ok;
            ValueList<string> Distinct(Func<BomOccurrence, string> f) =>
                g.Select(f).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).Order(NaturalOrder.Comparer).ToValueList();
            lines.Add(new BomLine(g.Key, a?.Reference ?? g.Select(o => o.Reference.Trim()).Min(StringComparer.Ordinal)!, a, q,
                a?.Unit ?? ArticleUnit.Piece, Distinct(o => o.Tag), g.Select(o => o.Source).Distinct().OrderBy(i => i.Value).ToValueList(),
                status, a?.Price, error.Length == 0 && a?.Price is { } p ? Math.Round(p * q, 2, MidpointRounding.AwayFromZero) : null,
                Distinct(o => o.Folio), Distinct(o => o.Location), Distinct(o => o.Section)) { Error = error });
        }
        return new Bom(lines.ToValueList()) { Currency = articles.Currency };
    }
}

public enum BomChangeKind { Added, Removed, Changed }

/// <summary>Écart d'une ligne entre deux nomenclatures (quantités 0 du côté absent, prix totaux nuls si inconnus).</summary>
public sealed record BomDiffLine(string Key, string Reference, BomChangeKind Kind, decimal OldQuantity, decimal NewQuantity,
    decimal? OldUnitPrice, decimal? NewUnitPrice, decimal? OldTotal, decimal? NewTotal, ValueList<string> TagsAdded, ValueList<string> TagsRemoved)
{
    public decimal DeltaQuantity => NewQuantity - OldQuantity;
    /// <summary>Variation de prix (côté inconnu compté 0).</summary>
    public decimal DeltaTotal => (NewTotal ?? 0) - (OldTotal ?? 0);
}

/// <summary>Écarts triés par clé ; <see cref="DeltaTotal"/> = total nouveau − total ancien (= Σ des écarts de lignes).</summary>
public sealed record BomDiff(ValueList<BomDiffLine> Lines, decimal OldTotal, decimal NewTotal)
{
    public decimal DeltaTotal => NewTotal - OldTotal;
    public bool IsEmpty => Lines.Count == 0;
}

public static class BomComparer
{
    /// <summary>
    /// Ligne modifiée : quantité, unité, prix unitaire, état, erreur ou repères différents. Lignes identiques omises.
    /// Devises renseignées et différentes → <see cref="ArgumentException"/> (aucune conversion).
    /// </summary>
    public static BomDiff Compare(Bom oldBom, Bom newBom)
    {
        ArgumentNullException.ThrowIfNull(oldBom);
        ArgumentNullException.ThrowIfNull(newBom);
        if (oldBom.Currency.Length > 0 && newBom.Currency.Length > 0 && !string.Equals(oldBom.Currency, newBom.Currency, StringComparison.Ordinal))
            throw new ArgumentException($"devises différentes : {oldBom.Currency} / {newBom.Currency}");
        var o = oldBom.Lines.ToDictionary(l => l.Key, StringComparer.Ordinal);
        var n = newBom.Lines.ToDictionary(l => l.Key, StringComparer.Ordinal);
        var lines = new List<BomDiffLine>();
        foreach (var key in o.Keys.Union(n.Keys).Order(StringComparer.Ordinal))
        {
            var a = o.GetValueOrDefault(key);
            var b = n.GetValueOrDefault(key);
            var kind = a == null ? BomChangeKind.Added : b == null ? BomChangeKind.Removed : BomChangeKind.Changed;
            var oldTags = a?.Tags ?? ValueList<string>.Empty;
            var newTags = b?.Tags ?? ValueList<string>.Empty;
            if (kind == BomChangeKind.Changed && a!.Quantity == b!.Quantity && a.Unit == b.Unit && a.UnitPrice == b.UnitPrice
                && a.Status == b.Status && a.Tags == b.Tags && a.Error == b.Error) continue;
            lines.Add(new BomDiffLine(key, (b ?? a)!.Reference, kind, a?.Quantity ?? 0, b?.Quantity ?? 0, a?.UnitPrice, b?.UnitPrice,
                a?.TotalPrice, b?.TotalPrice,
                newTags.Except(oldTags, StringComparer.Ordinal).Order(NaturalOrder.Comparer).ToValueList(),
                oldTags.Except(newTags, StringComparer.Ordinal).Order(NaturalOrder.Comparer).ToValueList()));
        }
        return new BomDiff(lines.ToValueList(), oldBom.Total, newBom.Total);
    }
}
