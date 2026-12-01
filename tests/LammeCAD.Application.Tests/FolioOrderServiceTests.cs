using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Projects;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 18 § 5 : réordonnancement des folios = une transaction de renumérotation continue.</summary>
public class FolioOrderServiceTests
{
    private static ProjectDocument Doc(params int[] numbers)
    {
        var doc = ProjectDocument.CreateNew("T");
        using var tx = doc.Begin("init");
        var first = doc.Folios.First();
        tx.Update(first with { Name = "A", Number = numbers[0] });
        for (int i = 1; i < numbers.Length; i++) tx.Add(new Folio { Id = EntityId.New(), Name = ((char)('A' + i)).ToString(), Number = numbers[i] });
        tx.Commit();
        return doc;
    }

    private static string Order(ProjectDocument d) => string.Concat(d.Folios.Select(f => f.Name));
    private static int[] Numbers(ProjectDocument d) => d.Folios.Select(f => f.Number).ToArray();
    private static EntityId Id(ProjectDocument d, string name) => d.Folios.Single(f => f.Name == name).Id;

    [Theory]
    [InlineData("A", 3, "BCDA")]
    [InlineData("D", 0, "DABC")]
    [InlineData("B", 2, "ACBD")]
    [InlineData("C", 1, "ACBD")]
    public void Move_places_the_folio_at_the_index_and_renumbers_continuously(string name, int index, string expected)
    {
        var doc = Doc(1, 2, 3, 4);
        var result = new FolioOrderService(doc).Move(Id(doc, name), index);
        result.IsOk.Should().BeTrue(result.Error);
        Order(doc).Should().Be(expected);
        Numbers(doc).Should().Equal(1, 2, 3, 4);
    }

    [Fact]
    public void Move_is_a_single_undo_step_that_restores_the_exact_state()
    {
        var doc = Doc(3, 7, 9);
        var before = doc.Entities.ToDictionary(e => e.Id);
        int steps = doc.UndoHistory.Count;
        var result = new FolioOrderService(doc).Move(Id(doc, "C"), 0);
        result.Value.Should().Be(3);
        doc.UndoHistory.Count.Should().Be(steps + 1);
        Numbers(doc).Should().Equal(1, 2, 3);
        doc.Undo();
        doc.Entities.ToDictionary(e => e.Id).Should().BeEquivalentTo(before);
        Numbers(doc).Should().Equal(3, 7, 9);
        doc.Redo();
        Order(doc).Should().Be("CAB");
    }

    [Fact]
    public void Moving_to_the_same_place_creates_no_step()
    {
        var doc = Doc(1, 2, 3);
        int steps = doc.UndoHistory.Count;
        var result = new FolioOrderService(doc).Move(Id(doc, "B"), 1);
        result.IsOk.Should().BeTrue();
        result.Value.Should().Be(0);
        doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void A_read_only_document_is_refused_without_a_change()
    {
        var doc = Doc(1, 2, 3);
        int revision = doc.Revision;
        var result = new FolioOrderService(doc, () => true).Move(Id(doc, "C"), 0);
        result.IsOk.Should().BeFalse();
        result.Error.Should().NotBeNullOrWhiteSpace();
        doc.Revision.Should().Be(revision);
    }

    [Fact]
    public void A_document_in_a_transaction_is_refused()
    {
        var doc = Doc(1, 2, 3);
        var id = Id(doc, "C");
        using var tx = doc.Begin("autre");
        var result = new FolioOrderService(doc).Move(id, 0);
        result.IsOk.Should().BeFalse();
        Order(doc).Should().Be("ABC");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void An_index_out_of_range_is_refused(int index)
    {
        var doc = Doc(1, 2, 3);
        new FolioOrderService(doc).Move(Id(doc, "A"), index).IsOk.Should().BeFalse();
        Order(doc).Should().Be("ABC");
    }

    [Fact]
    public void An_unknown_folio_is_refused() =>
        new FolioOrderService(Doc(1, 2)).Move(EntityId.New(), 0).IsOk.Should().BeFalse();
}
