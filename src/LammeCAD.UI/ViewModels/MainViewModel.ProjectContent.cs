using LammeCAD.Application.Localization;
using LammeCAD.Application.Projects;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;

namespace LammeCAD.UI.ViewModels;

/// <summary>Signataires par folio, documents joints, traduction des textes du projet.</summary>
public partial class MainViewModel
{
    private ProjectContentService ContentSvc => new(Doc);

    private void RegisterProjectContentCommands()
    {
        const string F = "Projet";
        Reg("folio.signatures", "Signataires du folio…", F, "F-20", null, p => RunExchange(() => EditSignatures(FolioParam(p))), HasFolio);
        Reg("titleblock.signatures", "Signataires du projet…", F, "F-20", null, _ => RunExchange(() => EditSignatures(null)), _ => Doc.Info != null);
        Reg("file.attachment.add", "Joindre un document…", F, "F-20", null, p => RunExchange(() => AddAttachment(p as string)), _ => Doc.Info != null);
        Reg("file.attachment.export", "Enregistrer un document joint…", F, "F-20", null, p => RunExchange(() => ExportAttachment(p as string)), _ => ContentSvc.Attachments.Count > 0);
        Reg("file.attachment.remove", "Retirer un document joint…", F, "F-20", null, p => RunExchange(() => RemoveAttachment(p as string)), _ => ContentSvc.Attachments.Count > 0);
        Reg("file.translation.export", "Exporter les textes à traduire…", F, "F-20", null, p => RunExchange(() => ExportTranslations(p as string)), _ => Doc.Info != null);
        Reg("file.translation.import", "Importer les traductions…", F, "F-20", null, p => RunExchange(() => ImportTranslations(p as string)), _ => Doc.Info != null);
        Reg("file.translation.language", "Langue de sortie…", F, "F-20", null, p => RunExchange(() => SetOutputLanguage(p as string)), _ => Doc.Info != null);
    }

    private void EditSignatures(EntityId? folio)
    {
        var f = folio is { } id ? Doc.Get<Folio>(id) : null;
        var values = FolioSignatures.Keys.ToDictionary(k => k, k => f == null
            ? (Doc.Info?.Settings.TryGetValue(k, out var v) == true ? v : "")
            : (f.Properties.TryGetValue(k, out var o) ? o : ""));
        var fields = FolioSignatures.Keys.Select(k => new FormField(Text.Get("sign." + k), () => values[k], v => values[k] = v)).ToList();
        string? Check() => values.Select(kv => FolioSignatures.Error(kv.Value) is { Length: > 0 } e ? $"{Text.Get("sign." + kv.Key)} : {e}" : null).FirstOrDefault(e => e != null);
        var title = f == null ? Text.Get("cmd.titleblock.signatures") : Text.Format("sign.form.folio", FolioSvc.Numbering.Label(f));
        if (!Ui.EditForm(title, fields, Check)) return;
        Log(ContentSvc.SetSignatures(folio, values) ? Text.Get("sign.done") : Text.Get("p14.l4a.props.same"));
    }

    private void AddAttachment(string? path)
    {
        path ??= Ui.PickOpenFile(Text.Get("attach.filter"), Text.Get("cmd.file.attachment.add"));
        if (path == null) return;
        // entrée non fiable : taille bornée AVANT lecture ; le contenu n'est jamais ouvert ni interprété
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException(Text.Format("tb.logo.missing", path));
        if (file.Length > ProjectAttachment.MaxBytes) throw new InvalidOperationException(Text.Format("attach.toobig", file.Length, ProjectAttachment.MaxBytes));
        var a = ContentSvc.AddAttachment(file.Name, File.ReadAllBytes(path));
        Log(Text.Format("attach.done", a.Name, a.Data.Length));
    }

    /// <summary>Pièce jointe nommée (argument), sinon choisie dans une liste.</summary>
    private ProjectAttachment? ChooseAttachment(string title, string? name)
    {
        var all = ContentSvc.Attachments;
        if (name != null) return all.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException(Text.Format("attach.unknown", name));
        var names = all.Select(a => a.Name).ToList();
        string chosen = names[0];
        if (!Ui.EditForm(title, new List<FormField> { new(Text.Get("attach.field"), () => chosen, v => chosen = v, names) }, () => names.Contains(chosen) ? null : Text.Get("attach.field"))) return null;
        return all.First(a => a.Name == chosen);
    }

    private void ExportAttachment(string? name)
    {
        if (ChooseAttachment(Text.Get("cmd.file.attachment.export"), name) is not { } a) return;
        var path = Ui.PickSaveFile(Text.Get("attach.filter"), Text.Get("cmd.file.attachment.export"), Path.GetExtension(a.Name), a.Name);
        if (path == null) return;
        File.WriteAllBytes(path, a.Data);
        Log(Text.Format("attach.saved", a.Name, path));
    }

    private void RemoveAttachment(string? name)
    {
        if (ChooseAttachment(Text.Get("cmd.file.attachment.remove"), name) is not { } a) return;
        ContentSvc.RemoveAttachment(a.Id);
        Log(Text.Format("attach.removed", a.Name));
    }

    private void ExportTranslations(string? path)
    {
        path ??= Ui.PickSaveFile(Text.Get("translate.filter"), Text.Get("cmd.file.translation.export"), ".csv", "traductions.csv");
        if (path == null) return;
        File.WriteAllText(path, ContentSvc.ExportTranslations(), new System.Text.UTF8Encoding(true));
        Log(Text.Format("translate.exported", path));
    }

    private void ImportTranslations(string? path)
    {
        path ??= Ui.PickOpenFile(Text.Get("translate.filter"), Text.Get("cmd.file.translation.import"));
        if (path == null) return;
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException(Text.Format("tb.logo.missing", path));
        if (file.Length > ProjectTranslation.MaxCsvChars) throw new InvalidOperationException(Text.Format("attach.toobig", file.Length, ProjectTranslation.MaxCsvChars));
        var (n, errors) = ContentSvc.ImportTranslations(File.ReadAllText(path));
        if (errors.Count > 0) throw new InvalidOperationException(Text.Format("translate.refused", string.Join(Environment.NewLine, errors.Take(10))));
        Log(Text.Format("translate.imported", n));
    }

    private void SetOutputLanguage(string? language)
    {
        if (language == null)
        {
            var choices = new List<string> { Text.Get("translate.none") }.Concat(ProjectKeys.Languages).ToList();
            string chosen = ProjectTranslation.Language(Doc.Info) is { Length: > 0 } cur ? cur : choices[0];
            if (!Ui.EditForm(Text.Get("cmd.file.translation.language"), new List<FormField> { new(Text.Get("translate.field"), () => chosen, v => chosen = v, choices) },
                () => choices.Contains(chosen) ? null : Text.Get("translate.field"))) return;
            language = chosen == choices[0] ? "" : chosen;
        }
        ContentSvc.SetOutputLanguage(language);
        Log(language.Trim().Length == 0 ? Text.Get("translate.language.none") : Text.Format("translate.language.done", language.Trim()));
    }
}
