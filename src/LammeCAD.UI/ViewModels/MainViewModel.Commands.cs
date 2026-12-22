using LammeCAD.Application.Localization;
using System.Text.Json;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Help;
using LammeCAD.Application.Documents;
using LammeCAD.Rendering;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.UI.ViewModels;

public sealed partial class MainViewModel
{
    public event Action? ShowLibraryRequested;

    public IReadOnlyList<string> RecentProjects => Settings.RecentProjects;

    private bool HasFolio(object? _) => ActiveFolio != null;
    private bool HasSelection(object? _) => ActiveFolio is { Selection.Count: > 0 };

    private void Reg(string id, string title, string menu, string module, string? shortcut, Action<object?> run,
        Func<object?, bool>? can = null, bool sep = false, bool isTool = false)
    {
        Registry.Register(new CommandDef(id, title, menu, module, shortcut, null, isTool), run, can);
        _order.Add(id);
        if (sep) _sepBefore.Add(id);
    }

    private void RegisterCommands()
    {
        const string F = "Fichier", E = "Édition", V = "Affichage", I = "Insertion", T = "Outils", W = "Fenêtre", H = "Aide";
        Reg("file.new", "Nouveau projet", F, "F-01", "Ctrl+N", _ => NewProject());
        Reg("file.open", "Ouvrir un projet…", F, "F-01", "Ctrl+O", p => Open(p as string));
        Reg("file.home", "Écran d'accueil…", F, "F-01", null, _ => Ui.ShowStartScreen(this));
        Reg("file.save", "Enregistrer", F, "F-01", "Ctrl+S", _ => Save(), sep: true);
        Reg("file.save.as", "Enregistrer sous…", F, "F-01", "Ctrl+Shift+S", _ => SaveAs());
        Reg("file.exit", "Quitter", F, "F-01", "Alt+F4", _ => ExitRequested?.Invoke(), sep: true);

        Reg("edit.undo", "Annuler", E, "F-02", "Ctrl+Z", _ => Doc.Undo(), _ => Doc.CanUndo);
        Reg("edit.redo", "Rétablir", E, "F-02", "Ctrl+Y", _ => Doc.Redo(), _ => Doc.CanRedo);
        Reg("edit.delete", "Supprimer la sélection", E, "F-02", "Delete", _ => DeleteSelection(), HasSelection, sep: true);
        Reg("edit.select.all", "Tout sélectionner", E, "F-02", "Ctrl+A",
            _ => ActiveFolio!.Selection.Set(Edits.SelectAll(ActiveFolio.FolioId)), HasFolio);
        Reg("draw.select", "Outil de sélection", E, "F-02", "Escape", _ => SetTool("draw.select"), HasFolio, sep: true, isTool: true);
        Reg("folio.rename", "Renommer le folio…", E, "F-20", null, _ => RenameFolio(), HasFolio, sep: true);
        Reg("folio.delete", "Supprimer le folio", E, "F-20", null, _ => DeleteFolio(), p => ActiveFolio != null && Folios.Count > 1);
        Reg("folio.renumber", "Renuméroter les folios", E, "F-20", null, _ => RenumberFolios());

        Reg("view.zoom.in", "Zoom avant", V, "F-02", "Ctrl+Add", _ => ActiveFolio!.ZoomSmooth(1.25), HasFolio);
        Reg("view.zoom.out", "Zoom arrière", V, "F-02", "Ctrl+Subtract", _ => ActiveFolio!.ZoomSmooth(0.8), HasFolio);
        Reg("view.zoom.fit", "Zoom étendu", V, "F-02", "Ctrl+0", _ => ActiveFolio!.ZoomExtents(), HasFolio);
        Reg("view.theme.toggle", "Thème : clair / sombre / contraste élevé / système", V, "F-17", "Ctrl+Shift+T", _ => SetInterfaceMode(ThemeResolver.Next(_appearance.Interface.Mode)), sep: true);

        Reg("symbol.insert", "Insérer un symbole", I, "F-03", "S", InsertSymbol, HasFolio, isTool: true);
        Reg("draw.wire", "Fil", I, "F-04", "W", _ => SetTool("draw.wire"), HasFolio, isTool: true);
        Reg("draw.line", "Ligne", I, "F-02", "L", _ => SetTool("draw.line"), HasFolio, sep: true, isTool: true);
        Reg("draw.rect", "Rectangle", I, "F-02", null, _ => SetTool("draw.rect"), HasFolio, isTool: true);
        Reg("draw.circle", "Cercle", I, "F-02", null, _ => SetTool("draw.circle"), HasFolio, isTool: true);
        Reg("draw.arc", "Arc", I, "F-02", null, _ => SetTool("draw.arc"), HasFolio, isTool: true);
        Reg("draw.polyline", "Polyligne", I, "F-02", null, _ => SetTool("draw.polyline"), HasFolio, isTool: true);
        Reg("draw.bus", "Bus", I, "F-04", null, _ => SetTool("draw.bus"), HasFolio, isTool: true);
        Reg("draw.text", "Texte", I, "F-02", "T", _ => SetTool("draw.text"), HasFolio, isTool: true);
        Reg("folio.add", "Nouveau folio", I, "F-20", null, p => AddFolio(p), sep: true);   // sans Guard : le registre traite le refus « lecture seule »
        Reg("folio.add.power", "Nouveau folio de puissance (L1 L2 L3 N PE)", I, "F-20", null, _ => AddRailFolio(LammeCAD.Domain.Drawing.RailPreset.Power));
        Reg("folio.add.control", "Nouveau folio de commande (24 V / 0 V)", I, "F-20", null, _ => AddRailFolio(LammeCAD.Domain.Drawing.RailPreset.Control));

        Reg("tools.command-palette", "Palette de commandes…", T, "F-17", "Ctrl+Shift+P", _ => OpenPalette());
        Reg("env.shortcuts.config", "Configurer les raccourcis…", T, "F-21", null, _ => Ui.ShowShortcutsEditor(this));
        Reg("env.language.set", "Langue de l'interface…", T, "F-21", null, p => SetLanguage(p as string));
        Reg("tools.shortcuts.import", "Importer un profil de raccourcis…", T, "F-21", null, _ => ImportShortcuts());
        Reg("tools.shortcuts.export", "Exporter le profil de raccourcis…", T, "F-21", null, _ => ExportShortcuts());
        Reg("tools.register-file-association", "Associer les fichiers .vcad à LammeCAD", T, "F-01", null, _ => RegisterAssociation(), sep: true);

        Reg("window.folio.next", "Folio suivant", W, "F-17", "Ctrl+PageDown", _ => CycleFolio(1), p => Folios.Count > 1);
        Reg("window.folio.previous", "Folio précédent", W, "F-17", "Ctrl+PageUp", _ => CycleFolio(-1), p => Folios.Count > 1);
        Reg("window.folio.explorer", "Explorateur de folios…", W, "F-20", "Ctrl+Shift+E", _ => Ui.ShowFolioExplorer(this), _ => Doc != null);
        Reg("window.data.table", "Tableur du projet…", W, "F-20", null, _ => Ui.ShowDataExplorer(this), _ => Doc != null);

        Reg("help.docs.open", "Ouvrir la documentation", H, "F-17", "F1", _ => OpenDocs());
        Reg("help.search", "Rechercher dans l'aide…", H, "F-17", null, p => Guard(() => SearchHelp(p as string)));
        Reg("help.whats.new", "Nouveautés de la version", H, "F-17", null, _ => OpenDocPage("nouveautes.md"));
        Reg("help.tutorial.start", "Didacticiel : étape suivante", H, "F-17", null, _ => ShowTutorialStep());
        Reg("help.report.issue", "Signaler un problème…", H, "F-17", null, _ => ReportIssue());
        Reg("help.log.open", "Ouvrir le journal d'événements", H, "F-17", null, _ => OpenEventLog());
        Reg("help.shortcuts.show", "Afficher les raccourcis", H, "F-17", null, _ => Ui.Info(ShortcutsDoc.PlainText(Registry)));
        Reg("help.shortcuts.sheet", "Aide-mémoire des raccourcis…", H, "F-17", "Shift+F1", _ => Ui.ShowShortcutSheet(this));
        Reg("help.license.info", "Informations sur la licence", H, "F-17", null, _ => Ui.Info(Text.Get("help.license.text")));
        Reg("help.license.thirdparty", "Licences des composants tiers", H, "F-17", null, _ => OpenThirdPartyNotices());
        Reg("help.about", "À propos de LammeCAD", H, "F-17", null,
            _ => Ui.ShowAbout(string.Format(Text.Current, Text.Get("mvm-commands.037"), AboutInfo.VersionOf(typeof(MainViewModel).Assembly)),
                Text.Get("cmd.help.license.thirdparty"), () => Registry.Execute("help.license.thirdparty")));
    }

