using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Layout;

/// <summary>Textes communs de l'implantation : localisations normalisées et nombres au format français.</summary>
internal static class LayoutText
{
    /// <summary>Localisation comparable : rognée, « + » de tête retiré (« +CAB1 » ≡ « CAB1 »). Jamais réécrite dans le modèle.</summary>
    public static string NormalizeLocation(string? s) => (s ?? "").Trim().TrimStart('+').Trim();

    /// <summary>Nombre à virgule, au plus <paramref name="decimals"/> décimales sans zéro final.</summary>
    public static string Num(double v, int decimals = 1) => Power.PowerBalance.F(v, decimals);

    /// <summary>Nombre à virgule avec exactement <paramref name="decimals"/> décimales.</summary>
    public static string Fixed(double v, int decimals) =>
        Math.Round(v, decimals, MidpointRounding.AwayFromZero).ToString("F" + decimals, CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Valeur de cote : au plus 1 décimale, virgule, milliers séparés par une espace (« 1 234 », « 12,5 »).</summary>
    public static string Dimension(double v)
    {
        var r = Math.Round(v, 1, MidpointRounding.AwayFromZero);
        var whole = Math.Truncate(Math.Abs(r));
        var frac = Math.Abs(r) - whole;
        var digits = whole.ToString("0", CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0) sb.Append(' ');
            sb.Append(digits[i]);
        }
        var f = Math.Round(frac * 10);
        return (r < 0 ? "-" : "") + sb + (f > 0 ? "," + f.ToString("0", CultureInfo.InvariantCulture) : "");
    }
}

/// <summary>Cible résolue d'un élément d'implantation : identité de l'équipement, repère, localisation et texte d'article lus sur la cible.</summary>
public enum LayoutTargetStatus { Valid, Missing, Invalid }

/// <summary>
/// Cible d'un élément. <see cref="DeviceId"/> = <c>Device.Id</c> (P4) pour un équipement, sinon l'Id de la cible ; nul si la cible est
/// absente ou d'un type qui ne convient pas. <see cref="Valid"/> = cible présente et du bon type.
/// </summary>
public sealed record LayoutTargetInfo(EntityId? DeviceId, string Tag, string Location, string ArticleText, bool Valid)
{
    public LayoutTargetStatus Status { get; init; } = Valid ? LayoutTargetStatus.Valid : LayoutTargetStatus.Missing;
}

/// <summary>Objet pouvant être placé en armoire (équipement, bornier ou automate) : sert à la liste « À placer » et aux non placés.</summary>
public sealed record LayoutPlaceable(EntityId DeviceId, EntityId Target, LayoutItemKind Kind, string Tag, string Location, string ArticleText);

internal enum TargetClass { None, Device, UnusedComponent, Strip, Plc, IoModule }

internal sealed record TargetResolution(LayoutTargetInfo Info, TargetClass Class, Entity? Entity, Device? Device, IReadOnlyList<ArticleRefEntry> Entries);

/// <summary>
/// Instantané indexé de l'implantation : entités d'implantation triées par Id, résolution des cibles (repère, localisation, article)
/// calculée une seule fois par cible. Immuable ; une modification du document ou du catalogue donne un nouveau contexte.
/// </summary>
public sealed class LayoutContext
{
    private readonly Dictionary<(LayoutItemKind, EntityId), TargetResolution> _targets = new();
    private readonly Dictionary<(LayoutItemKind, EntityId), ResolvedSize> _sizes = new();
    private readonly Dictionary<EntityId, Device> _deviceByComponent = new();
    private readonly Dictionary<EntityId, List<Terminal>> _terminals = new();
    private IReadOnlyList<LayoutPlaceable>? _placeables, _rawPlaceables;

    private LayoutContext(ReportContext report)
    {
        Report = report;
        Enclosures = report.All.Values.OfType<Enclosure>().OrderBy(e => e.Id.Value).ToList().AsReadOnly();
        Items = report.All.Values.OfType<LayoutItem>().OrderBy(e => e.Id.Value).ToList().AsReadOnly();
        Views = report.All.Values.OfType<LayoutView>().OrderBy(e => e.Id.Value).ToList().AsReadOnly();
        Dimensions = report.All.Values.OfType<LayoutDimension>().OrderBy(e => e.Id.Value).ToList().AsReadOnly();
    }

