using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Revue P0 (M4, m6) : JSON non fiable → <see cref="JsonException"/>, jamais d'exception brute ni de valeur nulle cachée.</summary>
public class JsonRobustnessTests
{
    private static readonly SymbolInstance Sample = new() { Id = EntityId.New(), FolioId = EntityId.New(), SymbolKey = "k" };

    [Theory]
    [InlineData("null")]
    [InlineData("12")]
    [InlineData("\"zzz\"")]
    public void M4_invalid_entity_id_raises_JsonException(string bad)
    {
        var json = DomainJson.Serialize(Sample).Replace($"\"{Sample.FolioId}\"", bad);
        FluentActions.Invoking(() => DomainJson.Deserialize(json)).Should().Throw<JsonException>();
    }

    [Fact]
    public void m6_null_attribute_value_is_rejected()
    {
        var json = DomainJson.Serialize(Sample).Replace("\"Attributes\":{}", "\"Attributes\":{\"x\":null}");
        FluentActions.Invoking(() => DomainJson.Deserialize(json)).Should().Throw<JsonException>();
    }
}
