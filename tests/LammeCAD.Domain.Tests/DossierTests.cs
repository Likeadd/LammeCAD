using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Dossier (P23) : numéro affiché, sections, page de garde, classement et numérotation 1…n des folios.</summary>
public class DossierTests
{
    private sealed class EmptySource : IEndFolioSource
    {
        private static ReportTable Empty(string key) => new(key, key, ReportSource.Bom, default, default, default, default);
        public ReportTable Bom(IReadOnlyList<Entity> entities) => Empty("bom");
        public ReportTable Cables(IReadOnlyList<Entity> entities) => Empty("cables");
        public ConnectionReport Connections(IReadOnlyList<Entity> entities) => ConnectionLists.Build(entities, new InMemorySymbolCatalog(), PotentialResult.Empty);
    }

    private static Folio F(int n, FolioKind kind = FolioKind.Multiwire, string? section = null, string name = "") =>
        new() { Id = EntityId.New(), Name = name.Length > 0 ? name : $"F{n}", Number = n, Title = $"Titre {n}", Kind = kind,
            Properties = section == null ? ValueMap.Empty : ValueMap.Empty.With(FolioProps.Section, section) };

    private static ProjectInfo Info(Action<ProjectInfo>? _ = null, params (string Key, string Value)[] settings) =>
        new()
        {
            Id = EntityId.New(), Name = "Poste de relevage", Client = "Société Exemple", Job = "AF-2026-014",
            Settings = new ValueMap(settings.Select(s => new KeyValuePair<string, string>(s.Key, s.Value))),
        };

    private static EndFolioOptions Dossier(params EndFolioKind[] kinds) =>
        new() { Kinds = kinds.Append(EndFolioKind.Cover).Append(EndFolioKind.Summary).ToHashSet(), Renumber = true, Today = "2026-11-30" };

    // ---------- numéro affiché ----------

    [Fact]
    public void Default_label_is_the_plain_number_so_existing_projects_are_unchanged()
    {
        FolioNumbering.Of(Info()).Label(F(7)).Should().Be("7");
        FolioNumbering.Of(null).Label(F(12)).Should().Be("12");
    }

    [Fact]
    public void Label_combines_prefix_digits_and_index_and_a_free_label_wins()
    {
        var info = Info(null, (ProjectKeys.FolioNumPrefix, "E-"), (ProjectKeys.FolioNumDigits, "2"), (ProjectKeys.FolioNumAuto, "auto"));
        var n = FolioNumbering.Of(info);
        n.Should().Be(new FolioNumbering("E-", 2, true));
        n.Label(F(2)).Should().Be("E-02");
        (F(2) with { Properties = ValueMap.Empty.With(FolioProps.Index, "a") }).Pipe(f => n.Label(f)).Should().Be("E-02a");
        (F(2) with { Properties = ValueMap.Empty.With(FolioProps.Index, "a").With(FolioProps.Label, "Annexe 1") }).Pipe(f => n.Label(f)).Should().Be("Annexe 1");
    }

    [Theory]
    [InlineData("", "4", "", false)]
    [InlineData("", "5", "", true)]
    [InlineData("", "abc", "", true)]
    [InlineData("", "-1", "", true)]
    [InlineData("", "", "maybe", true)]
    [InlineData("A\tB", "", "", true)]
    [InlineData("0123456789ABCDEFG", "", "", true)]
    public void Numbering_settings_are_validated(string prefix, string digits, string mode, bool refused) =>
        (FolioNumbering.Check(prefix, digits, mode) != null).Should().Be(refused);

    [Fact]
    public void Hostile_numbering_settings_in_a_file_fall_back_to_defaults()
    {
        var info = Info(null, (ProjectKeys.FolioNumPrefix, "x\u0007y"), (ProjectKeys.FolioNumDigits, "99999999999"), (ProjectKeys.FolioNumAuto, "??"));
        FolioNumbering.Of(info).Should().Be(FolioNumbering.Default);
    }

