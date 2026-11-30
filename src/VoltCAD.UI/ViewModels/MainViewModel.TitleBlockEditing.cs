using System.Globalization;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Printing;
using VoltCAD.Domain.Entities;

namespace VoltCAD.UI.ViewModels;

/// <summary>Logo du cartouche et tableau de révisions (F-13) : choix et retrait du logo, « Nouvelle révision ».</summary>
public sealed partial class MainViewModel
{
    /// <summary>Éditeur de logo et de révisions sur le document courant (sans état : recréé à chaque accès).</summary>
    public TitleBlockEditor TitleBlockEdit => new(Doc);

    private void RegisterTitleBlockEditingCommands()
    {
        const string I = "Insertion", M = "F-13";
        Reg("titleblock.logo.set", "Choisir le logo du cartouche…", I, M, null, p => RunExchange(() => SetTitleBlockLogo(p as string)), _ => Doc.Info != null);
        Reg("titleblock.logo.remove", "Retirer le logo du cartouche", I, M, null, _ => RunExchange(RemoveTitleBlockLogo), _ => TitleBlockEdit.Logo != null);
        Reg("titleblock.revision.new", "Nouvelle révision…", I, M, null, p => RunExchange(() => NewRevision(p as NewRevisionRequest)), _ => Doc.Info != null);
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
