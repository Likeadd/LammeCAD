using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class ArticleUpsertTests
{
    private static SqliteArticleCatalog Open(TempDir dir, params Article[] articles) =>
        SqliteArticleCatalog.Create(dir.File("c.vlib"), "EUR", articles);

    [Fact]
    public void Upsert_many_writes_one_transaction_a_backup_and_updates_memory_and_file()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A", Designation = "a" });
        var a = cat.Find("A")!;
        cat.UpsertMany(new[] { a with { Designation = "a2" }, new Article { Reference = "B" } }, new Article?[] { a, null });
        cat.Find("A")!.Designation.Should().Be("a2");
        cat.Find("B").Should().NotBeNull();
        cat.Find("B")!.Updated.Should().NotBeNull();
        var reopened = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        reopened.Count.Should().Be(2);
        reopened.Find("A")!.Designation.Should().Be("a2");
        File.Exists(dir.File("c.vlib.bak")).Should().BeTrue();
        SqliteArticleCatalog.Open(dir.File("c.vlib.bak")).Count.Should().Be(1, "la sauvegarde est l'état d'avant l'import");
        SqliteArticleCatalog.Open(dir.File("c.vlib.bak")).Find("A")!.Designation.Should().Be("a");
        Directory.GetFiles(dir.Path).Select(Path.GetFileName).Should().BeEquivalentTo("c.vlib", "c.vlib.bak");
    }

    [Fact]
    public void Only_one_backup_is_kept_the_last_one()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A" });
        cat.UpsertMany(new[] { new Article { Reference = "B" } }, new Article?[] { null });
        cat.UpsertMany(new[] { new Article { Reference = "C" } }, new Article?[] { null });
        SqliteArticleCatalog.Open(dir.File("c.vlib.bak")).Count.Should().Be(2);
    }

    [Fact]
    public void Stale_expectation_against_the_file_writes_nothing_and_throws()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A", Designation = "a" });
        var other = SqliteArticleCatalog.Open(dir.File("c.vlib"));          // un autre processus
        other.Upsert(other.Find("A")! with { Designation = "autre" });
        var a = cat.Find("A")!;
        FluentActions.Invoking(() => cat.UpsertMany(new[] { a with { Designation = "moi" }, new Article { Reference = "Z" } }, new Article?[] { a, null }))
            .Should().Throw<StaleCatalogException>().Which.Reference.Should().Be("A");
        var check = SqliteArticleCatalog.Open(dir.File("c.vlib"));
        check.Find("A")!.Designation.Should().Be("autre");
        check.Find("Z").Should().BeNull("transaction annulée : aucun article écrit");
        check.Count.Should().Be(1);
    }

    [Fact]
    public void Expecting_a_new_article_that_now_exists_is_stale()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A" });
        FluentActions.Invoking(() => cat.UpsertMany(new[] { new Article { Reference = "A", Designation = "x" } }, new Article?[] { null })).Should().Throw<StaleCatalogException>();
    }

    [Fact]
    public void Read_only_catalog_is_refused_explicitly()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A" });
        File.SetAttributes(dir.File("c.vlib"), FileAttributes.ReadOnly);
        try
        {
            cat.IsReadOnly.Should().BeTrue();
            FluentActions.Invoking(() => cat.UpsertMany(new[] { new Article { Reference = "B" } }, new Article?[] { null })).Should().Throw<InvalidOperationException>().WithMessage("*lecture seule*");
        }
        finally { File.SetAttributes(dir.File("c.vlib"), FileAttributes.Normal); }
    }

    [Fact]
    public void Invalid_or_duplicate_articles_and_mismatched_arrays_are_refused_before_any_write()
    {
        using var dir = new TempDir();
        var cat = Open(dir, new Article { Reference = "A" });
        FluentActions.Invoking(() => cat.UpsertMany(new[] { new Article { Reference = "a;b" } }, new Article?[] { null })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => cat.UpsertMany(new[] { new Article { Reference = "B" }, new Article { Reference = "b" } }, new Article?[] { null, null })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => cat.UpsertMany(new[] { new Article { Reference = "B" } }, new Article?[] { })).Should().Throw<ArgumentException>();
        File.Exists(dir.File("c.vlib.bak")).Should().BeFalse("rien n'a été tenté : pas de sauvegarde");
        cat.Count.Should().Be(1);
    }
}
