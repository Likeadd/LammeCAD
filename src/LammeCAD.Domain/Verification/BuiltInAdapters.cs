using System.Text;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Verification;

/// <summary>Une règle intégrée et ses prérequis (un adaptateur ne réexécute aucun contrôle : il convertit des anomalies existantes).</summary>
internal sealed record RuleSpec(RuleDescriptor Descriptor, bool NeedsPotentials = false, bool NeedsArticles = false);

/// <summary>Un moteur existant (ou une règle d'intégrité) et ses règles. <see cref="Run"/> reçoit l'ensemble des règles actives.</summary>
internal sealed record RuleGroup(string Name, IReadOnlyList<RuleSpec> Rules, Func<VerificationContext, ISet<string>, IEnumerable<Finding>> Run);

/// <summary>
/// Table de correspondance figée anomalie vers règle (spec phase 9 § 3.2). Identifiant = module + point + valeur en kebab-case.
/// Gravité par défaut : Error pour les anomalies listées, Info pour les remarques, Warning pour toutes les autres valeurs.
/// </summary>
internal static class BuiltInAdapters
{
    public const string Potential = "potential", Tag = "tag", Terminal = "terminal", Connector = "connector", Cable = "cable", Plc = "plc",
        Article = "article", Power = "power", Layout = "layout", Device = "device", Check = "check";

    // À VALIDER par un électricien/BE avant usage réel (gravités indicatives ; source : spec phase 9 § 3.2)
    private static readonly Dictionary<string, string[]> ErrorKinds = new()
    {
        [Potential] = new[] { nameof(IssueKind.ShortCircuit), nameof(IssueKind.WireNumberConflict), nameof(IssueKind.WireNumberDuplicate), nameof(IssueKind.UnknownSymbol) },
        [Tag] = new[] { nameof(TagIssueKind.DuplicateTag), nameof(TagIssueKind.MissingComponent), nameof(TagIssueKind.MultipleCoils), nameof(TagIssueKind.DuplicateFolioNumber), nameof(TagIssueKind.MissingFolio) },
        [Terminal] = new[]
        {
            nameof(TerminalIssueKind.MissingStrip), nameof(TerminalIssueKind.DuplicateStripTag), nameof(TerminalIssueKind.DuplicateNumber), nameof(TerminalIssueKind.InvalidBridge),
            nameof(TerminalIssueKind.MissingSymbol), nameof(TerminalIssueKind.ReservedTerminalWired), nameof(TerminalIssueKind.BridgeJoinsPotentials),
            nameof(TerminalIssueKind.InvalidJumper), nameof(TerminalIssueKind.JumperJoinsPotentials),
        },
        [Connector] = new[]
        {
            nameof(ConnectorIssueKind.MateMissing), nameof(ConnectorIssueKind.MateNotConnector), nameof(ConnectorIssueKind.MateAsymmetric), nameof(ConnectorIssueKind.DuplicatePin),
        },
        [Cable] = new[]
        {
            nameof(CableIssueKind.MissingCable), nameof(CableIssueKind.CoreAssignedTwice), nameof(CableIssueKind.CoreIndexDuplicate), nameof(CableIssueKind.CoreIndexOutOfRange),
            nameof(CableIssueKind.MissingWire), nameof(CableIssueKind.DuplicateCableTag), nameof(CableIssueKind.ProtectiveColorMisuse), nameof(CableIssueKind.ProtectiveCoreMissing),
        },
        [Plc] = new[]
        {
            nameof(PlcIssueKind.MissingPlc), nameof(PlcIssueKind.MissingModule), nameof(PlcIssueKind.DuplicatePlcTag), nameof(PlcIssueKind.DuplicateChannel),
            nameof(PlcIssueKind.ModuleOverlap), nameof(PlcIssueKind.DuplicateAddress), nameof(PlcIssueKind.TypeMismatch), nameof(PlcIssueKind.SymbolLinkedTwice),
        },
        [Article] = new[] { nameof(ArticleIssueKind.InvalidArticleRef), nameof(ArticleIssueKind.UnknownArticle) },
        [Power] = new[]
        {
            nameof(PowerIssueKind.MissingBoard), nameof(PowerIssueKind.InvalidBoard), nameof(PowerIssueKind.InvalidCircuit), nameof(PowerIssueKind.DuplicateBoardTag),
            nameof(PowerIssueKind.DuplicateCircuitTag), nameof(PowerIssueKind.SupplyCycle), nameof(PowerIssueKind.MissingSupplyCircuit), nameof(PowerIssueKind.MissingLoadRef),
        },
        [Layout] = new[]
        {
            nameof(LayoutIssueKind.MissingEnclosure), nameof(LayoutIssueKind.InvalidEnclosure), nameof(LayoutIssueKind.InvalidItem), nameof(LayoutIssueKind.MissingTarget),
            nameof(LayoutIssueKind.InvalidTarget), nameof(LayoutIssueKind.DuplicatePlacement), nameof(LayoutIssueKind.DuplicateEnclosureLocation), nameof(LayoutIssueKind.MissingRail),
        },
    };

