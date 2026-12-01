using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P26 : prix, poids et dimensions BMEcat (données FICTIVES « TEST-… »).</summary>
public class BmecatPriceDimensionTests
{
    private static BmecatRead Read(string article, BmecatOptions? o = null)
    {
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <BMECAT version="1.2"><HEADER><SUPPLIER><SUPPLIER_NAME>TEST-F</SUPPLIER_NAME></SUPPLIER></HEADER>
            <T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>TEST-S</SUPPLIER_AID>
            <ARTICLE_DETAILS><DESCRIPTION_SHORT>Fictif</DESCRIPTION_SHORT><MANUFACTURER_AID>TEST-K</MANUFACTURER_AID></ARTICLE_DETAILS>
            {article}
            </ARTICLE></T_NEW_CATALOG></BMECAT>
            """;
        return BmecatReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), o ?? new BmecatOptions(SourceName: "t.xml"));
    }

    [Fact]
    public void Price_per_base_quantity_and_type_preference()
    {
        var r = Read("""
            <ARTICLE_ORDER_DETAILS><ORDER_UNIT>C62</ORDER_UNIT><PRICE_QUANTITY>100</PRICE_QUANTITY></ARTICLE_ORDER_DETAILS>
            <ARTICLE_PRICE_DETAILS>
              <ARTICLE_PRICE price_type="net_list"><PRICE_AMOUNT>50</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY></ARTICLE_PRICE>
              <ARTICLE_PRICE price_type="net_customer"><PRICE_AMOUNT>12.5</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY></ARTICLE_PRICE>
              <ARTICLE_PRICE price_type="net_customer"><LOWER_BOUND>10</LOWER_BOUND><PRICE_AMOUNT>1</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY></ARTICLE_PRICE>
            </ARTICLE_PRICE_DETAILS>
            """);
        r.Articles.Should().ContainSingle().Which.Price.Should().Be(0.125m);
        r.Warnings.Should().Contain(w => w.Contains("EUR") && w.Contains("non précisée"));
    }

    [Fact]
    public void Price_in_other_currency_is_skipped_never_converted()
    {
        var r = Read("""
            <ARTICLE_PRICE_DETAILS><ARTICLE_PRICE price_type="net_list"><PRICE_AMOUNT>9</PRICE_AMOUNT><PRICE_CURRENCY>USD</PRICE_CURRENCY></ARTICLE_PRICE></ARTICLE_PRICE_DETAILS>
            """, new BmecatOptions(Currency: "EUR"));
        r.Articles.Single().Price.Should().BeNull();
        r.Warnings.Should().Contain(w => w.Contains("devise différente"));
    }

    [Theory]
    [InlineData("-3")]
    [InlineData("abc")]
    [InlineData("2000000000")]
    public void Invalid_price_is_ignored_with_warning(string amount)
    {
        var r = Read($"<ARTICLE_PRICE_DETAILS><ARTICLE_PRICE price_type=\"net_list\"><PRICE_AMOUNT>{amount}</PRICE_AMOUNT></ARTICLE_PRICE></ARTICLE_PRICE_DETAILS>");
        r.Articles.Single().Price.Should().BeNull();
        r.Warnings.Should().Contain(w => w.Contains("prix ignoré"));
    }

    [Fact]
    public void Unknown_price_type_is_not_read()
    {
        var r = Read("<ARTICLE_PRICE_DETAILS><ARTICLE_PRICE price_type=\"autre\"><PRICE_AMOUNT>5</PRICE_AMOUNT></ARTICLE_PRICE></ARTICLE_PRICE_DETAILS>");
        r.Articles.Single().Price.Should().BeNull();
    }

    [Fact]
    public void Weight_and_dimensions_default_to_metres_and_kilograms()
    {
        var r = Read("""
            <ARTICLE_LOGISTIC_DETAILS><ARTICLE_DIMENSIONS><WEIGHT>0.25</WEIGHT><WIDTH>0.045</WIDTH><HEIGHT>0.08</HEIGHT><DEPTH>0.0625</DEPTH></ARTICLE_DIMENSIONS></ARTICLE_LOGISTIC_DETAILS>
            """);
        var a = r.Articles.Single();
        a.Weight.Should().Be(0.25);
        a.Size.Should().Be(new Dimensions(45, 80, 62.5));
    }

    [Fact]
    public void Explicit_units_are_converted()
    {
        var r = Read("""
            <ARTICLE_LOGISTIC_DETAILS><ARTICLE_DIMENSIONS><WEIGHT unit="g">250</WEIGHT><WIDTH unit="cm">4.5</WIDTH><HEIGHT unit="mm">80</HEIGHT><DEPTH unit="in">1</DEPTH></ARTICLE_DIMENSIONS></ARTICLE_LOGISTIC_DETAILS>
            """);
        var a = r.Articles.Single();
        a.Weight.Should().Be(0.25);
        a.Size.Should().Be(new Dimensions(45, 80, 25.4));
    }

    [Fact]
    public void Incomplete_or_invalid_dimensions_are_ignored()
    {
        var r = Read("""
            <ARTICLE_LOGISTIC_DETAILS><ARTICLE_DIMENSIONS><WEIGHT unit="stone">3</WEIGHT><WIDTH>0.05</WIDTH><HEIGHT>0.05</HEIGHT><LENGTH>0.1</LENGTH></ARTICLE_DIMENSIONS></ARTICLE_LOGISTIC_DETAILS>
            """);
        var a = r.Articles.Single();
        a.Weight.Should().BeNull();
        a.Size.Should().BeNull();
        r.Warnings.Should().Contain(w => w.Contains("dimensions incomplètes"));
        r.Warnings.Should().Contain(w => w.Contains("unité illisible"));
    }

    [Fact]
    public void Out_of_range_dimension_is_ignored()
    {
        var r = Read("<ARTICLE_LOGISTIC_DETAILS><ARTICLE_DIMENSIONS><WIDTH>500</WIDTH><HEIGHT>1</HEIGHT><DEPTH>1</DEPTH></ARTICLE_DIMENSIONS></ARTICLE_LOGISTIC_DETAILS>");
        r.Articles.Single().Size.Should().BeNull();
    }

    [Fact]
    public void Bmecat2005_names_are_read()
    {
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <BMECAT version="2005" xmlns="http://www.bmecat.org/bmecat/2005"><HEADER><SUPPLIER><SUPPLIER_NAME>TEST-F</SUPPLIER_NAME></SUPPLIER></HEADER>
            <T_NEW_CATALOG><PRODUCT><SUPPLIER_PID>TEST-P</SUPPLIER_PID>
            <PRODUCT_DETAILS><DESCRIPTION_SHORT>Fictif</DESCRIPTION_SHORT></PRODUCT_DETAILS>
            <PRODUCT_PRICE_DETAILS><PRODUCT_PRICE price_type="net_customer"><PRICE_AMOUNT>7.2</PRICE_AMOUNT><PRICE_CURRENCY>EUR</PRICE_CURRENCY></PRODUCT_PRICE></PRODUCT_PRICE_DETAILS>
            <PRODUCT_LOGISTIC_DETAILS><PRODUCT_DIMENSIONS><WEIGHT>1</WEIGHT><WIDTH>0.1</WIDTH><HEIGHT>0.2</HEIGHT><DEPTH>0.3</DEPTH></PRODUCT_DIMENSIONS></PRODUCT_LOGISTIC_DETAILS>
            </PRODUCT></T_NEW_CATALOG></BMECAT>
            """;
        var a = BmecatReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), new BmecatOptions(Currency: "EUR")).Articles.Single();
        a.Price.Should().Be(7.2m);
        a.Weight.Should().Be(1);
        a.Size.Should().Be(new Dimensions(100, 200, 300));
    }
}
