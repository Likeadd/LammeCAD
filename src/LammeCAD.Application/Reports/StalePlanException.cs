namespace LammeCAD.Application.Reports;

/// <summary>Plan (mise à jour d'articles, édition en masse) calculé sur un état antérieur du document : rien n'a été appliqué, il faut le recalculer.</summary>
public sealed class StalePlanException : InvalidOperationException
{
    public StalePlanException(int staleChanges)
        : base($"Le document a changé depuis le calcul du plan ({staleChanges} modification(s) ne correspondent plus) : recalculez le plan avant de l'appliquer.")
    {
        StaleChanges = staleChanges;
    }

    public int StaleChanges { get; }
}