    private static readonly Dictionary<string, string[]> InfoKinds = new()
    {
        [Terminal] = new[] { nameof(TerminalIssueKind.Unnumbered) },
        [Connector] = new[] { nameof(ConnectorIssueKind.PinCountMismatch) },
        [Cable] = new[] { nameof(CableIssueKind.CoresMissing), "MissingLength" },
        [Plc] = new[] { nameof(PlcIssueKind.Unassigned), nameof(PlcIssueKind.Unaddressed), "NoComment" },
        [Power] = new[] { nameof(PowerIssueKind.ProvisionalCurrent) },
        [Layout] = new[] { nameof(LayoutIssueKind.Unplaced), nameof(LayoutIssueKind.UnknownSize) },
        // en début d'étude presque tous les équipements n'ont pas d'article : information, pas erreur (décision utilisateur)
        [Device] = new[] { "NoArticle" },
    };

    /// <summary>Anomalies relayées sous potential.* : leurs doublons tag.wire-number-* ne sont pas exposés.</summary>
    private static readonly HashSet<string> HiddenTagKinds = new() { nameof(TagIssueKind.WireNumberConflict), nameof(TagIssueKind.WireNumberDuplicate) };

    /// <summary>
    /// Masquées : doublons tag.wire-number-* ; layout.duct-fill-exceeded (le taux de remplissage des goulottes exige les listes de raccordement,
    /// il est donné par <c>layout.check</c> et la vue d'implantation, pas par ce contrôle de projet).
    /// </summary>
    public static bool IsHidden(string module, string kindName) =>
        (module == Tag && HiddenTagKinds.Contains(kindName)) || (module == Layout && kindName is nameof(LayoutIssueKind.DuctFillExceeded) or nameof(LayoutIssueKind.DuctWireOrphan));

    /// <summary>Anomalie de borne réservée raccordée : évaluée par la règle d'intégrité terminal.reserved-terminal-wired (potentiels), pas par le contrôle de numérotation.</summary>
    private static bool IsOwnedByIntegrity(string module, string kindName) => module == Terminal && kindName == nameof(TerminalIssueKind.ReservedTerminalWired);

    public static string Kebab(string name)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('-');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    public static string RuleId(string module, string kindName) => $"{module}.{Kebab(kindName)}";

    /// <summary>Gravité par défaut d'une valeur d'énumération d'un module.</summary>
    public static Severity DefaultSeverity(string module, string kindName) =>
        ErrorKinds.GetValueOrDefault(module)?.Contains(kindName) == true ? Severity.Error
        : InfoKinds.GetValueOrDefault(module)?.Contains(kindName) == true ? Severity.Info
        : Severity.Warning;

