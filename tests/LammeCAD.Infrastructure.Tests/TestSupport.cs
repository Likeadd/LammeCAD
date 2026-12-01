using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Dossier temporaire supprimé (par chemin explicite) à la fin du test.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lammecad-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}

public static class Samples
{
    /// <summary>Document contenant un exemplaire de chaque type d'entité.</summary>
    public static ProjectDocument FullDocument()
    {
        var doc = ProjectDocument.CreateNew("Test");
        var folio = doc.Folios.First();
        var comp = new Component { Id = EntityId.New(), Tag = "K1", FunctionCode = "K", ArticleRef = "ART-1", Attributes = ValueMap.Empty.With("a", "b") };
        using var tx = doc.Begin("fill");
        tx.Add(comp);
        tx.Add(new SymbolInstance
        {
            Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "iec.coil.contactor", Position = new Point2(10, 20),
            Rotation = Rotation90.R90, Mirror = true, Tag = "K1", ComponentId = comp.Id, Attributes = ValueMap.Empty.With("p", "q"),
        });
        tx.Add(new Wire { Id = EntityId.New(), FolioId = folio.Id, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0), new Point2(10, 5)), WireType = "H07", Number = "12", NumberLocked = true });
        tx.Add(new TextItem { Id = EntityId.New(), FolioId = folio.Id, Position = new Point2(1, 2), Text = "é\"texte", Anchor = TextAnchor.Center });
        tx.Add(new GraphicShape { Id = EntityId.New(), FolioId = folio.Id, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(5, 5)), Radius = 3, Stroke = new Stroke(0.5, 0xFFFF0000, DashStyle.Dash), Filled = true });
        tx.Add(new GraphicShape { Id = EntityId.New(), FolioId = folio.Id, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(3, 4)) });
        tx.Commit();
        return doc;
    }
}
