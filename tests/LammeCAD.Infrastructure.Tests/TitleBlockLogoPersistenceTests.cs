using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Logo et révisions : aller-retour du fichier projet (SQLite), fichier hostile refusé, DXF (cadre vide + « logo »).</summary>
public class TitleBlockLogoPersistenceTests
{
    private static ProjectDocument Project()
    {
        var doc = ProjectDocument.CreateNew("P");
        var ed = new TitleBlockEditor(doc);
        ed.SetLogo(ImageKit.PngHeader(120, 60), "logo.png");
        ed.NewRevision(new NewRevisionRequest("", "2026-02-03", "Alice", "Première émission"));
        ed.NewRevision(new NewRevisionRequest("", "2026-02-10", "Bob", "Ajout du folio 2"));
        return doc;
    }

    [Fact]
    public void Logo_revisions_and_folio_indexes_round_trip_through_the_project_file()
    {
        using var t = new TempDir();
        var doc = Project();
        var path = t.File("logo.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.Entities.Count().Should().Be(doc.Entities.Count());
        foreach (var e in doc.Entities) back.Get(e.Id).Should().Be(e);
        back.Info!.Revisions.Select(r => r.Index).Should().Equal("A", "B");
        var logo = back.All<ImageAsset>().Single();
        logo.Data.Should().Equal(doc.All<ImageAsset>().Single().Data);
        new TitleBlockEditor(back).Logo.Should().Be(logo);
        back.Folios.Single().Revision.Should().Be("A", "le folio n'a pas changé depuis la révision A");
    }

    [Fact]
    public void Undo_after_reopen_is_not_required_but_a_second_save_is_stable()
    {
        using var t = new TempDir();
        var path = t.File("a.vcad");
        ProjectStore.Save(Project(), path);
        var again = t.File("b.vcad");
        var back = ProjectStore.Open(path);
        ProjectStore.Save(back, again);
        ProjectStore.Open(again).Info.Should().Be(back.Info);
    }

    [Fact]
    public void A_project_without_logo_or_revision_has_no_image_entity_and_an_unchanged_project_info_json()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var path = t.File("plain.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.All<ImageAsset>().Should().BeEmpty();
        back.Info!.Revisions.Count.Should().Be(0);
        DomainJson.Serialize(back.Info).Should().NotContain("Revisions");
    }

    [Fact]
    public void A_file_whose_image_metadata_lies_is_refused_at_open()
    {
        using var t = new TempDir();
        var good = ImageFormats.Create(ImageKit.PngHeader(5, 5), "i").Value!;
        var path = t.File("hostile.vcad");
        // contourne la validation d'édition : écrit directement les entités (fichier forgé)
        ProjectStore.WriteAtomic(new Entity[] { new ProjectInfo { Id = EntityId.New() }, good with { PixelWidth = 9999 } }, path, null, null);
        var act = () => ProjectStore.Open(path);
        act.Should().Throw<Exception>().WithMessage("*dimensions*");
    }

    [Fact]
    public void Dxf_draws_an_empty_frame_and_the_word_logo_and_reports_the_loss()
    {
        var logo = ImageFormats.Create(ImageKit.PngHeader(80, 40), "l.png").Value!;
        var folio = new Folio { Id = EntityId.New(), Number = 1 };
        var items = TitleBlocks.Draw(TitleBlocks.Full, TitleBlocks.Fields(null, folio, 1), 420, 297, logo);
        var drawing = new FolioDrawing(folio.Id, 420, 297, items);
        var sw = new StringWriter();
        var report = DxfExport.Write(drawing, sw, new DxfOptions());
        sw.ToString().Split("\r\n").Should().Contain("logo");
        report.Notes.Should().Contain(n => n.Contains("logo"));

        var without = new StringWriter();
        DxfExport.Write(new FolioDrawing(folio.Id, 420, 297, TitleBlocks.Draw(TitleBlocks.Full, TitleBlocks.Fields(null, folio, 1), 420, 297)), without, new DxfOptions());
        without.ToString().Split("\r\n").Should().NotContain("logo");
    }
}
