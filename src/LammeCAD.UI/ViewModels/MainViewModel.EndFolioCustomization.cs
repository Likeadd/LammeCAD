using LammeCAD.Application.Localization;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>endlist.summary.customize</c> / <c>endlist.bom.customize</c> (tests, macros) : titre (vide = titre par défaut) et colonnes dans
/// l'ordre d'affichage (en-tête nul ou vide = en-tête par défaut).
/// </summary>
public sealed record EndListArgs(string? Title, IReadOnlyList<(string Key, string? Header)> Columns);

/// <summary>
/// Personnalisation des folios générés : modèle de page de garde (éditeur de cartouche), titre et colonnes de la liste des folios et de la
/// nomenclature, annulation des retouches d'un folio généré. Chaque réglage est une étape d'annulation, suivie de la mise à jour du dossier.
/// </summary>
public sealed partial class MainViewModel
{
    private void RegisterEndFolioCustomizationCommands()
    {
        Reg("cover.design", "Personnaliser la page de garde…", "Insertion", "F-13", null, _ => RunExchange(DesignCover), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("endlist.summary.customize", "Personnaliser la liste des folios…", "Insertion", "F-13", null,
            p => Guard(() => CustomizeEndList("summary", p as EndListArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("endlist.bom.customize", "Personnaliser la nomenclature…", "Insertion", "F-13", null,
            p => Guard(() => CustomizeEndList("bom", p as EndListArgs)), _ => Doc.Info != null && !Doc.IsReadOnly);
        Reg("endlist.retouch.reset", "Rétablir le contenu généré du folio", "Insertion", "F-13", null,
            p => Guard(() => ResetRetouches(p)), _ => ActiveFolio != null && Doc.Get<Folio>(ActiveFolio.FolioId) is { } f && EndFolioGenerator.IsGeneratedFolio(f));
    }

    /// <summary>
    /// Ouvre l'éditeur sur le modèle de page de garde du projet : un modèle intégré est copié, une définition du projet est modifiée en place ;
    /// l'enregistrement en fait la page de garde du projet (même étape d'annulation). Aperçu avec les valeurs de la page de garde générée.
    /// </summary>
    private void DesignCover()
    {
        var current = TitleBlocks.CoverOf(Doc.Info, PrintSvc.Definitions);
        var designer = TitleBlockDesign.Open(current.Id);
        designer.AssignSetting = TitleBlocks.SettingCover;
        var cover = Doc.Folios.FirstOrDefault(f => EndFolioMarks.GroupOf(f) is { } g && EndFolioMarks.KindOf(g) == EndFolioKind.Cover);
        if (cover != null) designer.PreviewFields = TitleBlockDesign.PreviewFields(cover);
        LastTitleBlockDesigner = designer;
        TitleBlockDesignerOpener?.Invoke(this, designer);
    }

    private static IReadOnlyList<string> ListColumns(string list) => list == "bom" ? EndFolioGenerator.BomColumns : EndFolioGenerator.SummaryColumns;

    private static string DefaultHeader(string list, string key)
    {
        var l = LammeCAD.Application.Reports.EndFolioService.Labels();
        return (list, key) switch
        {
            ("summary", "number") => l.FolioNumber, ("summary", "designation") => l.Designation, ("summary", "section") => l.Section,
            ("summary", "kind") => l.Kind, ("summary", "revision") => l.Revision, ("summary", _) => l.Name,
            (_, "tags") => l.Tag, (_, "folio") => l.Folio, (_, "designation") => l.Designation, (_, "reference") => l.Reference,
            (_, "manufacturer") => l.Manufacturer, (_, "quantity") => l.Quantity, (_, "family") => l.Family, (_, "supplier") => l.Supplier,
            (_, "supplierReference") => l.SupplierReference, _ => l.Location,
        };
    }

    private static string DefaultTitle(string list) => list == "bom" ? LammeCAD.Application.Reports.EndFolioService.Labels().Bom : LammeCAD.Application.Reports.EndFolioService.Labels().Summary;

    /// <summary>
    /// Titre et colonnes d'une liste générée (réglages du projet, une étape d'annulation), puis mise à jour du dossier s'il existe. Colonne inconnue,
    /// répétée, aucune colonne, ou en-tête avec « , » « = » : refus, rien n'est écrit.
    /// </summary>
    private void CustomizeEndList(string list, EndListArgs? given)
    {
        var info = Doc.Info ?? throw new InvalidOperationException(Text.Get("folioapp.err.noproject"));
        var args = given ?? AskEndList(list, info);
        if (args == null) return;
        var known = ListColumns(list);
        if (args.Columns.Count == 0) throw new ArgumentException(Text.Get("endlist.err.empty"));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, header) in args.Columns)
        {
            if (!known.Contains(key)) throw new ArgumentException(Text.Format("endlist.err.column", key));
            if (!seen.Add(key)) throw new ArgumentException(Text.Format("endlist.err.twice", key));
            if (header != null && (header.Contains(',') || header.Contains('=') || header.Any(char.IsControl) || header.Length > 40))
                throw new ArgumentException(Text.Format("endlist.err.header", header));
        }
        var spec = string.Join(", ", args.Columns.Select(c => c.Header is { } h && h.Trim().Length > 0 && h.Trim() != DefaultHeader(list, c.Key) ? $"{c.Key}={h.Trim()}" : c.Key));
        var defaultSpec = string.Join(", ", known.Take(list == "bom" ? 6 : 5));
        var title = (args.Title ?? "").Trim();
        if (title.Any(char.IsControl) || title.Length > 80) throw new ArgumentException(Text.Format("endlist.err.header", title));
        var m = spec == defaultSpec ? info.Settings.Without(EndFolioGenerator.ColumnsSetting(list)) : info.Settings.With(EndFolioGenerator.ColumnsSetting(list), spec);
        m = title.Length == 0 || title == DefaultTitle(list) ? m.Without(EndFolioGenerator.TitleSetting(list)) : m.With(EndFolioGenerator.TitleSetting(list), title);
        if (m == info.Settings) return;
        using (var tx = Doc.Begin(Text.Get("cmd.endlist." + list + ".customize")))
        {
            tx.Update(info with { Settings = m });
            tx.Commit();
        }
        Log(Text.Get("endlist.done." + list));
        if (DossierSvc.Exists) Registry.Execute("report.dossier.update");
    }

    /// <summary>Formulaire : titre, puis pour chaque colonne possible sa position (« — » = masquée) et son en-tête (vide = en-tête par défaut).</summary>
    private EndListArgs? AskEndList(string list, ProjectInfo info)
    {
        var known = ListColumns(list);
        var current = EndFolioGenerator.ColumnsOf(info, list);
        string hidden = Text.Get("endlist.hidden");
        var positions = new[] { hidden }.Concat(Enumerable.Range(1, known.Count).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        var pos = known.ToDictionary(k => k, k => current.Select((c, i) => (c, i)).Where(x => x.c.Key == k).Select(x => (x.i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault() ?? hidden);
        var head = known.ToDictionary(k => k, k => current.FirstOrDefault(c => c.Key == k).Header ?? DefaultHeader(list, k));
        string title = EndFolioGenerator.TitleOf(info, list, DefaultTitle(list));
        var fields = new List<FormField> { new(Text.Get("endlist.title"), () => title, v => title = v) };
        foreach (var k in known)
        {
            var key = k;
            fields.Add(new FormField(Text.Format("endlist.position", DefaultHeader(list, key)), () => pos[key], v => pos[key] = v, positions));
            fields.Add(new FormField(Text.Format("endlist.header", DefaultHeader(list, key)), () => head[key], v => head[key] = v));
        }
        string? Check()
        {
            var used = known.Where(k => pos[k] != hidden).ToList();
            if (used.Count == 0) return Text.Get("endlist.err.empty");
            if (used.Select(k => pos[k]).Distinct().Count() != used.Count) return Text.Get("endlist.err.position");
            foreach (var k in used)
                if (head[k].Contains(',') || head[k].Contains('=')) return Text.Format("endlist.err.header", head[k]);
            return null;
        }
        if (!Ui.EditForm(Text.Get("cmd.endlist." + list + ".customize"), fields, Check)) return null;
        var columns = known.Where(k => pos[k] != hidden).OrderBy(k => int.Parse(pos[k], System.Globalization.CultureInfo.InvariantCulture))
            .Select(k => (k, (string?)head[k])).ToList();
        return new EndListArgs(title, columns);
    }

    /// <summary>
    /// Rétablit le contenu généré du folio (paramètre : identifiant, sinon le folio actif) : les éléments retouchés sont retirés et les suppressions
    /// oubliées (une étape d'annulation), puis le dossier est mis à jour pour les recréer. Les ajouts faits à la main sont conservés.
    /// </summary>
    private void ResetRetouches(object? p)
    {
        var id = p as EntityId? ?? ActiveFolio?.FolioId ?? throw new InvalidOperationException(Text.Get("dossier.err.nofolio"));
        var folio = Doc.Get<Folio>(id);
        if (folio == null || !EndFolioGenerator.IsGeneratedFolio(folio)) { Log(Text.Get("endlist.reset.notgenerated")); return; }
        var all = Doc.Entities.ToList();
        var (edited, deleted) = EndFolioGenerator.Retouches(folio, all);
        if (edited.Count == 0 && deleted == 0) { Log(Text.Get("endlist.reset.none")); return; }
        var (reset, remove) = EndFolioGenerator.ResetRetouches(folio, all);
        using (var tx = Doc.Begin(Text.Get("cmd.endlist.retouch.reset")))
        {
            foreach (var e in remove) tx.Remove(e);
            tx.Update(reset);
            tx.Commit();
        }
        Log(Text.Format("endlist.reset.done", edited.Count + deleted));
        Registry.Execute("report.dossier.update");
    }
}
