using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>P24 : macros multi-folios, lien occurrence → macro et mise à jour, macros du projet modifiables, contacts successifs, répétition des bornes, pose sur fil annulable en une étape.</summary>
public class MacroP24Tests
{
    private static SymbolInstance AddSymbol(MacroEnv t, EntityId folio, string key, double x, double y, string? assignTo = null)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = t.Doc.Begin("symbole");
        tx.Add(s);
        if (assignTo != null) t.Tagging.AssignToComponent(new[] { s.Id }, assignTo); else t.Tagging.AutoTagInserted(s.Id);
        tx.Commit();
        return t.Doc.Get<SymbolInstance>(s.Id)!;
    }

    private static Wire AddWire(MacroEnv t, EntityId folio, params (double X, double Y)[] p)
    {
        var w = new Wire { Id = EntityId.New(), FolioId = folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };
        using var tx = t.Doc.Begin("fil");
        tx.Add(w);
        tx.Commit();
        return w;
    }

    private static EntityId SecondFolio(MacroEnv t) => new FolioService(t.Doc).Insert(t.Folio, true, "Deuxième").Id;

    // ---------- 1. macros multi-folios ----------

    [Fact]
    public void Macro_from_two_whole_folios_inserts_a_new_folio_in_one_undo_step_with_shared_equipment()
    {
        var t = new MacroEnv();
        var f2 = SecondFolio(t);
        var coil = AddSymbol(t, t.Folio, "iec.coil.contactor", 100, 100, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        AddSymbol(t, f2, "iec.contact.no", 100, 100, tag);
        AddWire(t, t.Folio, (100, 110), (100, 150));
        var r = t.Svc.CreateFromFolios(new[] { t.Folio, f2 }, new MacroDraft("duo"));
        r.IsOk.Should().BeTrue(r.Error);
        var macro = r.Value!;
        macro.IsMultiFolio.Should().BeTrue();
        macro.Pages.Select(p => p.Name).Should().Equal(t.Doc.Get<Folio>(t.Folio)!.Name, "Deuxième");
        macro.Fragment.Components.Should().HaveCount(1, "le composant partagé entre deux folios reste un seul équipement");
        MacroCodec.TryDecode(MacroCodec.Encode(macro)).Value!.Pages.Should().Equal(macro.Pages);

        var before = t.Snapshot();
        int steps = t.Doc.UndoHistory.Count;
        var res = t.Svc.Insert(macro, t.Folio, new Vector2(200, 0), 0, false);
        res.Ok.Should().BeTrue(res.Message);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        res.Warnings.Should().Contain(w => w.Contains("1 folio"));
        var folios = t.Doc.Folios.OrderBy(f => f.Number).ToList();
        folios.Should().HaveCount(3);
        folios.Select(f => f.Id).Should().ContainInOrder(t.Folio, folios[1].Id, f2);
        var newContact = t.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.contact.no" && s.FolioId == folios[1].Id);
        var newCoil = t.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.coil.contactor" && s.Position.X == 300);
        newCoil.FolioId.Should().Be(t.Folio);
        newContact.Position.Should().Be(new Point2(300, 100), "même décalage sur toutes les pages");
        newContact.ComponentId.Should().Be(newCoil.ComponentId, "bobine et contact forment un seul équipement neuf");
        t.Doc.Get<Component>(newCoil.ComponentId!.Value)!.Tag.Should().NotBe(tag, "repères recalculés");
        t.Doc.All<Component>().Should().HaveCount(2);
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Single_folio_macro_bytes_have_no_pages_member_and_hostile_pages_are_refused()
    {
        var starter = StarterMacros.Find(StarterMacros.DirectStarter)!;
        System.Text.Encoding.UTF8.GetString(MacroCodec.Encode(starter)).Should().NotContain("\"pages\"");
        var t = new MacroEnv();
        var f2 = SecondFolio(t);
        AddSymbol(t, t.Folio, "iec.coil.contactor", 100, 100, "K1");
        AddSymbol(t, f2, "iec.contact.no", 100, 100);
        var m = t.Svc.CreateFromFolios(new[] { t.Folio, f2 }, new MacroDraft("duo")).Value!;
        var json = System.Text.Encoding.UTF8.GetString(MacroCodec.Encode(m));
        var at = json.IndexOf("\"pages\"", StringComparison.Ordinal);
        var forged = json[..at] + json[at..].Replace(m.Pages[1].Folio.ToString(), EntityId.New().ToString());
        MacroCodec.TryDecode(System.Text.Encoding.UTF8.GetBytes(forged)).IsOk.Should().BeFalse("une entité visant un folio absent des pages");
        MacroRules.ValidatePages(m.Fragment, m.Pages.Add(m.Pages[0])).Should().NotBeNull();
    }

    [Fact]
    public void Folios_without_copyable_content_and_duplicates_are_refused()
    {
        var t = new MacroEnv();
        t.Svc.CreateFromFolios(new[] { t.Folio }, new MacroDraft("vide")).IsOk.Should().BeFalse();
        AddSymbol(t, t.Folio, "iec.coil.contactor", 100, 100, "K1");
        t.Svc.Create(new[] { new MacroSource(t.Folio, new[] { t.Doc.All<SymbolInstance>().First().Id }), new MacroSource(t.Folio, new[] { t.Doc.All<SymbolInstance>().First().Id }) },
            new MacroDraft("dup")).IsOk.Should().BeFalse();
    }

    // ---------- 2. occurrences liées et mise à jour ----------

    private static (MacroEnv T, Macro V1, MacroOccurrence Occ) LinkedOccurrence()
    {
        var t = new MacroEnv();
        AddSymbol(t, t.Folio, "iec.coil.contactor", 100, 100, "K1");
        AddWire(t, t.Folio, (100, 110), (100, 150));
        var v1 = t.Svc.Create(t.Folio, t.Doc.All<FolioEntity>().Select(e => e.Id).ToList(), new MacroDraft("bloc")).Value!;
        t.Svc.Insert(v1, t.Folio, new Vector2(100, 0), 0, false, link: true).Ok.Should().BeTrue();
        return (t, v1, t.Doc.All<MacroOccurrence>().Single());
    }

    [Fact]
    public void Linked_insertion_records_one_occurrence_and_an_unlinked_one_records_nothing()
    {
        var (t, v1, occ) = LinkedOccurrence();
        occ.Macro.Should().Be("bloc");
        occ.Fingerprint.Should().Be(MacroRules.Fingerprint(v1));
        occ.Offset.Should().Be(new Point2(100, 0));
        occ.Content.Should().HaveCountGreaterThan(2);
        occ.Keys.Should().NotBeEmpty();
        t.Svc.Insert(v1, t.Folio, new Vector2(300, 0), 0, false).Ok.Should().BeTrue();
        t.Doc.All<MacroOccurrence>().Should().HaveCount(1);
        MacroRules.Fingerprint(v1 with { Header = v1.Header with { Name = "autre", Description = "x" } }).Should().Be(occ.Fingerprint, "le nom et la description ne comptent pas");
    }

    [Fact]
    public void Update_replaces_the_content_keeps_tags_and_wire_numbers_in_one_undo_step()
    {
        var (t, v1, occ) = LinkedOccurrence();
        var placedCoil = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 200);
        var comp = t.Doc.Get<Component>(placedCoil.ComponentId!.Value)!;
        var placedWire = t.Doc.All<Wire>().Single(w => w.Points[0].X == 200);
        using (var tx = t.Doc.Begin("retouches"))
        {
            tx.Update(comp with { Tag = "KX", ArticleRef = "ART-1" });
            tx.Update(placedCoil with { Tag = "KX" });
            tx.Update(placedWire with { Number = "W9", NumberLocked = true });
            tx.Commit();
        }
        // nouvelle version : un texte de plus
        var text = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Position = new Point2(110, 140), Text = "nouveau" };
        using (var tx = t.Doc.Begin("texte")) { tx.Add(text); tx.Commit(); }
        var ids = t.Doc.All<FolioEntity>().Where(e => e.Id == text.Id || (e is SymbolInstance s && s.Position.X == 100) || (e is Wire w && w.Points[0].X == 100)).Select(e => e.Id).ToList();
        var v2 = t.Svc.Create(t.Folio, ids, new MacroDraft("bloc")).Value!;
        var occService = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog);
        occService.Outdated(v2).Should().Be(1);
        int steps = t.Doc.UndoHistory.Count;

        var report = occService.Update(v2);
        report.Updated.Should().Be(1);
        report.Skipped.Should().BeEmpty();
        t.Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
        var again = t.Doc.All<MacroOccurrence>().Single();
        again.Id.Should().Be(occ.Id);
        again.Fingerprint.Should().Be(MacroRules.Fingerprint(v2));
        var newCoil = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 200);
        var newComp = t.Doc.Get<Component>(newCoil.ComponentId!.Value)!;
        newComp.Tag.Should().Be("KX", "repère modifié à la main conservé");
        newComp.ArticleRef.Should().Be("ART-1", "article repris de l'ancien composant");
        t.Doc.All<Wire>().Single(w => w.Points[0].X == 200).Number.Should().Be("W9");
        t.Doc.All<TextItem>().Count(x => x.Text == "nouveau" && x.Position.X == 210).Should().Be(1, "le nouveau contenu est posé au même endroit");
        t.Doc.All<Component>().Should().HaveCount(2, "aucun composant orphelin");
        occService.Outdated(v2).Should().Be(0);
        occService.Update(v2).UpToDate.Should().Be(1);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1, "une mise à jour sans objet n'écrit rien");

        t.Doc.Undo();
        t.Doc.All<TextItem>().Count(x => x.Text == "nouveau").Should().Be(1, "seul le texte du dessin d'origine reste");
        t.Doc.All<MacroOccurrence>().Single().Fingerprint.Should().Be(occ.Fingerprint);
        t.Doc.All<Component>().Should().Contain(c => c.Tag == "KX");
    }

    [Fact]
    public void Occurrence_with_external_links_without_match_is_reported_and_left_untouched()
    {
        var (t, _, occ) = LinkedOccurrence();
        var placedCoil = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 200);
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(placedCoil.Id, "A1") }) };
        using (var tx = t.Doc.Begin("borne")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        // nouvelle version sans la bobine : aucune correspondance pour la liaison de la borne
        var text = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Position = new Point2(110, 140), Text = "seul" };
        using (var tx = t.Doc.Begin("texte")) { tx.Add(text); tx.Commit(); }
        var v2 = t.Svc.Create(t.Folio, new List<EntityId> { text.Id }, new MacroDraft("bloc")).Value!;
        var before = t.Snapshot();
        int steps = t.Doc.UndoHistory.Count;
        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);
        report.Updated.Should().Be(0);
        report.Skipped.Should().ContainSingle().Which.Occurrence.Should().Be(occ.Id);
        report.Skipped[0].Reason.Should().Contain("sans correspondance");
        t.Doc.UndoHistory.Count.Should().Be(steps);
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Occurrence_with_external_terminal_and_core_links_is_remapped_by_macro_key()
    {
        var (t, _, _) = LinkedOccurrence();
        var placedCoil = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 200);
        var placedWire = t.Doc.All<Wire>().Single(w => w.Points[0].X == 200);
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X9" };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(placedCoil.Id, "A1") }) };
        var cable = new Cable { Id = EntityId.New(), Tag = "W9" };
        var core = new CableCore { Id = EntityId.New(), CableId = cable.Id, From = new SymbolLink(placedCoil.Id, "A2"), Wire = placedWire.Id };
        using (var tx = t.Doc.Begin("liaisons")) { tx.Add(strip); tx.Add(term); tx.Add(cable); tx.Add(core); tx.Commit(); }
        var text = new TextItem { Id = EntityId.New(), FolioId = t.Folio, Position = new Point2(110, 140), Text = "nouveau" };
        using (var tx = t.Doc.Begin("texte")) { tx.Add(text); tx.Commit(); }
        var ids = t.Doc.All<FolioEntity>().Where(e => e.Id == text.Id || (e is SymbolInstance s && s.Position.X == 100) || (e is Wire w && w.Points[0].X == 100)).Select(e => e.Id).ToList();
        var v2 = t.Svc.Create(t.Folio, ids, new MacroDraft("bloc")).Value!;
        int steps = t.Doc.UndoHistory.Count;
        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(v2);
        report.Skipped.Should().BeEmpty();
        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.Contains("reportée"));
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var newCoil = t.Doc.All<SymbolInstance>().Single(s => s.Position.X == 200);
        newCoil.Id.Should().NotBe(placedCoil.Id);
        t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol.Should().Be(new SymbolLink(newCoil.Id, "A1"));
        var newWire = t.Doc.All<Wire>().Single(w => w.Points[0].X == 200);
        var movedCore = t.Doc.Get<CableCore>(core.Id)!;
        movedCore.From.Should().Be(new SymbolLink(newCoil.Id, "A2"));
        movedCore.Wire.Should().Be(newWire.Id);
        t.Doc.Undo();
        t.Doc.Get<Terminal>(term.Id)!.Levels[0]!.Symbol!.Symbol.Should().Be(placedCoil.Id);
    }

    [Fact]
    public void Update_reports_a_lost_external_connection_and_drops_a_link_whose_content_is_gone()
    {
        var (t, v1, _) = LinkedOccurrence();
        // un fil extérieur raccordé à la broche A2 de la bobine posée (200,110)
        AddWire(t, t.Folio, (200, 110), (200, 190));
        // nouvelle version sans fil : la bobine est inchangée, le raccordement tient (la broche reste au même endroit)
        var v2 = t.Svc.Create(t.Folio, t.Doc.All<SymbolInstance>().Where(s => s.Position.X == 100).Select(s => s.Id).ToList(), new MacroDraft("bloc")).Value!;
        var svc = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog);
        svc.Update(v2).Warnings.Should().NotContain(w => w.Contains("raccordement"));
        // version déplaçant la bobine : le raccordement extérieur est perdu et signalé
        var moved = v2 with { Fragment = v2.Fragment with { Items = v2.Fragment.Items.Select(e => (FolioEntity)e.Translate(new Vector2(0, 50))).ToValueList() } };
        var report = svc.Update(moved);
        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.Contains("raccordement"));
        // contenu supprimé à la main : le lien est retiré et signalé, sans exception
        foreach (var e in t.Doc.All<MacroOccurrence>().Single().Content.Select(t.Doc.Get).Where(e => e != null)) { _ = e; }
        using (var tx = t.Doc.Begin("effacement"))
        {
            foreach (var id in t.Doc.All<MacroOccurrence>().Single().Content.Where(c => t.Doc.Get(c) is Wire or SymbolInstance)) tx.Remove(id);
            foreach (var c in t.Doc.All<Component>().Where(c => !t.Doc.SymbolsOf(c.Id).Any()).ToList()) tx.Remove(c.Id);
            tx.Commit();
        }
        var gone = svc.Update(v1);
        gone.Skipped.Should().ContainSingle();
        t.Doc.All<MacroOccurrence>().Should().BeEmpty("lien retiré");
    }

    [Fact]
    public void Update_of_a_multi_folio_occurrence_reuses_its_folios_and_creates_the_missing_ones()
    {
        var t = new MacroEnv();
        var f2 = SecondFolio(t);
        var coil = AddSymbol(t, t.Folio, "iec.coil.contactor", 100, 100, "K1");
        AddSymbol(t, f2, "iec.contact.no", 100, 100, t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag);
        var duo = t.Svc.CreateFromFolios(new[] { t.Folio, f2 }, new MacroDraft("duo")).Value!;
        t.Svc.Insert(duo, t.Folio, new Vector2(200, 0), 0, false, link: true).Ok.Should().BeTrue();
        var occ = t.Doc.All<MacroOccurrence>().Single();
        occ.Folios.Should().HaveCount(2);
        // la nouvelle version n'a plus qu'un folio : le second folio de l'occurrence reste, vide, et c'est signalé
        var solo = t.Svc.Create(t.Folio, new[] { coil.Id }, new MacroDraft("duo")).Value!;
        var report = new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Update(solo);
        report.Updated.Should().Be(1);
        report.Warnings.Should().Contain(w => w.Contains("vide"));
        t.Doc.EntitiesOf(occ.Folios[1]).Should().BeEmpty();
        t.Doc.Folios.Should().HaveCount(3);
    }

    // ---------- 3. macros du projet : renommer, modifier ----------

    [Fact]
    public void Project_macro_is_replaced_and_renamed_in_place_keeping_its_entity_and_occurrences()
    {
        var (t, v1, occ) = LinkedOccurrence();
        var svc = new ProjectMacroService(t.Doc);
        svc.Save(v1, false).Should().BeNull();
        var id = t.Doc.All<ProjectMacro>().Single().Id;
        svc.Rename("bloc", "Bloc 2").Should().BeNull();
        t.Doc.All<ProjectMacro>().Single().Id.Should().Be(id, "même entité, jamais supprimée puis recréée");
        t.Doc.All<ProjectMacro>().Single().Name.Should().Be("Bloc 2");
        t.Doc.All<MacroOccurrence>().Single().Macro.Should().Be("Bloc 2");
        new MacroOccurrenceService(t.Doc, t.Svc, t.Catalog).Outdated(svc.Load("Bloc 2").Value!).Should().Be(0, "renommer ne rend pas l'occurrence obsolète");
        t.Doc.UndoName.Should().Contain("bloc");
        t.Doc.Undo();
        t.Doc.All<ProjectMacro>().Single().Name.Should().Be("bloc");
        t.Doc.All<MacroOccurrence>().Single().Macro.Should().Be("bloc");
        svc.Replace("bloc", v1 with { Header = v1.Header with { Name = "Autre" } }).Should().BeNull();
        svc.Save(StarterMacros.Find(StarterMacros.DirectStarter)!, false).Should().BeNull();
        svc.Rename("Autre", StarterMacros.DirectStarter.ToUpperInvariant()).Should().NotBeNull("nom déjà pris");
        svc.Rename("inconnue", "x").Should().NotBeNull();
        occ.Should().NotBeNull();
    }

    // ---------- 4. contacts successifs d'une bobine ----------

    private static ToolContext Ctx(MacroEnv t, out Selection selection)
    {
        var index = new SceneIndex(t.Doc, t.Catalog);
        var snapper = new Snapper(t.Doc, index);
        selection = new Selection();
        selection.Attach(t.Doc);
        return new ToolContext(t.Doc, selection, index, snapper, t.Folio) { Zoom = 3, Tagging = t.Tagging };
    }

    private static void Click(Tool tool, double x, double y)
    {
        var p = new PointerInfo(new Point2(x, y));
        tool.PointerMove(p); tool.PointerDown(p); tool.PointerUp(p);
    }

    [Fact]
    public void Successive_contacts_of_a_coil_get_ranked_pin_labels_without_touching_the_symbol_definition()
    {
        var t = new MacroEnv();
        var coil = AddSymbol(t, t.Folio, "iec.coil.contactor", 20, 20, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        var ctx = Ctx(t, out _);
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 100, 100);
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 140, 100);
        Click(new InsertSymbolTool(ctx, "iec.contact.nc", tag), 180, 100);
        var contacts = t.Doc.All<SymbolInstance>().Where(s => s.SymbolKey.StartsWith("iec.contact", StringComparison.Ordinal)).OrderBy(s => s.Position.X).ToList();
        string Labels(SymbolInstance s) => string.Join("-", PinLabelOverrides.Apply(t.Catalog.Find(s.SymbolKey)!, s).ConnectionPoints.Select(p => p.Label));
        Labels(contacts[0]).Should().Be("13-14", "premier contact : libellés de la définition");
        contacts[0].Attributes.Should().BeEmpty();
        Labels(contacts[1]).Should().Be("23-24");
        Labels(contacts[2]).Should().Be("31-32");
        t.Catalog.Find("iec.contact.no")!.ConnectionPoints.Select(p => p.Label).Should().Equal("13", "14");
        var xref = LammeCAD.Domain.CrossRef.CrossReferenceEngine.Build(t.Doc.Entities.ToList(), t.Catalog).ForSymbol(coil.Id)!;
        xref.Contacts.SelectMany(c => c.Pins).Should().Contain(new[] { "13", "14", "23", "24", "31", "32" });
        t.Doc.UndoHistory.Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_contact_added_after_deleting_a_middle_one_takes_the_free_rank_never_a_duplicate()
    {
        var t = new MacroEnv();
        var coil = AddSymbol(t, t.Folio, "iec.coil.contactor", 20, 20, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        var ctx = Ctx(t, out _);
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 100, 100);
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 140, 100);
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 180, 100);
        var middle = t.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.contact.no").OrderBy(s => s.Position.X).ElementAt(1);
        using (var tx = t.Doc.Begin("suppr")) { tx.Remove(middle.Id); tx.Commit(); }
        Click(new InsertSymbolTool(ctx, "iec.contact.no", tag), 220, 100);
        var labels = t.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.contact.no")
            .Select(s => string.Join("-", PinLabelOverrides.Apply(t.Catalog.Find(s.SymbolKey)!, s).ConnectionPoints.Select(p => p.Label))).ToList();
        labels.Should().OnlyHaveUniqueItems().And.Contain("23-24", "le rang libéré est repris");
    }

    [Fact]
    public void Power_contacts_follow_each_other_by_pole_pairs()
    {
        var t = new MacroEnv();
        var coil = AddSymbol(t, t.Folio, "iec.coil.contactor", 20, 20, "K1");
        var tag = t.Doc.Get<Component>(coil.ComponentId!.Value)!.Tag;
        var ctx = Ctx(t, out _);
        Click(new InsertSymbolTool(ctx, "iec.relay.contact_power_1p", tag), 100, 100);
        Click(new InsertSymbolTool(ctx, "iec.relay.contact_power_1p", tag), 140, 100);
        var second = t.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.relay.contact_power_1p").OrderBy(s => s.Position.X).Last();
        PinLabelOverrides.Apply(t.Catalog.Find(second.SymbolKey)!, second).ConnectionPoints.Select(p => p.Label).Should().Equal("3", "4");
    }

    // ---------- 7. pose sur fil et numérotation : une seule étape ----------

    [Fact]
    public void Wire_cut_and_wire_renumbering_are_one_undo_step()
    {
        var t = new MacroEnv();
        AddWire(t, t.Folio, (100, 50), (100, 150));
        var ctx = Ctx(t, out _);
        ctx.AutoNumberWires = true;
        int steps = t.Doc.UndoHistory.Count;
        Click(new InsertSymbolTool(ctx, "iec.contact.no"), 100, 100);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.All<Wire>().Should().HaveCount(2).And.OnlyContain(w => !string.IsNullOrEmpty(w.Number), "fils numérotés dans la même étape");
        t.Doc.Undo();
        t.Doc.All<Wire>().Should().ContainSingle().Which.Number.Should().BeNull();
        t.Doc.All<SymbolInstance>().Should().BeEmpty();
    }

    // ---------- 5. répétition : numéros de bornes ----------

    [Fact]
    public void Repeat_copies_the_terminals_of_the_fragment_with_incremented_numbers()
    {
        var t = new MacroEnv();
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var s1 = AddSymbol(t, t.Folio, "iec.terminal.single", 100, 100);
        var s2 = AddSymbol(t, t.Folio, "iec.terminal.single", 120, 100);
        var pe = AddSymbol(t, t.Folio, "iec.terminal.single", 140, 100);
        Terminal Term(string n, SymbolInstance s) => new() { Id = EntityId.New(), StripId = strip.Id, Number = n, Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(s.Id, "1") }) };
        var existing = new[] { Term("1", s1), Term("2", s2), Term("PE", pe) };
        using (var tx = t.Doc.Begin("bornes")) { tx.Add(strip); foreach (var x in existing) tx.Add(x); tx.Commit(); }
        var other = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "4" };
        using (var tx = t.Doc.Begin("autre")) { tx.Add(other); tx.Commit(); }

        var res = t.Clip.Repeat(t.Folio, new[] { s1.Id, s2.Id, pe.Id }, 2, new Vector2(0, 40));
        res.Ok.Should().BeTrue(res.Message);
        var numbers = t.Doc.All<Terminal>().Where(x => x.StripId == strip.Id).Select(x => x.Number).ToList();
        numbers.Count.Should().Be(4 + 6, "chaque borne est reproduite à chaque copie");
        // 1 → 2 occupé → 3 ; 2 → 3 pris par la copie précédente → 5 (4 occupé) ; copie 2 : 1 → 6, 2 → 7
        numbers.Where(n => n.Length > 0 && n != "PE").Should().OnlyHaveUniqueItems();
        numbers.Count(n => n == "").Should().Be(2, "PE : pas de chiffre final, copies sans numéro");
        res.Warnings.Should().Contain(w => w.Contains("sans numéro"));
        res.Warnings.Should().NotContain(w => w.Contains("lien"), "les niveaux de bornes sont reproduits, pas perdus");
        t.Doc.All<Terminal>().Where(x => x.StripId == strip.Id && x.Levels.Any(l => l.Symbol != null && res.Pasted.Contains(l.Symbol.Symbol))).Should().HaveCount(6);
    }

    [Theory]
    [InlineData("5", "6")]
    [InlineData("12B", "")]
    [InlineData("PE", "")]
    [InlineData("", "")]
    [InlineData("X-9", "X-10")]
    public void Next_terminal_number_increments_the_trailing_integer(string number, string expected)
    {
        LammeCAD.Application.Clipboard.ClipboardService.NextTerminalNumber(number, new HashSet<string>()).Should().Be(expected);
    }
}
