using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre des commandes <c>titleblock.image.*</c> : fichier (vide = demandé), nom (vide = dérivé du fichier), image visée (renommer, remplacer, supprimer).</summary>
public sealed record ProjectImageArgs(string Path = "", string Name = "", EntityId? Id = null);

/// <summary>Logo du cartouche et tableau de révisions (F-13) : choix et retrait du logo, « Nouvelle révision ».</summary>
public sealed partial class MainViewModel
{
    /// <summary>Éditeur de logo et de révisions sur le document courant (sans état : recréé à chaque accès).</summary>
    public TitleBlockEditor TitleBlockEdit => new(Doc);

    /// <summary>Éditeur graphique de cartouches et images du projet sur le document courant (sans état : recréés à chaque accès).</summary>
    public TitleBlockDesignService TitleBlockDesign => new(Doc);
    public ProjectImageManager ProjectImages => new(Doc);

    /// <summary>Ouvre la fenêtre de l'éditeur de cartouche ; nul = aucune fenêtre (tests : <see cref="LastTitleBlockDesigner"/>).</summary>
    public Action<MainViewModel, TitleBlockDesigner>? TitleBlockDesignerOpener { get; set; } = TitleBlockDesignerWindow.Show;

    /// <summary>Ouvre la fenêtre des images du projet ; nul = aucune fenêtre.</summary>
    public Action<MainViewModel>? ProjectImagesOpener { get; set; } = ProjectImagesWindow.Show;

    /// <summary>Dernier éditeur de cartouche ouvert (tests, scripts).</summary>
    public TitleBlockDesigner? LastTitleBlockDesigner { get; private set; }

