using LammeCAD.Application.Dossier;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>folio.section.set</c> : folio et section (clé intégrée, nom libre ou vide = automatique).</summary>
public sealed record FolioSectionArgs(EntityId Folio, string Section);

/// <summary>Paramètre de <c>folio.number.set</c> : folio, numéro affiché libre (vide = calculé) et indice.</summary>
public sealed record FolioNumberArgs(EntityId Folio, string Label, string Index);

/// <summary>Formulaire de « Générer le dossier » : types de folios de fin voulus (la garde et le sommaire sont toujours produits) et format.</summary>
public sealed class DossierDraft
{
    private static string T(string key) => Text.Get(key);
    private static string Yes => T("p20b.form.yes");
    private static string No => T("p20b.form.no");
    private readonly string[] _kinds = { Yes, Yes, Yes, Yes };
    private string _format = T("p20b.form.format.a3");
    private string _sort = No;

    /// <summary>Le tri par section démarre à la valeur du réglage du projet (enregistré à la validation).</summary>
    public DossierDraft(bool sortSetting = false) => _sort = sortSetting ? Yes : No;

    private static readonly EndFolioKind[] Kinds = { EndFolioKind.TerminalPlan, EndFolioKind.Bom, EndFolioKind.Cables, EndFolioKind.Wires };
    private static readonly string[] Labels = { "p20b.label.terminal", "p20b.label.bom", "p20b.label.cables", "p20b.label.wires" };

    private static IReadOnlyList<(string Label, double W, double H)> Formats => new[]
    {
        (T("p20b.form.format.a3"), 420.0, 297.0), (T("p20b.form.format.a4"), 297.0, 210.0), (T("p20b.form.format.a2"), 594.0, 420.0),
    };

    public IReadOnlyList<FormField> Fields
    {
        get
        {
            var yesNo = new[] { Yes, No };
            var fields = Labels.Select((key, i) => new FormField(T(key), () => _kinds[i], v => _kinds[i] = v, yesNo)).ToList();
            fields.Add(new FormField(T("p20b.form.format"), () => _format, v => _format = v, Formats.Select(f => f.Label).ToList()));
            fields.Add(new FormField(T("p24.form.sort"), () => _sort, v => _sort = v, yesNo));
            return fields;
        }
    }

    public DossierRequest Apply()
    {
        var kinds = Kinds.Where((_, i) => _kinds[i] == Yes).ToHashSet();
        var format = Formats.First(f => f.Label == _format);
        return new DossierRequest(kinds, Format: new GeneratedFolioOptions(format.W, format.H), SortSections: _sort == Yes);
    }
}

/// <summary>Gestion des folios du dossier (insertion, duplication, déplacement, section, numéro) et « Générer le dossier » (P23).</summary>
public sealed partial class MainViewModel
{
    public FolioService FolioSvc { get; private set; } = null!;
    public DossierService DossierSvc { get; private set; } = null!;

    private void CreateDossierServices()
    {
        FolioSvc = new FolioService(Doc, () => ClipboardSvc);
        DossierSvc = new DossierService(EndFolioSvc);
    }

    private void RegisterDossierCommands()
    {
        const string E = "Édition", I = "Insertion", R = "Rapports";
        Reg("folio.insert.before", "Insérer un folio avant", I, "F-20", null, p => Guard(() => InsertFolio(p, after: false)), HasFolio);
        Reg("folio.insert.after", "Insérer un folio après", I, "F-20", null, p => Guard(() => InsertFolio(p, after: true)), HasFolio);
        Reg("folio.duplicate", "Dupliquer le folio", E, "F-20", null, p => Guard(() => DuplicateFolio(p)), HasFolio);
        Reg("folio.move.up", "Monter le folio", E, "F-20", null, p => Guard(() => MoveFolio(p, -1)), HasFolio);
        Reg("folio.move.down", "Descendre le folio", E, "F-20", null, p => Guard(() => MoveFolio(p, 1)), HasFolio);
        Reg("folio.section.set", "Section du folio…", E, "F-20", null, p => Guard(() => SetFolioSection(p)), HasFolio);
        Reg("folio.number.set", "Numéro du folio…", E, "F-20", null, p => Guard(() => SetFolioNumber(p)), HasFolio);
        Reg("report.dossier.generate", "Générer le dossier…", R, "F-08", null, p => Guard(() => GenerateDossier(p, update: false)), sep: true);
        Reg("report.dossier.update", "Mettre à jour le dossier", R, "F-08", null, p => Guard(() => GenerateDossier(p, update: true)), _ => DossierSvc.Exists);
    }

