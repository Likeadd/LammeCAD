using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Infrastructure.Macros;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>macro.create</c> (tests, scripts) ; <see cref="Overwrite"/> remplace une macro de même nom sans question.</summary>
public sealed record MacroCreateArgs(string Name, string Category = "", string Description = "", MacroAnchor Anchor = MacroAnchor.BottomLeft,
    bool RenumberTags = true, IReadOnlyList<MacroVariable>? Variables = null, bool Overwrite = false, bool InProject = false, string? BaseId = null);

/// <summary>Paramètre de <c>macro.create.folios</c> : folios entiers (numéros « 3-5,7 »), mêmes champs que <see cref="MacroCreateArgs"/> ; <see cref="InProject"/> : macro embarquée dans le projet.</summary>
public sealed record MacroFoliosArgs(string Name, string Folios, string Category = "", string Description = "", MacroAnchor Anchor = MacroAnchor.BottomLeft,
    bool RenumberTags = true, bool Overwrite = false, bool InProject = false, string? BaseId = null);

/// <summary>Paramètre de <c>macro.create.sources</c> : sélections mémorisées par <c>macro.sources.add</c> ; mêmes champs que <see cref="MacroCreateArgs"/>.</summary>
public sealed record MacroSourcesArgs(string Name, string Category = "", string Description = "", MacroAnchor Anchor = MacroAnchor.BottomLeft,
    bool RenumberTags = true, bool Overwrite = false, bool InProject = false, string? BaseId = null);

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
    private MacroService? _macroSvc;
    private ClipboardService? _macroSvcFor;
    private MacroLibraryViewModel? _macros;

    /// <summary>Raccourci proposé pour <c>macro.insert</c> (libre dans le registre, non protégé, ni touche nue ni touche d'outil).</summary>
    public const string MacroInsertShortcut = "Ctrl+Shift+M";

    /// <summary>Fenêtre des macros en habillage classique (le panneau est dans le rail en épuré) ; nul = aucune fenêtre (tests).</summary>
    public Action<MainViewModel>? MacroWindowOpener { get; set; } = MacroWindows.Show;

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
        RegisterCommandScriptCommands();
        Reg("macro.create", "Créer une macro…", I, M, null, p => CreateMacro(p as MacroCreateArgs), HasSelection, sep: true);
        Reg("macro.insert", "Insérer une macro", I, M, MacroInsertShortcut, p => InsertMacro(p as MacroInsertArgs), HasFolio);
        Reg("macro.edit", "Modifier une macro…", I, M, null, p => EditMacro(p as MacroEditArgs));
        Reg("macro.rename", "Renommer une macro…", I, M, null, p => RenameMacro(p as MacroFileArgs));
        Reg("macro.delete", "Supprimer une macro", I, M, null, p => DeleteMacro(p as MacroFileArgs));
        Reg("macro.create.folios", "Créer une macro depuis des folios entiers…", I, M, null, p => CreateMacroFromFolios(p as MacroFoliosArgs), HasFolio);
        Reg("macro.sources.add", "Ajouter la sélection du folio à la macro en cours", I, M, null, _ => AddMacroSource(), HasSelection);
        Reg("macro.sources.clear", "Vider les sélections de la macro en cours", I, M, null, _ => ClearMacroSources(), _ => _macroSources.Count > 0);
        Reg("macro.create.sources", "Créer une macro depuis les sélections mémorisées…", I, M, null, p => CreateMacroFromSources(p as MacroSourcesArgs), _ => _macroSources.Count > 0);
        Reg("macro.replace", "Remplacer le contenu de la macro depuis la sélection", I, M, null, p => ReplaceMacro(p as MacroFileArgs), HasSelection);
        Reg("macro.occurrences.update", "Mettre à jour les occurrences de la macro", I, M, null, p => UpdateMacroOccurrences(p as MacroFileArgs));
        Reg("macro.import", "Importer des macros…", I, M, null, p => ImportMacro(p as MacroFileArgs));
        Reg("macro.export", "Exporter une macro…", I, M, null, p => ExportMacro(p as MacroFileArgs));
        RegisterGenerationCommands();
        RegisterExportV6Commands();
        RegisterDraftingCommands();
        RegisterSimulationCommands();
        RegisterSmartMacroCommands();
    }

    /// <summary>Macro de ce nom : bibliothèque utilisateur d'abord (elle masque une macro de départ homonyme), puis macros de départ.</summary>
    public Result<Macro, string> FindMacro(string name)
    {
        // source « Projet » (P23) : la macro embarquée fait foi pour ce projet, avant la bibliothèque utilisateur et les macros de départ
        if (ProjectMacros.Contains(name)) return ProjectMacros.Load(name);
        if (MacroEntries().FirstOrDefault(e => string.Equals(e.Entry.Header.Name, name, StringComparison.OrdinalIgnoreCase)) is { Base: not null } found)
        {
            var (home, entry) = found;
            // cache par fichier (taille + date d'écriture) : vignettes et glisser-déposer ne redécodent pas le fichier (M5, M7)
            var key = (home.Id + "/" + entry.FileName, entry.Length, entry.Ticks);
            if (_macroCache.TryGetValue(entry.Header.Name, out var hit) && hit.Key == key) return Result<Macro, string>.Ok(hit.Macro);
            var r = MacrosOf(home).Load(entry);
            if (r.IsOk) _macroCache[entry.Header.Name] = (key, r.Value!);
            return r;
        }
        return StarterMacros.Find(name) is { } m ? Result<Macro, string>.Ok(m) : Result<Macro, string>.Fail(Text.Format("p20.store.unknown", name));
    }

    private readonly Dictionary<string, ((string File, long Length, long Ticks) Key, Macro Macro)> _macroCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Clé de version d'une macro de la bibliothèque (fichier, taille, date) ; « départ » pour une macro livrée.</summary>
    internal string MacroStamp(string name) =>
        Doc.All<LammeCAD.Domain.Entities.ProjectMacro>().FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) is { } pm
            ? "project|" + pm.Data.Length + "|" + pm.GetHashCode()
        : MacroEntries().FirstOrDefault(e => string.Equals(e.Entry.Header.Name, name, StringComparison.OrdinalIgnoreCase)) is { Base: not null } e
            ? string.Join("|", e.Base.Id, e.Entry.FileName, e.Entry.Length, e.Entry.Ticks) : "starter";

    /// <summary>Vrai si le nom désigne une macro de départ non masquée (lecture seule).</summary>
    public bool IsStarterMacro(string name) =>
        StarterMacros.Find(name) != null && !ProjectMacros.Contains(name) && MacroOwner(name) == null;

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
            var dest = toProject ? (Field: null, Id: () => "") : BaseChoice();
            if (dest.Field != null) fields.Add(dest.Field);
            foreach (var key in defaults.Keys.ToList())
                fields.Add(new FormField(Text.Format("p20.create.default", key), () => defaults[key], v => defaults[key] = v));
            if (!Ui.EditForm(Text.Get("cmd.macro.create"), fields, () =>
                    MacroRules.ValidateHeader(new MacroHeader(name, description, category, DateTimeOffset.UtcNow, default, true,
                        defaults.Select(kv => new MacroVariable(kv.Key, kv.Key, kv.Value)).ToValueList())))) return;
            args = new MacroCreateArgs(name, category, description, (MacroAnchor)Math.Max(0, Anchors.ToList().IndexOf(anchor)), renumber == YesNo[0],
                defaults.Select(kv => new MacroVariable(kv.Key, kv.Key, kv.Value)).ToList(), BaseId: dest.Id());
        }
        var r = MacroSvc.Create(f.FolioId, selection, new MacroDraft(args.Name, args.Category, args.Description, args.Anchor, args.RenumberTags, args.Variables));
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var fresh = r.Value!;
        var fname = fresh.Header.Name;
        Macro? replaced = toProject || args.InProject
            ? (ProjectMacros.Contains(fname) && ProjectMacros.Load(fname) is { IsOk: true } pm ? pm.Value : null)
            : (!ProjectMacros.Contains(fname) && !IsStarterMacro(fname) && FindMacro(fname) is { IsOk: true } lm ? lm.Value : null);
        var macro = KeepSmart(fresh, replaced);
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
        if (!StoreNewMacro(macro, false, args.Overwrite, args.BaseId)) return;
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
        PlaceMacro(r.Value!, args.Values);
    }

    /// <summary>Outil de pose d'une macro ; ses variables sont demandées si <paramref name="values"/> est nul.</summary>
    internal void PlaceMacro(Macro macro, IReadOnlyDictionary<string, string>? values = null)
    {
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

    /// <summary>Outil de pose ; <c>finish</c> complète la pose dans la même étape d'annulation (assistant départ-moteur).</summary>
    private PasteTool CreateMacroTool(FolioViewModel f, Macro macro, IReadOnlyDictionary<string, string>? values, Action<PasteResult>? finish = null)
    {
        // fantôme avec les variables remplacées (M4) ; la pose réelle repasse par MacroService.Insert
        var shown = MacroRules.ApplyVariables(macro, values) is { IsOk: true } a ? a.Value! : macro;
        var fragment = shown.Fragment with { Anchor = macro.Header.InsertionPoint };
        // macro multi-folios : le fantôme montre la page 1 seule (la pose crée les suivantes) et le libellé « +N folios »
        string? hint = null;
        if (macro.IsMultiFolio)
        {
            var first = macro.Pages[0].Folio;
            fragment = fragment with { Items = fragment.Items.Where(i => i.FolioId == first).ToValueList() };
            hint = Text.Format("p25.ghost.more", macro.Pages.Count - 1);
        }
        var folio = f.FolioId;
        // pose depuis l'interface : l'occurrence est liée à la macro (mise à jour possible, P24)
        PasteResult Commit(Vector2 offset, int quarter, bool mirror)
        {
            if (finish == null) return MacroSvc.Insert(macro, folio, offset, quarter, mirror, values, AutoNumberWires, link: true);
            using var tx = Doc.Begin(MacroService.InsertionName(macro));
            var r = MacroSvc.Insert(macro, folio, offset, quarter, mirror, values, AutoNumberWires, allowNested: true, link: true);
            if (!r.Ok) return r;
            finish(r);
            tx.Commit();
            return r;
        }
        return new PasteTool(f.Context, fragment, Commit, ReportPaste) { Hint = hint };
    }

    /// <summary>Macro modifiable (macro du projet ou bibliothèque utilisateur) ou nul après refus (aucune choisie, macro de départ, introuvable).</summary>
    private (string Name, Macro Macro, bool Project)? Editable(string? given)
    {
        var name = ChosenMacro(given);
        if (name == null) { Refuse(Text.Get("p20.select.none")); return null; }
        if (ProjectMacros.Contains(name))
        {
            var p = ProjectMacros.Load(name);
            if (!p.IsOk) { Refuse(p.Error!); return null; }
            return (name, p.Value!, true);
        }
        if (IsStarterMacro(name)) { Refuse(Text.Format("p20.starter.readonly", name)); return null; }
        var r = MacroStoreOf(name).Load(name);
        if (!r.IsOk) { Refuse(r.Error!); return null; }
        return (name, r.Value!, false);
    }

    private string? SaveEdited(string name, Macro macro, bool project) => project ? ProjectMacros.Replace(name, macro) : MacroStoreOf(name).Replace(name, macro);

    private void EditMacro(MacroEditArgs? args)
    {
        if (Editable(args?.Name) is not { } chosen) return;
        var (name, macro, project) = chosen;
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
        if (SaveEdited(name, macro with { Header = header }, project) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.edit.done", name));
        NoteBaseContent();
        Macros.Refresh();
    }

    private void RenameMacro(MacroFileArgs? args)
    {
        if (Editable(args?.Name) is not { } chosen) return;
        var name = chosen.Name;
        var target = args is { Target.Length: > 0 } ? args.Target : Ui.PromptText(Text.Get("p20.rename.title"), Text.Get("p20.rename.label"), name);
        if (string.IsNullOrWhiteSpace(target)) return;
        if ((chosen.Project ? ProjectMacros.Rename(name, target.Trim()) : MacroStoreOf(name).Rename(name, target.Trim())) is { } err) { Refuse(err); return; }
        UiPrefs.MacroFavorites = UiPrefs.MacroFavorites?.Select(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) ? target.Trim() : n).ToList();
        SaveUiPrefs();
        Log(Text.Format("p20.renamed", name, target.Trim()));
        NoteBaseContent();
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
        if (MacroStoreOf(name).Delete(name) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.deleted", name));
        NoteBaseContent();
        Macros.Refresh();
    }

    // ---------- P24 : macros multi-folios, remplacement, mise à jour des occurrences ----------

    private MacroOccurrenceService? _macroOccurrences;
    private MacroService? _macroOccurrencesFor;

    /// <summary>Mise à jour des occurrences liées du document courant (suit <see cref="MacroSvc"/>).</summary>
    public MacroOccurrenceService MacroOccurrences
    {
        get
        {
            var svc = MacroSvc;
            if (_macroOccurrences == null || !ReferenceEquals(_macroOccurrencesFor, svc))
            {
                _macroOccurrences = new MacroOccurrenceService(Doc, svc, Catalog);
                _macroOccurrencesFor = svc;
            }
            return _macroOccurrences;
        }
    }

    /// <summary>Numéros « 3-5, 7 » → liste croissante sans doublon ; nul si la syntaxe est invalide (bornes inversées, texte, plus de 1 000 numéros).</summary>
    internal static IReadOnlyList<int>? ParseFolioNumbers(string? text)
    {
        var result = new SortedSet<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2 || !int.TryParse(bounds[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var a)) return null;
            int b = a;
            if (bounds.Length == 2 && (!int.TryParse(bounds[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out b) || b < a)) return null;
            if (b - a > 1000) return null;
            for (int n = a; n <= b; n++) result.Add(n);
            if (result.Count > 1000) return null;
        }
        return result.Count == 0 ? null : result.ToList();
    }

    private void CreateMacroFromFolios(MacroFoliosArgs? given)
    {
        var args = given;
        if (args == null)
        {
            string name = "", category = "", description = "", folios = ActiveFolio is { } af && Doc.Get<LammeCAD.Domain.Entities.Folio>(af.FolioId) is { } cur ? cur.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                anchor = Anchors[0], renumber = YesNo[0], inProject = YesNo[0];
            var fields = new List<FormField>
            {
                new(Text.Get("p20.create.name"), () => name, v => name = v.Trim()),
                new(Text.Get("p24.create.folios.field"), () => folios, v => folios = v.Trim()),
                new(Text.Get("p20.create.category"), () => category, v => category = v.Trim()),
                new(Text.Get("p20.create.description"), () => description, v => description = v.Trim()),
                new(Text.Get("p20.create.anchor"), () => anchor, v => anchor = v, Anchors),
                new(Text.Get("p20.create.renumber"), () => renumber, v => renumber = v, YesNo),
                new(Text.Get("p23.panel.project"), () => inProject, v => inProject = v, YesNo),
            };
            var dest = BaseChoice();
            if (dest.Field != null) fields.Add(dest.Field);
            if (!Ui.EditForm(Text.Get("cmd.macro.create.folios"), fields, () => ParseFolioNumbers(folios) == null ? Text.Get("p24.create.folios.invalid")
                    : MacroRules.ValidateHeader(new MacroHeader(name, description, category, DateTimeOffset.UtcNow, default, true, ValueList<MacroVariable>.Empty)))) return;
            args = new MacroFoliosArgs(name, folios, category, description, (MacroAnchor)Math.Max(0, Anchors.ToList().IndexOf(anchor)), renumber == YesNo[0], InProject: inProject == YesNo[0], BaseId: dest.Id());
        }
        var numbers = ParseFolioNumbers(args.Folios);
        var ids = numbers?.Select(n => Doc.Folios.FirstOrDefault(f => f.Number == n)?.Id).ToList();
        if (numbers == null || ids == null || ids.Any(i => i == null)) { Refuse(Text.Get("p24.create.folios.invalid")); return; }
        var r = MacroSvc.CreateFromFolios(ids.Select(i => i!.Value), new MacroDraft(args.Name, args.Category, args.Description, args.Anchor, args.RenumberTags));
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var macro = r.Value!;
        var pages = Math.Max(1, macro.Pages.Count);
        if (!StoreNewMacro(macro, args.InProject, args.Overwrite, args.BaseId)) return;
        Log(Text.Format("p24.create.folios.done", macro.Header.Name, pages, macro.Fragment.Items.Count));
        Macros.Refresh();
    }

    /// <summary>Enregistre une macro neuve (projet ou bibliothèque) après confirmation d'un remplacement éventuel ; faux si refus ou annulation.</summary>
    private bool StoreNewMacro(Macro macro, bool inProject, bool overwrite, string? baseId = null)
    {
        var name = macro.Header.Name;
        var into = TargetBase(baseId);
        bool exists = inProject ? ProjectMacros.Contains(name) : MacrosOf(into).List().Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
        if (exists && !overwrite && !Ui.AskYesNo(Text.Format("p20.create.replace", name), warning: true)) return false;
        if ((inProject ? ProjectMacros.Save(macro, overwrite: exists) : MacrosOf(into).Save(macro, overwrite: exists)) is { } err) { Refuse(err); return false; }
        if (inProject) return true;
        AfterStored(into, macro.Fragment);
        if (MacroOwner(name) is { } owner && owner.Id != into.Id) Log(Text.Format("bases.masked", name, owner.Name));
        return true;
    }

    // ---------- P25 : macro multi-folios depuis une sélection par folio ----------

    // sélections mémorisées, dans l'ordre d'ajout (la première est la page posée sur le folio de pose) ; non persistées
    private readonly List<MacroSource> _macroSources = new();

    /// <summary>Sélections mémorisées pour la macro en cours (un élément par folio, dans l'ordre d'ajout).</summary>
    public IReadOnlyList<MacroSource> MacroSources => _macroSources;

    private void AddMacroSource()
    {
        var f = ActiveFolio!;
        var ids = f.Selection.Ids.ToList();
        int at = _macroSources.FindIndex(s => s.Folio == f.FolioId);
        if (at >= 0) _macroSources[at] = new MacroSource(f.FolioId, ids);   // même folio : sa sélection est remplacée, sa place conservée
        else
        {
            if (_macroSources.Count >= MacroRules.MaxPages) { Refuse(Text.Format("p24.create.toomany", MacroRules.MaxPages)); return; }
            _macroSources.Add(new MacroSource(f.FolioId, ids));
        }
        Log(Text.Format("p25.sources.added", ids.Count, Doc.Get<LammeCAD.Domain.Entities.Folio>(f.FolioId)?.Number ?? 0, _macroSources.Count));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void ClearMacroSources()
    {
        _macroSources.Clear();
        Log(Text.Get("p25.sources.cleared"));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void CreateMacroFromSources(MacroSourcesArgs? given)
    {
        var args = given;
        if (args == null)
        {
            string name = "", category = "", description = "", anchor = Anchors[0], renumber = YesNo[0], inProject = YesNo[0];
            var fields = new List<FormField>
            {
                new(Text.Get("p20.create.name"), () => name, v => name = v.Trim()),
                new(Text.Get("p20.create.category"), () => category, v => category = v.Trim()),
                new(Text.Get("p20.create.description"), () => description, v => description = v.Trim()),
                new(Text.Get("p20.create.anchor"), () => anchor, v => anchor = v, Anchors),
                new(Text.Get("p20.create.renumber"), () => renumber, v => renumber = v, YesNo),
                new(Text.Get("p23.panel.project"), () => inProject, v => inProject = v, YesNo),
            };
            var dest = BaseChoice();
            if (dest.Field != null) fields.Add(dest.Field);
            if (!Ui.EditForm(Text.Get("cmd.macro.create.sources"), fields, () =>
                    MacroRules.ValidateHeader(new MacroHeader(name, description, category, DateTimeOffset.UtcNow, default, true, ValueList<MacroVariable>.Empty)))) return;
            args = new MacroSourcesArgs(name, category, description, (MacroAnchor)Math.Max(0, Anchors.ToList().IndexOf(anchor)), renumber == YesNo[0], InProject: inProject == YesNo[0], BaseId: dest.Id());
        }
        var r = MacroSvc.Create(_macroSources.ToList(), new MacroDraft(args.Name, args.Category, args.Description, args.Anchor, args.RenumberTags));
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var macro = r.Value!;
        if (!StoreNewMacro(macro, args.InProject, args.Overwrite, args.BaseId)) return;
        Log(Text.Format("p24.create.folios.done", macro.Header.Name, Math.Max(1, macro.Pages.Count), macro.Fragment.Items.Count));
        _macroSources.Clear();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        Macros.Refresh();
    }

    private void ReplaceMacro(MacroFileArgs? args)
    {
        if (Editable(args?.Name) is not { } chosen) return;
        var (name, old, project) = chosen;
        var f = ActiveFolio!;
        var r = MacroSvc.Create(f.FolioId, f.Selection.Ids.ToList(),
            new MacroDraft(name, old.Header.Category, old.Header.Description, MacroAnchor.BottomLeft, old.Header.RenumberTags, old.Header.Variables.ToList()));
        if (!r.IsOk) { Refuse(r.Error!); return; }
        if (args?.Confirmed != true && !Ui.AskYesNo(Text.Format("p24.replace.confirm", name), warning: true)) return;
        var macro = KeepSmart(r.Value!, old);
        if (SaveEdited(name, macro, project) is { } err) { Refuse(err); return; }
        if (project) Log(Text.Format("p24.replace.done", name, macro.Fragment.Items.Count, MacroOccurrences.Outdated(macro)));
        else Log(Text.Format("p24.replace.library", name, macro.Fragment.Items.Count));
        Macros.Refresh();
    }

    private void UpdateMacroOccurrences(MacroFileArgs? args)
    {
        var name = ChosenMacro(args?.Name);
        if (name == null) { Refuse(Text.Get("p20.select.none")); return; }
        var r = FindMacro(name);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var macro = r.Value!;
        var outdated = MacroOccurrences.Outdated(macro);
        if (MacroOccurrences.Occurrences(macro.Header.Name).Count == 0) { Log(Text.Format("p24.update.none", macro.Header.Name)); return; }
        if (outdated > 0 && args?.Confirmed != true && !Ui.AskYesNo(Text.Format("p24.update.confirm", outdated, macro.Header.Name), warning: true)) return;
        var report = MacroOccurrences.Update(macro, AutoNumberWires);
        if (report.Error != null) { Refuse(report.Error); return; }
        Log(Text.Format("p24.update.done", macro.Header.Name, report.Updated, report.UpToDate, report.Skipped.Count));
        foreach (var s in report.Skipped) Log(Text.Format("p24.update.skip", s.Where, s.Reason));
        foreach (var w in report.Warnings) Log(w);
        LastOccurrenceReport = report;
    }

    /// <summary>Dernier rapport de mise à jour d'occurrences (tests, panneau de résultats).</summary>
    public OccurrenceUpdateReport? LastOccurrenceReport { get; private set; }

    private void ImportMacro(MacroFileArgs? args)
    {
        var path = args is { Target.Length: > 0 } ? args.Target : Ui.PickOpenFile(Text.Get("p20.filter"), Text.Get("p20.import.title"));
        if (string.IsNullOrEmpty(path)) return;
        var into = WorkingBase;
        var r = MacrosOf(into).Import(path);
        if (!r.IsOk) { Refuse(Text.Format("p20.import.refused", r.Error!)); return; }
        Log(Text.Format("p20.imported", r.Value!.Header.Name));
        EnsureActive(into);
        NoteBaseContent();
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
