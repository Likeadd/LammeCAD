using FluentAssertions;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Garde juridique : aucune base de données de fabricant n'est livrée (droit sui generis) ; l'utilisateur importe les catalogues officiels.</summary>
public class ShippedAssetsTests
{
    private static string[] Json(string folder)
    {
        var dir = Path.Combine(FictiveEquipment.RepoAssets(), folder);
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories) : [];
    }

    [Fact]
    public void No_manufacturer_catalogue_is_shipped()
    {
        Json("articles-catalogue").Should().BeEmpty("un catalogue fabricant ne se livre qu'avec l'accord écrit du fabricant (assets/articles-catalogue/README.md)");
        // base de départ livrée vide : ni références de fabricants, ni nomenclature dont l'origine n'est pas établie
        Json("articles-start").Select(Path.GetFileName).Should().Equal("base-vide.json");
        Json("articles-start").SelectMany(f => ArticleLibrary.ReadJsonFile(f).Articles).Should().BeEmpty();
        var project = File.ReadAllText(Path.Combine(FictiveEquipment.RepoAssets(), "..", "src", "LammeCAD.UI", "LammeCAD.UI.csproj"));
        project.Should().NotContain("articles-catalogue");
    }

    [Fact]
    public void The_demo_base_is_fictive()
    {
        var articles = Json("articles").Where(f => !f.EndsWith(".mapping.json", StringComparison.Ordinal)).SelectMany(f => ArticleLibrary.ReadJsonFile(f).Articles).ToList();
        articles.Should().NotBeEmpty().And.OnlyContain(a => a.Reference.StartsWith("DEMO-", StringComparison.OrdinalIgnoreCase));
    }
}
