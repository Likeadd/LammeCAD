using VoltCAD.Application.Clipboard;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Macros;
using VoltCAD.Application.Tools;
using VoltCAD.Domain;
using VoltCAD.Domain.Macros;
using VoltCAD.Infrastructure.Macros;

namespace VoltCAD.UI.ViewModels;

/// <summary>Paramètre de <c>macro.create</c> (tests, scripts) ; <see cref="Overwrite"/> remplace une macro de même nom sans question.</summary>
public sealed record MacroCreateArgs(string Name, string Category = "", string Description = "", MacroAnchor Anchor = MacroAnchor.BottomLeft,
    bool RenumberTags = true, IReadOnlyList<MacroVariable>? Variables = null, bool Overwrite = false, bool InProject = false);

/// <summary>Paramètre de <c>macro.insert</c> : nom de la macro et valeurs des variables (nul : formulaire si la macro a des variables).</summary>
public sealed record MacroInsertArgs(string Name, IReadOnlyDictionary<string, string>? Values = null);

/// <summary>Paramètre de <c>macro.edit</c> : champs nuls = inchangés (sans paramètre : formulaire sur la macro choisie).</summary>
public sealed record MacroEditArgs(string Name, string? Category = null, string? Description = null, bool? RenumberTags = null,
    IReadOnlyDictionary<string, string>? Defaults = null);

/// <summary>
/// Paramètre de <c>macro.rename</c> / <c>macro.delete</c> / <c>macro.export</c> / <c>macro.import</c> : <see cref="Target"/> = nouveau nom
/// ou chemin du fichier (vide = demandé) ; <see cref="Confirmed"/> : suppression sans question.
/// </summary>
public sealed record MacroFileArgs(string Name = "", string Target = "", bool Confirmed = false);

/// <summary>Macros (spec 20) : création depuis la sélection, bibliothèque utilisateur + macros de départ, insertion, gestion.</summary>
public sealed partial class MainViewModel
{
    private MacroLibraryStore? _macroStore;
    private MacroService? _macroSvc;
    private ClipboardService? _macroSvcFor;
    private MacroLibraryViewModel? _macros;

    /// <summary>Raccourci proposé pour <c>macro.insert</c> (libre dans le registre, non protégé, ni touche nue ni touche d'outil).</summary>
    public const string MacroInsertShortcut = "Ctrl+Shift+M";

    /// <summary>Fenêtre des macros en habillage classique (le panneau est dans le rail en épuré) ; nul = aucune fenêtre (tests).</summary>
    public Action<MainViewModel>? MacroWindowOpener { get; set; } = MacroWindows.Show;

    /// <summary>Bibliothèque utilisateur des macros ; fichiers omis journalisés dans le panneau Résultats.</summary>
    public MacroLibraryStore MacroStore => _macroStore ??= new MacroLibraryStore(_opt.MacrosDirectory, Log);

    /// <summary>Service des macros du document courant (suit le <see cref="ClipboardSvc"/> recréé à chaque changement de document).</summary>
    public MacroService MacroSvc
    {
        get
        {
            if (_macroSvc == null || !ReferenceEquals(_macroSvcFor, ClipboardSvc))
            {
                _macroSvc = new MacroService(Doc, Catalog, ClipboardSvc, Tagging);
                _macroSvcFor = ClipboardSvc;
            }
            return _macroSvc;
        }
    }

    /// <summary>Liste du panneau Macros (recherche, favoris, vignettes).</summary>
    public MacroLibraryViewModel Macros => _macros ??= new MacroLibraryViewModel(this);

    private void RegisterMacroCommands()
    {
        const string I = "Insertion", M = "F-13";
        Reg("macro.create", "Créer une macro…", I, M, null, p => CreateMacro(p as MacroCreateArgs), HasSelection, sep: true);
        Reg("macro.insert", "Insérer une macro", I, M, MacroInsertShortcut, p => InsertMacro(p as MacroInsertArgs), HasFolio);
        Reg("macro.edit", "Modifier une macro…", I, M, null, p => EditMacro(p as MacroEditArgs));
        Reg("macro.rename", "Renommer une macro…", I, M, null, p => RenameMacro(p as MacroFileArgs));
        Reg("macro.delete", "Supprimer une macro", I, M, null, p => DeleteMacro(p as MacroFileArgs));
        Reg("macro.import", "Importer des macros…", I, M, null, p => ImportMacro(p as MacroFileArgs));
        Reg("macro.export", "Exporter une macro…", I, M, null, p => ExportMacro(p as MacroFileArgs));
        RegisterGenerationCommands();
        RegisterDraftingCommands();
    }

