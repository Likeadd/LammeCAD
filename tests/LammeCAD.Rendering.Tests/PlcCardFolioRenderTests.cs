using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Folios du configurateur d'automate rendus en raster avec les vrais symboles de voie (PNG dans artifacts/render-tests).</summary>
public class PlcCardFolioRenderTests
{
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d!.FullName;
    }

    [Fact]
    public void Configuration_and_card_sheets_render_with_channel_symbols_names_and_addresses()
    {
        var lib = SymbolJson.ParseLibrary(File.ReadAllText(Path.Combine(Root(), "assets", "symbols", "iec", "elec_b.json")));
        var catalog = new InMemorySymbolCatalog(lib.Symbols);
        catalog.Find(PlcCardFolios.InputSymbol)!.Role.Should().Be(SymbolRole.PlcInput);
        catalog.Find(PlcCardFolios.OutputSymbol)!.Role.Should().Be(SymbolRole.PlcOutput);

        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1", Manufacturer = "Démo", Attributes = ValueMap.Empty.With(PlcConfiguration.CpuReferenceKey, "DEMO-CPU") };
        var di = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 1, ArticleRef = "DEMO-DDI16", Designation = "Module 16 entrées TOR", Blocks = ValueList.Of(new IoBlock(IoType.DI, 16)) };
        var all = new List<Entity> { plc, di };
        string[] names = { "DCY", "ARU", "FC_HAUT_VERIN_1", "FC_BAS_VERIN_1", "", "THERMIQUE_M1", "", "", "PRESSOSTAT", "", "", "", "", "", "", "NIVEAU_HAUT_CUVE" };
        all.AddRange(names.Select((n, i) => new IoPoint { Id = EntityId.New(), ModuleId = di.Id, Type = IoType.DI, Channel = i, Address = $"%IX{i / 8}.{i % 8}", Signal = n, Comment = i == 0 ? "Départ cycle" : "" }));
        var generated = PlcCardFolios.Plan(all, plc.Id).ApplyTo(all).ToList();

        var doc = new ProjectDocument();
        doc.Load(generated);
        var index = new SceneIndex(doc, catalog);
        var r = new SceneRenderer(doc, index);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), 2.5);
        var dir = Path.Combine(Root(), "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        foreach (var f in doc.Folios.OrderBy(f => f.Number))
        {
            var png = r.RenderPng(f.Id, 1050, 743, cam, new RenderOptions { ShowGrid = false });
            File.WriteAllBytes(Path.Combine(dir, $"plc-{f.Number}.png"), png);
            using var b = SKBitmap.Decode(png);
            int ink = 0;
            for (int x = 0; x < b.Width; x += 2) for (int y = 0; y < b.Height; y += 2) if (b.GetPixel(x, y).Red < 128) ink++;
            ink.Should().BeGreaterThan(500, f.Name);
        }
        doc.All<SymbolInstance>().Should().HaveCount(names.Count(n => n.Length > 0));
    }
}
