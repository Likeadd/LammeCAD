using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Printing;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Macros;
using LammeCAD.TestSupport;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Revue P26 : B2 (liaison de macro non ambiguë), M1 (choix de garde), M5 (images et éditeur de cartouche), m1, m2, m5, m6.</summary>
public class ReviewP26FixTests
{
    // ---------- B2 ----------

    private static SymbolInstance AddSymbol(MacroEnv t, string key, double x, double y, string? tag = null)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = t.Doc.Begin("s");
        tx.Add(s);
        if (tag != null) t.Tagging.AssignToComponent(new[] { s.Id }, tag); else t.Tagging.AutoTagInserted(s.Id);
        tx.Commit();
        return t.Doc.Get<SymbolInstance>(s.Id)!;
    }

    [Fact]
    public void Link_is_not_moved_to_a_new_symbol_of_the_same_type()
    {
        var t = new MacroEnv();
        var coil = AddSymbol(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddSymbol(t, "iec.contact.no", 100, 200, tag);
        AddSymbol(t, "iec.contact.no", 100, 300, tag);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var a = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 300 && s.Position.Y == 200);
        var pin = t.Catalog.Find("iec.contact.no")!.ConnectionPoints[0].Id;
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(a.Id, pin) }) };
        using (var tx = t.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        AddSymbol(t, "iec.contact.no", 100, 150, tag);   // v2 : un contact du même équipement AU-DESSUS des deux autres
        var ids = t.Doc.All<FolioEntity>().Where(e => e is SymbolInstance s && s.Position.X == 100).Select(e => e.Id).ToList();
        var v2 = t.Svc.Create(t.Folio, ids, new MacroDraft("bloc")).Value!;
        var before = t.Snapshot();
        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);

        // identité stable (clés « E: ») : la liaison suit le contact rejoué (Y = 200), jamais le rang
        report.Updated.Should().Be(1);
        var linked = t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!;
        t.Doc.Get<SymbolInstance>(linked.Symbol)!.Position.Should().Be(new Point2(300, 200), "une liaison reportée suit le contact rejoué, jamais le rang");

        // occurrence sans clés d'identité (posée avant elles) : la correspondance par rang reste ambiguë, l'occurrence est refusée, intacte
        t.Doc.Undo();
        t.Snapshot().Should().BeEquivalentTo(before);
        var occ = t.Doc.All<MacroOccurrence>().Single();
        using (var tx = t.Doc.Begin("ancienne"))
        {
            tx.Update(occ with { Keys = new ValueMap(occ.Keys.Where(kv => !kv.Key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal))) });
            tx.Commit();
        }
        before = t.Snapshot();
        report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);
        report.Skipped.Should().ContainSingle("la correspondance par rang est ambiguë : l'occurrence est refusée, intacte");
        t.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Link_is_kept_when_the_new_version_changes_nothing_for_that_symbol()
    {
        var t = new MacroEnv();
        var coil = AddSymbol(t, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddSymbol(t, "iec.contact.no", 100, 200, tag);
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var a = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 300 && s.Position.Y == 200);
        var pin = t.Catalog.Find("iec.contact.no")!.ConnectionPoints[0].Id;
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(a.Id, pin) }) };
        using (var tx = t.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        // v2 : même contenu plus un texte (aucun symbole ajouté ni déplacé)
        using (var tx = t.Doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "v2", Position = new Point2(100, 50) }); tx.Commit(); }
        var ids = t.Doc.All<FolioEntity>().Where(e => e.FolioId == t.Folio && (e is TextItem || (e is SymbolInstance s && s.Position.X == 100))).Select(e => e.Id).ToList();
        var v2 = t.Svc.Create(t.Folio, ids, new MacroDraft("bloc")).Value!;
        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);
        report.Updated.Should().Be(1);
        var linked = t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!;
        t.Doc.Get<SymbolInstance>(linked.Symbol)!.Position.Should().Be(new Point2(300, 200));
    }

    // ---------- M1 ----------

    [Fact]
    public void Replace_chosen_for_a_manual_cover_does_not_delete_a_hand_edited_generated_cover_detached_afterwards()
    {
        var p = new EndFolioProject();
        var svc = new DossierService(p.Service);
        svc.Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30"));
        var cover = p.GroupFolios("cover").Single();
        using (var tx = p.Doc.Begin("retouche"))
        {
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = cover.Id, Text = "Retouche B", Position = new(10, 10) });
            tx.Commit();
        }
        p.MakeLegacyAndEdit(cover.Id);   // seul un folio ancien retouché bloque encore la mise à jour
        var manual = new FolioService(p.Doc).Insert(cover.Id, true, "Garde perso");
        using (var tx = p.Doc.Begin("kind")) { tx.Update(p.Doc.Get<Folio>(manual.Id)! with { Kind = FolioKind.Cover }); tx.Commit(); }

        var request = new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30");
        var presented = svc.PendingCovers(request).Select(f => f.Id).ToHashSet();
        presented.Should().BeEquivalentTo(new[] { manual.Id });
        request = request with { Cover = CoverChoice.Replace, CoverIds = presented };
        svc.Generate(request).Result.IsRefused.Should().BeTrue("la garde retouchée est modifiée à la main");

        request = request with { Detach = true };
        svc.PendingCovers(request).Should().HaveCount(2);
        var act = () => svc.Generate(request);
        act.Should().Throw<InvalidOperationException>("la garde détachée ensuite n'a pas été présentée : elle redemande");
        p.Doc.All<TextItem>().Should().Contain(t => t.Text == "Retouche B");

        var both = request with { CoverIds = svc.PendingCovers(request).Select(f => f.Id).ToHashSet() };
        svc.Generate(both);
        p.Doc.All<TextItem>().Should().NotContain(t => t.Text == "Retouche B", "choix explicite pour les deux gardes");
    }

    // ---------- M5, m5, m6 ----------

    [Fact]
    public void Renaming_an_image_while_the_designer_is_open_keeps_the_reference()
    {
        var doc = ProjectDocument.CreateNew("P");
        var mgr = new ProjectImageManager(doc);
        var img = mgr.Add(ImageKit.PngHeader(40, 20), "client.png", "client");
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("full");
        d.AddCell(NewCellKind.Image, new Point2(150, 2), "image.client");
        svc.Save(d);
        mgr.Rename(img.Id, "client2");
        d.Nudge(1, 0);
        svc.Save(d);
        mgr.List().Single().UsedBy.Should().NotBeEmpty("la cellule désigne l'image renommée");
        d.Template.Cells.Should().Contain(c => c.Field == "image.client2");
    }

    [Fact]
    public void Save_refuses_a_cell_naming_an_unknown_image()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("full");
        d.AddCell(NewCellKind.Image, new Point2(150, 2), "image.absent");
        var act = () => svc.Save(d);
        act.Should().Throw<ArgumentException>().WithMessage("*absente*");
    }

    [Fact]
    public void An_image_used_by_the_open_designer_cannot_be_removed_until_it_is_closed()
    {
        var doc = ProjectDocument.CreateNew("P");
        var mgr = new ProjectImageManager(doc);
        var img = mgr.Add(ImageKit.PngHeader(40, 20), "client.png", "client");
        var d = new TitleBlockDesignService(doc).Open("full");
        d.AddCell(NewCellKind.Image, new Point2(150, 2), "image.client");   // non enregistrée
        var act = () => mgr.Remove(img.Id);
        act.Should().Throw<InvalidOperationException>();
        d.Close();
        mgr.Remove(img.Id);
        doc.All<ImageAsset>().Should().BeEmpty();
    }

    [Fact]
    public void Adding_during_a_drag_is_refused()
    {
        var d = new TitleBlockDesignService(ProjectDocument.CreateNew("P")).Open("full");
        var r = d.AddCell(NewCellKind.Label, new Point2(5, 5));
        d.BeginDrag(new DesignHit(r, DesignHandle.Body), new Point2(5, 5));
        var count = d.Template.Cells.Count;
        var act = () => d.AddCell(NewCellKind.Label, new Point2(9, 9));
        act.Should().Throw<InvalidOperationException>();
        d.AddLine(new Point2(0, 0), new Point2(10, 0)).Should().BeNull();
        d.AddFrame(new Point2(0, 0), new Point2(10, 10)).Should().Be(0);
        d.Template.Cells.Count.Should().Be(count);
    }

    [Fact]
    public void Work_can_be_saved_as_new_after_the_definition_was_removed()
    {
        var doc = ProjectDocument.CreateNew("P");
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("full");
        svc.Save(d);
        doc.Undo();   // annulation de la création de la définition
        var refused = () => svc.Save(d);
        refused.Should().Throw<InvalidOperationException>();
        var saved = svc.Save(d, asNew: true);
        doc.All<TitleBlockDefinition>().Should().ContainSingle(x => x.Id == saved.Id);
        d.DefinitionId.Should().Be(saved.Id);
    }

    // ---------- m1 ----------

    [Fact]
    public void Reducing_the_plates_through_the_form_prunes_orphan_attributes()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet() with { Plates = 3, Doors = 1 };
        env.Add(enc);
        env.Cmd.SetPlateSize(enc.Id, 3, 400, 300);
        env.Cmd.SetSheetLink(enc.Id, LayoutFace.MountingPlate, 3, new Point2(100, 100));
        var current = env.Get<Enclosure>(enc.Id);
        env.Cmd.EditEnclosure(current with { Plates = 2 });
        var after = env.Get<Enclosure>(enc.Id);
        after.Plates.Should().Be(2);
        after.Attributes.Keys.Should().NotContain(k => k.EndsWith(".3"));
    }

    // ---------- m2 ----------

    [Fact]
    public void A_link_point_outside_a_reduced_plate_is_ignored()
    {
        var enc = Cabinet() with { Plates = 2, Doors = 1 };
        var linked = enc with { Attributes = ValueMap.Empty.With("link.P.2", "350;250") };
        SheetLinks.Get(linked, LayoutFace.MountingPlate, 2).Should().Be(new Point2(350, 250));
        var reduced = linked with { Attributes = linked.Attributes.With(Enclosure.PlateSizeKey + "2", "300;200") };
        SheetLinks.Get(reduced, LayoutFace.MountingPlate, 2).Should().BeNull("le point est hors de la plaque réduite");
    }
}
