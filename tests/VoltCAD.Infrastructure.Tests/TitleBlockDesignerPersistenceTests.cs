using FluentAssertions;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Printing;
using VoltCAD.Domain;
using VoltCAD.Domain.Drawing;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Symbols;
using VoltCAD.Infrastructure.Persistence;
using VoltCAD.TestSupport;
using Xunit;

namespace VoltCAD.Infrastructure.Tests;

/// <summary>
/// Cartouche dessiné graphiquement et images multiples (P26) : aucun membre persisté n'est ajouté (champ <c>image.nom</c> = chaîne d'une cellule existante,
/// images = entités <see cref="ImageAsset"/> existantes) — le format reste v3, un fichier d'avant P26 s'ouvre inchangé.
/// </summary>
public class TitleBlockDesignerPersistenceTests
{
    [Fact]
    public void Format_version_is_unchanged_because_no_persisted_member_was_added()
    {
        ProjectStore.CurrentVersion.Should().Be(3);
    }

    [Fact]
    public void A_designed_title_block_with_several_images_round_trips_through_the_project_file()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var mgr = new ProjectImageManager(doc);
        var societe = mgr.Add(ImageKit.PngHeader(40, 20), "societe.png", "societe");
        var certif = mgr.Add(ImageKit.JpegHeader(30, 30), "certif.jpg", "certif");
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("full");
        d.AddCell(NewCellKind.Image, new Point2(150, 2), "image.societe");
        d.AddCell(NewCellKind.Image, new Point2(120, 2), "image.certif");
        var def = svc.Save(d);

        var path = t.File("p26.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.Get<TitleBlockDefinition>(def.Id).Should().Be(def);
        back.Get<ImageAsset>(societe.Id).Should().Be(societe);
        back.Get<ImageAsset>(certif.Id).Should().Be(certif);
        var svcBack = new TitleBlockDesignService(back);
        svcBack.Open(def.Template.Id).Template.Should().Be(def.Template);
        svcBack.Preview(def.Template).OfType<DrawImage>().Select(i => i.Image.Id).Should().BeEquivalentTo(new[] { societe.Id, certif.Id });
        new ProjectImageManager(back).List().Single(i => i.Image.Id == societe.Id).UsedBy.Should().Equal(def.Template.Id);
    }

    [Fact]
    public void A_title_block_exported_by_the_editor_imports_into_another_project()
    {
        var (doc, other) = (ProjectDocument.CreateNew("A"), ProjectDocument.CreateNew("B"));
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("");
        d.AddCell(NewCellKind.Image, new Point2(2, 2), "image.client");
        d.AddCell(NewCellKind.Field, new Point2(40, 10), "project.name");
        var bytes = svc.Export(d);
        var print = new PrintService(other, new InMemorySymbolCatalog());
        var plan = print.PlanImportTitleBlock(bytes, "client");
        plan.Refusals.Should().BeEmpty();
        print.ApplyTitleBlock(plan).Should().Be(1);
        print.Definitions.Single().Template.Should().Be(d.Template);
    }
}
