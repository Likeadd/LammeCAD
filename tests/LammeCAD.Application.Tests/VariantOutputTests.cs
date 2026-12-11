using FluentAssertions;
using LammeCAD.Application.Printing;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Variants;
using LammeCAD.Application.Verification;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Ce qui sort du projet (nomenclature, impression, vérification, folios de listes) suit la variante active, sans toucher au projet.</summary>
public class VariantOutputTests
{
    private static Folio AddFolio(EndFolioProject p, int number, string text)
    {
        var f = new Folio { Id = EntityId.New(), Name = "Option " + number, Number = number };
        using var tx = p.Doc.Begin("folio");
        tx.Add(f);
        tx.Add(new TextItem { Id = EntityId.New(), FolioId = f.Id, Position = new Point2(20, 20), Text = text });
        tx.Commit();
        return f;
    }

    [Fact]
    public void Bom_and_comparison_follow_the_active_variant()
    {
        var p = new EndFolioProject();
        var reports = new ReportService(p.Doc, p.Catalog, p.Potentials, () => p.Articles);
        var svc = new VariantService(p.Doc);
        var k1 = p.Doc.All<Component>().Single(c => c.Tag == "K1");
        var small = svc.Create("Petite");
        svc.Assign(new[] { k1.Id }, Array.Empty<string>());
        svc.SetArticle(small.Id, p.Doc.All<Component>().Single(c => c.Tag == "K2").Id, "DEMO-DISJ-16");
        decimal Qty(string reference) => reports.BuildBom().Lines.Single(l => l.Reference == reference).Quantity;

        Qty("DEMO-CONT-9").Should().Be(3, "sans variante active, tout le projet compte");
        svc.Activate(small.Id);
        Qty("DEMO-CONT-9").Should().Be(1);
        Qty("DEMO-DISJ-16").Should().Be(2);
        reports.BuildBomOf(null).Lines.Single(l => l.Reference == "DEMO-CONT-9").Quantity.Should().Be(3);
        svc.Activate(null);
        Qty("DEMO-CONT-9").Should().Be(3);
    }

