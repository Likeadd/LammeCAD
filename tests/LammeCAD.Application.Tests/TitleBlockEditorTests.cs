using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Logo et révisions du cartouche : une transaction chacun, undo/redo exact, entrées non fiables refusées sans écriture.</summary>
public class TitleBlockEditorTests
{
    private static (ProjectDocument Doc, TitleBlockEditor Ed, Folio F1, Folio F2) Rig()
    {
        var doc = ProjectDocument.CreateNew("P");
        var f1 = doc.Folios.First();
        var f2 = new Folio { Id = EntityId.New(), Name = "Folio 2", Number = 2 };
        using (var tx = doc.Begin("f2")) { tx.Add(f2); tx.Commit(); }
        return (doc, new TitleBlockEditor(doc), f1, f2);
    }

    private static NewRevisionRequest Req(string idx = "", bool perFolio = true, string date = "2026-03-04") => new(idx, date, "JD", "modif", perFolio);

    [Fact]
    public void SetLogo_is_one_undo_step_and_replaces_the_previous_logo()
    {
        var (doc, ed, _, _) = Rig();
        var before = doc.Entities.ToList();
        int n = doc.UndoHistory.Count;
        var first = ed.SetLogo(ImageKit.PngHeader(100, 50), "a.png");
        doc.UndoHistory.Count.Should().Be(n + 1);
        ed.Logo.Should().Be(first);
        doc.Info!.Settings[TitleBlocks.SettingLogo].Should().Be(first.Id.ToString());

        var second = ed.SetLogo(ImageKit.JpegHeader(64, 64), "b.jpg");
        doc.All<ImageAsset>().Should().ContainSingle().Which.Should().Be(second, "aucune image orpheline");
        doc.Undo();
        doc.All<ImageAsset>().Should().ContainSingle().Which.Should().Be(first);
        doc.Undo();
        doc.Entities.Should().BeEquivalentTo(before, o => o.WithStrictOrdering().ComparingByMembers<Entity>());
        doc.Redo();
        ed.Logo.Should().Be(first);
    }

    [Fact]
    public void SetLogo_refuses_hostile_input_without_any_write()
    {
        var (doc, ed, _, _) = Rig();
        int n = doc.UndoHistory.Count; int rev = doc.Revision;
        foreach (var bad in new[] { Array.Empty<byte>(), new byte[ImageFormats.MaxBytes + 1], "<svg/>"u8.ToArray(), ImageKit.PngHeader(99999, 5) })
        {
            var act = () => ed.SetLogo(bad, "x");
            act.Should().Throw<ArgumentException>();
        }
        doc.UndoHistory.Count.Should().Be(n);
        doc.Revision.Should().Be(rev);
        doc.All<ImageAsset>().Should().BeEmpty();
    }

    [Fact]
    public void RemoveLogo_removes_setting_and_image_and_is_undoable()
    {
        var (doc, ed, _, _) = Rig();
        ed.RemoveLogo().Should().BeFalse();
        var logo = ed.SetLogo(ImageKit.PngHeader(10, 10), "l.png");
        ed.RemoveLogo().Should().BeTrue();
        ed.Logo.Should().BeNull();
        doc.Info!.Settings.ContainsKey(TitleBlocks.SettingLogo).Should().BeFalse();
        doc.All<ImageAsset>().Should().BeEmpty();
        doc.Undo();
        ed.Logo.Should().Be(logo);
    }

    [Fact]
    public void A_ninth_image_cannot_be_added_directly()
    {
        var (doc, _, _, _) = Rig();
        using var tx = doc.Begin("images");
        for (int i = 0; i < ProjectDocument.MaxImages; i++) tx.Add(ImageFormats.Create(ImageKit.PngHeader(5, 5), "i").Value!);
        var act = () => tx.Add(ImageFormats.Create(ImageKit.PngHeader(5, 5), "i").Value!);
        act.Should().Throw<InvalidOperationException>().WithMessage("*images*");
    }

