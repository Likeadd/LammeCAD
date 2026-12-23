using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Automation;

/// <summary>
/// Report des données d'une référence sur l'équipement du schéma. Les contrôles et renvois existants lisent ces attributs : <c>rating</c> (section
/// de fil devant le calibre), <c>contacts</c> (contacts libres, contacts en surnombre). Une valeur saisie à la main n'est jamais écrasée :
/// seule une valeur vide, ou celle que la référence précédente avait écrite, est remplacée.
/// </summary>
public static class ReferenceData
{
    public const string Rating = "rating", Contacts = CrossReferenceEngine.CapacityAttribute, Setting = "setting.range", CoilVoltage = "coil.voltage";

    /// <summary>Attribut qui retient la dernière référence reportée.</summary>
    public const string Applied = "reference.applied";

    private static readonly string[] Keys = { Rating, Contacts, Setting, CoilVoltage };

    /// <summary>Fiche principale d'un équipement (hors accessoires et blocs de contacts, dont les contacts s'ajoutent) ; nulle si aucune n'est au catalogue.</summary>
    public static ReferenceProfile? Of(IReadOnlyList<ArticleRefEntry> entries, IArticleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(catalog);
        ReferenceProfile? main = null;
        var added = new ContactCapacity(0, 0, 0, 0);
        foreach (var e in entries)
        {
            if (catalog.Find(e.Reference) is not { } a) continue;
            var p = ReferenceProfiles.Read(a);
            if (p.Category == "auxcontact")
            {
                int n = (int)Math.Min(99, Math.Ceiling(e.Quantity));
                if (p.Contacts is { } c) added = new ContactCapacity(0, added.NormallyOpen + n * c.NormallyOpen, added.NormallyClosed + n * c.NormallyClosed, added.Changeover + n * c.Changeover);
            }
            else if (p.Category is not ("accessory" or "terminalacc" or "boxacc")) main ??= p;
        }
        return main?.Contacts is { } own
            ? main with { Contacts = new ContactCapacity(own.Power, own.NormallyOpen + added.NormallyOpen, own.NormallyClosed + added.NormallyClosed, own.Changeover + added.Changeover) }
            : main;
    }

    public static ReferenceProfile? Of(Device d, IArticleCatalog catalog) => Of(ChannelLinker.DeviceArticles(d), catalog);

    /// <summary>Porteur des données : le composant, sinon la bobine, sinon le symbole principal.</summary>
    public static Entity HolderOf(Device d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return d.Component ?? (Entity)(d.Coils.Count > 0 ? d.Coils[0].Symbol : d.Anchor.Symbol);
    }

    public static ValueMap AttributesOf(Entity holder) => holder switch
    {
        Component c => c.Attributes, SymbolInstance s => s.Attributes, _ => ValueMap.Empty,
    };

    /// <summary>Valeurs qu'une fiche écrit (clé → texte).</summary>
    public static IReadOnlyDictionary<string, string> Values(ReferenceProfile p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        if (p.Rating is { } r) d[Rating] = ReferenceProfiles.Format(r);
        if (p.Range is { } g) d[Setting] = $"{ReferenceProfiles.Format(g.Min)}…{ReferenceProfiles.Format(g.Max)} A";
        if (p.Coil is { } c) d[CoilVoltage] = (c.Max > c.Min ? $"{ReferenceProfiles.Format(c.Min)}…{ReferenceProfiles.Format(c.Max)} V" : ReferenceProfiles.Format(c.Min) + " V") + (c.Kind.Length > 0 ? " " + c.Kind : "");
        if (p.Contacts is { } k)
        {
            var terms = new[] { (k.Power, "P"), (k.NormallyOpen, "NO"), (k.NormallyClosed, "NC"), (k.Changeover, "CO") }.Where(t => t.Item1 > 0).Select(t => t.Item1 + t.Item2);
            if (string.Join("+", terms) is { Length: > 0 } text) d[Contacts] = text;
        }
        return d;
    }

    /// <summary>
    /// Attributs après report de <paramref name="now"/> ; égaux à <paramref name="current"/> si rien ne change. <paramref name="previous"/> : fiche
    /// reportée la dernière fois (ses valeurs encore intactes sont remplacées ou retirées).
    /// </summary>
    public static ValueMap Merge(ValueMap current, ReferenceProfile? now, ReferenceProfile? previous, string reference)
    {
        var after = current;
        var old = previous == null ? new Dictionary<string, string>() : Values(previous);
        var fresh = now == null ? new Dictionary<string, string>() : Values(now);
        foreach (var k in Keys)
        {
            var have = current.TryGetValue(k, out var v) ? v.Trim() : "";
            if (have.Length > 0 && !(old.TryGetValue(k, out var o) && o == have)) continue;   // saisie à la main
            after = fresh.TryGetValue(k, out var x) ? after.With(k, x) : after.Without(k);
        }
        if (fresh.Count == 0) return after.Without(Applied);
        return after.With(Applied, reference);
    }
}
