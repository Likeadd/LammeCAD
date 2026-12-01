using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layers;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P14 L4-e / I16 : calques persistés ; un projet sans calque ne contient aucune définition.</summary>
public class LayerPersistenceTests
{
    [Fact]
    public void Layer_definitions_and_current_layer_round_trip_and_a_project_without_layers_has_none()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var plain = t.File("plain.vcad");
        ProjectStore.Save(doc, plain);
        ProjectStore.Open(plain).All<LayerDefinition>().Should().BeEmpty();

        var svc = new LayerService(doc);
        svc.Apply(svc.PlanDefine("Puissance", false, true, 0xFFFF0000, "réseau"), "n");
        svc.Apply(svc.PlanSetCurrent("Puissance"), "c");
        var path = t.File("l.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        foreach (var e in doc.Entities) back.Get(e.Id).Should().Be(e);
        back.All<LayerDefinition>().Single().Should().Be(doc.All<LayerDefinition>().Single());
        new LayerService(back).Table.Current.Should().Be("Puissance");
    }
}