    [Fact]
    public void Loading_a_project_with_a_lying_image_is_refused()
    {
        var good = ImageFormats.Create(ImageKit.PngHeader(5, 5), "i").Value!;
        var doc = new ProjectDocument();
        var act = () => doc.Load(new Entity[] { new ProjectInfo { Id = EntityId.New() }, good with { PixelWidth = 9 } });
        act.Should().Throw<InvalidDataException>().WithMessage("*dimensions*");
    }

    [Fact]
    public void NewRevision_adds_a_row_and_sets_the_index_on_every_folio_the_first_time_in_one_undo_step()
    {
        var (doc, ed, f1, f2) = Rig();
        int n = doc.UndoHistory.Count;
        var row = ed.NewRevision(Req());
        row.Index.Should().Be("A");
        doc.UndoHistory.Count.Should().Be(n + 1);
        doc.Info!.Revisions.Should().ContainSingle().Which.Index.Should().Be("A");
        doc.Get<Folio>(f1.Id)!.Revision.Should().Be("A");
        doc.Get<Folio>(f2.Id)!.Revision.Should().Be("A");
        row.Fingerprints.Count.Should().Be(2);

        doc.Undo();
        doc.Info!.Revisions.Count.Should().Be(0);
        doc.Get<Folio>(f1.Id)!.Revision.Should().BeEmpty();
        doc.Redo();
        doc.Get<Folio>(f2.Id)!.Revision.Should().Be("A");
    }

