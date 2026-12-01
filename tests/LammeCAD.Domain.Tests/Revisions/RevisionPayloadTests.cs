using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Revisions;

public class RevisionPayloadTests
{
    private static byte[] Bytes(string s) => new UTF8Encoding(false).GetBytes(s);

    [Fact]
    public void Canonical_bytes_are_invariant_under_permutation_and_have_no_bom()
    {
        var es = RevisionFixtures.Current();
        var baseline = RevisionPayload.Canonical(es);
        for (int seed = 0; seed < 8; seed++)
        {
            var r = new Random(seed);
            RevisionPayload.Canonical(es.OrderBy(_ => r.Next()).ToList()).Should().Equal(baseline);
        }
        baseline[0].Should().Be((byte)'{');
        Encoding.UTF8.GetString(baseline).Should().StartWith("{\"format\":\"lammecad-revision/1\",\"entities\":[");
        RevisionPayload.Hash(es).Should().MatchRegex("^[0-9a-f]{64}$").And.Be(RevisionPayload.Sha256Hex(baseline));
    }

    [Fact]
    public void Entities_are_sorted_by_id()
    {
        var text = Encoding.UTF8.GetString(RevisionPayload.Canonical(RevisionFixtures.R1()));
        var positions = RevisionFixtures.R1().OrderBy(e => e.Id.Value).Select(e => text.IndexOf(e.Id.ToString(), StringComparison.Ordinal)).ToList();
        positions.Should().BeInAscendingOrder().And.OnlyContain(p => p > 0);
    }

    [Fact]
    public void Parse_round_trips_the_entities()
    {
        var es = RevisionFixtures.Current();
        var back = RevisionPayload.Parse(RevisionPayload.Canonical(es), 1 << 20);
        back.Should().BeEquivalentTo(es.OrderBy(e => e.Id.Value).ToList(), o => o.WithStrictOrdering().RespectingRuntimeTypes());
        RevisionPayload.Hash(back).Should().Be(RevisionPayload.Hash(es));
    }

    [Fact]
    public void Attributes_whose_keys_differ_only_by_case_are_two_keys_and_survive_the_round_trip()
    {
        var c = new Component { Id = RevisionFixtures.Id(1), Tag = "K", Attributes = ValueMap.Empty.With("a", "1").With("A", "2") };
        RevisionPayload.Parse(RevisionPayload.Canonical(new Entity[] { c }), 1 << 20).Single().Should().Be(c);
    }

    [Theory]
    [InlineData("{\"format\":\"lammecad-revision/2\",\"entities\":[]}", "format")]
    [InlineData("{\"entities\":[]}", "format")]
    [InlineData("{\"format\":\"lammecad-revision/1\"}", "entities")]
    [InlineData("{\"format\":\"lammecad-revision/1\",\"format\":\"lammecad-revision/1\",\"entities\":[]}", "double")]
    [InlineData("{\"format\":\"lammecad-revision/1\",\"entities\":[{\"$kind\":\"inconnu\",\"Id\":\"00000001000000000000000000000000\"}]}", "type d'entité inconnu")]
    [InlineData("{\"format\":\"lammecad-revision/1\",\"entities\":[{\"Id\":\"00000001000000000000000000000000\"}]}", "type d'entité inconnu")]
    [InlineData("{\"format\":\"lammecad-revision/1\",\"entities\":[42]}", "objet")]
    [InlineData("[]", "objet")]
    [InlineData("pas du json", "illisible")]
    public void Malformed_payloads_are_refused_with_invalid_data(string json, string messagePart)
    {
        var act = () => RevisionPayload.Parse(Bytes(json), 1 << 20);
        act.Should().Throw<InvalidDataException>($"{messagePart} : {json}");
    }

    [Fact]
    public void An_oversized_entity_is_refused()
    {
        var es = new Entity[] { new Component { Id = RevisionFixtures.Id(1), Tag = new string('x', 5000) } };
        FluentActions.Invoking(() => RevisionPayload.Parse(RevisionPayload.Canonical(es), 1000)).Should().Throw<InvalidDataException>().WithMessage("*volumineux*");
    }

    [Fact]
    public void A_payload_deeper_than_the_limit_is_refused()
    {
        var deep = "{\"format\":\"lammecad-revision/1\",\"entities\":" + new string('[', 100) + new string(']', 100) + "}";
        FluentActions.Invoking(() => RevisionPayload.Parse(Bytes(deep), 1 << 20)).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Duplicate_ids_or_null_entities_cannot_be_encoded()
    {
        var c = new Component { Id = RevisionFixtures.Id(1) };
        FluentActions.Invoking(() => RevisionPayload.Canonical(new Entity[] { c, c })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => RevisionPayload.Canonical(new Entity[] { null! })).Should().Throw<ArgumentException>();
    }
}