    private EntityId FolioParam(object? p) => p switch
    {
        EntityId id => id,
        FolioViewModel vm => vm.FolioId,
        _ => ActiveFolio?.FolioId ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio")),
    };

    private string LabelOf(EntityId id) => Doc.Get<Folio>(id) is { } f ? FolioSvc.Numbering.Label(f) : "";

    private void InsertFolio(object? p, bool after)
    {
        var folio = FolioSvc.Insert(FolioParam(p), after);
        Log(Text.Format("dossier.log.inserted", FolioSvc.Numbering.Label(folio)));
    }

    private void DuplicateFolio(object? p)
    {
        var id = FolioParam(p);
        var source = LabelOf(id);
        var copy = FolioSvc.Duplicate(id);
        Log(Text.Format("dossier.log.duplicated", source, FolioSvc.Numbering.Label(copy)));
    }

    private void MoveFolio(object? p, int delta) => Log(Text.Get(FolioSvc.Move(FolioParam(p), delta) ? "dossier.log.moved" : "dossier.log.edge"));

    /// <summary>Clé intégrée si le texte est le nom (localisé) ou la clé d'une section intégrée, sinon le nom libre.</summary>
    internal static string ParseSection(string text)
    {
        var t = (text ?? "").Trim();
        foreach (var key in FolioSections.BuiltIn)
            if (string.Equals(t, EndFolioService.SectionName(key), StringComparison.CurrentCultureIgnoreCase)
                || string.Equals(t, EndFolioService.SectionName(key, Text.French), StringComparison.CurrentCultureIgnoreCase)
                || string.Equals(t, EndFolioService.SectionName(key, Text.English), StringComparison.CurrentCultureIgnoreCase)) return key;
        return t;
    }

    private void SetFolioSection(object? p)
    {
        EntityId id;
        string section;
        if (p is FolioSectionArgs a) { id = a.Folio; section = a.Section; }
        else
        {
            id = FolioParam(p);
            var current = Doc.Get<Folio>(id) is { } f && f.Properties.TryGetValue(FolioProps.Section, out var s) ? EndFolioService.SectionName(s) : "";
            var typed = Ui.PromptText(Text.Get("dossier.section.prompt.title"), Text.Get("dossier.section.prompt"), current);
            if (typed == null) return;
            section = typed;
        }
        var key = ParseSection(section);
        int n = FolioSvc.SetSection(new[] { id }, key);
        Log(n == 0 ? Text.Get("dossier.log.nochange")
            : key.Length == 0 ? Text.Format("dossier.log.section.auto", n) : Text.Format("dossier.log.section", n, EndFolioService.SectionName(key)));
    }

    private void SetFolioNumber(object? p)
    {
        FolioNumberArgs args;
        if (p is FolioNumberArgs given) args = given;
        else
        {
            var id = FolioParam(p);
            var f = Doc.Get<Folio>(id) ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
            string label = f.Properties.TryGetValue(FolioProps.Label, out var l) ? l : "", index = f.Properties.TryGetValue(FolioProps.Index, out var x) ? x : "";
            var fields = new List<FormField>
            {
                new(Text.Get("dossier.number.label"), () => label, v => label = v),
                new(Text.Get("dossier.number.index"), () => index, v => index = v),
            };
            string? Check() => FolioNumbering.CheckLabel((label ?? "").Trim()) ?? FolioNumbering.CheckLabel((index ?? "").Trim());
            if (!Ui.EditForm(Text.Get("dossier.number.title"), fields, Check)) return;
            args = new FolioNumberArgs(id, label, index);
        }
        Log(Text.Get(FolioSvc.SetNumber(args.Folio, args.Label, args.Index) ? "dossier.log.number" : "dossier.log.nochange"));
    }

