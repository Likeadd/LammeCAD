using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Plc;

public class PlcAddressingTests
{
    internal const string TemplateJson = """
        {
          // modèle générique : aucune donnée de constructeur
          "format": "lammecad-plc/1",
          "family": "Automate modulaire générique",
          "manufacturer": "Générique",
          "modules": [
            { "key": "gen.di16", "name": "16 entrées TOR 24 V CC", "blocks": [ { "type": "DI", "count": 16 } ] },
            { "key": "gen.do8", "name": "8 sorties TOR", "blocks": [ { "type": "DO", "count": 8 } ] },
            { "key": "gen.ai2", "name": "2 entrées analogiques", "blocks": [ { "type": "AI", "count": 2 } ] },
            { "key": "gen.mix", "name": "8 DI / 8 DO + 1 AO", "blocks": [ { "type": "DI", "count": 8 }, { "type": "DO", "count": 8 }, { "type": "ao", "count": 1 } ] },
          ],
        }
        """;

    /// <summary>
    /// Automate -A1 (IEC 61131) avec la carte 16 DI (rack 0, slot 1) ; entrées 0…3 affectées à des symboles PlcInput,
    /// chacun raccordé à un capteur B1…B4.
    /// </summary>
    internal static (List<Entity> Es, PlcDevice Plc, IoModule Module, IReadOnlyList<IoPoint> Points) Golden()
    {
        var file = PlcTemplateJson.Parse(TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "-A1");
        var (module, points) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 1);
        var f = F();
        var es = new List<Entity> { f, plc, module };
        var linked = points.ToList();
        for (int i = 0; i < 4; i++)
        {
            double x = 50 + (30 * i);
            var input = S(f, PlcIn, x, 150);
            var sensor = S(f, Sensor, x, 100, $"B{i + 1}");
            es.AddRange(new Entity[] { input, sensor, W(f, x, 110, x, 150) });
            linked[i] = linked[i] with { Symbol = new SymbolLink(input.Id), Signal = $"Capteur {i + 1}", Comment = i == 0 ? "Fin de course" : "" };
        }
        es.AddRange(linked);
        return (es, plc, module, linked);
    }

    [Fact]
    public void Position_addresses_follow_rack_slot_and_channel()
    {
        var f = PlcAddressFormat.ByPosition("2");
        f.Error().Should().BeNull();
        new PlcAddressFormat("{M}:{C}{B}", "{M}:{C}", "{M}:{C}", "{M}:{C}").Error().Should().NotBeNull("champs de position et d'octet mélangés");
        var file = PlcTemplateJson.Parse(TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "-A1") with { Addressing = f };
        var (a, pa) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 3);
        var (b, pb) = file.Find("gen.ai2")!.Instantiate(plc.Id, 1, 0);
        var es = new List<Entity> { plc, a, b };
        es.AddRange(pa);
        es.AddRange(pb);
        var done = PlcAddressing.Plan(es).ApplyTo(es).OfType<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        done[pa[7].Id].Should().Be("2 : 0 : 3 : 7");
        done[pb[1].Id].Should().Be("2 : 1 : 0 : 1");
        done.Values.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Mixed_card_numbers_its_channels_one_after_the_other_by_position()
    {
        var f = PlcAddressFormat.ByPosition("1");
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "-A1", Addressing = f };
        var m = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Rack = 0, Slot = 2, Blocks = ValueList.Of(new IoBlock(IoType.DI, 4), new IoBlock(IoType.DO, 4)) };
        var pts = Enumerable.Range(0, 4).SelectMany(c => new[]
        {
            new IoPoint { Id = EntityId.New(), ModuleId = m.Id, Type = IoType.DI, Channel = c },
            new IoPoint { Id = EntityId.New(), ModuleId = m.Id, Type = IoType.DO, Channel = c },
        }).ToList();
        var es = new List<Entity> { plc, m };
        es.AddRange(pts);
        var done = PlcAddressing.Plan(es).ApplyTo(es).OfType<IoPoint>().ToList();
        done.Single(p => p.Type == IoType.DI && p.Channel == 3).Address.Should().Be("1 : 0 : 2 : 3");
        done.Single(p => p.Type == IoType.DO && p.Channel == 0).Address.Should().Be("1 : 0 : 2 : 4", "les sorties suivent les 4 entrées");
        done.Select(p => p.Address).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Golden_16_DI_card_addresses_IX0_0_to_IX1_7_and_reports_12_unassigned()
    {
        var (es, _, _, points) = Golden();
        var plan = PlcAddressing.Plan(es, Catalog);
        var addr = plan.ApplyTo(es).OfType<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        points.Select(p => addr[p.Id]).Should().Equal(Enumerable.Range(0, 16).Select(c => $"%IX{c / 8}.{c % 8}"));
        plan.Changes.Should().HaveCount(16);
        plan.Issues.Should().HaveCount(12).And.OnlyContain(i => i.Kind == PlcIssueKind.Unassigned);
        plan.Issues[0].Detail.Should().MatchRegex(@"^-A1/0\.1 DI\d+$");
        PlcAddressing.Plan(plan.ApplyTo(es).ToList(), Catalog).IsEmpty.Should().BeTrue("idempotence");
    }

    [Fact]
    public void Golden_io_table_lists_connected_sensors_with_locations()
    {
        var (es, _, _, points) = Golden();
        es = PlcAddressing.Plan(es).ApplyTo(es).ToList();
        var table = IoTable.Build(es, Catalog, Pots(es));
        table.Rows.Should().HaveCount(16);
        var r0 = table.Rows[0];
        (r0.Address, r0.Type, r0.Channel, r0.Signal, r0.Comment, r0.Device).Should().Be(("%IX0.0", IoType.DI, 0, "Capteur 1", "Fin de course", "B1"));
        r0.Location.Should().MatchRegex(@"^/1\.\d+$");
        r0.DeviceLocation.Should().Be(r0.Location);
        table.Rows.Take(4).Select(r => r.Device).Should().Equal("B1", "B2", "B3", "B4");
        table.Rows.Skip(4).Should().OnlyContain(r => r.Device == "" && r.Location == "");
        r0.Cells().Count.Should().Be(IoTable.Columns.Count);
        r0.Cells()[2].Should().Be("%IX0.0");
        table.Rows.Select(r => r.Point).Should().Equal(points.Select(p => p.Id));
    }

    [Fact]
    public void Areas_are_contiguous_digital_then_analog_with_configurable_formats()
    {
        var file = PlcTemplateJson.Parse(TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "PLC") with { Addressing = PlcAddressFormat.German, InputStart = 2 };
        var es = new List<Entity> { plc };
        var all = new List<IoPoint>();
        int slot = 0;
        foreach (var key in new[] { "gen.di16", "gen.ai2", "gen.mix", "gen.do8" })
        {
            var (m, pts) = file.Find(key)!.Instantiate(plc.Id, 0, slot++);
            es.Add(m);
            es.AddRange(pts);
            all.AddRange(pts);
        }
        var a = PlcAddressing.Plan(es).ApplyTo(es).OfType<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        string Of(int i) => a[all[i].Id];
        Of(0).Should().Be("E2.0");                 // DI16 : octets 2-3
        Of(15).Should().Be("E3.7");
        Of(16).Should().Be("EW4");                 // AI2 : octets 4-5, 6-7
        Of(17).Should().Be("EW6");
        Of(18).Should().Be("E8.0");                // mix : DI8 octet 8, DO8 octet 0, AO octets 1-2
        all[26].Type.Should().Be(IoType.DO);
        Of(26).Should().Be("A0.0");
        Of(34).Should().Be("AW1");
        Of(35).Should().Be("A3.0");                // do8 : octet 3
        PlcAddressing.Format(PlcAddressFormat.Simple, IoType.DO, 3, 2).Should().Be("Q3.2");
        PlcAddressing.Format(new PlcAddressFormat("X{N}", "Y{N}", "AX{N}", "AY{N}"), IoType.DI, 2, 3).Should().Be("X19");
        PlcAddressing.Format(PlcAddressFormat.Iec61131, IoType.AI, 6, 0).Should().Be("%IW6");
    }

    [Fact]
    public void Structural_anomalies_overlap_out_of_range_duplicates_and_locks()
    {
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var twin = new PlcDevice { Id = EntityId.New(), Tag = "A1", Addressing = PlcAddressFormat.Iec61131 with { DigitalInput = "bad" } };
        var m1 = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 1, Blocks = ValueList.Of(new IoBlock(IoType.DI, 8)), InputStart = 0 };
        var m2 = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 2, Blocks = ValueList.Of(new IoBlock(IoType.DI, 8)), InputStart = 0 };
        var free = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 3 };
        IoPoint P(IoModule m, int ch, IoType t = IoType.DI) => new() { Id = EntityId.New(), ModuleId = m.Id, Channel = ch, Type = t };
        var a = P(m1, 0);
        var b = P(m2, 0);                                                 // même début → même adresse
        var outRange = P(m1, 9);
        var dupCh1 = P(m1, 3);
        var dupCh2 = P(m1, 3);
        var locked = P(m1, 1) with { Address = "%IX5.0", AddressLocked = true };
        var freeCh = P(free, 4, IoType.AI);                               // carte sans bloc : capacité déduite (5 AI)
        var orphan = new IoPoint { Id = EntityId.New(), ModuleId = EntityId.New() };
        var twinPoint = P(new IoModule { Id = EntityId.New(), PlcId = twin.Id }, 0);
        var twinModule = new IoModule { Id = twinPoint.ModuleId, PlcId = twin.Id };
        var es = new List<Entity> { plc, twin, m1, m2, free, a, b, outRange, dupCh1, dupCh2, locked, freeCh, orphan, twinModule, twinPoint };
        var plan = PlcAddressing.Plan(es);
        var addr = plan.ApplyTo(es).OfType<IoPoint>().ToDictionary(p => p.Id, p => p.Address);
        addr[locked.Id].Should().Be("%IX5.0");
        addr[outRange.Id].Should().BeEmpty();
        addr[freeCh.Id].Should().Be("%IW9", "après les octets 0 (m1, m2) : début 1, 4 × 2 octets plus loin = 9");
        addr[twinPoint.Id].Should().BeEmpty();
        var kinds = plan.Issues.Select(i => (i.Kind, i.Subject)).ToList();
        kinds.Should().Contain((PlcIssueKind.ModuleOverlap, m2.Id));
        kinds.Should().Contain((PlcIssueKind.ChannelOutOfRange, outRange.Id));
        kinds.Should().Contain((PlcIssueKind.DuplicateChannel, dupCh1.Id)).And.Contain((PlcIssueKind.DuplicateChannel, dupCh2.Id));
        kinds.Should().Contain((PlcIssueKind.DuplicateAddress, a.Id)).And.Contain((PlcIssueKind.DuplicateAddress, b.Id));
        kinds.Should().Contain((PlcIssueKind.Unaddressed, outRange.Id)).And.Contain((PlcIssueKind.Unaddressed, twinPoint.Id));
        kinds.Should().Contain((PlcIssueKind.MissingModule, orphan.Id));
        kinds.Should().Contain((PlcIssueKind.InvalidAddressFormat, twin.Id));
        kinds.Should().Contain((PlcIssueKind.DuplicatePlcTag, plc.Id)).And.Contain((PlcIssueKind.DuplicatePlcTag, twin.Id));
        kinds.Should().NotContain(k => k.Kind == PlcIssueKind.Unassigned, "sans catalogue, pas de contrôle des liens");

        // une adresse verrouillée en collision avec une adresse calculée est signalée, pas contournée
        var clash = P(m2, 2) with { Address = "%IX0.0", AddressLocked = true };
        PlcAddressing.Plan(es.Append(clash).ToList()).Issues.Should().Contain(i => i.Kind == PlcIssueKind.DuplicateAddress && i.Subject == clash.Id);
    }

    [Fact]
    public void Link_anomalies_with_catalog()
    {
        var f = F();
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var m = new IoModule { Id = EntityId.New(), PlcId = plc.Id };
        var outSym = S(f, PlcOut, 10, 10);
        var di8 = S(f, PlcDi8, 50, 50);
        var coil = S(f, Coil, 100, 100);
        var lonely = S(f, PlcIn, 150, 150);
        IoPoint P(int ch, SymbolLink? l, IoType t = IoType.DI) => new() { Id = EntityId.New(), ModuleId = m.Id, Channel = ch, Type = t, Symbol = l };
        var mismatch = P(0, new SymbolLink(outSym.Id));
        var onModule = P(1, new SymbolLink(di8.Id, "I1"));
        var twice = P(2, new SymbolLink(di8.Id, "I1"));
        var wrong = P(3, new SymbolLink(coil.Id));
        var missing = P(4, new SymbolLink(EntityId.New()));
        var output = P(0, new SymbolLink(outSym.Id, "1"), IoType.DO);
        var es = new List<Entity> { f, plc, m, outSym, di8, coil, lonely, mismatch, onModule, twice, wrong, missing, output };
        var got = PlcAddressing.Check(es, Catalog).Where(i => i.Kind is not (PlcIssueKind.Unaddressed)).Select(i => (i.Kind, i.Subject)).ToList();
        var firstOnOut = new[] { mismatch, output }.MinBy(p => p.Id.Value)!;
        var secondOnOut = firstOnOut == mismatch ? output : mismatch;
        var firstOnI1 = new[] { onModule, twice }.MinBy(p => p.Id.Value)!;
        var secondOnI1 = firstOnI1 == onModule ? twice : onModule;
        got.Should().BeEquivalentTo(new[]
        {
            (PlcIssueKind.MissingSymbol, missing.Id), (PlcIssueKind.WrongSymbolRole, wrong.Id), (PlcIssueKind.TypeMismatch, mismatch.Id),
            (PlcIssueKind.SymbolLinkedTwice, secondOnOut.Id), (PlcIssueKind.SymbolLinkedTwice, secondOnI1.Id), (PlcIssueKind.UnlinkedPlcSymbol, lonely.Id),
        });
    }
}
