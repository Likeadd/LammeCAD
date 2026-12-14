using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Images du projet (P26) : plusieurs images adressables par <c>image.nom</c>, une transaction par action, entrées non fiables refusées sans écriture.</summary>
public class ProjectImageManagerTests
{
    private static (ProjectDocument Doc, ProjectImageManager Mgr) Rig()
    {
        var doc = ProjectDocument.CreateNew("P");
        return (doc, new ProjectImageManager(doc));
    }

    private static TitleBlockDefinition Define(ProjectDocument doc, string id, params string[] imageFields)
    {
        var cells = imageFields.Select((f, i) => new TitleBlockCell(new Rect2(1 + (i * 30), 1, 28, 20), "", f, 1, false, TextAnchor.BottomLeft, 0)).ToValueList();
        var def = new TitleBlockDefinition { Id = EntityId.New(), Name = id, Template = new TitleBlockTemplate(id, 100, 30, 10, 10, ValueList<Rect2>.Empty, cells) };
        using var tx = doc.Begin("def"); tx.Add(def); tx.Commit();
        return def;
    }

    [Fact]
    public void Add_names_the_image_from_the_file_and_keeps_names_unique()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "Logo Client (v2).png");
        a.Name.Should().Be("Logo_Client__v2");
        var b = mgr.Add(ImageKit.PngHeader(40, 20), "Logo Client (v2).png");
        b.Name.Should().Be("Logo_Client__v2_2");
        mgr.Add(ImageKit.PngHeader(8, 8), "logo.png").Name.Should().Be("logo_2", "« logo » est réservé au logo du projet");
        doc.All<ImageAsset>().Count().Should().Be(3);
    }

    [Fact]
    public void Add_is_one_undo_step_and_refuses_bad_names_duplicates_and_hostile_bytes_without_writing()
    {
        var (doc, mgr) = Rig();
        mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        int n = doc.UndoHistory.Count;
        foreach (var bad in new[] { "avec espace", "é", "logo", "LOGO", new string('a', 33), "a.b" })
        {
            var act = () => mgr.Add(ImageKit.PngHeader(10, 10), "x.png", bad);
            act.Should().Throw<ArgumentException>(bad);
        }
        var dup = () => mgr.Add(ImageKit.PngHeader(10, 10), "x.png", "SOCIETE");
        dup.Should().Throw<ArgumentException>().WithMessage("*existe déjà*");
        var hostile = () => mgr.Add(new byte[] { 1, 2, 3, 4 }, "x.png", "ok");
        hostile.Should().Throw<ArgumentException>();
        var huge = () => mgr.Add(ImageKit.PngHeader(99999, 10), "x.png", "ok");
        huge.Should().Throw<ArgumentException>();
        doc.UndoHistory.Count.Should().Be(n);
        doc.All<ImageAsset>().Should().ContainSingle();
        doc.Undo();
        doc.All<ImageAsset>().Should().BeEmpty();
    }

    [Fact]
    public void At_most_eight_images_are_accepted()
    {
        var (doc, mgr) = Rig();
        for (int i = 0; i < ProjectDocument.MaxImages; i++) mgr.Add(ImageKit.PngHeader(10, 10), "i.png", "img" + i);
        var act = () => mgr.Add(ImageKit.PngHeader(10, 10), "i.png", "de_trop");
        act.Should().Throw<InvalidOperationException>().WithMessage("*8 images*");
        doc.All<ImageAsset>().Count().Should().Be(ProjectDocument.MaxImages);
    }

    [Fact]
    public void List_reports_the_field_the_logo_and_the_title_blocks_using_each_image()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        var b = mgr.Add(ImageKit.PngHeader(40, 20), "b.png", "certif");
        var logo = new TitleBlockEditor(doc).SetLogo(ImageKit.PngHeader(30, 30), "mon logo.png");
        Define(doc, "t1", "image.societe", "image.logo");
        Define(doc, "t2", "image.SOCIETE");
        var rows = mgr.List();
        rows.Single(r => r.Image.Id == a.Id).UsedBy.Should().BeEquivalentTo("t1", "t2");
        rows.Single(r => r.Image.Id == a.Id).Field.Should().Be("image.societe");
        rows.Single(r => r.Image.Id == b.Id).InUse.Should().BeFalse();
        var l = rows.Single(r => r.Image.Id == logo.Id);
        l.IsLogo.Should().BeTrue();
        l.Field.Should().BeNull("« mon logo.png » n'est pas un nom adressable");
    }

    [Fact]
    public void Rename_updates_the_cells_that_used_the_image_in_the_same_transaction()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        var def = Define(doc, "t1", "image.societe", "image.logo");
        int n = doc.UndoHistory.Count;
        mgr.Rename(a.Id, "societe_2").Name.Should().Be("societe_2");
        doc.UndoHistory.Count.Should().Be(n + 1);
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Cells.Select(c => c.Field).Should().Equal("image.societe_2", "image.logo");
        TitleBlocks.Validate(doc.Get<TitleBlockDefinition>(def.Id)!.Template).Should().BeEmpty();
        doc.Undo();
        doc.Get<ImageAsset>(a.Id)!.Name.Should().Be("societe");
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Cells[0].Field.Should().Be("image.societe");
    }

    [Fact]
    public void Rename_refuses_a_taken_reserved_or_invalid_name_and_allows_a_case_change()
    {
        var (_, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        mgr.Add(ImageKit.PngHeader(40, 20), "b.png", "certif");
        foreach (var bad in new[] { "certif", "CERTIF", "logo", "", "a b" })
            ((Action)(() => mgr.Rename(a.Id, bad))).Should().Throw<ArgumentException>(bad);
        mgr.Rename(a.Id, "Societe").Name.Should().Be("Societe");
        ((Action)(() => mgr.Rename(EntityId.New(), "x"))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Replace_keeps_identity_and_name_so_cells_follow_and_refuses_hostile_bytes()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        var def = Define(doc, "t1", "image.societe");
        var r = mgr.Replace(a.Id, ImageKit.JpegHeader(64, 32));
        r.Id.Should().Be(a.Id); r.Name.Should().Be("societe"); r.MediaType.Should().Be(ImageFormats.Jpeg);
        r.PixelWidth.Should().Be(64);
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Cells[0].Field.Should().Be("image.societe");
        int n = doc.UndoHistory.Count;
        ((Action)(() => mgr.Replace(a.Id, new byte[] { 0, 1, 2 }))).Should().Throw<ArgumentException>();
        doc.UndoHistory.Count.Should().Be(n);
        doc.Undo();
        doc.Get<ImageAsset>(a.Id)!.MediaType.Should().Be(ImageFormats.Png);
    }

    [Fact]
    public void Remove_is_refused_while_used_by_a_cell_or_as_the_logo_and_allowed_otherwise()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        var b = mgr.Add(ImageKit.PngHeader(40, 20), "b.png", "certif");
        var def = Define(doc, "t1", "image.societe");
        ((Action)(() => mgr.Remove(a.Id))).Should().Throw<InvalidOperationException>().WithMessage("*t1*");
        doc.All<ImageAsset>().Count().Should().Be(2);
        mgr.Remove(b.Id);
        doc.Get<ImageAsset>(b.Id).Should().BeNull();
        doc.Undo();
        doc.Get<ImageAsset>(b.Id).Should().NotBeNull();

        using (var tx = doc.Begin("retire")) { tx.Remove(def.Id); tx.Commit(); }
        mgr.Remove(a.Id);
        doc.All<ImageAsset>().Should().ContainSingle();

        var logo = new TitleBlockEditor(doc).SetLogo(ImageKit.PngHeader(30, 30), "logo.png");
        ((Action)(() => mgr.Remove(logo.Id))).Should().Throw<InvalidOperationException>().WithMessage("*logo du projet*");
    }

    [Fact]
    public void An_image_placed_on_a_folio_cannot_be_removed_and_a_bad_frame_is_refused()
    {
        var (doc, mgr) = Rig();
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "plan.png");
        var folio = doc.Folios.First();
        var placed = new FolioImage { Id = EntityId.New(), FolioId = folio.Id, ImageId = a.Id, Box = new Rect2(10, 10, 40, 20) };
        using (var tx = doc.Begin("pose")) { tx.Add(placed); tx.Commit(); }
        mgr.List().Single().UsedBy.Should().Contain("folio " + folio.Number);
        ((Action)(() => mgr.Remove(a.Id))).Should().Throw<InvalidOperationException>().WithMessage("*folio*");
        doc.Get<ImageAsset>(a.Id).Should().NotBeNull();

        foreach (var bad in new[] { new Rect2(0, 0, 0, 10), new Rect2(0, 0, 10, -1), new Rect2(double.NaN, 0, 10, 10), new Rect2(0, 0, 20_000, 10) })
        {
            int before = doc.Revision;
            ((Action)(() => { using var tx = doc.Begin("mauvais cadre"); tx.Update(placed with { Box = bad }); tx.Commit(); })).Should().Throw<ArgumentException>();
            doc.Revision.Should().Be(before, "rien n'est écrit");
        }
    }
}
