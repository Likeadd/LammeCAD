using FluentAssertions;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Intégration P6 côté Application : plans appliqués en UNE transaction, plans périmés refusés, index à jour de la révision.</summary>
public sealed class ReportsArticlesNavigationTests
{
    private readonly ProjectDocument _doc = ProjectDocument.CreateNew("P6");
    private readonly InMemorySymbolCatalog _symbols = new();
    private readonly InMemoryArticleCatalog _articles = new(new[]
    {
        new Article { Reference = "CT-09", Manufacturer = "Fabricant A", Designation = "Contacteur 9 A", Price = 25.40m, Unit = ArticleUnit.Piece },
        new Article { Reference = "MPCB-10", Obsolete = true, Replacement = "MPCB-10N", Price = 48m },
        new Article { Reference = "MPCB-10N", Price = 51m },
    });
    private readonly Component _k1 = new() { Id = EntityId.New(), Tag = "K1", FunctionCode = "K", ArticleRef = "ct-09" };
    private readonly Component _q1 = new() { Id = EntityId.New(), Tag = "Q1", FunctionCode = "Q", ArticleRef = "MPCB-10" };

    public ReportsArticlesNavigationTests()
    {
        using var tx = _doc.Begin("setup");
        tx.Add(_k1);
        tx.Add(_q1);
        tx.Commit();
    }

    private ArticleService Articles() => new(_doc, _symbols, () => _articles);
    private ReportService Reports() => new(_doc, _symbols, null, () => _articles);
    private NavigationService Nav() => new(_doc, _symbols, null, () => _articles);

    private List<Entity> State() => _doc.Entities.OrderBy(e => e.Id.Value).ToList();

    [Fact]
    public void Article_plan_is_one_undo_step_and_exact()
    {
        var svc = Articles();
        var before = State();
        var undoBefore = _doc.UndoHistory.Count;
        var plan = svc.PlanUpdate();
        plan.Changes.Should().HaveCount(2);   // k1 canonicalisé, q1 remplacé

        svc.Apply(plan).Should().Be(2);

        _doc.UndoHistory.Count.Should().Be(undoBefore + 1);
        _doc.Get<Component>(_q1.Id)!.ArticleRef.Should().Be("MPCB-10N");
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().Be("CT-09");
        svc.PlanUpdate().IsEmpty.Should().BeTrue();
        _doc.Undo();
        State().Should().Equal(before);
        _doc.Redo();
        _doc.Get<Component>(_q1.Id)!.ArticleRef.Should().Be("MPCB-10N");
    }

    [Fact]
    public void Stale_article_plan_is_refused_without_modification()
    {
        var svc = Articles();
        var plan = svc.PlanUpdate();
        using (var tx = _doc.Begin("edit")) { tx.Update(_q1 with { ArticleRef = "AUTRE" }); tx.Commit(); }
        var rev = _doc.Revision;
        var state = State();

        svc.IsStale(plan).Should().BeTrue();
        var act = () => svc.Apply(plan);

        act.Should().Throw<StalePlanException>().Which.Message.Should().Contain("recalculez");
        _doc.Revision.Should().Be(rev);
        State().Should().Equal(state);
    }

    [Fact]
    public void Bulk_edit_plan_is_one_undo_step_and_stale_plan_refused()
    {
        var nav = Nav();
        var before = State();
        var undoBefore = _doc.UndoHistory.Count;
        var plan = nav.PlanBulkEdit(new[] { _k1.Id, _q1.Id }, "article", "MPCB-10N");
        plan.Changes.Should().HaveCount(2);

        nav.Apply(plan).Should().Be(2);

        _doc.UndoHistory.Count.Should().Be(undoBefore + 1);
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().Be("MPCB-10N");
        _doc.Undo();
        State().Should().Equal(before);

        using (var tx = _doc.Begin("edit")) { tx.Update(_k1 with { ArticleRef = "ZZ" }); tx.Commit(); }
        var rev = _doc.Revision;
        var act = () => nav.Apply(plan);
        act.Should().Throw<StalePlanException>();
        _doc.Revision.Should().Be(rev);
        _doc.Get<Component>(_k1.Id)!.ArticleRef.Should().Be("ZZ");
    }

