using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Tagging;

/// <summary>
/// Maintient les renvois croisés et le modèle d'équipements du document : recalcul complet (ADR-0005) après chaque
/// <see cref="ProjectDocument.Changed"/> pertinent, avec anti-rebond. Le recalcul s'exécute toujours sur le contexte de synchronisation
/// capturé à la construction (le document n'est pas thread-safe) ; sans contexte ou avec un délai nul, il est synchrone.
/// </summary>
public sealed class CrossReferenceService : IDisposable
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly PotentialService? _potentials;
    private readonly TimeSpan _debounce;
    private readonly SynchronizationContext? _ctx;
    private Timer? _timer;
    private bool _dirty, _disposed;

    public CrossReferenceService(ProjectDocument doc, ISymbolCatalog catalog, PotentialService? potentials = null,
        TimeSpan? debounce = null, SynchronizationContext? context = null)
    {
        _doc = doc; _catalog = catalog; _potentials = potentials;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(150);
        _ctx = _debounce > TimeSpan.Zero ? context ?? SynchronizationContext.Current : null;
        _dirty = true;
        (Current, Devices) = Build();
        _dirty = false;
        doc.Changed += OnChanged;
    }

    /// <summary>Dernier résultat (instantané immuable) ; en retard d'au plus le délai d'anti-rebond sur le document.</summary>
    public CrossReferences Current { get; private set; }

    /// <summary>Équipements du même instantané (arbre des composants, navigation depuis les anomalies).</summary>
    public DeviceModel Devices { get; private set; }

    /// <summary>Vrai si le document a changé depuis le dernier calcul.</summary>
    public bool IsStale => _dirty;

    /// <summary>Levé après chaque recalcul.</summary>
    public event EventHandler? Updated;

    private (CrossReferences, DeviceModel) Build()
    {
        var list = _doc.Entities.ToList();
        return (CrossReferenceEngine.Build(list, _catalog, _potentials?.Result), DeviceModel.Build(list, _catalog));
    }

    public void Dispose()
    {
        _disposed = true;
        _doc.Changed -= OnChanged;
        _timer?.Dispose();
    }

    /// <summary>Recalcule maintenant si le document a changé.</summary>
    public void Flush()
    {
        if (!_dirty || _disposed) return;
        _dirty = false;
        (Current, Devices) = Build();
        Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Recalcul inconditionnel : à appeler après un changement de contenu du catalogue.</summary>
    public void Recompute() { _dirty = true; Flush(); }

    private void OnChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind != ChangeKind.Load && !e.Effective.Changes.Any(c => (c.After ?? c.Before) is Component or SymbolInstance or Wire or Folio or ProjectInfo)) return;
        Schedule(immediate: e.Kind == ChangeKind.Load);
    }

    private void Schedule(bool immediate)
    {
        _dirty = true;
        if (_ctx == null || immediate) { Flush(); return; }
        var ctx = _ctx;
        _timer ??= new Timer(t => ctx.Post(s => Flush(), null));
        _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
    }
}