    [Fact]
    public void Project_properties_refuse_a_bad_numbering_and_keep_a_good_one()
    {
        var info = Info();
        var bad = ProjectPropertiesRules.Plan(info, new ProjectProperties(info.Name, "", "", "IEC", "fr", ValueMap.Empty.With(ProjectKeys.FolioNumDigits, "9")));
        bad.IsRefused.Should().BeTrue();
        var good = ProjectPropertiesRules.Plan(info, new ProjectProperties(info.Name, "", "", "IEC", "fr",
            ValueMap.Empty.With(ProjectKeys.FolioNumPrefix, "F").With(ProjectKeys.FolioNumDigits, "3").With(ProjectKeys.FolioNumAuto, "auto")));
        good.IsRefused.Should().BeFalse();
        FolioNumbering.Of(good.After).Should().Be(new FolioNumbering("F", 3, true));
    }

    // ---------- sections ----------

    [Fact]
    public void Section_comes_from_the_property_then_the_generated_group_then_the_kind()
    {
        FolioSections.Of(F(1)).Should().Be(FolioSections.Schematic);
        FolioSections.Of(F(1, FolioKind.Terminal)).Should().Be(FolioSections.Terminal);
        FolioSections.Of(F(1, FolioKind.Layout)).Should().Be(FolioSections.Layout);
        FolioSections.Of(F(1, FolioKind.Cover)).Should().Be(FolioSections.Cover);
        FolioSections.Of(F(1, FolioKind.Plc)).Should().Be(FolioSections.Schematic);
        FolioSections.Of(F(1, section: "Puissance")).Should().Be("Puissance");
        FolioSections.Of(F(1, section: "  BOM ")).Should().Be(FolioSections.Bom, "casse ignorée pour une clé intégrée");
        FolioSections.Of(F(1, FolioKind.Bom) with { Properties = ValueMap.Empty.With(EndFolioMarks.GroupKey, "wires") }).Should().Be(FolioSections.Cable);
        FolioSections.Of(F(1, FolioKind.Terminal, section: "Commande") with { Properties = ValueMap.Empty.With(FolioProps.Section, "Commande").With(EndFolioMarks.GroupKey, "bom") })
            .Should().Be("Commande", "la propriété explicite prime sur le groupe");
    }

    [Fact]
    public void Free_sections_sit_among_the_schematics_in_order_of_first_appearance()
    {
        var folios = new List<Folio> { F(1, FolioKind.Layout), F(2, section: "Commande"), F(3, FolioKind.Bom), F(4, section: "Puissance"), F(5, section: "Commande"), F(6, FolioKind.Terminal) };
        FolioSections.Order(folios).Should().Equal("Commande", "Puissance", FolioSections.Terminal, FolioSections.Layout, FolioSections.Bom);
        FolioSections.Sorted(folios).Select(f => f.Number).Should().Equal(2, 5, 4, 6, 1, 3);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("Puissance", false)]
    [InlineData("a\nb", true)]
    public void Section_names_are_validated(string name, bool refused) => (FolioSections.Check(name) != null).Should().Be(refused);

    // ---------- page de garde et classement ----------

    [Fact]
    public void Cover_is_one_page_with_project_data_and_a_plain_title()
    {
        var info = Info(null, ("project.author", "A. Dupont"), ("project.address", "12 rue des Lilas, Lyon"), ("project.description", "Poste de relevage des eaux"))
            with { Revisions = new ValueList<DrawingRevision>(new[] { new DrawingRevision("B", "2026-11-01", "AD", "Mise à jour", ValueMap.Empty) }) };
        var entities = new List<Entity> { info, F(1) };

        var r = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource());
        var after = r.Plan.ApplyTo(entities).ToList();

