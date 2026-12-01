using System.Diagnostics;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Revisions;

public class ProjectDiffTests
{
    private static EntityId I(int n) => RevisionFixtures.Id(n);

    // ---------- G3 (partie Domain) ----------

    [Fact]
    public void G3_has_exactly_one_added_one_removed_and_one_modified()
    {
        var diff = ProjectDiff.Compare(RevisionFixtures.R1(), RevisionFixtures.Current());
        diff.Entries.Select(e => (e.Kind, e.EntityType, e.Id)).Should().Equal(
            (DiffKind.Added, nameof(SymbolInstance), I(23)), (DiffKind.Removed, nameof(Wire), I(31)), (DiffKind.Modified, nameof(Component), I(10)));
        diff.Entries[2].ChangedProperties.Should().Equal("Tag");
        diff.Entries[0].ChangedProperties.Should().BeEmpty();
        diff.Counts[(nameof(Component), DiffKind.Modified)].Should().Be(1);
        diff.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void G3_diff_json_equals_the_versioned_reference()
    {
        var diff = ProjectDiff.Compare(RevisionFixtures.R1(), RevisionFixtures.Current());
        var json = DiffJson.Write(diff,
            new DiffSide("revision", RevisionPayload.Hash(RevisionFixtures.R1()), null, RevisionFixtures.R1Id, "R1"),
            new DiffSide("current", RevisionPayload.Hash(RevisionFixtures.Current()), "g3.vcad"),
            new DiffJsonOptions(false, new EntityDescriber(RevisionFixtures.R1()), new EntityDescriber(RevisionFixtures.Current())));
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "LammeCAD.slnx"))) root = root.Parent;
            File.WriteAllText(Path.Combine(root!.FullName, "tests", "LammeCAD.Cli.Tests", "references", "g3-diff.json"), json + "\n", new System.Text.UTF8Encoding(false));
        }
        var reference = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "references", "g3-diff.json"));
        (json + "\n").Should().Be(reference);
    }

    [Fact]
    public void Diff_json_with_values_adds_the_domain_json_of_the_entities()
    {
        var diff = ProjectDiff.Compare(RevisionFixtures.R1(), RevisionFixtures.Current());
        var json = DiffJson.Write(diff, new DiffSide("file", "a"), new DiffSide("file", "b"), new DiffJsonOptions(true));
        json.Should().Contain("\"before\"").And.Contain("\"after\"").And.Contain("\"Tag\":\"K2\"");
        DiffJson.Write(diff, new DiffSide("file", "a"), new DiffSide("file", "b")).Should().NotContain("\"before\"");
    }

    // ---------- règles ----------

    [Fact]
    public void Same_id_with_different_types_is_a_removal_then_an_addition()
    {
        var a = new List<Entity> { new Component { Id = I(1), Tag = "A" } };
        var b = new List<Entity> { new Cable { Id = I(1), Tag = "A" } };
        var diff = ProjectDiff.Compare(a, b);
        diff.Entries.Select(e => (e.Kind, e.EntityType)).Should().Equal((DiffKind.Added, nameof(Cable)), (DiffKind.Removed, nameof(Component)));
    }

    [Fact]
    public void Generated_content_is_flagged()
    {
        var gen = new TextItem { Id = I(2), FolioId = I(1), Layer = "gen.report.x", Text = "t" };
        var diff = ProjectDiff.Compare(Array.Empty<Entity>(), new Entity[] { gen, new TextItem { Id = I(3), FolioId = I(1), Text = "u" } });
        diff.Entries.Single(e => e.Id == I(2)).Generated.Should().BeTrue();
        diff.Entries.Single(e => e.Id == I(3)).Generated.Should().BeFalse();
    }

    [Fact]
    public void Duplicate_ids_or_null_entities_are_argument_exceptions()
    {
        var c = new Component { Id = I(1) };
        FluentActions.Invoking(() => ProjectDiff.Compare(new Entity[] { c, c }, Array.Empty<Entity>())).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ProjectDiff.Compare(Array.Empty<Entity>(), new Entity[] { null! })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ProjectDiff.Compare(null!, Array.Empty<Entity>())).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Several_changed_properties_are_listed_in_ordinal_order()
    {
        var a = new Component { Id = I(1), Tag = "K1", FunctionCode = "K", ArticleRef = "A" };
        var d = ProjectDiff.Compare(new Entity[] { a }, new Entity[] { a with { ArticleRef = "B", Tag = "K2", Attributes = ValueMap.Empty.With("x", "y") } });
        d.Entries.Single().ChangedProperties.Should().Equal("ArticleRef", "Attributes", "Tag");
    }

    [Fact]
    public void FromPairs_folds_before_after_pairs_and_ignores_empty_pairs()
    {
        var a = new Component { Id = I(1), Tag = "A" };
        var d = ProjectDiff.FromPairs(new (EntityId, Entity?, Entity?)[] { (I(1), a, a with { Tag = "B" }), (I(2), null, null), (I(3), null, new Component { Id = I(3) }) });
        d.Entries.Select(e => e.Kind).Should().Equal(DiffKind.Added, DiffKind.Modified);
    }

    // ---------- invariants (FsCheck) ----------

    private static (List<Entity> A, List<Entity> B) Build(List<Tuple<byte, string, string, byte>> items)
    {
        var a = new List<Entity>();
        var b = new List<Entity>();
        foreach (var g in items.GroupBy(i => i.Item1))
        {
            var (id, ta, tb, pres) = (g.First().Item1, g.First().Item2, g.First().Item3, g.First().Item4);
            var ea = new Component { Id = I(id + 1), Tag = ta ?? "" };
            var eb = new Component { Id = I(id + 1), Tag = tb ?? "" };
            switch (pres % 3) { case 0: a.Add(ea); break; case 1: b.Add(eb); break; default: a.Add(ea); b.Add(eb); break; }
        }
        return (a, b);
    }

    private static List<Entity> Shuffled(List<Entity> es, int seed) { var r = new System.Random(seed); return es.OrderBy(_ => r.Next()).ToList(); }

    [Property(MaxTest = 120)]
    public bool Compare_of_identical_states_is_empty(List<Tuple<byte, string, string, byte>> items) =>
        ProjectDiff.Compare(Build(items).A, Build(items).A).IsEmpty;

    [Property(MaxTest = 120)]
    public bool Compare_is_symmetric_and_independent_of_the_order(List<Tuple<byte, string, string, byte>> items)
    {
        var (a, b) = Build(items);
        var ab = ProjectDiff.Compare(a, b);
        var ba = ProjectDiff.Compare(b, a);
        bool sym = ab.Entries.Count == ba.Entries.Count
            && ab.Count(DiffKind.Added) == ba.Count(DiffKind.Removed) && ab.Count(DiffKind.Removed) == ba.Count(DiffKind.Added)
            && ab.Entries.Where(e => e.Kind == DiffKind.Modified).Select(e => (e.Id, string.Join(',', e.ChangedProperties)))
                .SequenceEqual(ba.Entries.Where(e => e.Kind == DiffKind.Modified).Select(e => (e.Id, string.Join(',', e.ChangedProperties))));
        var shuffled = ProjectDiff.Compare(Shuffled(a, 1), Shuffled(b, 2));
        return sym && shuffled.Entries.Select(e => (e.Kind, e.Id)).SequenceEqual(ab.Entries.Select(e => (e.Kind, e.Id)));
    }

    [Property(MaxTest = 120)]
    public bool Applying_the_diff_to_A_gives_B(List<Tuple<byte, string, string, byte>> items)
    {
        var (a, b) = Build(items);
        var diff = ProjectDiff.Compare(a, b);
        var state = a.ToDictionary(e => e.Id);
        foreach (var e in diff.Entries)
        {
            if (e.Kind == DiffKind.Removed) state.Remove(e.Id);
            else state[e.Id] = e.After!;
        }
        return state.Values.OrderBy(e => e.Id.Value).SequenceEqual(b.OrderBy(e => e.Id.Value));
    }

    [Fact]
    public void Equality_is_equivalent_to_no_different_property()
    {
        var a = new Component { Id = I(1), Tag = "K", Attributes = ValueMap.Empty.With("a", "1").With("b", "2") };
        var same = new Component { Id = I(1), Tag = "K", Attributes = ValueMap.Empty.With("b", "2").With("a", "1") };
        a.Equals(same).Should().BeTrue();
        ProjectDiff.Compare(new Entity[] { a }, new Entity[] { same }).IsEmpty.Should().BeTrue();
    }

    // ---------- performance ----------

    [Fact]
    public void Compare_of_fifty_thousand_entities_with_a_thousand_changes_is_under_a_second()
    {
        var a = Enumerable.Range(1, 50_000).Select(i => (Entity)new SymbolInstance
        {
            Id = new EntityId(new Guid(i, 0, 0, new byte[8])), FolioId = I(1), SymbolKey = "k", Position = new Point2(i, i), Tag = "T" + i,
        }).ToList();
        var b = a.Select((e, i) => i % 50 == 0 ? ((SymbolInstance)e) with { Tag = "X" + i } : e).ToList();
        var times = new List<double>();
        for (int run = 0; run < 5; run++)
        {
            var sw = Stopwatch.StartNew();
            var d = ProjectDiff.Compare(a, b);
            times.Add(sw.Elapsed.TotalSeconds);
            d.Entries.Should().HaveCount(1000);
        }
        times.Sort();
        times[2].Should().BeLessThan(1.0);
    }

    [Fact]
    public void Describer_names_entities_and_folios()
    {
        var d = new EntityDescriber(RevisionFixtures.R1());
        d.Describe(I(21)).Should().Be("Q1");
        d.Describe(I(2)).Should().Be("folio 1");
        d.FolioNumber(I(20)).Should().Be(1);
        d.Contains(I(999)).Should().BeFalse();
    }
}
