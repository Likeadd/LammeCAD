using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Terminals;
using LammeCAD.Domain.Tests.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Plc;

/// <summary>Propriétés FsCheck (classe sans constructeur : exigence de FsCheck.Xunit).</summary>
public class PlcPropertyTests
{
    private static EntityId Id(Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        return new EntityId(new Guid(b));
    }

    /// <summary>1-2 automates, 0-6 cartes (blocs ou non, débuts imposés si <paramref name="fixedStarts"/>), voies avec verrous si <paramref name="locks"/>.</summary>
    private static List<Entity> Scenario(Random r, bool locks, bool fixedStarts)
    {
        var formats = new[] { PlcAddressFormat.Iec61131, PlcAddressFormat.Simple, PlcAddressFormat.German, new PlcAddressFormat("X{N}", "Y{N}", "AX{N}", "AY{N}", 16, 4) };
        var plcs = Enumerable.Range(0, r.Next(1, 3)).Select(i => new PlcDevice { Id = Id(r), Tag = "A" + i, Addressing = formats[r.Next(formats.Length)], InputStart = r.Next(3) }).ToList();
        var es = new List<Entity>(plcs);
        int nm = r.Next(0, 7);
        for (int i = 0; i < nm; i++)
        {
            var blocks = r.Next(3) == 0 ? ValueList<IoBlock>.Empty
                : Enumerable.Range(0, r.Next(1, 3)).Select(_ => new IoBlock((IoType)r.Next(4), r.Next(1, 20))).ToValueList();
            var m = new IoModule
            {
                Id = Id(r), PlcId = plcs[r.Next(plcs.Count)].Id, Rack = r.Next(2), Slot = r.Next(4), Blocks = blocks,
                InputStart = fixedStarts && r.Next(3) == 0 ? r.Next(10) : null,
            };
            es.Add(m);
            foreach (var t in Enum.GetValues<IoType>())
            {
                int cap = blocks.Count == 0 ? r.Next(0, 10) : blocks.Where(b => b.Type == t).Sum(b => b.Count);
                for (int ch = 0; ch < cap; ch++)
                    if (r.Next(4) > 0)
                        es.Add(new IoPoint
                        {
                            Id = Id(r), ModuleId = m.Id, Type = t, Channel = ch,
                            Address = r.Next(3) == 0 ? "%IX0.0" : "", AddressLocked = locks && r.Next(6) == 0,
                        });
            }
        }
        return es;
    }

    private static string Canon(IoAddressPlan p) => string.Join(";", p.Changes) + "#" + string.Join(";", p.Issues);

    [Property(MaxTest = 200)]
    public Property Addressing_is_order_independent_idempotent_and_unique(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        bool locks = r.Next(2) == 0, fixedStarts = r.Next(2) == 0;
        var es = Scenario(r, locks, fixedStarts);
        var errs = new List<string>();
        var plan = PlcAddressing.Plan(es);
        if (Canon(plan) != Canon(PlcAddressing.Plan(es.OrderBy(_ => r.Next()).ToList()))) errs.Add("permutation");
        var after = plan.ApplyTo(es).ToList();
        if (!PlcAddressing.Plan(after).IsEmpty) errs.Add("non idempotent");
        if (!locks && !fixedStarts && plan.Issues.Any(i => i.Kind is PlcIssueKind.DuplicateAddress or PlcIssueKind.ModuleOverlap or PlcIssueKind.Unaddressed))
            errs.Add("adresses non uniques sans verrou ni début imposé");
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(", ", errs)}");
    }
}

[Collection(Terminals.P5PerformanceCollection.Name)]
public class PlcFolioAndPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Io_folios_are_generated_paginated_and_regenerated_idempotently()
    {
        var (es, plc, _, _) = PlcAddressingTests.Golden();
        es = PlcAddressing.Plan(es).ApplyTo(es).ToList();
        var o = new GeneratedFolioOptions(RowHeight: 40);                 // 5 lignes par page : 1 titre de carte + 16 voies = 4 pages
        var plan = PlcIoFolioGenerator.Plan(es, plc.Id, IoTable.Build(es, Catalog, Pots(es)), o);
        var folios = plan.Added.OfType<Folio>().ToList();
        folios.Select(f => f.Name).Should().Equal("-A1 E/S 1/4", "-A1 E/S 2/4", "-A1 E/S 3/4", "-A1 E/S 4/4");
        folios.Should().OnlyContain(f => f.Kind == FolioKind.Plc);
        var texts = plan.Added.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "%IX0.0", "%IX1.7", "Capteur 1", "Fin de course", "→ B1", "DI15" });
        texts.Should().ContainMatch("Carte 0.1*");
        plan.Added.OfType<GraphicShape>().Count(s => s.Kind == ShapeKind.Rect).Should().Be(16);
        var applied = plan.ApplyTo(es).ToList();
        PlcIoFolioGenerator.Plan(applied, plc.Id, IoTable.Build(applied, Catalog, Pots(applied)), o).IsEmpty.Should().BeTrue();

        // signal modifié → une seule mise à jour de texte
        var p0 = applied.OfType<IoPoint>().Single(p => p.Signal == "Capteur 1");
        var edited = applied.Select(e => e.Id == p0.Id ? p0 with { Signal = "Capteur porte" } : e).ToList();
        var upd = PlcIoFolioGenerator.Plan(edited, plc.Id, IoTable.Build(edited, Catalog, Pots(edited)), o);
        upd.Added.Should().BeEmpty();
        upd.Removed.Should().BeEmpty();
        upd.Updated.Should().ContainSingle().Which.Should().BeOfType<TextItem>().Which.Text.Should().Be("Capteur porte");
    }

    [Fact]
    public void Addressing_table_and_folios_on_2000_io_under_300_ms()
    {
        var f = F();
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "-A1" };
        var es = new List<Entity> { f, plc };
        var tpl = new PlcModuleTemplate { Key = "gen.di16", Blocks = ValueList.Of(new IoBlock(IoType.DI, 8), new IoBlock(IoType.DO, 8)) };
        for (int m = 0; m < 125; m++)
        {
            var (module, points) = tpl.Instantiate(plc.Id, m / 16, m % 16);
            es.Add(module);
            for (int i = 0; i < points.Count; i++)
            {
                if (i % 4 != 0) { es.Add(points[i]); continue; }
                double x = 20 + (m % 25 * 15), y = 30 + (m / 25 * 50) + i;
                var sym = S(f, points[i].Type == IoType.DI ? PlcIn : PlcOut, x, y + 20);
                es.AddRange(new Entity[] { sym, points[i] with { Symbol = new SymbolLink(sym.Id), Signal = "S" + i } });
            }
        }
        es.OfType<IoPoint>().Should().HaveCount(2000);
        IoAddressPlan plan = null!;
        TerminalPerformanceTests.Median(output, "PlcAddressing.Plan", () => plan = PlcAddressing.Plan(es, Catalog)).Should().BeLessThan(300);
        plan.Issues.Should().OnlyContain(i => i.Kind == PlcIssueKind.Unassigned);
        es = plan.ApplyTo(es).ToList();
        var pots = Pots(es);
        IoTable table = null!;
        TerminalPerformanceTests.Median(output, "IoTable.Build", () => table = IoTable.Build(es, Catalog, pots)).Should().BeLessThan(300);
        table.Rows.Should().HaveCount(2000);
        TerminalPerformanceTests.Median(output, "PlcIoFolioGenerator.Plan", () => PlcIoFolioGenerator.Plan(es, plc.Id, table)).Should().BeLessThan(300);
    }
}
