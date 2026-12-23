using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.CrossRef;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Lecture des références et choix du matériel d'un départ-moteur.</summary>
public class ReferenceAutomationTests
{
    private static readonly EquipmentSelector Selector = new(AutomationKit.Catalog().All);

    [Theory]
    [InlineData("0,16..0,25A", 0.16, 0.25)]
    [InlineData("4-6,3 A", 4, 6.3)]
    [InlineData("2…10 A", 2, 10)]
    public void Ranges_are_read(string text, double min, double max) => ReferenceProfiles.ParseRange(text).Should().Be(new AmpRange(min, max));

    [Theory]
    [InlineData("")]
    [InlineData("6,3 A")]
    [InlineData("10..4 A")]
    [InlineData("4..6 kW")]
    public void Unreadable_ranges_are_never_guessed(string text) => ReferenceProfiles.ParseRange(text).Should().BeNull();

    [Theory]
    [InlineData("24 V DC", 24, 24, "DC")]
    [InlineData("230Vca", 230, 230, "AC")]
    [InlineData("24…230 V AC/DC", 24, 230, "AC/DC")]
    [InlineData("230 V 50/60 Hz", 230, 230, "")]
    public void Coils_are_read(string text, double min, double max, string kind) => ReferenceProfiles.ParseCoil(text).Should().Be(new CoilSupply(min, max, kind));

    [Fact]
    public void A_coil_accepts_its_voltage_and_kind_only()
    {
        var dc = new CoilSupply(24, 24, "DC");
        dc.Accepts(24, "DC").Should().BeTrue();
        dc.Accepts(24, "").Should().BeTrue("nature inconnue : pas un refus");
        dc.Accepts(24, "AC").Should().BeFalse();
        dc.Accepts(230, "DC").Should().BeFalse();
    }

    [Fact]
    public void Contacts_are_read_only_when_every_term_is_known()
    {
        ReferenceProfiles.ParseContacts("1 NO + 2 NC").Should().Be(new ContactCapacity(0, 1, 2, 0));
        ReferenceProfiles.ParseContacts("1F+1O").Should().Be(new ContactCapacity(0, 1, 1, 0));
        ReferenceProfiles.ParseContacts("2 CO").Should().Be(new ContactCapacity(0, 0, 0, 2));
        ReferenceProfiles.ParseContacts("1 NO + bobine").Should().BeNull();
    }

    [Theory]
    [InlineData("1,5 kW", 1.5)]
    [InlineData("0.75", 0.75)]
    [InlineData("750 W", 0.75)]
    [InlineData("", null)]
    [InlineData("abc", null)]
    public void Powers_are_read(string text, double? kw) => ReferenceProfiles.ParsePower(text).Should().Be(kw);

    [Fact]
    public void A_contactor_states_its_contacts_only_if_poles_and_auxiliaries_are_both_known()
    {
        ReferenceProfiles.Read(AutomationKit.Contactor(9)).Contacts.Should().Be(new ContactCapacity(3, 1, 1, 0));
        ReferenceProfiles.Read(AutomationKit.Contactor(9, aux: null)).Contacts.Should().BeNull();
    }

    [Fact]
    public void An_ac1_rating_is_not_a_motor_current() =>
        ReferenceProfiles.Read(AutomationKit.A("X", "Contacteur", "F", ("Pôles", "3P"), ("Calibre", "25 A"))).Rating.Should().BeNull();

    [Fact]
    public void Symbols_follow_the_category_and_the_poles()
    {
        ReferenceProfiles.SymbolFor(AutomationKit.Breaker("4..6,3")).Should().Be("iec.prot.breaker_motor3p");
        ReferenceProfiles.SymbolFor(AutomationKit.Contactor(9)).Should().Be("iec.coil.contactor");
        ReferenceProfiles.SymbolFor(AutomationKit.A("D", "Disjoncteur", "F", ("Pôles", "2P"), ("Calibre", "10 A"))).Should().Be("iec.prot.breaker2p");
        ReferenceProfiles.SymbolFor(AutomationKit.A("D", "Disjoncteur", "F", ("Calibre", "10 A"))).Should().BeNull("pôles inconnus");
    }