    private void RegisterTitleBlockEditingCommands()
    {
        const string I = "Insertion", M = "F-13";
        Reg("titleblock.logo.set", "Choisir le logo du cartouche…", I, M, null, p => RunExchange(() => SetTitleBlockLogo(p as string)), _ => Doc.Info != null);
        Reg("titleblock.logo.remove", "Retirer le logo du cartouche", I, M, null, _ => RunExchange(RemoveTitleBlockLogo), _ => TitleBlockEdit.Logo != null);
        Reg("titleblock.design", "Éditeur de cartouche…", I, M, null, p => RunExchange(() => DesignTitleBlock(p as string)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("titleblock.images", "Images du projet…", I, M, null, _ => RunExchange(() => ProjectImagesOpener?.Invoke(this)), _ => Doc.Info != null);
        Reg("titleblock.image.add", "Ajouter une image au projet…", I, M, null, p => RunExchange(() => AddProjectImage(p as ProjectImageArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("titleblock.image.rename", "Renommer une image du projet", I, M, null, p => RunExchange(() => RenameProjectImage(p as ProjectImageArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("titleblock.image.replace", "Remplacer une image du projet…", I, M, null, p => RunExchange(() => ReplaceProjectImage(p as ProjectImageArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("titleblock.image.remove", "Supprimer une image du projet", I, M, null, p => RunExchange(() => RemoveProjectImage(p as ProjectImageArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("titleblock.revision.new", "Nouvelle révision…", I, M, null, p => RunExchange(() => NewRevision(p as NewRevisionRequest)), _ => Doc.Info != null);
    }

    private void DesignTitleBlock(string? sourceId)
    {
        var svc = TitleBlockDesign;
        if (sourceId == null)
        {
            var blank = Text.Get("tb.design.blank");
            var choices = new[] { blank }.Concat(svc.Sources().Select(x => x.Id)).ToList();
            string chosen = Doc.Folios.FirstOrDefault() is { } f0 ? TitleBlocks.Resolve(Doc.Info, f0, Doc.All<TitleBlockDefinition>().ToList()).Id : blank;
            var fields = new List<FormField> { new(Text.Get("tb.design.source"), () => chosen, v => chosen = v.Trim(), choices) };
            if (!Ui.EditForm(Text.Get("cmd.titleblock.design"), fields, () => choices.Contains(chosen) ? null : Text.Get("p14.l4b.bad.choice"))) return;
            sourceId = chosen == blank ? "" : chosen;
        }
        var designer = svc.Open(sourceId);
        LastTitleBlockDesigner = designer;
        TitleBlockDesignerOpener?.Invoke(this, designer);
    }

    /// <summary>Enregistre le cartouche édité dans le projet (définition embarquée, une étape d'annulation). Retourne le motif du refus, nul si enregistré.</summary>
    public string? SaveTitleBlockDesign(TitleBlockDesigner designer)
    {
        try
        {
            // définition supprimée (ex. annulation de sa création) : le travail n'est pas perdu, proposition de l'enregistrer comme nouveau cartouche
            bool asNew = designer.DefinitionId is { } defId && Doc.Get<TitleBlockDefinition>(defId) == null
                && Ui.AskYesNo(Text.Format("tb.design.savenew", designer.Template.Id));
            var saved = TitleBlockDesign.Save(designer, asNew);
            Log(Text.Format("tb.design.saved", saved.Template.Id));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
    }

    /// <summary>Exporte le cartouche édité en <c>.vtb</c> (validation puis écriture atomique). <paramref name="path"/> nul = demandé. Retourne le motif du refus ou nul (aussi nul si l'utilisateur annule).</summary>
    public string? ExportTitleBlockDesign(TitleBlockDesigner designer, string? path = null)
    {
        try
        {
            var bytes = TitleBlockDesign.Export(designer);
            path ??= Ui.PickSaveFile(TitleBlockFilter, Text.Get("cmd.titleblock.export"), ".vtb", designer.Template.Id);
            if (path == null) return null;
            new AtomicFileWriter().Write(path, s => s.Write(bytes), true);
            Log(Text.Format("p14.l4b.export.done", designer.Template.Id, path));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>Octets d'une image choisie par l'utilisateur : taille bornée AVANT lecture (entrée non fiable), format et dimensions vérifiés par le domaine.</summary>
    private static byte[] ReadImageFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException(Text.Format("tb.logo.missing", path));
        if (file.Length > ImageFormats.MaxBytes) throw new InvalidOperationException(Text.Format("tb.logo.toobig", file.Length, ImageFormats.MaxBytes));
        return File.ReadAllBytes(path);
    }

    private void AddProjectImage(ProjectImageArgs? args)
    {
        var path = args is { Path.Length: > 0 } ? args.Path : Ui.PickOpenFile(Text.Get("tb.filter.image"), Text.Get("tb.image.pick"));
        if (path == null) return;
        var image = ProjectImages.Add(ReadImageFile(path), Path.GetFileName(path), args?.Name);
        Log(Text.Format("tb.image.added", image.Name, image.PixelWidth, image.PixelHeight));
    }

    private void RenameProjectImage(ProjectImageArgs? args)
    {
        if (args?.Id is not { } id) throw new ArgumentException(Text.Get("tb.image.noid"));
        var image = ProjectImages.Rename(id, args.Name);
        Log(Text.Format("tb.image.renamed", image.Name));
    }

    private void ReplaceProjectImage(ProjectImageArgs? args)
    {
        if (args?.Id is not { } id) throw new ArgumentException(Text.Get("tb.image.noid"));
        var path = args.Path.Length > 0 ? args.Path : Ui.PickOpenFile(Text.Get("tb.filter.image"), Text.Get("tb.image.pick"));
        if (path == null) return;
        var image = ProjectImages.Replace(id, ReadImageFile(path));
        Log(Text.Format("tb.image.replaced", image.Name, image.PixelWidth, image.PixelHeight));
    }

    private void RemoveProjectImage(ProjectImageArgs? args)
    {
        if (args?.Id is not { } id) throw new ArgumentException(Text.Get("tb.image.noid"));
        var name = Doc.Get<ImageAsset>(id)?.Name ?? "";
        ProjectImages.Remove(id);
        Log(Text.Format("tb.image.removed", name));
    }

    private void SetTitleBlockLogo(string? path)
    {
        path ??= Ui.PickOpenFile(Text.Get("tb.filter.image"), Text.Get("tb.logo.pick"));
        if (path == null) return;
        // entrée non fiable : taille bornée AVANT lecture, format et dimensions vérifiés par le domaine
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException(Text.Format("tb.logo.missing", path));
        if (file.Length > ImageFormats.MaxBytes) throw new InvalidOperationException(Text.Format("tb.logo.toobig", file.Length, ImageFormats.MaxBytes));
        var image = TitleBlockEdit.SetLogo(File.ReadAllBytes(path), Path.GetFileName(path));
        Log(Text.Format("tb.logo.done", image.Name, image.PixelWidth, image.PixelHeight));
    }

    private void RemoveTitleBlockLogo()
    {
        if (TitleBlockEdit.RemoveLogo()) Log(Text.Get("tb.logo.removed"));
    }

    private void NewRevision(NewRevisionRequest? given)
    {
        var request = given;
        if (request == null)
        {
            string index = "", date = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), author = Doc.Info?.Settings.TryGetValue("titleblock.drawnBy", out var a) == true ? a : "", description = "";
            var yes = Text.Get("tb.rev.yes"); var no = Text.Get("tb.rev.no");
            string perFolio = yes;
            var fields = new List<FormField>
            {
                new(Text.Get("tb.rev.f.index"), () => index, v => index = v.Trim()),
                new(Text.Get("tb.rev.f.date"), () => date, v => date = v.Trim()),
                new(Text.Get("tb.rev.f.author"), () => author, v => author = v),
                new(Text.Get("tb.rev.f.description"), () => description, v => description = v),
                new(Text.Get("tb.rev.f.perfolio"), () => perFolio, v => perFolio = v, new[] { yes, no }),
            };
            string? Check()
            {
                try
                {
                    var probe = new DrawingRevision(index.Length == 0 ? "A" : index, date, author.Trim(), description.Trim(), default);
                    return DrawingRevisions.Check(probe) ?? (perFolio == yes || perFolio == no ? null : Text.Get("tb.rev.bad"));
                }
                catch (ArgumentException ex) { return ex.Message; }
            }
            if (!Ui.EditForm(Text.Get("cmd.titleblock.revision.new"), fields, Check)) return;
            request = new NewRevisionRequest(index, date, author, description, perFolio == yes);
        }
        var row = TitleBlockEdit.NewRevision(request);
        Log(Text.Format("tb.rev.done", row.Index, Doc.Folios.Count(f => f.Revision == row.Index)));
    }
}
