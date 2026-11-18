using System.Text.Json;
using VoltCAD.Application.Commands;
using VoltCAD.Application.Documents;
using VoltCAD.Rendering;
using VoltCAD.Application.Tools;
using VoltCAD.Domain.Entities;
using VoltCAD.Infrastructure.Locking;
using VoltCAD.Infrastructure.Persistence;

namespace VoltCAD.UI.ViewModels;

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
        Reg("file.save", "Enregistrer", F, "F-01", "Ctrl+S", _ => Save(), sep: true);
        Reg("file.save.as", "Enregistrer sous…", F, "F-01", "Ctrl+Shift+S", _ => SaveAs());
        Reg("file.exit", "Quitter", F, "F-01", "Alt+F4", _ => ExitRequested?.Invoke(), sep: true);

        Reg("edit.undo", "Annuler", E, "F-02", "Ctrl+Z", _ => Doc.Undo(), _ => Doc.CanUndo);
        Reg("edit.redo", "Rétablir", E, "F-02", "Ctrl+Y", _ => Doc.Redo(), _ => Doc.CanRedo);
        Reg("edit.delete", "Supprimer la sélection", E, "F-02", "Delete", _ => DeleteSelection(), HasSelection, sep: true);
        Reg("edit.select.all", "Tout sélectionner", E, "F-02", "Ctrl+A",
            _ => ActiveFolio!.Selection.Set(Doc.EntitiesOf(ActiveFolio.FolioId).Select(x => x.Id)), HasFolio);
        Reg("draw.select", "Outil de sélection", E, "F-02", null, _ => SetTool("draw.select"), HasFolio, sep: true, isTool: true);
        Reg("folio.rename", "Renommer le folio…", E, "F-20", "F2", _ => RenameFolio(), HasFolio, sep: true);
        Reg("folio.delete", "Supprimer le folio", E, "F-20", null, _ => DeleteFolio(), p => ActiveFolio != null && Folios.Count > 1);
        Reg("folio.renumber", "Renuméroter les folios", E, "F-20", null, _ => RenumberFolios());

        Reg("view.zoom.in", "Zoom avant", V, "F-02", "Ctrl+Add", _ => ActiveFolio!.ZoomBy(1.25), HasFolio);
        Reg("view.zoom.out", "Zoom arrière", V, "F-02", "Ctrl+Subtract", _ => ActiveFolio!.ZoomBy(0.8), HasFolio);
        Reg("view.zoom.fit", "Zoom étendu", V, "F-02", "Ctrl+0", _ => ActiveFolio!.ZoomExtents(), HasFolio);
        Reg("view.theme.toggle", "Thème clair / sombre", V, "F-17", "Ctrl+Shift+T", _ => ToggleTheme(), sep: true);

        Reg("symbol.insert", "Insérer un symbole", I, "F-03", null, InsertSymbol, HasFolio, isTool: true);
        Reg("draw.wire", "Fil", I, "F-04", "W", _ => SetTool("draw.wire"), HasFolio, isTool: true);
        Reg("draw.line", "Ligne", I, "F-02", "L", _ => SetTool("draw.line"), HasFolio, sep: true, isTool: true);
        Reg("draw.rect", "Rectangle", I, "F-02", null, _ => SetTool("draw.rect"), HasFolio, isTool: true);
        Reg("draw.circle", "Cercle", I, "F-02", null, _ => SetTool("draw.circle"), HasFolio, isTool: true);
        Reg("draw.arc", "Arc", I, "F-02", null, _ => SetTool("draw.arc"), HasFolio, isTool: true);
        Reg("draw.polyline", "Polyligne", I, "F-02", null, _ => SetTool("draw.polyline"), HasFolio, isTool: true);
        Reg("draw.text", "Texte", I, "F-02", "T", _ => SetTool("draw.text"), HasFolio, isTool: true);
        Reg("folio.add", "Nouveau folio", I, "F-20", null, _ => AddFolio(), sep: true);

        Reg("tools.command-palette", "Palette de commandes…", T, "F-17", "Ctrl+Shift+P", _ => OpenPalette());
        Reg("env.shortcuts.config", "Configurer les raccourcis…", T, "F-21", null, _ => Ui.ShowShortcutsEditor(this));
        Reg("tools.shortcuts.import", "Importer un profil de raccourcis…", T, "F-21", null, _ => ImportShortcuts());
        Reg("tools.shortcuts.export", "Exporter le profil de raccourcis…", T, "F-21", null, _ => ExportShortcuts());
        Reg("tools.register-file-association", "Associer les fichiers .vcad à VoltCAD", T, "F-01", null, _ => RegisterAssociation(), sep: true);

        Reg("window.folio.next", "Folio suivant", W, "F-17", "Ctrl+PageDown", _ => CycleFolio(1), p => Folios.Count > 1);
        Reg("window.folio.previous", "Folio précédent", W, "F-17", "Ctrl+PageUp", _ => CycleFolio(-1), p => Folios.Count > 1);

        Reg("help.about", "À propos de VoltCAD", H, "F-17", null,
            _ => Ui.Info("VoltCAD 0.1.0\nCAO électrique — symboles IEC 60617 / ANSI / JIC recréés."));
    }

    // ---------- outils ----------

    private Tool MakeTool(string id, FolioViewModel f, string? key) => id switch
    {
        "draw.line" => new LineTool(f.Context),
        "draw.rect" => new RectTool(f.Context),
        "draw.circle" => new CircleTool(f.Context),
        "draw.arc" => new ArcTool(f.Context),
        "draw.polyline" => new PolylineTool(f.Context),
        "draw.text" => new TextTool(f.Context),
        "draw.wire" => new WireTool(f.Context),
        "symbol.insert" => new InsertSymbolTool(f.Context, key ?? throw new ArgumentException("clé de symbole requise")),
        _ => new SelectTool(f.Context),
    };

    private void SetTool(string id, string? key = null) => ActiveFolio?.SetTool(MakeTool(id, ActiveFolio, key));

    public void ReturnToSelect(FolioViewModel f) => f.SetTool(new SelectTool(f.Context));

    private void InsertSymbol(object? p)
    {
        if (p is string key && Catalog.Find(key) != null) SetTool("symbol.insert", key);
        else ShowLibraryRequested?.Invoke();
    }

    private void ToggleTheme()
    {
        _dark = !_dark;
        Options.Theme = _dark ? Theme.Dark : Theme.Light;
        UiPrefs.DarkTheme = _dark;
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Thème non enregistré : " + ex.Message); }
        OnPropertyChanged(nameof(IsDark));
        ThemeChanged?.Invoke();
        foreach (var f in Folios) f.RaiseRedraw();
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
        using var tx = Doc.Begin("Supprimer");
        if (layoutIds.Count > 0) LayoutCmds.DeleteItems(layoutIds);
        foreach (var id in ids.Except(layoutIds))
            if (Doc.Contains(id)) tx.Remove(id);
        tx.Commit();
    }

    private void AddFolio()
    {
        int n = Doc.Folios.Select(f => f.Number).DefaultIfEmpty(0).Max() + 1;
        using var tx = Doc.Begin("Nouveau folio");
        tx.Add(new Folio { Id = EntityId.New(), Name = $"Folio {n}", Number = n });
        tx.Commit();
    }

    private void RenameFolio()
    {
        var f = Doc.Get<Folio>(ActiveFolio!.FolioId);
        if (f == null) return;
        var name = Ui.PromptText("Renommer le folio", "Nom du folio :", f.Name);
        if (string.IsNullOrWhiteSpace(name) || name == f.Name) return;
        using var tx = Doc.Begin("Renommer le folio");
        tx.Update(f with { Name = name.Trim() });
        tx.Commit();
    }

    private void DeleteFolio()
    {
        var f = Doc.Get<Folio>(ActiveFolio!.FolioId);
        if (f == null) return;
        int n = Doc.EntitiesOf(f.Id).Count();
        if (!Ui.AskYesNo($"Supprimer le folio « {f.Name} » et ses {n} objet(s) ?", warning: true)) return;
        using var tx = Doc.Begin("Supprimer le folio");
        tx.RemoveCascade(f.Id);
        tx.Commit();
    }

    private void RenumberFolios()
    {
        using var tx = Doc.Begin("Renuméroter les folios");
        int i = 1;
        foreach (var f in Doc.Folios.ToList())
        {
            if (f.Number != i) tx.Update(f with { Number = i });
            i++;
        }
        tx.Commit();
    }

    // ---------- fichiers ----------

    /// <summary>Propose d'enregistrer les modifications ; faux si l'utilisateur annule.</summary>
    public bool ConfirmDiscard()
    {
        if (!IsModified) return true;
        return Ui.AskYesNoCancel("Enregistrer les modifications du projet ?") switch
        {
            null => false,
            true => Save(),
            false => true,
        };
    }

    private void NewProject()
    {
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(ProjectDocument.CreateNew("Nouveau projet"), null, null, false);
    }

    public void Open(string? path)
    {
        path ??= Ui.PickOpenFile(FileFilter, "Ouvrir un projet");
        if (path == null) return;
        // Contrôles avant de proposer d'enregistrer : un fichier introuvable ou déjà ouvert ne doit pas poser de question.
        if (!File.Exists(path)) { Ui.Warn($"Fichier introuvable :\n{path}"); return; }
        if (_path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) return;
        if (!ConfirmDiscard()) return;
        var lk = ProjectFileLock.TryAcquire(path);
        if (lk == null)
        {
            Ui.Warn($"Ce projet est déjà ouvert ({ProjectFileLock.ReadOwner(path) ?? "autre instance"}).");
            return;
        }
        try
        {
            var file = ProjectStore.OpenProject(path);
            _autosave.Discard(_path);
            SetDocument(file.Document, path, lk, false, file.Revisions);
            AddRecent(path);
            Log($"Projet ouvert : {path}");
            foreach (var w in file.Warnings) Log("Avertissement : " + w);   // révisions corrompues : le projet est ouvert, elles sont isolées
        }
        catch (Exception ex)
        {
            lk.Dispose();
            Ui.Error($"Impossible d'ouvrir le projet :\n{ex.Message}");
        }
    }

    public bool Save() => _path == null ? SaveAs() : SaveTo(_path, null);

    private bool SaveAs()
    {
        var chosen = Ui.PickSaveFile(FileFilter, "Enregistrer sous", ".vcad", Doc.Info?.Name ?? "projet");
        if (chosen == null) return false;
        bool same = _path != null && string.Equals(Path.GetFullPath(chosen), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase);
        ProjectFileLock? lk = null;
        if (!same)
        {
            lk = ProjectFileLock.TryAcquire(chosen);
            if (lk == null) { Ui.Warn("Ce fichier est utilisé par une autre instance."); return false; }
        }
        return SaveTo(chosen, lk);
    }

    private bool SaveTo(string path, ProjectFileLock? newLock)
    {
        try { ProjectStore.Save(Doc, Revisions, path); }
        catch (Exception ex)
        {
            newLock?.Dispose();
            Ui.Error($"Échec de l'enregistrement (le fichier d'origine est intact) :\n{ex.Message}");
            return false;
        }
        if (newLock != null) { _lock?.Dispose(); _lock = newLock; }
        _autosave.Discard(_path);
        _autosave.Discard(path);
        _path = path;
        _recovered = false;
        AddRecent(path);
        Log($"Projet enregistré : {path}");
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
        catch (Exception ex) { Log("Jump List non mise à jour : " + ex.Message); }
    }

    /// <summary>Écrit la copie de récupération si le projet est modifié (minuterie de 60 s).</summary>
    public void AutosaveNow()
    {
        if (!IsModified) return;
        try { _autosave.Write(Doc, Revisions, _path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Sauvegarde automatique impossible : " + ex.Message); }
    }

    /// <summary>Démarrage (après affichage de la fenêtre) : bibliothèque en arrière-plan, fichier passé en argument ou récupération.</summary>
    public void Startup(string? argPath)
    {
        if (_opt.LoadLibrary) _ = LoadLibraryAsync();
        if (_opt.LoadArticles) StartArticleCatalog();
        UpdateJumpList();
        if (argPath != null) { Open(argPath); return; }
        var entry = _autosave.FindRecoverable().FirstOrDefault();
        if (entry == null) return;
        string src = entry.SourcePath;
        string what = src == "" ? "un projet non enregistré" : Path.GetFileName(src);
        if (!Ui.AskYesNo($"Une copie de récupération de {what} ({entry.SavedUtc.ToLocalTime():g}) a été trouvée.\nLa restaurer ?"))
        {
            _autosave.Discard(src == "" ? null : src);
            return;
        }
        try
        {
            var file = ProjectStore.OpenProject(entry.AutosavePath);
            var lk = src == "" ? null : ProjectFileLock.TryAcquire(src);
            SetDocument(file.Document, lk == null ? null : src, lk, true, file.Revisions);
            Log("Copie de récupération restaurée : enregistrez le projet pour la conserver.");
        }
        catch (Exception ex)
        {
            Ui.Warn($"Copie de récupération illisible :\n{ex.Message}");
        }
    }

    /// <summary>Simule un arrêt brutal (tests) : le système libère verrou et propriété des copies de récupération, rien n'est supprimé.</summary>
    internal void AbandonWithoutCleanup() { _autosaveTimer?.Stop(); _autosave.Dispose(); _lock?.Dispose(); _lock = null; }

    /// <summary>Fermeture propre confirmée : retire la copie de récupération, libère le verrou, enregistre les préférences.</summary>
    public void Shutdown()
    {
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
        var file = Ui.PickSaveFile("Profil de raccourcis (*.json)|*.json", "Exporter le profil", ".json", "voltcad-raccourcis");
        if (file == null) return;
        try { File.WriteAllText(file, Registry.ExportShortcutProfile()); Log("Profil de raccourcis exporté : " + file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Ui.Error(ex.Message); }
    }

    public void ImportShortcuts()
    {
        var file = Ui.PickOpenFile("Profil de raccourcis (*.json)|*.json", "Importer un profil");
        if (file == null) return;
        try
        {
            var unknown = Registry.ImportShortcutProfile(File.ReadAllText(file));
            Log(unknown.Count == 0 ? "Profil de raccourcis importé." : "Profil importé ; commandes inconnues ignorées : " + string.Join(", ", unknown));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Ui.Error("Profil illisible : " + ex.Message);
        }
    }

    private void RegisterAssociation()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        try
        {
            Ui.RegisterFileAssociation(exe);
            Ui.Info("Les fichiers .vcad s'ouvriront avec cette copie de VoltCAD.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Ui.Warn("Association impossible : " + ex.Message);
        }
    }
}
