using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;

namespace LammeCAD.Domain.Tests.Articles;

/// <summary>P22 : fusion de catalogues importés, table ETIM, articles associés, caractéristiques libres des tableurs. Données FICTIVES (références « TEST-… »).</summary>
public class CatalogImportMergeTests
{
    private static Article A(string r, string design = "d", string man = "TEST-FAB", string fam = "") => new() { Reference = r, Designation = design, Manufacturer = man, Family = fam };
    private static ValueMap Map(params (string K, string V)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.K, x.V)));

    [Fact]
    public void AddOnly_adds_new_and_ignores_existing_with_a_reason()
    {
        var cat = new InMemoryArticleCatalog([A("TEST-1", "ancienne")]);
        var plan = CatalogMerge.Plan([A("TEST-1", "nouvelle"), A("TEST-2")], cat, CatalogMergeMode.AddOnly);
        plan.Added.Should().Be(1);
        plan.Ignored.Should().Be(1);
        plan.Lines.Single(l => l.Outcome == MergeOutcome.Ignored).Reason.Should().Contain("existe déjà");
        plan.Upserts.Select(a => a.Reference).Should().Equal("TEST-2");
        plan.Before.Should().Equal(new Article?[] { null });
    }

    [Fact]
    public void Update_merges_and_keeps_local_data_the_file_does_not_give()
    {
        var local = A("TEST-1", "ancienne", fam: "Contacteur") with
        {
            Price = 12m, SymbolKeys = ValueList.Of("iec.k"), Characteristics = Map(("Local", "1"), ("Tension", "24 V")),
        };
        var file = A("TEST-1", "nouvelle", fam: "") with { Characteristics = Map(("tension", "48 V"), ("Autre", "x")) };
        var plan = CatalogMerge.Plan([file], new InMemoryArticleCatalog([local]), CatalogMergeMode.Update);
        plan.Updated.Should().Be(1);
        var m = plan.Upserts.Single();
        m.Designation.Should().Be("nouvelle");
        m.Family.Should().Be("Contacteur");
        m.Price.Should().Be(12m);
        m.SymbolKeys.Should().Equal("iec.k");
        m.Characteristics.Should().HaveCount(3);
        m.Characteristics["Tension"].Should().Be("48 V");
        m.Characteristics["Local"].Should().Be("1");
        ArticleValidator.Error(m).Should().BeNull();
    }

    [Fact]
    public void Update_without_difference_is_unchanged()
    {
        var a = A("TEST-1", "d", fam: "F");
        var plan = CatalogMerge.Plan([a with { Designation = "" }], new InMemoryArticleCatalog([a]), CatalogMergeMode.Update);
        plan.Unchanged.Should().Be(1);
        plan.HasWork.Should().BeFalse();
    }

    [Fact]
    public void Replace_overwrites_the_whole_existing_article()
    {
        var local = A("TEST-1", "ancienne") with { Price = 9m, SymbolKeys = ValueList.Of("iec.k") };
        var plan = CatalogMerge.Plan([A("test-1", "nouvelle")], new InMemoryArticleCatalog([local]), CatalogMergeMode.Replace);
        plan.Lines.Single().Outcome.Should().Be(MergeOutcome.Replaced);
        var r = plan.Upserts.Single();
        r.Reference.Should().Be("TEST-1");
        r.Price.Should().BeNull();
        r.SymbolKeys.Count.Should().Be(0);
        plan.Before.Single().Should().Be(local);
    }

    [Fact]
    public void Duplicates_in_the_batch_and_invalid_articles_are_ignored_with_reasons_and_rejected_lines_are_kept()
    {
        var plan = CatalogMerge.Plan([A("TEST-1"), A("test-1"), A("BAD*REF")], new InMemoryArticleCatalog(), CatalogMergeMode.Update,
            [new MergeLine("", MergeOutcome.Ignored, "ligne 4 : référence absente")]);
        plan.Added.Should().Be(1);
        plan.Ignored.Should().Be(3);
        plan.Lines.Where(l => l.Outcome == MergeOutcome.Ignored).Should().OnlyContain(l => l.Reason.Length > 0);
        plan.Lines.Should().Contain(l => l.Reason.Contains("doublon dans le fichier"));
    }

    [Fact]
    public void Upserts_are_sorted_by_key_and_parallel_to_before()
    {
        var cat = new InMemoryArticleCatalog([A("TEST-B", "x")]);
        var plan = CatalogMerge.Plan([A("TEST-C"), A("TEST-B", "y"), A("TEST-A")], cat, CatalogMergeMode.Update);
        plan.Upserts.Select(a => a.Reference).Should().Equal("TEST-A", "TEST-B", "TEST-C");
        plan.Before.Select(b => b?.Reference).Should().Equal(null, "TEST-B", null);
    }

    // ------------------------------------------------------------------ ETIM

    [Fact]
    public void EtimMapping_parses_and_resolves_classes()
    {
        var m = EtimMapping.Parse("""{"format":"lammecad-etim-mapping/1","status":"À VALIDER","source":"TEST","classes":{"EC999991":"Famille test"}}""");
        m.Status.Should().Be("À VALIDER");
        m.FamilyOf("EC999991").Should().Be("Famille test");
        m.FamilyOf("ec999991").Should().Be("Famille test");
        m.FamilyOf("ETIM-9/EC999991").Should().Be("Famille test");
        m.FamilyOf("EC000000").Should().BeNull();
        m.FamilyOf(null).Should().BeNull();
    }

    [Theory]
    [InlineData("""{"format":"x","status":"s","classes":{}}""")]
    [InlineData("""{"format":"lammecad-etim-mapping/1","classes":{}}""")]
    [InlineData("""{"format":"lammecad-etim-mapping/1","status":"s","classes":{"EC12":"F"}}""")]
    [InlineData("""{"format":"lammecad-etim-mapping/1","status":"s","classes":{"EC000001":""}}""")]
    [InlineData("""{"format":"lammecad-etim-mapping/1","status":"s","classes":{"EC000001":"A","EC000001":"B"}}""")]
    [InlineData("""{"format":"lammecad-etim-mapping/1","status":"s","classes":{"EC000001":1}}""")]
    [InlineData("[]")]
    [InlineData("{")]
    public void EtimMapping_rejects_hostile_input_with_JsonException(string json) =>
        new Action(() => EtimMapping.Parse(json)).Should().Throw<JsonException>();

    // ------------------------------------------------------------------ associés

    [Fact]
    public void Associated_is_validated_like_accessories()
    {
        ArticleValidator.Error(A("TEST-1") with { Associated = ValueList.Of(new ArticleAccessory("TEST-2", 2)) }).Should().BeNull();
        ArticleValidator.Error(A("TEST-1") with { Associated = ValueList.Of(new ArticleAccessory("test-1")) }).Should().Contain("propre article associé");
        ArticleValidator.Error(A("TEST-1") with { Associated = ValueList.Of(new ArticleAccessory("A*B")) }).Should().NotBeNull();
        ArticleValidator.Error(A("TEST-1") with { Associated = ValueList.Of(new ArticleAccessory("TEST-2", 0)) }).Should().NotBeNull();
    }

    [Fact]
    public void Associated_roundtrips_through_the_article_json()
    {
        var f = new ArticleFile { Articles = ValueList.Of(A("TEST-1") with { Associated = ValueList.Of(new ArticleAccessory("TEST-2", 2)) }, A("TEST-2")) };
        ArticleJson.Parse(ArticleJson.Write(f)).Articles[0].Associated.Should().Equal(new ArticleAccessory("TEST-2", 2));
    }

    [Fact]
    public void Suggest_excludes_assigned_and_auto_counted_accessories_and_accumulates()
    {
        var cat = new InMemoryArticleCatalog(
        [
            A("TEST-K") with { Associated = ValueList.Of(new ArticleAccessory("TEST-AUX", 1), new ArticleAccessory("TEST-ACC"), new ArticleAccessory("TEST-K2")), Accessories = ValueList.Of(new ArticleAccessory("TEST-ACC")) },
            A("TEST-K3") with { Associated = ValueList.Of(new ArticleAccessory("TEST-AUX", 2)) },
            A("TEST-AUX", "bloc auxiliaire"),
        ]);
        var s = ArticleAssociates.Suggest([new ArticleRefEntry("TEST-K", 2), new ArticleRefEntry("test-k3", 1), new ArticleRefEntry("TEST-K2", 1)], cat);
        s.Select(x => x.Reference).Should().Equal("TEST-AUX");
        s[0].Item.Quantity.Should().Be(4);          // 2×1 + 1×2
        s[0].Article!.Designation.Should().Be("bloc auxiliaire");
        s[0].ForReference.Should().Be("TEST-K");
        ArticleAssociates.Suggest([new ArticleRefEntry("INCONNU", 1)], cat).Should().BeEmpty();
    }

    [Fact]
    public void AppendTo_keeps_existing_entries_and_skips_present_ones()
    {
        var sugg = new[]
        {
            new AssociateSuggestion("TEST-K", new ArticleAccessory("TEST-AUX", 2), null),
            new AssociateSuggestion("TEST-K", new ArticleAccessory("test-k", 1), null),
        };
        ArticleAssociates.AppendTo("3*TEST-K", sugg).Should().Be("3*TEST-K; 2*TEST-AUX");
        ArticleAssociates.AppendTo(null, sugg.Take(1)).Should().Be("2*TEST-AUX");
    }

    // ------------------------------------------------------------------ tableur : caractéristiques libres et associés

    [Fact]
    public void Table_import_turns_attribute_columns_into_free_characteristics_and_reads_associates()
    {
        string[] head = ["Référence", "Désignation", "Attribut:Tension", "Articles associés"];
        var t = Tab(head, ["TEST-1", "d", "24 V", "2*TEST-AUX; TEST-X"]);
        var p = ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles), new InMemoryArticleCatalog());
        p.CanApply.Should().BeTrue(string.Join("; ", p.Messages.Select(m => m.Text)));
        var a = p.ArticleUpserts.Single();
        a.Characteristics["Tension"].Should().Be("24 V");
        a.Associated.Select(x => (x.Reference, x.Quantity)).Should().Equal(("TEST-AUX", 2m), ("TEST-X", 1m));
    }

    [Fact]
    public void Table_import_updates_an_existing_characteristic_case_insensitively_and_reports_unchanged_when_equal()
    {
        var existing = A("TEST-1") with { Characteristics = Map(("Tension", "24 V")) };
        string[] head = ["Référence", "Attribut:tension"];
        var same = ImportPlanner.PlanArticles(Tab(head, ["TEST-1", "24 V"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog([existing]));
        same.Rows.Single().Action.Should().Be(RowAction.Unchanged);
        var diff = ImportPlanner.PlanArticles(Tab(head, ["TEST-1", "48 V"]), Opt(ExchangeKind.Articles), new InMemoryArticleCatalog([existing]));
        diff.Rows.Single().Action.Should().Be(RowAction.Update);
        diff.ArticleUpserts.Single().Characteristics.Should().ContainSingle().Which.Value.Should().Be("48 V");
    }
}