    /// <summary>Macro de ce nom : bibliothèque utilisateur d'abord (elle masque une macro de départ homonyme), puis macros de départ.</summary>
    public Result<Macro, string> FindMacro(string name)
    {
        // source « Projet » (P23) : la macro embarquée fait foi pour ce projet, avant la bibliothèque utilisateur et les macros de départ
        if (ProjectMacros.Contains(name)) return ProjectMacros.Load(name);
        if (MacroStore.Entries().FirstOrDefault(e => string.Equals(e.Header.Name, name, StringComparison.OrdinalIgnoreCase)) is { } entry)
        {
            // cache par fichier (taille + date d'écriture) : vignettes et glisser-déposer ne redécodent pas le fichier (M5, M7)
            var key = (entry.FileName, entry.Length, entry.Ticks);
            if (_macroCache.TryGetValue(entry.Header.Name, out var hit) && hit.Key == key) return Result<Macro, string>.Ok(hit.Macro);
            var r = MacroStore.Load(entry);
            if (r.IsOk) _macroCache[entry.Header.Name] = (key, r.Value!);
            return r;
        }
        return StarterMacros.Find(name) is { } m ? Result<Macro, string>.Ok(m) : Result<Macro, string>.Fail(Text.Format("p20.store.unknown", name));
    }

