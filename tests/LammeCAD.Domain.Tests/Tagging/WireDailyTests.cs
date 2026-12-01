using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Tests.Verification;
using LammeCAD.Domain.Verification;
using Xunit;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>Scène de fils : appareil A (broches 1/2 en ±5) en (50 ; 50), B en (100 ; 105), terre en (200 ; 50).</summary>
internal static class WireScene
{
    public const string Dev = "w.dev", Pe = "w.pe";
    public static EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));
    public static readonly EntityId Folio = Id(2);

    public static InMemorySymbolCatalog Catalog() => new(new[]
    {
        new SymbolDefinition
        {
            Key = Dev, Role = SymbolRole.Generic, FunctionLetter = "Q",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
        new SymbolDefinition { Key = Pe, Role = SymbolRole.Earth, ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, 0) }) },
    });

    public static Wire W(int id, params (double X, double Y)[] pts) =>
        new() { Id = Id(id), FolioId = Folio, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };

    /// <summary>A:2 —w10 (vertical)— coude (50 ; 100) —w11— B:1 ; w12 isolé de A:1 vers le haut ; w13 relié à la terre.</summary>
    public static List<Entity> Build() => new()
    {
        new ProjectInfo { Id = Id(1) },
        new Folio { Id = Folio, Number = 1 },
        new SymbolInstance { Id = Id(3), FolioId = Folio, SymbolKey = Dev, Position = new Point2(50, 50) },
        new SymbolInstance { Id = Id(4), FolioId = Folio, SymbolKey = Dev, Position = new Point2(100, 105) },
        new SymbolInstance { Id = Id(5), FolioId = Folio, SymbolKey = Pe, Position = new Point2(200, 50) },
        W(10, (50, 55), (50, 100)),
        W(11, (50, 100), (100, 100)),
        W(12, (50, 45), (50, 20)),
        W(13, (200, 50), (200, 80), (230, 80)),
    };

    public static PotentialResult Pot(IEnumerable<Entity> es) => new PotentialEngine(Catalog()).Compute(es.OfType<FolioEntity>());

    public static HashSet<string> Partition(PotentialResult r) =>
        r.Potentials.Select(p => string.Join(",", p.Members.Select(m => m.ToString()).Order(StringComparer.Ordinal))).ToHashSet();

    public static List<Entity> With(List<Entity> es, params Entity[] changed)
    {
        var map = changed.ToDictionary(e => e.Id);
        return es.Select(e => map.GetValueOrDefault(e.Id, e)).Concat(changed.Where(c => es.All(e => e.Id != c.Id))).ToList();
    }
}

/// <summary>Spec P12 § 6-7 (Domain) : repère manuel par potentiel, coupure de fil, couleurs IEC 60757, grille d'attributs, règle vert-jaune.</summary>
public class WireDailyTests
{
    private static EntityId I(int n) => WireScene.Id(n);

    // ---------- repère manuel ----------

    [Fact]
    public void Manual_number_is_written_and_locked_on_every_wire_of_the_potential()
    {
        var es = WireScene.Build();
        var plan = ManualWireNumber.Plan(es, WireScene.Pot(es), I(10), " 12 ");
        plan.IsRefused.Should().BeFalse();
        plan.Potential.Should().Equal(I(10), I(11));
        plan.Updated.Select(w => (w.Id, w.Number, w.NumberLocked)).Should().Equal((I(10), "12", true), (I(11), "12", true));
    }

