using System.Globalization;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Projects;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Projects;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>file.new.template</c> (tests, scripts) : identifiant du modèle (intégré ou utilisateur) et nom du projet.</summary>
public sealed record NewFromTemplateArgs(string TemplateId, string Name);

/// <summary>
/// Saisie du dialogue « Nouveau projet » : nom, client, modèle (vide = projet vierge), dossier d'enregistrement (vide = projet non enregistré).
/// <see cref="Validate"/> rend le message d'erreur ou nul ; <see cref="TargetPath"/> le fichier qui sera créé.
/// </summary>
public sealed class NewProjectForm
{
    public string Name { get; set; } = "";
    public string Client { get; set; } = "";
    public string TemplateId { get; set; } = "";
    public string Folder { get; set; } = "";
    /// <summary>Modèles proposés (identifiant, libellé), le projet vierge en tête avec un identifiant vide.</summary>
    public IReadOnlyList<(string Id, string Label)> Templates { get; init; } = Array.Empty<(string, string)>();

    /// <summary>Nom de fichier sûr tiré du nom du projet (caractères interdits remplacés par « _ »).</summary>
    public static string FileNameOf(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return clean.Length == 0 ? "projet" : clean;
    }

    public string? TargetPath => Folder.Trim().Length == 0 ? null : Path.Combine(Folder.Trim(), FileNameOf(Name) + ".vcad");

    public string? Validate()
    {
        if (Name.Trim().Length == 0) return Text.Get("newproj.err.name");
        if (Templates.Count > 0 && !Templates.Any(t => t.Id == TemplateId)) return Text.Get("p14.l4a.tpl.bad");
        if (TargetPath is { } path)
        {
            if (!Directory.Exists(Folder.Trim())) return Text.Format("newproj.err.folder", Folder.Trim());
            if (File.Exists(path)) return Text.Format("newproj.err.exists", path);
        }
        return null;
    }
}

/// <summary>Paramètre de <c>file.template.save</c> : nom, description, conservation du contenu des folios ; <c>Overwrite</c> : remplacement déjà confirmé.</summary>
public sealed record SaveTemplateArgs(string Name, string Description = "", bool KeepFolioContent = true, bool Overwrite = false);

/// <summary>Modèles de projet et propriétés du projet (spec P14 L4-a, menu Fichier, F-01).</summary>
public sealed partial class MainViewModel
{
    private ProjectTemplateStore? _templates;

    /// <summary>Modèles utilisateur (<c>%APPDATA%\LammeCAD\templates</c> par défaut).</summary>
    public ProjectTemplateStore Templates => _templates ??= new ProjectTemplateStore(_opt.TemplatesDirectory);

    private void RegisterProjectCommands()
    {
        const string F = "Fichier";
        Reg("file.new.template", "Nouveau projet depuis un modèle", F, "F-01", null, p => RunProject(() => NewFromTemplate(p as NewFromTemplateArgs)));
        Reg("file.template.save", "Enregistrer comme modèle", F, "F-01", null, p => RunProject(() => SaveAsTemplate(p as SaveTemplateArgs)));
        Reg("file.template.delete", "Supprimer un modèle", F, "F-01", null, p => RunProject(() => DeleteTemplate(p as string)));
        Reg("file.project.properties", "Propriétés du projet", F, "F-01", null, p => RunProject(() => EditProjectProperties(p as ProjectProperties)), sep: true);
    }