    /// <summary>Titre français d'une règle d'adaptateur (Message des constats).</summary>
    private static readonly Dictionary<string, string> Titles = new()
    {
        ["potential.unconnected-pin"] = "Broche non raccordée",
        ["potential.floating-wire"] = "Fil flottant (sans broche)",
        ["potential.short-circuit"] = "Court-circuit entre potentiels nommés",
        ["potential.off-page-unmatched"] = "Renvoi de folio sans correspondant",
        ["potential.wire-number-conflict"] = "Numéros de fil en conflit sur un potentiel",
        ["potential.wire-number-duplicate"] = "Numéro de fil porté par plusieurs potentiels",
        ["potential.unknown-symbol"] = "Symbole absent de la bibliothèque",
        ["potential.invalid-geometry"] = "Géométrie invalide",
        ["tag.duplicate-tag"] = "Repère d'équipement en double",
        ["tag.multiple-coils"] = "Plusieurs bobines dans un équipement",
        ["tag.orphan-contact"] = "Contact sans bobine",
        ["tag.missing-component"] = "Composant référencé absent",
        ["tag.contact-over-capacity"] = "Contacts au-delà de la capacité de la bobine",
        ["tag.invalid-contact-capacity"] = "Capacité de contacts illisible",
        ["tag.missing-folio"] = "Symbole sur un folio absent",
        ["tag.duplicate-folio-number"] = "Numéro de folio en double",
        ["terminal.missing-strip"] = "Borne sans bornier",
        ["terminal.duplicate-strip-tag"] = "Repère de bornier en double",
        ["terminal.duplicate-number"] = "Numéro de borne en double",
        ["terminal.unnumbered"] = "Borne non numérotée",
        ["terminal.invalid-bridge"] = "Pont de bornes invalide",
        ["terminal.missing-symbol"] = "Symbole de borne absent",
        ["terminal.wrong-symbol-role"] = "Symbole de borne de mauvais rôle",
        ["terminal.symbol-linked-twice"] = "Symbole de borne lié deux fois",
        ["terminal.reserved-terminal-wired"] = "Borne de réserve raccordée",
        ["terminal.bridge-joins-potentials"] = "Pont reliant des potentiels différents",
        ["terminal.duplicate-level-name"] = "Nom de niveau de borne en double",
        ["terminal.core-end-open"] = "Extrémité d'âme non raccordée",
        ["terminal.invalid-jumper"] = "Cavalier de bornes invalide",
        ["terminal.jumper-joins-potentials"] = "Cavalier reliant des potentiels différents",
        ["terminal.unmanaged-terminal-symbol"] = "Symbole de borne désigné par aucune borne",
        ["terminal.protective-terminal-mismatch"] = "Borne de protection incohérente avec le potentiel PE",
        ["terminal.symbol-tag-mismatch"] = "Repère de symbole de borne différent du bornier",
        ["terminal.too-many-wires"] = "Trop de fils sur un côté de borne",
        ["cable.missing-cable"] = "Âme sans câble",
        ["cable.core-unassigned"] = "Âme non affectée",
        ["cable.core-assigned-twice"] = "Fil affecté à plusieurs âmes",
        ["cable.core-index-duplicate"] = "Numéro d'âme en double",
        ["cable.core-index-out-of-range"] = "Numéro d'âme hors du câble",
        ["cable.missing-wire"] = "Fil d'âme absent",
        ["cable.section-mismatch"] = "Sections incohérentes",
        ["cable.cable-without-ends"] = "Câble sans origine ou destination",
        ["cable.invalid-color"] = "Couleur d'âme invalide",
        ["cable.protective-color-misuse"] = "Âme vert-jaune hors potentiel PE",
        ["cable.protective-core-missing"] = "Conducteur de protection manquant",
        ["cable.duplicate-cable-tag"] = "Repère de câble en double",
        ["cable.cores-missing"] = "Âmes déclarées non créées",
        ["cable.core-end-strip-mismatch"] = "Extrémité d'âme sur un autre bornier que celui du câble",
        ["cable.wire-color-mismatch"] = "Couleur de fil différente de celle de l'âme",
        ["cable.missing-length"] = "Câble sans longueur",
        ["potential.voltage-conflict"] = "Tensions différentes réunies sur un potentiel",
        ["plc.missing-plc"] = "Carte sans automate",
        ["plc.missing-module"] = "Voie sans carte",
        ["plc.duplicate-plc-tag"] = "Repère d'automate en double",
        ["plc.invalid-address-format"] = "Format d'adresse invalide",
        ["plc.duplicate-channel"] = "Voie en double",
        ["plc.channel-out-of-range"] = "Canal hors capacité de la carte",
        ["plc.module-overlap"] = "Cartes aux plages d'adresses recouvrantes",
        ["plc.duplicate-address"] = "Adresse d'E/S en double",
        ["plc.unaddressed"] = "Voie sans adresse",
        ["plc.unassigned"] = "Voie non affectée",
        ["plc.missing-symbol"] = "Symbole de voie absent",
        ["plc.wrong-symbol-role"] = "Symbole de voie de mauvais rôle",
        ["plc.type-mismatch"] = "Type de voie incompatible avec le symbole",
        ["plc.symbol-linked-twice"] = "Symbole lié à plusieurs voies",
        ["plc.unlinked-plc-symbol"] = "Symbole d'automate sans voie",
        ["plc.no-comment"] = "Voie affectée sans commentaire",
        ["article.invalid-article-ref"] = "Référence d'article mal formée",
        ["article.unknown-article"] = "Article absent du catalogue",
        ["article.obsolete-article"] = "Article obsolète",
        ["article.unknown-accessory"] = "Accessoire absent du catalogue",
        ["article.replacement-unknown"] = "Remplacement absent du catalogue",
        ["article.replacement-cycle"] = "Cycle de remplacements",
        ["article.replacement-missing"] = "Article obsolète sans remplacement",
        ["article.symbol-without-channel"] = "Symbole sans canal libre dans l'article",
        ["article.article-conflict"] = "Quantités d'article contradictoires",
        ["article.quantity-out-of-range"] = "Quantité d'article invalide",
        ["article.pin-mismatch"] = "Repères de broches différents de l'article",
        ["power.missing-board"] = "Tableau absent",
        ["power.invalid-board"] = "Tableau invalide",
        ["power.invalid-circuit"] = "Circuit invalide",
        ["power.duplicate-board-tag"] = "Repère de tableau en double",
        ["power.duplicate-circuit-tag"] = "Repère de circuit en double",
        ["power.missing-supply-circuit"] = "Départ d'alimentation absent",
        ["power.supply-cycle"] = "Boucle d'alimentation",
        ["power.missing-load-ref"] = "Récepteur référencé absent",
        ["power.feeder-load-ignored"] = "Charge de départ ignorée",
        ["power.phase-mismatch"] = "Phases incohérentes",
        ["power.phase-unassigned"] = "Phase non affectée",
        ["power.circuit-overload"] = "Circuit chargé au-delà de son calibre (indicatif)",
        ["power.board-overload"] = "Tableau chargé au-delà de son courant assigné (indicatif)",
        ["power.phase-imbalance"] = "Déséquilibre de phases (indicatif)",
        ["power.provisional-current"] = "Courant majorant (phases non affectées)",
        ["power.supply-mismatch"] = "Alimentation de tableau incohérente",
        ["power.voltage-mismatch"] = "Tensions de tableau incohérentes",
        ["layout.missing-enclosure"] = "Armoire absente",
        ["layout.invalid-enclosure"] = "Armoire invalide",
        ["layout.invalid-item"] = "Élément d'implantation invalide",
        ["layout.missing-target"] = "Élément d'implantation sans cible",
        ["layout.invalid-target"] = "Cible d'implantation de mauvais type",
        ["layout.unknown-size"] = "Dimensions d'élément inconnues",
        ["layout.outside-face"] = "Élément hors de la face",
        ["layout.overlap"] = "Éléments qui se chevauchent",
        ["layout.door-overlap"] = "Portes qui se chevauchent",
        ["layout.handle-misaligned"] = "Poignée non alignée sur le sectionneur",
        ["layout.gap-violation"] = "Espacement minimal non respecté (indicatif)",
        ["layout.edge-margin-violation"] = "Marge de bord non respectée (indicatif)",
        ["layout.depth-exceeded"] = "Profondeur d'armoire dépassée",
        ["layout.missing-rail"] = "Rail référencé absent",
        ["layout.not-on-rail"] = "Élément hors du rail",
        ["layout.duplicate-placement"] = "Équipement placé plusieurs fois",
        ["layout.location-conflict"] = "Localisation incohérente avec l'armoire",
        ["layout.duplicate-enclosure-location"] = "Localisation d'armoire en double",
        ["layout.duplicate-tag"] = "Repère en double dans l'implantation",
        ["layout.unplaced"] = "Équipement non placé",
        ["layout.missing-board"] = "Tableau de l'implantation absent",
        ["connector.mate-missing"] = "Connecteur apparié absent",
        ["connector.mate-not-connector"] = "Appariement avec un objet qui n'est pas un connecteur",
        ["connector.mate-asymmetric"] = "Appariement de connecteurs non réciproque",
        ["connector.same-gender"] = "Connecteurs appariés de même genre",
        ["connector.pin-without-counterpart"] = "Broche de connecteur sans homologue",
        ["connector.pin-count-mismatch"] = "Connecteurs appariés de nombres de broches différents",
        ["connector.mated-pin-potential-mismatch"] = "Broches appariées raccordées à des numéros de fil différents",
        ["connector.unnamed-pin"] = "Broche de connecteur sans nom",
        ["connector.duplicate-pin"] = "Nom de broche de connecteur en double",
        ["terminal.unwired"] = "Borne non raccordée",
        ["cable.no-cores"] = "Câble sans âme",
        ["cable.wire-protective-color"] = "Fil vert-jaune hors potentiel PE",
        ["device.no-article"] = "Équipement sans article",
        ["tag.duplicate-across-kinds"] = "Même repère sur des objets de familles différentes",
        ["check.invalid-setting"] = "Réglage de vérification illisible ou inconnu",
    };