    // ---------- courants : valeurs relevées dans la table publique du Guide de l'installation électrique (IEC 60947-4-1 annexe G) ----------

    [Theory]
    [InlineData(0.37, 1.1)]
    [InlineData(1.5, 3.6)]
    [InlineData(4, 8.5)]
    [InlineData(7.5, 15.5)]
    [InlineData(22, 41)]
    public void Motor_currents_at_400_V(double kw, double amps) => MotorCurrents.At(kw).Should().Be(amps);

    [Fact]
    public void Motor_currents_are_never_underestimated()
    {
        MotorCurrents.At(1.6).Should().Be(4.9, "ligne supérieure du tableau");
        MotorCurrents.At(4, 230).Should().BeApproximately(14.78, 0.01);
        MotorCurrents.At(500).Should().BeNull();
        MotorCurrents.At(0).Should().BeNull();
        MotorCurrents.At(double.NaN).Should().BeNull();
        MotorCurrents.Table400V.Select(t => t.Amps).Should().BeInAscendingOrder();
    }

    // ---------- choix ----------

    [Fact]
    public void A_direct_feeder_gets_the_finest_range_and_the_smallest_sufficient_contactor()
    {
        var d = Selector.Design(new MotorFeederRequest(4, Length: 20));
        d.Current.Should().Be(8.5);
        d.Breaker!.Article.Reference.Should().Be("A-DM-6-10");
        d.Contactor!.Article.Reference.Should().Be("A-CT-9-24Vcc");
        d.Section.Should().BeGreaterThanOrEqualTo(1.5);
        d.Notes.Should().BeEmpty();
    }

    [Fact]
    public void Each_starting_method_has_its_own_rule()
    {
        var yd = Selector.Design(new MotorFeederRequest(7.5, MotorStart.StarDelta));
        yd.Contactor!.Article.Reference.Should().Be("A-CT-9-24Vcc", "15,5 / √3 = 8,9 A");
        yd.Notes.Should().Contain(FeederNote.StarDeltaCurrents);
        var vf = Selector.Design(new MotorFeederRequest(3, MotorStart.Drive));
        vf.Drive!.Article.Reference.Should().Be("A-VF-4");
        vf.Contactor!.Article.Reference.Should().Be("A-CT-9-24Vcc", "contacteur de ligne coupé par l'arrêt d'urgence");
    }

    [Fact]
    public void The_nameplate_the_manufacturer_and_the_coil_are_respected()
    {
        Selector.Design(new MotorFeederRequest(4, NameplateCurrent: 9.6)).Contactor!.Article.Reference.Should().Be("A-CT-12-24Vcc");
        Selector.Design(new MotorFeederRequest(1.5, Manufacturer: "fictif b")).Breaker!.Article.Manufacturer.Should().Be("FICTIF B");
        Selector.Design(new MotorFeederRequest(4, CoilVoltage: 230, CoilKind: "AC")).Contactor!.Article.Reference.Should().Be("A-CT-9-230Vca");
    }

    [Fact]
    public void One_manufacturer_for_the_whole_feeder_is_preferred_to_a_mix()
    {
        var s = new EquipmentSelector(new[] { AutomationKit.Breaker("6..9", "FICTIF A"), AutomationKit.Breaker("6..10", "FICTIF B"), AutomationKit.Contactor(9, man: "FICTIF B"), AutomationKit.Contactor(12, "48Vcc") });
        var d = s.Design(new MotorFeederRequest(4));
        d.Breaker!.Article.Manufacturer.Should().Be("FICTIF B");
        d.Request.Manufacturer.Should().BeEmpty();
        s.Design(new MotorFeederRequest(4, CoilVoltage: 110)).Breaker!.Article.Manufacturer.Should().Be("FICTIF A", "aucun ensemble complet : le plus fin");
    }

    [Fact]
    public void Nothing_suitable_gives_no_reference_and_says_why()
    {
        var big = Selector.Design(new MotorFeederRequest(45));
        (big.Breaker, big.Contactor).Should().Be((null, null));
        big.Notes.Should().Contain(new[] { FeederNote.NoBreaker, FeederNote.NoContactor });
        new EquipmentSelector(Array.Empty<Article>()).Design(new MotorFeederRequest(4)).Notes.Should().Equal(FeederNote.NoCatalog, FeederNote.LengthUnknown);
        Selector.Design(new MotorFeederRequest(500)).Notes.Should().Equal(FeederNote.CurrentUnknown);
    }

