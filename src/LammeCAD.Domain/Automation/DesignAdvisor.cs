using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Simulation;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Automation;

/// <summary>Genre de proposition, du plus important au moins important (ordre d'affichage).</summary>
public enum AdviceKind
{
    /// <summary>Bobine alimentée sous une autre tension que celle de sa référence.</summary>
    CoilVoltage,
    /// <summary>Plage du disjoncteur moteur qui ne contient pas le courant du moteur.</summary>
    BreakerRange,
    /// <summary>Contacteur trop petit pour le moteur.</summary>
    ContactorRating,
    /// <summary>Câble moteur plus petit que la section calculée.</summary>
    CableSection,
    /// <summary>Câble moteur assez gros pour le courant, mais trop long : chute de tension au-dessus de la limite.</summary>
    VoltageDrop,
    /// <summary>Disjoncteur ou contacteur de moteur sans référence : référence trouvée d'après le moteur.</summary>
    MotorReference,
    /// <summary>Moteur sans puissance : rien ne peut être dimensionné.</summary>
    MotorPower,
    /// <summary>Contacteur dont les contacts de puissance ne sont pas dessinés.</summary>
    PowerContacts,
    /// <summary>Bobine sans aucun contact dessiné.</summary>
    NoContact,
    /// <summary>Données de la référence (calibre, contacts, bobine) pas encore reportées sur l'équipement.</summary>
    ReferenceData,
    /// <summary>Équipement sans référence.</summary>
    ReferenceMissing,
}

/// <summary>
/// Proposition sur le schéma. <see cref="Subject"/> : symbole ou câble concerné ; <see cref="Args"/> : valeurs du message ;
/// <see cref="Reference"/> / <see cref="Section"/> / <see cref="SymbolKey"/> : ce que l'action écrira ou fera poser.
/// </summary>
public sealed record Advice(AdviceKind Kind, EntityId Subject, string Device, IReadOnlyList<string> Args, string? Reference = null, double? Section = null, string? SymbolKey = null)
{
    /// <summary>Vrai si l'action s'applique seule, sans geste ni choix de l'utilisateur.</summary>
    public bool IsAutomatic => Reference != null || Section != null || Kind == AdviceKind.ReferenceData;
}

/// <summary>
/// Propositions déduites du schéma et des références : remonte le circuit de chaque moteur et de chaque bobine par les potentiels calculés.
/// Fonction pure ; aucune proposition n'est appliquée ici. Aide au dessin, pas un contrôle de conformité.
/// // À VALIDER par un électricien/BE avant usage réel
/// </summary>
public static partial class DesignAdvisor
{
    /// <summary>Nombre maximal de propositions d'un même genre.</summary>
    public const int MaxPerKind = 100;

    /// <summary>Attributs lus pour le courant de plaque d'un moteur (A), puis pour sa puissance.</summary>
    public static readonly string[] CurrentKeys = { "current", "courant", "in" }, PowerKeys = { "power", "puissance" };

    /// <summary>Attributs lus pour la tension entre phases d'un moteur (V), écrits quand elle n'est pas de 400 V.</summary>
    public static readonly string[] VoltageKeys = { "voltage", "tension" };

    public static IReadOnlyList<Advice> Advise(IEnumerable<Entity> entities, ISymbolCatalog symbols, PotentialResult potentials, IArticleCatalog? catalog,
        EquipmentSelector? selector = null, double voltage = 400)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(potentials);
        var all = entities.Where(e => !GeneratedContent.IsGenerated(e)).ToList();
        var model = DeviceModel.Build(all, symbols);
        var articles = catalog ?? new InMemoryArticleCatalog();
        selector ??= new EquipmentSelector(articles.All);
        var ctx = new Circuit(model, symbols, potentials);
        var list = new List<Advice>();
        var sized = new HashSet<EntityId>();   // équipements déjà traités par leur moteur

        foreach (var d in model.Devices)
            foreach (var m in d.Members.Where(m => m.Role == SymbolRole.Motor))
                Motor(d, m, all, ctx, articles, selector, voltage, list, sized);