    public static string TitleOf(string ruleId) => Titles.GetValueOrDefault(ruleId) ?? SafetyRules.Titles.GetValueOrDefault(ruleId) ?? ruleId;

    public static RuleSpec Spec(string module, string kindName, Severity? severity = null, bool needsPotentials = false, bool needsArticles = false)
    {
        var id = RuleId(module, kindName);
        return new RuleSpec(new RuleDescriptor(id, module, severity ?? DefaultSeverity(module, kindName), RuleOrigin.BuiltIn, TitleOf(id)), needsPotentials, needsArticles);
    }

    private static List<RuleSpec> Specs<TEnum>(string module, Func<TEnum, bool>? needsPotentials = null, bool needsArticles = false) where TEnum : struct, Enum =>
        Enum.GetValues<TEnum>().Where(k => !IsHidden(module, k.ToString()) && !IsOwnedByIntegrity(module, k.ToString()))
            .Select(k => Spec(module, k.ToString(), null, needsPotentials?.Invoke(k) ?? false, needsArticles)).ToList();

    public static Finding Make(VerificationContext ctx, string module, string kindName, EntityId? subject, string detail,
        IEnumerable<EntityId>? related = null, EntityId? folio = null, Severity? severity = null)
    {
        var id = RuleId(module, kindName);
        var rel = (related ?? Array.Empty<EntityId>()).Where(r => r != subject).Distinct().OrderBy(r => r.Value).ToValueList();
        return new Finding(id, severity ?? DefaultSeverity(module, kindName), module, subject, rel, folio ?? ctx.FolioOf(subject), TitleOf(id), detail ?? "");
    }

