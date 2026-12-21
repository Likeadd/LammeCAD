using System.Windows.Threading;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Verification;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Assistant de cohérence (vérification en continu, corrections proposées) et grande base d'articles de référence (<c>.vref</c>) :
/// la base reste sur disque (index plein texte), seuls les articles adoptés entrent dans la base de travail.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Délai de calme après la dernière modification avant la vérification en arrière-plan.</summary>
    public static readonly TimeSpan LiveCheckDelay = TimeSpan.FromMilliseconds(1500);

    /// <summary>Nombre maximal de résultats proposés par une recherche dans la base de référence.</summary>
    public const int ReferenceSearchLimit = 50;

    private DispatcherTimer? _liveTimer;
    private bool _liveRunning, _livePending;
    private ReferenceCatalog? _reference;
    private bool _referenceTried;
    private string _coherenceStatus = "";

    public CoherenceAssistant Coherence { get; } = new();

    /// <summary>Texte de la barre d'état : erreurs et avertissements du dernier bilan en continu.</summary>
    public string CoherenceStatus { get => _coherenceStatus; private set => SetProperty(ref _coherenceStatus, value); }

    public bool LiveCheckEnabled => Settings.LiveCheckEnabled;

    /// <summary>Fichier de la base de référence (<c>%LOCALAPPDATA%\LammeCAD\reference.vref</c> par défaut).</summary>
    public string ReferencePath => Path.Combine(ArticleDataDirectory, "reference" + ReferenceCatalog.Extension);

    /// <summary>Base de référence ouverte à la première demande (nulle si absente ou illisible : la raison est journalisée une fois).</summary>
    public ReferenceCatalog? Reference
    {
        get
        {
            if (_reference != null || _referenceTried) return _reference;
            _referenceTried = true;
            if (!File.Exists(ReferencePath)) return null;
            try { _reference = ReferenceCatalog.Open(ReferencePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LammeCAD.Infrastructure.Persistence.ProjectCorruptedException)
            {
                Log(Text.Format("ref.open.error", ex.Message));
            }
            return _reference;
        }
    }

    private void RegisterCoherenceCommands()
    {
        const string C = "Catalogue d'articles";
        Reg("catalog.reference.build", "Construire la base de référence (BMEcat ou .vlib)…", C, "F-09", null, p => Guard(() => BuildReferenceInteractive(p as string)), sep: true);
        Reg("catalog.reference.search", "Chercher dans la base de référence…", C, "F-09", "Ctrl+Alt+F", p => Guard(() => SearchReference(p as string)), _ => Reference != null);
        Reg("catalog.reference.adopt", "Adopter les articles manquants depuis la référence", C, "F-09", null, p => Guard(() => AdoptFromReference(p as string)),
            _ => Reference != null && ArticleCatalog != null);
        const string V = VerificationCommands.Menu;
        Reg("check.live.toggle", "Vérification en continu (assistant de cohérence)", V, "F-15", null, _ => ToggleLiveCheck(), sep: true);
        Reg("check.fix", "Corriger le constat suivant (assistant)", V, "F-15", "Ctrl+Alt+K", p => Guard(() => FixNext(p as Finding)));
    }

    // ---------- vérification en continu ----------

    private void ScheduleLiveCheck()
    {
        if (!Settings.LiveCheckEnabled) return;
        if (!_opt.AutosaveTimer) return;   // pas de minuterie (tests) : RunLiveCheckNow est appelé explicitement
        _liveTimer ??= CreateLiveTimer();
        _liveTimer.Stop();
        _liveTimer.Start();
    }

    private DispatcherTimer CreateLiveTimer()
    {
        var t = new DispatcherTimer { Interval = LiveCheckDelay };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            await RunLiveCheckAsync();
        };
        return t;
    }

    /// <summary>Instantané pris ici (fil de l'interface), calcul en arrière-plan, rapport ignoré si le document a changé entre-temps.</summary>
    private async Task RunLiveCheckAsync()
    {
        if (_liveRunning) { _livePending = true; return; }
        _liveRunning = true;
        try
        {
            var svc = CheckSvc;
            var snap = svc.Snapshot();
            VerificationReport report;
            try { report = await Task.Run(() => VerificationService.Evaluate(snap)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log(Text.Format("coh.error", ex.Message)); return; }
            if (ReferenceEquals(svc, CheckSvc) && svc.Accept(snap, report)) ApplyLiveReport(report);
        }
        finally
        {
            _liveRunning = false;
            if (_livePending) { _livePending = false; ScheduleLiveCheck(); }
        }
    }

    /// <summary>Vérification en continu immédiate et synchrone (tests, scripts) ; retourne le bilan.</summary>
    public CoherenceDigest RunLiveCheckNow()
    {
        var snap = CheckSvc.Snapshot();
        var report = VerificationService.Evaluate(snap);
        CheckSvc.Accept(snap, report);
        return ApplyLiveReport(report);
    }

    private CoherenceDigest ApplyLiveReport(VerificationReport report)
    {
        CheckPanel.Refresh();
        ShowMarkers(IssueMarkers.From(Doc, report.Findings));
        var d = Coherence.Observe(report);
        CoherenceStatus = StatusOf(d);
        if (d.NewCount > 0)
        {
            foreach (var f in d.NewFindings) Log(Notice(f));
            if (d.NewCount > d.NewFindings.Count) Log(Text.Format("coh.more", d.NewCount - d.NewFindings.Count));
        }
        return d;
    }

    private static string StatusOf(CoherenceDigest d) =>
        d.Errors + d.Warnings == 0 ? Text.Get("coh.status.ok") : Text.Format("coh.status", d.Errors, d.Warnings);

    /// <summary>Notice du journal : constat, sujet, et commande de correction proposée (avec son raccourci) s'il y en a une.</summary>
    public string Notice(Finding f)
    {
        var subject = f.Subject is { } s && CheckSvc.LastContext is { } ctx ? ctx.Describe(s) : "";
        var text = Text.Format("coh.notice", VerificationReport.Label(f.Severity), subject.Length > 0 ? subject + " — " : "", f.Message);
        if (CoherenceAssistant.FixFor(f.RuleId) is { } cmd && Registry.Find(cmd) is { } def)
            text += " " + Text.Format("coh.fix", def.Title, Registry.ShortcutOf(def.Id) is { Length: > 0 } k ? " (" + k + ")" : "");
        return text;
    }

    /// <summary>Pastilles d'anomalies sur les folios (calque d'interaction) ; nul : aucune. Seuls les canevas sont repeints, l'image en cache est gardée.</summary>
    private void ShowMarkers(IssueMarkers? markers)
    {
        if (ReferenceEquals(Options.Markers, markers)) return;
        Options.Markers = markers;
        foreach (var f in Folios) f.RepaintOverlay();
    }

    private void ToggleLiveCheck()
    {
        Settings.LiveCheckEnabled = !Settings.LiveCheckEnabled;
        if (!Settings.LiveCheckEnabled) ShowMarkers(null);
        SaveSettings();
        OnPropertyChanged(nameof(LiveCheckEnabled));
        Log(Text.Get(Settings.LiveCheckEnabled ? "coh.on" : "coh.off"));
        if (Settings.LiveCheckEnabled) ScheduleLiveCheck();
        else { _liveTimer?.Stop(); CoherenceStatus = ""; }
    }

    /// <summary>
    /// Corrige le constat donné (ou le plus grave ayant une correction proposée) : sélectionne son sujet puis lance la commande de correction,
    /// qui reste une commande ordinaire (une étape d'annulation). Retourne l'identifiant de la commande lancée (nul : rien à corriger ou refus).
    /// </summary>
    public string? FixNext(Finding? preferred = null)
    {
        if (CheckSvc.IsStale) CheckSvc.Run();
        var f = CoherenceAssistant.NextFixable(CheckSvc.LastReport, preferred);
        if (f == null || CoherenceAssistant.FixFor(f.RuleId) is not { } cmd) { Log(Text.Get("coh.fix.none")); return null; }
        if (f.Subject is { } s && Doc.Get(s) != null) SelectLogical(s);
        object? arg = f.RuleId == "article.unknown-article" ? f.Detail.Trim() : null;
        if (!Registry.CanExecute(cmd, arg)) { Log(Text.Format("coh.fix.unavailable", f.Message)); return null; }
        Log(Text.Format("coh.fix.run", f.Message));
        Registry.Execute(cmd, arg);
        return cmd;
    }

    // ---------- base de référence ----------

    /// <summary>
    /// Construit (remplace) la base de référence depuis une base de travail <c>.vlib</c> ou un catalogue BMEcat (XML), en flux.
    /// Les articles invalides ou en double sont écartés et comptés ; la base de travail n'est pas touchée.
    /// </summary>
    public ReferenceBuildResult BuildReference(string source, IProgress<int>? progress = null)
    {
        IEnumerable<Article> articles = Path.GetExtension(source).Equals(".vlib", StringComparison.OrdinalIgnoreCase)
            ? SqliteArticleCatalog.Open(source).All
            : BmecatReader.Read(source, new BmecatOptions(SourceName: Path.GetFileName(source))).Articles;
        CloseReference();
        Directory.CreateDirectory(ArticleDataDirectory);
        var res = ReferenceCatalog.Build(ReferencePath, articles, progress);
        _referenceTried = false;
        return res;
    }

    private void CloseReference()
    {
        _reference?.Dispose();
        _reference = null;
        _referenceTried = false;
    }

    private async void BuildReferenceInteractive(string? source)
    {
        bool interactive = source == null;
        source ??= Ui.PickOpenFile(Text.Get("ref.pick.filter"), Text.Get("ref.pick.title"));
        if (source == null) return;
        Log(Text.Format("ref.build.start", Path.GetFileName(source)));
        try
        {
            var res = interactive ? await Task.Run(() => BuildReference(source)) : BuildReference(source);
            Log(Text.Format("ref.build.done", res.Written, res.Rejected, ReferencePath));
            foreach (var r in res.Reasons.Take(20)) Log("  " + r);
            MenusChanged?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                   or LammeCAD.Infrastructure.Persistence.ProjectCorruptedException)
        {
            Report(Text.Format("ref.build.error", ex.Message));
        }
    }

    /// <summary>Recherche plein texte dans la base de référence, choix d'un résultat, puis adoption dans la base de travail.</summary>
    private void SearchReference(string? text)
    {
        var refCat = Reference ?? throw new InvalidOperationException(Text.Get("ref.none"));
        text ??= Ui.PromptText(Text.Get("ref.search.title"), Text.Get("ref.search.label"));
        if (string.IsNullOrWhiteSpace(text)) return;
        var hits = refCat.Search(new ArticleQuery(text, Limit: ReferenceSearchLimit));
        Log(Text.Format("ref.search.count", hits.Count, text.Trim(), refCat.Count));
        if (hits.Count == 0) return;
        var labels = hits.Select(a => $"{a.Reference} — {a.Designation.Trim()}" + (a.Manufacturer.Trim().Length > 0 ? $" ({a.Manufacturer.Trim()})" : "")).ToList();
        string chosen = labels[0];
        var field = new FormField(Text.Get("ref.search.pick"), () => labels[0], v => chosen = v, labels);
        if (!Ui.EditForm(Text.Get("ref.search.title"), new[] { field }, () => null)) return;
        int i = labels.IndexOf(chosen);
        AdoptArticles(new[] { hits[i < 0 ? 0 : i] });
    }

    /// <summary>
    /// Adopte une référence donnée, sinon toutes les références signalées « absentes du catalogue » que la base de référence connaît.
    /// Retourne le nombre d'articles écrits dans la base de travail.
    /// </summary>
    public int AdoptFromReference(string? reference)
    {
        var refCat = Reference ?? throw new InvalidOperationException(Text.Get("ref.none"));
        IEnumerable<string> wanted = reference is { Length: > 0 } r ? new[] { r }
            : (CheckSvc.IsStale ? CheckSvc.Run() : CheckSvc.LastReport!).Findings.Where(f => f.RuleId == "article.unknown-article").Select(f => f.Detail.Trim());
        var found = wanted.Distinct(StringComparer.OrdinalIgnoreCase).Select(refCat.Find).OfType<Article>().ToList();
        if (found.Count == 0) { Log(Text.Get("ref.adopt.none")); return 0; }
        return AdoptArticles(found);
    }

    private int AdoptArticles(IReadOnlyList<Article> articles)
    {
        var cat = RequireCatalog();
        if (cat.IsReadOnly) { Report(cat.ReadOnlyReason ?? Text.Get("etim.readonly")); return 0; }
        foreach (var a in articles) cat.Upsert(a);
        ArticleCatalogChanged();
        Log(Text.Format("ref.adopt.done", articles.Count, string.Join(", ", articles.Take(5).Select(a => a.Reference))));
        ScheduleLiveCheck();
        return articles.Count;
    }
}