    private readonly Dictionary<string, ((string File, long Length, long Ticks) Key, Macro Macro)> _macroCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Clé de version d'une macro de la bibliothèque (fichier, taille, date) ; « départ » pour une macro livrée.</summary>
    internal string MacroStamp(string name) =>
        Doc.All<VoltCAD.Domain.Entities.ProjectMacro>().FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) is { } pm
            ? "project|" + pm.Data.Length + "|" + pm.GetHashCode()
        : MacroStore.Entries().FirstOrDefault(e => string.Equals(e.Header.Name, name, StringComparison.OrdinalIgnoreCase)) is { } e
            ? string.Join("|", e.FileName, e.Length, e.Ticks) : "starter";

    /// <summary>Vrai si le nom désigne une macro de départ non masquée (lecture seule).</summary>
    public bool IsStarterMacro(string name) =>
        StarterMacros.Find(name) != null && !ProjectMacros.Contains(name) && !MacroStore.List().Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));

    private string? ChosenMacro(string? given) => !string.IsNullOrWhiteSpace(given) ? given : Macros.Selected?.Name;

    private static IReadOnlyList<string> Anchors => new[] { Text.Get("p20.create.anchor.bottomleft"), Text.Get("p20.create.anchor.topleft"), Text.Get("p20.create.anchor.center") };
    private static IReadOnlyList<string> YesNo => new[] { Text.Get("p20.yes"), Text.Get("p20.no") };

    private void CreateMacro(MacroCreateArgs? given, bool toProject = false)
    {
        var f = ActiveFolio!;
        var selection = f.Selection.Ids.ToList();
        var args = given;
        if (args == null)
        {
            var probe = MacroSvc.Create(f.FolioId, selection, new MacroDraft("macro"));
            if (!probe.IsOk) { Refuse(probe.Error!); return; }
            string name = "", category = "", description = "", anchor = Anchors[0], renumber = YesNo[0];
            var defaults = probe.Value!.Header.Variables.Select(v => v.Name).ToDictionary(n => n, _ => "", StringComparer.Ordinal);
            var fields = new List<FormField>
            {
                new(Text.Get("p20.create.name"), () => name, v => name = v.Trim()),
                new(Text.Get("p20.create.category"), () => category, v => category = v.Trim()),
                new(Text.Get("p20.create.description"), () => description, v => description = v.Trim()),
                new(Text.Get("p20.create.anchor"), () => anchor, v => anchor = v, Anchors),
                new(Text.Get("p20.create.renumber"), () => renumber, v => renumber = v, YesNo),
            };
            foreach (var key in defaults.Keys.ToList())
                fields.Add(new FormField(Text.Format("p20.create.default", key), () => defaults[key], v => defaults[key] = v));
            if (!Ui.EditForm(Text.Get("cmd.macro.create"), fields, () =>
                    MacroRules.ValidateHeader(new MacroHeader(name, description, category, DateTimeOffset.UtcNow, default, true,
                        defaults.Select(kv => new MacroVariable(kv.Key, kv.Key, kv.Value)).ToValueList())))) return;
            args = new MacroCreateArgs(name, category, description, (MacroAnchor)Math.Max(0, Anchors.ToList().IndexOf(anchor)), renumber == YesNo[0],
                defaults.Select(kv => new MacroVariable(kv.Key, kv.Key, kv.Value)).ToList());
        }
        var r = MacroSvc.Create(f.FolioId, selection, new MacroDraft(args.Name, args.Category, args.Description, args.Anchor, args.RenumberTags, args.Variables));
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var macro = r.Value!;
        var name2 = macro.Header.Name;
        if (toProject || args.InProject)
        {
            bool inProject = ProjectMacros.Contains(name2);
            if (inProject && !args.Overwrite && !Ui.AskYesNo(Text.Format("p20.create.replace", name2), warning: true)) return;
            if (ProjectMacros.Save(macro, overwrite: inProject) is { } projErr) { Refuse(projErr); return; }
            Log(Text.Format("p23.macro.saved", name2, macro.Fragment.Items.Count));
            Macros.Refresh();
            return;
        }
        bool exists = MacroStore.List().Any(h => string.Equals(h.Name, name2, StringComparison.OrdinalIgnoreCase));
        if (exists && !args.Overwrite && !Ui.AskYesNo(Text.Format("p20.create.replace", name2), warning: true)) return;
        if (MacroStore.Save(macro, overwrite: exists) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.create.done", name2, macro.Fragment.Items.Count, macro.Header.Variables.Count));
        if (MacroSvc.LostLinks(macro) is > 0 and var lost) Log(Text.Format("p20.create.lostlinks", lost));
        Macros.Refresh();
    }

    private void InsertMacro(MacroInsertArgs? args)
    {
        if (args == null)
        {
            if (Chrome.IsEpure) Chrome.Open("macros");
            else MacroWindowOpener?.Invoke(this);
            return;
        }
        var r = FindMacro(args.Name);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var macro = r.Value!;
        var values = args.Values;
        if (values == null && macro.Header.Variables.Count > 0)
        {
            var entered = macro.Header.Variables.ToDictionary(v => v.Name, v => v.Default, StringComparer.Ordinal);
            var fields = macro.Header.Variables.Select(v => new FormField(v.Label.Length > 0 ? v.Label : v.Name, () => entered[v.Name], x => entered[v.Name] = x)).ToList();
            if (!Ui.EditForm(Text.Format("p20.insert.values", macro.Header.Name), fields,
                    () => entered.Values.Select(MacroRules.ValidateValue).FirstOrDefault(e => e != null))) return;
            values = entered;
        }
        var f = ActiveFolio!;
        f.SetTool(CreateMacroTool(f, macro, values));
        Log(Text.Format("p20.insert.hint", macro.Header.Name));
    }

    /// <summary>Outil de pose d'une macro (fantôme, R / Maj+R / M, une transaction par clic) ; nul si la macro est introuvable.</summary>
    internal Tool? CreateMacroTool(FolioViewModel f, string name)
    {
        var r = FindMacro(name);
        return r.IsOk ? CreateMacroTool(f, r.Value!, null) : null;   // échec silencieux : le survol d'un glisser le redemande à chaque entrée (M7)
    }

    private PasteTool CreateMacroTool(FolioViewModel f, Macro macro, IReadOnlyDictionary<string, string>? values)
    {
        // fantôme avec les variables remplacées (M4) ; la pose réelle repasse par MacroService.Insert
        var shown = MacroRules.ApplyVariables(macro, values) is { IsOk: true } a ? a.Value! : macro;
        var fragment = shown.Fragment with { Anchor = macro.Header.InsertionPoint };
        var folio = f.FolioId;
        return new PasteTool(f.Context, fragment, (offset, quarter, mirror) => MacroSvc.Insert(macro, folio, offset, quarter, mirror, values, AutoNumberWires), ReportPaste);
    }

    /// <summary>Macro modifiable (bibliothèque utilisateur) ou nul après refus (aucune choisie, macro de départ, introuvable).</summary>
    private (string Name, Macro Macro)? Editable(string? given)
    {
        var name = ChosenMacro(given);
        if (name == null) { Refuse(Text.Get("p20.select.none")); return null; }
        if (ProjectMacros.Contains(name)) { Refuse(Text.Format("p23.macro.project.readonly", name)); return null; }
        if (IsStarterMacro(name)) { Refuse(Text.Format("p20.starter.readonly", name)); return null; }
        var r = MacroStore.Load(name);
        if (!r.IsOk) { Refuse(r.Error!); return null; }
        return (name, r.Value!);
    }

    private void EditMacro(MacroEditArgs? args)
    {
        if (Editable(args?.Name) is not { } chosen) return;
        var (name, macro) = chosen;
        var h = macro.Header;
        string category = args?.Category ?? h.Category, description = args?.Description ?? h.Description;
        bool renumber = args?.RenumberTags ?? h.RenumberTags;
        var labels = h.Variables.ToDictionary(v => v.Name, v => v.Label, StringComparer.Ordinal);
        var defaults = h.Variables.ToDictionary(v => v.Name, v => args?.Defaults != null && args.Defaults.TryGetValue(v.Name, out var d) ? d : v.Default, StringComparer.Ordinal);
        MacroHeader Build() => h with
        {
            Category = category, Description = description, RenumberTags = renumber,
            Variables = h.Variables.Select(v => v with { Label = labels[v.Name], Default = defaults[v.Name] }).ToValueList(),
        };
        if (args == null)
        {
            string rn = renumber ? YesNo[0] : YesNo[1];
            var fields = new List<FormField>
            {
                new(Text.Get("p20.create.category"), () => category, v => category = v.Trim()),
                new(Text.Get("p20.create.description"), () => description, v => description = v.Trim()),
                new(Text.Get("p20.create.renumber"), () => rn, v => rn = v, YesNo),
            };
            foreach (var v in h.Variables)
            {
                var key = v.Name;
                fields.Add(new FormField(Text.Format("p20.create.label", key), () => labels[key], x => labels[key] = x.Trim()));
                fields.Add(new FormField(Text.Format("p20.create.default", key), () => defaults[key], x => defaults[key] = x));
            }
            if (!Ui.EditForm(Text.Get("cmd.macro.edit"), fields, () => { renumber = rn == YesNo[0]; return MacroRules.ValidateHeader(Build()); })) return;
            renumber = rn == YesNo[0];
        }
        var header = Build();
        if (MacroRules.ValidateHeader(header) is { } bad) { Refuse(Text.Format("p20.header.invalid", bad)); return; }
        if (MacroStore.Replace(name, macro with { Header = header }) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.edit.done", name));
        Macros.Refresh();
    }

    private void RenameMacro(MacroFileArgs? args)
    {
        if (Editable(args?.Name) is not { } chosen) return;
        var name = chosen.Name;
        var target = args is { Target.Length: > 0 } ? args.Target : Ui.PromptText(Text.Get("p20.rename.title"), Text.Get("p20.rename.label"), name);
        if (string.IsNullOrWhiteSpace(target)) return;
        if (MacroStore.Rename(name, target.Trim()) is { } err) { Refuse(err); return; }
        UiPrefs.MacroFavorites = UiPrefs.MacroFavorites?.Select(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) ? target.Trim() : n).ToList();
        SaveUiPrefs();
        Log(Text.Format("p20.renamed", name, target.Trim()));
        Macros.Refresh();
    }

    private void DeleteMacro(MacroFileArgs? args)
    {
        if (ChosenMacro(args?.Name) is { } projectName && ProjectMacros.Contains(projectName))
        {
            if (args?.Confirmed != true && !Ui.AskYesNo(Text.Format("p20.delete.confirm", projectName), warning: true)) return;
            if (ProjectMacros.Delete(projectName) is { } projErr) { Refuse(projErr); return; }
            Log(Text.Format("p20.deleted", projectName));
            Macros.Refresh();
            return;
        }
        if (Editable(args?.Name) is not { } chosen) return;
        var name = chosen.Name;
        if (args?.Confirmed != true && !Ui.AskYesNo(Text.Format("p20.delete.confirm", name), warning: true)) return;
        if (MacroStore.Delete(name) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.deleted", name));
        Macros.Refresh();
    }

    private void ImportMacro(MacroFileArgs? args)
    {
        var path = args is { Target.Length: > 0 } ? args.Target : Ui.PickOpenFile(Text.Get("p20.filter"), Text.Get("p20.import.title"));
        if (string.IsNullOrEmpty(path)) return;
        var r = MacroStore.Import(path);
        if (!r.IsOk) { Refuse(Text.Format("p20.import.refused", r.Error!)); return; }
        Log(Text.Format("p20.imported", r.Value!.Header.Name));
        Macros.Refresh();
    }

    private void ExportMacro(MacroFileArgs? args)
    {
        var name = ChosenMacro(args?.Name);
        if (name == null) { Refuse(Text.Get("p20.select.none")); return; }
        var r = FindMacro(name);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var path = args is { Target.Length: > 0 } ? args.Target : Ui.PickSaveFile(Text.Get("p20.filter"), Text.Get("p20.export.title"), MacroLibraryStore.Extension, name);
        if (string.IsNullOrEmpty(path)) return;
        if (MacroStore.Export(r.Value!, path) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.exported", name, path));
    }
}
