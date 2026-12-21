using System.Diagnostics;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Rendering;
using LammeCAD.TestSupport;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.Rendering.Tests;

/// <summary>Mesure à la demande (LAMMECAD_PROBE=1), jamais simulée : ignorée sinon, avec son motif.</summary>
public sealed class ProbeFactAttribute : FactAttribute
{
    public ProbeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("LAMMECAD_PROBE") != "1") Skip = "Mesure de durées à la demande : LAMMECAD_PROBE=1 dotnet test -c Release --filter Category=Probe.";
    }
}

/// <summary>
/// Durées sur un projet de 200 folios, 20 000 symboles et 40 000 fils (même jeu que la mesure UI de la spec 18 § 9) : enregistrement, ouverture,
/// index, rendu d'un folio, potentiels, modification / annuler / rétablir. Consignées dans la sortie du test (docs/PROGRESS.md pour les valeurs).
/// </summary>
public class ProbeLargeProjectTests

{
    private readonly ITestOutputHelper _out;
    public ProbeLargeProjectTests(ITestOutputHelper o) => _out = o;

    private static double T(Action a) { var w = Stopwatch.StartNew(); a(); return w.Elapsed.TotalMilliseconds; }

    [ProbeFact]
    [Trait("Category", "Probe")]
    public void Probe()
    {
        var path = Path.Combine(Path.GetTempPath(), "probe-" + Guid.NewGuid().ToString("N") + ".vcad");
        var doc = ProjectDocument.CreateNew("Perf");
        double build = T(() =>
        {
            using var tx = doc.Begin("jeu");
            var folios = new List<EntityId> { doc.Folios.Single().Id };
            for (int n = 2; n <= 200; n++) { var f = ProjectDefaults.NewFolio(doc.Info, EntityId.New(), "F" + n, n); tx.Add(f); folios.Add(f.Id); }
            foreach (var folio in folios)
                for (int i = 0; i < 100; i++)
                {
                    double x = 20 + (25 * (i % 10)), y = 25 + (25 * (i / 10));
                    tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = ElectricalScene.Term, Position = new Point2(x, y) });
                    tx.Add(new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(x, y - 5), new Point2(x, y - 10)) });
                    tx.Add(new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(x, y + 5), new Point2(x, y + 10)) });
                }
            tx.Commit();
        });
        double ser = T(() => { foreach (var e in doc.Entities) LammeCAD.Domain.Entities.DomainJson.Serialize(e); });
        _out.WriteLine($"serialize-all {ser:0}");
        double save = T(() => ProjectStore.Save(doc, new LammeCAD.Application.Revisions.RevisionLog(), path));
        {
            var bare = ProjectStore.Open(path);
            var f0 = bare.Folios.Skip(5).First().Id;
            var s0 = bare.EntitiesOf(f0).OfType<SymbolInstance>().First();
            double m0 = T(() => { using var tx = bare.Begin("m"); tx.Update(s0 with { Position = new Point2(s0.Position.X + 5, s0.Position.Y) }); tx.Commit(); });
            double u0 = T(() => bare.Undo());
            var ix = new SceneIndex(bare, ElectricalScene.Catalog());
            double m1 = T(() => bare.Redo());
            double u1 = T(() => bare.Undo());
            var pot0 = new PotentialService(bare, ElectricalScene.Catalog());
            double m2 = T(() => bare.Redo());
            double u2 = T(() => bare.Undo());
            _out.WriteLine($"bare move {m0:0.0} undo {u0:0.0} | +index redo {m1:0.0} undo {u1:0.0} | +potentials redo {m2:0.0} undo {u2:0.0}");
            pot0.Dispose();
        }
        ProjectDocument d2 = null!;
        var opens = Enumerable.Range(0, 3).Select(_ => T(() => d2 = ProjectStore.Open(path))).ToList();
        var catalog = ElectricalScene.Catalog();
        SceneIndex idx = null!;
        double index = T(() => idx = new SceneIndex(d2, catalog));
        var renderer = new SceneRenderer(d2, idx);
        var folio = d2.Folios.Skip(5).First().Id;
        var cam = new Camera(); cam.Fit(new Rect2(0, 0, 420, 297), 1600, 1000, 12);
        using var bmp = new SKBitmap(1600, 1000); using var canvas = new SKCanvas(bmp);
        renderer.Render(canvas, 1600, 1000, folio, cam);
        var renders = Enumerable.Range(0, 7).Select(_ => T(() => renderer.Render(canvas, 1600, 1000, folio, cam))).OrderBy(v => v).ToList();
        PotentialService pot = null!;
        double potInit = T(() => pot = new PotentialService(d2, catalog));
        var recompute = Enumerable.Range(0, 3).Select(_ => T(() => pot.Recompute())).ToList();
        var sym = d2.EntitiesOf(folio).OfType<SymbolInstance>().First();
        double move = T(() => { using var tx = d2.Begin("move"); tx.Update(sym with { Position = new Point2(sym.Position.X + 5, sym.Position.Y) }); tx.Commit(); });
        double undo1 = T(() => d2.Undo());
        double redo1 = T(() => d2.Redo());
        var many = d2.EntitiesOf(folio).OfType<SymbolInstance>().ToList();
        double moveMany = T(() => { using var tx = d2.Begin("move many"); foreach (var s in many) tx.Update(s with { Position = new Point2(s.Position.X + 5, s.Position.Y) }); tx.Commit(); });
        double undoN = T(() => d2.Undo());
        double redoN = T(() => d2.Redo());
        double save2 = T(() => ProjectStore.Save(d2, new LammeCAD.Application.Revisions.RevisionLog(), path));
        pot.Dispose();
        _out.WriteLine($"build {build:0} | save {save:0} | open {string.Join("/", opens.Select(v => v.ToString("0")))} | sceneIndex {index:0} | render median {renders[3]:0.0} | potentials init {potInit:0} recompute {string.Join("/", recompute.Select(v => v.ToString("0")))} | move1 {move:0.0} undo {undo1:0.0} redo {redo1:0.0} | move100 {moveMany:0.0} undo {undoN:0.0} redo {redoN:0.0} | save2 {save2:0} | size {new FileInfo(path).Length / 1024} KiB");
        File.Delete(path);
    }
}
