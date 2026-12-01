using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange.Neutral;

namespace LammeCAD.Application.Exchange.Adapters;

/// <summary>Résultat d'une création : nouveau document (à afficher par l'appelant) ou document courant modifié en une transaction.</summary>
public sealed record ImportOutcome(ImportTarget Target, ProjectDocument Document, ConversionReport Report);

/// <summary>
/// Assistant d'import (spec 18 § 8) : <see cref="Select"/> → <see cref="Probe"/> → <see cref="Preview"/> → <see cref="Validate"/> → <see cref="Create"/> ;
/// une étape est refusée si la précédente manque ou est périmée. Aucune lecture avant <see cref="Preview"/> ; aucune écriture avant <see cref="Create"/>.
/// Un échec ou une annulation laisse le document courant intact. Non thread-safe : une étape à la fois.
/// </summary>
public sealed class ImportAssistantService : IDisposable
{
    private readonly IReadOnlyList<IProjectAdapter> _adapters;
    private readonly ISourceSnapshotFactory _snapshots;
    private string? _path;
    private IProjectAdapter? _adapter;
    private SourceSnapshot? _snapshot;
    private AdapterPreview? _preview;
    private ProjectDocument? _candidate;

    public ImportAssistantService(IEnumerable<IProjectAdapter> adapters, ISourceSnapshotFactory snapshots)
    {
        _adapters = adapters.ToList();
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
    }

    public string FileName => _path == null ? "" : Path.GetFileName(_path);
    public ProbeResult? Probed { get; private set; }
    /// <summary>Identifiant de l'adaptateur retenu ; vide si le fichier n'est pas importable.</summary>
    public string AdapterId => _adapter?.Id ?? "";
    public AdapterPreview? Previewed => _preview;
    public ConversionReport? Report { get; private set; }
    public bool IsValidated => _candidate != null;

    /// <summary>L'utilisateur a pris connaissance des pertes de l'aperçu courant.</summary>
    public bool Acknowledged { get; set; }

    public bool CanCreate => IsValidated && Report is { HasErrors: false } r && (!r.HasLosses || Acknowledged);

    /// <summary>Choisit un fichier : le fichier n'est pas touché, tout aperçu précédent est abandonné.</summary>
    public void Select(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Reset();
        _path = path;
    }

    /// <summary>Reconnaît le fichier par son nom (aucune lecture).</summary>
    public ProbeResult Probe()
    {
        if (_path == null) return ProbeResult.Unknown;
        Forget();
        _adapter = null;
        var name = FileName;
        // flux alternatif (« projet.seeprj:x.dxf ») : le nom après « : » ne dit rien du fichier
        if (name.Contains(':')) return Probed = new ProbeResult(ProbeStatus.Refused, "", null, "exchange.probe.stream", default);
        ProbeResult? unknown = null;
        foreach (var a in _adapters)
        {
            var p = a.Probe(name);
            if (p.Status == ProbeStatus.Unknown)
            {
                if (unknown == null || p.MessageKey != ProbeResult.Unknown.MessageKey) unknown = p;
                continue;
            }
            if (p.Status == ProbeStatus.Supported) _adapter = a;
            return Probed = p;
        }
        return Probed = unknown ?? ProbeResult.Unknown;
    }

    /// <summary>Copie la source (première fois) et calcule l'aperçu. Annulation : <see cref="OperationCanceledException"/>, aucun aperçu conservé.</summary>
    public Result<AdapterPreview, ConversionReport> Preview(AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(options);
        Forget();
        if (_adapter == null || _path == null) return Refuse(Text.Get(Probed?.MessageKey ?? "exchange.step.probe"));
        cancel.ThrowIfCancellationRequested();
        if (_snapshot == null)
        {
            var taken = _snapshots.Take(_path, _adapter.MaxBytes, cancel);
            if (!taken.IsOk) return Refuse(taken.Error!);
            _snapshot = taken.Value;
        }
        if (options.Seed == Guid.Empty) options = options with { Seed = Guid.NewGuid() };
        if (options.Target == ImportTarget.NewProject) options = options with { Document = ProjectDocument.CreateNew(Path.GetFileNameWithoutExtension(FileName)) };
        var r = _adapter.Preview(_snapshot!, options, cancel);
        cancel.ThrowIfCancellationRequested();
        Report = r.IsOk ? r.Value!.Report : r.Error;
        _preview = r.IsOk ? r.Value : null;
        return r;

        Result<AdapterPreview, ConversionReport> Refuse(string message)
        {
            Report = ConversionReport.Refused(AdapterId, Probed?.Format ?? "", "", FileName, message);
            return Result<AdapterPreview, ConversionReport>.Fail(Report);
        }
    }

    /// <summary>Contrôle l'aperçu : aucune erreur, document cible inchangé, contenu valide selon les règles du document. N'écrit rien dans le document courant.</summary>
    public Result<bool, string> Validate()
    {
        _candidate = null;
        if (_preview == null) return Fail(Text.Get("exchange.step.preview"));
        if (_preview.Report.HasErrors) return Fail(Text.Get("exchange.step.errors"));
        if (_preview.Apply != null)
        {
            if (_preview.Document!.Revision != _preview.Revision) return Fail(Text.Get("exchange.step.stale"));
            _candidate = _preview.Document;
            return Result<bool, string>.Ok(true);
        }
        try
        {
            var fresh = new ProjectDocument();
            fresh.Load(_preview.Content);   // ProjectDocument.ValidateWhole avant toute affectation
            _candidate = fresh;
            return Result<bool, string>.Ok(true);
        }
        catch (InvalidDataException ex) { return Fail(ex.Message); }

        static Result<bool, string> Fail(string m) => Result<bool, string>.Fail(m);
    }

    /// <summary>
    /// Crée : source revérifiée (empreinte), puis nouveau document rendu à l'appelant, ou UNE transaction sur le document courant. Refus : rien n'est changé.
    /// </summary>
    public Result<ImportOutcome, string> Create(CancellationToken cancel)
    {
        if (_candidate == null || _preview == null || _snapshot == null) return Fail(Text.Get("exchange.step.validate"));
        if (!CanCreate) return Fail(Text.Get("exchange.step.losses"));
        cancel.ThrowIfCancellationRequested();
        if (!_snapshots.IsUnchanged(_snapshot)) return Fail(Text.Get("exchange.step.source"));
        if (_preview.Apply != null)
        {
            if (_candidate.Revision != _preview.Revision) return Fail(Text.Get("exchange.step.stale"));
            try { _preview.Apply(); }
            catch (StalePlanException) { return Fail(Text.Get("exchange.step.stale")); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException) { return Fail(ex.Message); }
        }
        var result = new ImportOutcome(_preview.Target, _candidate, _preview.Report);
        Reset();
        return Result<ImportOutcome, string>.Ok(result);

        static Result<ImportOutcome, string> Fail(string m) => Result<ImportOutcome, string>.Fail(m);
    }

    private void Forget()
    {
        _preview = null;
        _candidate = null;
        Report = null;
        Acknowledged = false;
    }

    private void Reset()
    {
        Forget();
        _adapter = null;
        _path = null;
        Probed = null;
        _snapshot?.Dispose();
        _snapshot = null;
    }

    /// <summary>Supprime la copie privée de la source.</summary>
    public void Dispose() => Reset();
}
