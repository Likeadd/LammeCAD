using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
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
        Reg("env.shortcuts.config", "Configurer les raccourcis…", T, "F-21", null, _ => new ShortcutsWindow(this) { Owner = Owner }.ShowDialog());
        Reg("tools.shortcuts.import", "Importer un profil de raccourcis…", T, "F-21", null, _ => ImportShortcuts());
        Reg("tools.shortcuts.export", "Exporter le profil de raccourcis…", T, "F-21", null, _ => ExportShortcuts());
        Reg("tools.register-file-association", "Associer les fichiers .vcad à VoltCAD", T, "F-01", null, _ => RegisterAssociation(), sep: true);

        Reg("window.folio.next", "Folio suivant", W, "F-17", "Ctrl+PageDown", _ => CycleFolio(1), p => Folios.Count > 1);
        Reg("window.folio.previous", "Folio précédent", W, "F-17", "Ctrl+PageUp", _ => CycleFolio(-1), p => Folios.Count > 1);

        Reg("help.about", "À propos de VoltCAD", H, "F-17", null,
            _ => MessageBox.Show(Owner, "VoltCAD 0.1.0\nCAO électrique — symboles IEC 60617 / ANSI / JIC recréés.", "À propos", MessageBoxButton.OK, MessageBoxImage.Information));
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
        OnPropertyChanged(nameof(IsDark));
        ThemeChanged?.Invoke();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    private void OpenPalette()
    {
        var w = new PaletteWindow(Registry) { Owner = Owner };
        if (w.ShowDialog() == true && w.Chosen != null) Registry.Execute(w.Chosen);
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
        using var tx = Doc.Begin("Supprimer");
        foreach (var id in ActiveFolio!.Selection.Ids.ToList())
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
        var name = PromptWindow.Ask(Owner, "Renommer le folio", "Nom du folio :", f.Name);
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
        if (MessageBox.Show(Owner, $"Supprimer le folio « {f.Name} » et ses {n} objet(s) ?", "VoltCAD", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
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

    private bool Ask(string text, MessageBoxButton b, out MessageBoxResult r)
    {
        r = MessageBox.Show(Owner, text, "VoltCAD", b, MessageBoxImage.Question);
        return r != MessageBoxResult.Cancel;
    }

    /// <summary>Propose d'enregistrer les modifications ; faux si l'utilisateur annule.</summary>
    public bool ConfirmDiscard()
    {
        if (!IsModified) return true;
        if (!Ask("Enregistrer les modifications du projet ?", MessageBoxButton.YesNoCancel, out var r)) return false;
        return r != MessageBoxResult.Yes || Save();
    }

    private void NewProject()
    {
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(ProjectDocument.CreateNew("Nouveau projet"), null, null, false);
    }

    public void Open(string? path)
    {
        if (!ConfirmDiscard()) return;
        if (path == null)
        {
            var dlg = new OpenFileDialog { Filter = FileFilter, Title = "Ouvrir un projet" };
            if (dlg.ShowDialog(Owner) != true) return;
            path = dlg.FileName;
        }
        if (!File.Exists(path)) { MessageBox.Show(Owner, $"Fichier introuvable :\n{path}", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) return;
        var lk = ProjectFileLock.TryAcquire(path);
        if (lk == null)
        {
            MessageBox.Show(Owner, $"Ce projet est déjà ouvert ({ProjectFileLock.ReadOwner(path) ?? "autre instance"}).", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var doc = ProjectStore.Open(path);
            _autosave.Discard(_path);
            SetDocument(doc, path, lk, false);
            AddRecent(path);
            Log($"Projet ouvert : {path}");
        }
        catch (Exception ex)
        {
            lk.Dispose();
            MessageBox.Show(Owner, $"Impossible d'ouvrir le projet :\n{ex.Message}", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public bool Save() => _path == null ? SaveAs() : SaveTo(_path, null);

    private bool SaveAs()
    {
        var dlg = new SaveFileDialog { Filter = FileFilter, Title = "Enregistrer sous", DefaultExt = ".vcad", FileName = Doc.Info?.Name ?? "projet" };
        if (dlg.ShowDialog(Owner) != true) return false;
        bool same = _path != null && string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase);
        ProjectFileLock? lk = null;
        if (!same)
        {
            lk = ProjectFileLock.TryAcquire(dlg.FileName);
            if (lk == null) { MessageBox.Show(Owner, "Ce fichier est utilisé par une autre instance.", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }
        return SaveTo(dlg.FileName, lk);
    }

    private bool SaveTo(string path, ProjectFileLock? newLock)
    {
        try { ProjectStore.Save(Doc, path); }
        catch (Exception ex)
        {
            newLock?.Dispose();
            MessageBox.Show(Owner, $"Échec de l'enregistrement (le fichier d'origine est intact) :\n{ex.Message}", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Error);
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
        try { WindowsIntegration.UpdateJumpList(Settings.RecentProjects.Where(File.Exists)); }
        catch (Exception ex) { Log("Jump List non mise à jour : " + ex.Message); }
    }

    private void AutosaveNow()
    {
        if (!IsModified) return;
        try { _autosave.Write(Doc, _path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Sauvegarde automatique impossible : " + ex.Message); }
    }

    /// <summary>Démarrage (après affichage de la fenêtre) : bibliothèque en arrière-plan, fichier passé en argument ou récupération.</summary>
    public void Startup(string? argPath)
    {
        _ = LoadLibraryAsync();
        UpdateJumpList();
        if (argPath != null) { Open(argPath); return; }
        var entry = _autosave.FindRecoverable().FirstOrDefault();
        if (entry == null) return;
        string src = entry.SourcePath;
        string what = src == "" ? "un projet non enregistré" : Path.GetFileName(src);
        if (!Ask($"Une copie de récupération de {what} ({entry.SavedUtc.ToLocalTime():g}) a été trouvée.\nLa restaurer ?", MessageBoxButton.YesNo, out var r) || r != MessageBoxResult.Yes)
        {
            _autosave.Discard(src == "" ? null : src);
            return;
        }
        try
        {
            var doc = ProjectStore.Open(entry.AutosavePath);
            var lk = src == "" ? null : ProjectFileLock.TryAcquire(src);
            SetDocument(doc, lk == null ? null : src, lk, true);
            Log("Copie de récupération restaurée : enregistrez le projet pour la conserver.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(Owner, $"Copie de récupération illisible :\n{ex.Message}", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Fermeture propre confirmée : retire la copie de récupération, libère le verrou, enregistre les préférences.</summary>
    public void Shutdown()
    {
        _autosaveTimer.Stop();
        _autosave.Discard(_path);
        _lock?.Dispose();
        _lock = null;
        SaveSettings();
    }

    // ---------- raccourcis / association ----------

    public void ExportShortcuts()
    {
        var dlg = new SaveFileDialog { Filter = "Profil de raccourcis (*.json)|*.json", DefaultExt = ".json", FileName = "voltcad-raccourcis" };
        if (dlg.ShowDialog(Owner) != true) return;
        try { File.WriteAllText(dlg.FileName, Registry.ExportShortcutProfile()); Log("Profil de raccourcis exporté : " + dlg.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(Owner, ex.Message, "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    public void ImportShortcuts()
    {
        var dlg = new OpenFileDialog { Filter = "Profil de raccourcis (*.json)|*.json" };
        if (dlg.ShowDialog(Owner) != true) return;
        try
        {
            var unknown = Registry.ImportShortcutProfile(File.ReadAllText(dlg.FileName));
            Log(unknown.Count == 0 ? "Profil de raccourcis importé." : "Profil importé ; commandes inconnues ignorées : " + string.Join(", ", unknown));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show(Owner, "Profil illisible : " + ex.Message, "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RegisterAssociation()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        try
        {
            WindowsIntegration.RegisterFileAssociation(exe);
            MessageBox.Show(Owner, "Les fichiers .vcad s'ouvriront avec cette copie de VoltCAD.", "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageBox.Show(Owner, "Association impossible : " + ex.Message, "VoltCAD", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
