using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Projects;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>folio.renumber.from</c> : premier folio, son numéro et le pas.</summary>
public sealed record FolioRenumberArgs(EntityId From, int First, int Step = 1);

/// <summary>Liens et fiches techniques d'un élément, renumérotation à partir d'un folio, repérage d'un folio, plein écran, fermeture du projet.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Plein écran demandé (la fenêtre principale bascule).</summary>
    public event Action? FullScreenRequested;

    /// <summary>Disposition des folios ouverts demandée à la fenêtre : vrai = mosaïque (un panneau par folio, côte à côte), faux = un seul groupe d'onglets.</summary>
    public event Action<bool>? ArrangeRequested;

    /// <summary>Active le folio choisi (paramètre : identifiant ou numéro ; sans paramètre : liste des folios du projet).</summary>
    private void SwitchSheet(object? p)
    {
        var ordered = Folios.OrderBy(f => Doc.Get<Folio>(f.FolioId)?.Number ?? int.MaxValue).ToList();
        FolioViewModel? target = p switch
        {
            EntityId id => ordered.FirstOrDefault(f => f.FolioId == id),
            int n => ordered.FirstOrDefault(f => Doc.Get<Folio>(f.FolioId)?.Number == n),
            _ => null,
        };
        if (p == null)
        {
            var labels = ordered.Select(f => $"{Doc.Get<Folio>(f.FolioId)?.Number} — {f.Title}").ToList();
            if (ChooseIndex(Text.Get("cmd.window.switch.sheet"), Text.Get("switch.sheet.pick"), labels) is not { } i) return;
            target = ordered[i];
        }
        ActiveFolio = target ?? throw new InvalidOperationException(Text.Format("switch.sheet.unknown", p));
    }

    private void RegisterLinkCommands()
    {
        const string C = "Composants", E = "Édition", V = "Affichage", W = "Fenêtre", F = "Fichier";
        Reg("component.link.set", "Lien vers un document ou une page…", C, "F-09", null, p => Guard(() => SetLink(p as string)), HasOneSymbol, sep: true);
        Reg("component.link.open", "Ouvrir le lien", C, "F-09", null, _ => Guard(OpenLink), _ => SelectedLink() != null);
        Reg("component.datasheet.open", "Ouvrir la fiche technique", C, "F-09", null, _ => Guard(OpenDatasheet), _ => SelectedDatasheet() != null);
        Reg("tag.renumber.sheet", "Renuméroter les repères du folio", C, "F-05", null, _ => RunTagging(RenumberSheetTags), HasFolio);
        Reg("folio.renumber.from", "Renuméroter à partir de ce folio…", E, "F-20", null, p => Guard(() => RenumberFrom(p)), HasFolio);
        Reg("view.fullscreen", "Plein écran", V, "F-17", "F11", _ => FullScreenRequested?.Invoke());
        Reg("window.switch.sheet", "Basculer vers un folio…", W, "F-17", null, p => Guard(() => SwitchSheet(p)), _ => Folios.Count > 0);
        Reg("window.tile", "Folios en mosaïque", W, "F-17", null, _ => ArrangeRequested?.Invoke(true), _ => OpenFolios.Count > 1);
        Reg("window.cascade", "Regrouper les folios en onglets", W, "F-17", null, _ => ArrangeRequested?.Invoke(false), _ => OpenFolios.Count > 1);
        Reg("window.close.all", "Fermer les autres folios", W, "F-17", null, _ => CloseOtherTabs(), _ => OpenFolios.Count > 1);
        Reg("file.close", "Fermer le projet", F, "F-01", null, _ => CloseProject());
    }

    // ---------- liens ----------

    private string? SelectedLink() =>
        ActiveFolio is { Selection.Count: 1 } && SelectedSymbols() is [var id] && Doc.Get<SymbolInstance>(id) is { } s && s.Attributes.TryGetValue(ElementLinks.Attribute, out var l) && l.Length > 0 ? l : null;

    private string? ProjectDirectory => _path == null ? null : Path.GetDirectoryName(Path.GetFullPath(_path));

    private void SetLink(string? given)
    {
        var s = Doc.Get<SymbolInstance>(SelectedSymbols()[0])!;
        var target = given ?? Ui.PromptText(Text.Get("cmd.component.link.set"), Text.Get("link.prompt"), SelectedLink() ?? "");
        if (target == null) return;
        target = target.Trim().Trim('"');
        if (target.Length > 0)
        {
            if (!ElementLinks.IsValid(target)) throw new ArgumentException(Text.Format("link.invalid", string.Join(", ", ElementLinks.Extensions)));
            target = ElementLinks.Shorten(target, ProjectDirectory);
        }
        var attributes = target.Length == 0 ? s.Attributes.Without(ElementLinks.Attribute) : s.Attributes.With(ElementLinks.Attribute, target);
        if (attributes.Equals(s.Attributes)) return;
        using var tx = Doc.Begin(Text.Get("link.tx"));
        tx.Update(s with { Attributes = attributes });
        tx.Commit();
        Log(target.Length == 0 ? Text.Get("link.removed") : Text.Format("link.done", target));
    }

    private void OpenLink()
    {
        if (SelectedLink() is not { } link) return;
        var target = ElementLinks.Resolve(link, ProjectDirectory) ?? throw new InvalidOperationException(Text.Format("link.unresolved", link));
        // document : la cible vient du projet, elle est montrée avant l'ouverture (et avant tout accès au disque ou au réseau)
        if (!ElementLinks.IsWeb(target))
        {
            if (!Ui.AskYesNo(Text.Format("link.open.ask", target))) return;
            if (!File.Exists(target)) throw new InvalidOperationException(Text.Format("link.missing", target));
        }
        Ui.OpenDocument(target);
    }

    private string? SelectedDatasheet()
    {
        if (ArticleCatalog is not { } catalog || ActiveFolio == null) return null;
        var ids = SelectionIds();
        if (ids.Count != 1) return null;
        return ArticleRefText.Parse(CurrentReference(ids)).Entries.Select(r => catalog.Find(r.Reference)?.DatasheetUrl).FirstOrDefault(u => !string.IsNullOrEmpty(u) && ElementLinks.IsWeb(u));
    }

    private void OpenDatasheet() { if (SelectedDatasheet() is { } url) Ui.OpenDocument(url); }

    // ---------- numérotation ----------

    private void RenumberSheetTags()
    {
        var ids = Doc.EntitiesOf(ActiveFolio!.FolioId).OfType<SymbolInstance>().Select(s => s.Id).ToList();
        int n = Tagging.PlanTags(true, ids).Changes.Count(c => c.OldTag.Length > 0);
        if (n > RetagConfirmThreshold && !Ui.AskYesNo(Text.Format("tag.auto.confirm", n), warning: true)) return;
        ReportTags(Tagging.AutoTag(true, ids));
    }

    private void RenumberFrom(object? p)
    {
        if (p is not FolioRenumberArgs args)
        {
            var folio = Doc.Get<Folio>(FolioParam(p))!;
            string first = folio.Number.ToString(CultureInfo.InvariantCulture), step = "1";
            static bool Number(string s, out int n) => int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n);
            var fields = new List<FormField>
            {
                new(Text.Get("renumber.first"), () => first, v => first = v),
                new(Text.Get("renumber.step"), () => step, v => step = v),
            };
            string? Check() => Number(first, out var f) && Number(step, out var s) ? FolioSvc.CheckRenumberFrom(folio.Id, f, s) : Text.Get("renumber.err.number");
            if (!Ui.EditForm(Text.Format("renumber.title", FolioSvc.Numbering.Label(folio)), fields, Check)) return;
            args = new FolioRenumberArgs(folio.Id, int.Parse(first.Trim(), CultureInfo.InvariantCulture), int.Parse(step.Trim(), CultureInfo.InvariantCulture));
        }
        Log(Text.Format("renumber.done", FolioSvc.RenumberFrom(args.From, args.First, args.Step)));
    }

    // ---------- fenêtre, projet ----------

    private void CloseOtherTabs()
    {
        foreach (var f in OpenFolios.Where(f => !ReferenceEquals(f, ActiveFolio)).ToList()) CloseFolioTab(f);
    }

    /// <summary>Ferme le projet (enregistrement proposé) et revient à l'accueil sur un projet vierge.</summary>
    private void CloseProject()
    {
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(NewProjectDocument(), null, null, false);
        Ui.ShowStartScreen(this);
    }
}
