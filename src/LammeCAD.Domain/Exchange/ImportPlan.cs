using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Exchange;

public enum ImportMode { CreateAndUpdate, CreateOnly, UpdateOnly }

public enum ImportPolicy { AllOrNothing, SkipInvalidRows }

/// <summary>Options d'import. <see cref="Seed"/> : graine des identifiants dérivés des créations (tirée une fois par aperçu, fixe dans les tests).
/// <see cref="ObsoleteMissingOfManufacturer"/> (articles seulement) : les articles du catalogue dont le fabricant figure dans le fichier mais dont la référence en est absente deviennent obsolètes (jamais supprimés).</summary>
public sealed record ImportOptions(ExchangeKind Kind, ImportMode Mode = ImportMode.CreateAndUpdate, ImportPolicy Policy = ImportPolicy.AllOrNothing,
    bool CreateMissingStrips = false, ValueMap ColumnOverrides = default, Guid Seed = default, bool ObsoleteMissingOfManufacturer = false);

public enum RowAction { Create, Update, Unchanged, Skipped, Rejected }

/// <summary>Changement d'un champ (<see cref="Field"/> = identifiant du champ : <c>tag</c>, <c>description</c>, <c>attr.nom</c>…). Valeurs canoniques.</summary>
public sealed record FieldChange(string Field, string Old, string New);

/// <summary>Ligne d'aperçu : une ligne de données du fichier ↔ exactement un <see cref="ImportRow"/>.</summary>
public sealed record ImportRow(int Line, RowAction Action, string Key, EntityId? Subject, ValueList<FieldChange> Changes);

/// <summary>Avant/après d'une entité modifiée.</summary>
public sealed record EntityChange(Entity Before, Entity After);

/// <summary>Nombres par action et par gravité.</summary>
public sealed record ImportSummary(int Created, int Updated, int Unchanged, int Skipped, int Rejected, int Errors, int Warnings, int Infos, int BlankLines);

/// <summary>
/// Plan d'import (aucune écriture). <see cref="Added"/> (parents avant enfants, triés par Id dans chaque rang), <see cref="Updated"/> et
/// <see cref="Removed"/> (âmes de câble en trop) sont appliqués par l'Application en <b>une</b> transaction ; <see cref="ArticleUpserts"/> /
/// <see cref="ArticleBefore"/> (parallèles ; nul = article nouveau) vont au catalogue.
/// </summary>
public sealed record ImportPlan(ExchangeKind Kind, ImportOptions Options, ValueList<ImportRow> Rows, ValueList<ImportMessage> Messages,
    ValueList<Entity> Added, ValueList<EntityChange> Updated, ValueList<Article> ArticleUpserts, ValueList<Article?> ArticleBefore)
{
    /// <summary>Âmes supprimées (diminution du nombre d'âmes d'un câble) : entités telles qu'elles étaient à l'aperçu.</summary>
    public ValueList<Entity> Removed { get; init; }

    public int BlankLines { get; init; }

    /// <summary>
    /// Aucune <see cref="ImportSeverity.Error"/> bloquante (<see cref="ImportPolicy.AllOrNothing"/> : aucune Error du tout ; sinon seules les Error de
    /// fichier — ligne 0 — bloquent) et au moins un changement.
    /// </summary>
    public bool CanApply =>
        (Added.Count + Updated.Count + Removed.Count + ArticleUpserts.Count) > 0
        && !Messages.Any(m => m.Severity == ImportSeverity.Error && (Options.Policy == ImportPolicy.AllOrNothing || m.Line == 0));

    /// <summary>Entités modifiées dont l'état courant diffère de l'aperçu, supprimées dont l'état a changé, ajoutées dont l'Id existe déjà.</summary>
    public ValueList<EntityId> Stale(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = new Dictionary<EntityId, Entity>();
        foreach (var e in entities) all[e.Id] = e;
        var stale = new List<EntityId>();
        foreach (var u in Updated)
            if (!(all.GetValueOrDefault(u.Before.Id) is { } cur && cur.Equals(u.Before))) stale.Add(u.Before.Id);
        foreach (var r in Removed)
            if (!(all.GetValueOrDefault(r.Id) is { } cur && cur.Equals(r))) stale.Add(r.Id);
        foreach (var a in Added)
            if (all.ContainsKey(a.Id)) stale.Add(a.Id);
        return stale.Distinct().OrderBy(i => i.Value).ToValueList();
    }

    public ImportSummary Summary => new(
        Rows.Count(r => r.Action == RowAction.Create), Rows.Count(r => r.Action == RowAction.Update), Rows.Count(r => r.Action == RowAction.Unchanged),
        Rows.Count(r => r.Action == RowAction.Skipped), Rows.Count(r => r.Action == RowAction.Rejected),
        Messages.Count(m => m.Severity == ImportSeverity.Error), Messages.Count(m => m.Severity == ImportSeverity.Warning),
        Messages.Count(m => m.Severity == ImportSeverity.Info), BlankLines);
}