    [Fact]
    public void Terminals_cables_and_connections_of_an_absent_wiring_leave_the_lists()
    {
        var p = new EndFolioProject();
        var svc = new VariantService(p.Doc);
        var v = svc.Create("Sans X1");
        var cable = p.Doc.All<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).First();
        var wires = p.Doc.All<CableCore>().Where(k => k.CableId == cable.Id && k.Wire != null).Select(k => k.Wire!.Value).ToList();
        wires.Should().NotBeEmpty();
        var terminal = p.Doc.All<Terminal>().First(t => t.StripId == p.X1.Id && t.Levels.Any(l => l.Symbol != null));
        svc.Assign(wires.Append(terminal.Levels.First(l => l.Symbol != null).Symbol!.Symbol), Array.Empty<string>());
        int all = p.Cables.BuildCableList().Count;
        svc.Activate(v.Id);
        p.Cables.BuildCableList().Should().HaveCount(all - 1);
        var view = VariantProjection.Current(p.Doc);
        view.Contains(terminal.Id).Should().BeFalse("une borne dont le symbole est absent n'est pas câblée dans la variante");
        view.All<Terminal>().Count(t => t.StripId == p.X1.Id).Should().Be(29);
        p.Doc.Contains(terminal.Id).Should().BeTrue();
        p.Terminals.BuildStripReport(p.X1.Id).Should().NotBeNull();
    }

    [Fact]
    public void Printing_skips_absent_folios_and_content()
    {
        var p = new EndFolioProject();
        var option = AddFolio(p, 2, "OPTION");
        var svc = new VariantService(p.Doc);
        var v = svc.Create("Base");
        svc.Assign(new[] { option.Id }, Array.Empty<string>());
        var print = new PrintService(p.Doc, p.Catalog);
        print.Plan(FolioSelection.All).Pages.Should().HaveCount(2);
        svc.Activate(v.Id);
        print.Plan(FolioSelection.All).Pages.Should().ContainSingle();
        VariantProjection.Current(p.Doc).Info!.Settings.TryGetValue(VariantProjection.TitleVariable, out var title).Should().BeTrue();
        title.Should().Be("Base", "le cartouche peut afficher la variante");
    }

    [Fact]
    public void The_same_tag_in_two_variants_is_not_a_duplicate()
    {
        var env = new TestEnv();
        SymbolInstance Draw(double x)
        {
            var c = new Component { Id = EntityId.New(), Tag = "K1", FunctionCode = "K" };
            var sym = new SymbolInstance { Id = EntityId.New(), FolioId = env.Folio, SymbolKey = TestEnv.SymKey, ComponentId = c.Id, Position = new Point2(x, 50) };
            using var tx = env.Doc.Begin("init");
            tx.Add(c); tx.Add(sym); tx.Commit();
            return sym;
        }
        var one = Draw(50);
        var two = Draw(100);
        var svc = new VariantService(env.Doc);
        var a = svc.Create("A");
        var b = svc.Create("B");
        svc.Assign(new[] { one.Id }, new[] { a.Id });
        svc.Assign(new[] { two.Id }, new[] { b.Id });
        var check = new VerificationService(env.Doc, () => env.Catalog, () => null, () => null);
        int Duplicates() => check.Run(id => id == "tag.duplicate-tag").Findings.Count;
        Duplicates().Should().BeGreaterThan(0);
        svc.Activate(a.Id);
        check.IsStale.Should().BeTrue();
        Duplicates().Should().Be(0);
        check.IsStale.Should().BeFalse();
    }

    [Fact]
    public void Generated_list_folios_follow_the_variant_and_never_take_a_hidden_number()
    {
        var p = new EndFolioProject();
        var hidden = AddFolio(p, 2, "OPTION");
        var svc = new VariantService(p.Doc);
        var v = svc.Create("Base");
        svc.Assign(new[] { hidden.Id }, Array.Empty<string>());
        svc.Activate(v.Id);
        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Renumber: true)).Result.IsRefused.Should().BeFalse();
        p.Doc.Folios.Select(f => f.Number).Should().OnlyHaveUniqueItems();
        p.Doc.Get<Folio>(hidden.Id)!.Number.Should().Be(2);

        var bom = p.GroupFolios("bom")[0];
        svc.CanAssign(bom.Id).Should().BeFalse("un folio de liste suit la variante active");
        svc.Assign(new[] { bom.Id }, Array.Empty<string>()).Should().Be(0);
        svc.Activate(null);
        p.Service.Generate(new EndFolioRequest(EndFolioRequest.AllKinds, Update: true)).Result.IsRefused.Should().BeFalse();
        p.Doc.Folios.Select(f => f.Number).Should().OnlyHaveUniqueItems();

        // folio de bornier et rapport générés avec une variante active : même garantie
        svc.Activate(v.Id);
        p.Terminals.GenerateFolios(p.X2.Id).Should().BeGreaterThan(0);
        p.Doc.Folios.Select(f => f.Number).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Hiding_a_drawn_component_hides_its_symbols_and_the_view_is_shared_until_the_next_change()
    {
        var env = new TestEnv();
        var c = new Component { Id = EntityId.New(), Tag = "Q1" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = env.Folio, SymbolKey = TestEnv.SymKey, ComponentId = c.Id, Position = new Point2(50, 50) };
        using (var tx = env.Doc.Begin("init")) { tx.Add(c); tx.Add(s); tx.Commit(); }
        var svc = new VariantService(env.Doc);
        var v = svc.Create("V");
        svc.Assign(new[] { c.Id }, Array.Empty<string>());
        svc.Activate(v.Id);
        var view = VariantProjection.Current(env.Doc);
        view.Contains(s.Id).Should().BeFalse();
        view.Contains(c.Id).Should().BeFalse();
        VariantProjection.Current(env.Doc).Should().BeSameAs(view);
        svc.Activate(null);
        VariantProjection.Current(env.Doc).Should().BeSameAs(env.Doc);
    }
}
