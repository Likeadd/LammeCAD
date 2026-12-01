using System.Globalization;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Tests.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>5 000 symboles (2 500 composants bobine + contact, 10 folios, 2 500 fils), catalogue de 20 000 articles. Médiane de 5 mesures &lt; 300 ms (Debug).</summary>
[Collection(P5PerformanceCollection.Name)]
public class ReportPerformanceTests(ITestOutputHelper output)
{
    private static (List<Entity> Es, InMemoryArticleCatalog Cat) Big()
    {
        var cat = new InMemoryArticleCatalog(Enumerable.Range(0, 20_000).Select(i => new Article
        {
            Reference = "ART-" + i.ToString(CultureInfo.InvariantCulture), Manufacturer = "Fabricant " + (i % 7).ToString(CultureInfo.InvariantCulture),
            Designation = "Article de test " + i.ToString(CultureInfo.InvariantCulture), Price = 1 + (i % 50), Obsolete = i % 97 == 0,
            Accessories = i % 5 == 0 ? ValueList.Of(new ArticleAccessory("ART-1")) : default,
        }));
        var es = new List<Entity>();
        int n = 0;
        for (int p = 1; p <= 10; p++)
        {
            var f = F(p);
            es.Add(f);
            for (int i = 0; i < 250; i++, n++)
            {
                double x = 20 + (i % 25 * 15), y = 30 + (i / 25 * 25);
                var c = new Component { Id = EntityId.New(), Tag = "K" + n.ToString(CultureInfo.InvariantCulture), ArticleRef = n % 50 == 0 ? "INCONNU-" + n : "ART-" + (n % 2100).ToString(CultureInfo.InvariantCulture) };
                es.AddRange(new Entity[] { c, S(f, Coil, x, y, component: c.Id), S(f, No, x + 5, y + 200, component: c.Id), W(f, x, y + 10, x, y + 20, n.ToString(CultureInfo.InvariantCulture)) });
            }
        }
        return (es, cat);
    }

    [Fact]
    public void Reports_navigation_and_bom_on_5000_symbols_under_300_ms()
    {
        var (es, cat) = Big();
        es.OfType<SymbolInstance>().Should().HaveCount(5000);
        var pots = Pots(es);
        long M(string name, Action a) => TerminalPerformanceTests.Median(output, name, a);

        Bom bom = null!;
        M("BomBuilder.Build", () => bom = BomBuilder.Build(es, Lib, cat)).Should().BeLessThan(300);
        bom.Lines.Sum(l => l.Quantity).Should().BeGreaterThan(2500);
        M("ReportEngine.Run(bom)", () => ReportEngine.Run(es, Lib, cat, pots, null, ReportTemplates.Bom)).Should().BeLessThan(300);
        M("ReportEngine.Run(components)", () => ReportEngine.Run(es, Lib, cat, pots, null, ReportTemplates.Components)).Should().BeLessThan(300);
        M("ReportEngine.Run(wires)", () => ReportEngine.Run(es, Lib, cat, pots, null, ReportTemplates.Wires)).Should().BeLessThan(300);
        M("BomComparer.Compare", () => BomComparer.Compare(bom, bom)).Should().BeLessThan(300);
        M("DataExplorer composants + recherche", () => DataExplorerModel.Build(es, Lib, cat, pots).View(ExplorerList.Components, search: "k12")).Should().BeLessThan(300);
        GoToResolver g = null!;
        M("GoToResolver (index)", () => g = new GoToResolver(es, Lib, pots)).Should().BeLessThan(300);
        M("GoToResolver.Resolve × 1000", () => { for (int i = 0; i < 1000; i++) g.Resolve("K" + i.ToString(CultureInfo.InvariantCulture)); }).Should().BeLessThan(300);
        M("ObsoleteArticleDetector", () => ObsoleteArticleDetector.Detect(es, cat)).Should().BeLessThan(300);
        M("ArticleSearch (20 000 articles)", () => cat.Search(new ArticleQuery("article test 1"))).Should().BeLessThan(300);
        var explorer = DataExplorerModel.Build(es, Lib, cat, pots);
        var someone = es.OfType<Component>().First().Id;
        explorer.Locate(someone);
        M("DataExplorer.Locate (vues en cache)", () => explorer.Locate(someone)).Should().BeLessThan(300);
        M("BulkEdit.Plan (2 500 lignes)", () => BulkEdit.Plan(es, es.OfType<Component>().Select(c => c.Id), "attr.x", "1", symbols: Lib)).Should().BeLessThan(300);
        // Rapport d'erreurs : enchaîne tous les contrôles du projet (potentiels fournis) ; mesuré, seuil large.
        M("ReportEngine.Run(errors)", () => ReportEngine.Run(es, Lib, cat, pots, null, ReportTemplates.Errors)).Should().BeLessThan(1000);
    }
}
