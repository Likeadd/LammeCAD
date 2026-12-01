using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;

namespace LammeCAD.Application.Exchange;

/// <summary>
/// Aperçu d'import DXF : le modèle lu (le fichier n'est lu qu'une fois), les options, le plan et la révision du document sur laquelle il a été calculé.
/// Immuable ; <see cref="DxfImportService.Replan"/> en produit un nouveau sur le même modèle. <see cref="Seed"/> : graine des identifiants dérivés.
/// </summary>
public sealed record DxfImportPreview(string FileName, DxfModel Model, DxfImportOptions Options, DxfImportPlan Plan, long DocumentRevision)
{
    public Guid Seed { get; init; }
}

/// <summary>
/// Import d'un dessin DXF ASCII (spec P15 § 5, ADR-0019 § 4) : <see cref="Preview"/> lit le fichier UNE fois (borné, non fiable) et planifie sans aucune écriture ;
/// <see cref="Replan"/> replanifie sur le même modèle ; <see cref="Apply"/> applique EXACTEMENT le plan prévisualisé en UNE transaction (une étape d'annulation).
/// Plan refusé : <see cref="InvalidOperationException"/>, aucun <c>ChangeSet</c> ; document modifié depuis l'aperçu : <see cref="StalePlanException"/>, rien d'écrit.
/// Ne crée que de la géométrie (I20) ; chaque entité est validée par <see cref="ProjectDocument"/> comme un collage.
/// </summary>
public sealed class DxfImportService
{
    private readonly ProjectDocument _doc;
    private readonly IDxfFileSource _source;

    public DxfImportService(ProjectDocument doc, IDxfFileSource source)
    {
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>Lit <paramref name="path"/> et planifie. Fichier refusé → <see cref="ImportException"/> ; le document ne change pas.</summary>
    public DxfImportPreview Preview(string path, DxfImportOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(options);
        if (_doc.InTransaction) throw new InvalidOperationException("transaction en cours : import impossible");
        var read = DxfReader.Read(_source.Read(path));
        if (!read.IsOk) throw new ImportException(read.Error!, 0, "file.dxf");
        var name = Path.GetFileName(path);
        if (options.FolioName == "DXF") options = options with { FolioName = Path.GetFileNameWithoutExtension(name) };
        return Make(name, read.Value!, options, Guid.NewGuid());
    }

    /// <summary>Nouveau plan sur le MÊME modèle (le fichier n'est pas relu) ; la graine est conservée.</summary>
    public DxfImportPreview Replan(DxfImportPreview preview, DxfImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(options);
        if (_doc.InTransaction) throw new InvalidOperationException("transaction en cours : import impossible");
        if (options.FolioName == "DXF") options = options with { FolioName = preview.Options.FolioName };
        return Make(preview.FileName, preview.Model, options, preview.Seed);
    }

    private DxfImportPreview Make(string fileName, DxfModel model, DxfImportOptions options, Guid seed)
    {
        long revision = _doc.Revision;
        var plan = DxfImportPlanner.Plan(model, _doc.Entities.ToList(), options, seed) with { Revision = revision };
        return new DxfImportPreview(fileName, model, options, plan, revision) { Seed = seed };
    }

    /// <summary>Applique le plan : nombre d'entités graphiques (formes et textes) ajoutées.</summary>
    public int Apply(DxfImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var plan = preview.Plan;
        if (plan.IsRefused) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        if (_doc.InTransaction) throw new InvalidOperationException("transaction en cours : import impossible");
        if (plan.Revision != _doc.Revision || preview.DocumentRevision != _doc.Revision) throw new StalePlanException(plan.Added.Count);
        if (plan.Added.Count == 0) throw new InvalidOperationException("aucune entité à importer");
        using var tx = _doc.Begin(Text.Format("p15.l5c.tx.import", preview.FileName));
        foreach (var e in plan.Added) tx.Add(e);
        tx.Commit();
        return plan.ShapeCount + plan.TextCount;
    }
}
