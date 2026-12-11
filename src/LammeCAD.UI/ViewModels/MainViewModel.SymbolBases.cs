using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Destination d'un symbole dessiné : ce projet seulement ou une base. <see cref="SourceKey"/> = symbole du folio que le nouveau dessin
/// remplace après l'enregistrement, pour <see cref="Instance"/> ou pour toutes ses occurrences.
/// </summary>
public sealed record SymbolSaveTarget(bool ProjectOnly = false, string? BaseId = null, string? SourceKey = null, EntityId? Instance = null, bool AllOccurrences = false);

/// <summary>
/// Bases de symboles : la base livrée (par norme), la base personnelle, les bases créées et les bases partagées. Chaque projet garde la liste de
/// ses bases actives, dans l'ordre de priorité ; les symboles utilisés restent copiés dans le projet, qui s'ouvre partout à l'identique.
/// </summary>
public sealed partial class MainViewModel
{
    private SymbolBaseRegistry? _symbolBases;
    private IReadOnlyList<SymbolBase>? _baseList;
    private string? _appliedBases;
    private HashSet<SymbolStandard> _hiddenStandards = new();
    private FilteredSymbolCatalog? _visibleSymbols;

    public SymbolBaseRegistry SymbolBases => _symbolBases ??= new SymbolBaseRegistry(_opt.SymbolsDirectory,
        _opt.SymbolsDirectory == null ? null : Path.Combine(_opt.SymbolsDirectory, "..", "bases"), () => Settings.SymbolBaseFolders, Log);

    /// <summary>Bases de l'utilisateur (hors bases livrées), lues une fois puis gardées jusqu'à <see cref="ReloadSymbolBases"/>.</summary>
    public IReadOnlyList<SymbolBase> UserBases => _baseList ??= SymbolBases.List();