    private static readonly Lazy<IReadOnlyList<RuleGroup>> GroupsLazy = new(Build);

    /// <summary>Adaptateurs puis règles d'intégrité, dans l'ordre d'évaluation.</summary>
    public static IReadOnlyList<RuleGroup> Groups => GroupsLazy.Value;

    private static IReadOnlyList<RuleGroup> Build()
    {
        var groups = new List<RuleGroup>
        {
            new("potential", Specs<IssueKind>(Potential, _ => true), (ctx, active) =>
                ctx.Potentials!.Issues.Where(i => !ctx.Report.GeneratedIds.Contains(i.Subject.Entity))
                    .Select(i => Make(ctx, Potential, i.Kind.ToString(), i.Subject.Entity, i.Detail, null,
                        ctx.FolioOf(i.Subject.Entity) ?? (ctx.Report.Folios.ContainsKey(i.FolioId) ? i.FolioId : null)))),

            new("tag", Specs<TagIssueKind>(Tag), (ctx, active) =>
                ctx.Report.CrossRefs.Issues.Where(i => !IsHidden(Tag, i.Kind.ToString()))
                    .Select(i => Make(ctx, Tag, i.Kind.ToString(), i.Subject, i.Detail))),

            new("terminal", Specs<TerminalIssueKind>(Terminal), (ctx, active) =>
                TerminalNumbering.Check(ctx.Report.All.Values).Select(i => Make(ctx, Terminal, i.Kind.ToString(), i.Subject, i.Detail))),

            // MatedPinPotentialMismatch lit les potentiels (listes de raccordement) ; les autres anomalies sont structurelles
            new("connector", Specs<ConnectorIssueKind>(Connector, k => k == ConnectorIssueKind.MatedPinPotentialMismatch), (ctx, active) =>
            {
                var all = ctx.Report.All.Values.ToList();
                // la liste de raccordement (second DeviceModel) n'est construite que s'il existe un appariement à comparer
                bool needsReport = ctx.Potentials != null && all.OfType<TerminalStrip>().Any(s => s.Kind == TerminalStripKind.Connector && s.MateId != null)
                    && active.Contains(RuleId(Connector, nameof(ConnectorIssueKind.MatedPinPotentialMismatch)));
                var issues = needsReport
                    ? ConnectorConnectionList.Build(all, ConnectionLists.Build(all, ctx.Symbols, ctx.Potentials!)).Issues
                    : ConnectorMating.Check(all);
                return issues.Select(i => Make(ctx, Connector, i.Kind.ToString(), i.Subject, i.Detail));
            }),

            new("cable", Specs<CableIssueKind>(Cable, k => k is CableIssueKind.ProtectiveColorMisuse or CableIssueKind.ProtectiveCoreMissing), (ctx, active) =>
            {
                var withCores = ctx.Report.All.Values.OfType<CableCore>().Select(k => k.CableId).ToHashSet();
                bool noCores = active.Contains(RuleId(Cable, "NoCores"));
                // un seul constat par câble sans âme : cable.no-cores remplace cable.cores-missing
                return CableCheck.Run(ctx.Report.All.Values, ctx.Potentials ?? PotentialResult.Empty)
                    .Where(i => !(noCores && i.Kind == CableIssueKind.CoresMissing && !withCores.Contains(i.Subject)))
                    .Select(i => Make(ctx, Cable, i.Kind.ToString(), i.Subject, i.Detail));
            }),

            new("plc", Specs<PlcIssueKind>(Plc), (ctx, active) =>
                PlcAddressing.Check(ctx.Report.All.Values, ctx.Symbols).Select(i => Make(ctx, Plc, i.Kind.ToString(), i.Subject, i.Detail))),

            new("article", Specs<ArticleIssueKind>(Article, needsArticles: true), (ctx, active) =>
            {
                var issues = ObsoleteArticleDetector.Detect(ctx.Report.All.Values, ctx.Report.Articles)
                    .Concat(ChannelLinker.Link(ctx.Report.Devices, ctx.Report.Articles).Issues).ToList();
                ObsoleteArticleDetector.Sort(issues);
                return issues.Select(i => Make(ctx, Article, i.Kind.ToString(), i.Subject, i.Detail));
            }),

            new("power", Specs<PowerIssueKind>(Power), (ctx, active) =>
                ctx.Power.Issues.Select(i => Make(ctx, Power, i.Kind.ToString(), i.Subject, i.Detail))),

            new("layout", Specs<LayoutIssueKind>(Layout), (ctx, active) =>
                ctx.Layout.Issues.Select(i => Make(ctx, Layout, i.Kind.ToString(), i.Subject, i.Detail, i.Other is { } o ? new[] { o } : null))),
        };
        groups.AddRange(IntegrityRules.Groups);
        groups.AddRange(SafetyRules.Groups);
        return groups;
    }

    /// <summary>Modules dont les constats sont des relais d'outils indicatifs : l'avertissement correspondant est requis.</summary>
    public static string? DisclaimerOf(string module) => module switch
    {
        Power => CalcConstants.CalcDisclaimer,
        Layout => LayoutReport.Disclaimer,
        SafetyRules.Module => SafetyRules.Disclaimer,
        _ => null,
    };
}
