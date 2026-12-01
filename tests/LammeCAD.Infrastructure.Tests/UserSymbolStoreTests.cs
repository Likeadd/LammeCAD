using System.Text;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec 21 § 5 : bibliothèque utilisateur <c>.vsym</c> (aller-retour, écriture atomique, fichiers hostiles, import/export par lot, protection du livré).</summary>
public sealed class UserSymbolStoreTests : IDisposable
{
    private readonly TempDir _t = new();
    private readonly List<string> _log = new();

    public void Dispose() => _t.Dispose();

    private UserSymbolStore Store(Action<string>? beforeReplace = null) => new(_t.File("symbols"), _log.Add, beforeReplace);

    private static SymbolDefinition Lamp(string key = "user.lamp") => new()
    {
        Key = key, Name = "Voyant", Category = "Signalisation", Role = SymbolRole.Indicator, FunctionLetter = "H",
        Keywords = ValueList.Of("voyant", "lamp"),
        Attributes = ValueMap.Empty.With("name.en", "Pilot lamp").With("family", "Signalisation"),
        Primitives = ValueList.Of(
            new SymbolPrimitive { Kind = PrimitiveKind.Circle, Points = ValueList.Of(new Point2(0, 0)), Radius = 4 },
            new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(-2.8, -2.8), new Point2(2.8, 2.8)) },
            new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 6, Start = 200, Sweep = 140 },
            new SymbolPrimitive { Kind = PrimitiveKind.Text, Points = ValueList.Of(new Point2(5, 3)), Text = "×", TextHeight = 2.5 },
            new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, -10), new Point2(0, -4)) },
            new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, 4), new Point2(0, 10)) }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "X1", Label = "X1", Position = new Point2(0, -10), Type = PinType.Control },
            new ConnectionPoint { Id = "X2", Label = "X2", Position = new Point2(0, 10), Type = PinType.Control }),
    };

    private static void Same(SymbolDefinition a, SymbolDefinition b)
    {
        a.Key.Should().Be(b.Key);
        a.Name.Should().Be(b.Name);
        a.Role.Should().Be(b.Role);
        a.Keywords.Should().Equal(b.Keywords);
        a.Primitives.Should().Equal(b.Primitives);
        a.ConnectionPoints.Should().Equal(b.ConnectionPoints);
        (a.Attributes == b.Attributes).Should().BeTrue();
    }

    [Fact]
    public void Save_list_load_round_trip_without_loss()
    {
        var s = Store();
        s.Save(Lamp(), overwrite: false).Should().BeNull();
        Directory.GetFiles(_t.File("symbols")).Should().ContainSingle().Which.Should().EndWith(".vsym");
        Same(s.List().Single(), Lamp());
        Same(s.Load("user.lamp").Value!, Lamp());
        s.Save(Lamp() with { Name = "autre" }, overwrite: false).Should().NotBeNullOrWhiteSpace("identifiant déjà pris");
        s.Save(Lamp() with { Name = "Voyant vert" }, overwrite: true).Should().BeNull();
        s.Load("user.lamp").Value!.Name.Should().Be("Voyant vert");
        Directory.GetFiles(_t.File("symbols")).Should().ContainSingle("remplacement dans le même fichier");
        s.Delete("user.lamp").Should().BeNull();
        s.List().Should().BeEmpty();
    }

    [Fact]
    public void A_shipped_namespace_or_an_invalid_symbol_is_never_written()
    {
        var s = Store();
        s.Save(Lamp("iec.signal.lamp"), overwrite: true).Should().Contain("user.");
        s.Save(Lamp() with { ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(2.5, 0) }) }, true).Should().NotBeNull("broche hors grille de 5 mm");
        s.Save(Lamp() with { Primitives = ValueList<SymbolPrimitive>.Empty }, true).Should().NotBeNull();
        Directory.Exists(_t.File("symbols")).Should().BeFalse();
    }

    [Fact]
    public void A_copy_of_a_shipped_symbol_keeps_its_2_5_mm_pins_and_is_saved_and_listed()
    {
        var s = Store();
        var copy = Lamp("user.twisted") with
        {
            Attributes = Lamp().Attributes.With("source.key", "iec.conn.twisted_pair"),
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Label = "1", Position = new Point2(0, -7.5) },
                new ConnectionPoint { Id = "2", Label = "2", Position = new Point2(0, 7.5) }),
        };
        s.Save(copy, overwrite: false).Should().BeNull("revue P20 symed I1 : broches héritées au pas de 2,5 mm");
        s.List().Select(x => x.Key).Should().Equal("user.twisted");
    }

    [Fact]
    public void A_batch_import_whose_rollback_fails_says_which_symbols_remain()
    {
        var batch = _t.File("lot.json");
        File.WriteAllBytes(batch, UserSymbolCodec.EncodeBatch(new[] { Lamp("user.a"), Lamp("user.b") }));
        FileStream? held = null;
        int calls = 0;
        var s = Store(_ =>
        {
            if (++calls < 2) return;
            held = new FileStream(Directory.GetFiles(_t.File("symbols"), "*.vsym").Single(), FileMode.Open, FileAccess.Read, FileShare.None);
            throw new IOException("disque plein");
        });
        try
        {
            var r = s.Import(batch);
            r.IsOk.Should().BeFalse();
            r.Error.Should().Contain("disque plein").And.Contain("user.a", "le retrait du premier symbole a échoué : il est signalé");
        }
        finally { held?.Dispose(); }
    }

    [Fact]
    public void A_failed_replacement_leaves_the_previous_file_intact()
    {
        Store().Save(Lamp(), false).Should().BeNull();
        var failing = Store(_ => throw new IOException("disque plein"));
        failing.Save(Lamp() with { Name = "Nouveau" }, overwrite: true).Should().Contain("disque plein");
        Store().Load("user.lamp").Value!.Name.Should().Be("Voyant");
        Directory.GetFiles(_t.File("symbols")).Should().ContainSingle("aucun temporaire laissé");
    }

    [Fact]
    public void Hostile_files_are_refused_whole_and_skipped_from_the_listing()
    {
        Directory.CreateDirectory(_t.File("symbols"));
        void Put(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(_t.File("symbols"), name), bytes);
        var good = Encoding.UTF8.GetString(UserSymbolCodec.Encode(Lamp()));
        Put("big.vsym", new byte[UserSymbolCodec.MaxBytes + 1]);
        Put("utf8.vsym", new byte[] { 0xFF, 0xFE, 0x7B });
        Put("deep.vsym", Encoding.UTF8.GetBytes(new string('[', 40) + new string(']', 40)));
        Put("inf.vsym", Encoding.UTF8.GetBytes(good.Replace("\"r\": 4", "\"r\": 1e400")));
        Put("key.vsym", Encoding.UTF8.GetBytes(good.Replace("user.lamp", "iec.lamp")));
        Put("two.vsym", UserSymbolCodec.EncodeBatch(new[] { Lamp("user.a"), Lamp("user.b") }));
        Put("format.vsym", Encoding.UTF8.GetBytes(good.Replace("lammecad-symbols/1", "lammecad-symbols/9")));
        Put("nulls.vsym", Encoding.UTF8.GetBytes(good.Replace("\"name\": \"Voyant\"", "\"name\": null")));
        Put("ok.vsym", Encoding.UTF8.GetBytes(good));
        var s = Store();
        s.List().Select(x => x.Key).Should().Equal("user.lamp");
        _log.Count(l => l.Contains(".vsym")).Should().Be(8);
    }

    [Fact]
    public void Random_mutations_never_throw()
    {
        var good = UserSymbolCodec.Encode(Lamp());
        var rnd = new Random(21);
        for (int i = 0; i < 2000; i++)
        {
            var b = (byte[])good.Clone();
            for (int k = 0; k < 1 + rnd.Next(4); k++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
            var r = UserSymbolCodec.Decode(b);
            if (r.IsOk) r.Value!.Key.Should().StartWith("user.");
        }
    }

    [Fact]
    public void Batch_import_is_all_or_nothing_and_export_round_trips()
    {
        var s = Store();
        var batch = _t.File("lot.json");
        File.WriteAllBytes(batch, UserSymbolCodec.EncodeBatch(new[] { Lamp("user.a"), Lamp("user.b") }));
        var r = s.Import(batch);
        r.IsOk.Should().BeTrue(r.Error);
        s.List().Select(x => x.Key).Should().Equal("user.a", "user.b");

        File.WriteAllBytes(batch, UserSymbolCodec.EncodeBatch(new[] { Lamp("user.c"), Lamp("user.a") }));
        s.Import(batch).IsOk.Should().BeFalse("user.a existe déjà");
        s.List().Select(x => x.Key).Should().Equal("user.a", "user.b");
        File.WriteAllBytes(batch, UserSymbolCodec.EncodeBatch(new[] { Lamp("user.shipped") }));
        s.Import(batch, k => k == "user.shipped").IsOk.Should().BeFalse("clé du catalogue livré");
        s.Import(_t.File("x.txt")).IsOk.Should().BeFalse();

        var out1 = _t.File("one.vsym");
        s.Export(s.Load("user.a").Value!, out1).Should().BeNull();
        var all = _t.File("all.json");
        s.ExportBatch(s.List(), all).Should().BeNull();
        var other = new UserSymbolStore(_t.File("other"));
        other.Import(out1).Value!.Single().Key.Should().Be("user.a");
        other.Import(all).IsOk.Should().BeFalse("user.a déjà importé : refus du lot entier");
        other.Delete("user.a");
        other.Import(all).Value!.Select(x => x.Key).Should().Equal("user.a", "user.b");
        Same(other.Load("user.b").Value!, Lamp("user.b"));
    }

    [Fact]
    public void No_shipped_symbol_uses_the_user_namespace()
    {
        var files = Directory.GetFiles(Path.Combine(RealSymbols.Root(), "assets", "symbols"), "*.json", SearchOption.AllDirectories);
        files.Should().NotBeEmpty();
        SymbolLibraryStore.ImportJsonFiles(files.Where(f => !Path.GetFileName(f).StartsWith('_') || Path.GetFileName(f) == "_reference.json"))
            .Should().NotContain(x => x.Key.StartsWith("user.", StringComparison.Ordinal));
    }
}