        foreach (var d in model.Devices)
        {
            var profile = ReferenceData.Of(d, articles);
            if (profile != null) Referenced(d, profile, ctx, articles, list);
            else if (!sized.Contains(d.Id) && ChannelLinker.DeviceArticles(d).Count == 0 && Hint(d) is { } hint)
                list.Add(new Advice(AdviceKind.ReferenceMissing, d.Anchor.Symbol.Id, d.Tag, new[] { hint }));
            if (d.Coils.Count == 0 || d.Tag.Length == 0) continue;
            if (Hint(d) == "contactor" && !d.Contacts.Any(c => c.Role == SymbolRole.PowerContact) && profile?.Contacts is not { Power: 0 }
                && d.Coils[0].Symbol.SymbolKey.StartsWith("iec.", StringComparison.Ordinal) && symbols.Find("iec.contact.power3p") != null)
                list.Add(new Advice(AdviceKind.PowerContacts, d.Coils[0].Symbol.Id, d.Tag, Array.Empty<string>(), SymbolKey: "iec.contact.power3p"));
            else if (d.Contacts.Count == 0)
                list.Add(new Advice(AdviceKind.NoContact, d.Coils[0].Symbol.Id, d.Tag, Array.Empty<string>()));
        }
        return list.GroupBy(a => a.Kind).OrderBy(g => g.Key)
            .SelectMany(g => g.OrderBy(a => a.Device, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Subject.Value).Take(MaxPerKind)).ToList();
    }

    private static string? Hint(Device d) =>
        d.Members.Where(m => m.Role is not SymbolRole.Motor).Select(m => EquipmentCategories.ForSymbol(m.Symbol.SymbolKey)?.CategoryId)
            .FirstOrDefault(c => c is not (null or "terminal" or "connector" or "cable" or "plc"));

    private static string? Attr(Device d, IEnumerable<string> keys)
    {
        foreach (var map in new[] { d.Component?.Attributes ?? ValueMap.Empty }.Concat(d.Members.Select(m => m.Symbol.Attributes)))
            foreach (var k in keys)
                if (map.TryGetValue(k, out var v) && v.Trim().Length > 0) return v.Trim();
        return null;
    }

    private static string N(double v) => ReferenceProfiles.Format(v);

    // ---------- équipement portant une référence ----------

    private static void Referenced(Device d, ReferenceProfile p, Circuit ctx, IArticleCatalog articles, List<Advice> list)
    {
        var holder = ReferenceData.HolderOf(d);
        var attrs = ReferenceData.AttributesOf(holder);
        if (ReferenceData.Merge(attrs, p, Previous(attrs, articles), ReferenceText(d)) != attrs)
            list.Add(new Advice(AdviceKind.ReferenceData, d.Anchor.Symbol.Id, d.Tag, new[] { p.Article.Reference, string.Join(", ", ReferenceData.Values(p).Values) }));
        if (p.Coil is { } coil && d.Coils.Count > 0 && ctx.CoilSupply(d.Coils[0]) is { } supply && !coil.Accepts(supply.Volts, supply.Kind))
            list.Add(new Advice(AdviceKind.CoilVoltage, d.Coils[0].Symbol.Id, d.Tag,
                new[] { p.Article.Reference, ReferenceData.Values(p)[ReferenceData.CoilVoltage], (N(supply.Volts) + " V " + supply.Kind).TrimEnd() }));
    }

    /// <summary>Références de l'équipement, forme canonique.</summary>
    public static string ReferenceText(Device d) => string.Join("; ", ChannelLinker.DeviceArticles(d).Select(e => e.Quantity == 1 ? e.Reference : ArticleRefText.Quantity(e.Quantity) + "*" + e.Reference));

    /// <summary>Fiche dont les données ont été reportées la dernière fois.</summary>
    public static ReferenceProfile? Previous(ValueMap attributes, IArticleCatalog articles) =>
        attributes.TryGetValue(ReferenceData.Applied, out var r) ? ReferenceData.Of(ArticleRefText.Parse(r).Entries, articles) : null;

    // ---------- départ d'un moteur ----------

    private static void Motor(Device d, DeviceMember m, IReadOnlyList<Entity> all, Circuit ctx, IArticleCatalog articles, EquipmentSelector selector, double voltage,
        List<Advice> list, HashSet<EntityId> sized)
    {
        // moteurs dont le courant de ligne ne se lit pas dans le tableau (monophasé, continu, deux vitesses, pas à pas) : non traités
        if (!ThreePhaseRx().IsMatch(m.Symbol.SymbolKey)) return;
        var (protections, contactors, crossedDrive) = ctx.Upstream(m);
        if (protections.Count == 0 && contactors.Count == 0) return;
        // une seule tension écrite ; « 230/400 V » dépend du couplage et n'est pas interprété
        if (SingleVoltsRx().Match(Attr(d, VoltageKeys) ?? "") is { Success: true } own) voltage = double.Parse(own.Groups[1].Value, CultureInfo.InvariantCulture);
        var amps = BreakerSelector.ParseAmps(Attr(d, CurrentKeys)) ?? (ReferenceProfiles.ParsePower(Attr(d, PowerKeys)) is { } kw ? MotorCurrents.At(kw, voltage) : null);
        if (amps is not { } current)
        {
            if (!crossedDrive) list.Add(new Advice(AdviceKind.MotorPower, m.Symbol.Id, d.Tag, Array.Empty<string>()));
            return;
        }
        double? protection = null;
        foreach (var b in protections.Where(b => b.Symbol.SymbolKey.Contains("breaker_motor", StringComparison.Ordinal)))
        {
            if (ctx.DeviceOf(b) is not { } dev) continue;
            var p = ReferenceData.Of(dev, articles);
            protection ??= p?.Range?.Max;
            if (p?.Range is { } range && !range.Contains(current))
            {
                sized.Add(dev.Id);
                var other = selector.Breaker(current, p.Article.Manufacturer);
                list.Add(new Advice(AdviceKind.BreakerRange, b.Symbol.Id, dev.Tag, new[] { p.Article.Reference, $"{N(range.Min)}…{N(range.Max)} A", N(current), d.Tag, other?.Article.Reference ?? "" }, other?.Article.Reference));
            }
            else if (p == null && ChannelLinker.DeviceArticles(dev).Count == 0 && selector.Breaker(current) is { } pick)
            {
                sized.Add(dev.Id);
                protection ??= pick.Range!.Max;
                list.Add(new Advice(AdviceKind.MotorReference, b.Symbol.Id, dev.Tag, new[] { pick.Article.Reference, N(current), d.Tag }, pick.Article.Reference));
            }
        }
        // moteur à 6 bornes : couplage étoile-triangle, le courant de chaque contacteur dépend de son rôle
        if (!m.Symbol.SymbolKey.Contains("6t", StringComparison.Ordinal))
            foreach (var c in contactors)
            {
                if (ctx.DeviceOf(c) is not { } dev || !sized.Add(dev.Id)) continue;
                var p = ReferenceData.Of(dev, articles);
                if (p == null && ChannelLinker.DeviceArticles(dev).Count > 0) continue;
                var known = p == null ? 0 : EquipmentSelector.Capacity(p);
                if (p != null && (known == 0 || known >= current - 1e-9)) continue;
                var supply = dev.Coils.Count > 0 ? ctx.CoilSupply(dev.Coils[0]) : null;
                // tension de commande : celle de la bobine remplacée, sinon celle du schéma ; inconnue = aucune référence proposée
                var volts = p?.Coil is { } pc && pc.Min == pc.Max ? (pc.Min, pc.Kind) : supply is { } s ? (s.Volts, s.Kind) : ((double, string)?)null;
                var pick = volts is { } v ? selector.Contactor(current, v.Item1, v.Item2, p?.Article.Manufacturer ?? "") : null;
                if (p != null)
                    list.Add(new Advice(AdviceKind.ContactorRating, c.Symbol.Id, dev.Tag, new[] { p.Article.Reference, N(known), N(current), d.Tag, pick?.Article.Reference ?? "" }, pick?.Article.Reference));
                else if (pick != null)
                    list.Add(new Advice(AdviceKind.MotorReference, c.Symbol.Id, dev.Tag, new[] { pick.Article.Reference, N(current), d.Tag }, pick.Article.Reference));
                else sized.Remove(dev.Id);
            }
        if (EquipmentSelector.Section(current, protection) is { } section)
            foreach (var cable in all.OfType<Cable>().Where(c => d.Component != null && (c.To == d.Component.Id || c.From == d.Component.Id) && c.CoreCount >= 3 && c.CrossSection > 0))
            {
                bool small = cable.CrossSection < section - 1e-9;
                var from = small ? section : cable.CrossSection;
                // longueur saisie : la section proposée tient aussi la chute de tension
                var drop = cable.Length > 0 && double.IsFinite(cable.Length) ? CableDrop.Motor(from, cable.Length, current, voltage) : null;
                if (small)
                    list.Add(new Advice(AdviceKind.CableSection, cable.Id, cable.Tag, drop?.Section > section
                        ? new[] { N(cable.CrossSection), N(drop.Section), d.Tag, N(protection ?? current), N(cable.Length) }
                        : new[] { N(cable.CrossSection), N(section), d.Tag, N(protection ?? current) }, Section: drop?.Section ?? section));
                else if (drop is { } x && (!x.Fits || x.Section > from))
                    list.Add(new Advice(AdviceKind.VoltageDrop, cable.Id, cable.Tag, new[] { N(from), N(cable.Length), d.Tag, N(Math.Round(x.Initial, 1)), N(x.Limit) }, Section: x.Fits ? x.Section : null));
            }
    }

    [GeneratedRegex(@"^iec\.(motor\.3ph|mach\.(gearmotor|motor_brake|motor_squirrel_6t))$", RegexOptions.CultureInvariant)]
    private static partial Regex ThreePhaseRx();
    [GeneratedRegex(@"^([1-9]\d{1,3})\s*V?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SingleVoltsRx();
    [GeneratedRegex(@"^[+-]?\s*(\d+(?:[.,]\d+)?)\s*V\s*(AC|DC|CA|CC|~|=)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex VoltsRx();

    /// <summary>Parcours du circuit dessiné, de broche en broche, par les potentiels et les pôles des appareils.</summary>
    private sealed class Circuit
    {
        private readonly DeviceModel _model;
        private readonly PotentialResult _pot;
        private readonly Dictionary<EntityId, DeviceMember> _members;

        public Circuit(DeviceModel model, ISymbolCatalog symbols, PotentialResult pot)
        {
            _model = model; _pot = pot;
            _members = model.Devices.SelectMany(d => d.Members).Where(m => m.Definition != null).GroupBy(m => m.Symbol.Id).ToDictionary(g => g.Key, g => g.First());
        }

        public Device? DeviceOf(DeviceMember m) => _model.DeviceOf(m.Symbol.Id);

        private static bool IsSupply(Potential p) => p.Names.Any(ControlSimulator.IsSupplyName);

        /// <summary>
        /// Protections et contacteurs entre un moteur et sa source. Le parcours s'arrête à un potentiel nommé comme une source et à la première
        /// protection (relais thermique excepté) : il n'entre pas dans les autres départs. Un variateur ou un démarreur l'arrête aussi.
        /// </summary>
        public (List<DeviceMember> Protections, List<DeviceMember> Contactors, bool Drive) Upstream(DeviceMember motor)
        {
            var protections = new List<DeviceMember>();
            var contactors = new List<DeviceMember>();
            bool drive = false;
            var seen = new HashSet<EntityId> { motor.Symbol.Id };
            var visited = new HashSet<NodeRef>();
            var queue = new Queue<Potential>(motor.Definition!.ConnectionPoints.Where(c => c.Type != PinType.Earth).Select(c => _pot.OfPin(motor.Symbol.Id, c.Id)).OfType<Potential>());
            while (queue.TryDequeue(out var p))
            {
                if (!visited.Add(p.Id) || IsSupply(p)) continue;
                foreach (var n in p.Members.Where(n => !n.IsWire))
                {
                    if (!_members.TryGetValue(n.Entity, out var m)) continue;
                    bool thermal = m.Symbol.SymbolKey.Contains("thermal", StringComparison.Ordinal);
                    if (m.Role == SymbolRole.Load) drive |= seen.Add(n.Entity);
                    if (m.Role is not (SymbolRole.Protection or SymbolRole.PowerContact)) continue;
                    if (seen.Add(n.Entity)) (m.Role == SymbolRole.Protection ? protections : contactors).Add(m);
                    if (m.Role == SymbolRole.Protection && !thermal) continue;
                    foreach (var (a, b) in ControlSimulator.Poles(m.Definition!))
                        if ((a == n.Pin ? b : b == n.Pin ? a : null) is { } other && _pot.OfPin(n.Entity, other) is { } next) queue.Enqueue(next);
                }
            }
            return (protections, contactors, drive);
        }

        /// <summary>Tension écrite dans les noms des potentiels qui alimentent une bobine (« 24V », « 230 V AC ») ; nulle si absente ou contradictoire.</summary>
        public (double Volts, string Kind)? CoilSupply(DeviceMember coil)
        {
            var found = new HashSet<(double, string)>();
            var visited = new HashSet<NodeRef>();
            var queue = new Queue<Potential>(coil.Definition!.ConnectionPoints.Select(c => _pot.OfPin(coil.Symbol.Id, c.Id)).OfType<Potential>());
            while (queue.TryDequeue(out var p))
            {
                if (!visited.Add(p.Id)) continue;
                if (p.Names.Count > 0)
                {
                    foreach (var name in p.Names)
                    {
                        var x = VoltsRx().Match(name.Trim());
                        if (x.Success && double.Parse(x.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) is > 0 and var v)
                            found.Add((v, x.Groups[2].Value.ToUpperInvariant() switch { "AC" or "CA" or "~" => "AC", "DC" or "CC" or "=" => "DC", _ => "" }));
                    }
                    if (IsSupply(p) || p.Names.Any(n => VoltsRx().IsMatch(n.Trim()))) continue;   // source ou retour atteint : ne pas traverser
                }
                foreach (var n in p.Members.Where(n => !n.IsWire))
                    if (_members.TryGetValue(n.Entity, out var m) && m.Role is not SymbolRole.PowerContact)
                        foreach (var path in ControlSimulator.Paths(m.Definition!))
                            if ((path.PinA == n.Pin ? path.PinB : path.PinB == n.Pin ? path.PinA : null) is { } other && _pot.OfPin(n.Entity, other) is { } next) queue.Enqueue(next);
            }
            return found.Count == 1 ? found.First() : null;
        }
    }
}
