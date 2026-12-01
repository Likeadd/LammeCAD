using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Macros;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P23 : macros embarquées dans le fichier projet (entité <see cref="ProjectMacro"/>) : aller-retour, fichier forgé refusé.</summary>
public class ProjectMacroPersistenceTests
{
    private static Macro Direct => StarterMacros.Find(StarterMacros.DirectStarter)!;

    [Fact]
    public void Embedded_macros_round_trip_through_the_project_file()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var svc = new ProjectMacroService(doc);
        svc.Save(Direct, false).Should().BeNull();
        svc.Save(StarterMacros.Find(StarterMacros.PilotLight)!, false).Should().BeNull();
        var path = t.File("macros.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        foreach (var e in doc.Entities) back.Get(e.Id).Should().Be(e);
        var again = new ProjectMacroService(back);
        again.List().Select(h => h.Name).Should().BeEquivalentTo(StarterMacros.DirectStarter, StarterMacros.PilotLight);
        again.Load(StarterMacros.DirectStarter).Value!.Logic.Should().Be(Direct.Logic);
    }

    [Fact]
    public void A_project_without_macro_has_no_macro_entity_in_its_file()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var path = t.File("plain.vcad");
        ProjectStore.Save(doc, path);
        ProjectStore.Open(path).All<ProjectMacro>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("name")]
    [InlineData("duplicate")]
    [InlineData("toolarge")]
    public void A_forged_file_is_refused_at_open(string kind)
    {
        using var t = new TempDir();
        var good = new ProjectMacro { Id = EntityId.New(), Name = Direct.Header.Name, Data = MacroCodec.Encode(Direct) };
        var entities = new List<Entity> { new ProjectInfo { Id = EntityId.New() } };
        switch (kind)
        {
            case "garbage": entities.Add(good with { Data = new byte[] { 0x7b, 0x7d } }); break;
            case "name": entities.Add(good with { Name = "autre" }); break;
            case "duplicate": entities.Add(good); entities.Add(good with { Id = EntityId.New() }); break;
            default: entities.Add(good with { Data = new byte[ProjectDocument.MaxProjectMacroBytes + 1] }); break;
        }
        var path = t.File("hostile.vcad");
        ProjectStore.WriteAtomic(entities, path, null, null);   // contourne la validation d'édition : fichier forgé
        var act = () => ProjectStore.Open(path);
        act.Should().Throw<Exception>();
    }
}
