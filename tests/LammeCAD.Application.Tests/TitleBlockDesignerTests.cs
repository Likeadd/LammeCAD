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

/// <summary>Éditeur graphique de cartouche (P26) : modèle d'édition sans écran, accrochage, glissements, annulation, enregistrement et export.</summary>
public class TitleBlockDesignerTests
{
    private static TitleBlockDesigner Blank(params string[] reserved) =>
        new(new TitleBlockTemplate("mon-cartouche", 100, 40, 10, 10, ValueList<Rect2>.Empty, ValueList<TitleBlockCell>.Empty), "Mon cartouche", null, reserved);

    [Fact]
    public void Added_cells_snap_to_the_grid_and_stay_inside_the_frame()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Label, new Point2(10.4, 5.6), label: "Projet");
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(10, 6, 0, 0));
        var far = d.AddCell(NewCellKind.Field, new Point2(500, -20), "project.name");
        d.Template.Cells[far.Index].Box.X.Should().Be(100);
        d.Template.Cells[far.Index].Box.Y.Should().Be(0);
        d.Selected.Should().Be(far);
    }

    [Fact]
    public void A_new_image_cell_gets_a_default_frame_inside_the_template()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Image, new Point2(90, 30), "image.client");
        var b = d.Template.Cells[r.Index].Box;
        b.Width.Should().BeGreaterThan(0); b.Height.Should().BeGreaterThan(0);
        (b.X + b.Width).Should().BeLessThanOrEqualTo(100); (b.Y + b.Height).Should().BeLessThanOrEqualTo(40);
        d.Template.Cells[r.Index].Field.Should().Be("image.client");
        d.Errors().Should().BeEmpty();
    }

    [Fact]
    public void Lines_and_frames_are_added_and_a_frame_is_one_undo_step()
    {
        var d = Blank();
        d.AddLine(new Point2(0, 10), new Point2(100, 10)).Should().NotBeNull();
        d.AddLine(new Point2(5, 5), new Point2(5.2, 5.1)).Should().BeNull("segment nul après accrochage");
        d.AddFrame(new Point2(10, 10), new Point2(30, 20)).Should().Be(4);
        d.Template.Lines.Count.Should().Be(5);
        d.AddFrame(new Point2(10, 10), new Point2(10, 20)).Should().Be(0);
        d.Undo(); d.Template.Lines.Count.Should().Be(1);
        d.Redo(); d.Template.Lines.Count.Should().Be(5);
    }

    [Fact]
    public void A_drag_is_one_undo_step_snapped_and_clamped_without_drift()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Image, new Point2(10, 10), "image.logo");
        d.SetImageBox(r.Index, 10, 10, 20, 10);
        var hit = d.HitTest(new Point2(15, 15), 1)!.Value;
        hit.Handle.Should().Be(DesignHandle.Body);
        d.BeginDrag(hit, new Point2(15, 15));
        d.DragTo(new Point2(20.3, 15.4));
        d.DragTo(new Point2(25.2, 18.6));
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(20, 14, 20, 10), "décalage total accroché, aucune dérive");
        d.DragTo(new Point2(500, 500));
        var b = d.Template.Cells[r.Index].Box;
        (b.X + b.Width).Should().Be(100); (b.Y + b.Height).Should().Be(40);
        d.EndDrag().Should().BeTrue();
        d.Undo();
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(10, 10, 20, 10), "un seul pas d'annulation pour tout le glissement");
        d.Redo();
        d.Template.Cells[r.Index].Box.Should().Be(b);
    }

    [Fact]
    public void Cancelling_a_drag_restores_the_template_without_an_undo_step()
    {
        var d = Blank();
        d.AddLine(new Point2(0, 0), new Point2(50, 0));
        var snapshot = d.Template;
        d.BeginDrag(new DesignHit(new DesignRef(DesignKind.Line, 0), DesignHandle.End), new Point2(50, 0));
        d.DragTo(new Point2(50, 20));
        d.Template.Should().NotBe(snapshot);
        d.CancelDrag();
        d.Template.Should().Be(snapshot);
        d.EndDrag().Should().BeFalse();
        d.Undo(); d.Template.Lines.Count.Should().Be(0, "le seul pas d'annulation est l'ajout du segment");
    }

    [Fact]
    public void Image_corner_handles_resize_with_a_minimum_of_one_grid_step()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Image, new Point2(10, 10), "image.logo");
        d.SetImageBox(r.Index, 10, 10, 20, 10);
        d.Select(r);
        d.Handles().Select(h => h.Handle).Should().BeEquivalentTo(new[] { DesignHandle.TopLeft, DesignHandle.TopRight, DesignHandle.BottomLeft, DesignHandle.BottomRight });
        var hit = d.HitTest(new Point2(30, 20), 1)!.Value;
        hit.Handle.Should().Be(DesignHandle.BottomRight);
        d.BeginDrag(hit, new Point2(30, 20));
        d.DragTo(new Point2(45.4, 28.7));
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(10, 10, 35, 19));
        d.DragTo(new Point2(0, 0));
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(10, 10, 1, 1));
        d.EndDrag();
    }

    [Fact]
    public void Line_endpoints_move_independently_and_the_body_moves_both()
    {
        var d = Blank();
        d.AddLine(new Point2(10, 10), new Point2(40, 10));
        d.Select(new DesignRef(DesignKind.Line, 0));
        d.BeginDrag(d.HitTest(new Point2(40, 10), 1)!.Value, new Point2(40, 10));
        d.HitTest(new Point2(40, 10), 1).Should().NotBeNull();
        d.DragTo(new Point2(40, 30)); d.EndDrag();
        d.Template.Lines[0].Should().Be(new Rect2(10, 10, 30, 20));
        d.BeginDrag(new DesignHit(new DesignRef(DesignKind.Line, 0), DesignHandle.Body), new Point2(25, 20));
        d.DragTo(new Point2(30, 20)); d.EndDrag();
        d.Template.Lines[0].Should().Be(new Rect2(15, 10, 30, 20));
    }

    [Fact]
    public void Hit_test_prefers_the_topmost_cell_then_lines_and_misses_empty_space()
    {
        var d = Blank();
        d.AddLine(new Point2(0, 20), new Point2(100, 20));
        var c = d.AddCell(NewCellKind.Label, new Point2(10, 20), label: "Titre");
        d.Select(null);
        d.HitTest(new Point2(15, 18), 0.5)!.Value.Ref.Should().Be(c);
        d.HitTest(new Point2(80, 20.2), 0.5)!.Value.Ref.Should().Be(new DesignRef(DesignKind.Line, 0));
        d.HitTest(new Point2(80, 30), 0.5).Should().BeNull();
    }

    [Fact]
    public void Delete_nudge_and_property_edits_are_undoable()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Field, new Point2(10, 20), "project.name");
        d.Nudge(2, -1).Should().BeTrue();
        d.Template.Cells[r.Index].Box.X.Should().Be(12);
        d.Template.Cells[r.Index].Box.Y.Should().Be(19);
        d.SetTextHeight(r.Index, 5); d.SetBold(r.Index, true); d.SetMaxChars(r.Index, 12); d.SetAnchor(r.Index, TextAnchor.Center); d.SetLabel(r.Index, "Projet : ");
        var c = d.Template.Cells[r.Index];
        (c.TextHeight, c.Bold, c.MaxChars, c.Anchor, c.Label).Should().Be((5, true, 12, TextAnchor.Center, "Projet : "));
        d.Delete().Should().BeTrue();
        d.Template.Cells.Count.Should().Be(0);
        d.Selected.Should().BeNull();
        d.Undo();
        d.Template.Cells.Count.Should().Be(1);
        d.Selected.Should().BeNull("sélection invalidée par le retour en arrière si l'élément n'existe plus");
        d.SetBold(r.Index, true).Should().BeFalse("valeur identique : aucune étape d'annulation");
    }

    [Fact]
    public void Switching_a_cell_to_an_image_field_gives_it_a_frame_and_back_removes_it()
    {
        var d = Blank();
        var r = d.AddCell(NewCellKind.Field, new Point2(10, 10), "project.name");
        d.SetField(r.Index, "image.client");
        d.Template.Cells[r.Index].Box.Width.Should().BeGreaterThan(0);
        d.SetField(r.Index, "project.client");
        d.Template.Cells[r.Index].Box.Should().Be(new Rect2(10, 10, 0, 0));
    }

    [Fact]
    public void Limits_are_refused_with_a_message_and_nothing_is_added()
    {
        var d = Blank();
        for (int i = 0; i < TitleBlocks.MaxCells; i++) d.AddCell(NewCellKind.Label, new Point2(1, 1));
        var act = () => d.AddCell(NewCellKind.Label, new Point2(1, 1));
        act.Should().Throw<InvalidOperationException>();
        d.Template.Cells.Count.Should().Be(TitleBlocks.MaxCells);
    }

    [Fact]
    public void History_is_bounded()
    {
        var d = Blank();
        for (int i = 0; i < TitleBlockDesigner.MaxUndo + 20; i++) d.SetOffsets(i % 2 == 0 ? 11 : 12, 10);
        int n = 0; while (d.Undo()) n++;
        n.Should().Be(TitleBlockDesigner.MaxUndo);
    }

    [Fact]
    public void Errors_reuse_the_domain_validation_and_check_the_identifier_and_name()
    {
        var d = Blank("pris");
        d.Errors().Should().BeEmpty();
        d.SetId("pris");
        d.Errors().Should().Contain(e => e.Contains("déjà utilisé"));
        d.SetId("full");
        d.Errors().Should().Contain(e => e.Contains("réservé"));
        d.SetId("OK!");
        d.Errors().Should().NotBeEmpty();
        d.SetId("bon");
        d.SetSize(2000, 40);
        d.Errors().Should().Contain(e => e.Contains("largeur"));
        d.SetSize(100, 40);
        var r = d.AddCell(NewCellKind.Field, new Point2(1, 1), "champ.inconnu");
        d.Errors().Should().Contain(e => e.Contains("champ inconnu"));
        d.SetField(r.Index, "var.Ma_Variable");
        d.SetTextHeight(r.Index, 0);
        d.Errors().Should().Contain(e => e.Contains("hauteur de texte"));
        d.SetTextHeight(r.Index, 3);
        d.Name = new string('x', 200);
        d.Errors().Should().Contain(e => e.Contains("nom de cartouche"));
    }

    [Fact]
    public void An_existing_definition_keeps_its_identifier()
    {
        var d = new TitleBlockDesigner(TitleBlocks.Standard with { Id = "x" }, "X", EntityId.New());
        var act = () => d.SetId("y");
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Preview_text_uses_the_real_project_values()
    {
        var d = Blank();
        d.PreviewFields = ValueMap.Empty.With("project.name", "Ligne de production 7");
        var r = d.AddCell(NewCellKind.Field, new Point2(5, 5), "project.name", "Projet : ");
        d.CellText(d.Template.Cells[r.Index]).Should().Be("Projet : Ligne de production 7");
        d.SetMaxChars(r.Index, 10);
        d.CellText(d.Template.Cells[r.Index]).Should().Be("Projet : Ligne de …");
    }

    // ---------- service (projet) ----------

    private static (ProjectDocument Doc, TitleBlockDesignService Svc) Rig()
    {
        var doc = ProjectDocument.CreateNew("Affaire 42");
        return (doc, new TitleBlockDesignService(doc));
    }

    [Fact]
    public void Opening_a_built_in_copies_it_under_a_free_identifier_and_the_original_is_untouched()
    {
        var (doc, svc) = Rig();
        var d = svc.Open("extended");
        d.DefinitionId.Should().BeNull();
        d.Template.Id.Should().Be("extended-perso");
        d.Template.Cells.Should().Equal(TitleBlocks.Extended.Cells);
        d.PreviewFields["project.name"].Should().Be("Affaire 42");
        var saved = svc.Save(d);
        svc.Open("extended").Template.Id.Should().Be("extended-perso-2", "l'identifiant pris est évité");
        svc.Open("extended-perso").DefinitionId.Should().Be(saved.Id, "une définition du projet est modifiée en place");
        TitleBlocks.Extended.Id.Should().Be("extended");
        doc.All<TitleBlockDefinition>().Count().Should().Be(1);
    }

    [Fact]
    public void Save_is_one_undo_step_and_updating_keeps_the_entity()
    {
        var (doc, svc) = Rig();
        var d = svc.Open("");
        d.AddCell(NewCellKind.Field, new Point2(10, 10), "project.name");
        int n = doc.UndoHistory.Count;
        var def = svc.Save(d);
        doc.UndoHistory.Count.Should().Be(n + 1);
        d.IsDirty.Should().BeFalse();
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Should().Be(d.Template);

        d.AddLine(new Point2(0, 10), new Point2(50, 10));
        d.IsDirty.Should().BeTrue();
        var again = svc.Save(d);
        again.Id.Should().Be(def.Id);
        doc.All<TitleBlockDefinition>().Should().ContainSingle();
        doc.Undo();
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Lines.Count.Should().Be(0);
        doc.Undo();
        doc.All<TitleBlockDefinition>().Should().BeEmpty();
        doc.Redo(); doc.Redo();
        doc.Get<TitleBlockDefinition>(def.Id)!.Template.Lines.Count.Should().Be(1);
    }

    [Fact]
    public void Save_refuses_invalid_templates_before_any_write()
    {
        var (doc, svc) = Rig();
        var d = svc.Open("");
        d.AddCell(NewCellKind.Field, new Point2(10, 10), "champ.inconnu");
        int n = doc.UndoHistory.Count;
        var act = () => svc.Save(d);
        act.Should().Throw<ArgumentException>().WithMessage("*champ inconnu*");
        doc.UndoHistory.Count.Should().Be(n);
        doc.All<TitleBlockDefinition>().Should().BeEmpty();
        d.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Save_refuses_an_identifier_taken_since_the_editor_was_opened()
    {
        var (doc, svc) = Rig();
        var a = svc.Open("");
        var b = svc.Open("");
        svc.Save(a);
        var act = () => svc.Save(b);
        act.Should().Throw<ArgumentException>().WithMessage("*déjà utilisé*");
        doc.All<TitleBlockDefinition>().Count().Should().Be(1);
    }

    [Fact]
    public void Exported_vtb_decodes_to_the_same_template_and_invalid_ones_are_refused()
    {
        var (_, svc) = Rig();
        var d = svc.Open("full");
        var bytes = svc.Export(d);
        TitleBlocks.TryDecode(bytes).Value.Should().Be(d.Template);
        d.SetSize(-1, 10);
        var act = () => svc.Export(d);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Available_fields_carry_real_values_variables_and_every_addressable_image()
    {
        var (doc, svc) = Rig();
        var mgr = new ProjectImageManager(doc);
        mgr.Add(ImageKit.PngHeader(40, 20), "client.png", "logo_client");
        using (var tx = doc.Begin("var")) { tx.Update(doc.Info! with { Client = "ACME", Settings = doc.Info.Settings.With("var.Atelier", "A3") }); tx.Commit(); }
        var fields = svc.AvailableFields();
        fields.Single(f => f.Field == "project.client").Value.Should().Be("ACME");
        fields.Single(f => f.Field == "var.Atelier").Value.Should().Be("A3");
        fields.Single(f => f.Field == "image.logo_client").Value.Should().Contain("40 × 20");
        fields.Should().Contain(f => f.Field == "image.logo");
        fields.Select(f => f.Field).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Preview_draws_each_named_image_in_its_own_frame()
    {
        var (doc, svc) = Rig();
        var mgr = new ProjectImageManager(doc);
        var a = mgr.Add(ImageKit.PngHeader(40, 20), "a.png", "societe");
        var b = mgr.Add(ImageKit.PngHeader(10, 10), "b.png", "certif");
        var d = svc.Open("");
        d.AddCell(NewCellKind.Image, new Point2(2, 2), "image.societe");
        var r2 = d.AddCell(NewCellKind.Image, new Point2(60, 2), "image.certif");
        d.AddCell(NewCellKind.Image, new Point2(30, 20), "image.absente");
        var imgs = svc.Preview(d.Template).OfType<DrawImage>().ToList();
        imgs.Select(i => i.Image.Id).Should().Equal(a.Id, b.Id);
        imgs[1].Box.X.Should().Be(d.Template.Cells[r2.Index].Box.X, "aperçu posé à l'origine, sans décalage");
    }
}
