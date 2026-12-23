using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Automation;

/// <summary>
/// Automatismes guidés par la référence : report des données d'une référence sur l'équipement, propositions sur le schéma et leur application.
/// Chaque opération = une étape d'annulation ; elle rejoint la transaction ouverte s'il y en a une.
/// </summary>
public sealed class AutomationService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly Func<EquipmentSelector?>? _selector;

    /// <param name="doc">Document modifié.</param>
    /// <param name="symbols">Bibliothèque de symboles.</param>
    /// <param name="articles">Catalogue courant (nul : aucun).</param>
    /// <param name="selector">Matériel de départ-moteur déjà lu dans le catalogue ; à défaut relu à chaque demande.</param>
    public AutomationService(ProjectDocument doc, ISymbolCatalog symbols, Func<IArticleCatalog?> articles, Func<EquipmentSelector?>? selector = null)
    {
        _doc = doc; _symbols = symbols; _articles = articles; _selector = selector;
    }

    public EquipmentSelector Selector => _selector?.Invoke() ?? new EquipmentSelector(_articles()?.All ?? Enumerable.Empty<Article>());

    /// <summary>
    /// Reporte calibre, plage, tension de bobine et contacts des références sur les équipements. <paramref name="only"/> : symboles ou composants
    /// concernés (nul : tout le projet). Une valeur saisie à la main est conservée. Rend le nombre d'équipements modifiés.
    /// </summary>
    public int SyncReferences(IReadOnlyCollection<EntityId>? only = null)
    {
        if (_articles() is not { } catalog) return 0;
        var updates = new List<Entity>();
        foreach (var d in DeviceModel.Build(_doc.Entities.ToList(), _symbols).Devices)
        {
            if (only != null && !only.Contains(d.Id) && !d.Members.Any(m => only.Contains(m.Symbol.Id))) continue;
            var holder = ReferenceData.HolderOf(d);
            var before = ReferenceData.AttributesOf(holder);
            var now = ReferenceData.Of(d, catalog);
            // référence inconnue de ce catalogue : ce qui a déjà été reporté reste en place
            if (now == null && ChannelLinker.DeviceArticles(d).Count > 0) continue;
            var after = ReferenceData.Merge(before, now, DesignAdvisor.Previous(before, catalog), DesignAdvisor.ReferenceText(d));
            if (after == before) continue;
            updates.Add(holder is Component c ? c with { Attributes = after } : ((SymbolInstance)holder) with { Attributes = after });
        }
        if (updates.Count == 0) return 0;
        using var tx = _doc.Begin(Text.Get("auto.tx.sync"));
        foreach (var e in updates) tx.Update(e);
        tx.Commit();
        return updates.Count;
    }

    /// <summary>Propositions sur l'état actuel du schéma (potentiels recalculés ici : toujours à jour, même en cours de transaction).</summary>
    public IReadOnlyList<Advice> Proposals(double voltage = 400)
    {
        var potentials = new PotentialEngine(_symbols).Compute(_doc.All<FolioEntity>());
        return DesignAdvisor.Advise(_doc.Entities.ToList(), _symbols, potentials, _articles(), Selector, voltage);
    }

    /// <summary>Applique les propositions automatiques données ; rend le nombre appliqué. Une cible supprimée entre-temps est ignorée.</summary>
    public int Apply(IEnumerable<Advice> proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        var todo = proposals.Where(a => a.IsAutomatic).ToList();
        if (todo.Count == 0) return 0;
        int done = 0;
        var touched = new HashSet<EntityId>();
        using var tx = _doc.Begin(Text.Get("auto.tx.apply"));
        var model = DeviceModel.Build(_doc.Entities.ToList(), _symbols);
        foreach (var a in todo)
        {
            if (a.Section is { } section)
            {
                if (_doc.Get<Cable>(a.Subject) is not { } cable) continue;
                tx.Update(cable with { CrossSection = section });
                done++;
            }
            else if (_doc.Get<SymbolInstance>(a.Subject) is { } symbol && model.DeviceOf(symbol.Id) is { } device)
            {
                if (a.Reference != null && !SetReference(tx, device, a.Args, a.Reference)) continue;
                touched.Add(device.Id);
                done++;
            }
        }
        if (touched.Count > 0) SyncReferences(touched);
        if (done > 0) tx.Commit();
        return done;
    }

    /// <summary>
    /// Écrit la référence sur l'équipement. Un remplacement garde les accessoires et leurs quantités : seule l'entrée de l'ancienne référence change.
    /// </summary>
    private bool SetReference(Transaction tx, Device device, IReadOnlyList<string> args, string reference)
    {
        var entries = ChannelLinker.DeviceArticles(device);
        var text = entries.Count == 0 ? reference : string.Join("; ", entries.Select(e =>
        {
            var r = CatalogText.Key(e.Reference) == CatalogText.Key(args[0]) ? reference : e.Reference;
            return e.Quantity == 1 ? r : ArticleRefText.Quantity(e.Quantity) + "*" + r;
        }));
        // la référence est réécrite là où elle est portée aujourd'hui ; un équipement nu la reçoit sur son composant ou son symbole principal
        var holders = new[] { (Entity?)device.Component }.Concat(device.Members.Select(m => (Entity?)m.Symbol))
            .OfType<Entity>().Where(e => !string.IsNullOrWhiteSpace(ProjectArticleRefs.Read(e))).ToList();
        if (holders.Count > 1) return false;   // références réparties sur plusieurs symboles : choix laissé à l'utilisateur
        var holder = _doc.Get(holders.Count == 1 ? holders[0].Id : ReferenceData.HolderOf(device).Id);
        if (holder == null || ProjectArticleRefs.Write(holder, text) is not { } written) return false;
        tx.Update(written);
        return true;
    }

    /// <summary>
    /// Termine un départ-moteur qui vient d'être posé : puissance ou courant de plaque sur le moteur, références de démonstration absentes du
    /// catalogue retirées, disjoncteur dimensionné, données des références reportées. À appeler dans la transaction de pose.
    /// </summary>
    public void FinishFeeder(IReadOnlyCollection<EntityId> pasted, MotorFeederDesign? design)
    {
        ArgumentNullException.ThrowIfNull(pasted);
        using var tx = _doc.Begin(Text.Get("auto.tx.feeder"));
        var catalog = _articles();
        var set = pasted.ToHashSet();
        var devices = DeviceModel.Build(_doc.Entities.ToList(), _symbols).Devices.Where(d => d.Members.Any(m => set.Contains(m.Symbol.Id))).ToList();
        foreach (var d in devices)
        {
            if (d.Component is { } c && c.ArticleRef is { } r && (r.Length == 0 || IsUnknownDemo(r, catalog))) tx.Update(_doc.Get<Component>(c.Id)! with { ArticleRef = null });
            // le disjoncteur dimensionné, même quand la macro n'a pas de variable pour lui
            if (design?.Breaker is { } breaker && d.Component is { } qc && _doc.Get<Component>(qc.Id) is { } bare && string.IsNullOrWhiteSpace(bare.ArticleRef)
                && d.Members.Any(m => m.Symbol.SymbolKey.Contains("breaker_motor", StringComparison.Ordinal)))
                tx.Update(bare with { ArticleRef = breaker.Article.Reference });
            if (design == null || !d.Members.Any(m => m.Role == SymbolRole.Motor) || _doc.Get(ReferenceData.HolderOf(d).Id) is not { } holder) continue;
            // hors 400 V, la tension et le courant calculé sont écrits : les propositions les relisent
            WriteMotor(tx, holder, design.Request.Power, design.Request.NameplateCurrent ?? (design.Request.Voltage == 400 ? null : design.Current), design.Request.Voltage);
        }
        if (design?.Request.Length is { } length) WriteLength(tx, devices.Where(d => d.Members.Any(m => m.Role == SymbolRole.Motor)), length);
        // bornes de la macro : même règle pour leur référence de démonstration
        foreach (var t in _doc.All<Terminal>().Where(t => t.ArticleRef is { Length: > 0 } r && IsUnknownDemo(r, catalog) && t.Levels.Any(l => l.Symbol is { } s && set.Contains(s.Symbol))).ToList())
            tx.Update(t with { ArticleRef = null });
        if (design != null) SyncReferences(devices.Select(d => d.Anchor.Symbol.Id).ToHashSet());
        tx.Commit();
    }

    /// <summary>Termine un circuit terminal qui vient d'être posé : longueur du câble, données des références reportées.</summary>
    public void FinishCircuit(IReadOnlyCollection<EntityId> pasted, CircuitDesign design)
    {
        ArgumentNullException.ThrowIfNull(pasted);
        ArgumentNullException.ThrowIfNull(design);
        var set = pasted.ToHashSet();
        using var tx = _doc.Begin(Text.Get("auto.tx.feeder"));
        if (design.Request.Length is { } length) WriteLength(tx, DeviceModel.Build(_doc.Entities.ToList(), _symbols).Devices.Where(d => d.Members.Any(m => set.Contains(m.Symbol.Id))), length);
        SyncReferences(set);
        tx.Commit();
    }

    /// <summary>Longueur (m) des câbles qui arrivent à ces appareils.</summary>
    private void WriteLength(Transaction tx, IEnumerable<Device> devices, double length)
    {
        var ends = devices.Select(d => d.Component?.Id).OfType<EntityId>().ToHashSet();
        foreach (var c in _doc.All<Cable>().Where(c => c.To is { } to && ends.Contains(to)).ToList()) tx.Update(c with { Length = length });
    }

    /// <summary>Puissance (kW) et courant de plaque (A, facultatif) d'un moteur dessiné ; faux si le symbole n'existe plus.</summary>
    public bool SetMotor(EntityId symbol, double kilowatts, double? amps)
    {
        if (DeviceModel.Build(_doc.Entities.ToList(), _symbols).DeviceOf(symbol) is not { } device) return false;
        using var tx = _doc.Begin(Text.Get("auto.tx.apply"));
        WriteMotor(tx, ReferenceData.HolderOf(device), kilowatts, amps);
        tx.Commit();
        return true;
    }

    private static void WriteMotor(Transaction tx, Entity holder, double kilowatts, double? amps, double volts = 400)
    {
        var a = ReferenceData.AttributesOf(holder).With(DesignAdvisor.PowerKeys[0], ReferenceProfiles.Format(kilowatts) + " kW");
        if (amps is { } i) a = a.With(DesignAdvisor.CurrentKeys[0], ReferenceProfiles.Format(i) + " A");
        if (volts != 400) a = a.With(DesignAdvisor.VoltageKeys[0], ReferenceProfiles.Format(Math.Round(volts)) + " V");
        tx.Update(holder is Component c ? c with { Attributes = a } : ((SymbolInstance)holder) with { Attributes = a });
    }

    private static bool IsUnknownDemo(string reference, IArticleCatalog? catalog) =>
        reference.StartsWith("DEMO-", StringComparison.OrdinalIgnoreCase) && catalog?.Find(reference) == null;
}