    /// <summary>Gardes détachées existantes : propose de les remplacer (Oui), de les garder (Non) ou d'annuler. Faux = annulé. Choix déjà fait : rien n'est demandé.</summary>
    private bool ResolveCover(ref DossierRequest request)
    {
        if (request.Cover == CoverChoice.Keep) return true;
        var pending = DossierSvc.PendingCovers(request);
        // « Remplacer » ne vaut que pour les gardes déjà présentées : une garde apparue ensuite (garde générée retouchée, détachée) est redemandée
        var asked = request.Cover == CoverChoice.Replace ? request.CoverIds ?? new HashSet<EntityId>() : new HashSet<EntityId>();
        var fresh = pending.Where(f => !asked.Contains(f.Id)).ToList();
        if (fresh.Count == 0) return true;
        switch (Ui.AskYesNoCancel(Text.Format("p26.dossier.cover.prompt", fresh.Count)))
        {
            case true:
                request = request with { Cover = CoverChoice.Replace, CoverIds = asked.Concat(fresh.Select(f => f.Id)).ToHashSet() };
                Log(Text.Format("p26.dossier.cover.replaced", fresh.Count));
                return true;
            case false: request = request with { Cover = CoverChoice.Keep }; Log(Text.Get("p26.dossier.cover.kept")); return true;
            default: return false;
        }
    }

    /// <summary>Génération (formulaire puis confirmation si aucun paramètre) ou mise à jour du dossier ; refus des folios modifiés à la main, détachement sur confirmation.</summary>
    private void GenerateDossier(object? p, bool update)
    {
        DossierRequest request;
        if (p is DossierRequest given) request = given with { Update = update };
        else if (update)
        {
            if (!DossierSvc.Exists) { Log(Text.Get("dossier.log.none")); return; }
            request = new DossierRequest(DossierRequest.AllKinds, Update: true);
        }
        else
        {
            var draft = new DossierDraft(DossierSvc.SortSectionsSetting);
            if (!Form(Text.Get("dossier.form.title"), draft.Fields, draft.Apply, out request)) return;
            if (!Ui.AskYesNo(Text.Get("dossier.form.confirm"))) return;
        }
        if (!ResolveCover(ref request)) return;

        var outcome = DossierSvc.Generate(request);
        if (outcome.Result.IsRefused)
        {
            var lines = string.Join(Environment.NewLine, outcome.Result.Blocked.Select(m =>
                Text.Format("p20b.modified.line", m.Number, EndGroupLabel(m.Group), Text.Get("p20b.reason." + m.Reason))));
            if (request.Detach || !Ui.AskYesNo(Text.Format("p20b.detach.ask", lines), warning: true))
            {
                Report(Text.Get("p20b.refuse") + Environment.NewLine + lines);
                return;
            }
            request = request with { Detach = true };
            if (!ResolveCover(ref request)) return;
            outcome = DossierSvc.Generate(request);
        }
        if (outcome.Result.Detached.Count > 0) Log(Text.Format("p20b.log.detached", outcome.Result.Detached.Count));
        if (outcome.Result.Skipped.Count > 0) Log(Text.Format("p20b.log.skipped", string.Join(", ", outcome.Result.Skipped.Select(EndGroupLabel))));
        Log(outcome.Changes == 0
            ? Text.Format("dossier.log.uptodate", outcome.Result.Folios.Count)
            : Text.Format("dossier.log.done", outcome.Changes, outcome.Result.Folios.Count));
    }
}
