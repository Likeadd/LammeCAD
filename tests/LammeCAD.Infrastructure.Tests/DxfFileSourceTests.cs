using FluentAssertions;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Infrastructure.Import;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P15 L5-c § 5.3 : lecture bornée, signatures binaires refusées avec le message de contournement (fichiers écrits par les tests).</summary>
public sealed class DxfFileSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-dxf-" + Guid.NewGuid().ToString("N"));

    public DxfFileSourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string name, byte[] data)
    {
        var p = Path.Combine(_dir, name);
        System.IO.File.WriteAllBytes(p, data);
        return p;
    }

    [Fact]
    public void A_valid_file_is_read_whole()
    {
        var data = Bytes(Simple(Line("0", 0, 0, 1, 1)));
        new DxfFileSource().Read(Write("a.dxf", data)).Should().Equal(data);
    }

    [Fact]
    public void Empty_file_is_returned_empty_and_missing_file_is_a_file_not_found()
    {
        new DxfFileSource().Read(Write("e.dxf", Array.Empty<byte>())).Should().BeEmpty();
        var act = () => new DxfFileSource().Read(Path.Combine(_dir, "absent.dxf"));
        act.Should().Throw<FileNotFoundException>();
    }

    [Fact]
    public void A_file_over_32_mib_is_refused_from_its_size_before_any_read()
    {
        var p = Path.Combine(_dir, "big.dxf");
        using (var fs = new FileStream(p, FileMode.Create)) fs.SetLength(DxfLimits.MaxFileBytes + 1);
        var act = () => new DxfFileSource().Read(p);
        act.Should().Throw<ImportException>().WithMessage("*32 Mio*");
        using (var fs = new FileStream(p, FileMode.Create)) fs.SetLength(DxfLimits.MaxFileBytes);
        new DxfFileSource().Read(p).Length.Should().Be((int)DxfLimits.MaxFileBytes, "32 Mio exactement : admis par la source (le lecteur décide ensuite)");
    }

    [Fact]
    public void Binary_signatures_are_refused_with_the_conversion_message()
    {
        var binary = Write("b.dxf", Bytes("AutoCAD Binary DXF\r\n\u001a\0").Concat(new byte[100]).ToArray());
        new DxfFileSource().Invoking(s => s.Read(binary)).Should().Throw<ImportException>().WithMessage("*DXF ASCII*");
        var proprietary = Write("p.dwg", Bytes("AC1032").Concat(new byte[500]).ToArray());
        new DxfFileSource().Invoking(s => s.Read(proprietary)).Should().Throw<ImportException>().Which.Message.Should().Be(DxfReader.ProprietaryBinaryMessage);
    }

    [Fact]
    public void A_locked_file_is_an_io_error_not_a_crash()
    {
        var p = Write("l.dxf", Bytes(Simple(Line("0", 0, 0, 1, 1))));
        using var hold = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        new DxfFileSource().Invoking(s => s.Read(p)).Should().Throw<IOException>();
    }
}
