using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class TitleBlockServiceTests
{
    private static TitleBlockTemplate Custom(string id = "perso") => new(id, 100, 20, 10, 10,
        ValueList.Of(new Rect2(0, 10, 100, 0)),
        ValueList.Of(new TitleBlockCell(new Rect2(2, 8, 0, 0), "Lieu : ", "var.Lieu", 3, false, TextAnchor.BottomLeft, 20)));

    private static (ProjectDocument Doc, PrintService Svc) Rig(int folios = 3)
    {
        var doc = ProjectDocument.CreateNew("P");
        using (var tx = doc.Begin("folios"))
        {
            for (int i = 2; i <= folios; i++) tx.Add(new Folio { Id = EntityId.New(), Name = "Folio " + i, Number = i });
            tx.Commit();
        }
        return (doc, new PrintService(doc, new InMemorySymbolCatalog()));
    }

    private static (ProjectDocument Doc, PrintService Svc, TitleBlockDefinition Def) RigWithDef()
    {
        var (doc, svc) = Rig();
        svc.ApplyTitleBlock(svc.PlanImportTitleBlock(TitleBlocks.Encode(Custom())));
        return (doc, svc, doc.All<TitleBlockDefinition>().Single());
    }

    [Fact]
    public void B3_import_valid_is_one_undo_step_and_usable()
    {
        var (doc, svc) = Rig();
        int n = doc.UndoHistory.Count;
        var plan = svc.PlanImportTitleBlock(TitleBlocks.Encode(Custom()));
        plan.Refusals.Should().BeEmpty();
        doc.UndoHistory.Count.Should().Be(n);              // plan pur
        svc.ApplyTitleBlock(plan).Should().Be(1);
        doc.UndoHistory.Count.Should().Be(n + 1);
        svc.Definitions.Should().ContainSingle(d => d.Template.Id == "perso");
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { doc.Folios.First().Id }, "perso"));
        svc.Drawing(doc.Folios.First()).Items.OfType<DrawText>().Select(t => t.Text).Should().Contain("Lieu : ");
        doc.Undo(); doc.Undo(); doc.All<TitleBlockDefinition>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("{\"format\":\"lammecad.titleblock\",\"version\":3,\"template\":{}}")]
    [InlineData("pas du json")]
    public void B3_refused_import_writes_nothing(string text)
    {
        var (doc, svc) = Rig();
        int rev = doc.Revision;
        var plan = svc.PlanImportTitleBlock(System.Text.Encoding.UTF8.GetBytes(text));
        plan.Refusals.Should().NotBeEmpty();
        FluentActions.Invoking(() => svc.ApplyTitleBlock(plan)).Should().Throw<InvalidOperationException>();
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void B3_reserved_oversized_and_duplicate_ids_are_refused()
    {
        var (doc, svc, _) = RigWithDef();
        int rev = doc.Revision;
        svc.PlanImportTitleBlock(TitleBlocks.Encode(Custom("standard"))).Refusals.Should().NotBeEmpty();
        svc.PlanImportTitleBlock(TitleBlocks.Encode(Custom("perso"))).Refusals.Should().ContainSingle(m => m.Contains("existe déjà"));
        svc.PlanImportTitleBlock(new byte[300 * 1024]).Refusals.Should().NotBeEmpty();
        svc.PlanImportTitleBlock(TitleBlocks.Encode(Custom() with { Id = "x", Cells = Enumerable.Repeat(Custom().Cells[0], 201).ToValueList() })).Refusals.Should().NotBeEmpty();
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void B1_assign_to_one_folio_is_one_undo_step_and_blank_follows_project()
    {
        var (doc, svc) = Rig();
        var f2 = doc.Folios.ElementAt(1);
        int n = doc.UndoHistory.Count;
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { f2.Id }, "extended")).Should().Be(1);
        doc.UndoHistory.Count.Should().Be(n + 1);
        doc.Get<Folio>(f2.Id)!.Properties[TitleBlocks.FolioSettingTemplate].Should().Be("extended");
        svc.Drawing(doc.Folios.First()).Items.OfType<DrawText>().Select(t => t.Text).Should().NotContain("Dessiné");
        svc.Drawing(doc.Get<Folio>(f2.Id)!).Items.OfType<DrawText>().Select(t => t.Text).Should().Contain("Dessiné");
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { f2.Id }, "")).Should().Be(1);
        doc.Get<Folio>(f2.Id)!.Properties.ContainsKey(TitleBlocks.FolioSettingTemplate).Should().BeFalse();
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { f2.Id }, "")).Should().Be(0);   // inchangé : aucun ChangeSet
        doc.UndoHistory.Count.Should().Be(n + 2);
    }

    [Fact]
    public void Assign_unknown_id_is_refused_and_oversized_template_warns()
    {
        var (doc, svc) = Rig();
        svc.PlanFolioTitleBlock(new[] { doc.Folios.First().Id }, "inconnu").Refusals.Should().NotBeEmpty();
        svc.PlanFolioTitleBlock(new[] { EntityId.New() }, "standard").Refusals.Should().NotBeEmpty();
        var big = Custom("grand") with { Width = 500 };
        svc.ApplyTitleBlock(svc.PlanImportTitleBlock(TitleBlocks.Encode(big)));
        svc.PlanFolioTitleBlock(new[] { doc.Folios.First().Id }, "grand").Warnings.Should().ContainSingle();
    }

    [Fact]
    public void B2_variables_project_and_folio_one_undo_step_each()
    {
        var (doc, svc, _) = RigWithDef();
        var folios = doc.Folios.ToList();
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(folios.Select(f => f.Id).ToList(), "perso"));
        int n = doc.UndoHistory.Count;
        svc.ApplyTitleBlock(svc.PlanVariables(null, new Dictionary<string, string> { ["Lieu"] = " Lyon " })).Should().Be(1);
        svc.ApplyTitleBlock(svc.PlanVariables(folios[2].Id, new Dictionary<string, string> { ["Lieu"] = "Paris" })).Should().Be(1);
        doc.UndoHistory.Count.Should().Be(n + 2);
        string Lieu(int i) => svc.Drawing(doc.Get<Folio>(folios[i].Id)!).Items.OfType<DrawText>().Single(t => t.Text.StartsWith("Lieu")).Text;
        Lieu(0).Should().Be("Lieu : Lyon"); Lieu(1).Should().Be("Lieu : Lyon"); Lieu(2).Should().Be("Lieu : Paris");
        doc.Undo(); Lieu(2).Should().Be("Lieu : Lyon");
        svc.ApplyTitleBlock(svc.PlanVariables(null, new Dictionary<string, string> { ["Lieu"] = "  " }));
        doc.Info!.Settings.ContainsKey("var.Lieu").Should().BeFalse();
    }

    [Theory]
    [InlineData("a b", "x")]
    [InlineData("", "x")]
    [InlineData("é", "x")]
    [InlineData("Ok", "a\nb")]
    public void Invalid_variables_are_refused_without_changeset(string name, string value)
    {
        var (doc, svc) = Rig();
        int rev = doc.Revision;
        var plan = svc.PlanVariables(null, new Dictionary<string, string> { [name] = value });
        plan.Refusals.Should().NotBeEmpty();
        FluentActions.Invoking(() => svc.ApplyTitleBlock(plan)).Should().Throw<InvalidOperationException>();
        doc.Revision.Should().Be(rev);
        svc.PlanVariables(null, new Dictionary<string, string> { ["Ok"] = new string('x', 257) }).Refusals.Should().NotBeEmpty();
        svc.PlanVariables(EntityId.New(), new Dictionary<string, string> { ["Ok"] = "x" }).Refusals.Should().NotBeEmpty();
    }

    [Fact]
    public void B5_delete_referenced_definition_is_refused_listing_folios()
    {
        var (doc, svc, def) = RigWithDef();
        var f2 = doc.Folios.ElementAt(1);
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { f2.Id }, "perso"));
        var plan = svc.PlanDeleteTitleBlock(def.Id);
        plan.Refusals.Should().ContainSingle(m => m.Contains("Folio 2"));
        FluentActions.Invoking(() => svc.ApplyTitleBlock(plan)).Should().Throw<InvalidOperationException>();
        svc.ApplyTitleBlock(svc.PlanFolioTitleBlock(new[] { f2.Id }, ""));
        svc.SetTitleBlock(svc.Definitions[0].Template, new Dictionary<string, string>());          // projet -> perso
        svc.PlanDeleteTitleBlock(def.Id).Refusals.Should().ContainSingle(m => m.Contains("projet"));
        svc.SetTitleBlock(TitleBlocks.Standard, new Dictionary<string, string>());
        int n = doc.UndoHistory.Count;
        svc.ApplyTitleBlock(svc.PlanDeleteTitleBlock(def.Id)).Should().Be(1);
        doc.UndoHistory.Count.Should().Be(n + 1);
        svc.Definitions.Should().BeEmpty();
        doc.Undo(); svc.Definitions.Should().HaveCount(1);
    }

    [Fact]
    public void Stale_plan_is_refused_and_writes_nothing()
    {
        var (doc, svc) = Rig();
        var plan = svc.PlanVariables(null, new Dictionary<string, string> { ["Lieu"] = "Lyon" });
        svc.ApplyTitleBlock(svc.PlanVariables(null, new Dictionary<string, string> { ["Lieu"] = "Paris" }));
        int rev = doc.Revision;
        FluentActions.Invoking(() => svc.ApplyTitleBlock(plan)).Should().Throw<StalePlanException>();
        doc.Revision.Should().Be(rev);
        doc.Info!.Settings["var.Lieu"].Should().Be("Paris");
    }

    [Fact]
    public void Export_then_import_gives_equal_template()
    {
        var (doc, svc, def) = RigWithDef();
        var bytes = svc.ExportTitleBlock("perso");
        svc.ApplyTitleBlock(svc.PlanDeleteTitleBlock(def.Id));
        svc.ApplyTitleBlock(svc.PlanImportTitleBlock(bytes));
        svc.Definitions.Single().Template.Should().Be(Custom());
        svc.ExportTitleBlock("extended").Should().NotBeEmpty();
        FluentActions.Invoking(() => svc.ExportTitleBlock("zzz")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Document_validation_rejects_bad_definitions_folio_properties_and_duplicates()
    {
        var (doc, _) = Rig();
        TitleBlockDefinition D(string id) => new() { Id = EntityId.New(), Name = id, Template = Custom(id) };
        FluentActions.Invoking(() => { using var tx = doc.Begin("x"); tx.Add(D("standard")); }).Should().Throw<ArgumentException>();
        using (var tx = doc.Begin("ok")) { tx.Add(D("a")); tx.Commit(); }
        FluentActions.Invoking(() => { using var tx = doc.Begin("x"); tx.Add(D("a")); }).Should().Throw<InvalidOperationException>();
        var f = doc.Folios.First();
        FluentActions.Invoking(() => { using var tx = doc.Begin("x"); tx.Update(f with { Properties = f.Properties.With(new string('k', 65), "v") }); }).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => { using var tx = doc.Begin("x"); tx.Update(f with { Properties = f.Properties.With("k", new string('v', 257)) }); }).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => { using var tx = doc.Begin("x"); tx.Update(f with { Properties = f.Properties.With("k", "a\tb") }); }).Should().Throw<ArgumentException>();
        var all = doc.Entities.Concat(new[] { D("a") }).ToList();
        FluentActions.Invoking(() => new ProjectDocument().Load(all)).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void B7_legacy_project_without_new_fields_loads_and_draws_standard()
    {
        var doc = new ProjectDocument();
        doc.Load(new Entity[] { new ProjectInfo { Id = EntityId.New() }, new Folio { Id = EntityId.New() } });
        var svc = new PrintService(doc, new InMemorySymbolCatalog());
        svc.Definitions.Should().BeEmpty();
        TitleBlocks.Resolve(doc.Info, doc.Folios.First(), svc.Definitions).Should().Be(TitleBlocks.Standard);
    }
}