    /// <summary>Mentions et textes de licence des composants tiers, installés à côté de l'exécutable (modifiable par les tests).</summary>
    internal string ThirdPartyNoticesPath { get; set; } = Path.Combine(AppContext.BaseDirectory, ThirdPartyNotices.FileName);

    /// <summary>Ouvre les mentions des composants tiers ; à défaut du fichier, la page « Licences » de la documentation.</summary>
    private void OpenThirdPartyNotices()
    {
        if (File.Exists(ThirdPartyNoticesPath)) Ui.OpenDocument(ThirdPartyNoticesPath);
        else OpenDocPage("licences.md");
    }

    /// <summary>Dossier de la documentation installée (copiée à côté de l'exécutable).</summary>
    /// <remarks>Par défaut : la langue de l'interface si sa documentation est installée, sinon le français.</remarks>
    public string? DocsDirectory { get; set; }

    internal static string DefaultDocsDirectory(string baseDir, string language)
    {
        var localized = Path.Combine(baseDir, "docs", "user", language);
        return File.Exists(Path.Combine(localized, "index.md")) ? localized : Path.Combine(baseDir, "docs", "user", "fr");
    }

    /// <summary>Ouvre <c>events.log</c> (créé vide au besoin) dans l'application associée aux fichiers texte.</summary>
    private void OpenEventLog()
    {
        if (EventLog?.Ensure() is not { } path) { Ui.Warn(Text.Get("help.log.missing")); return; }
        Ui.OpenDocument(path);
    }

