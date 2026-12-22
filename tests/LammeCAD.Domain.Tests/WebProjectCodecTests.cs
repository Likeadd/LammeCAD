using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Échange de projets avec l'atelier en ligne : aller-retour, objets non représentables, entrée hostile.</summary>
public class WebProjectCodecTests
{
    private static SymbolInstance Sym(EntityId folio, string key, double x, double y, Rotation90 rot = Rotation90.R0, bool mirror = false, int z = 0, string tag = "") =>
        new() { Id = EntityId.New(), FolioId = folio, SymbolKey = key, Position = new Point2(x, y), Rotation = rot, Mirror = mirror, Tag = tag, ZOrder = z };

    [Fact]
    public void Round_trip_keeps_symbols_wires_texts_and_shapes()
    {
        var source = EntityId.New();
        var entities = new FolioEntity[]
        {
            Sym(source, "iec.coil.contactor", 50, 60, Rotation90.R90, true, 1, "K1"),
            new Wire { Id = EntityId.New(), FolioId = source, Points = ValueList.Of(new Point2(10, 10), new Point2(10, 40), new Point2(60, 40)), Number = "W12", Class = "pe", ZOrder = 2 },
            new TextItem { Id = EntityId.New(), FolioId = source, Position = new Point2(20, 30), Text = "Départ moteur", Height = 5, ZOrder = 3 },
            new GraphicShape { Id = EntityId.New(), FolioId = source, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(10, 10), new Point2(100, 80)), ZOrder = 4 },
            new GraphicShape { Id = EntityId.New(), FolioId = source, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(5, 5), new Point2(50, 5)), ZOrder = 5 },
            new GraphicShape { Id = EntityId.New(), FolioId = source, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(200, 100)), Radius = 12.5, ZOrder = 6 },
        };

        var encoded = WebProjectCodec.Encode("  Mon projet  ", entities);

        encoded.Exported.Should().Be(6);
        encoded.Skipped.Should().Be(0);
        encoded.Json.Should().Contain("\"name\": \"Mon projet\"");

        var target = EntityId.New();
        var decoded = WebProjectCodec.Decode(encoded.Json, target);

        decoded.Name.Should().Be("Mon projet");
        decoded.Skipped.Should().Be(0);
        decoded.Entities.Should().HaveCount(6);
        decoded.Entities.Should().AllSatisfy(e =>
        {
            e.FolioId.Should().Be(target);
            entities.Select(s => s.Id).Should().NotContain(e.Id, "les identifiants sont recréés");
        });

        var symbol = decoded.Entities.OfType<SymbolInstance>().Single();
        symbol.SymbolKey.Should().Be("iec.coil.contactor");
        symbol.Position.Should().Be(new Point2(50, 60));
        symbol.Rotation.Should().Be(Rotation90.R90);
        symbol.Mirror.Should().BeTrue();
        symbol.Tag.Should().Be("K1");
        symbol.ZOrder.Should().Be(1);

        var wire = decoded.Entities.OfType<Wire>().Single();
        wire.Points.Should().Equal(new Point2(10, 10), new Point2(10, 40), new Point2(60, 40));
        wire.Number.Should().Be("W12");
        wire.Class.Should().Be("pe");

        var text = decoded.Entities.OfType<TextItem>().Single();
        text.Text.Should().Be("Départ moteur");
        text.Position.Should().Be(new Point2(20, 30));
        text.Height.Should().Be(5);

        var shapes = decoded.Entities.OfType<GraphicShape>().ToList();
        shapes.Select(s => s.Kind).Should().Equal(ShapeKind.Rect, ShapeKind.Line, ShapeKind.Circle);
        shapes[0].Points.Should().Equal(new Point2(10, 10), new Point2(100, 80));
        shapes[2].Radius.Should().Be(12.5);
        shapes[2].Points.Should().Equal(new Point2(200, 100));
    }

    [Fact]
    public void Entities_not_representable_online_are_skipped_and_counted()
    {
        var folio = EntityId.New();
        var entities = new FolioEntity[]
        {
            Sym(folio, "iec.coil.contactor", 10, 10),
            new TextItem { Id = EntityId.New(), FolioId = folio, Text = "   " },
            new GraphicShape { Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Polyline, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 0), new Point2(1, 1)) },
            new GraphicShape { Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 5 },
            new GraphicShape { Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Circle, Points = ValueList.Of(new Point2(0, 0)), Radius = 0 },
        };

        var encoded = WebProjectCodec.Encode(null, entities);

        encoded.Exported.Should().Be(1);
        encoded.Skipped.Should().Be(4);
        encoded.Json.Should().Contain("\"name\": \"Projet\"");
        var decoded = WebProjectCodec.Decode(encoded.Json, EntityId.New());
        decoded.Entities.Should().ContainSingle().Which.Should().BeOfType<SymbolInstance>();
    }

    [Fact]
    public void Decode_ignores_invalid_entities_and_normalizes_rotation()
    {
        const string json = """
        { "name": "Charge", "entities": [
          { "kind": "symbol", "symbolKey": "k", "x": 10, "y": 20, "rotation": -90, "z": 3 },
          { "kind": "symbol", "symbolKey": "", "x": 1, "y": 1 },
          { "kind": "symbol", "symbolKey": "k", "x": "1", "y": 1 },
          { "kind": "symbol", "symbolKey": "k", "x": 1e300, "y": 1 },
          { "kind": "wire", "points": [ { "x": 0, "y": 0 }, { "x": 10, "y": 10 } ] },
          { "kind": "wire", "points": [ { "x": 0, "y": 0 }, { "x": 10, "y": 0 } ], "number": "W1", "wireClass": "control" },
          { "kind": "text", "x": 1, "y": 2, "text": "", "height": 3.5 },
          { "kind": "text", "x": 1, "y": 2, "text": "OK", "height": 999 },
          { "kind": "shape", "shape": "circle", "points": [ { "x": 5, "y": 5 } ], "radius": -1 },
          { "kind": "shape", "shape": "ellipse", "points": [ { "x": 5, "y": 5 } ] },
          { "kind": "inconnu", "x": 1 },
          "texte",
          null
        ] }
        """;

        var decoded = WebProjectCodec.Decode(json, EntityId.New());

        decoded.Name.Should().Be("Charge");
        decoded.Entities.Should().HaveCount(3);
        decoded.Skipped.Should().Be(10);
        decoded.Entities.OfType<SymbolInstance>().Single().Rotation.Should().Be(Rotation90.R270);
        decoded.Entities.OfType<SymbolInstance>().Single().ZOrder.Should().Be(3);
        decoded.Entities.OfType<Wire>().Single().Class.Should().Be("", "la classe « control » du web n'a pas d'équivalent unique côté Windows");
        decoded.Entities.OfType<TextItem>().Single().Height.Should().Be(3.5, "hauteur hors bornes : valeur par défaut");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas du json")]
    [InlineData("[]")]
    [InlineData("{\"name\":\"x\"}")]
    [InlineData("{\"name\":\"x\",\"entities\":{}}")]
    public void Decode_refuses_missing_or_malformed_input_with_invalid_data(string json)
    {
        var act = () => WebProjectCodec.Decode(json, EntityId.New());
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Decode_refuses_too_many_entities_and_oversized_text()
    {
        var tooMany = "{\"name\":\"x\",\"entities\":[" + string.Join(",", Enumerable.Repeat("{\"kind\":\"inconnu\"}", WebProjectCodec.MaxEntities + 1)) + "]}";
        var act1 = () => WebProjectCodec.Decode(tooMany, EntityId.New());
        act1.Should().Throw<InvalidDataException>();

        var oversized = "{\"name\":\"x\",\"entities\":[],\"pad\":\"" + new string('a', WebProjectCodec.MaxJsonBytes) + "\"}";
        var act2 = () => WebProjectCodec.Decode(oversized, EntityId.New());
        act2.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Wire_class_mapping_never_invents_a_windows_class()
    {
        var folio = EntityId.New();
        var wire = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)), Class = "control-ac" };

        var encoded = WebProjectCodec.Encode("Classe", new FolioEntity[] { wire });
        encoded.Json.Should().Contain("\"wireClass\": \"control\"", "une classe Windows sans équivalent web exact est écrite « control »");

        var decodedControl = WebProjectCodec.Decode(encoded.Json, folio);
        decodedControl.Entities.OfType<Wire>().Single().Class.Should().Be("", "« control » ne doit pas devenir une classe Windows inventée");

        var decodedPower = WebProjectCodec.Decode("{\"name\":\"x\",\"entities\":[{\"kind\":\"wire\",\"points\":[{\"x\":0,\"y\":0},{\"x\":10,\"y\":0}],\"wireClass\":\"power\"}]}", folio);
        decodedPower.Entities.OfType<Wire>().Single().Class.Should().Be("power");
    }

    [Fact]
    public void Project_round_trip_keeps_all_folios_and_counts_them()
    {
        var first = EntityId.New();
        var second = EntityId.New();
        var encoded = WebProjectCodec.EncodeProject("  Usine  ", new[]
        {
            new WebFolio("Commande", new FolioEntity[] { Sym(first, "iec.coil.contactor", 10, 20, tag: "K1") }),
            new WebFolio("Puissance", new FolioEntity[]
            {
                Sym(second, "iec.breaker", 30, 40, tag: "Q1"),
                new Wire { Id = EntityId.New(), FolioId = second, Points = ValueList.Of(new Point2(0, 0), new Point2(30, 0)), Class = "power" }
            })
        });

        encoded.Exported.Should().Be(3);
        encoded.Skipped.Should().Be(0);
        encoded.Json.Should().Contain("\"folios\"");

        var decoded = WebProjectCodec.DecodeProject(encoded.Json);

        decoded.Name.Should().Be("Usine");
        decoded.Skipped.Should().Be(0);
        decoded.Folios.Should().HaveCount(2);
        decoded.Folios[0].Name.Should().Be("Commande");
        decoded.Folios[1].Name.Should().Be("Puissance");
        decoded.Folios[0].FolioId.Should().NotBe(decoded.Folios[1].FolioId);
        decoded.Folios[0].Entities.Should().ContainSingle().Which.Should().BeOfType<SymbolInstance>();
        decoded.Folios[1].Entities.Should().HaveCount(2);
        decoded.Folios.SelectMany(f => f.Entities).Should().AllSatisfy(e => decoded.Folios.Select(f => f.FolioId).Should().Contain(e.FolioId));
    }

    [Fact]
    public void Project_decode_accepts_the_single_folio_shape_and_refuses_bad_shapes()
    {
        var single = WebProjectCodec.DecodeProject("{\"name\":\"Ancien\",\"entities\":[{\"kind\":\"symbol\",\"symbolKey\":\"k\",\"x\":1,\"y\":2}]}");
        single.Name.Should().Be("Ancien");
        single.Folios.Should().ContainSingle().Which.Name.Should().Be("Folio 1");
        single.Folios[0].Entities.Should().ContainSingle();

        var tooMany = "{\"name\":\"x\",\"folios\":[" + string.Join(",", Enumerable.Repeat("{\"name\":\"f\",\"entities\":[]}", WebProjectCodec.MaxFolios + 1)) + "]}";
        var actMany = () => WebProjectCodec.DecodeProject(tooMany);
        actMany.Should().Throw<InvalidDataException>();

        var noFolios = () => WebProjectCodec.DecodeProject("{\"name\":\"x\",\"folios\":[]}");
        noFolios.Should().Throw<InvalidDataException>();

        var badFolio = () => WebProjectCodec.DecodeProject("{\"name\":\"x\",\"folios\":[{\"name\":\"f\"}]}");
        badFolio.Should().Throw<InvalidDataException>();

        var total = "{\"name\":\"x\",\"folios\":[" + string.Join(",", Enumerable.Repeat("{\"name\":\"f\",\"entities\":[" + string.Join(",", Enumerable.Repeat("{\"kind\":\"inconnu\"}", 6000)) + "]}", 2)) + "]}";
        var actTotal = () => WebProjectCodec.DecodeProject(total);
        actTotal.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Encode_clamps_z_order_and_name()
    {
        var folio = EntityId.New();
        var symbol = Sym(folio, "iec.coil.contactor", 10, 10, z: int.MaxValue);
        var encoded = WebProjectCodec.Encode(new string('a', WebProjectCodec.MaxNameLength + 50), new FolioEntity[] { symbol });

        var decoded = WebProjectCodec.Decode(encoded.Json, folio);

        decoded.Name.Should().HaveLength(WebProjectCodec.MaxNameLength);
        decoded.Entities.OfType<SymbolInstance>().Single().ZOrder.Should().Be(WebProjectCodec.MaxZ);
    }

    /// <summary>Fichier tel que l'atelier l'exporte : premier folio à la racine, suivants dans extraFolios, cartouche, câbles et sections.</summary>
    private const string AtelierFile = """
        {
          "name": "Pompe", "firstFolioName": "Puissance",
          "info": { "client": "ACME", "affair": "A-2042", "author": "M. D.", "date": "22/12/2026", "revision": "B", "inconnu": "x" },
          "entities": [
            { "id": "a", "kind": "wire", "points": [{"x":10,"y":10},{"x":10,"y":40}], "wireClass": "power", "cable": "W1", "section": "2,5", "z": 0 },
            { "id": "b", "kind": "wire", "points": [{"x":20,"y":10},{"x":20,"y":40}], "wireClass": "pe", "cable": "W1", "section": "4", "z": 1 },
            { "id": "c", "kind": "wire", "points": [{"x":30,"y":10},{"x":30,"y":40}], "section": "gros", "z": 2 }
          ],
          "extraFolios": [ { "name": "Commande", "entities": [
            { "id": "d", "kind": "wire", "points": [{"x":10,"y":10},{"x":10,"y":40}], "wireClass": "power", "cable": "W1", "section": "2.5 mm²", "z": 0 } ] } ]
        }
        """;

    [Fact]
    public void Atelier_file_brings_title_block_folios_cables_and_sections()
    {
        var entities = WebProjectCodec.DecodeProject(AtelierFile).ToEntities();

        var info = entities.OfType<ProjectInfo>().Single();
        (info.Name, info.Client, info.Job).Should().Be(("Pompe", "ACME", "A-2042"));
        info.Settings["titleblock.drawnBy"].Should().Be("M. D.");
        info.Settings["titleblock.date"].Should().Be("22/12/2026");
        entities.OfType<Folio>().Select(f => (f.Number, f.Name, f.Revision)).Should().Equal((1, "Puissance", "B"), (2, "Commande", "B"));

        var wires = entities.OfType<Wire>().ToList();
        wires.Select(w => w.WireType).Should().Equal("2.5 mm²", "4 mm²", null, "2.5 mm²");
        var cable = entities.OfType<Cable>().Single();
        (cable.Tag, cable.CoreCount, cable.CrossSection, cable.HasProtectiveCore).Should().Be(("W1", 3, 2.5, true));
        var cores = entities.OfType<CableCore>().ToList();
        cores.Select(k => k.Wire).Should().Equal(wires[0].Id, wires[1].Id, wires[3].Id);
        cores.Select(k => k.CrossSection).Should().Equal(0, 4, 0);
        cores.Select(k => k.Color).Should().Equal("BU", "GNYE", "BN");
    }

    [Fact]
    public void Title_block_cables_and_sections_survive_the_round_trip()
    {
        var first = WebProjectCodec.DecodeProject(AtelierFile);
        var entities = first.ToEntities();
        var folios = first.Folios.Select(f => new WebFolio(f.Name, f.Entities)).ToList();

        var second = WebProjectCodec.DecodeProject(WebProjectCodec.EncodeProject(first.Name, folios, entities).Json);

        second.Info.Should().Be(first.Info);
        second.Folios.Select(f => f.Name).Should().Equal("Puissance", "Commande");
        second.Folios.SelectMany(f => f.Entities).OfType<Wire>().Select(w => w.WireType).Should().Equal("2.5 mm²", "4 mm²", null, "2.5 mm²");
        second.Cables.OfType<CableCore>().Select(k => k.Color).Should().Equal("BU", "GNYE", "BN");
    }

    [Theory]
    [InlineData("""{ "name": "P", "entities": [], "info": "x" }""")]
    [InlineData("""{ "name": "P", "entities": [], "info": { "client": 12, "date": null } }""")]
    public void Malformed_title_block_is_left_empty(string json) =>
        WebProjectCodec.DecodeProject(json).Info.Should().Be(WebProjectInfo.Empty);

    [Fact]
    public void Extra_folios_count_toward_the_limits()
    {
        var many = string.Join(",", Enumerable.Repeat("""{ "name": "F", "entities": [] }""", WebProjectCodec.MaxFolios));
        var act = () => WebProjectCodec.DecodeProject($$"""{ "name": "P", "entities": [], "extraFolios": [{{many}}] }""");
        act.Should().Throw<InvalidDataException>();
    }
}
