using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;
using LammeCAD.Infrastructure.Import.Adapters;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne affichée du rapport de conversion.</summary>
public sealed record ReportRow(string Outcome, string Kind, string SourceId, string Message);

/// <summary>
/// Assistant d'import (spec 18 § 8) : fichier, format, options, aperçu, rapport, validation, création. La logique est dans <see cref="ImportAssistantService"/> ;
/// l'aperçu d'un nouveau projet est calculé hors du thread de l'interface (document privé), celui du projet courant sur le thread de l'interface.
/// </summary>
public sealed class ImportAssistantViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _vm;
    private readonly ImportAssistantService _svc;
    private CancellationTokenSource? _cts;
    private bool _disposed, _busy;
    private string _path = "", _status = "", _summary = "";
    private ImportTarget _target;
    private ExchangeKind _kind;
    private string? _profile;
    private IReadOnlyList<ReportRow> _rows = Array.Empty<ReportRow>();

    public ImportAssistantViewModel(MainViewModel vm)
    {
        _vm = vm;
        _svc = new ImportAssistantService(new IProjectAdapter[]
        {
            new SeePrjAdapter(), new DxfDwgAdapter(new DxfFileSource()), new SpreadsheetAdapter(new TabularFileReader()), new LammeCadNativeAdapter(), new XmlDataAdapter(),
            new SeeExpertProjectAdapter(),
        }, new SourceSnapshotFactory());
    }

    /// <summary>Le document affiché a été créé ou modifié (la fenêtre se ferme).</summary>
    public event Action? Created;

    public string FilePath => _path;
    public string FormatText => _svc.Probed is not { } p ? "" : string.Join(" ", new[] { p.Format, _svc.Report?.Version is { Length: > 0 } v ? v : p.Version ?? "" }.Where(s => s.Length > 0));

    /// <summary>Message de reconnaissance du fichier, suivi des procédures possibles.</summary>
    public string MessageText => _svc.Probed is not { } p ? Text.Get("exchange.w.hint")
        : string.Join(Environment.NewLine, new[] { Text.Get(p.MessageKey) }.Concat(p.Alternatives.Select(a => "• " + Text.Get("exchange.alt." + a))));

    public bool IsBusy { get => _busy; private set { if (SetProperty(ref _busy, value)) Notify(); } }
    public string StatusText { get => _status; private set => SetProperty(ref _status, value); }
    public string SummaryText { get => _summary; private set => SetProperty(ref _summary, value); }
    public IReadOnlyList<ReportRow> Rows { get => _rows; private set => SetProperty(ref _rows, value); }

    public bool IsTable => _svc.AdapterId == "spreadsheet";
    public bool CanChooseTarget => _svc.AdapterId is "spreadsheet" or "dxf" && !_busy;
    public bool CanPreview => _svc.Probed?.Status == ProbeStatus.Supported && !_busy;
    public bool CanValidate => _svc.Previewed != null && !_busy;
    public bool CanCreate => !_busy && _svc.CanCreate;
    public bool HasLosses => _svc.Report?.HasLosses == true;
    public bool HasReport => _svc.Report != null && !_busy;

    public bool Acknowledged
    {
        get => _svc.Acknowledged;
        set { _svc.Acknowledged = value; Notify(); }
    }

    public ImportTarget Target { get => _target; set { if (SetProperty(ref _target, value)) OptionChanged(); } }

    public ExchangeKind Kind
    {
        get => _kind;
        set
        {
            if (!SetProperty(ref _kind, value)) return;
            _profile = null;
            OnPropertyChanged(nameof(Profiles));
            OptionChanged();
        }
    }

    /// <summary>Profils de colonnes existants de la nature choisie.</summary>
    public IReadOnlyList<string> Profiles => _vm.MappingStore.List().Where(m => m.Kind == _kind).Select(m => m.Name).ToList();

    /// <summary>Nom du profil appliqué ; nul ou vide : aucun.</summary>
    public string? Profile { get => _profile; set { if (SetProperty(ref _profile, value)) OptionChanged(); } }

    /// <summary>Choisit un fichier et le reconnaît par son nom (aucune lecture).</summary>
    public void SelectFile(string path)
    {
        if (_busy || string.IsNullOrWhiteSpace(path)) return;
        _path = path.Trim();
        _svc.Select(_path);
        _svc.Probe();
        if (_svc.AdapterId is not ("spreadsheet" or "dxf")) _target = ImportTarget.NewProject;
        StatusText = "";
        ShowReport();
    }

    /// <summary>Un réglage change : l'aperçu et sa validation sont abandonnés.</summary>
    private void OptionChanged()
    {
        if (_busy || _path.Length == 0) return;
        _svc.Probe();
        StatusText = "";
        ShowReport();
    }

    public async Task PreviewAsync()
    {
        if (!CanPreview) return;
        using var cts = _cts = new CancellationTokenSource();
        IsBusy = true;
        StatusText = Text.Get("exchange.w.busy");
        try
        {
            var options = new AdapterOptions(_target, _vm.Doc, _vm.Catalog, Guid.NewGuid());
            if (IsTable)
            {
                options = options with { Table = new ImportOptions(_kind, CreateMissingStrips: _target == ImportTarget.NewProject) };
                if (!string.IsNullOrEmpty(_profile))
                {
                    var loaded = _vm.MappingStore.Load(_profile);
                    if (!loaded.IsOk) { StatusText = loaded.Error!; return; }
                    options = options with { Mapping = loaded.Value };
                }
            }
            else if (_svc.AdapterId == "dxf") options = options with { Dxf = new DxfImportOptions(null) };
            // le projet courant n'est lu que sur le thread de l'interface ; un nouveau projet est planifié sur un document privé
            var r = _target == ImportTarget.CurrentDocument ? _svc.Preview(options, cts.Token) : await Task.Run(() => _svc.Preview(options, cts.Token));
            StatusText = Text.Get(r.IsOk ? "exchange.w.previewed" : "exchange.w.refused");
        }
        catch (OperationCanceledException) { StatusText = Text.Get("exchange.w.cancelled"); }
        finally
        {
            _cts = null;
            IsBusy = false;
            if (_disposed) _svc.Dispose();
            else ShowReport();
        }
    }

    public void Cancel() => _cts?.Cancel();

    public bool Validate()
    {
        if (_busy) return false;
        var r = _svc.Validate();
        StatusText = r.IsOk ? Text.Get("exchange.w.validated") : r.Error!;
        Notify();
        return r.IsOk;
    }

    /// <summary>Crée le projet ou applique au projet courant ; confirmation existante si le projet courant est modifié et va être remplacé.</summary>
    public bool Create()
    {
        if (!CanCreate) return false;
        bool replaces = _svc.Previewed!.Target == ImportTarget.NewProject;
        // le projet courant a pu être remplacé depuis l'aperçu : un document qui n'est plus affiché n'est jamais modifié
        if (!replaces && !ReferenceEquals(_svc.Previewed.Document, _vm.Doc))
        {
            StatusText = Text.Get("exchange.step.stale");
            return false;
        }
        if (replaces && !_vm.ConfirmDiscard()) return false;
        var name = _svc.FileName;
        var r = _svc.Create(CancellationToken.None);
        if (!r.IsOk)
        {
            StatusText = r.Error!;
            Notify();
            return false;
        }
        if (replaces) _vm.ShowImportedProject(r.Value!.Document, name);
        else _vm.Log(Text.Format("exchange.applied", name));
        StatusText = Text.Get("exchange.w.done");
        _path = "";
        ShowReport();
        Created?.Invoke();
        return true;
    }

    /// <summary>Enregistre le rapport en CSV (formules neutralisées, écriture atomique).</summary>
    public bool SaveReport(string path)
    {
        if (_svc.Report is not { } report) return false;
        try
        {
            TableExport.WriteCsv(ReportSheet(report), path);
            StatusText = Text.Format("exchange.w.saved", path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusText = ex.Message;
            return false;
        }
    }

    internal static ExportSheet ReportSheet(ConversionReport r) =>
        new("rapport", new[] { Text.Get("exchange.col.outcome"), Text.Get("exchange.col.kind"), Text.Get("exchange.col.source"), Text.Get("exchange.col.message") },
            AllRows(r).Select(x => (IReadOnlyList<string>)new[] { x.Outcome, x.Kind, x.SourceId, x.Message }).ToList());

    /// <summary>Relations perdues, puis éléments du plus grave au plus ordinaire.</summary>
    private static IEnumerable<ReportRow> AllRows(ConversionReport r)
    {
        var lost = Text.Get("exchange.lost");
        var outcomes = Enum.GetValues<ItemOutcome>().ToDictionary(o => o, o => Text.Get("exchange.outcome." + o));
        return r.Lost.Select(l => new ReportRow(lost, l.Kind, l.SourceId, l.Message))
            .Concat(r.Items.OrderByDescending(i => i.Outcome).Select(i => new ReportRow(outcomes[i.Outcome], i.Kind, i.SourceId, i.Message)));
    }

    private void ShowReport()
    {
        var r = _svc.Report;
        Rows = r == null ? Array.Empty<ReportRow>() : AllRows(r).ToList();
        SummaryText = r == null ? "" : Text.Format("exchange.w.summary", r.SourceCount, r.Count(ItemOutcome.Imported), r.Count(ItemOutcome.Converted), r.Count(ItemOutcome.Missing),
            r.Count(ItemOutcome.Unrecognized), r.Count(ItemOutcome.Error), r.Lost.Count) + Content();
        Notify();
    }

    /// <summary>Aperçu du contenu créé : nombre d'entités par nature.</summary>
    private string Content() => _svc.Previewed is not { Content.Count: > 0 } p ? ""
        : Environment.NewLine + Text.Get("exchange.w.content") + " " + string.Join(", ", p.Content.GroupBy(e => e.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} × {g.Count()}"));

    private void Notify() => OnPropertyChanged(string.Empty);   // toutes les propriétés calculées

    public void Dispose()
    {
        _disposed = true;
        Cancel();
        if (!_busy) _svc.Dispose();   // sinon libéré à la fin de l'aperçu en cours
    }
}
