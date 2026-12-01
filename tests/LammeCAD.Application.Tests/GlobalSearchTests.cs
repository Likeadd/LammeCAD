using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Application.Navigation;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 18 § 4 (L7-c) : recherche globale pure et catalogue de navigation.</summary>
public sealed class GlobalSearchTests
{
    private sealed class Source(params SearchEntry[] entries) : ISearchSource
    {
        public IEnumerable<SearchEntry> Entries() => entries;
    }

    private static SearchEntry E(SearchKind kind, string title, string detail = "", bool enabled = true) => new(kind, title, detail, title, enabled);

    private static GlobalSearchService Service(params SearchEntry[] entries) => new(new ISearchSource[] { new Source(entries) });

    private static IReadOnlyList<string> Titles(GlobalSearchService s, string q, int max = 50) => s.Query(q, max, CancellationToken.None).Select(h => h.Title).ToList();

    [Fact]
    public void Case_and_diacritics_are_ignored_and_every_word_is_required()
    {
        var s = Service(E(SearchKind.Command, "Vérifier le projet"), E(SearchKind.Command, "Nouveau projet"), E(SearchKind.Folio, "1 - Éclairage"));
        Titles(s, "VERIF proj").Should().Equal("Vérifier le projet");
        Titles(s, "eclairage").Should().Equal("1 - Éclairage");
        Titles(s, "projet absent").Should().BeEmpty();
    }

    [Fact]
    public void Prefix_ranks_before_word_start_before_substring_and_title_before_detail()
    {
        var s = Service(E(SearchKind.Command, "Contacteur", "fil"), E(SearchKind.Command, "Profil"), E(SearchKind.Command, "Nouveau fil"), E(SearchKind.Command, "Fil"));
        Titles(s, "fil").Should().Equal("Fil", "Nouveau fil", "Profil", "Contacteur");
    }

    [Fact]
    public void Results_are_capped_at_twelve_per_kind_and_fifty_in_total()
    {
        var entries = Enum.GetValues<SearchKind>().SelectMany(k => Enumerable.Range(0, 30).Select(i => E(k, $"item {k} {i}"))).ToArray();
        var hits = Service(entries).Query("item", 50, CancellationToken.None);
        hits.Should().HaveCount(50);
        hits.GroupBy(h => h.Kind).Should().OnlyContain(g => g.Count() <= 12);
        Service(entries).Query("item", 5, CancellationToken.None).Should().HaveCount(5);
    }

    [Theory]
    [InlineData(">", SearchKind.Command, SearchKind.Tool)]
    [InlineData("#", SearchKind.Folio, SearchKind.Folio)]
    [InlineData("@", SearchKind.Component, SearchKind.Component)]
    [InlineData(":", SearchKind.Symbol, SearchKind.Symbol)]
    public void Prefix_characters_restrict_the_kinds(string prefix, SearchKind a, SearchKind b)
    {
        var s = Service(Enum.GetValues<SearchKind>().Select(k => E(k, "item " + k)).ToArray());
        var kinds = s.Query(prefix + " item", 50, CancellationToken.None).Select(h => h.Kind).ToHashSet();
        kinds.Should().BeEquivalentTo(new HashSet<SearchKind> { a, b });
    }

    [Fact]
    public void An_unavailable_entry_stays_visible_and_disabled_after_available_ones_of_equal_score()
    {
        var hits = Service(E(SearchKind.Command, "Annuler A", enabled: false), E(SearchKind.Command, "Annuler B")).Query("annuler", 50, CancellationToken.None);
        hits.Select(h => (h.Title, h.Enabled)).Should().Equal(("Annuler B", true), ("Annuler A", false));
    }

    [Fact]
    public void An_empty_query_lists_entries_within_the_caps_and_cancellation_throws()
    {
        var s = Service(Enumerable.Range(0, 100).Select(i => E(SearchKind.Command, "c" + i)).ToArray());
        s.Query("", 50, CancellationToken.None).Should().HaveCount(12);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        FluentActions.Invoking(() => s.Query("c", 50, cts.Token)).Should().Throw<OperationCanceledException>();
    }

    [Fact]
    [Trait("Category", "Perf")]
    public void Search_over_ten_thousand_components_a_thousand_folios_and_seven_hundred_symbols_answers_within_50_ms()
    {
        var s = new GlobalSearchService(new ISearchSource[]
        {
            new Source(Enumerable.Range(0, 10_000).Select(i => E(SearchKind.Component, $"KM{i}", $"Contacteur de puissance — folio {i % 1000}")).ToArray()),
            new Source(Enumerable.Range(0, 1_000).Select(i => E(SearchKind.Folio, $"{i} - Départ moteur n° {i}")).ToArray()),
            new Source(Enumerable.Range(0, 700).Select(i => E(SearchKind.Symbol, $"Symbole électrique {i}", $"iec.sym.{i} · Protection")).ToArray()),
        });
        s.Query("moteur", 50, CancellationToken.None).Should().NotBeEmpty();   // échauffement (JIT)
        var times = new List<double>();
        foreach (var q in new[] { "km99", "depart moteur", "symbole protec", "contacteur folio 12", "zzz" })
        {
            var sw = Stopwatch.StartNew();
            s.Query(q, 50, CancellationToken.None);
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Order().ElementAt(2).Should().BeLessThan(50, "médiane de 5 : " + string.Join(", ", times.Select(t => t.ToString("0.0"))));
    }

    [Fact]
    public void Navigation_has_nine_domains_and_every_menu_lands_in_exactly_one()
    {
        NavigationCatalog.Domains.Select(d => d.Id).Should().Equal("project", "schematic", "components", "terminals", "wires", "plc", "layout", "reports", "verification");
        NavigationCatalog.Domains.SelectMany(d => d.Menus).Should().OnlyHaveUniqueItems();
        NavigationCatalog.DomainOf("Tableaux et circuits").Id.Should().Be("schematic");
        NavigationCatalog.DomainOf("Catalogue d'articles").Id.Should().Be("components");
        NavigationCatalog.DomainOf("Révisions").Id.Should().Be("project");
        NavigationCatalog.DomainOf("Menu d'une extension").Id.Should().Be("project", "tout menu non listé");
        NavigationCatalog.Find("inconnu").Should().BeNull();
    }

    [Fact]
    public void Domain_commands_follow_the_menu_order_of_the_domain_then_registration_order()
    {
        var commands = new (string Id, string Menu)[] { ("power.a", "Tableaux et circuits"), ("draw.wire", "Insertion"), ("file.new", "Fichier"), ("x.y", "Menu inconnu"), ("draw.line", "Insertion") };
        NavigationCatalog.CommandsOf(NavigationCatalog.Find("schematic")!, commands).Should().Equal("draw.wire", "draw.line", "power.a");
        NavigationCatalog.CommandsOf(NavigationCatalog.Find("project")!, commands).Should().Equal("file.new", "x.y");
    }
}