    [Fact]
    public void Only_folios_modified_since_the_last_revision_take_the_new_index()
    {
        var (doc, ed, f1, f2) = Rig();
        ed.NewRevision(Req());
        ed.ModifiedSinceLastRevision().Should().BeEmpty();
        using (var tx = doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = f2.Id, Text = "x" }); tx.Commit(); }
        ed.ModifiedSinceLastRevision().Select(f => f.Id).Should().Equal(f2.Id);

        var row = ed.NewRevision(Req());
        row.Index.Should().Be("B");
        doc.Get<Folio>(f1.Id)!.Revision.Should().Be("A", "folio inchangé : indice conservé");
        doc.Get<Folio>(f2.Id)!.Revision.Should().Be("B");
        var fields = TitleBlocks.Fields(doc.Info, doc.Get<Folio>(f2.Id)!, 2);
        fields["folio.revision"].Should().Be("B");
        fields["revision.1.index"].Should().Be("B");
        fields["revision.2.index"].Should().Be("A");
    }

    [Fact]
    public void PerFolio_false_leaves_folio_indexes_untouched_and_an_index_change_alone_is_not_a_modification()
    {
        var (doc, ed, f1, _) = Rig();
        ed.NewRevision(Req(perFolio: false));
        doc.Get<Folio>(f1.Id)!.Revision.Should().BeEmpty();
        ed.ModifiedSinceLastRevision().Should().BeEmpty();
        using (var tx = doc.Begin("ind")) { tx.Update(doc.Get<Folio>(f1.Id)! with { Revision = "Z" }); tx.Commit(); }
        ed.ModifiedSinceLastRevision().Should().BeEmpty("l'indice du folio n'entre pas dans l'empreinte");
    }

    [Fact]
    public void NewRevision_refuses_duplicates_bad_fields_and_writes_nothing()
    {
        var (doc, ed, _, _) = Rig();
        ed.NewRevision(Req("A"));
        int n = doc.UndoHistory.Count; int rev = doc.Revision;
        foreach (var bad in new[] { Req("a"), Req("A B"), Req("C", date: "demain"), new NewRevisionRequest("C", "2026-01-01", new string('x', 201), "d") })
        {
            var act = () => ed.NewRevision(bad);
            act.Should().Throw<ArgumentException>();
        }
        doc.UndoHistory.Count.Should().Be(n);
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void Custom_index_then_automatic_continuation()
    {
        var (_, ed, _, _) = Rig();
        ed.NewRevision(Req("0")).Index.Should().Be("0");
        ed.NewRevision(Req()).Index.Should().Be("1");
        ed.NewRevision(Req("Z")).Index.Should().Be("Z");
        ed.NewRevision(Req()).Index.Should().Be("AA");
    }

    [Fact]
    public void Document_rejects_an_invalid_revision_table_set_directly()
    {
        var (doc, _, _, _) = Rig();
        using var tx = doc.Begin("x");
        var bad = doc.Info! with { Revisions = ValueList.Of(new DrawingRevision("A", "pas une date", "", "", ValueMap.Empty)) };
        var act = () => tx.Update(bad);
        act.Should().Throw<ArgumentException>().WithMessage("*date*");
    }

    [Fact]
    public void Drawing_of_a_folio_contains_the_logo_through_the_print_service()
    {
        var (doc, ed, f1, _) = Rig();
        var svc = new PrintService(doc, new InMemorySymbolCatalog());
        svc.SetTitleBlock(TitleBlocks.Full, new Dictionary<string, string>());
        svc.Drawing(doc.Get<Folio>(f1.Id)!).Items.OfType<DrawImage>().Should().BeEmpty();
        ed.SetLogo(ImageKit.PngHeader(40, 20), "l.png");
        ed.NewRevision(Req());
        var d = svc.Drawing(doc.Get<Folio>(f1.Id)!);
        d.Items.OfType<DrawImage>().Should().ContainSingle();
        d.Items.OfType<DrawText>().Select(t => t.Text).Should().Contain("modif");
    }

    [Fact]
    public void Only_the_last_revision_keeps_fingerprints_and_a_legacy_project_with_prints_on_every_row_still_works()
    {
        var (doc, ed, f1, f2) = Rig();
        // projet écrit avant P24 : empreintes sur chaque ligne ; la dernière (B) sert de référence
        var current = DrawingRevisions.Fingerprints(doc.Folios, doc.Entities);
        var printsB = ValueMap.Empty.With(f1.Id.ToString(), current[f1.Id]).With(f2.Id.ToString(), "0000000000000000");
        var legacy = ValueList.Of(new DrawingRevision("A", "2026-01-01", "", "", ValueMap.Empty.With(f1.Id.ToString(), "1111111111111111")),
            new DrawingRevision("B", "2026-01-02", "", "", printsB));
        using (var tx = doc.Begin("ancien")) { tx.Update(doc.Info! with { Revisions = legacy }); tx.Commit(); }
        ed.ModifiedSinceLastRevision().Select(f => f.Id).Should().Equal(f2.Id);

        var row = ed.NewRevision(Req());
        row.Index.Should().Be("C");
        var rows = doc.Info!.Revisions;
        rows.Select(r => r.Index).Should().Equal("A", "B", "C");
        rows[0].Fingerprints.Count.Should().Be(0);
        rows[1].Fingerprints.Count.Should().Be(0);
        rows[2].Fingerprints.Count.Should().Be(2);
        doc.Get<Folio>(f1.Id)!.Revision.Should().BeEmpty("empreinte identique à celle de B");
        doc.Get<Folio>(f2.Id)!.Revision.Should().Be("C");
        doc.Undo();
        doc.Info!.Revisions.Should().Equal(legacy, "annulation exacte : empreintes anciennes restaurées");
    }

    [Fact]
    public void Grouped_fingerprints_equal_the_per_folio_fingerprint()
    {
        var (doc, _, f1, f2) = Rig();
        using (var tx = doc.Begin("t"))
        {
            for (int i = 0; i < 20; i++) tx.Add(new TextItem { Id = EntityId.New(), FolioId = i % 2 == 0 ? f1.Id : f2.Id, Text = "t" + i });
            tx.Commit();
        }
        var all = DrawingRevisions.Fingerprints(doc.Folios, doc.Entities);
        foreach (var f in doc.Folios) all[f.Id].Should().Be(DrawingRevisions.Fingerprint(f, doc.Entities));
    }
}
