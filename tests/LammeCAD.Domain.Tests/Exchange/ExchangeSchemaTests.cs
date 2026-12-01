using FluentAssertions;
using LammeCAD.Domain.Exchange;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange;

public class ExchangeSchemaTests
{
    private static ColumnMapping Map(ExchangeKind k, string[] header, ValueMap? overrides = null) =>
        ExchangeSchema.Map(k, header.ToValueList(), overrides ?? ValueMap.Empty);

    [Fact]
    public void Every_kind_has_unique_headers_unique_fields_and_a_sheet_name()
    {
        foreach (var k in Enum.GetValues<ExchangeKind>())
        {
            var cols = ExchangeSchema.Columns(k);
            cols.Select(c => c.Field).Should().OnlyHaveUniqueItems();
            cols.Select(c => ExchangeText.Fold(c.Header)).Should().OnlyHaveUniqueItems();
            ExchangeSchema.SheetName(k).Should().NotBeNullOrWhiteSpace();
            cols.Where(c => c.Required).Should().NotBeEmpty();
        }
    }

    [Fact]
    public void Canonical_headers_map_to_every_column_with_no_message()
    {
        foreach (var k in Enum.GetValues<ExchangeKind>())
        {
            var m = Map(k, ExchangeSchema.Columns(k).Select(c => c.Header).ToArray());
            m.Messages.Should().BeEmpty();
            m.FieldToColumn.Should().OnlyContain(i => i != null);
        }
    }

    [Theory]
    [InlineData("repere")] [InlineData("REPÈRE")] [InlineData("  Repère  ")] [InlineData("Tag")] [InlineData("Équipement")]
    public void Headers_are_matched_ignoring_case_accents_and_spaces_including_p5_aliases(string h) =>
        Map(ExchangeKind.Components, new[] { h })!.FieldToColumn[ExchangeSchema.FieldIndex(ExchangeKind.Components, "tag")].Should().Be(0);

    [Fact]
    public void P5_bulk_import_headers_remain_aliases()
    {
        var t = Map(ExchangeKind.Terminals, new[] { "Numero", "Niveau", "Pont", "Repère", "Type" });
        t.Messages.Should().BeEmpty();
        t.FieldToColumn[ExchangeSchema.FieldIndex(ExchangeKind.Terminals, "strip")].Should().Be(3);
        t.FieldToColumn[ExchangeSchema.FieldIndex(ExchangeKind.Terminals, "levels")].Should().Be(1);
        var c = Map(ExchangeKind.Cables, new[] { "Cable", "Ames", "Couleurs", "Section", "Type", "Reference", "Length" });
        c.Messages.Should().BeEmpty();
        c.FieldToColumn[ExchangeSchema.FieldIndex(ExchangeKind.Cables, "length")].Should().Be(6);
    }

    [Fact]
    public void Attribute_columns_use_either_prefix_and_refuse_reserved_names()
    {
        var m = Map(ExchangeKind.Components, new[] { "Repère", "Attribut:Puissance", "attr.Tension", "Attribut: tagLocked", "attribut:article", "Attribut:description" });
        m.Attributes.Select(a => (a.Column, a.Name)).Should().Equal((1, "Puissance"), (2, "Tension"));
        m.Messages.Where(x => x.Code == "header.unknown").Should().HaveCount(3);
        ExchangeSchema.AttributeName("Attribut:" + new string('a', 65)).Should().BeNull();
        ExchangeSchema.AttributeName("Attribut:").Should().BeNull();
    }

    [Fact]
    public void Unknown_columns_are_warnings_and_ignored()
    {
        var m = Map(ExchangeKind.Components, new[] { "Repère", "Colonne bizarre" });
        m.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(x => x.Code == "header.unknown" && x.Severity == ImportSeverity.Warning);
        m.HasBlockingError.Should().BeFalse();
        m.Ignored.Should().Equal(1);
    }

    [Fact]
    public void Two_columns_for_one_field_are_a_blocking_error()
    {
        var m = Map(ExchangeKind.Components, new[] { "Repère", "Tag" });
        m.Messages.Where(x => x.Code == "header.duplicate").Should().HaveCount(2);
        m.HasBlockingError.Should().BeTrue();
    }

    [Fact]
    public void Missing_required_column_is_a_blocking_error()
    {
        var m = Map(ExchangeKind.Terminals, new[] { "Numéro" });
        m.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(x => x.Code == "header.missing-required" && x.Column == "Bornier");
    }

    [Fact]
    public void Overrides_remap_ignore_or_redirect_to_an_attribute()
    {
        var ov = ValueMap.Empty.With(ExchangeText.Fold("Nom"), "tag").With(ExchangeText.Fold("Bruit"), "").With(ExchangeText.Fold("Divers"), "attr.Divers");
        var m = Map(ExchangeKind.Components, new[] { "Nom", "Bruit", "Divers" }, ov);
        m.Messages.Should().BeEmpty();
        m.FieldToColumn[ExchangeSchema.FieldIndex(ExchangeKind.Components, "tag")].Should().Be(0);
        m.Attributes.Should().ContainSingle().Which.Should().Be(new AttributeColumn(2, "Divers"));
        m.Ignored.Should().Equal(1);
    }

    [Fact]
    public void Fold_removes_accents_case_spaces_and_separators()
    {
        ExchangeText.Fold(" Réf. Fournisseur_ - : ").Should().Be("reffournisseur");
        ExchangeText.Fold(null).Should().Be("");
        ExchangeText.Fold("a\uD800b").Should().NotBeNull();
    }
}