    [Fact]
    public void Manual_number_already_locked_on_another_potential_is_refused()
    {
        var es = WireScene.With(WireScene.Build(), WireScene.W(12, (50, 45), (50, 20)) with { Number = "12", NumberLocked = true });
        var plan = ManualWireNumber.Plan(es, WireScene.Pot(es), I(10), "12");
        plan.Refusal.Should().Be(ManualWireNumberRefusal.LockedElsewhere);
        plan.Conflict.Should().Be(I(12));
        plan.Updated.Should().BeEmpty();
        // non verrouillé ailleurs : accepté (la numérotation automatique renumérotera l'autre potentiel)
        var unlocked = WireScene.With(WireScene.Build(), WireScene.W(12, (50, 45), (50, 20)) with { Number = "12" });
        ManualWireNumber.Plan(unlocked, WireScene.Pot(unlocked), I(10), "12").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Blank_value_clears_the_number_and_releases_the_lock_on_the_whole_potential()
    {
        var es = WireScene.With(WireScene.Build(), WireScene.W(10, (50, 55), (50, 100)) with { Number = "7", NumberLocked = true },
            WireScene.W(11, (50, 100), (100, 100)) with { Number = "7", NumberLocked = true });
        var plan = ManualWireNumber.Plan(es, WireScene.Pot(es), I(11), "  ");
        plan.Updated.Should().OnlyContain(w => w.Number == null && !w.NumberLocked).And.HaveCount(2);
    }

    [Fact]
    public void Manual_number_refuses_invalid_values_missing_and_generated_wires()
    {
        var es = WireScene.Build();
        var pot = WireScene.Pot(es);
        ManualWireNumber.Plan(es, pot, I(10), new string('9', ManualWireNumber.MaxLength + 1)).Refusal.Should().Be(ManualWireNumberRefusal.InvalidValue);
        ManualWireNumber.Plan(es, pot, I(10), "a\tb").Refusal.Should().Be(ManualWireNumberRefusal.InvalidValue);
        ManualWireNumber.Plan(es, pot, I(99), "1").Refusal.Should().Be(ManualWireNumberRefusal.MissingWire);
        var gen = WireScene.With(es, WireScene.W(12, (50, 45), (50, 20)) with { Layer = "gen.report" });
        ManualWireNumber.Plan(gen, WireScene.Pot(gen), I(12), "1").Refusal.Should().Be(ManualWireNumberRefusal.Generated);
    }

    [Fact]
    public void Automatic_numbering_never_changes_a_locked_number()
    {
        var es = WireScene.Build();
        var plan = ManualWireNumber.Plan(es, WireScene.Pot(es), I(10), "X9");
        var after = WireScene.With(es, plan.Updated.ToArray());
        var auto = WireNumbering.Plan(after, WireScene.Pot(after), null, renumberExisting: true);
        auto.Changes.Should().NotContain(c => c.Wire == I(10) || c.Wire == I(11));
        auto.Changes.Should().NotContain(c => c.NewNumber == "X9");
    }

    // ---------- coupure ----------

    [Fact]
    public void Break_without_gap_keeps_the_potential_partition_and_copies_the_values()
    {
        var w = WireScene.W(13, (200, 50), (200, 80), (230, 80)) with { Number = "PE1", NumberLocked = true, Color = "GNYE", WireType = "T" };
        var es = WireScene.With(WireScene.Build(), w);
        var r = WireBreak.Split(w, new Point2(215, 80), 0, I(14));
        r.IsOk.Should().BeTrue();
        var (a, b) = (r.Value!.First, r.Value.Second);
        a.Id.Should().Be(I(13));
        a.Points.Should().Equal(new Point2(200, 50), new Point2(200, 80), new Point2(215, 80));
        b.Points.Should().Equal(new Point2(215, 80), new Point2(230, 80));
        (b.Id, b.Number, b.NumberLocked, b.Color, b.WireType, b.ZOrder, b.Layer).Should().Be((I(14), "PE1", true, "GNYE", "T", w.ZOrder, w.Layer));
        var before = WireScene.Partition(WireScene.Pot(es));
        var after = WireScene.Partition(WireScene.Pot(WireScene.With(es, a, b)));
        // même partition, le nouveau fil rejoignant le potentiel du fil coupé
        after.Select(p => p.Replace("," + I(14), "", StringComparison.Ordinal)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Break_with_gap_splits_the_potential_and_unnumbers_the_second_part()
    {
        var w = WireScene.W(10, (50, 55), (50, 100)) with { Number = "3", NumberLocked = true };
        var es = WireScene.With(WireScene.Build(), w);
        var r = WireBreak.Split(w, new Point2(50, 70), 5, I(14));
        r.Value!.First.Points.Should().Equal(new Point2(50, 55), new Point2(50, 70));
        r.Value.Second.Points.Should().Equal(new Point2(50, 75), new Point2(50, 100));
        (r.Value.Second.Number, r.Value.Second.NumberLocked).Should().Be((null, false));
        (r.Value.First.Number, r.Value.First.NumberLocked).Should().Be(("3", true));
        var pot = WireScene.Pot(WireScene.With(es, r.Value.First, r.Value.Second));
        pot.OfWire(I(10))!.Id.Should().NotBe(pot.OfWire(I(14))!.Id);
        // place insuffisante en aval : la 1re partie finit un pas plus tôt
        var near = WireBreak.Split(w, new Point2(50, 97), 5, I(14)).Value!;
        near.First.Points[^1].Should().Be(new Point2(50, 92));
        near.Second.Points[0].Should().Be(new Point2(50, 97));
    }

    [Fact]
    public void Break_refuses_ends_bends_points_off_the_wire_and_too_short_segments()
    {
        var w = WireScene.W(13, (200, 50), (200, 80), (230, 80));
        WireBreak.Split(w, new Point2(200, 50), 0, I(14)).Error.Should().Be(WireBreakRefusal.AtEndpoint);
        WireBreak.Split(w, new Point2(230, 80), 0, I(14)).Error.Should().Be(WireBreakRefusal.AtEndpoint);
        WireBreak.Split(w, new Point2(200, 80), 0, I(14)).Error.Should().Be(WireBreakRefusal.AtBend);
        WireBreak.Split(w, new Point2(210, 70), 0, I(14)).Error.Should().Be(WireBreakRefusal.NotOnWire);
        WireBreak.Split(w, new Point2(215, 80), 20, I(14)).Error.Should().Be(WireBreakRefusal.SegmentTooShort);
        WireBreak.Split(w, new Point2(215, 80), double.NaN, I(14)).Error.Should().Be(WireBreakRefusal.InvalidGap);
        WireBreak.Split(w, new Point2(215, 80), -1, I(14)).Error.Should().Be(WireBreakRefusal.InvalidGap);
    }

    [Property(MaxTest = 200)]
    public void Break_at_any_interior_point_gives_two_orthogonal_parts_joined_at_the_cut(PositiveInt along, bool horizontal)
    {
        double t = 1 + (along.Get % 98);                // 1…98 sur un segment de 100 mm (jamais une extrémité)
        var w = horizontal ? WireScene.W(20, (0, 0), (100, 0), (100, 50)) : WireScene.W(20, (0, 0), (0, 100), (50, 100));
        var at = horizontal ? new Point2(t, 0) : new Point2(0, t);
        var r = WireBreak.Split(w, at, 0, I(21)).Value!;
        Wire.IsOrthogonal(r.First.Points).Should().BeTrue();
        Wire.IsOrthogonal(r.Second.Points).Should().BeTrue();
        r.First.Points[^1].Should().Be(at);
        r.Second.Points[0].Should().Be(at);
        (r.First.Points.Count + r.Second.Points.Count).Should().Be(w.Points.Count + 2);
        WireBreak.NearestPoint(w, new Point2(at.X - (horizontal ? 0 : 3), at.Y - (horizontal ? 3 : 0))).DistanceTo(at).Should().BeLessThan(1e-9);
    }

    // ---------- couleurs ----------

    [Theory]
    [InlineData("bk", "BK")]
    [InlineData(" gn/ye ", "GNYE")]
    [InlineData("YE-GN", "GNYE")]
    [InlineData("", "")]
    [InlineData("  ", "")]
    [InlineData("GD", null)]
    [InlineData("XX", null)]
    [InlineData("BKBKBKBKBKBKBKBKBK", null)]
    public void Wire_colors_are_normalized_to_the_iec_60757_codes(string input, string? expected) =>
        WireColors.Normalize(input).Should().Be(expected);

    [Fact]
    public void Wire_color_table_has_its_source_and_only_canonical_codes_are_valid()
    {
        WireColors.Source.Should().Contain("IEC 60757");
        WireColors.Codes.Should().HaveCount(13).And.Contain(WireColors.Protective);
        WireColors.IsCanonical("").Should().BeTrue();
        WireColors.IsCanonical("RD").Should().BeTrue();
        WireColors.IsCanonical("rd").Should().BeFalse();
        WireColors.IsCanonical(null).Should().BeFalse();
    }

    [Fact]
    public void Old_wire_json_without_color_reads_an_empty_color_and_round_trips()
    {
        var json = DomainJson.Serialize(WireScene.W(10, (0, 0), (10, 0)));
        json.Should().Contain("\"Color\":\"\"");
        var old = json.Replace(",\"Color\":\"\"", "", StringComparison.Ordinal);
        old.Should().NotContain("Color");
        ((Wire)DomainJson.Deserialize(old)).Color.Should().Be("");
        var red = WireScene.W(10, (0, 0), (10, 0)) with { Color = "RD" };
        ((Wire)DomainJson.Deserialize(DomainJson.Serialize(red))).Should().Be(red);
    }

    [Fact]
    public void Green_yellow_wire_outside_the_pe_potential_is_a_verification_warning()
    {
        var es = WireScene.With(WireScene.Build(),
            WireScene.W(13, (200, 50), (200, 80), (230, 80)) with { Color = WireColors.Protective },
            WireScene.W(12, (50, 45), (50, 20)) with { Color = WireColors.Protective, Number = "5" });
        var report = ProjectVerifier.Run(Vk.Ctx(es, WireScene.Catalog()), id => id == "cable.wire-protective-color");
        report.Findings.Should().ContainSingle();
        var f = report.Findings[0];
        (f.RuleId, f.Severity, f.Subject, f.Detail).Should().Be(("cable.wire-protective-color", Severity.Warning, I(12), "5"));
        report.Rules.Should().Contain(r => r.Id == "cable.wire-protective-color");
    }

    // ---------- grille d'attributs ----------

    private static KeyValuePair<string, string> Kv(string k, string v) => new(k, v);

    [Fact]
    public void Attribute_grid_validation_reports_the_first_bad_row()
    {
        AttributeRules.Validate(new[] { Kv("a", "1"), Kv(" b ", "") }).Should().BeNull();
        AttributeRules.Validate(new[] { Kv("a", "1"), Kv(" ", "x") }).Should().Be(new AttributeError(1, AttributeRefusal.EmptyKey, ""));
        AttributeRules.Validate(new[] { Kv(new string('k', 65), "1") })!.Reason.Should().Be(AttributeRefusal.KeyTooLong);
        AttributeRules.Validate(new[] { Kv("a\u0001", "1") })!.Reason.Should().Be(AttributeRefusal.ControlCharacter);
        AttributeRules.Validate(new[] { Kv("a", "1"), Kv("a ", "2") })!.Should().Be(new AttributeError(1, AttributeRefusal.DuplicateKey, "a"));
        AttributeRules.Validate(new[] { Kv("a", new string('v', 4097)) })!.Reason.Should().Be(AttributeRefusal.ValueTooLong);
        AttributeRules.Validate(new[] { Kv("a", new string('v', 4096)) }).Should().BeNull();
        foreach (var reserved in new[] { "function", "LOCATION", "tagLocked", "article" })
            AttributeRules.Validate(new[] { Kv(reserved, "x") })!.Reason.Should().Be(AttributeRefusal.ReservedKey);
    }

    [Fact]
    public void Attribute_grid_keeps_reserved_entries_and_drops_blank_values()
    {
        var current = ValueMap.Empty.With("function", "=P1").With("tagLocked", "true").With("old", "x");
        var map = AttributeRules.Apply(current, new[] { Kv("note", "n"), Kv("empty", " ") });
        map.Should().BeEquivalentTo(ValueMap.Empty.With("function", "=P1").With("tagLocked", "true").With("note", "n"));
        AttributeRules.Editable(current).Select(kv => kv.Key).Should().Equal("old");
        var act = () => AttributeRules.Apply(current, new[] { Kv("location", "+A") });
        act.Should().Throw<ArgumentException>();
    }
}
