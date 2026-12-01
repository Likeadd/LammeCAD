using FluentAssertions;
using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Potentials;
using LammeCAD.Infrastructure.Macros;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec 20 § 2-3 : bibliothèque <c>.vmacro</c> (aller-retour, fichiers hostiles, écriture atomique) ; macro posée deux fois puis projet enregistré et rouvert.</summary>
public sealed class MacroLibraryStoreTests : IDisposable
{
    private readonly TempDir _t = new();
    private readonly List<string> _log = new();

    public void Dispose() => _t.Dispose();

    private MacroLibraryStore Store(Action<string>? beforeReplace = null) => new(_t.File("macros"), _log.Add, beforeReplace);

    private static Macro Named(string name)
    {
        var m = StarterMacros.Find(StarterMacros.DirectStarter)!;
        return m with { Header = m.Header with { Name = name } };
    }

    [Fact]
    public void Save_list_load_round_trip_without_loss()
    {
        var s = Store();
        var m = Named("Départ pompe");
        s.Save(m, overwrite: false).Should().BeNull();
        Directory.GetFiles(_t.File("macros")).Should().ContainSingle().Which.Should().EndWith("depart-pompe.vmacro");
        s.List().Should().ContainSingle().Which.Should().Be(m.Header);
        var back = s.Load("DÉPART POMPE");
        back.IsOk.Should().BeTrue(back.Error);
        back.Value!.Header.Should().Be(m.Header);
        back.Value!.Fragment.Should().Be(m.Fragment);
        back.Value!.Logic.Should().Be(m.Logic);
        s.Save(Named("départ pompe"), overwrite: false).Should().NotBeNullOrWhiteSpace("nom unique insensible à la casse");
    }

    [Fact]
    public void Rename_replace_delete_export_and_import()
    {
        var s = Store();
        s.Save(Named("A"), false).Should().BeNull();
        s.Rename("A", "B").Should().BeNull();
        s.List().Select(h => h.Name).Should().Equal("B");
        var edited = s.Load("B").Value!;
        s.Replace("B", edited with { Header = edited.Header with { Category = "Pompes", RenumberTags = false } }).Should().BeNull();
        s.Load("B").Value!.Header.Category.Should().Be("Pompes");
        s.Replace("B", Named("C")).Should().NotBeNullOrWhiteSpace("le nom ne change pas par Replace");
        var file = _t.File("b-export.vmacro");
        s.Export("B", file).Should().BeNull();
        s.Export(StarterMacros.Find(StarterMacros.PilotLight)!, _t.File("voyant.vmacro")).Should().BeNull("une macro de départ s'exporte");
        s.Export("B", _t.File("x.txt")).Should().NotBeNullOrWhiteSpace("extension imposée");
        s.Delete("B").Should().BeNull();
        s.List().Should().BeEmpty();
        s.Import(file).IsOk.Should().BeTrue();
        s.Import(_t.File("voyant.vmacro")).Value!.Header.Name.Should().Be(StarterMacros.PilotLight);
        s.List().Should().HaveCount(2);
    }

    [Fact]
    public void Hostile_files_are_skipped_and_logged_and_import_refuses_them()
    {
        var s = Store();
        Directory.CreateDirectory(_t.File("macros"));
        File.WriteAllText(Path.Combine(_t.File("macros"), "bad.vmacro"), "{\"format\":\"lammecad.macro\",\"version\":1}");
        File.WriteAllBytes(Path.Combine(_t.File("macros"), "big.vmacro"), new byte[MacroCodec.MaxBytes + 1]);
        File.WriteAllText(Path.Combine(_t.File("macros"), "new.vmacro"), "{\"format\":\"lammecad.macro\",\"version\":7}");
        s.List().Should().BeEmpty();
        _log.Should().HaveCount(3).And.OnlyContain(l => l.Contains(".vmacro"));
        var r = s.Import(Path.Combine(_t.File("macros"), "new.vmacro"));
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("plus récente");
    }

    [Fact]
    public void Interrupted_write_keeps_the_old_file_byte_identical()
    {
        var s = Store();
        s.Save(Named("A"), false).Should().BeNull();
        var file = Directory.GetFiles(_t.File("macros")).Single();
        var before = File.ReadAllBytes(file);
        var failing = Store(_ => throw new IOException("disque plein"));
        failing.Save(Named("A") with { Header = Named("A").Header with { Category = "autre" } }, overwrite: true).Should().Contain("disque plein");
        File.ReadAllBytes(file).Should().Equal(before);
        Directory.GetFiles(_t.File("macros")).Should().ContainSingle("le temporaire est supprimé");
    }

    [Fact]
    public void Starter_macro_inserted_twice_then_saved_and_reopened_is_identical()
    {
        var catalog = RealSymbols.FullIec();
        var doc = ProjectDocument.CreateNew("Macros");
        var folio = doc.Folios.First().Id;
        var tagging = new TaggingService(doc, catalog);
        var svc = new MacroService(doc, catalog, new ClipboardService(doc, catalog, tagging, new NullClipboard()), tagging);
        var direct = StarterMacros.Find(StarterMacros.DirectStarter)!;
        svc.Insert(direct, folio, new Vector2(40, 40), 0, false).Ok.Should().BeTrue();
        svc.Insert(direct, folio, new Vector2(140, 40), 0, false).Ok.Should().BeTrue();
        var path = _t.File("deux-departs.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.Entities.OrderBy(e => e.Id.Value).Should().Equal(doc.Entities.OrderBy(e => e.Id.Value));
        back.All<Component>().Select(c => c.Tag).Order(StringComparer.Ordinal).Should().Equal("KM1", "KM2", "M1", "M2", "Q1", "Q2", "S1", "S2", "S3", "S4");
        back.All<Terminal>().Select(t => t.Number).Order(StringComparer.Ordinal).Should().Equal("1", "2", "3", "4", "5", "6");
        var engine = new PotentialEngine(catalog);
        engine.Compute(back.All<FolioEntity>()).Potentials.Should().HaveCount(engine.Compute(doc.All<FolioEntity>()).Potentials.Count);
    }

    private sealed class NullClipboard : IClipboardPort
    {
        public bool Write(byte[] fragment, string text) => true;
        public byte[]? Read() => null;
    }
}
