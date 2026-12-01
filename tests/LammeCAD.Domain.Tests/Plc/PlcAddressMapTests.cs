using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Plc;

/// <summary>Spec P13 L3-d : plages partagées avec le plan d'adressage, carte d'adresses (D1, D2, D6).</summary>
public class PlcAddressMapTests
{
    private static (List<Entity> Es, PlcDevice Plc, IoModule Di, IoModule Do) TwoCards()
    {
        var file = PlcTemplateJson.Parse(PlcAddressingTests.TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "-A1");
        var (di, dip) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 1);
        var (dout, dop) = file.Find("gen.do8")!.Instantiate(plc.Id, 0, 2);
        var es = new List<Entity> { plc, di, dout };
        es.AddRange(dip);
        es.AddRange(dop);
        return (es, plc, di, dout);
    }

    [Fact]
    public void D1_golden_address_map_of_a_DI16_and_a_DO8_card()
    {
        var (es0, _, _, _) = TwoCards();
        var es = PlcAddressing.Plan(es0).ApplyTo(es0).ToList();
        var map = PlcAddressMap.Build(es, Catalog);
        map.Rows.Select(r => string.Join("|", r.Cells())).Should().Equal(
            "-A1|0.1|0|1|Entrée|0|1|0|16|0|0|%IX0.0|%IX1.7|",
            "-A1|0.2|0|2|Sortie|0|0|0|8|0|0|%QX0.0|%QX0.7|");
        map.Rows[0].Zone.Should().Be(IoZone.Input);
        PlcAddressMap.Columns.Should().HaveCount(map.Rows[0].Cells().Count);
    }

    [Fact]
    public void Ranges_match_the_addresses_computed_by_Plan_and_count_used_channels()
    {
        var (es, _, di, _) = TwoCards();
        var f = F();
        var input = S(f, PlcIn, 10, 10);
        es.Add(f);
        es.Add(input);
        var p0 = es.OfType<IoPoint>().First(p => p.ModuleId == di.Id && p.Channel == 0);
        es[es.IndexOf(p0)] = p0 with { Symbol = new SymbolLink(input.Id) };
        var ranges = PlcAddressing.Ranges(es, Catalog);
        ranges.Should().Contain(r => r.Module == di.Id && r.Zone == IoZone.Input && r.FirstByte == 0 && r.LastByte == 1 && !r.Imposed);
        ranges.Should().Contain(r => r.Module == di.Id && r.Zone == IoZone.Output && r.LastByte < r.FirstByte, "carte sans voie de sortie");
        var map = PlcAddressMap.Build(es, Catalog);
        map.Rows[0].DigitalUsed.Should().Be(1);
        map.Rows[0].DigitalFree.Should().Be(15);
    }

    [Fact]
    public void D2_imposed_start_overlap_is_flagged_on_both_cards_and_nothing_is_corrected()
    {
        var (es, _, di, _) = TwoCards();
        var file = PlcTemplateJson.Parse(PlcAddressingTests.TemplateJson);
        var plc = es.OfType<PlcDevice>().Single();
        var (second, pts) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 3);
        second = second with { InputStart = 1 };
        es.Add(second);
        es.AddRange(pts);
        var before = es.ToList();
        var map = PlcAddressMap.Build(es, Catalog);
        map.Rows.Where(r => r.Zone == IoZone.Input).Should().HaveCount(2).And.OnlyContain(r => r.Issues.Contains("ModuleOverlap"));
        map.Rows.Single(r => r.Zone == IoZone.Output).Issues.Should().NotContain("ModuleOverlap");
        map.Issues.Should().Contain(i => i.Kind == PlcIssueKind.ModuleOverlap && i.Subject == second.Id);
        PlcAddressing.Ranges(es, Catalog).Should().Contain(r => r.Module == second.Id && r.Imposed && r.FirstByte == 1);
        es.Should().Equal(before, "rien n'est corrigé");
        di.Should().NotBeNull();
    }

    [Fact]
    public void Analog_and_mixed_cards_report_first_and_last_address()
    {
        var file = PlcTemplateJson.Parse(PlcAddressingTests.TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "-A2");
        var (mix, pts) = file.Find("gen.mix")!.Instantiate(plc.Id, 0, 1);
        var (ai, aip) = file.Find("gen.ai2")!.Instantiate(plc.Id, 0, 2);
        var es = new List<Entity> { plc, mix, ai };
        es.AddRange(pts);
        es.AddRange(aip);
        var map = PlcAddressMap.Build(es, Catalog);
        // entrées : mix (8 DI = 1 octet) puis ai2 (2 voies × 2 octets) ; sorties : mix (8 DO + 1 AO)
        var rows = map.Rows.Select(r => $"{r.ModuleLabel}/{r.Zone}/{r.FirstByte}-{r.LastByte}/{r.FirstAddress}..{r.LastAddress}").ToList();
        rows.Should().Equal("0.1/Input/0-0/%IX0.0..%IX0.7", "0.2/Input/1-4/%IW1..%IW3", "0.1/Output/0-2/%QX0.0..%QW1");
        map.Rows.Single(r => r.ModuleLabel == "0.1" && r.Zone == IoZone.Output).AnalogFree.Should().Be(1);
    }

    private static string Canon(PlcAddressMap m) => string.Join("#", m.Rows.Select(r => string.Join("|", r.Cells()))) + "##" + string.Join(";", m.Issues);

    [Property(MaxTest = 100)]
    public Property D6_every_channel_address_is_inside_its_card_range_and_the_map_is_order_independent(DoNotSize<int> seed)
    {
        var r = new Random(seed.Item);
        var formats = new[] { PlcAddressFormat.Iec61131, PlcAddressFormat.Simple, new PlcAddressFormat("X{N}", "Y{N}", "AX{N}", "AY{N}", 16, 4) };
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A", Addressing = formats[r.Next(formats.Length)], InputStart = r.Next(3) };
        var es = new List<Entity> { plc };
        for (int i = 0; i < r.Next(1, 6); i++)
        {
            var blocks = Enumerable.Range(0, r.Next(1, 3)).Select(_ => new IoBlock((IoType)r.Next(4), r.Next(1, 20))).ToValueList();
            var m = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Rack = r.Next(2), Slot = r.Next(4), Blocks = blocks, InputStart = r.Next(4) == 0 ? r.Next(6) : null };
            es.Add(m);
            foreach (var t in Enum.GetValues<IoType>())
                for (int ch = 0; ch < blocks.Where(b => b.Type == t).Sum(b => b.Count); ch++)
                    es.Add(new IoPoint { Id = EntityId.New(), ModuleId = m.Id, Type = t, Channel = ch });
        }
        var addressed = PlcAddressing.Plan(es).ApplyTo(es).ToList();
        var ranges = PlcAddressing.Ranges(addressed, null);
        bool inside = addressed.OfType<IoPoint>().All(p =>
        {
            var zone = PlcAddressFormat.IsInput(p.Type) ? IoZone.Input : IoZone.Output;
            var rg = ranges.Single(x => x.Module == p.ModuleId && x.Zone == zone);
            var n = System.Text.RegularExpressions.Regex.Match(p.Address, @"\d+");
            if (!n.Success) return false;
            // octet = premier nombre du gabarit {B} ; gabarits {N} : index linéaire converti
            var f = plc.Addressing;
            long number = long.Parse(n.Value);
            long by = f.Pattern(p.Type).Contains("{N}")
                ? (PlcAddressFormat.IsDigital(p.Type) ? number / f.BitsPerByte : number * f.AnalogBytes)
                : number;
            // un index {N} analogique tronque l'octet (octet / octets par voie) : tolérance d'une voie vers le bas
            int slack = f.Pattern(p.Type).Contains("{N}") && !PlcAddressFormat.IsDigital(p.Type) ? f.AnalogBytes - 1 : 0;
            return by + slack >= rg.FirstByte && by <= rg.LastByte;
        });
        var shuffled = addressed.OrderBy(_ => r.Next()).ToList();
        bool stable = Canon(PlcAddressMap.Build(addressed, null)) == Canon(PlcAddressMap.Build(shuffled, null));
        return (inside && stable).ToProperty();
    }
}
