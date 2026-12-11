using FluentAssertions;
using LammeCAD.Domain.Articles;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.Domain.Tests;

/// <summary>Choix guidé du matériel : classement en catégories, critères normalisés, filtres en cascade, sur la base réellement livrée.</summary>
public class EquipmentPickerTests(ITestOutputHelper output)
{
    private static readonly Lazy<IReadOnlyList<EquipmentItem>> Shipped = new(() =>
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles-catalogue"))) d = d.Parent;
        var root = Path.Combine(d!.FullName, "assets");
        return EquipmentItem.Index(new[] { "articles-start", "articles-catalogue" }.SelectMany(f => Directory.EnumerateFiles(Path.Combine(root, f), "*.json"))
            .SelectMany(f => ArticleJson.Parse(File.ReadAllText(f)).Articles));
    });

    private static Article A(string reference, string family, string designation = "", params (string K, string V)[] c) => new()
    {
        Reference = reference, Family = family, Designation = designation,
        Characteristics = c.Aggregate(ValueMap.Empty, (m, x) => m.With(x.K, x.V)),
    };

    [Theory]
    [InlineData("Disjoncteur modulaire", "", "breaker")]
    [InlineData("Disjoncteur moteur", "", "motorbreaker")]
    [InlineData("Disjoncteur différentiel", "", "rcbo")]
    [InlineData("Interrupteur différentiel", "", "rccb")]
    [InlineData("Disjoncteur électronique", "", "electronicbreaker")]
    [InlineData("Relais thermique", "", "thermalrelay")]
    [InlineData("Contacteur", "", "contactor")]
    [InlineData("Relais", "", "relay")]
    [InlineData("Relais temporisé", "", "timerrelay")]
    [InlineData("Variateur", "", "drive")]
    [InlineData("Option variateur", "", "accessory")]
    [InlineData("Borne à fusible", "", "terminal")]
    [InlineData("Porte-fusible", "", "fuse")]
    [InlineData("Interrupteur-sectionneur à fusibles", "", "fuse")]
    [InlineData("Câble", "", "cable")]
    [InlineData("Goulotte", "", "duct")]
    [InlineData("", "Goulotte de câblage 40 x 60 mm", "duct")]
    [InlineData("", "VARIATEUR DE VITESSE 4 KW; pour borne", "drive")]
    [InlineData("", "Objet inconnu", "other")]
    public void Category_comes_from_the_family_then_from_the_designation(string family, string designation, string expected) =>
        EquipmentCategories.Of(A("X", family, designation)).Should().Be(expected);

    [Theory]
    [InlineData("iec.prot.breaker3p", "breaker", "3P")]
    [InlineData("iec.prot.breaker1pn", "breaker", "1P+N")]
    [InlineData("ansi.pwr.breaker_4p", "breaker", "4P")]
    [InlineData("iec.prot.breaker_motor3p", "motorbreaker", "3P")]
    [InlineData("iec.prot.rcbo1pn", "rcbo", "1P+N")]
    [InlineData("iec.prot.rcd4p", "rccb", "4P")]
    [InlineData("iec.coil.contactor", "contactor", null)]
    [InlineData("iec.relay.contact_power_3p", "contactor", "3P")]
    [InlineData("iec.relay.coil_aux", "relay", null)]
    [InlineData("iec.relay.coil_delay_on", "timerrelay", null)]
    [InlineData("iec.mach.vfd", "drive", null)]
    [InlineData("iec.mach.smps_24v", "psu", null)]
    [InlineData("iec.term.single", "terminal", null)]
    [InlineData("iec.prot.thermal_relay3p", "thermalrelay", null)]
    [InlineData("iec.prot.fuse_holder3p", "fuse", "3P")]
    public void Selected_symbol_suggests_the_category_and_the_poles(string key, string category, string? poles) =>
        EquipmentCategories.ForSymbol(key).Should().Be(new EquipmentHint(category, poles));

    [Fact]
    public void Values_written_differently_by_manufacturers_are_one_choice()
    {
        string? V(string family, EquipmentFacet f, string key, string value)
        {
            var a = A("X", family, "", (key, value));
            return EquipmentCategories.Read(a, EquipmentCategories.Of(a)).GetValueOrDefault(f);
        }
        new[] { "230Vca", "230 V AC", "AC 230 V" }.Select(v => V("Contacteur", EquipmentFacet.CoilVoltage, "Tension bobine", v)).Should().AllBe("230 V AC");
        new[] { "24Vcc", "24VCC", "24 V DC" }.Select(v => V("Relais", EquipmentFacet.CoilVoltage, "Tension bobine", v)).Should().AllBe("24 V DC");
        new[] { "1F+1O", "1 NO + 1 NF", "1 NC + 1 NO" }.Select(v => V("Contacteur", EquipmentFacet.Contacts, "Contacts", v)).Should().AllBe("1 NO + 1 NC");
        V("Disjoncteur moteur", EquipmentFacet.Range, "Plage de réglage", "0,16..0,25A").Should().Be("0,16…0,25 A");
        V("Disjoncteur modulaire", EquipmentFacet.BreakingCapacity, "Pouvoir de coupure", "6000A/50kA").Should().Be("6 kA");
        V("Relais", EquipmentFacet.Contacts, "Contacts", "2NO + 3NO RETAR").Should().Be("2NO + 3NO RETAR", "texte non reconnu : gardé tel quel, jamais réinterprété");
    }

    [Fact]
    public void Shipped_catalogue_is_large_classified_and_every_offered_choice_finds_equipment()
    {
        var items = Shipped.Value;
        items.Count.Should().BeGreaterThan(10_400);
        items.Select(i => i.Article.Key).Should().OnlyHaveUniqueItems();
        var picker = new EquipmentPicker(items);
        foreach (var (id, n) in picker.CategoryCounts().Where(c => c.Value > 0))
        {
            picker.Clear();
            picker.SetCategory(id);
            output.WriteLine($"{id} {n} : " + string.Join(" | ", picker.Facets().Select(f => f.Facet + "=" + string.Join(", ", f.Options.Take(9).Select(o => $"{o.Value}({o.Count})")))));
            foreach (var f in picker.Facets())
                foreach (var o in f.Options)
                {
                    picker.Choose(f.Facet, o.Value);
                    picker.Results().Count.Should().Be(o.Count, "{0} {1} = {2}", id, f.Facet, o.Value).And.BePositive();
                    picker.Choose(f.Facet, null);
                }
        }
        picker.CategoryCounts()["other"].Should().BeLessThan(20, "le matériel livré est classé");
    }

    [Fact]
    public void Breaker_is_found_step_by_step_and_the_remaining_choices_stay_coherent()
    {
        var p = new EquipmentPicker(Shipped.Value);
        p.Apply(EquipmentCategories.ForSymbol("iec.prot.breaker1pn"));
        p.Category.Should().Be("breaker");
        p.Choices[EquipmentFacet.Poles].Should().Be("1P+N");
        p.Choose(EquipmentFacet.Rating, "2 A");
        p.Facets().Single(f => f.Facet == EquipmentFacet.Curve).Options.Select(o => o.Value).Should().Equal("C");
        p.Choose(EquipmentFacet.Curve, "C");
        p.Results().Select(a => a.Reference).Should().Contain("A9P22602");
        p.Results().Should().OnlyContain(a => BreakerSelector.Read(a) == new BreakerSpec("1P+N", 2, "C"));

        p.SetCategory("rcbo");
        p.Choices.Should().NotContainKey(EquipmentFacet.Rating, "aucun différentiel 2 A dans la base : le choix est retiré plutôt que de vider la liste");
        p.Choose(EquipmentFacet.Sensitivity, "30 mA");
        p.Results().Should().NotBeEmpty().And.OnlyContain(a => a.Characteristics["Sensibilité"] == "30 mA" && a.Characteristics["Pôles"] == "1P+N");
    }

    [Fact]
    public void Text_finds_a_reference_first_and_words_in_any_order_accents_ignored()
    {
        var p = new EquipmentPicker(Shipped.Value);
        p.SetText("2002-1401");
        p.Results()[0].Reference.Should().Be("2002-1401");
        p.SetText("wago RELAIS temporise");
        p.Results().Should().NotBeEmpty().And.OnlyContain(a => a.Manufacturer == "WAGO");
        p.SetText("alimentation 24v 10a");
        p.Results().Should().NotBeEmpty("« 24v » trouve « 24 V »");
        p.SetText("zzz-inconnu");
        p.Results().Should().BeEmpty();
        p.EverywhereCount().Should().Be(0);
    }

    [Fact]
    public void Scraped_type_codes_take_precedence_over_the_ambiguous_fields()
    {
        var byRef = Shipped.Value.ToDictionary(i => i.Article.Reference, i => i);
        var rcbo = byRef["09959223"];   // FIC 13/0,03/1+N-B NK : courbe C, type B (le champ relevé « courbe » valait B, « pôles » valait 1)
        rcbo.Values[EquipmentFacet.Curve].Should().Be("C");
        rcbo.Values[EquipmentFacet.RcdType].Should().Be("B");
        rcbo.Values[EquipmentFacet.Poles].Should().Be("1P+N");
        rcbo.Values[EquipmentFacet.Rating].Should().Be("13 A");
        rcbo.Values[EquipmentFacet.Sensitivity].Should().Be("30 mA");
        Shipped.Value.Where(i => i.Article.Reference.Length > 0 && i.Article.Manufacturer is "WAGO" or "DOEPKE" or "FIBOX")
            .Should().OnlyContain(i => i.Article.Characteristics[ArticleKeys.Status] == ArticleKeys.ToValidate);
    }
}
