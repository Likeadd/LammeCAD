using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Variants;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Application.Tests;

public class ProjectVariantsTests
{
    private static (ProjectDocument Doc, VariantService Svc, Component Motor, SymbolInstance Symbol, LayoutItem? Item) Setup()
    {
        var doc = ProjectDocument.CreateNew("P");
        var c = new Component { Id = EntityId.New(), Tag = "M1", ArticleRef = "BASE" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = doc.Folios.First().Id, SymbolKey = "x", Position = new Point2(10, 10), ComponentId = c.Id };
        using (var tx = doc.Begin("init")) { tx.Add(c); tx.Add(s); tx.Commit(); }
        return (doc, new VariantService(doc), c, s, null);
    }

    [Fact]
    public void An_element_is_everywhere_until_it_is_assigned_and_undo_restores_it()
    {
        var (doc, svc, c, s, _) = Setup();
        var a = svc.Create("4 kW");
        var b = svc.Create("7,5 kW");
        VariantProjection.Build(doc, b.Id).Contains(s.Id).Should().BeTrue();
        svc.Assign(new[] { s.Id }, new[] { a.Id });
        VariantProjection.Build(doc, a.Id).Contains(s.Id).Should().BeTrue();
        var view = VariantProjection.Build(doc, b.Id);
        view.Contains(s.Id).Should().BeFalse();
        view.Contains(c.Id).Should().BeFalse("un équipement sans symbole n'est pas dans la variante");
        doc.Contains(s.Id).Should().BeTrue("le projet n'est pas modifié");
        doc.Undo();
        VariantProjection.Build(doc, b.Id).Contains(s.Id).Should().BeTrue();
    }

    [Fact]
    public void A_folio_takes_its_content_with_it_and_articles_differ_by_variant()
    {
        var (doc, svc, c, s, _) = Setup();
        var a = svc.Create("A");
        svc.SetArticle(a.Id, c.Id, "GV2");
        var copy = svc.Create("Copie", a.Id);
        var other = svc.Create("B");
        VariantProjection.Build(doc, copy.Id).Get<Component>(c.Id)!.ArticleRef.Should().Be("GV2");
        VariantProjection.Build(doc, other.Id).Get<Component>(c.Id)!.ArticleRef.Should().Be("BASE");
        svc.Assign(new[] { doc.Folios.First().Id }, new[] { a.Id });
        VariantProjection.Build(doc, other.Id).Contains(s.Id).Should().BeFalse();
        VariantProjection.Build(doc, other.Id).Folios.Should().BeEmpty();
    }

    [Fact]
    public void Names_are_unique_deleting_keeps_elements_and_damaged_settings_are_ignored()
    {
        var (doc, svc, _, s, _) = Setup();
        var a = svc.Create("A");
        svc.Invoking(x => x.Create(" a ")).Should().Throw<ArgumentException>();
        svc.Activate(a.Id);
        svc.Table.Active.Should().Be(a);
        svc.Assign(new[] { s.Id }, new[] { a.Id });
        svc.Delete(a.Id);
        svc.Table.Variants.Should().BeEmpty();
        svc.Table.Active.Should().BeNull();
        doc.Info!.Settings.Keys.Should().NotContain(k => k.StartsWith("variants."));
        doc.Contains(s.Id).Should().BeTrue();
        var info = doc.Info! with { Settings = doc.Info!.Settings.With(VariantTable.ListKey, "||\nv1|Bonne\nv1|Double").With(VariantTable.MembersKey, "v9:zz\n:::").With(VariantTable.ActiveKey, "v7") };
        var t = VariantTable.Read(info);
        t.Variants.Should().ContainSingle().Which.Name.Should().Be("Bonne");
        t.Members.Should().BeEmpty();
        t.Active.Should().BeNull();
    }
}