    private void OpenDocs() => OpenDocPage("index.md");

    private string HelpDirectory => DocsDirectory ?? DefaultDocsDirectory(AppContext.BaseDirectory, Text.Current.TwoLetterISOLanguageName);

    private void OpenDocPage(string page)
    {
        var path = Path.Combine(HelpDirectory, page);
        if (!File.Exists(path)) { Ui.Warn(string.Format(Text.Current, Text.Get("help.docs.missing"), path)); return; }
        ShowHelpPage(path);
    }

    /// <summary>Page d'aide dans la fenêtre d'aide ; à défaut de fenêtre, par l'application associée du système.</summary>
    private void ShowHelpPage(string path)
    {
        if (!Ui.ShowHelp(path)) Ui.OpenDocument(path);
    }

    /// <summary>Dernière recherche dans l'aide (<c>help.search</c>).</summary>
    public IReadOnlyList<HelpHit>? LastHelpHits { get; private set; }

    /// <summary>Recherche dans les pages installées (langue de l'interface) ; résultats listés au journal, la page choisie est ouverte.</summary>
    private void SearchHelp(string? query)
    {
        bool interactive = query == null;
        query ??= Ui.PromptText(Text.Get("cmd.help.search"), Text.Get("helpsearch.prompt"));
        if (string.IsNullOrWhiteSpace(query)) return;
        var dir = HelpDirectory;
        if (!Directory.Exists(dir)) { Ui.Warn(string.Format(Text.Current, Text.Get("help.docs.missing"), dir)); return; }
        var pages = Directory.EnumerateFiles(dir, "*.md").Take(500)
            .Where(f => new FileInfo(f).Length <= 2 * 1024 * 1024)
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllText, StringComparer.Ordinal);
        var hits = HelpSearch.Find(pages, query);
        LastHelpHits = hits;
        if (hits.Count == 0) { Ui.Info(Text.Format("helpsearch.none", query.Trim())); return; }
        Log(Text.Format("helpsearch.count", hits.Count, query.Trim()));
        string Label(HelpHit h) => $"{Path.GetFileNameWithoutExtension(h.File)} — {(h.Section.Length > 0 ? h.Section : "…")}";
        foreach (var h in hits) Log("  " + Label(h) + (h.Excerpt.Length > 0 ? " : " + h.Excerpt : ""));
        var labels = hits.Select(Label).Distinct().ToList();
        string choice = labels[0];
        if (interactive && !Ui.EditForm(Text.Get("cmd.help.search"), new List<FormField> { new(Text.Get("helpsearch.open"), () => choice, v => choice = v, labels) }, () => null)) return;
        ShowHelpPage(Path.Combine(dir, hits.First(h => Label(h) == choice).File));
    }

    /// <summary>Didacticiel : affiche l'étape courante (première non faite d'après le projet) et l'avancement.</summary>
    private void ShowTutorialStep()
    {
        int i = Tutorial.Current(Doc.Entities.ToList());
        int n = Tutorial.Steps.Count;
        if (i == n) { Log(Text.Get("tutorial.done")); Ui.Info(Text.Get("tutorial.done")); return; }
        var text = Text.Format("tutorial.header", i + 1, n) + Environment.NewLine + Environment.NewLine + Text.Get("tutorial.step." + Tutorial.Steps[i].Key)
            + Environment.NewLine + Environment.NewLine + Text.Get("tutorial.next");
        Log(Text.Format("tutorial.header", i + 1, n));
        Ui.Info(text);
    }

    /// <summary>
    /// Page « nouveau ticket » du dépôt (même dépôt que les mises à jour), préremplie avec la version et le système ; rien n'est envoyé :
    /// le navigateur s'ouvre et l'utilisateur relit, complète et publie lui-même. Aucun chemin, nom de projet ni donnée personnelle.
    /// </summary>
    internal string IssueUrl()
    {
        var body = Text.Format("issue.body", AboutInfo.VersionOf(typeof(MainViewModel).Assembly), Environment.OSVersion.VersionString, Text.Current.Name);
        return $"https://github.com/{Updater.Owner}/{Updater.Repo}/issues/new?body={Uri.EscapeDataString(body)}";
    }

    private void ReportIssue()
    {
        Ui.OpenDocument(IssueUrl());
        Log(Text.Get("issue.opened"));
    }

    // ---------- outils ----------

    private Tool MakeTool(string id, FolioViewModel f, string? key) => id switch
    {
        "draw.line" => new LineTool(f.Context),
        "draw.rect" => new RectTool(f.Context),
        "draw.circle" => new CircleTool(f.Context),
        "draw.arc" => new ArcTool(f.Context),
        "draw.polyline" => new PolylineTool(f.Context),
        "draw.bus" => new BusTool(f.Context),
        "draw.text" => new TextTool(f.Context),
        "draw.wire" => new WireTool(f.Context),
        "symbol.insert" => new InsertSymbolTool(f.Context, key ?? throw new ArgumentException(Text.Get("mvm-commands.036"))),
        _ => new SelectTool(f.Context),
    };

    private void SetTool(string id, string? key = null) => ActiveFolio?.SetTool(MakeTool(id, ActiveFolio, key));

    public void ReturnToSelect(FolioViewModel f) => f.SetTool(new SelectTool(f.Context));

    private void InsertSymbol(object? p)
    {
        if (p is string key && Catalog.Find(key) != null) SetTool("symbol.insert", key);
        else InsertSymbolSearch();
    }

    /// <summary>Choix de la langue d'interface (fr|en) : enregistré dans <see cref="UiSettings"/>, appliqué au prochain démarrage.</summary>
    public void SetLanguage(string? language)
    {
        language ??= Ui.PromptText(Text.Get("x.language.title"), Text.Get("x.language.prompt"), UiPrefs.EffectiveLanguage());
        if (language == null) return;
        language = language.Trim().ToLowerInvariant();
        if (!Text.Languages.Contains(language)) { Log(Text.Format("x.language.invalid", language)); return; }
        UiPrefs.Language = language;
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.035") + ex.Message); return; }
        Log(Text.Format("x.language.saved", language));
    }

    private void OpenPalette()
    {
        if (Ui.ChooseCommand(Registry) is { } id) Registry.Execute(id);
    }

    private void CycleFolio(int step)
    {
        if (Folios.Count == 0) return;
        int i = ActiveFolio == null ? 0 : Folios.IndexOf(ActiveFolio);
        ActiveFolio = Folios[(i + step + Folios.Count) % Folios.Count];
    }

    /// <summary>Touches de l'outil courant (Échap, Entrée, R, M) quand aucun raccourci du registre ne s'applique.</summary>
    public bool HandleToolKey(string gesture)
    {
        var key = gesture switch { "Escape" => ToolKey.Escape, "Enter" or "Return" => ToolKey.Enter, "R" => ToolKey.Rotate, "M" => ToolKey.Mirror, _ => (ToolKey?)null };
        if (key == null || ActiveFolio == null) return false;
        ActiveFolio.SendKey(key.Value);
        return true;
    }

    // ---------- édition de folios ----------

    private void DeleteSelection()
    {
        var ids = ActiveFolio!.Selection.Ids.ToList();
        var layoutIds = ids.Where(i => Doc.Get(i) is LayoutItem or LayoutDimension).ToList();   // éléments d'implantation : liens vers un rail supprimé remis à nul
        using var tx = Doc.Begin(Text.Get("reportwindows.026"));
        if (layoutIds.Count > 0) LayoutCmds.DeleteItems(layoutIds);
        foreach (var id in ids.Except(layoutIds))
            if (Doc.Contains(id)) tx.Remove(id);
        tx.Commit();
    }

    private void RenameFolio()
    {
        var f = Doc.Get<Folio>(ActiveFolio!.FolioId);
        if (f == null) return;
        var name = Ui.PromptText(Text.Get("mvm-commands.031"), Text.Get("mvm-commands.032"), f.Name);
        RenameFolio(f.Id, name);
    }

    /// <summary>Renomme un folio (une transaction, annulable). Faux si le nom est vide, inchangé ou le folio introuvable.</summary>
    public bool RenameFolio(EntityId id, string? name)
    {
        if (Doc.Get<Folio>(id) is not { } f || string.IsNullOrWhiteSpace(name) || name.Trim() == f.Name) return false;
        using var tx = Doc.Begin(Text.Get("mvm-commands.031"));
        tx.Update(f with { Name = name.Trim() });
        tx.Commit();
        return true;
    }

    private void DeleteFolio()
    {
        var f = Doc.Get<Folio>(ActiveFolio!.FolioId);
        if (f == null) return;
        int n = Doc.EntitiesOf(f.Id).Count();
        if (!Ui.AskYesNo(Text.Format("mvm-commands.030", f.Name, n), warning: true)) return;
        FolioSvc.Delete(f.Id);
    }

    private void RenumberFolios()
    {
        FolioSvc.Renumber();
    }

    // ---------- fichiers ----------

    /// <summary>Propose d'enregistrer les modifications ; faux si l'utilisateur annule.</summary>
    public bool ConfirmDiscard()
    {
        if (!IsModified) return true;
        return Ui.AskYesNoCancel(Text.Get("mvm-commands.027")) switch
        {
            null => false,
            true => Save(),
            false => true,
        };
    }

    private void NewProject()
    {
        if (NewProjectByDialog()) return;
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(NewProjectDocument(), null, null, false);
        // Nom du projet, client, affaire… saisis d'emblée (cartouche, page de garde, export) ; annuler garde les valeurs par défaut.
        if (Doc.Info != null)
        {
            EditProjectProperties(null);
            Doc.ClearHistory();
            History.Rebuild();
        }
    }

    public void Open(string? path) => Open(path, readOnly: false);

    /// <summary>
    /// Ouvre un projet. En lecture seule (<paramref name="readOnly"/>, fichier en lecture seule sur disque, ou fichier verrouillé par une autre
    /// instance et accepté par l'utilisateur) : lecture sur une copie, aucun verrou ni fichier créé à côté du projet, aucune modification possible.
    /// </summary>
    public void Open(string? path, bool readOnly)
    {
        path ??= Ui.PickOpenFile(FileFilter, Text.Get("mvm-commands.025"));
        if (path == null) return;
        // Contrôles avant de proposer d'enregistrer : un fichier introuvable ou déjà ouvert ne doit pas poser de question.
        if (!File.Exists(path)) { Ui.Warn(Text.Format("mvm-commands.024", path)); return; }
        if (_path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) return;
        string? reason = readOnly ? "ro.reason.user" : null;
        if (reason == null && IsReadOnlyOnDisk(path)) reason = "ro.reason.disk";
        ProjectFileLock? lk = null;
        if (reason == null)
        {
            lk = ProjectFileLock.TryAcquire(path);
            if (lk == null)
            {
                if (!Ui.AskYesNo(Text.Format("ro.ask.locked", ProjectFileLock.ReadOwner(path) ?? "autre instance"))) return;
                reason = "ro.reason.locked";
            }
        }
        if (!ConfirmDiscard()) { lk?.Dispose(); return; }
        try
        {
            var file = reason == null ? ProjectStore.OpenProject(path) : ProjectStore.OpenReadOnly(path);
            _autosave.Discard(_path);
            SetDocument(file.Document, path, lk, false, file.Revisions);
            SetReadOnly(reason);
            AddRecent(path);
            Log(Text.Format("mvm-commands.022", path));
            if (reason != null) Log(Text.Get(reason));
            foreach (var w in file.Warnings) Log(Text.Get("mvm-commands.021") + w);   // révisions corrompues : le projet est ouvert, elles sont isolées
        }
        catch (Exception ex)
        {
            lk?.Dispose();
            Ui.Error(Text.Format("mvm-commands.020", ex.Message));
        }
    }

    private static bool IsReadOnlyOnDisk(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Enregistre ; un projet en lecture seule passe par « Enregistrer sous » (copie modifiable).</summary>
    public bool Save() => _path == null || Doc.IsReadOnly ? SaveAs() : SaveTo(_path, null);

    private bool SaveAs()
    {
        var chosen = Ui.PickSaveFile(FileFilter, Text.Get("mvm-commands.019"), ".vcad", Doc.Info?.Name ?? "projet");
        if (chosen == null) return false;
        bool same = _path != null && string.Equals(Path.GetFullPath(chosen), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase);
        if (same && Doc.IsReadOnly) { Ui.Warn(Text.Get("ro.saveas.same")); return false; }   // le fichier ouvert en lecture seule n'est jamais écrasé
        ProjectFileLock? lk = null;
        if (!same)
        {
            lk = ProjectFileLock.TryAcquire(chosen);
            if (lk == null) { Ui.Warn(Text.Get("mvm-commands.018")); return false; }
        }
        return SaveTo(chosen, lk);
    }

    private bool SaveTo(string path, ProjectFileLock? newLock)
    {
        EmbedUserSymbols();   // le fichier emporte les symboles utilisateur qu'il utilise (ouverture à l'identique sur un autre poste)
        try { ProjectStore.Save(Doc, Revisions, path); }
        catch (Exception ex)
        {
            newLock?.Dispose();
            Ui.Error(Text.Format("mvm-commands.017", ex.Message));
            return false;
        }
        if (newLock != null) { _lock?.Dispose(); _lock = newLock; }
        _autosave.Discard(_path);
        _autosave.Discard(path);
        _path = path;
        _recovered = false;
        if (Doc.IsReadOnly) SetReadOnly(null);   // la copie enregistrée est modifiable
        AddRecent(path);
        Log(Text.Format("mvm-commands.016", path));
        Refresh();
        return true;
    }

    private void AddRecent(string path)
    {
        Settings.AddRecent(path);
        SaveSettings();
        UpdateJumpList();
        MenusChanged?.Invoke();
    }

    public void UpdateJumpList()
    {
        try { Ui.UpdateJumpList(Settings.RecentProjects.Where(File.Exists)); }
        catch (Exception ex) { Log(Text.Get("mvm-commands.015") + ex.Message); }
    }

    /// <summary>Écrit la copie de récupération si le projet est modifié et l'enregistrement automatique activé (minuterie, 60 s par défaut).</summary>
    public void AutosaveNow()
    {
        if (!Settings.AutosaveEnabled || !IsModified) return;
        try { _autosave.Write(Doc, Revisions, _path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.014") + ex.Message); }
    }

    /// <summary>
    /// Échéance de la minuterie : même copie que <see cref="AutosaveNow"/>, mais écrite hors du fil de l'interface (un gros projet ne fige plus
    /// l'application chaque minute). L'instantané est pris tout de suite ; l'erreur éventuelle est journalisée au retour sur le fil de l'interface.
    /// </summary>
    internal async Task AutosaveInBackgroundAsync()
    {
        if (!Settings.AutosaveEnabled || !IsModified) return;
        try
        {
            if (_autosave.WriteInBackground(Doc, Revisions, _path) is { } write) await write;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException) { Log(Text.Get("mvm-commands.014") + ex.Message); }
    }

    /// <summary>Extensions acceptées en argument de démarrage (double-clic dans l'Explorateur) : projet, base d'articles, cartouche.</summary>
    public static readonly IReadOnlyList<string> StartupExtensions = new[] { ".vcad", ".vlib", ".vtb" };

    /// <summary>Premier argument de la ligne de commande portant une extension de <see cref="StartupExtensions"/> ; nul sinon.</summary>
    public static string? StartupFileOf(IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.FirstOrDefault(a => StartupExtensions.Any(e => a.EndsWith(e, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Démarrage (après affichage de la fenêtre) : bibliothèque en arrière-plan, fichier passé en argument ou récupération. Argument <c>.vcad</c> : projet ouvert
    /// (pas de proposition de récupération) ; <c>.vlib</c> : base d'articles ouverte comme par <c>catalog.open</c> (à la place de la dernière base), puis
    /// démarrage normal ; <c>.vtb</c> : cartouche importé dans le projet vierge comme par <c>titleblock.import</c>. Fichier invalide : message clair, rien d'autre.
    /// </summary>
    public void Startup(string? argPath)
    {
        if (_opt.LoadLibrary) _ = LoadLibraryAsync();
        bool catalogArg = argPath != null && argPath.EndsWith(".vlib", StringComparison.OrdinalIgnoreCase);
        bool catalogOpened = catalogArg && StartupFile(argPath!, "shell.open.vlib", () => OpenCatalog(argPath));
        if (_opt.LoadArticles && !catalogOpened) StartArticleCatalog();
        UpdateJumpList();
        if (_opt.CheckUpdatesAtStartup) _ = CheckForUpdateAtStartupAsync();   // en tâche de fond : le démarrage n'attend pas le réseau
        if (argPath != null && !catalogArg)
        {
            if (argPath.EndsWith(".vtb", StringComparison.OrdinalIgnoreCase)) StartupFile(argPath, "shell.open.vtb", () => ImportTitleBlock(argPath));
            else Open(argPath);
            return;
        }
        var entries = _autosave.FindRecoverable();
        if (entries.Count == 0)
        {
            if (Ui.RequiresProjectAtStart) RequireSavedProject();
            else if (ShowStartScreenAtLaunch) Ui.ShowStartScreen(this);
            return;
        }
        var start = Doc;
        if (entries.Count > 1) { RecoveryList(entries); RequireSavedAfterRecovery(start); return; }   // liste de récupération : ouvrir, supprimer ou plus tard
        var entry = entries[0];
        string src = entry.SourcePath;
        string what = src == "" ? Text.Get("mvm-commands.013") : Path.GetFileName(src);
        if (!Ui.AskYesNo(Text.Format("mvm-commands.012", what, entry.SavedUtc.ToLocalTime())))
        {
            _autosave.DiscardEntry(entry);
            if (Ui.RequiresProjectAtStart) RequireSavedProject();
            return;
        }
        OpenRecovery(entry);
        RequireSavedAfterRecovery(start);
    }

    /// <summary>
    /// Démarrage obligatoire après la question de récupération : une copie restaurée sans fichier d'origine doit être enregistrée (« Enregistrer sous ») ;
    /// refus ou aucune copie ouverte → écran d'accueil obligatoire.
    /// </summary>
    private void RequireSavedAfterRecovery(ProjectDocument before)
    {
        if (!Ui.RequiresProjectAtStart || _path != null) return;
        bool restored = !ReferenceEquals(before, Doc);
        if (restored && SaveAs()) return;
        if (restored) Ui.Info(Text.Get("start.required.save"));
        RequireSavedProject();
    }

    /// <summary>
    /// Lancement sans fichier : l'écran d'accueil revient tant qu'aucun projet n'est enregistré sur disque. Un projet créé (nouveau, modèle, import)
    /// sans dossier passe par « Enregistrer sous » ; refuser ramène à l'écran d'accueil ; fermer l'écran d'accueil quitte l'application.
    /// </summary>
    internal void RequireSavedProject()
    {
        while (_path == null)
        {
            if (Ui.PickRequiredStart(this) is not { } choice) { ExitRequested?.Invoke(); return; }
            var before = Doc;
            Registry.Execute(choice.Id, choice.Parameter);
            if (_path != null || ReferenceEquals(before, Doc)) continue;   // projet ouvert, ou commande sans nouveau projet (raccourcis, aide…)
            if (!SaveAs()) Ui.Info(Text.Get("start.required.save"));
        }
    }

    /// <summary>
    /// Exécute l'ouverture d'un fichier reçu au démarrage ; tout refus (fichier absent, illisible, d'un autre format, cartouche invalide) devient un message
    /// clair « Impossible d'ouvrir … : motif » (journal + avertissement), sans plantage. Vrai si l'action a abouti.
    /// </summary>
    private bool StartupFile(string path, string messageKey, Action action)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path)) { StartupRefused(messageKey, name, Text.Get("shell.open.missing")); return false; }
        try { action(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException or ProjectCorruptedException
                                   or InvalidOperationException or ArgumentException or FormatException or JsonException)
        {
            StartupRefused(messageKey, name, ex.Message);
            return false;
        }
    }

    private void StartupRefused(string messageKey, string name, string reason)
    {
        var message = Text.Format(messageKey, name, reason);
        Log(message);
        Ui.Warn(message);
    }

    /// <summary>Simule un arrêt brutal (tests) : le système libère verrou et propriété des copies de récupération, rien n'est supprimé.</summary>
    internal void AbandonWithoutCleanup() { _autosaveTimer?.Stop(); _autosave.Dispose(); _lock?.Dispose(); _lock = null; }

    /// <summary>Fermeture propre confirmée : retire la copie de récupération, libère le verrou, enregistre les préférences.</summary>
    public void Shutdown()
    {
        Chrome.Flush();
        _autosaveTimer?.Stop();
        _autosave.Discard(_path);
        _autosave.Dispose();
        _lock?.Dispose();
        _lock = null;
        SaveSettings();
    }

    // ---------- raccourcis / association ----------

    public void ExportShortcuts()
    {
        var file = Ui.PickSaveFile(Text.Get("mvm-commands.007"), Text.Get("mvm-commands.009"), ".json", "lammecad-raccourcis");
        if (file == null) return;
        try { File.WriteAllText(file, Registry.ExportShortcutProfile()); Log(Text.Get("mvm-commands.008") + file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Ui.Error(ex.Message); }
    }

    public void ImportShortcuts()
    {
        var file = Ui.PickOpenFile(Text.Get("mvm-commands.007"), Text.Get("mvm-commands.006"));
        if (file == null) return;
        try
        {
            var unknown = Registry.ImportShortcutProfile(File.ReadAllText(file));
            Log(unknown.Count == 0 ? Text.Get("mvm-commands.005") : Text.Get("mvm-commands.004") + string.Join(", ", unknown));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Ui.Error(Text.Get("mvm-commands.003") + ex.Message);
        }
    }

    private void RegisterAssociation()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        try
        {
            Ui.RegisterFileAssociation(exe);
            Ui.Info(Text.Get("mvm-commands.002"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Ui.Warn(Text.Get("mvm-commands.001") + ex.Message);
        }
    }
}
