using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>symbol.user.import</c> / <c>symbol.user.export</c> / <c>symbol.user.delete</c> : <see cref="Key"/> = symbole (vide : sélection de la
/// bibliothèque ; export vide = tous les symboles utilisateur), <see cref="Path"/> = fichier (vide : demandé), <see cref="Confirmed"/> : sans question.
/// </summary>
public sealed record SymbolFileArgs(string Key = "", string Path = "", bool Confirmed = false);

/// <summary>Éditeur de symboles (spec 21) : bibliothèque utilisateur, catalogue composé, ouverture de l'éditeur, enregistrement contrôlé.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Ouvre la fenêtre de l'éditeur ; nul = aucune fenêtre (tests : <see cref="LastSymbolEditor"/>).</summary>
    public Action<SymbolEditorViewModel>? SymbolEditorOpener { get; set; } = SymbolEditorWindow.Show;

    /// <summary>Dernier éditeur ouvert (tests, scripts).</summary>
    public SymbolEditorViewModel? LastSymbolEditor { get; private set; }

    /// <summary>Symboles de la base de travail (<see cref="WorkingBase"/>) ; fichiers omis journalisés dans le panneau Résultats.</summary>
    public UserSymbolStore SymbolStore => SymbolBases.Store(WorkingBase);

    /// <summary>Catalogue livré (sans les symboles utilisateur).</summary>
    public ISymbolCatalog ShippedCatalog => LayeredSymbolCatalog.ShippedOf(Catalog.Inner);

    private static string SymbolFilter => Text.Get("symed.filter");

    private void RegisterSymbolEditorCommands()
    {
        const string I = "Insertion", M = "F-03";
        Reg("symbol.editor.new", "Nouveau symbole…", I, M, null, _ => OpenNewSymbol(), sep: true);
        Reg("symbol.editor.copy", "Modifier une copie du symbole…", I, M, null, p => OpenSymbolCopy(p as string), p => Catalog.Find(ChosenSymbol(p as string) ?? "") != null);
        Reg("symbol.editor.edit", "Modifier le symbole utilisateur…", I, M, null, p => OpenUserSymbol(p as string), p => IsUserSymbol(ChosenSymbol(p as string)));
        Reg("symbol.user.import", "Importer des symboles…", I, M, null, p => ImportSymbols(p as SymbolFileArgs));
        Reg("symbol.user.export", "Exporter des symboles…", I, M, null, p => ExportSymbols(p as SymbolFileArgs));
        Reg("symbol.user.delete", "Supprimer le symbole utilisateur", I, M, null, p => DeleteUserSymbol(p as SymbolFileArgs),
            p => IsUserSymbol(ChosenSymbol((p as SymbolFileArgs)?.Key)));
    }

    private string? ChosenSymbol(string? given) => !string.IsNullOrWhiteSpace(given) ? given : Library.SelectedKey;

    /// <summary>Vrai si la clé est celle d'un symbole utilisateur (<c>user.*</c>) absent du catalogue livré.</summary>
    public bool IsUserSymbol(string? key) =>
        key != null && key.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) && ShippedCatalog.Find(key) == null && Catalog.Find(key) != null;

    private bool KeyTaken(string key) => Catalog.Find(key) != null || AllBaseKeys().Contains(key);

    /// <summary>Clés de toutes les bases disponibles, actives ou non : un nouveau symbole ne reprend jamais la clé d'un autre.</summary>
    private HashSet<string> AllBaseKeys() => UserBases.Where(b => b.IsAvailable).SelectMany(b => SymbolBases.Store(b).List()).Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void Open(SymbolEditorModel model, SymbolSaveTarget? target = null)
    {
        var editor = new SymbolEditorViewModel(this, model, target);
        LastSymbolEditor = editor;
        SymbolEditorOpener?.Invoke(editor);
    }

    private void OpenNewSymbol() => Open(new SymbolEditorModel(UserSymbolFactory.New(KeyTaken, Text.Get("symed.new.name"))));

    private void OpenSymbolCopy(string? key)
    {
        var source = Catalog.Find(ChosenSymbol(key) ?? "");
        if (source == null) { Refuse(Text.Format("symed.unknown", key ?? "")); return; }
        bool shipped = ShippedCatalog.Find(source.Key) != null;
        Open(new SymbolEditorModel(UserSymbolFactory.Copy(source, KeyTaken), null, shipped ? source.ConnectionPoints : null));
    }

    private void OpenUserSymbol(string? key)
    {
        var k = ChosenSymbol(key);
        if (!IsUserSymbol(k)) { Refuse(Text.Format("symed.notuser", k ?? "")); return; }
        Open(new SymbolEditorModel(Catalog.Find(k!)!, k), new SymbolSaveTarget(BaseId: OwnerBase(k)?.Id));
    }

    /// <summary>Contexte de validation d'un modèle : clés livrées, autres symboles utilisateur, broches héritées.</summary>
    public SymbolEditorContext SymbolContext(SymbolEditorModel model)
    {
        var shipped = ShippedCatalog;
        var user = AllBaseKeys();
        return new SymbolEditorContext(k => shipped.Find(k) != null,
            k => user.Contains(k) && !string.Equals(k, model.OriginalKey, StringComparison.OrdinalIgnoreCase), model.InheritedPins);
    }

    /// <summary>
    /// Enregistre le symbole du modèle (spec 21 § 4) : refus tant qu'une anomalie est bloquante ; symbole utilisateur déjà utilisé dans le projet :
    /// refus si une broche raccordée disparaît ou bouge sous un fil (liste), sinon question avant de mettre à jour les occurrences
    /// (<paramref name="confirmed"/> : sans question). <paramref name="target"/> : base ou projet seul, et symboles du folio à remplacer. Retourne le motif du refus (nul : enregistré, bibliothèque et recherche rafraîchies).
    /// </summary>
    public string? SaveUserSymbol(SymbolEditorModel model, bool confirmed = false, SymbolSaveTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var def = model.Symbol;
        var blocking = SymbolEditorRules.Check(def, SymbolContext(model)).Where(i => i.IsBlocking).ToList();
        if (blocking.Count > 0) return Text.Format("symed.save.blocked", blocking.Count, blocking[0].Message);
        bool sameKey = string.Equals(model.OriginalKey, def.Key, StringComparison.OrdinalIgnoreCase);
        bool projectOnly = target?.ProjectOnly == true;
        if (projectOnly && Doc.IsReadOnly) return Text.Get("bases.err.readonly");
        bool updatesOccurrences = false;
        if (sameKey && Catalog.Find(def.Key) is { } before && SymbolOccurrences.Count(Doc.Entities, def.Key) > 0)
        {
            var impact = SymbolOccurrences.Analyze(Doc.Entities, before, def, Catalog);
            if (!impact.CanUpdate) return BrokenMessage(impact);
            if (!confirmed && !Ui.AskYesNo(Text.Format("symed.save.update", impact.Occurrences, def.Key))) return Text.Get("symed.save.cancelled");
            updatesOccurrences = true;
        }
        if (Doc.InTransaction) return Text.Get("symed.save.busy");
        var replaced = ReplacedBy(target, def.Key);
        LammeCAD.Domain.Symbols.SymbolReplacePlan? plan = null;
        if (replaced.Count > 0)
        {
            // Le nouveau dessin est connu du catalogue avant le plan ; un refus remet le catalogue en place, rien n'est enregistré.
            var previous = Catalog.Inner;
            Catalog.Set(new LayeredSymbolCatalog(ShippedCatalog, ProjectUserSymbols().Append(def)));
            plan = SymbolReplacer.Plan(replaced, def.Key, force: false);
            Catalog.Set(previous);
            if (plan.Refused.FirstOrDefault() is { } no) return Text.Format("p12.replace.refusedone", no.Refusal ?? "");
        }
        SymbolBase? stored = null;
        if (!projectOnly)
        {
            var into = UserBases.FirstOrDefault(b => b.Id == target?.BaseId && b.IsAvailable) ?? (sameKey ? OwnerBase(def.Key) : null) ?? WorkingBase;
            if (SymbolBases.Store(into).Save(def, overwrite: sameKey) is { } err) return err;
            stored = into;
        }
        model.MarkSaved();
        // La définition embarquée dans le projet suit ; les étapes d'annulation passées, calculées avec l'ancien dessin, ne sont plus
        // rejouables (elles pourraient laisser des fils en l'air : revue P20 I2).
        if (updatesOccurrences) { UpdateEmbedded(def); Doc.ClearHistory(); History.Rebuild(); }   // étapes effacées : le panneau Historique suit
        else if ((projectOnly && plan == null) || Doc.All<EmbeddedSymbol>().Any(e => e.Definition.Key == def.Key)) UpdateEmbedded(def);
        if (plan != null)
        {
            Catalog.Set(new LayeredSymbolCatalog(ShippedCatalog, ProjectUserSymbols().Append(def)));
            using var tx = Doc.Begin(Text.Get("bases.tx.redraw"));
            if (projectOnly) AddEmbedded(tx, new[] { def });
            SymbolReplacer.Apply(plan, Text.Get("bases.tx.redraw"));
            tx.Commit();
        }
        if (stored != null) EnsureActive(stored);
        RefreshUserSymbols();
        Log(Text.Format("symed.save.done", def.Key));
        return null;
    }

    private static string BrokenMessage(OccurrenceImpact impact)
    {
        var lines = impact.Broken.Select(b =>
        {
            var wires = b.Wires.Count == 0 ? "" : " — " + Text.Format("symed.broken.wires", string.Join(", ", b.Wires.Select(w => string.IsNullOrEmpty(w.Number) ? w.Id.Value.ToString()[..8] : w.Number)));
            var what = b.Removed ? Text.Get("symed.broken.removed") : Text.Get("symed.broken.moved");
            return Text.Format("symed.broken.line", b.Folio, b.Tag.Length > 0 ? b.Tag : "?", b.Pin, what) + wires + (b.Logical ? " — " + Text.Get("symed.broken.logical") : "");
        }).Concat(impact.Changes.Select(c => Text.Format("symed.broken.line", c.Folio, c.Tag.Length > 0 ? c.Tag : "?", c.Pin.Length > 0 ? c.Pin : "—",
            Text.Get("symed.change." + c.Kind.ToString().ToLowerInvariant())))).ToList();
        return Text.Format("symed.save.broken", lines.Count) + Environment.NewLine + string.Join(Environment.NewLine, lines.Take(20))
            + (lines.Count > 20 ? Environment.NewLine + "…" : "");
    }

    /// <summary>
    /// Catalogue composé : livré, puis bibliothèque utilisateur locale, puis symboles embarqués dans le projet ouvert, qui l'emportent pour
    /// ce projet (jamais de rebranchement silencieux sur une version locale différente ; revue P20 symed I3).
    /// </summary>
    private LayeredSymbolCatalog ComposeCatalog(ISymbolCatalog shipped)
    {
        NoteAppliedBases();
        return new LayeredSymbolCatalog(shipped, ProjectUserSymbols());
    }

    /// <summary>Symboles des bases actives puis ceux du projet, qui l'emportent.</summary>
    private IEnumerable<SymbolDefinition> ProjectUserSymbols() =>
        ActiveUserSymbols().Concat(Doc?.All<EmbeddedSymbol>().Select(e => e.Definition) ?? Enumerable.Empty<SymbolDefinition>());

    /// <summary>À l'ouverture : symboles du projet dont la bibliothèque locale a une autre version, et symboles utilisés introuvables.</summary>
    private void ReportEmbeddedSymbols()
    {
        if (Doc == null) return;
        ReportMissingBases();
        var embedded = Doc.All<EmbeddedSymbol>().Select(e => e.Definition).ToDictionary(d => d.Key, StringComparer.Ordinal);
        if (embedded.Count > 0)
        {
            var local = new Dictionary<string, SymbolDefinition>(StringComparer.Ordinal);
            foreach (var s in ActiveUserSymbols()) local[s.Key] = s;
            var differ = embedded.Keys.Where(k => local.TryGetValue(k, out var l) && !SameDrawing(l, embedded[k])).Order(StringComparer.Ordinal).ToList();
            if (differ.Count > 0) Log(Text.Format("symed.embed.differs", string.Join(", ", differ)));
        }
        var missing = Doc.All<SymbolInstance>().Select(s => s.SymbolKey).Distinct().Where(k => Catalog.Find(k) == null).Order(StringComparer.Ordinal).ToList();
        if (missing.Count > 0) Log(Text.Format("symed.embed.missing", string.Join(", ", missing.Take(20))));
    }

    private static bool SameDrawing(SymbolDefinition a, SymbolDefinition b) =>
        a.Role == b.Role && a.Primitives.Equals(b.Primitives) && a.ConnectionPoints.Equals(b.ConnectionPoints) && a.InternalLinks.Equals(b.InternalLinks);

    /// <summary>
    /// Embarque dans le projet les symboles utilisateur utilisés qui n'y sont pas encore (une étape d'annulation) ; appelé avant chaque
    /// enregistrement. Sans effet en lecture seule ou pendant une transaction.
    /// </summary>
    internal void EmbedUserSymbols()
    {
        if (Doc.IsReadOnly || Doc.InTransaction) return;
        var add = UsedNotEmbedded();
        if (add.Count == 0) return;
        using var tx = Doc.Begin(Text.Get("symed.embed.tx"));
        AddEmbedded(tx, add);
        tx.Commit();
    }

    /// <summary>Après une mise à jour acceptée d'un symbole utilisé : la définition embarquée suit (sinon elle est ajoutée).</summary>
    private void UpdateEmbedded(SymbolDefinition def)
    {
        if (Doc.IsReadOnly || Doc.InTransaction) return;
        var current = Doc.All<EmbeddedSymbol>().FirstOrDefault(e => e.Definition.Key == def.Key);
        using var tx = Doc.Begin(Text.Get("symed.embed.tx"));
        if (current != null) tx.Update(current with { Definition = def });
        else tx.Add(new EmbeddedSymbol { Id = EntityId.New(), Definition = def });
        tx.Commit();
    }

    /// <summary>Recompose le catalogue (livré + utilisateur) : folios, vignettes de la bibliothèque et recherche S sont rafraîchis.</summary>
    public void RefreshUserSymbols()
    {
        var layered = ComposeCatalog(ShippedCatalog);
        UseCatalog(layered);
        Library.SetCatalog(VisibleSymbols);
        NoteBaseContent();
    }

    private void ImportSymbols(SymbolFileArgs? args)
    {
        var path = args is { Path.Length: > 0 } ? args.Path : Ui.PickOpenFile(SymbolFilter, Text.Get("symed.import.title"));
        if (string.IsNullOrEmpty(path)) return;
        var shipped = ShippedCatalog;
        var r = SymbolStore.Import(path, k => shipped.Find(k) != null);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        RefreshUserSymbols();
        Log(Text.Format("symed.import.done", r.Value!.Count, Path.GetFileName(path)));
    }

    private void ExportSymbols(SymbolFileArgs? args)
    {
        var key = args is { Key.Length: > 0 } ? args.Key : IsUserSymbol(Library.SelectedKey) ? Library.SelectedKey! : "";
        var all = ActiveUserBases().SelectMany(b => SymbolBases.Store(b).List()).DistinctBy(s => s.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (all.Count == 0) { Refuse(Text.Get("symed.export.none")); return; }
        bool one = key.Length > 0;
        if (one && all.All(s => s.Key != key)) { Refuse(Text.Format("symed.notuser", key)); return; }
        var path = args is { Path.Length: > 0 } ? args.Path
            : Ui.PickSaveFile(SymbolFilter, Text.Get("symed.export.title"), one ? UserSymbolStore.Extension : UserSymbolStore.BatchExtension, one ? key : "symboles-utilisateur");
        if (string.IsNullOrEmpty(path)) return;
        var err = one ? SymbolStore.Export(all.First(s => s.Key == key), path) : SymbolStore.ExportBatch(all, path);
        if (err != null) { Refuse(err); return; }
        Log(Text.Format("symed.export.done", one ? 1 : all.Count, Path.GetFileName(path)));
    }

    private void DeleteUserSymbol(SymbolFileArgs? args)
    {
        var key = ChosenSymbol(args?.Key);
        if (!IsUserSymbol(key)) { Refuse(Text.Format("symed.notuser", key ?? "")); return; }
        int used = SymbolOccurrences.Count(Doc.Entities, key!);
        if (used > 0) { Refuse(Text.Format("symed.delete.used", key, used)); return; }
        if (args?.Confirmed != true && !Ui.AskYesNo(Text.Format("symed.delete.confirm", key), warning: true)) return;
        if (SymbolBases.Store(OwnerBase(key) ?? WorkingBase).Delete(key!) is { } err) { Refuse(err); return; }
        RefreshUserSymbols();
        Log(Text.Format("symed.delete.done", key));
    }
}