    /// <summary>Entité nulle ou Id en double → <see cref="ArgumentException"/>. Le contenu des folios générés est ignoré.</summary>
    public static LayoutContext Create(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog articles)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(articles);
        return FromReport(new ReportContext(entities, symbols, articles, null, null));
    }

    /// <summary>Contexte bâti sur un instantané de rapport existant (équipements déjà calculés : aucun recalcul, P9 vérificateur).</summary>
    internal static LayoutContext FromReport(ReportContext report)
    {
        var ctx = new LayoutContext(report);
        foreach (var d in ctx.Report.Devices.Devices)
            if (d.Component != null) ctx._deviceByComponent[d.Component.Id] = d;
        foreach (var (strip, terms) in ctx.Report.Strips) ctx._terminals[strip.Id] = terms;
        return ctx;
    }

    internal ReportContext Report { get; }
    public ISymbolCatalog Symbols => Report.Symbols;
    public IArticleCatalog Articles => Report.Articles;
    public IReadOnlyDictionary<EntityId, Entity> Entities => Report.All;
    public IReadOnlyList<Enclosure> Enclosures { get; }
    public IReadOnlyList<LayoutItem> Items { get; }
    public IReadOnlyList<LayoutView> Views { get; }
    public IReadOnlyList<LayoutDimension> Dimensions { get; }

    internal IReadOnlyList<Terminal> TerminalsOf(EntityId strip) => _terminals.TryGetValue(strip, out var t) ? t : Array.Empty<Terminal>();

    /// <summary>Cible d'un élément (repère, localisation et article lus sur la cible, jamais recopiés).</summary>
    public LayoutTargetInfo Target(LayoutItem item) => Resolve(item).Info;

    /// <summary>
    /// Équipement implicite (groupe de symboles sans <see cref="Component"/>) désigné par <paramref name="target"/> (Id d'un de ses symboles) ;
    /// nul si la cible est un composant, un bornier, un automate, absente, ou un équipement déjà porté par un composant. Son identité
    /// (<c>Device.Id</c> = plus petit Id de symbole) n'est pas stable : l'implantation lui crée un composant avant d'y faire référence.
    /// </summary>
    public Device? ImplicitDevice(EntityId target) =>
        Report.All.TryGetValue(target, out var e) && e is SymbolInstance s && Report.Devices.DeviceOf(s.Id) is { Component: null } d ? d : null;

    internal TargetResolution Resolve(LayoutItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Target is not { } id) return new TargetResolution(new LayoutTargetInfo(null, "", "", "", false), TargetClass.None, null, null, Array.Empty<ArticleRefEntry>());
        var key = (item.Kind, id);
        if (_targets.TryGetValue(key, out var r)) return r;
        return _targets[key] = Compute(item.Kind, id);
    }

    private static TargetResolution Bad(LayoutTargetStatus s) =>
        new(new LayoutTargetInfo(null, "", "", "", false) { Status = s }, TargetClass.None, null, null, Array.Empty<ArticleRefEntry>());

    private TargetResolution Compute(LayoutItemKind kind, EntityId id)
    {
        var all = Report.All;
        if (!all.TryGetValue(id, out var e)) return Bad(LayoutTargetStatus.Missing);
        switch (kind)
        {
            case LayoutItemKind.Device:
                if (e is Component c)
                {
                    if (_deviceByComponent.TryGetValue(c.Id, out var dc)) return OfDevice(dc);
                    var loc = Report.Aspects(c.Attributes, null, c.Tag, null).Location;
                    var entries = ArticleRefText.Parse(c.ArticleRef).Entries;
                    return new(new LayoutTargetInfo(c.Id, c.Tag.Trim(), loc, ArticleRefText.Display(entries), true), TargetClass.UnusedComponent, c, null, entries);
                }
                if (e is SymbolInstance s && Report.Devices.DeviceOf(s.Id) is { } ds) return OfDevice(ds);
                return Bad(LayoutTargetStatus.Invalid);
            case LayoutItemKind.TerminalStrip:
                if (e is not TerminalStrip ts) return Bad(LayoutTargetStatus.Invalid);
                var sEntries = ArticleRefText.Parse(ProjectArticleRefs.Read(ts)).Entries;
                return new(new LayoutTargetInfo(ts.Id, ts.Tag.Trim(), NormalizeLocation(ts.Location), ArticleRefText.Display(sEntries), true), TargetClass.Strip, ts, null, sEntries);
            case LayoutItemKind.Plc:
                if (e is PlcDevice p)
                {
                    var pEntries = ArticleRefText.Parse(ProjectArticleRefs.Read(p)).Entries;
                    var loc = Report.Aspects(p.Attributes, null, p.Tag, null).Location;
                    return new(new LayoutTargetInfo(p.Id, p.Tag.Trim(), loc, ArticleRefText.Display(pEntries), true), TargetClass.Plc, p, null, pEntries);
                }
                if (e is IoModule m)
                    return new(new LayoutTargetInfo(m.Id, m.Tag.Trim(), Report.Aspects(null, null, m.Tag, null).Location, "", true), TargetClass.IoModule, m, null, Array.Empty<ArticleRefEntry>());
                return Bad(LayoutTargetStatus.Invalid);
            default:
                return Bad(LayoutTargetStatus.Invalid);
        }
    }

    private static string NormalizeLocation(string? s) => LayoutText.NormalizeLocation(s);

    private TargetResolution OfDevice(Device d)
    {
        var anchor = d.Anchor.Symbol;
        var loc = Report.Aspects(d.Component?.Attributes, anchor.Attributes, d.Tag, anchor.FolioId).Location;
        var entries = ChannelLinker.DeviceArticles(d);
        return new(new LayoutTargetInfo(d.Id, d.Tag, loc, ArticleRefText.Display(entries), true), TargetClass.Device, d.Component ?? (Entity)anchor, d, entries);
    }

    internal ResolvedSize? CachedSize((LayoutItemKind, EntityId) key) => _sizes.TryGetValue(key, out var s) ? s : null;
    internal void CacheSize((LayoutItemKind, EntityId) key, ResolvedSize s) => _sizes[key] = s;

    /// <summary>Objets placables (équipements, composants sans symbole, borniers, automates), triés par repère naturel puis Id.</summary>
    public IReadOnlyList<LayoutPlaceable> Placeables => _placeables ??= Sorted(RawPlaceables);

    /// <summary>Objets placables dans un ordre quelconque (contrôles : l'ordre importe peu, le tri naturel est coûteux).</summary>
    internal IReadOnlyList<LayoutPlaceable> RawPlaceables => _rawPlaceables ??= BuildPlaceables();

    private List<LayoutPlaceable> BuildPlaceables()
    {
        var list = new List<LayoutPlaceable>();
        foreach (var d in Report.Devices.Devices)
        {
            var anchor = d.Anchor.Symbol;
            var loc = Report.Aspects(d.Component?.Attributes, anchor.Attributes, d.Tag, anchor.FolioId).Location;
            list.Add(new LayoutPlaceable(d.Id, d.Id, LayoutItemKind.Device, d.Tag, loc, ArticleRefText.Display(ChannelLinker.DeviceArticles(d))));
        }
        foreach (var c in Report.Devices.UnusedComponents)
        {
            var info = Compute(LayoutItemKind.Device, c.Id).Info;
            list.Add(new LayoutPlaceable(c.Id, c.Id, LayoutItemKind.Device, info.Tag, info.Location, info.ArticleText));
        }
        foreach (var (strip, _) in Report.Strips)
        {
            var info = Compute(LayoutItemKind.TerminalStrip, strip.Id).Info;
            list.Add(new LayoutPlaceable(strip.Id, strip.Id, LayoutItemKind.TerminalStrip, info.Tag, info.Location, info.ArticleText));
        }
        foreach (var p in Report.All.Values.OfType<PlcDevice>())
        {
            var info = Compute(LayoutItemKind.Plc, p.Id).Info;
            list.Add(new LayoutPlaceable(p.Id, p.Id, LayoutItemKind.Plc, info.Tag, info.Location, info.ArticleText));
        }
        return list;
    }

    private static IReadOnlyList<LayoutPlaceable> Sorted(IReadOnlyList<LayoutPlaceable> raw)
    {
        var list = raw.ToList();
        list.Sort((a, b) =>
        {
            int c = Reports.NaturalOrder.Compare(a.Tag, b.Tag);
            return c != 0 ? c : a.DeviceId.Value.CompareTo(b.DeviceId.Value);
        });
        return list.AsReadOnly();
    }
}