        var cover = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "cover");
        cover.Kind.Should().Be(FolioKind.Cover);
        cover.Title.Should().Be("Page de garde");
        cover.Number.Should().Be(1, "la garde ouvre le dossier");
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == cover.Id).Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "Poste de relevage", "Société Exemple", "AF-2026-014", "A. Dupont", "12 rue des Lilas, Lyon", "2026-11-30", "B", "Poste de relevage des eaux" });
        texts.Should().Contain("CLIENT").And.Contain("AFFAIRE").And.Contain("AUTEUR");
    }

    [Fact]
    public void Cover_omits_empty_lines_and_never_reads_the_clock()
    {
        var entities = new List<Entity> { new ProjectInfo { Id = EntityId.New(), Name = "Seul" }, F(1) };
        var opt = Dossier() with { Today = "" };
        var after = EndFolioGenerator.Plan(entities, opt, new EmptySource()).Plan.ApplyTo(entities).ToList();
        var cover = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "cover");
        after.OfType<TextItem>().Where(t => t.FolioId == cover.Id).Select(t => t.Text).Should().Equal("Seul");
    }

    [Fact]
    public void Very_long_names_are_wrapped_and_cut_not_overflowed()
    {
        var entities = new List<Entity> { new ProjectInfo { Id = EntityId.New(), Name = string.Join(' ', Enumerable.Repeat("Installation", 40)), Client = new string('X', 200) }, F(1) };
        var after = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource()).Plan.ApplyTo(entities).ToList();
        var cover = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "cover");
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == cover.Id).ToList();
        texts.Where(t => t.Height == 12).Should().HaveCount(2, "au plus deux lignes de titre");
        texts.Max(t => t.Text.Length).Should().BeLessThan(130);
    }

    [Fact]
    public void Dossier_orders_every_folio_by_section_and_numbers_them_from_one()
    {
        var layout = F(2, FolioKind.Layout, name: "Armoire");
        var terminal = F(3, FolioKind.Terminal, name: "Borne dessinée");
        var s1 = F(4, name: "Puissance"); var s2 = F(5, name: "Commande");
        var entities = new List<Entity> { Info(), s1, layout, s2, terminal };

        var r = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource());
        var after = r.Plan.ApplyTo(entities).ToList();

        var ordered = after.OfType<Folio>().OrderBy(f => f.Number).ToList();
        ordered.Select(f => f.Number).Should().Equal(Enumerable.Range(1, ordered.Count));
        ordered.Select(f => FolioSections.Of(f)).Should().Equal(
            FolioSections.Cover, FolioSections.Summary, FolioSections.Schematic, FolioSections.Schematic, FolioSections.Terminal, FolioSections.Layout);
        ordered.Skip(2).Take(2).Select(f => f.Id).Should().Equal(new[] { s1.Id, s2.Id }, "l'ordre actuel des schémas est conservé (numéro d'origine)");
    }

    [Fact]
    public void Summary_lists_sections_and_displayed_numbers()
    {
        var info = Info(null, (ProjectKeys.FolioNumPrefix, "E"), (ProjectKeys.FolioNumDigits, "2"));
        var entities = new List<Entity> { info, F(1, name: "Puissance") with { Properties = ValueMap.Empty.With(FolioProps.Index, "a") } };
        var after = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource()).Plan.ApplyTo(entities).ToList();
        var summary = after.OfType<Folio>().Single(f => EndFolioMarks.GroupOf(f) == "summary");
        var texts = after.OfType<TextItem>().Where(t => t.FolioId == summary.Id).Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "E01", "E02", "E03a", "SECTION", "cover", "summary", "schematic" });
    }

    [Fact]
    public void Dossier_plan_is_a_fixed_point_so_updating_twice_writes_nothing()
    {
        var entities = new List<Entity> { Info(), F(1), F(2, FolioKind.Layout), F(3, FolioKind.Terminal) };
        var first = EndFolioGenerator.Plan(entities, Dossier(), new EmptySource());
        var after = first.Plan.ApplyTo(entities).ToList();
        var again = EndFolioGenerator.Plan(after, Dossier() with { Update = true }, new EmptySource());
        again.Plan.IsEmpty.Should().BeTrue();
        var applied = again.Plan.ApplyTo(after).OfType<Folio>().OrderBy(f => f.Number).Select(f => f.Id);
        applied.Should().Equal(after.OfType<Folio>().OrderBy(f => f.Number).Select(f => f.Id));
    }

    [Fact]
    public void Without_renumber_drawn_folios_keep_their_numbers()
    {
        var entities = new List<Entity> { Info(), F(1), F(5, FolioKind.Layout) };
        var r = EndFolioGenerator.Plan(entities, Dossier() with { Renumber = false }, new EmptySource());
        r.Plan.Updated.OfType<Folio>().Should().BeEmpty();
    }
}

internal static class PipeExtensions
{
    public static TResult Pipe<T, TResult>(this T value, Func<T, TResult> f) => f(value);
}