    [Fact]
    public void Report_folio_is_one_undo_step_and_idempotent()
    {
        var svc = Reports();
        var before = State();
        var undoBefore = _doc.UndoHistory.Count;

        var n = svc.GenerateFolios(ReportTemplates.Components);

        n.Should().BeGreaterThan(0);
        _doc.UndoHistory.Count.Should().Be(undoBefore + 1);
        _doc.Folios.Count().Should().BeGreaterThan(1);
        var after = State();
        var rev = _doc.Revision;

        svc.GenerateFolios(ReportTemplates.Components).Should().Be(0);   // déjà à jour
        _doc.Revision.Should().Be(rev);
        State().Should().Equal(after);

        _doc.Undo();
        State().Should().Equal(before);
        _doc.Redo();
        State().Should().Equal(after);
    }

    [Fact]
    public void Reports_bom_and_comparison_use_the_current_document()
    {
        var svc = Reports();
        var table = svc.Run(ReportTemplates.Components);
        table.Rows.Count.Should().Be(2);

        var bom = svc.BuildBom();
        bom.Lines.Should().Contain(l => l.Key == "CT-09" && l.Quantity == 1);
        bom.Currency.Should().Be("");

        svc.CompareTo(bom).IsEmpty.Should().BeTrue();
        using (var tx = _doc.Begin("add")) { tx.Add(new Component { Id = EntityId.New(), Tag = "K2", ArticleRef = "CT-09" }); tx.Commit(); }
        var diff = svc.CompareTo(bom);
        diff.Lines.Should().ContainSingle(l => l.Key == "CT-09" && l.NewQuantity == 2);
        diff.DeltaTotal.Should().Be(25.40m);
    }

    [Fact]
    public void Channel_linking_runs_on_the_document()
    {
        Articles().LinkChannels().Links.Should().BeEmpty();
    }

    [Fact]
    public void Navigation_indexes_follow_the_document_revision()
    {
        var nav = Nav();
        var r1 = nav.Resolver;
        nav.Resolver.Should().BeSameAs(r1);
        r1.Version.Should().Be(_doc.Revision);
        nav.Resolve("2").Should().BeEmpty();
        var e1 = nav.Explorer;
        nav.Explorer.Should().BeSameAs(e1);

        using (var tx = _doc.Begin("folio")) { tx.Add(new Folio { Id = EntityId.New(), Number = 2, Name = "F2" }); tx.Commit(); }

        nav.Resolver.Should().NotBeSameAs(r1);
        nav.Resolver.Version.Should().Be(_doc.Revision);
        nav.Resolve("2").Should().ContainSingle();
        nav.Explorer.Version.Should().Be(_doc.Revision);
        nav.Explorer.Should().NotBeSameAs(e1);

        // catalogue modifié : l'explorateur est reconstruit sur notification
        var e2 = nav.Explorer;
        nav.NotifyCatalogChanged();
        nav.Explorer.Should().NotBeSameAs(e2);
    }

    [Fact]
    public void Navigation_index_is_not_cached_during_a_transaction()
    {
        var nav = Nav();
        var cached = nav.Resolver;
        using (var tx = _doc.Begin("rollback"))
        {
            tx.Add(new Folio { Id = EntityId.New(), Number = 9, Name = "F9" });
            nav.Resolve("9").Should().ContainSingle();
            tx.Rollback();
        }
        nav.Resolve("9").Should().BeEmpty();
        nav.Resolver.Should().BeSameAs(cached);
    }

    [Fact]
    public void Navigation_refuses_access_from_another_thread()
    {
        var nav = Nav();
        _ = nav.Resolver;
        Exception? error = null;
        var t = new Thread(() => { try { _ = nav.Resolver; } catch (Exception ex) { error = ex; } });
        t.Start();
        t.Join();
        error.Should().BeOfType<InvalidOperationException>();
    }
}
