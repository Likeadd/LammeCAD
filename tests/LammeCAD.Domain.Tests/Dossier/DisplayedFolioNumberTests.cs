using FluentAssertions;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Printing;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests;

/// <summary>P24 : le numéro affiché du folio (préfixe, chiffres, indice, libre) est repris dans les renvois, « Aller à », le pied d'impression et le rapport Folios.</summary>
public class DisplayedFolioNumberTests
{
    private static ProjectInfo Info(string prefix = "A-", string digits = "2") => new()
    {
        Id = EntityId.New(), Name = "P",
        Settings = ValueMap.Empty.With(ProjectKeys.FolioNumPrefix, prefix).With(ProjectKeys.FolioNumDigits, digits),
    };

    private static (List<Entity> Es, Folio F1, Folio F2, SymbolInstance Coil, SymbolInstance Contact) Scene(ProjectInfo? info)
    {
        var f1 = F(1);
        var f2 = F(2);
        var k = new Component { Id = EntityId.New(), Tag = "K1" };
        var coil = S(f1, Coil, 30, 40, component: k.Id);
        var contact = S(f2, No, 50, 40, component: k.Id);
        var es = new List<Entity> { f1, f2, k, coil, contact };
        if (info != null) es.Add(info);
        return (es, f1, f2, coil, contact);
    }

    [Fact]
    public void Cross_reference_texts_use_the_displayed_number_and_the_default_stays_the_order_number()
    {
        var (plain, _, _, _, c0) = Scene(null);
        var x0 = CrossReferenceEngine.Build(plain, Lib);
        var contact0 = x0.ForTag("K1")!.Contacts.Single();
        CrossRefText.Location(contact0.Location, x0.Format, x0.Labels).Should().StartWith("/2.");

        var (es, _, f2, _, contact) = Scene(Info());
        var x = CrossReferenceEngine.Build(es, Lib);
        var entry = x.ForTag("K1")!;
        var text = CrossRefText.Location(entry.Contacts.Single().Location, x.Format, x.Labels);
        text.Should().StartWith("/A-02.");
        CrossRefText.Contact(entry.Contacts.Single(), x.Format, x.Labels).Should().Contain("/A-02.");
        CrossRefText.Location(entry.Location, x.Format, x.Labels).Should().StartWith("/A-01.");

        // numéro libre et indice
        var free = es.Select(e => e.Id == f2.Id ? f2 with { Properties = f2.Properties.With(FolioProps.Label, "Annexe-B") } : e).ToList();
        var xf = CrossReferenceEngine.Build(free, Lib);
        CrossRefText.Location(xf.ForTag("K1")!.Contacts.Single().Location, xf.Format, xf.Labels).Should().StartWith("/Annexe-B.");
        contact.Should().NotBeNull();
    }

    [Fact]
    public void Calculation_of_the_locations_is_unchanged_by_the_displayed_number()
    {
        var (es, _, _, _, _) = Scene(Info());
        var shown = CrossReferenceEngine.Build(es, Lib).ForTag("K1")!.Contacts.Single().Location;
        var (plain, _, _, _, _) = Scene(null);
        var raw = CrossReferenceEngine.Build(plain, Lib).ForTag("K1")!.Contacts.Single().Location;
        (shown.FolioNumber, shown.Column, shown.Row).Should().Be((raw.FolioNumber, raw.Column, raw.Row));
    }

    [Fact]
    public void Off_page_ends_text_uses_displayed_numbers()
    {
        var f1 = F(1); var f2 = F(2);
        var o = S(f1, OffOut, 20, 20, attrs: ValueMap.Empty.With("label", "L+"));
        var i = S(f2, OffIn, 20, 20, attrs: ValueMap.Empty.With("label", "L+"));
        var x = CrossReferenceEngine.Build(new Entity[] { f1, f2, o, i, Info() }, Lib);
        var link = x.OffPages.Single();
        CrossRefText.Ends(link.Destinations, x.Format, x.Labels).Should().StartWith("/A-02.");
        CrossRefText.Ends(link.Destinations, x.Format).Should().StartWith("/2.", "sans libellés : numéro d'ordre");
    }

    [Fact]
    public void GoTo_accepts_the_displayed_number_alone_and_as_a_location_and_still_the_order_number()
    {
        var (es, _, f2, _, _) = Scene(Info());
        var g = new GoToResolver(es, Lib);
        g.Resolve("A-02").Should().ContainSingle(t => t.FolioId == f2.Id && t.Kind == NavigationKind.Folio);
        g.Resolve("a-02").Should().ContainSingle(t => t.FolioId == f2.Id);
        var loc = g.Resolve("/A-02.3").Should().ContainSingle().Subject;
        loc.FolioId.Should().Be(f2.Id);
        loc.Label.Should().Be("/A-02.3");
        loc.Bounds.Should().NotBeNull();
        g.Resolve("/2").Should().ContainSingle(t => t.FolioId == f2.Id);
        g.Resolve("2").Should().Contain(t => t.FolioId == f2.Id);
        g.Resolve("/A-99").Should().BeEmpty();
    }

    [Fact]
    public void Print_footer_shows_the_displayed_number()
    {
        var f = F(3) with { Properties = ValueMap.Empty.With(FolioProps.Index, "b") };
        var numbering = FolioNumbering.Of(Info());
        var shown = PrintLayout.Plan(new[] { f }, new PrintSettings { Paper = PaperKind.A3 }, "Projet", numbering).Pages.Single().Footer;
        shown.Should().Contain("folio A-03b");
        var plain = PrintLayout.Plan(new[] { f }, new PrintSettings { Paper = PaperKind.A3 }, "Projet").Pages.Single().Footer;
        plain.Should().Contain("folio 3 ");
    }

    [Fact]
    public void Folios_report_has_a_displayed_number_column_and_keeps_the_order_number_field()
    {
        var (es, _, _, _, _) = Scene(Info());
        var table = ReportEngine.Run(es, Lib, Cat(), Pots(es), null, ReportTemplates.Folios);
        table.Rows.Select(r => r.Cells[0].Text).Should().Equal("A-01", "A-02");

        var order = ReportEngine.Run(es, Lib, Cat(), Pots(es), null, ReportTemplates.Folios with { Columns = ValueList.Of(new ReportColumn("number")) });
        order.Rows.Select(r => r.Cells[0].Text).Should().Equal("1", "2");
    }

    [Fact]
    public void Cross_reference_report_and_io_positions_use_the_displayed_number()
    {
        var (es, _, _, _, _) = Scene(Info());
        var table = ReportEngine.Run(es, Lib, Cat(), Pots(es), null, ReportTemplates.CrossReferences);
        table.Rows.Should().Contain(r => r.Cells.Any(c => c.Text.Contains("/A-02.")));
    }
}