    [Fact]
    public void A_bigger_protection_never_gives_a_smaller_cable()
    {
        double last = 0;
        foreach (var (_, amps) in MotorCurrents.Table400V)
        {
            if (EquipmentSelector.Section(amps, amps * 1.4) is not { } s) break;
            s.Should().BeGreaterThanOrEqualTo(last);
            last = s;
        }
        last.Should().BeGreaterThan(10);
    }

    // ---------- report des données ----------

    [Fact]
    public void Reference_data_follow_the_reference_but_never_overwrite_a_typed_value()
    {
        var a = ReferenceProfiles.Read(AutomationKit.Contactor(9));
        var b = ReferenceProfiles.Read(AutomationKit.Contactor(18));
        var one = ReferenceData.Merge(ValueMap.Empty, a, null, "A-CT-9-24Vcc");
        one[ReferenceData.Rating].Should().Be("9");
        one[ReferenceData.Contacts].Should().Be("3P+1NO+1NC");
        one[ReferenceData.CoilVoltage].Should().Be("24 V DC");
        ReferenceData.Merge(one, a, a, "A-CT-9-24Vcc").Should().Equal(one, "report répété : rien ne change");
        ReferenceData.Merge(one, b, a, "B")[ReferenceData.Rating].Should().Be("18");
        ReferenceData.Merge(one.With(ReferenceData.Rating, "7"), b, a, "B")[ReferenceData.Rating].Should().Be("7");
        ReferenceData.Merge(one, null, a, "").Should().BeEmpty("référence retirée : ses données partent avec elle");
    }

    [Fact]
    public void Auxiliary_blocks_add_their_contacts()
    {
        var block = AutomationKit.A("BLOC", "Bloc de contacts auxiliaires", "F", ("Contacts", "2 NO"));
        EquipmentCategories.Of(block).Should().Be("auxcontact");
        var catalog = new InMemoryArticleCatalog(new[] { AutomationKit.Contactor(9), block });
        ReferenceData.Of(ArticleRefText.Parse("A-CT-9-24Vcc; 2*BLOC").Entries, catalog)!.Contacts.Should().Be(new ContactCapacity(3, 5, 1, 0));
    }

    // ---------- circuits terminaux ----------

    private static CircuitSelector CircuitsOf(params Article[] articles) => new EquipmentSelector(articles).Circuits;
    private static CircuitSelector Circuits => CircuitsOf(AutomationKit.CircuitArticles().ToArray());

    [Theory]
    [InlineData(CircuitUse.Lighting, 0.8, "A-DD-10-1P+N-CA30", 1.5)]
    [InlineData(CircuitUse.Sockets, 1, "A-DD-16-1P+N-CA30", 2.5)]
    [InlineData(CircuitUse.Sockets, 4, "A-DD-20-1P+N-CA30", 2.5)]
    [InlineData(CircuitUse.ThreePhaseSocket, 9, "A-DD-16-3P+N-CA30", 2.5)]
    public void A_circuit_gets_the_smallest_30_mA_protection_and_its_usual_section(CircuitUse use, double kw, string reference, double section)
    {
        var d = Circuits.Design(new CircuitRequest(use, kw));
        d.Protection!.Article.Reference.Should().Be(reference);
        d.Residual.Should().BeNull();
        d.Section.Should().Be(section);
    }

    [Fact]
    public void A_brand_without_combined_breaker_gets_a_residual_switch_and_a_breaker()
    {
        var d = Circuits.Design(new CircuitRequest(CircuitUse.Sockets, 3, Manufacturer: "fictif b"));
        d.Protection!.Article.Reference.Should().Be("B-DJ-16-1P+N-C", "jamais la courbe D");
        d.Residual!.Article.Reference.Should().Be("B-ID-25-2P-A30");
        Circuits.Design(new CircuitRequest(CircuitUse.Heating, 6, Manufacturer: "FICTIF B")).Protection!.Article.Manufacturer.Should().Be("FICTIF A", "aucun 32 A dans la marque préférée");
    }

