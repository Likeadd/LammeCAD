using LammeCAD.Domain.Projects;
using FluentAssertions;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Exchange.See;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange.See;

/// <summary>Projet inventé de toutes pièces (aucune donnée d'un vrai dossier) : arrivée, disjoncteur, renvois, borne, câble, automate.</summary>
public class SeeProjectConverterTests
{
    private static SymbolDefinition Sym(string key, SymbolRole role, params (string Id, double X, double Y)[] pins) => new()
    {
        Key = key, Name = key, Category = "t", Role = role, ConnectionPoints = pins.Select(p => new ConnectionPoint { Id = p.Id, Position = new Point2(p.X, p.Y) }).ToValueList(),
    };

    private static InMemorySymbolCatalog Catalog() => new(new[]
    {
        Sym("iec.prot.breaker1pn", SymbolRole.Protection, ("1", 0, -10), ("2", 0, 10), ("N1", 10, -10), ("N2", 10, 10)),
        Sym("iec.terminal.single", SymbolRole.Terminal, ("1", 0, -5), ("2", 0, 5)) with { InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }) },
        Sym("iec.term.flag_in", SymbolRole.OffPageIn, ("1", 0, 0)),
        Sym("iec.flag.offpage_out", SymbolRole.OffPageOut, ("1", 0, 0)),
    });

    private static SeeSheet Sheet(long id, string number, int type = SeeSheet.Drawing, string group = "SCHEMA\\") => new(id, type, group, number, (int)id, 5, "Folio " + number, "A");

    private static SeeSymbol S(long id, long sheet, double x, double y, string tag = "", int function = 0, double w = 2, double h = 2, long? reference = null, ValueMap? attributes = null) =>
        new(id, sheet, tag, 0, reference, x, y, 0, 1, 1, function, -w, -h, w, h, "", attributes ?? ValueMap.Empty);

    private static ValueMap Map(params (string K, string V)[] v) => v.Aggregate(ValueMap.Empty, (m, p) => m.With(p.K, p.V));

    /// <summary>Folio 1 : arrivée 100 → disjoncteur Q1 (neutre à gauche) → renvoi ; folio 2 : renvoi → borne X1:1 → câble.</summary>
    private static SeeProjectData Data() => new("Essai", "5250000")
    {
        Sheets = ValueList.Of(Sheet(1, "1"), Sheet(2, "2"), Sheet(3, "3", SeeSheet.Generated), Sheet(4, "1", SeeSheet.Drawing, "ANNEXES\\"), Sheet(5, "9", SeeSheet.Internal)),
        Symbols = ValueList.Of(S(10, 1, 20, 40, "Q1"), S(11, 1, 20, 30, function: SeeSymbol.Out, reference: 70), S(12, 2, 10, 40, function: SeeSymbol.In, reference: 70),
            S(13, 2, 10, 30, "X1"), S(14, 2, 10, 20, function: SeeSymbol.Out, reference: 71), S(15, 2, 10, 25)),
        Pins = ValueList.Of(new SeePin(100, 10, "N", 18, 42, 1), new SeePin(101, 10, "N", 18, 38, 2), new SeePin(102, 10, "1", 20, 42, 3), new SeePin(103, 10, "2", 20, 38, 4),
            new SeePin(110, 11, "", 20, 30, 4), new SeePin(120, 12, "", 10, 40, 4), new SeePin(130, 13, "", 10, 31, 4), new SeePin(131, 13, "", 10, 29, 4), new SeePin(140, 14, "", 10, 20, 4)),
        Segments = ValueList.Of(new SeeSegment(200, 1, 18, 42, 18, 50, 1), new SeeSegment(201, 1, 20, 42, 20, 46, 3), new SeeSegment(202, 1, 20, 46, 20, 50, 3),
            new SeeSegment(203, 1, 20, 38, 20, 30, 4), new SeeSegment(204, 2, 10, 40, 10, 31, 4), new SeeSegment(205, 2, 10, 29, 10, 20, 4)),
        Nets = ValueList.Of(new SeeNet(1, "N0", 5, "1.5"), new SeeNet(2, "N1", 5, ""), new SeeNet(3, "L0", 1, "2,5"), new SeeNet(4, "L1", 1, "")),
        References = ValueList.Of(new SeeReference(70, "12"), new SeeReference(71, "")),
        Strips = ValueList.Of(new SeeStrip(300, "X1"), new SeeStrip(301, "X9")),
        Terminals = ValueList.Of(new SeeTerminal(310, 300, "1", 1, 1, 13), new SeeTerminal(311, 300, "", 12, 2, null)),
        Cables = ValueList.Of(new SeeCable(400, null, "W1", "", "1.5", 0, "", "")),
        Cores = ValueList.Of(new SeeCore(410, 400, 1, "BN", "BU", "1.5", false, 205, 15, 310)),
        Articles = ValueList.Of(new SeeArticle(10, "DISJIND", "REF-1", 1), new SeeArticle(10, "DISJIND", "REF-2", 1)),
        Texts = ValueList.Of(new SeeText(500, 1, "ligne 1#ligne 2", 3, 3, 80, 90)),
        Graphics = ValueList.Of(new SeeGraphic(600, 1, 1, ValueList.Of(1d, 1, 5, 1)), new SeeGraphic(601, 1, 4, default)),
        Revisions = ValueList.Of(new SeeRevision("A", 1, "2020-08-19", "Dessinateur", "Création")),
    };

    private static ExchangePlan Run(SeeProjectData d)
    {
        var r = SeeProjectConverter.Convert(d, Catalog(), new Guid("11111111-1111-4111-8111-111111111111"));
        r.IsOk.Should().BeTrue(r.IsOk ? "" : string.Join("\n", r.Error!.Items.Where(i => i.Outcome == ItemOutcome.Error).Select(i => i.Message)));
        return r.Value!;
    }

    private static PotentialResult Potentials(ExchangePlan p)
    {
        var all = Catalog().All.Concat(p.Entities.OfType<EmbeddedSymbol>().Select(e => e.Definition));
        return new PotentialEngine(new InMemorySymbolCatalog(all)).Compute(p.Entities.OfType<FolioEntity>());
    }

    [Fact]
    public void Folios_keep_their_number_and_generated_or_internal_sheets_are_reported()
    {
        var p = Run(Data());
        p.Entities.OfType<Folio>().OrderBy(f => f.Number).Select(f => (f.Number, f.Title, Section: f.Properties.TryGetValue(FolioProps.Section, out var s) ? s : ""))
            .Should().Equal((1, "Folio 1", ""), (2, "Folio 2", ""), (3, "Folio 1", "ANNEXES"));
        p.Report.Items.Count(i => i.Kind == "folio" && i.Outcome == ItemOutcome.Missing).Should().Be(2);
        p.Entities.OfType<ProjectInfo>().Single().Revisions.Should().ContainSingle(r => r.Index == "A" && r.Date == "2020-08-19" && r.Description == "Création");
    }

    [Fact]
    public void Breaker_uses_the_library_symbol_turned_so_that_neutral_stays_on_its_wire()
    {
        var p = Run(Data());
        var q = p.Entities.OfType<SymbolInstance>().Single(s => s.Tag == "Q1");
        (q.SymbolKey, q.Mirror).Should().Be(("iec.prot.breaker1pn", true));
        var wires = p.Entities.OfType<Wire>().ToList();
        var pot = Potentials(p);
        pot.OfPin(q.Id, "N1")!.Members.Should().Contain(m => m.Entity == wires.Single(w => w.Number == "N0").Id);
        var component = p.Entities.OfType<Component>().Single(c => c.Tag == "Q1");
        component.ArticleRef.Should().Be("REF-1; REF-2", "chaque matériel de l'équipement est repris");
    }

    [Fact]
    public void Wires_are_joined_numbered_classed_and_potentials_cross_the_folios()
    {
        var p = Run(Data());
        var wires = p.Entities.OfType<Wire>().ToList();
        wires.Should().HaveCount(5, "deux traits alignés sans dérivation forment un seul fil");
        wires.Single(w => w.Number == "L0").Should().Match<Wire>(w => w.Class == "power" && w.WireType == "2.5 mm²" && w.NumberLocked && w.Points.Count == 2);
        var pot = Potentials(p);
        wires.Where(w => w.Number == "L1").Select(w => pot.OfWire(w.Id)!.Id).Distinct().Should().ContainSingle("le renvoi relie les folios 1 et 2");
        p.Report.Items.Count(i => i.Kind == "connection" && i.Outcome == ItemOutcome.Imported).Should().Be(5);
        p.Report.Lost.Should().BeEmpty();
    }

    [Fact]
    public void Two_potentials_with_the_same_label_stay_apart()
    {
        var d = Data();
        d = d with
        {
            Nets = d.Nets.Append(new SeeNet(9, "L1", 1, "")).ToValueList(),
            Symbols = d.Symbols.Append(S(20, 1, 40, 30, function: SeeSymbol.Out, reference: 72)).Append(S(21, 2, 40, 40, function: SeeSymbol.In, reference: 72)).ToValueList(),
            Pins = d.Pins.Append(new SeePin(220, 20, "", 40, 30, 9)).Append(new SeePin(221, 21, "", 40, 40, 9)).ToValueList(),
            References = d.References.Append(new SeeReference(72, "13")).ToValueList(),
        };
        var p = Run(d);
        p.Entities.OfType<SymbolInstance>().Where(s => s.Attributes.ContainsKey("label")).Select(s => s.Attributes["label"]).Distinct().Should().BeEquivalentTo("L1-R12", "L1-R13");
        p.Report.Lost.Should().BeEmpty();
    }

    [Fact]
    public void Potentials_joined_by_geometry_are_listed_as_losses()
    {
        var d = Data();
        d = d with { Segments = d.Segments.Append(new SeeSegment(290, 1, 18, 38, 20, 38, null)).ToValueList() };
        Run(d).Report.Lost.Should().ContainSingle(l => l.Kind == "potential" && l.Message.Contains("N1") && l.Message.Contains("L1"));
    }

    [Fact]
    public void Terminals_and_cables_are_linked_and_doubtful_colours_are_reported()
    {
        var p = Run(Data());
        var strip = p.Entities.OfType<TerminalStrip>().Single();
        strip.Tag.Should().Be("X1");
        var terminal = p.Entities.OfType<Terminal>().Single();
        terminal.Number.Should().Be("1");
        var symbol = p.Entities.OfType<SymbolInstance>().Single(s => s.SymbolKey == "iec.terminal.single");
        symbol.Tag.Should().Be("X1");
        var core = p.Entities.OfType<CableCore>().Single();
        (core.Color, core.CrossSection, core.From!.Symbol).Should().Be(("BU", 1.5, symbol.Id));
        core.Wire.Should().NotBeNull();
        p.Report.Items.Select(i => i.Kind).Should().Contain(new[] { "strip", "terminal-accessory", "cable-length" }).And.Contain("core");
    }

    [Fact]
    public void Plc_keeps_addresses_by_position_and_reports_a_contradiction()
    {
        static SeeSymbol Channel(long id, int n, string channel) => S(id, 6, 10 + (10 * n), 20, "1AI" + n, SeeSymbol.Analog, 3, 2,
            attributes: Map(("ADDRESS", $"2 : 0 : 3 : {n}"), ("CHANNEL", channel), ("COMMENT1", n == 0 ? "Pression" : "---")));
        var d = Data();
        d = d with
        {
            Sheets = d.Sheets.Append(Sheet(6, "20")).ToValueList(),
            Symbols = d.Symbols.Append(S(60, 6, 5, 10, "1-AI2", SeeSymbol.CardHeader, 1, 1, attributes: Map(("STATION", "API1"), ("RACK", "0"), ("MODULE", "3"), ("CODE", "AI2"))))
                .Append(Channel(61, 0, "0")).Append(Channel(62, 1, "5")).ToValueList(),
            Pins = d.Pins.Append(new SeePin(610, 61, "1+", 10, 20, null)).Append(new SeePin(611, 61, "", 12, 18, null)).Append(new SeePin(620, 62, "2+", 20, 20, null)).ToValueList(),
        };
        var p = Run(d);
        p.Entities.OfType<PlcDevice>().Single().Addressing.Should().Be(PlcAddressFormat.ByPosition("2"));
        p.Entities.OfType<IoModule>().Single().Should().Match<IoModule>(m => m.Rack == 0 && m.Slot == 3 && m.Blocks.Single() == new IoBlock(IoType.AI, 2));
        p.Entities.OfType<IoPoint>().OrderBy(i => i.Channel).Select(i => (i.Channel, i.Address, i.AddressLocked, i.Comment)).Should().Equal((0, "2 : 0 : 3 : 0", true, "Pression"), (1, "2 : 0 : 3 : 1", true, ""));
        p.Report.Items.Should().ContainSingle(i => i.Kind == "io" && i.Outcome == ItemOutcome.Converted && i.Message.Contains("voie 1 retenue"));
        p.Entities.OfType<Folio>().Single(f => f.Number == 20).Kind.Should().Be(FolioKind.Plc);
    }

    [Fact]
    public void Large_device_is_split_in_parts_that_keep_every_wired_pin()
    {
        var d = Data();
        d = d with
        {
            Symbols = d.Symbols.Append(S(30, 2, 40, 30, "AL1", w: 16, h: 12)).ToValueList(),
            Pins = d.Pins.Append(new SeePin(330, 30, "L", 24, 40, 1)).Append(new SeePin(331, 30, "+", 56, 20, 2)).ToValueList(),
        };
        var p = Run(d);
        var parts = p.Entities.OfType<SymbolInstance>().Where(s => s.Tag == "AL1").ToList();
        parts.Should().HaveCountGreaterThan(1);
        var defs = p.Entities.OfType<EmbeddedSymbol>().ToDictionary(e => e.Definition.Key, e => e.Definition);
        parts.SelectMany(s => defs[s.SymbolKey].ConnectionPoints.Select(c => c.Label)).Should().BeEquivalentTo("L", "+");
        foreach (var def in defs.Values) SymbolValidator.Validate(def).Should().BeEmpty(def.Key);
        p.Report.Lost.Should().NotContain(l => l.Kind == "pin");
    }

    [Fact]
    public void Aberrant_size_gives_a_frame_and_listed_losses_without_hanging()
    {
        var d = Data();
        d = d with
        {
            Symbols = d.Symbols.Append(S(31, 2, 40, 30, "AL9", w: 100_000, h: 100_000)).ToValueList(),
            Pins = d.Pins.Append(new SeePin(332, 31, "L", 40, 40, 1)).ToValueList(),
        };
        var p = Run(d);
        p.Report.Items.Should().ContainSingle(i => i.Kind == "symbol" && i.Outcome == ItemOutcome.Missing && i.Message.Contains("aberrant"));
        p.Report.Lost.Should().Contain(l => l.Kind == "pin" && l.Message.Contains("AL9"));
    }

    [Fact]
    public void Two_cards_on_one_folio_stay_apart_and_mixed_cards_count_channels_per_type()
    {
        static SeeSymbol Card(long id, double x, string module) => S(id, 6, x, 10, "A" + module, SeeSymbol.CardHeader, 1, 1, attributes: Map(("STATION", "1"), ("RACK", "0"), ("MODULE", module)));
        static SeeSymbol Io(long id, double x, int function, string address) => S(id, 6, x, 20, "IO" + id, function, 2, 2, attributes: Map(("ADDRESS", address), ("CHANNEL", address[^1..])));
        var d = Data();
        d = d with
        {
            Sheets = d.Sheets.Append(Sheet(6, "20")).ToValueList(),
            Symbols = d.Symbols.Append(Card(70, 10, "1")).Append(Card(71, 100, "2"))
                .Append(Io(72, 10, SeeSymbol.DigitalIn, "1 : 0 : 1 : 0")).Append(Io(73, 20, SeeSymbol.DigitalOut, "1 : 0 : 1 : 0")).Append(Io(74, 100, SeeSymbol.DigitalIn, "1 : 0 : 2 : 0")).ToValueList(),
            Pins = d.Pins.Append(new SeePin(720, 72, "1", 10, 20, null)).Append(new SeePin(730, 73, "1", 20, 20, null)).Append(new SeePin(740, 74, "1", 100, 20, null)).ToValueList(),
        };
        var p = Run(d);
        p.Entities.OfType<PlcDevice>().Single().Addressing.Should().Be(PlcAddressFormat.ByPosition("1"));
        var modules = p.Entities.OfType<IoModule>().OrderBy(m => m.Slot).ToList();
        modules.Select(m => m.Slot).Should().Equal(1, 2);
        modules[0].Blocks.Should().Equal(new IoBlock(IoType.DI, 1), new IoBlock(IoType.DO, 1));
        p.Report.Items.Should().NotContain(i => (i.Kind == "io" || i.Kind == "io-card") && i.Outcome == ItemOutcome.Converted);
    }

    [Fact]
    public void Duplicate_ids_are_refused_as_damaged_data()
    {
        var d = Data();
        d = d with { Nets = d.Nets.Append(d.Nets[0]).ToValueList() };
        FluentActions.Invoking(() => SeeProjectConverter.Convert(d, Catalog(), Guid.NewGuid())).Should().Throw<InvalidDataException>().WithMessage("*en double*");
    }

    [Fact]
    public void Wired_pins_off_the_grid_are_reported_as_losses()
    {
        var d = Data();
        d = d with
        {
            Symbols = d.Symbols.Append(S(40, 2, 40, 30, "U1")).ToValueList(),
            Pins = d.Pins.Append(new SeePin(440, 40, "1", 40.3, 30, 1)).ToValueList(),
        };
        Run(d).Report.Lost.Should().ContainSingle(l => l.Kind == "pin" && l.Message.Contains("U1"));
    }

    [Fact]
    public void Texts_lines_and_unknown_graphics()
    {
        var p = Run(Data());
        p.Entities.OfType<TextItem>().Should().Contain(t => t.Text == "ligne 1\nligne 2" && t.Angle == 270);
        p.Entities.OfType<GraphicShape>().Should().ContainSingle();
        p.Report.Items.Should().ContainSingle(i => i.Kind == "graphic" && i.Outcome == ItemOutcome.Unrecognized);
    }

    [Fact]
    public void Title_block_fields_fill_the_project_info_and_the_others_are_reported()
    {
        var d = Data() with { Info = Map(("01", "ARMOIRE"), ("02", "CLIENT"), ("03", "AFF-1"), ("04", "Usine"), ("06", "72000 Ville"), ("09", "SOCIETE"), ("14", "X-9")) };
        var p = Run(d);
        var info = p.Entities.OfType<ProjectInfo>().Single();
        (info.Client, info.Job).Should().Be(("CLIENT", "AFF-1"));
        info.Settings["project.description"].Should().Be("ARMOIRE");
        info.Settings["project.address"].Should().Be("Usine, 72000 Ville");
        info.Settings["titleblock.company"].Should().Be("SOCIETE");
        p.Report.Items.Should().ContainSingle(i => i.Kind == "title-block" && i.Outcome == ItemOutcome.Missing && i.Message.Contains("X-9"));
    }

    [Fact]
    public void Fibre_cable_and_network_potentials_get_their_wire_class_and_short_strokes_are_lines()
    {
        var d = Data() with
        {
            Nets = ValueList.Of(new SeeNet(1, "N0", 5, ""), new SeeNet(2, "N1", 11, ""), new SeeNet(3, "L0", 10, ""), new SeeNet(4, "L1", 1, "")),
            Cables = ValueList.Of(new SeeCable(400, null, "ARM/SCAN_FO", "", "", 0, "", "")),
            Graphics = ValueList.Of(new SeeGraphic(600, 1, 4, ValueList.Of(1d, 1, 1.2, 1.1))),
        };
        var p = Run(d);
        var classes = p.Entities.OfType<Wire>().Select(w => w.Class).ToHashSet();
        classes.Should().Contain(new[] { "fiber", "network" });
        p.Entities.OfType<GraphicShape>().Should().ContainSingle(g => g.Kind == ShapeKind.Line);
    }

    [Fact]
    public void Same_source_and_seed_give_the_same_project() => Run(Data()).Entities.Should().Equal(Run(Data()).Entities);

    [Fact]
    public void Signatories_voltages_end_stops_cable_construction_and_translations_are_taken_over()
    {
        var d = Data();
        d = d with
        {
            Language = "fr",
            Sheets = d.Sheets.Select(s => s.Id == 1 ? s with { DrawnBy = "M.P", DrawnDate = "2020-08-19", CheckedBy = "J.V", ApprovedBy = "R.C" } : s).ToValueList(),
            Nets = d.Nets.Select(n => n.Id == 3 ? n with { Voltage = "+24VDC" } : n.Id == 4 ? n with { Label = "", Voltage = "0VDC" } : n).ToValueList(),
            Strips = ValueList.Of(new SeeStrip(300, "X1") { StopClass = "BDJACC", StopCode = "BUT-1", Stops = 2 }, new SeeStrip(301, "X9") { StopClass = "BDJACC", Stops = 2 }),
            Terminals = d.Terminals.Add(new SeeTerminal(312, 301, "1", 1, 1, null)),
            Cables = ValueList.Of(new SeeCable(400, null, "W1", "", "1.5", 0, "", "") { Twisted = true, Shielded = true }),
            Texts = ValueList.Of(new SeeText(500, 1, "Armoire", 3, 3, 80, 0) { Translations = Map(("en", "Cabinet"), ("de", "Schrank")) }),
        };
        var p = Run(d);

        var folio = p.Entities.OfType<Folio>().Single(f => f.Number == 1);
        folio.Properties[FolioSignatures.DrawnBy].Should().Be("M.P");
        folio.Properties[FolioSignatures.DrawnDate].Should().Be("2020-08-19");
        folio.Properties[FolioSignatures.ApprovedBy].Should().Be("R.C");
        p.Report.Items.Should().Contain(i => i.Kind == "signatures" && i.Outcome == ItemOutcome.Converted);

        var info = p.Entities.OfType<ProjectInfo>().Single();
        info.Settings[PotentialVoltages.Prefix + "L0"].Should().Be("+24VDC");
        p.Report.Items.Should().Contain(i => i.Kind == "voltage" && i.Outcome == ItemOutcome.Missing, "tension sur une équipotentielle sans nom");

        StripAccessories.Text(p.Entities.OfType<TerminalStrip>().Single(s => s.Tag == "X1"), info).Should().Be("2*BUT-1");
        p.Report.Items.Should().Contain(i => i.Kind == "strip-stops" && i.Outcome == ItemOutcome.Missing && i.Message.Contains("BDJACC"));

        CableConstruction.Of(p.Entities.OfType<Cable>().Single()).Should().Be(CableConstruction.TwistedShielded);

        var glossary = p.Entities.OfType<TextGlossary>().Single();
        glossary.Entries.Single().Should().Be(new GlossaryEntry("Armoire", Map(("en", "Cabinet"), ("de", "Schrank"))));
        ProjectTranslation.Translator(p.Entities, info with { Settings = info.Settings.With(ProjectTranslation.Setting, "en") })("Armoire").Should().Be("Cabinet");
    }
}
