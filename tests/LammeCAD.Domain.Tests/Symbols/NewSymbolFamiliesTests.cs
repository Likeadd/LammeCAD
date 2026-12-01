using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Potentials.PotentialTestKit;

namespace LammeCAD.Domain.Tests.Symbols;

/// <summary>Familles L5-a (spec 16 § 3) : table de clés, géométrie des broches, liens internes, potentiels.
/// Tableau normatif : À VALIDER par un électricien/BE avant usage réel.</summary>
public class NewSymbolFamiliesTests
{
    private static readonly string[] NewFiles =
    {
        "assets/symbols/iec/meas_a.json", "assets/symbols/iec/safe_a.json", "assets/symbols/iec/conn_a.json",
        "assets/symbols/ansi/meas_a.json", "assets/symbols/ansi/sens_a.json", "assets/symbols/ansi/term_a.json", "assets/symbols/ansi/elec_a.json",
    };

    // (clé, rôle, nombre de broches, catégorie) : 63 symboles ajoutés (spec § 3.2)
    private static readonly (string Key, string Role, int Pins, string Category)[] Expected =
    {
        ("iec.meas.ammeter", "Indicator", 2, "Mesure"),
        ("iec.meas.voltmeter", "Indicator", 2, "Mesure"),
        ("iec.meas.frequency_meter", "Indicator", 2, "Mesure"),
        ("iec.meas.ohmmeter", "Indicator", 2, "Mesure"),
        ("iec.meas.thermometer", "Indicator", 2, "Mesure"),
        ("iec.meas.wattmeter", "Generic", 4, "Mesure"),
        ("iec.meas.varmeter", "Generic", 4, "Mesure"),
        ("iec.meas.power_factor_meter", "Generic", 4, "Mesure"),
        ("iec.meas.energy_meter_1ph", "Generic", 4, "Mesure"),
        ("iec.meas.energy_meter_3ph", "Generic", 8, "Mesure"),
        ("iec.meas.phase_sequence", "Indicator", 3, "Mesure"),
        ("iec.meas.recorder", "Generic", 2, "Mesure"),
        ("iec.safe.light_curtain_emitter", "Sensor", 3, "Sécurité machine"),
        ("iec.safe.light_curtain_receiver", "Sensor", 4, "Sécurité machine"),
        ("iec.safe.safety_mat", "Sensor", 4, "Sécurité machine"),
        ("iec.safe.interlock_2nc", "Generic", 4, "Sécurité machine"),
        ("iec.safe.positive_opening_limit_nc", "ContactNc", 2, "Sécurité machine"),
        ("iec.safe.guard_lock_coil", "Coil", 2, "Sécurité machine"),
        ("iec.safe.two_hand_control", "Generic", 8, "Sécurité machine"),
        ("iec.safe.estop_2nc", "Generic", 4, "Sécurité machine"),
        ("iec.safe.safety_relay_module", "Generic", 10, "Sécurité machine"),
        ("iec.conn.shielded_conductor", "Generic", 2, "Conducteurs et liaisons"),
        ("iec.conn.twisted_pair", "Generic", 4, "Conducteurs et liaisons"),
        ("iec.conn.coax", "Generic", 4, "Conducteurs et liaisons"),
        ("iec.conn.fiber_optic", "Generic", 2, "Conducteurs et liaisons"),
        ("iec.conn.conductors_n", "Generic", 0, "Conducteurs et liaisons"),
        ("iec.conn.neutral_mark", "Generic", 0, "Conducteurs et liaisons"),
        ("iec.conn.pe_mark", "Generic", 0, "Conducteurs et liaisons"),
        ("iec.conn.pen_mark", "Generic", 0, "Conducteurs et liaisons"),
        ("ansi.meas.ammeter", "Indicator", 2, "Mesure"),
        ("ansi.meas.voltmeter", "Indicator", 2, "Mesure"),
        ("ansi.meas.frequency_meter", "Indicator", 2, "Mesure"),
        ("ansi.meas.elapsed_time_meter", "Indicator", 2, "Mesure"),
        ("ansi.meas.wattmeter", "Generic", 4, "Mesure"),
        ("ansi.meas.power_factor_meter", "Generic", 4, "Mesure"),
        ("ansi.meas.watthour_meter", "Generic", 4, "Mesure"),
        ("ansi.sens.flow_no", "ContactNo", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.flow_nc", "ContactNc", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.level_nc", "ContactNc", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.pressure_nc", "ContactNc", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.temp_no", "ContactNo", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.prox_nc", "ContactNc", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.foot_no", "ContactNo", 2, "Capteurs et contacts de procédé"),
        ("ansi.sens.foot_nc", "ContactNc", 2, "Capteurs et contacts de procédé"),
        ("ansi.term.terminal", "Terminal", 2, "Bornes et connecteurs"),
        ("ansi.term.plug_2p", "Connector", 2, "Bornes et connecteurs"),
        ("ansi.term.receptacle_2p", "Connector", 2, "Bornes et connecteurs"),
        ("ansi.term.plug_3p", "Connector", 3, "Bornes et connecteurs"),
        ("ansi.term.receptacle_3p", "Connector", 3, "Bornes et connecteurs"),
        ("ansi.term.plug_4p", "Connector", 4, "Bornes et connecteurs"),
        ("ansi.term.receptacle_4p", "Connector", 4, "Bornes et connecteurs"),
        ("ansi.term.splice", "Generic", 2, "Bornes et connecteurs"),
        ("ansi.term.chassis_ground", "Earth", 1, "Bornes et connecteurs"),
        ("ansi.elec.resistor", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.resistor_variable", "Generic", 3, "Électronique et composants"),
        ("ansi.elec.capacitor", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.capacitor_polar", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.inductor", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.diode", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.zener", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.led", "Generic", 2, "Électronique et composants"),
        ("ansi.elec.rectifier_bridge", "Generic", 4, "Électronique et composants"),
        ("ansi.elec.heater_element", "Generic", 2, "Électronique et composants"),
    };

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    /// <summary>Lève une exception si une clé est en double (ToDictionary).</summary>
    private static Dictionary<string, SymbolDefinition> NewSymbols() =>
        NewFiles.SelectMany(f => SymbolJson.ParseLibrary(File.ReadAllText(Path.Combine(Root(), f))).Symbols)
            .ToDictionary(s => s.Key, StringComparer.Ordinal);

    private static bool Near(Point2 a, Point2 b) => Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01;

    private static bool OnGrid(double v) => Math.Abs((v / SymbolValidator.Grid) - Math.Round(v / SymbolValidator.Grid)) < 1e-6;

    [Fact]
    public void Added_keys_have_the_planned_role_pin_count_and_category()
    {
        var defs = NewSymbols();
        var errors = new List<string>();
        foreach (var (key, role, pins, category) in Expected)
        {
            if (!defs.TryGetValue(key, out var s)) { errors.Add($"{key} : absent"); continue; }
            if (s.Role != Enum.Parse<SymbolRole>(role)) errors.Add($"{key} : rôle {s.Role}, attendu {role}");
            if (s.ConnectionPoints.Count != pins) errors.Add($"{key} : {s.ConnectionPoints.Count} broche(s), attendu {pins}");
            if (s.Category != category) errors.Add($"{key} : catégorie « {s.Category} », attendue « {category} »");
        }
        errors.Should().BeEmpty();
        defs.Count.Should().Be(Expected.Length, "aucun symbole non prévu dans les nouveaux fichiers");
    }

    [Fact]
    public void Skipped_ansi_variants_are_covered_by_existing_keys()
    {
        // Variantes écartées pour doublon fonctionnel (spec § 3.2) : temp_nc = thermostat, level_no = float_switch,
        // pressure_no = pressostat, limit_held_closed_no = limit_no, limit_held_open_nc = limit_nc.
        var root = Path.Combine(Root(), "assets", "symbols", "ansi");
        var existing = Directory.GetFiles(root, "*.json")
            .SelectMany(f => SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols)
            .ToDictionary(s => s.Key, StringComparer.Ordinal);
        existing["ansi.ctl.thermostat"].Role.Should().Be(SymbolRole.ContactNc);
        existing["ansi.ctl.float_switch"].Role.Should().Be(SymbolRole.ContactNo);
        existing["ansi.ctl.pressostat"].Role.Should().Be(SymbolRole.ContactNo);
        existing["ansi.ctl.limit_no"].Role.Should().Be(SymbolRole.ContactNo);
        existing["ansi.ctl.limit_nc"].Role.Should().Be(SymbolRole.ContactNc);
    }

    [Fact]
    public void Pins_are_on_the_grid_fit_in_60_mm_and_have_a_line_reaching_them()
    {
        var errors = new List<string>();
        foreach (var s in NewSymbols().Values)
        {
            var b = s.Bounds();
            if (b.Width > SymbolValidator.MaxExtent || b.Height > SymbolValidator.MaxExtent) errors.Add($"{s.Key} : encombrement {b.Width:0.#} x {b.Height:0.#}");
            foreach (var c in s.ConnectionPoints)
            {
                if (!OnGrid(c.Position.X) || !OnGrid(c.Position.Y)) errors.Add($"{s.Key} : broche {c.Id} hors grille");
                bool reached = s.Primitives.Any(p => p.Kind is PrimitiveKind.Line or PrimitiveKind.Polyline && p.Points.Any(q => Near(q, c.Position)));
                if (!reached) errors.Add($"{s.Key} : aucun trait ne aboutit à la broche {c.Id}");
            }
        }
        errors.Should().BeEmpty();
    }

    [Fact]
    public void Internal_links_reference_existing_pins_and_series_families_carry_them()
    {
        var defs = NewSymbols();
        foreach (var s in defs.Values)
        {
            var ids = s.ConnectionPoints.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var l in s.InternalLinks)
                foreach (var pin in l.Pins) ids.Should().Contain(pin, $"lien de {s.Key}");
        }

        defs["iec.conn.shielded_conductor"].InternalLinks.Select(l => l.Pins.ToArray()).Should().BeEquivalentTo(new[] { new[] { "1", "2" } });
        defs["iec.conn.twisted_pair"].InternalLinks.Select(l => l.Pins.ToArray()).Should().BeEquivalentTo(new[] { new[] { "1a", "2a" }, new[] { "1b", "2b" } });
        defs["iec.conn.coax"].InternalLinks.Select(l => l.Pins.ToArray()).Should().BeEquivalentTo(new[] { new[] { "1", "2" }, new[] { "S1", "S2" } });
        defs["ansi.term.terminal"].InternalLinks.Select(l => l.Pins.ToArray()).Should().BeEquivalentTo(new[] { new[] { "1", "2" } });
        defs["ansi.term.splice"].InternalLinks.Select(l => l.Pins.ToArray()).Should().BeEquivalentTo(new[] { new[] { "1", "2" } });
        defs["iec.conn.fiber_optic"].InternalLinks.Should().BeEmpty("la fibre optique n'a pas de continuité électrique");
        foreach (var k in new[] { "iec.conn.conductors_n", "iec.conn.neutral_mark", "iec.conn.pe_mark", "iec.conn.pen_mark" })
            defs[k].ConnectionPoints.Should().BeEmpty("annotation sans broche");
    }

    [Theory]
    [InlineData("iec.conn.shielded_conductor", true)]
    [InlineData("ansi.term.terminal", true)]
    [InlineData("iec.conn.fiber_optic", false)]
    public void Series_link_joins_both_wires_into_one_potential_and_fiber_keeps_two(string key, bool sameBySeriesLink)
    {
        var catalog = new InMemorySymbolCatalog(NewSymbols().Values);
        var folio = EntityId.New();
        var device = S(folio, "ansi.elec.resistor", -20, 0);
        var element = S(folio, key, 0, 0);
        var entities = new FolioEntity[]
        {
            device,
            element,
            W(folio, (-20, -10), (0, -10)),
            W(folio, (0, 10), (-20, 10)),
        };

        var r = new PotentialEngine(catalog).Compute(entities);
        var p1 = r.OfPin(device.Id, "1");
        var p2 = r.OfPin(device.Id, "2");
        p1.Should().NotBeNull();
        p2.Should().NotBeNull();
        (p1!.Id == p2!.Id).Should().Be(sameBySeriesLink);
    }

    [Fact]
    public void Revue_M3_estop_and_capacitor_do_not_duplicate_the_geometry_of_an_existing_symbol()
    {
        var all = Directory.GetFiles(Path.Combine(Root(), "assets", "symbols"), "*.json", SearchOption.AllDirectories)
            .SelectMany(f => SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols).ToDictionary(s => s.Key, StringComparer.Ordinal);
        static bool SameGeometry(SymbolDefinition a, SymbolDefinition b) =>
            a.Primitives.SequenceEqual(b.Primitives) && a.ConnectionPoints.Select(p => p.Position).SequenceEqual(b.ConnectionPoints.Select(p => p.Position));
        var estop = all["iec.safe.estop_2nc"];
        foreach (var other in all.Values.Where(s => s.Key != estop.Key)) SameGeometry(estop, other).Should().BeFalse($"estop_2nc = {other.Key}");
        estop.Primitives.Should().Contain(p => p.Kind == PrimitiveKind.Arc && Math.Abs(p.Sweep) == 180, "tête coup de poing (dôme, IEC 60617)");
        estop.Primitives.Count(p => p.Kind == PrimitiveKind.Line && p.Points[0].Y == 0 && p.Points[1].Y == 0).Should().BeGreaterThan(3, "liaison mécanique en tirets");
        SameGeometry(all["ansi.elec.capacitor"], all["ansi.pwr.capacitor_1p"]).Should().BeFalse();
    }
}
