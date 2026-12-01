using System.Text;
using FluentAssertions;
using LammeCAD.Infrastructure.Articles;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Revue P26 (M2, M3, M4, m9) : quantité de base extrême, devise d'en-tête, unités de contenu et facteur, blocs de prix datés.</summary>
public class BmecatReviewP26Tests
{
    private static BmecatRead Read(string header, string article, BmecatOptions? opt = null)
    {
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <BMECAT version="2005"><HEADER>{header}<SUPPLIER><SUPPLIER_NAME>TEST-F</SUPPLIER_NAME></SUPPLIER></HEADER>
            <T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>TEST-S</SUPPLIER_AID>
            <ARTICLE_DETAILS><DESCRIPTION_SHORT>Fictif</DESCRIPTION_SHORT><MANUFACTURER_AID>TEST-K</MANUFACTURER_AID></ARTICLE_DETAILS>
            {article}
            </ARTICLE><ARTICLE><SUPPLIER_AID>TEST-S2</SUPPLIER_AID><ARTICLE_DETAILS><DESCRIPTION_SHORT>Autre</DESCRIPTION_SHORT></ARTICLE_DETAILS></ARTICLE></T_NEW_CATALOG></BMECAT>
            """;
        return BmecatReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), opt ?? new BmecatOptions(SourceName: "t.xml"));
    }

    private static string Price(string amount, string extra = "") =>
        $"""<ARTICLE_PRICE_DETAILS><ARTICLE_PRICE price_type="net_list"><PRICE_AMOUNT>{amount}</PRICE_AMOUNT>{extra}</ARTICLE_PRICE></ARTICLE_PRICE_DETAILS>""";

    private static string Order(string inner) => $"<ARTICLE_ORDER_DETAILS>{inner}</ARTICLE_ORDER_DETAILS>";

    [Theory]
    [InlineData("0.0000000000000000000000000001")]
    [InlineData("0")]
    [InlineData("0.00001")]
    public void Tiny_or_zero_price_quantity_ignores_the_price_without_exception(string qty)
    {
        var r = Read("", Order($"<PRICE_QUANTITY>{qty}</PRICE_QUANTITY>") + Price("1000000"));
        r.Articles.Should().Contain(a => a.Reference == "TEST-K" && a.Price == null);
        r.Warnings.Should().Contain(w => w.Contains("prix ignoré"));
    }

    [Fact]
    public void Price_out_of_bounds_after_division_is_ignored_and_the_article_kept()
    {
        var r = Read("", Order("<PRICE_QUANTITY>0.001</PRICE_QUANTITY>") + Price("5000000"));
        r.Rejected.Should().BeEmpty();
        r.Articles.Should().Contain(a => a.Reference == "TEST-K" && a.Price == null);
        r.Warnings.Should().Contain(w => w.Contains("prix ignoré"));
    }

    private const string UsdHeader = "<CATALOG><LANGUAGE>eng</LANGUAGE><CATALOG_ID>C</CATALOG_ID><CATALOG_VERSION>1</CATALOG_VERSION><CURRENCY>USD</CURRENCY></CATALOG>";

    [Fact]
    public void Header_currency_is_used_when_the_price_has_none()
    {
        var r = Read(UsdHeader, Price("9"), new BmecatOptions(SourceName: "t.xml", Currency: "EUR"));
        r.Articles.First().Price.Should().BeNull();
        r.Warnings.Should().Contain(w => w.Contains("devise différente"));
    }

    [Fact]
    public void Price_currency_overrides_the_header_currency()
    {
        var r = Read(UsdHeader, Price("9", "<PRICE_CURRENCY>EUR</PRICE_CURRENCY>"), new BmecatOptions(SourceName: "t.xml", Currency: "EUR"));
        r.Articles.First().Price.Should().Be(9m);
    }

    [Fact]
    public void Price_without_any_currency_is_kept_with_a_warning_when_the_target_has_one()
    {
        var r = Read("", Price("9"), new BmecatOptions(SourceName: "t.xml", Currency: "EUR"));
        r.Articles.First().Price.Should().Be(9m);
        r.Warnings.Should().Contain(w => w.Contains("sans devise"));
    }

    [Fact]
    public void Price_of_a_pack_is_divided_by_content_units()
    {
        var r = Read("", Order("<ORDER_UNIT>PK</ORDER_UNIT><CONTENT_UNIT>C62</CONTENT_UNIT><NO_CU_PER_OU>10</NO_CU_PER_OU>") + Price("50"));
        r.Articles.First().Price.Should().Be(5m);
    }

    [Fact]
    public void Unreadable_content_units_ignore_the_price_only()
    {
        var r = Read("", Order("<NO_CU_PER_OU>0</NO_CU_PER_OU>") + Price("50"));
        r.Articles.Should().Contain(a => a.Reference == "TEST-K" && a.Price == null);
        r.Warnings.Should().Contain(w => w.Contains("prix ignoré"));
    }

    [Fact]
    public void Price_factor_is_applied()
    {
        var r = Read("", Price("10", "<PRICE_FACTOR>1.5</PRICE_FACTOR>"));
        r.Articles.First().Price.Should().Be(15m);
    }

    private static string Dated(string start, string end, string amount) =>
        $"""
        <ARTICLE_PRICE_DETAILS>
          {(start.Length > 0 ? $"<DATETIME type=\"valid_start_date\"><DATE>{start}</DATE></DATETIME>" : "")}
          {(end.Length > 0 ? $"<DATETIME type=\"valid_end_date\"><DATE>{end}</DATE></DATETIME>" : "")}
          <ARTICLE_PRICE price_type="net_list"><PRICE_AMOUNT>{amount}</PRICE_AMOUNT></ARTICLE_PRICE>
        </ARTICLE_PRICE_DETAILS>
        """;

    private static readonly BmecatOptions On = new(SourceName: "t.xml", Today: new DateOnly(2026, 6, 15));

    [Fact]
    public void Price_block_valid_today_is_chosen_over_an_earlier_one()
    {
        var r = Read("", Dated("2025-01-01", "2025-12-31", "1") + Dated("2026-01-01", "2026-12-31", "2") + Dated("2027-01-01", "", "3"), On);
        r.Articles.First().Price.Should().Be(2m);
    }

    [Fact]
    public void Dated_block_alone_outside_its_validity_is_ignored_with_a_warning()
    {
        var r = Read("", Dated("2027-01-01", "", "3"), On);
        r.Articles.Should().Contain(a => a.Reference == "TEST-K" && a.Price == null);
        r.Warnings.Should().Contain(w => w.Contains("valable à la date"));
    }

    [Fact]
    public void Undated_block_is_the_fallback_when_no_dated_block_is_valid()
    {
        var r = Read("", Dated("2027-01-01", "", "3") + Price("7"), On);
        r.Articles.First().Price.Should().Be(7m);
    }
}