    [Fact]
    public void An_overloaded_or_unprotected_circuit_is_never_given_a_reference()
    {
        var over = Circuits.Design(new CircuitRequest(CircuitUse.Lighting, 5));
        (over.Protection, over.Section).Should().Be((null, null));
        over.Notes.Should().Contain(CircuitNote.Overload);
        CircuitsOf(AutomationKit.Modular(16, "1P+N")).Design(new CircuitRequest(CircuitUse.Sockets, 1)).Notes.Should().Contain(CircuitNote.NoCatalog);
        var weak = CircuitsOf(AutomationKit.Residual(16, "1P+N", milliamps: 300), AutomationKit.Residual(63, "1P+N")).Design(new CircuitRequest(CircuitUse.Sockets, 1));
        weak.Protection.Should().BeNull("300 mA ne protège pas les personnes, 63 A dépasse le circuit");
        weak.Notes.Should().Contain(CircuitNote.NoProtection);
        weak.Section.Should().Be(2.5);
    }

    [Fact]
    public void Single_phase_circuits_are_spread_over_the_three_phases()
    {
        CircuitDesign D(CircuitUse use, double kw) => Circuits.Design(new CircuitRequest(use, kw));
        CircuitSelector.Balance(new[] { D(CircuitUse.Lighting, 0.5), D(CircuitUse.Sockets, 3), D(CircuitUse.ThreePhaseSocket, 9), D(CircuitUse.Heating, 2), D(CircuitUse.Heating, 1) })
            .Should().Equal(3, 1, 0, 2, 3);
    }

    [Theory]
    // calcul à la main : u = (0,0231375 · L / S · cos φ + 0,00008 · L · sin φ) · I, rapporté à 230 V (deux fois en monophasé)
    [InlineData(100, 1.5, 4.86, false)]
    [InlineData(150, 2.5, 4.39, true)]
    public void A_long_motor_cable_gets_the_section_that_holds_the_voltage_drop(double length, double section, double percent, bool raised)
    {
        var d = Selector.Design(new MotorFeederRequest(4, Length: length));
        d.Section.Should().Be(section);
        d.Drop!.Percent.Should().BeApproximately(percent, 0.01);
        d.Notes.Contains(FeederNote.CableRaised).Should().Be(raised);
        d.Notes.Should().NotContain(FeederNote.LengthUnknown);
    }

    [Fact]
    public void Lighting_is_held_to_3_percent_and_a_lower_voltage_drops_more()
    {
        var d = Circuits.Design(new CircuitRequest(CircuitUse.Lighting, 0.8, Length: 100));
        d.Section.Should().Be(2.5, "4,67 % en 1,5 mm² ; 2,80 % en 2,5 mm²");
        d.Drop!.Initial.Should().BeApproximately(4.67, 0.01);
        d.Drop.Percent.Should().BeApproximately(2.80, 0.01);
        d.Notes.Should().Contain(CircuitNote.CableRaised);
        CableDrop.Motor(1.5, 50, 5, 230).Percent.Should().BeApproximately(CableDrop.Motor(1.5, 50, 5, 400).Percent * 230 / (230 / Math.Sqrt(3)), 1e-9);
    }

    [Fact]
    public void An_impossible_length_keeps_the_section_of_the_current_and_says_so()
    {
        var known = Selector.Design(new MotorFeederRequest(4));
        var d = Selector.Design(new MotorFeederRequest(4, Length: 100000));
        d.Section.Should().Be(known.Section);
        d.Drop!.Fits.Should().BeFalse();
        d.Notes.Should().Contain(FeederNote.DropTooHigh).And.NotContain(FeederNote.CableRaised);
        Circuits.Design(new CircuitRequest(CircuitUse.Sockets, 3, Length: 100000)).Notes.Should().Contain(CircuitNote.DropTooHigh);
    }

    [Theory]
    [InlineData("35", 35.0)]
    [InlineData("12,5 m", 12.5)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("NaN", null)]
    [InlineData("1e9", null)]
    [InlineData("loin", null)]
    [InlineData("", null)]
    public void Lengths_are_read(string text, double? metres) => CableDrop.ParseLength(text).Should().Be(metres);
}
