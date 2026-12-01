using FluentAssertions;
using LammeCAD.Application.Projects;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P14 L4-a [CRITIQUE] : propriétés du projet = 1 transaction, refus sans ChangeSet, plan périmé (A5).</summary>
public class ProjectPropertiesServiceTests
{
    private static ValueMap Map(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));

    private static (LammeCAD.Application.Documents.ProjectDocument Doc, ProjectPropertiesService Svc) Rig()
    {
        var doc = LammeCAD.Application.Documents.ProjectDocument.CreateNew("T");
        using (var tx = doc.Begin("seed")) { tx.Update(doc.Info! with { Settings = Map(("tag.pattern", "=A")) }); tx.Commit(); }
        return (doc, new ProjectPropertiesService(doc));
    }

    private static ProjectProperties Of(ProjectInfo i, string? name = null, ValueMap? settings = null) =>
        new(name ?? i.Name, i.Client, i.Job, i.Standard, i.Language, settings ?? i.Settings);

    private static Dictionary<EntityId, string> Snap(LammeCAD.Application.Documents.ProjectDocument d) => d.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void Valid_change_is_one_named_undo_step_and_undo_restores_state()
    {
        var (doc, svc) = Rig();
        var before = Snap(doc);
        int steps = doc.UndoHistory.Count;
        var plan = svc.Plan(Of(doc.Info!, "Renommé", Map((ProjectKeys.Author, "Moi"))));
        svc.Apply(plan).Should().BeTrue();
        doc.UndoHistory.Count.Should().Be(steps + 1);
        doc.UndoHistory[^1].Name.Should().Be("Propriétés du projet");
        doc.Info!.Name.Should().Be("Renommé");
        doc.Info.Settings["tag.pattern"].Should().Be("=A", "clés étrangères préservées");
        doc.Info.Settings[ProjectKeys.Author].Should().Be("Moi");
        doc.Undo();
        Snap(doc).Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\u0007")]
    public void Refused_plan_writes_nothing(string name)
    {
        var (doc, svc) = Rig();
        int steps = doc.UndoHistory.Count;
        var plan = svc.Plan(Of(doc.Info!, name));
        plan.IsRefused.Should().BeTrue();
        var act = () => svc.Apply(plan);
        act.Should().Throw<InvalidOperationException>();
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Identical_plan_produces_no_changeset()
    {
        var (doc, svc) = Rig();
        int steps = doc.UndoHistory.Count;
        svc.Apply(svc.Plan(Of(doc.Info!))).Should().BeFalse();
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Stale_plan_throws_and_writes_nothing()
    {
        var (doc, svc) = Rig();
        var plan = svc.Plan(Of(doc.Info!, "A"));
        using (var tx = doc.Begin("autre")) { tx.Update(doc.Info! with { Client = "Autre" }); tx.Commit(); }
        int steps = doc.UndoHistory.Count;
        var act = () => svc.Apply(plan);
        act.Should().Throw<StalePlanException>();
        doc.UndoHistory.Count.Should().Be(steps);
        doc.Info!.Name.Should().Be("T");
    }

    [Fact]
    public void Plan_is_stale_when_revision_changed_even_if_info_is_equal()
    {
        var (doc, svc) = Rig();
        var plan = svc.Plan(Of(doc.Info!, "A"));
        var folio = new Folio { Id = EntityId.New() };
        using (var tx = doc.Begin("autre")) { tx.Add(folio); tx.Commit(); }
        var act = () => svc.Apply(plan);
        act.Should().Throw<StalePlanException>();
    }

    [Fact]
    public void Standard_read_from_file_survives_reload_unchanged()
    {
        var doc = LammeCAD.Application.Documents.ProjectDocument.CreateNew("T");
        var loaded = doc.Entities.Select(e => e is ProjectInfo p ? p with { Standard = "XYZ" } : e).ToList();
        var d2 = new LammeCAD.Application.Documents.ProjectDocument();
        d2.Load(loaded);
        d2.Info!.Standard.Should().Be("XYZ");
        var svc = new ProjectPropertiesService(d2);
        svc.Apply(svc.Plan(Of(d2.Info, "N"))).Should().BeTrue();
        d2.Info.Standard.Should().Be("XYZ");
    }

    [Fact]
    public void NewFolio_defaults_flow_from_applied_settings()
    {
        var (doc, svc) = Rig();
        svc.Apply(svc.Plan(Of(doc.Info!, settings: Map((ProjectKeys.FolioWidth, "594"))))).Should().BeTrue();
        ProjectDefaults.NewFolio(doc.Info, EntityId.New(), "F", 2).Width.Should().Be(594);
    }

    [Fact]
    public void Throws_when_document_has_no_project_info()
    {
        var doc = new LammeCAD.Application.Documents.ProjectDocument();
        var act = () => new ProjectPropertiesService(doc).Plan(new ProjectProperties("A", "", "", "IEC", "fr", ValueMap.Empty));
        act.Should().Throw<InvalidOperationException>();
    }
}
