using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Potentials;

/// <summary>
/// Branche le moteur de potentiels sur le document : calcul complet au chargement, mise à jour incrémentale
/// (folios touchés) sur chaque <see cref="ProjectDocument.Changed"/> (ADR-0003/0004). Résultat immuable, recalculé jamais saisi.
/// </summary>
public sealed class PotentialService : IDisposable
{
    private readonly ProjectDocument _doc;
    private readonly PotentialEngine _engine;

    public PotentialService(ProjectDocument doc, ISymbolCatalog catalog, PotentialOptions? options = null)
    {
        _doc = doc;
        _engine = new PotentialEngine(catalog, options);
        Recompute();
        doc.Changed += OnChanged;
    }

    /// <summary>Dernier résultat (instantané immuable).</summary>
    public PotentialResult Result => _engine.Result;

    /// <summary>Levé après chaque recalcul ayant produit un nouveau résultat.</summary>
    public event EventHandler? Updated;

    public void Dispose() => _doc.Changed -= OnChanged;

    /// <summary>Calcul complet : à appeler après un changement de contenu du catalogue (le cache local en dépend).</summary>
    public void Recompute()
    {
        _engine.Compute(_doc.All<FolioEntity>());
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind == ChangeKind.Load) { Recompute(); return; }
        var touched = new HashSet<EntityId>();
        foreach (var c in e.Effective.Changes)
        {
            if (c.Before is FolioEntity b) touched.Add(b.FolioId);
            if (c.After is FolioEntity a) touched.Add(a.FolioId);
        }
        if (touched.Count == 0) return;
        _engine.Update(touched, _doc.EntitiesOf);
        Updated?.Invoke(this, EventArgs.Empty);
    }
}