    /// <summary>Symboles proposés à l'insertion : ceux des bases actives du projet et ceux que le projet contient déjà.</summary>
    public ISymbolCatalog VisibleSymbols => _visibleSymbols ??= new FilteredSymbolCatalog(Catalog,
        d => d.Key.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) || !_hiddenStandards.Contains(d.Standard));

    /// <summary>Ouvre la fenêtre des bases (remplacée dans les tests).</summary>
    public Action<MainViewModel>? SymbolBasesOpener { get; set; } = SymbolBasesWindow.ShowSingle;

    private void RegisterSymbolBaseCommands()
    {
        const string I = "Insertion", M = "F-03";
        Reg("symbol.bases", "Bases de symboles…", I, M, null, _ => SymbolBasesOpener?.Invoke(this), sep: true);
        Reg("symbol.edit.drawing", "Modifier le dessin du symbole…", I, M, null, _ => EditSelectedDrawing(), HasOneSymbol);
        Reg("symbol.project.update", "Mettre à jour les symboles du projet depuis les bases", I, M, null, _ => UpdateProjectSymbols(),
            _ => Doc is { IsReadOnly: false } && Doc.All<EmbeddedSymbol>().Any());   // état évalué souvent : jamais de lecture des dossiers ici
    }

    // ---------- bases actives ----------

    public static string ShippedBaseName(SymbolStandard s) => Text.Format("bases.shipped", s.ToString().ToUpperInvariant());

    /// <summary>Toutes les bases connues (livrées puis utilisateur), sans tenir compte du projet.</summary>
    public IReadOnlyList<SymbolBaseRef> KnownBases() =>
        ProjectSymbolBases.Standards.Select(s => new SymbolBaseRef(ProjectSymbolBases.ShippedId(s), ShippedBaseName(s)))
            .Concat(UserBases.Where(b => b.IsAvailable).Select(b => new SymbolBaseRef(b.Id, b.Name))).ToList();

    /// <summary>Bases actives du projet, par priorité ; sans choix enregistré : toutes.</summary>
    public IReadOnlyList<SymbolBaseRef> ActiveBases()
    {
        var known = KnownBases();
        if (ProjectSymbolBases.Read(Doc?.Info) is not { } chosen) return known;
        return chosen.Select(c => known.FirstOrDefault(k => k.Id == c.Id)).Where(k => k != null).Select(k => k!).ToList();
    }

    /// <summary>Bases citées par le projet mais absentes de ce poste.</summary>
    public IReadOnlyList<SymbolBaseRef> MissingBases()
    {
        var known = KnownBases();
        return ProjectSymbolBases.Read(Doc?.Info)?.Where(c => known.All(k => k.Id != c.Id)).ToList() ?? (IReadOnlyList<SymbolBaseRef>)Array.Empty<SymbolBaseRef>();
    }

    private IEnumerable<SymbolBase> ActiveUserBases() => ActiveBases().Select(r => UserBases.FirstOrDefault(b => b.Id == r.Id && b.IsAvailable)).Where(b => b != null).Select(b => b!);

    /// <summary>Symboles des bases actives de l'utilisateur ; en cas de même clé, la base la plus prioritaire l'emporte (lue en dernier).</summary>
    private IEnumerable<SymbolDefinition> ActiveUserSymbols() => ActiveUserBases().Reverse().SelectMany(b => SymbolBases.Store(b).List());

    private string? RawBases() => Doc?.Info is { } i && i.Settings.TryGetValue(ProjectSymbolBases.SettingKey, out var v) ? v : null;

    private void NoteAppliedBases()
    {
        _appliedBases = RawBases();
        var active = ActiveBases().Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        _hiddenStandards = ProjectSymbolBases.Standards.Where(s => !active.Contains(ProjectSymbolBases.ShippedId(s))).ToHashSet();
    }

    /// <summary>Le choix des bases a changé (modification, annulation, rétablissement) : catalogue et bibliothèque suivent.</summary>
    private void OnBasesDocChanged()
    {
        if (RawBases() != _appliedBases) RefreshUserSymbols();
    }

    /// <summary>
    /// Change les bases actives du projet (une étape d'annulation) : les symboles utilisés sont d'abord copiés dans le projet, aucun ne peut
    /// donc disparaître d'un folio. Retourne le motif du refus, ou nul.
    /// </summary>
    public string? SetActiveBases(IEnumerable<string> ids)
    {
        if (Doc.IsReadOnly || Doc.Info is not { } info) return Text.Get("bases.err.readonly");
        if (Doc.InTransaction) return Text.Get("symed.save.busy");
        var known = KnownBases().Concat(MissingBases()).ToList();
        var chosen = ids.Distinct().Select(id => known.FirstOrDefault(k => k.Id == id)).Where(k => k != null).Select(k => k!).ToList();
        if (chosen.Count == 0) return Text.Get("bases.err.none");
        var raw = ProjectSymbolBases.Format(chosen);
        if (raw == RawBases()) return null;
        using (var tx = Doc.Begin(Text.Get("bases.tx.active")))
        {
            AddEmbedded(tx, UsedNotEmbedded());
            tx.Update(info with { Settings = info.Settings.With(ProjectSymbolBases.SettingKey, raw) });
            tx.Commit();
        }
        OnBasesDocChanged();
        return null;
    }

    /// <summary>Relit les bases sur disque (création, retrait, dossier partagé modifié par un collègue) puis recompose le catalogue.</summary>
    public void ReloadSymbolBases()
    {
        _baseList = null;
        RefreshUserSymbols();
    }

    /// <summary>Le choix courant devient celui des nouveaux projets.</summary>
    public void UseBasesForNewProjects()
    {
        Settings.SymbolBasesDefault = ProjectSymbolBases.Format(ActiveBases());
        SaveSettings();
        Log(Text.Get("bases.default.done"));
    }

    private void ReportMissingBases()
    {
        var missing = MissingBases();
        if (missing.Count > 0) Log(Text.Format("bases.missing", string.Join(", ", missing.Select(m => m.Name.Length > 0 ? m.Name : m.Id))));
    }

    // ---------- base de travail ----------

    /// <summary>Base où vont les nouveaux symboles : celle choisie par l'utilisateur si elle est active, sinon la première base active, sinon la base personnelle.</summary>
    public SymbolBase WorkingBase
    {
        get
        {
            var active = ActiveUserBases().ToList();
            return active.FirstOrDefault(b => b.Id == Settings.SymbolBaseCurrent) ?? active.FirstOrDefault(b => b.IsPersonal) ?? active.FirstOrDefault() ?? UserBases[0];
        }
    }

    public void SetWorkingBase(string id)
    {
        Settings.SymbolBaseCurrent = id;
        SaveSettings();
    }

    /// <summary>Base active d'où vient un symbole utilisateur (la plus prioritaire), ou nul (symbole propre au projet).</summary>
    public SymbolBase? OwnerBase(string? key) =>
        key == null ? null : ActiveUserBases().FirstOrDefault(b => SymbolBases.Store(b).List().Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)));

    internal System.Windows.Media.ImageSource? SymbolThumbnail(SymbolDefinition def) => Thumbnail(def);

    // ---------- symboles du projet ----------

    private List<SymbolDefinition> UsedNotEmbedded()
    {
        var have = Doc.All<EmbeddedSymbol>().Select(e => e.Definition.Key).ToHashSet(StringComparer.Ordinal);
        return Doc.All<SymbolInstance>().Select(s => s.SymbolKey).Distinct()
            .Where(k => k.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) && !have.Contains(k) && IsUserSymbol(k))
            .Order(StringComparer.Ordinal).Select(k => Catalog.Find(k)!).ToList();
    }

    private static void AddEmbedded(LammeCAD.Application.Documents.Transaction tx, IEnumerable<SymbolDefinition> symbols)
    {
        foreach (var d in symbols) tx.Add(new EmbeddedSymbol { Id = EntityId.New(), Definition = d });
    }

    /// <summary>Symboles copiés dans le projet dont une base active a une autre version (définition de la base).</summary>
    public IReadOnlyList<SymbolDefinition> OutdatedSymbols()
    {
        if (Doc == null || Doc.IsReadOnly || !Doc.All<EmbeddedSymbol>().Any()) return Array.Empty<SymbolDefinition>();
        var inBases = new Dictionary<string, SymbolDefinition>(StringComparer.Ordinal);
        foreach (var s in ActiveUserSymbols()) inBases[s.Key] = s;
        return Doc.All<EmbeddedSymbol>().Select(e => e.Definition)
            .Where(d => inBases.TryGetValue(d.Key, out var b) && !b.Equals(d)).Select(d => inBases[d.Key]).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Remplace les copies du projet par la version des bases. Un symbole dont une broche raccordée a disparu ou bougé garde sa version et est
    /// signalé. L'historique d'annulation est vidé si une occurrence est redessinée (ses étapes ont été calculées avec l'ancien dessin).
    /// </summary>
    public void UpdateProjectSymbols()
    {
        var ready = new List<SymbolDefinition>();
        var blocked = new List<string>();
        var outdated = OutdatedSymbols();
        if (outdated.Count == 0) { Log(Text.Get("bases.update.none")); return; }
        foreach (var def in outdated)
        {
            var before = Catalog.Find(def.Key);
            if (before == null || SymbolOccurrences.Count(Doc.Entities, def.Key) == 0 || SymbolOccurrences.Analyze(Doc.Entities, before, def, Catalog).CanUpdate) ready.Add(def);
            else blocked.Add(def.Key);
        }
        if (blocked.Count > 0) Log(Text.Format("bases.update.blocked", string.Join(", ", blocked)));
        if (ready.Count == 0) { if (blocked.Count > 0) Ui.Warn(Text.Format("bases.update.blocked", string.Join(", ", blocked))); return; }
        if (!Ui.AskYesNo(Text.Format("bases.update.ask", ready.Count, string.Join(", ", ready.Take(8).Select(d => d.Name)) + (ready.Count > 8 ? "…" : "")))) return;
        using (var tx = Doc.Begin(Text.Get("bases.tx.update")))
        {
            foreach (var def in ready)
            {
                var current = Doc.All<EmbeddedSymbol>().First(e => e.Definition.Key == def.Key);
                tx.Update(current with { Definition = def });
            }
            tx.Commit();
        }
        Doc.ClearHistory();
        History.Rebuild();
        RefreshUserSymbols();
        Log(Text.Format("bases.update.done", ready.Count));
    }

    // ---------- modifier le dessin depuis le folio ----------

    /// <summary>
    /// Ouvre l'éditeur sur le symbole sélectionné. Symbole d'une base : il y sera enregistré (ou dans ce projet seulement, au choix dans
    /// l'éditeur). Symbole livré, jamais modifié : copie propre au projet, qui remplace le symbole sélectionné.
    /// </summary>
    private void EditSelectedDrawing()
    {
        var sym = Doc.Get<SymbolInstance>(SelectedSymbols()[0])!;
        if (Catalog.Find(sym.SymbolKey) is not { } def) { Refuse(Text.Format("symed.unknown", sym.SymbolKey)); return; }
        if (IsUserSymbol(def.Key))
        {
            var owner = OwnerBase(def.Key);
            Open(new SymbolEditorModel(def, def.Key), new SymbolSaveTarget(ProjectOnly: owner == null, BaseId: owner?.Id));
            return;
        }
        Open(new SymbolEditorModel(UserSymbolFactory.Copy(def, KeyTaken), null, def.ConnectionPoints), new SymbolSaveTarget(ProjectOnly: true, SourceKey: def.Key, Instance: sym.Id));
    }

    /// <summary>Occurrences que le nouveau dessin remplace après l'enregistrement.</summary>
    internal IReadOnlyList<EntityId> ReplacedBy(SymbolSaveTarget? target, string newKey)
    {
        if (target?.SourceKey is not { } source || source == newKey) return Array.Empty<EntityId>();
        if (target.AllOccurrences) return Doc.All<SymbolInstance>().Where(s => s.SymbolKey == source).Select(s => s.Id).ToList();
        return target.Instance is { } id && Doc.Get<SymbolInstance>(id) is { } one && one.SymbolKey == source ? new[] { id } : Array.Empty<EntityId>();
    }
}
