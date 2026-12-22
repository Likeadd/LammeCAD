using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Import;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Dessins DWG (ADR-0024) : écrits par l'export puis relus, le contenu reste celui du DXF ; un fichier abîmé est refusé avec un message.</summary>
public sealed class DwgConverterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lammecad-dwgtest-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static DxfModel Read(byte[] dxf)
    {
        var r = DxfReader.Read(dxf);
        r.IsOk.Should().BeTrue(r.Error);
        return r.Value!;
    }

    private static string Describe(DxfEntity e)
    {
        string N(double v) => (Math.Round(v, 4) + 0.0).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        string P(DxfPoint p) => $"{N(p.X)},{N(p.Y)}";
        return $"{e.Layer}|{e.Color}|{e.LineType}|" + e switch
        {
            DxfLine l => $"L {P(l.A)} {P(l.B)}",
            DxfPolyline p => $"P {p.Closed} " + string.Join(" ", p.Vertices.Select(v => $"{N(v.P.X)},{N(v.P.Y)},{N(v.Bulge)}")),
            DxfArc a => $"A {P(a.C)} {N(a.R)} {N(a.StartDeg)} {N(a.EndDeg)}",
            DxfText t => $"T {P(t.P)} {t.Text} {N(t.Height)} {N(t.RotationDeg)} {t.HAlign} {t.VAlign}",
            _ => e.ToString()!,
        };
    }

    [Fact]
    public void Exported_dwg_reads_back_as_the_same_drawing()
    {
        var folio = DxfExportTests.G5();
        string dxfPath = Path.Combine(_dir, "a.dxf"), dwgPath = Path.Combine(_dir, "a.dwg");
        new DxfFileWriter().WriteFile(folio, dxfPath, new DxfOptions(), false);
        new DxfFileWriter().WriteFile(folio, dwgPath, new DxfOptions(), false);
        Encoding.ASCII.GetString(File.ReadAllBytes(dwgPath), 0, 6).Should().Be("AC1024");

        var source = new DxfFileSource();
        var expected = Read(source.Read(dxfPath));
        var actual = Read(source.Read(dwgPath));

        actual.InsUnits.Should().Be(4, "millimètres");
        actual.Entities.Select(Describe).Should().Equal(expected.Entities.Select(Describe));
        actual.Layers.Select(l => (l.Name, l.Color)).Should().Contain(expected.Layers.Select(l => (l.Name, l.Color)));
        actual.Ignored.Keys.Should().BeSubsetOf(new[] { "VIEWPORT" });
    }

    [Fact]
    public void Circles_and_arcs_keep_their_own_center()
    {
        var dxf = DxfKit.Bytes(DxfKit.Simple(DxfKit.Circle("0", 50, 60, 5), DxfKit.Line("0", 0, 0, 9, 9), DxfKit.Circle("0", 120, 30, 8)));
        Read(DwgConverter.ToDxf(DwgConverter.FromDxf(dxf))).Entities.OfType<DxfCircle>().Select(c => (c.C.X, c.C.Y, c.R)).Should().Equal((50, 60, 5), (120, 30, 8));
    }

    [Fact]
    public void Existing_dwg_is_kept_without_overwrite()
    {
        var path = Path.Combine(_dir, "a.dwg");
        File.WriteAllText(path, "à moi");
        new DxfFileWriter().Invoking(w => w.WriteFile(DxfExportTests.G5(), path, new DxfOptions(), false)).Should().Throw<IOException>();
        File.ReadAllText(path).Should().Be("à moi");
    }

    [Theory]
    [InlineData("AC1032")]
    [InlineData("AC1015")]
    [InlineData("AC1009")]
    public void Damaged_or_unknown_file_is_refused_with_the_way_out(string version)
    {
        var bytes = Encoding.ASCII.GetBytes(version).Concat(new byte[500]).ToArray();
        FluentActions.Invoking(() => DwgConverter.ToDxf(bytes)).Should().Throw<ImportException>().WithMessage("*DXF*");
    }

    [Fact]
    public void Child_entry_point_converts_reports_refusals_and_ignores_other_arguments()
    {
        string dwg = Path.Combine(_dir, "a.dwg"), dxf = Path.Combine(_dir, "a.dxf");
        new DxfFileWriter().WriteFile(DxfExportTests.G5(), dwg, new DxfOptions(), false);

        DwgConverter.RunChild(new[] { "projet.vcad" }).Should().BeNull();
        DwgConverter.RunChild(new[] { DwgConverter.ChildArgument, dwg, dxf }).Should().Be(0);
        Read(File.ReadAllBytes(dxf)).Entities.Should().NotBeEmpty();

        File.WriteAllBytes(dwg, "AC1032"u8.ToArray());
        DwgConverter.RunChild(new[] { DwgConverter.ChildArgument, dwg, dxf }).Should().NotBe(0);
        DwgConverter.RunChild(new[] { DwgConverter.ChildArgument, Path.Combine(_dir, "absent.dwg"), dxf }).Should().NotBe(0);
    }
}
