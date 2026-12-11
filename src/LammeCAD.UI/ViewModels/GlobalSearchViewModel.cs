using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne affichée d'un résultat ; l'indisponibilité est écrite, jamais portée par la couleur seule.</summary>
public sealed record SearchRow(SearchHit Hit)
{
    public bool Enabled => Hit.Enabled;
    public string Kind => Text.Get("search.kind." + Hit.Kind.ToString().ToLowerInvariant());
    public string Title => Hit.Title;
    public string Detail => Hit.Enabled ? Hit.Detail : $"{Hit.Detail} ({Text.Get("search.unavailable")})".Trim();
    public override string ToString() => $"{Kind} : {Title} {Detail}";
}

/// <summary>Cibles de la recherche globale.</summary>
public abstract record SearchTarget
{
    public sealed record Command(string Id) : SearchTarget;
    public sealed record Symbol(string Key) : SearchTarget;
    public sealed record Folio(EntityId Id) : SearchTarget;
    public sealed record Component(EntityId? SymbolId) : SearchTarget;
    public sealed record Check(EntityId? Subject) : SearchTarget;
}

/// <summary>Recherche globale Ctrl+K : instantané des sources à l'ouverture, requête à chaque frappe, activation par le registre et la navigation existante.</summary>
public sealed class GlobalSearchViewModel : ObservableObject
{
    private sealed class Source(Func<IEnumerable<SearchEntry>> entries) : ISearchSource
    {
        public IEnumerable<SearchEntry> Entries() => entries();
    }

    private readonly MainViewModel _main;
    private readonly GlobalSearchService _service;
    private IReadOnlyList<SearchRow> _results = Array.Empty<SearchRow>();
    private string _query = "";
    private int _selected = -1;

    public GlobalSearchViewModel(MainViewModel main)
    {
        _main = main;
        _service = new GlobalSearchService(new ISearchSource[]
        {
            new Source(Commands), new Source(Symbols), new Source(Folios), new Source(Components), new Source(Checks),
        });
        Run();
    }

    public string Query
    {
        get => _query;
        set { if (SetProperty(ref _query, value ?? "")) Run(); }
    }

    public IReadOnlyList<SearchRow> Results { get => _results; private set => SetProperty(ref _results, value); }

    public int SelectedIndex { get => _selected; set => SetProperty(ref _selected, value); }

    public void Move(int step)
    {
        if (Results.Count > 0) SelectedIndex = Math.Clamp(SelectedIndex + step, 0, Results.Count - 1);
    }

    /// <summary>Active le résultat sélectionné ; faux s'il n'y en a pas ou s'il est indisponible.</summary>
    public bool Activate()
    {
        if (SelectedIndex < 0 || SelectedIndex >= Results.Count || !Results[SelectedIndex].Enabled) return false;
        switch ((SearchTarget)Results[SelectedIndex].Hit.Target)
        {
            case SearchTarget.Command c: return _main.Registry.Execute(c.Id);
            case SearchTarget.Symbol s: return _main.Registry.Execute("symbol.insert", s.Key);
            case SearchTarget.Folio f:
                var folio = _main.Folios.FirstOrDefault(v => v.FolioId == f.Id);
                if (folio != null) _main.ActiveFolio = folio;
                return folio != null;
            case SearchTarget.Component c: return c.SymbolId is { } id && _main.NavigateTo(id);
            case SearchTarget.Check k:
                _main.ShowVerificationResults();
                if (k.Subject is { } subject) _main.GoToEntity(subject);
                return true;
            default: return false;
        }
    }

    private void Run()
    {
        Results = _service.Query(_query, GlobalSearchService.DefaultMax, CancellationToken.None).Select(h => new SearchRow(h)).ToList();
        SelectedIndex = Results.Count > 0 ? 0 : -1;
    }

    private IEnumerable<SearchEntry> Commands()
    {
        var reg = _main.Registry;
        foreach (var d in reg.All.Where(d => d.Id != "tools.search"))
        {
            var shortcut = LammeCAD.Application.Commands.ShortcutRules.Display(reg.ShortcutOf(d.Id));
            yield return new SearchEntry(d.IsTool ? SearchKind.Tool : SearchKind.Command, reg.Title(d.Id),
                reg.MenuTitle(d.Menu) + (shortcut == null ? "" : $"  [{shortcut}]"), new SearchTarget.Command(d.Id), reg.CanExecute(d.Id), d.Id);
        }
    }

    private IEnumerable<SearchEntry> Symbols() => _main.VisibleSymbols.All.Select(s =>
        new SearchEntry(SearchKind.Symbol, s.Name, s.Category, new SearchTarget.Symbol(s.Key), _main.ActiveFolio != null, s.Key));

    private IEnumerable<SearchEntry> Folios() => _main.Doc.Folios.Select(f =>
        new SearchEntry(SearchKind.Folio, $"{f.Number} - {f.Name}", f.Title, new SearchTarget.Folio(f.Id)));

    private IEnumerable<SearchEntry> Components()
    {
        var placed = _main.Doc.Entities.OfType<SymbolInstance>().Where(s => s.ComponentId != null).ToLookup(s => s.ComponentId!.Value);
        var numbers = _main.Doc.Folios.ToDictionary(f => f.Id, f => f.Number);
        foreach (var c in _main.Doc.Entities.OfType<LammeCAD.Domain.Entities.Component>())
        {
            if (c.Tag.Length == 0) continue;
            var first = placed[c.Id].OrderBy(s => numbers.GetValueOrDefault(s.FolioId)).FirstOrDefault();
            var name = first == null ? "" : _main.Catalog.Find(first.SymbolKey)?.Name ?? first.SymbolKey;
            var where = first != null && numbers.TryGetValue(first.FolioId, out var n) ? Text.Format("mvm-commands.033", n) : "";
            yield return new SearchEntry(SearchKind.Component, c.Tag, $"{name} {where}".Trim(), new SearchTarget.Component(first?.Id), first != null, c.ArticleRef ?? "");
        }
    }

    private IEnumerable<SearchEntry> Checks()
    {
        foreach (var r in _main.CheckSvc.AllRules())
            yield return new SearchEntry(SearchKind.Check, r.Title, r.Id, new SearchTarget.Check(null));
        if (_main.CheckSvc.LastReport is not { } report) yield break;
        foreach (var f in report.Findings)
            yield return new SearchEntry(SearchKind.Check, f.Message, f.RuleId, new SearchTarget.Check(f.Subject), Keywords: f.Detail);
    }
}
