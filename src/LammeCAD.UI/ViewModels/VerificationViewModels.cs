using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Verification;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne du panneau « Vérification » : un constat, textes déjà formatés (français).</summary>
public sealed class FindingRow
{
    public FindingRow(Finding f, string subject, string folio)
    {
        Finding = f;
        Subject = subject;
        FolioText = folio;
    }

    public Finding Finding { get; }
    public string SeverityText => VerificationReport.Label(Finding.Severity);
    public string Module => Finding.Module;
    public string RuleId => Finding.RuleId;
    public string Subject { get; }
    public string FolioText { get; }
    public string Message => Finding.Message;
    public string Detail => Finding.Detail;
    public EntityId? Target => Finding.Subject;
}

/// <summary>
/// Panneau « Vérification » : constats triés (gravité décroissante, module), compteurs, filtre texte, bandeaux d'avertissement
/// obligatoires et indication « résultat périmé » dès que le document change.
/// </summary>
public sealed class VerificationPanelViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _summary = Text.Get("verificationvms.003");
    private string _banner = "";
    private string _skipped = "";
    private string _filter = "";
    private bool _stale = true;
    private IReadOnlyList<FindingRow> _all = Array.Empty<FindingRow>();

    public VerificationPanelViewModel(MainViewModel main) => _main = main;

    /// <summary>Constats affichés (après filtre texte).</summary>
    public ObservableCollection<FindingRow> Rows { get; } = new();

    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    /// <summary>Nombre de constats du dernier rapport, hors filtre texte (pastille de l'onglet).</summary>
    public int Total => _all.Count;

    /// <summary>Avertissements requis par les constats présents (calculs et implantation indicatifs), un par ligne.</summary>
    public string Banner { get => _banner; private set { if (SetProperty(ref _banner, value)) OnPropertyChanged(nameof(HasBanner)); } }
    public bool HasBanner => _banner.Length > 0;

    public string SkippedText { get => _skipped; private set => SetProperty(ref _skipped, value); }

    public string FilterText { get => _filter; set { if (SetProperty(ref _filter, value)) ApplyFilter(); } }

    /// <summary>Vrai dès que le document a changé depuis le dernier rapport.</summary>
    public bool IsStale { get => _stale; private set { if (SetProperty(ref _stale, value)) OnPropertyChanged(nameof(StaleText)); } }
    public string StaleText => IsStale ? Text.Get("verificationvms.004") : "";

    /// <summary>Reconstruit les lignes depuis le dernier rapport du service.</summary>
    public void Refresh()
    {
        var svc = _main.CheckSvc;
        var report = svc.LastReport;
        var ctx = svc.LastContext;
        if (report == null || ctx == null)
        {
            _all = Array.Empty<FindingRow>();
            Summary = Text.Get("verificationvms.003");
            Banner = "";
            SkippedText = "";
            IsStale = true;
            OnPropertyChanged(nameof(Total));
            ApplyFilter();
            return;
        }
        _all = report.Findings.Select(f => new FindingRow(f,
            f.Subject is { } s ? ctx.Describe(s) : "",
            f.FolioId is { } fid && ctx.FolioNumber(fid) is { } n ? Text.Format("mvm-commands.033", n) : "")).ToList();
        Summary = Text.Format("verificationvms.002", report.Count(Severity.Error), report.Count(Severity.Warning), report.Count(Severity.Info));
        Banner = string.Join("\n", report.Disclaimers);
        SkippedText = report.Skipped.Count == 0 ? ""
            : Text.Get("verificationvms.001") + string.Join(" ; ", report.Skipped.GroupBy(x => x.Reason).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key} ({string.Join(", ", g.Select(x => x.RuleId))})"));
        IsStale = svc.IsStale;
        OnPropertyChanged(nameof(Total));
        ApplyFilter();
    }

    /// <summary>Met à jour l'indication « périmé » sans recalculer (appelé quand le document change).</summary>
    public void MarkStaleIfChanged() => IsStale = _main.CheckSvc.IsStale;

    private void ApplyFilter()
    {
        Rows.Clear();
        var words = _filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var r in _all)
        {
            var hay = $"{r.SeverityText} {r.Module} {r.RuleId} {r.Subject} {r.Message} {r.Detail}";
            if (words.All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase))) Rows.Add(r);
        }
    }
}

/// <summary>Libellés français des choix de gravité de la fenêtre de réglages.</summary>
public static class RuleChoices
{
    public static string Default => Text.Get("x.rule.default");
    public static string Off => Text.Get("x.rule.off");
    public static string Info => Text.Get("x.rule.info");
    public static string Warning => Text.Get("x.rule.warning");
    public static string Error => Text.Get("x.rule.error");
    public static IReadOnlyList<string> All => new[] { Default, Off, Info, Warning, Error };

    public static string Of(RuleSetting s) => !s.Enabled ? Off : s.Severity switch
    {
        Severity.Info => Info, Severity.Warning => Warning, Severity.Error => Error, _ => Default,
    };

    public static RuleSetting Parse(string choice) =>
        choice == Off ? new RuleSetting(false, null)
        : choice == Info ? new RuleSetting(true, Severity.Info)
        : choice == Warning ? new RuleSetting(true, Severity.Warning)
        : choice == Error ? new RuleSetting(true, Severity.Error)
        : new RuleSetting(true, null);
}