    private void RunProject(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException
            or LammeCAD.Infrastructure.Persistence.ProjectCorruptedException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    private static string BuiltInLabel(TemplateInfo t) => Text.Format("p14.l4a.tpl.builtin", t.Name);

    /// <summary>Modèles proposés : intégrés puis utilisateur, avec le libellé affiché.</summary>
    private List<(TemplateInfo Info, string Label)> TemplateChoices() =>
        ProjectTemplates.BuiltIn.Select(t => (t.Info, BuiltInLabel(t.Info)))
            .Concat(Templates.List().Select(t => (t, t.Name))).ToList();

    private IReadOnlyList<Entity> TemplateEntities(string id)
    {
        var builtIn = ProjectTemplates.BuiltIn.FirstOrDefault(b => b.Info.Id == id);
        return builtIn.Info != null ? builtIn.Entities : Templates.Load(id);
    }

    private void NewFromTemplate(NewFromTemplateArgs? given)
    {
        string id, name;
        if (given != null) (id, name) = (given.TemplateId, given.Name);
        else
        {
            var choices = TemplateChoices();
            var labels = choices.Select(c => c.Label).ToList();
            string chosen = labels[0], title = Text.Get("mvm-commands.026");
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4a.tpl.choose"), () => chosen, v => chosen = v, labels),
                new(Text.Get("p14.l4a.tpl.name"), () => title, v => title = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.file.new.template"), fields, () => labels.Contains(chosen) && title.Trim().Length > 0 ? null : Text.Get("p14.l4a.tpl.bad"))) return;
            id = choices[labels.IndexOf(chosen)].Info.Id;
            name = title;
        }
        // contenu résolu et validé AVANT toute question : un modèle illisible ne propose pas d'enregistrer le projet courant
        var fresh = new ProjectDocument();
        fresh.Load(ProjectTemplates.Instantiate(TemplateEntities(id), name, EntityId.New()));
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(fresh, null, null, false);
        Log(Text.Format("p14.l4a.tpl.done", fresh.Info!.Name, id));
    }

    /// <summary>
    /// Nouveau projet par le dialogue dédié : saisie d'abord (rien ne change si l'on annule), puis confirmation d'abandon du projet courant, création
    /// (vierge ou depuis un modèle), propriétés appliquées hors historique, enregistrement immédiat si un dossier a été choisi. Faux = dialogue non fourni.
    /// </summary>
    private bool NewProjectByDialog()
    {
        var choices = TemplateChoices();
        var form = new NewProjectForm
        {
            Name = Text.Get("mvm-commands.026"),
            Templates = new[] { ("", Text.Get("newproj.blank")) }.Concat(choices.Select(c => (c.Info.Id, c.Label))).ToList(),
        };
        var answer = Ui.AskNewProject(form);
        if (answer == null) return false;
        if (answer == false || form.Validate() != null) return true;
        ProjectDocument fresh;
        if (form.TemplateId.Length == 0) fresh = NewProjectDocument();
        else { fresh = new ProjectDocument(); fresh.Load(ProjectTemplates.Instantiate(TemplateEntities(form.TemplateId), form.Name.Trim(), EntityId.New())); }
        ProjectFileLock? lk = null;
        if (form.TargetPath is { } target)
        {
            lk = ProjectFileLock.TryAcquire(target);
            if (lk == null) { Ui.Warn(Text.Get("mvm-commands.018")); return true; }
        }
        if (!ConfirmDiscard()) { lk?.Dispose(); return true; }
        _autosave.Discard(_path);
        SetDocument(fresh, null, null, false);
        if (Doc.Info is { } info)
        {
            EditProjectProperties(new ProjectProperties(form.Name.Trim(), form.Client.Trim(), info.Job, info.Standard, info.Language, info.Settings));
            Doc.ClearHistory();
            History.Rebuild();
        }
        if (form.TargetPath is { } path && lk != null) SaveTo(path, lk);
        return true;
    }

    private void SaveAsTemplate(SaveTemplateArgs? given)
    {
        var args = given;
        if (args == null)
        {
            string name = Doc.Info?.Name ?? "", desc = "";
            var yesNo = new[] { Text.Get("p12.no"), Text.Get("p12.yes") };
            string keep = yesNo[1];
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4a.save.name"), () => name, v => name = v),
                new(Text.Get("p14.l4a.save.desc"), () => desc, v => desc = v),
                new(Text.Get("p14.l4a.save.keep"), () => keep, v => keep = v, yesNo),
            };
            if (!Ui.EditForm(Text.Get("cmd.file.template.save"), fields, () => name.Trim().Length > 0 ? null : Text.Get("p14.l4a.tpl.bad"))) return;
            args = new SaveTemplateArgs(name, desc, keep == yesNo[1]);
        }
        var overwrite = args.Overwrite;
        var existing = Templates.FindByName(args.Name);
        if (existing != null && !overwrite)
        {
            if (!Ui.AskYesNo(Text.Format("p14.l4a.save.overwrite", args.Name.Trim()), warning: true)) return;
            overwrite = true;
        }
        var id = Templates.Save(Doc, args.Name, args.Description, args.KeepFolioContent, overwrite);
        Log(Text.Format("p14.l4a.save.done", args.Name.Trim(), id));
    }

    private void DeleteTemplate(string? given)
    {
        var user = Templates.List();
        if (user.Count == 0) { Ui.Info(Text.Get("p14.l4a.delete.none")); return; }
        TemplateInfo? target;
        if (given != null) target = user.FirstOrDefault(t => t.Id == given) ?? throw new InvalidOperationException(Text.Format("p14.l4a.delete.unknown", given));
        else
        {
            var labels = user.Select(t => t.Name).ToList();
            string chosen = labels[0];
            if (!Ui.EditForm(Text.Get("cmd.file.template.delete"), new List<FormField> { new(Text.Get("p14.l4a.tpl.choose"), () => chosen, v => chosen = v, labels) },
                    () => labels.Contains(chosen) ? null : Text.Get("p14.l4a.tpl.bad"))) return;
            target = user[labels.IndexOf(chosen)];
        }
        if (!Ui.AskYesNo(Text.Format("p14.l4a.delete.confirm", target.Name), warning: true)) return;
        Templates.Delete(target.Id);
        Log(Text.Format("p14.l4a.delete.done", target.Name));
    }

    private static string Setting(ProjectInfo info, string key) => info.Settings.TryGetValue(key, out var v) ? v : "";

    private void EditProjectProperties(ProjectProperties? given)
    {
        var svc = new ProjectPropertiesService(Doc);
        var info = Doc.Info ?? throw new InvalidOperationException(Text.Get("p14.l4a.props.noinfo"));
        var wanted = given;
        if (wanted == null)
        {
            string name = info.Name, client = info.Client, job = info.Job, standard = info.Standard, language = info.Language;
            string description = Setting(info, ProjectKeys.Description), address = Setting(info, ProjectKeys.Address), author = Setting(info, ProjectKeys.Author);
            string width = Setting(info, ProjectKeys.FolioWidth), height = Setting(info, ProjectKeys.FolioHeight), grid = Setting(info, ProjectKeys.FolioGrid);
            string columns = Setting(info, ProjectKeys.FolioColumns), rows = Setting(info, ProjectKeys.FolioRows);
            string numPrefix = Setting(info, ProjectKeys.FolioNumPrefix), numDigits = Setting(info, ProjectKeys.FolioNumDigits);
            string modeFree = Text.Get("dossier.props.mode.free"), modeAuto = Text.Get("dossier.props.mode.auto");
            string numMode = Setting(info, ProjectKeys.FolioNumAuto) == "auto" ? modeAuto : modeFree;
            var standards = ProjectKeys.Standards.Contains(standard) ? ProjectKeys.Standards.ToList() : ProjectKeys.Standards.Append(standard).ToList();
            var languages = ProjectKeys.Languages.Contains(language) ? ProjectKeys.Languages.ToList() : ProjectKeys.Languages.Append(language).ToList();
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4a.props.name"), () => name, v => name = v),
                new(Text.Get("p14.l4a.props.client"), () => client, v => client = v),
                new(Text.Get("p14.l4a.props.job"), () => job, v => job = v),
                new(Text.Get("p14.l4a.props.standard"), () => standard, v => standard = v, standards),
                new(Text.Get("p14.l4a.props.language"), () => language, v => language = v, languages),
                new(Text.Get("p14.l4a.props.description"), () => description, v => description = v),
                new(Text.Get("p14.l4a.props.address"), () => address, v => address = v),
                new(Text.Get("p14.l4a.props.author"), () => author, v => author = v),
                new(Text.Get("p14.l4a.props.width"), () => width, v => width = v),
                new(Text.Get("p14.l4a.props.height"), () => height, v => height = v),
                new(Text.Get("p14.l4a.props.grid"), () => grid, v => grid = v),
                new(Text.Get("p14.l4a.props.columns"), () => columns, v => columns = v),
                new(Text.Get("p14.l4a.props.rows"), () => rows, v => rows = v),
                new(Text.Get("dossier.props.prefix"), () => numPrefix, v => numPrefix = v),
                new(Text.Get("dossier.props.digits"), () => numDigits, v => numDigits = v),
                new(Text.Get("dossier.props.mode"), () => numMode, v => numMode = v, new[] { modeFree, modeAuto }),
            };
            // saisie à la française : la virgule décimale est acceptée dans la boîte de dialogue, stockée avec un point
            static string Dot(string s) => (s ?? "").Trim().Replace(',', '.');
            ProjectProperties Build() => new(name, client, job, standard, language, new ValueMap(new Dictionary<string, string>
            {
                [ProjectKeys.Description] = description, [ProjectKeys.Address] = address, [ProjectKeys.Author] = author,
                [ProjectKeys.FolioWidth] = Dot(width), [ProjectKeys.FolioHeight] = Dot(height), [ProjectKeys.FolioGrid] = Dot(grid),
                [ProjectKeys.FolioColumns] = Dot(columns), [ProjectKeys.FolioRows] = Dot(rows),
                [ProjectKeys.FolioNumPrefix] = numPrefix ?? "", [ProjectKeys.FolioNumDigits] = (numDigits ?? "").Trim(),
                [ProjectKeys.FolioNumAuto] = numMode == modeAuto ? "auto" : "",
            }));
            string? Check() { var pl = svc.Plan(Build()); return pl.IsRefused ? string.Join(Environment.NewLine, pl.Refusals) : null; }
            if (!Ui.EditForm(Text.Get("cmd.file.project.properties"), fields, Check)) return;
            wanted = Build();
        }
        var plan = svc.Plan(wanted);
        Log(svc.Apply(plan) ? Text.Get("p14.l4a.props.done") : Text.Get("p14.l4a.props.same"));
    }
}
