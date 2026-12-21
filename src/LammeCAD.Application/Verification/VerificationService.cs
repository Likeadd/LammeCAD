using LammeCAD.Application.Variants;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Application.Verification;

/// <summary>Instantané pour une vérification en arrière-plan : révision du document et contexte figé.</summary>
public sealed record VerificationSnapshot(int Revision, VerificationContext Context);

/// <summary>
/// Vérificateur de projet branché sur le document (F-15) : exécute <see cref="ProjectVerifier"/> sur l'état courant avec les potentiels déjà
/// calculés (<c>PotentialService.Result</c>, jamais recalculés ici), conserve le dernier rapport et sait s'il est périmé.
/// Les réglages (activation, gravité) sont portés par <see cref="ProjectInfo.Settings"/> : les modifier est une transaction (une étape d'annulation).
/// </summary>
public sealed class VerificationService
{
    private readonly ProjectDocument _doc;
    private readonly Func<ISymbolCatalog> _symbols;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly Func<PotentialResult?> _potentials;
    private readonly Func<IReadOnlyList<IVerificationRule>> _extra;
    private int _reportRevision = -1;

    public VerificationService(ProjectDocument doc, Func<ISymbolCatalog> symbols, Func<IArticleCatalog?> articles,
        Func<PotentialResult?> potentials, Func<IReadOnlyList<IVerificationRule>>? extraRules = null)
    {
        _doc = doc;
        _symbols = symbols;
        _articles = articles;
        _potentials = potentials;
        _extra = extraRules ?? (() => Array.Empty<IVerificationRule>());
    }

    /// <summary>Dernier rapport (nul avant la première exécution) et le contexte qui a servi à le produire (désignations, folios).</summary>
    public VerificationReport? LastReport { get; private set; }
    public VerificationContext? LastContext { get; private set; }

    /// <summary>Filtre utilisé par la dernière exécution (nul : toutes les règles).</summary>
    public Func<string, bool>? LastFilter { get; private set; }

    /// <summary>Vrai si le document a changé depuis le dernier rapport (ou s'il n'y en a pas).</summary>
    public bool IsStale => LastReport == null || _reportRevision != _doc.Revision;

    public event EventHandler? Updated;

    /// <summary>Règles <c>tag.*</c> et doublons de repère des autres familles (commande <c>check.duplicate.tags</c>).</summary>
    public static bool IsDuplicateTagRule(string id) =>
        id.StartsWith("tag.", StringComparison.Ordinal) || (id.Contains(".duplicate-", StringComparison.Ordinal) && id.EndsWith("-tag", StringComparison.Ordinal));

    public VerificationReport Run(Func<string, bool>? filter = null)
    {
        var snap = Snapshot();
        var report = ProjectVerifier.Run(snap.Context, filter);
        Store(snap, report, filter);
        return report;
    }

    /// <summary>État figé du document (entités immuables copiées) et révision : à prendre sur le fil de l'interface, hors transaction.</summary>
    public VerificationSnapshot Snapshot() =>
        new(_doc.Revision, new VerificationContext(VariantProjection.Current(_doc).Entities.ToList(), _symbols(), _articles(),
            VariantProjection.Potentials(_doc, _symbols()) ?? _potentials(), null, null, null, _extra()));

    /// <summary>Calcul seul, sans état : peut tourner hors du fil de l'interface sur un instantané.</summary>
    public static VerificationReport Evaluate(VerificationSnapshot snapshot) => ProjectVerifier.Run(snapshot.Context, null);

    /// <summary>
    /// Adopte un rapport calculé en arrière-plan s'il porte encore sur la révision courante (sinon il est ignoré : le document a changé entre-temps).
    /// Retourne vrai si le rapport est devenu le dernier rapport.
    /// </summary>
    public bool Accept(VerificationSnapshot snapshot, VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(report);
        if (snapshot.Revision != _doc.Revision) return false;
        Store(snapshot, report, null);
        return true;
    }

    private void Store(VerificationSnapshot snap, VerificationReport report, Func<string, bool>? filter)
    {
        LastReport = report;
        LastContext = snap.Context;
        LastFilter = filter;
        _reportRevision = snap.Revision;
        Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Règles connues (intégrées et d'extension), triées par identifiant.</summary>
    public IReadOnlyList<RuleDescriptor> AllRules() =>
        ProjectVerifier.BuiltInRules.Concat(_extra().Select(r => r.Descriptor)).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();

    /// <summary>Réglage lisible actuel d'une règle (activée, gravité par défaut si non réglée).</summary>
    public RuleSetting SettingOf(string ruleId) =>
        VerificationSettings.Read(_doc.Info).Get(ruleId) ?? new RuleSetting(true, null);

    /// <summary>Une transaction « Réglage de vérification » ; sans effet (aucune étape) si le réglage ne change pas.</summary>
    public void SetRule(string ruleId, RuleSetting setting)
    {
        SetRules(new Dictionary<string, RuleSetting> { [ruleId] = setting });
    }

    /// <summary>Plusieurs réglages en une seule étape d'annulation (validation de la fenêtre de réglages).</summary>
    public void SetRules(IReadOnlyDictionary<string, RuleSetting> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var known = AllRules().Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in changes.Keys)
            if (!known.Contains(id)) throw new ArgumentException($"règle inconnue : {id}");
        var info = _doc.Info ?? throw new InvalidOperationException("le projet n'a pas de ProjectInfo");
        var settings = VerificationSettings.Read(info);
        foreach (var (id, s) in changes) settings = settings.With(id, s);
        using var tx = _doc.Begin("Réglage de vérification");
        tx.Update(settings.Write(info));
        tx.Commit();
    }
}

/// <summary>Commandes de vérification (F-15) : source unique des menus, de la palette et des raccourcis (ids de <c>docs/PARITY.md</c>).</summary>
public static class VerificationCommands
{
    public const string Menu = "Vérification";

    public static readonly CommandDef Project = new("check.project", "Vérifier le projet", Menu, "F-15");
    public static readonly CommandDef DuplicateTags = new("check.duplicate.tags", "Détecter les repères en double", Menu, "F-15");
    public static readonly CommandDef Conformity = new("check.conformity", "Vérification et conformité", Menu, "F-15");

    /// <summary>Règles de « Vérification et conformité » : contrôles de sécurité, potentiels (courts-circuits, broches libres…) et cohérence bobines / contacts.</summary>
    public static bool IsConformityRule(string id) =>
        id.StartsWith("safety.", StringComparison.Ordinal) || id.StartsWith("potential.", StringComparison.Ordinal)
        || id is "tag.orphan-contact" or "tag.contact-over-capacity" or "tag.multiple-coils" or "cable.wire-protective-color" or "terminal.protective-terminal-mismatch";

    public static readonly CommandDef Export = new("check.export", "Exporter le rapport de vérification…", Menu, "F-15");
    public static readonly CommandDef Settings = new("check.settings", "Réglages de vérification…", Menu, "F-15");
    public static readonly CommandDef Plugins = new("env.plugins.manage", "Gérer les extensions…", Menu, "F-21");

    public static IReadOnlyList<CommandDef> All { get; } = new[] { Project, Conformity, DuplicateTags, Export, Settings, Plugins };
}
