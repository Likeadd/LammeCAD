using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Exchange.ExchangeKit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Exchange;

public class ImportPlannerTests
{
    private static (ImportSeverity, string)[] Sev(ImportPlan p, int line) =>
        p.Messages.Where(m => m.Line == line).Select(m => (m.Severity, m.Code)).ToArray();

    private static (int Line, string Column, ImportSeverity Sev, string Code)[] All(ImportPlan p) =>
        p.Messages.Select(m => (m.Line, m.Column, m.Severity, m.Code)).ToArray();

    // ------------------------------------------------------------------ G1

    private static (List<Entity> Es, Dictionary<string, Entity> By) LockedGolden()
    {
        var (es, by) = Golden();
        var k1 = (Component)by["K1"];
        var locked = k1 with { Attributes = ValueMap.Empty.With(TagEngine.LockedAttribute, "true") };
        es = es.Select(e => e.Id == k1.Id ? locked : e).ToList();
        by["K1"] = locked;
        return (es, by);
    }

    private static TabularTable G1(Dictionary<string, Entity> by) => Tab(
        new[] { "Identifiant", "Repere", "Article", "Description", "Localisation" },
        new[] { "", "K9", "", "Nouveau", "" },                                            // 2 création
        new[] { "", "Q1", "", "Disjoncteur départ", "" },                                 // 3 mise à jour
        new[] { "", "K2", "ct-09", "", "" },                                              // 4 inchangée
        new[] { "", "K3", "", "=HYPERLINK(\"http://x\")", "" },                           // 5 formule : texte
        new[] { "", "K5", "", "a", "" },                                                  // 6 doublon
        new[] { "", "K5", "", "b", "" },                                                  // 7 doublon
        new[] { by["K1"].Id.ToString(), "K1X", "", "", "" },                              // 8 verrouillé
        new[] { "", "M1", "", "", "+CAB1" });                                             // 9 symboles seuls

    [Fact]
    public void G1_exact_messages_actions_and_field_changes()
    {
        var (es, by) = LockedGolden();
        var plan = ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components), es, Cat(), Lib);

        All(plan).Should().Equal(new (int, string, ImportSeverity, string)[]
        {
            (5, "Description", ImportSeverity.Warning, "value.formula-like"),
            (6, "", ImportSeverity.Error, "row.key-duplicate"),
            (7, "", ImportSeverity.Error, "row.key-duplicate"),
            (8, "", ImportSeverity.Error, "row.locked"),
            (9, "", ImportSeverity.Info, "row.component-for-device"),
            (9, "Localisation", ImportSeverity.Warning, "value.formula-like"),
            (9, "Localisation", ImportSeverity.Info, "value.normalized"),
        });
        plan.Rows.Select(r => (r.Line, r.Action)).Should().Equal(
            (2, RowAction.Create), (3, RowAction.Update), (4, RowAction.Unchanged), (5, RowAction.Update),
            (6, RowAction.Rejected), (7, RowAction.Rejected), (8, RowAction.Rejected), (9, RowAction.Create));
        plan.Rows[0].Changes.Should().Equal(new FieldChange("tag", "", "K9"), new FieldChange("description", "", "Nouveau"));
        plan.Rows[1].Changes.Should().Equal(new FieldChange("description", "", "Disjoncteur départ"));
        plan.Rows[1].Subject.Should().Be(by["Q1"].Id);
        plan.Rows[2].Changes.Should().BeEmpty();
        plan.Rows[3].Changes.Should().Equal(new FieldChange("description", "", "=HYPERLINK(\"http://x\")"));
        plan.Rows[7].Changes.Should().Equal(new FieldChange("tag", "", "M1"), new FieldChange("location", "", "CAB1"));
        plan.Rows.Select(r => r.Key).Should().Equal("K9", "Q1", "K2", "K3", "K5", "K5", "K1X", "M1");
        plan.Summary.Should().Be(new ImportSummary(2, 2, 1, 0, 3, 3, 2, 2, 0));
    }

    [Fact]
    public void G1_all_or_nothing_cannot_apply_but_skip_invalid_rows_applies_the_valid_ones_in_one_plan()
    {
        var (es, by) = LockedGolden();
        ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components), es, Cat(), Lib).CanApply.Should().BeFalse();

        var plan = ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components, p: ImportPolicy.SkipInvalidRows), es, Cat(), Lib);
        plan.CanApply.Should().BeTrue();
        plan.Added.OfType<Component>().Select(c => c.Tag).Should().BeEquivalentTo("K9", "M1");
        plan.Updated.Select(u => ((Component)u.After).Tag).Should().BeEquivalentTo("Q1", "K3");
        var after = Apply(es, plan);
        after.OfType<Component>().Single(c => c.Tag == "K3").Attributes["description"].Should().Be("=HYPERLINK(\"http://x\")");
        after.OfType<Component>().Single(c => c.Tag == "M1").Attributes["location"].Should().Be("CAB1");
        after.OfType<Component>().Single(c => c.Tag == "K1").Should().Be(by["K1"], "la ligne verrouillée n'écrit rien");
        plan.Stale(es).Should().BeEmpty();
        plan.Stale(after).Should().NotBeEmpty("les créations existent déjà");
    }

    [Fact]
    public void Plan_is_pure_and_deterministic_for_a_fixed_seed()
    {
        var (es, by) = LockedGolden();
        var a = ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components), es, Cat(), Lib);
        var b = ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components), es, Cat(), Lib);
        a.Should().Be(b);
        a.Added.Select(e => e.Id).Should().Equal(b.Added.Select(e => e.Id));
        var c = ImportPlanner.Plan(G1(by), Opt(ExchangeKind.Components) with { Seed = Guid.NewGuid() }, es, Cat(), Lib);
        c.Added.Select(e => e.Id).Should().NotEqual(a.Added.Select(e => e.Id), "l'Id dérivé dépend de la graine");
    }

    // ------------------------------------------------------------------ règles de clé

    [Fact]
    public void Header_only_file_gives_an_empty_plan_with_an_info_message()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Rows.Should().BeEmpty();
        p.CanApply.Should().BeFalse();
        p.Messages.Should().ContainSingle().Which.Severity.Should().Be(ImportSeverity.Info);
    }

    [Fact]
    public void Blank_lines_are_ignored_and_counted_and_every_data_line_gives_one_row()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" }, new[] { "", "" }, new[] { " ", "" }, new[] { "K2", "e" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Rows.Should().HaveCount(2);
        p.BlankLines.Should().Be(2);
        p.Summary.BlankLines.Should().Be(2);
    }

    [Fact]
    public void Header_errors_block_everything_and_every_row_is_rejected()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Description" }, new[] { "x" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Should().ContainSingle().Which.Code.Should().Be("header.missing-required");
        p.Rows.Single().Action.Should().Be(RowAction.Rejected);
        ImportPlanner.Plan(Tab(new[] { "Description" }, new[] { "x" }), Opt(ExchangeKind.Components, p: ImportPolicy.SkipInvalidRows), es, null, Lib).CanApply.Should().BeFalse("une erreur d'en-tête bloque toujours");
    }

    [Fact]
    public void Unknown_id_or_id_of_another_kind_is_row_id_unknown_and_unreadable_id_too()
    {
        var (es, by) = Golden();
        var t = Tab(new[] { "Identifiant", "Repère" }, new[] { Guid.NewGuid().ToString("N"), "K1" }, new[] { by["X1"].Id.ToString(), "K1" }, new[] { "pas-un-guid", "K1" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Select(m => m.Code).Should().Equal("row.id-unknown", "row.id-unknown", "row.id-unknown");
        p.Rows.Should().OnlyContain(r => r.Action == RowAction.Rejected);
    }

    [Fact]
    public void Missing_key_and_ambiguous_key_are_errors()
    {
        var (es, _) = Golden();
        es.Add(new Component { Id = EntityId.New(), Tag = "K2" });
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Description" }, new[] { "", "x" }, new[] { "K2", "x" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Select(m => m.Code).Should().Equal("row.key-missing", "row.key-ambiguous");
    }

    [Fact]
    public void Renaming_by_id_onto_an_existing_tag_is_a_warning_without_merging()
    {
        var (es, by) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Identifiant", "Repère" }, new[] { by["K1"].Id.ToString(), "K2" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(m => m.Severity == ImportSeverity.Warning && m.Code == "row.bulk-warning");
        p.Rows.Single().Action.Should().Be(RowAction.Update);
        p.Rows.Single().Changes.Should().Equal(new FieldChange("tag", "K1", "K2"));
        p.CanApply.Should().BeTrue();
    }

    [Fact]
    public void Same_tag_requested_for_two_objects_by_id_is_ambiguous()
    {
        var (es, by) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Identifiant", "Repère" }, new[] { by["K1"].Id.ToString(), "K8" }, new[] { by["K2"].Id.ToString(), "K8" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Select(m => m.Code).Should().Equal("row.tag-ambiguous", "row.tag-ambiguous");
    }

    [Fact]
    public void Id_key_conflict_for_terminals_when_the_strip_designates_another_terminal()
    {
        var (es, by) = Golden();
        var x2 = new TerminalStrip { Id = EntityId.New(), Tag = "X2" };
        es.Add(x2);
        es.Add(new Terminal { Id = EntityId.New(), StripId = x2.Id, Number = "5" });
        // l'Id désigne X1:1 mais la clé « X2:5 » désigne une autre borne
        var p = ImportPlanner.Plan(Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { by["X1:1"].Id.ToString(), "X2", "5" }), Opt(ExchangeKind.Terminals), es, null, Lib);
        p.Messages.Single().Code.Should().Be("row.id-key-conflict");
        // cohérent : accepté
        var ok = ImportPlanner.Plan(Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { by["X1:1"].Id.ToString(), "X1", "1" }), Opt(ExchangeKind.Terminals), es, null, Lib);
        ok.Messages.Should().BeEmpty();
        ok.Rows.Single().Action.Should().Be(RowAction.Unchanged);
        // changer de bornier sans collision : immuable
        var imm = ImportPlanner.Plan(Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { by["X1:1"].Id.ToString(), "X2", "9" }), Opt(ExchangeKind.Terminals), es, null, Lib);
        imm.Messages.Single().Code.Should().Be("value.immutable");
    }

    [Fact]
    public void Component_function_code_cannot_be_changed_by_import()
    {
        var (es, by) = Golden();
        var c = ((Component)by["K1"]) with { FunctionCode = "KM" };
        es = es.Select(e => e.Id == c.Id ? c : e).ToList();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Code fonction" }, new[] { "K1", "XX" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Single().Should().Match<ImportMessage>(m => m.Code == "value.immutable" && m.Severity == ImportSeverity.Warning);
        p.Rows.Single().Action.Should().Be(RowAction.Unchanged);
    }

    [Fact]
    public void Modes_skip_existing_or_new_rows_and_never_delete()
    {
        var (es, _) = Golden();
        var t = Tab(new[] { "Repère", "Description" }, new[] { "K1", "d" }, new[] { "K42", "d" });
        var co = ImportPlanner.Plan(t, Opt(ExchangeKind.Components, ImportMode.CreateOnly), es, null, Lib);
        co.Rows.Select(r => r.Action).Should().Equal(RowAction.Skipped, RowAction.Create);
        co.Messages.Should().ContainSingle().Which.Code.Should().Be("row.mode-skip");
        co.Updated.Should().BeEmpty();
        var uo = ImportPlanner.Plan(t, Opt(ExchangeKind.Components, ImportMode.UpdateOnly), es, null, Lib);
        uo.Rows.Select(r => r.Action).Should().Equal(RowAction.Update, RowAction.Skipped);
        uo.Added.Should().BeEmpty();
        Apply(es, uo).Should().HaveCount(es.Count);
    }

    [Fact]
    public void An_empty_cell_never_clears_a_field()
    {
        var (es, by) = Golden();
        var c = ((Component)by["K1"]) with { Attributes = ValueMap.Empty.With("description", "garde").With("Puissance", "5") };
        es = es.Select(e => e.Id == c.Id ? c : e).ToList();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Description", "Attribut:Puissance", "Article" }, new[] { "K1", "", "", "" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Rows.Single().Action.Should().Be(RowAction.Unchanged);
        p.CanApply.Should().BeFalse();
    }

    [Fact]
    public void Attributes_are_created_and_updated_with_attribute_columns()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Attribut:Puissance" }, new[] { "K1", "5,5" }, new[] { "K77", "2" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Rows[0].Changes.Should().Equal(new FieldChange("attr.Puissance", "", "5,5"));
        var after = Apply(es, p);
        after.OfType<Component>().Single(c => c.Tag == "K1").Attributes["Puissance"].Should().Be("5,5");
        after.OfType<Component>().Single(c => c.Tag == "K77").Attributes["Puissance"].Should().Be("2");
    }

    [Fact]
    public void Article_references_are_validated_and_unknown_articles_warn()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère", "Article" }, new[] { "K1", "0*X" }, new[] { "K2", "INCONNU-1" }), Opt(ExchangeKind.Components), es, Cat(), Lib);
        p.Messages.Select(m => (m.Line, m.Code)).Should().Contain(new[] { (2, "value.article-ref"), (3, "row.bulk-warning") });
    }

    [Fact]
    public void Plan_rejects_null_or_duplicate_entities_and_missing_catalog_for_articles()
    {
        var (es, _) = Golden();
        FluentActions.Invoking(() => ImportPlanner.Plan(Tab(new[] { "Repère" }), Opt(ExchangeKind.Components), es.Append(es[0]), null, Lib)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ImportPlanner.Plan(Tab(new[] { "Référence" }), Opt(ExchangeKind.Articles), es, null, Lib)).Should().Throw<ArgumentException>();
    }

    // ------------------------------------------------------------------ G2 (partie Domain) : bornes et câbles

    [Fact]
    public void G2_unknown_strip_is_parent_missing_then_created_once_with_the_option()
    {
        var (es, _) = Golden();
        var t = Tab(new[] { "Bornier", "Numéro", "Type" }, new[] { "X9", "1", "fusible" }, new[] { "X9", "2", "" }, new[] { "X1", "3", "" });
        var strict = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals), es, null, Lib);
        strict.Messages.Select(m => (m.Line, m.Code)).Should().Equal((2, "row.parent-missing"), (3, "row.parent-missing"));
        strict.CanApply.Should().BeFalse();

        var plan = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals, strips: true), es, null, Lib);
        plan.Added.OfType<TerminalStrip>().Should().ContainSingle().Which.Tag.Should().Be("X9");
        plan.Added.OfType<Terminal>().Should().HaveCount(3);
        plan.Messages.Select(m => m.Code).Should().Equal("row.parent-created", "row.parent-created");
        plan.Messages.Should().OnlyContain(m => m.Severity == ImportSeverity.Info);
        var after = Apply(es, plan);
        var x9 = after.OfType<TerminalStrip>().Single(s => s.Tag == "X9");
        after.OfType<Terminal>().Where(x => x.StripId == x9.Id).Select(x => (x.Number, x.Kind)).Should().BeEquivalentTo(new[] { ("1", TerminalKind.Fuse), ("2", TerminalKind.Feedthrough) });
        after.OfType<Terminal>().Where(x => x.StripId == x9.Id).OrderBy(x => x.Number).Select(x => x.Order).Should().Equal(0, 1);
        after.OfType<Terminal>().Single(x => x.Number == "3").Order.Should().Be(1, "à la suite des bornes existantes");
    }

    [Fact]
    public void Terminal_numbers_can_be_swapped_inside_one_file_and_duplicates_are_refused()
    {
        var (es, by) = Golden();
        var swap = Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { by["X1:1"].Id.ToString(), "X1", "2" }, new[] { by["X1:2"].Id.ToString(), "X1", "1" });
        var p = ImportPlanner.Plan(swap, Opt(ExchangeKind.Terminals), es, null, Lib);
        p.Messages.Should().BeEmpty();
        p.Updated.Should().HaveCount(2);
        var dup = Tab(new[] { "Identifiant", "Bornier", "Numéro" }, new[] { by["X1:1"].Id.ToString(), "X1", "2" });
        var d = ImportPlanner.Plan(dup, Opt(ExchangeKind.Terminals), es, null, Lib);
        d.Messages.Should().ContainSingle().Which.Code.Should().Be("row.invalid-entity");
        d.CanApply.Should().BeFalse();
    }

    [Fact]
    public void Terminal_levels_bridges_reserved_and_order_on_create_and_immutable_on_update()
    {
        var (es, _) = Golden();
        var t = Tab(new[] { "Bornier", "Numéro", "Niveaux", "Pont", "Réserve", "Ordre" }, new[] { "X1", "7", "A;B", "P1;P1", "oui", "5" }, new[] { "X1", "1", "A;B", "", "", "" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Terminals), es, null, Lib);
        var created = p.Added.OfType<Terminal>().Single();
        created.Levels.Select(l => (l.Name, l.Bridge)).Should().Equal(("A", "P1"), ("B", "P1"));
        created.Reserved.Should().BeTrue();
        created.Order.Should().Be(5);
        p.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(m => m.Code == "value.immutable" && m.Severity == ImportSeverity.Warning && m.Line == 3);
    }

    private static (List<Entity> Es, Cable C5, Cable C3) CablesDoc()
    {
        var (es, by) = Golden();
        var wire = (Wire)by["wire"];
        var c5 = new Cable { Id = EntityId.New(), Tag = "C5", CoreCount = 5, CrossSection = 1.5 };
        var c3 = new Cable { Id = EntityId.New(), Tag = "C3", CoreCount = 3, CrossSection = 1.5 };
        es.Add(c5); es.Add(c3);
        for (int i = 1; i <= 5; i++) es.Add(new CableCore { Id = EntityId.New(), CableId = c5.Id, Index = i, Color = "BK", Wire = i == 4 ? wire.Id : null });
        for (int i = 1; i <= 3; i++) es.Add(new CableCore { Id = EntityId.New(), CableId = c3.Id, Index = i, Color = "BK" });
        return (es, c5, c3);
    }

    [Fact]
    public void G2_core_count_decrease_refused_when_a_removed_core_is_assigned_increase_adds_default_colors()
    {
        var (es, c5, c3) = CablesDoc();
        var t = Tab(new[] { "Repère", "Âmes" }, new[] { "C5", "3" }, new[] { "C3", "5" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es, null, Lib);
        p.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(m => m.Code == "row.cores-in-use" && m.Line == 2 && m.Severity == ImportSeverity.Error);
        var ok = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables, p: ImportPolicy.SkipInvalidRows), es, null, Lib);
        ok.CanApply.Should().BeTrue();
        ok.Added.OfType<CableCore>().Select(k => (k.Index, k.Color)).Should().BeEquivalentTo(new[] { (4, "GY"), (5, "BK") });
        ok.Updated.Should().ContainSingle().Which.After.Should().Be(c3 with { CoreCount = 5 });
        var after = Apply(es, ok);
        after.OfType<CableCore>().Count(k => k.CableId == c3.Id).Should().Be(5);

        // diminution sans âme affectée : les âmes de plus grand indice disparaissent
        var dec = ImportPlanner.Plan(Tab(new[] { "Repère", "Âmes" }, new[] { "C3", "2" }), Opt(ExchangeKind.Cables), es, null, Lib);
        dec.Removed.OfType<CableCore>().Select(k => k.Index).Should().Equal(3);
        Apply(es, dec).OfType<CableCore>().Count(k => k.CableId == c3.Id).Should().Be(2);
    }

    [Fact]
    public void G2_section_is_rounded_with_a_warning_length_with_a_space_is_refused_and_links_are_checked()
    {
        var (es, c5, _) = CablesDoc();
        es.Add(new TerminalStrip { Id = EntityId.New(), Tag = "X7" });
        es.Add(new TerminalStrip { Id = EntityId.New(), Tag = "X7" });
        var t = Tab(new[] { "Repère", "Section", "Longueur", "Origine", "Destination" },
            new[] { "C3", "1,23456", "", "", "" },
            new[] { "C5", "", "1 200", "", "" },
            new[] { "NEW1", "", "", "X7", "" },
            new[] { "NEW2", "", "", "ZZZ", "X1" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es, null, Lib);
        All(p).Should().Equal(new (int, string, ImportSeverity, string)[]
        {
            (2, "Section", ImportSeverity.Warning, "value.rounded"),
            (3, "Longueur", ImportSeverity.Error, "value.number"),
            (4, "Origine", ImportSeverity.Error, "row.link-ambiguous"),
            (5, "Origine", ImportSeverity.Error, "row.link-unknown"),
        });
        p.Rows[0].Changes.Should().Equal(new FieldChange("section", "1.5", "1.235"));
        p.Rows[0].Action.Should().Be(RowAction.Update);
        p.CanApply.Should().BeFalse();
    }

    [Fact]
    public void Cable_creation_follows_the_p5_rules_for_colors_and_protective_core()
    {
        var (es, by) = Golden();
        var t = Tab(new[] { "Repère", "Âmes", "Couleurs", "Section", "Type", "Origine", "Destination", "Conducteur de protection" },
            new[] { "N1", "4", "", "2,5", "H07", "X1", "K1", "oui" },
            new[] { "N2", "", "BN BU", "", "", "", "", "" },
            new[] { "N3", "3", "BN", "", "", "", "", "" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Cables), es, null, Lib);
        p.Messages.Should().ContainSingle().Which.Should().Match<ImportMessage>(m => m.Line == 4 && m.Code == "value.range");
        var cables = p.Added.OfType<Cable>().OrderBy(c => c.Tag).ToList();
        cables.Select(c => (c.Tag, c.CoreCount, c.HasProtectiveCore, c.CrossSection)).Should().Equal(("N1", 4, true, 2.5), ("N2", 2, false, 1.5));
        cables[0].From.Should().Be(by["X1"].Id);
        cables[0].To.Should().Be(by["K1"].Id);
        p.Added.OfType<CableCore>().Where(k => k.CableId == cables[0].Id).OrderBy(k => k.Index).Select(k => k.Color).Should().Equal("GNYE", "BN", "BK", "GY");
        p.Added.OfType<CableCore>().Where(k => k.CableId == cables[1].Id).OrderBy(k => k.Index).Select(k => k.Color).Should().Equal("BN", "BU");
    }

    [Fact]
    public void Edge_cases_zero_cores_and_ordre_forms()
    {
        var (es, by) = Golden();
        ImportPlanner.Plan(Tab(new[] { "Repère", "Âmes" }, new[] { "W1", "0" }), Opt(ExchangeKind.Cables), es, null, Lib).Messages.Single().Code.Should().Be("value.range");
        var o = ImportPlanner.Plan(Tab(new[] { "Bornier", "Numéro", "Ordre" }, new[] { "X1", "1", "1.0" }, new[] { "X1", "2", "1,5" }), Opt(ExchangeKind.Terminals), es, null, Lib);
        o.Messages.Single().Should().Match<ImportMessage>(m => m.Line == 3 && m.Code == "value.number");
        o.Rows[0].Changes.Should().Equal(new FieldChange("order", "0", "1"));
    }

    // ------------------------------------------------------------------ articles

    [Fact]
    public void Articles_create_update_keep_hidden_fields_refuse_currency_and_partial_sizes()
    {
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "A-1", Designation = "Un", Price = 0.0345m, Characteristics = ValueMap.Empty.With("tension", "24"), LayoutKey = "lk" },
        }, null, "EUR");
        var t = Tab(new[] { "Référence", "Désignation", "Prix", "Devise", "Largeur", "Hauteur", "Profondeur", "Unité", "Obsolète" },
            new[] { "a-1", "Un modifié", "0,0345", "EUR", "", "", "", "", "" },                       // 2 : maj désignation, prix identique
            new[] { "B-2", "Deux", "1,5", "", "10", "20", "30", "mètre", "x" },                         // 3 : création
            new[] { "C-3", "Trois", "", "USD", "", "", "", "", "" },                                     // 4 : devise
            new[] { "D-4", "Quatre", "", "", "10", "", "", "", "" },                                     // 5 : taille partielle
            new[] { "E-5", "Cinq", "1,1234567", "", "", "", "", "", "" });                               // 6 : argent
        var p = ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles), cat);
        All(p).Should().Equal(new (int, string, ImportSeverity, string)[]
        {
            (4, "Devise", ImportSeverity.Error, "value.currency"),
            (5, "Largeur", ImportSeverity.Error, "value.size-partial"),
            (6, "Prix", ImportSeverity.Error, "value.number"),
        });
        p.Rows.Select(r => r.Action).Should().Equal(RowAction.Update, RowAction.Create, RowAction.Rejected, RowAction.Rejected, RowAction.Rejected);
        p.Rows[0].Changes.Should().Equal(new FieldChange("designation", "Un", "Un modifié"));
        p.ArticleUpserts.Should().HaveCount(2);
        p.ArticleBefore[0].Should().Be(cat.Find("A-1"));
        p.ArticleBefore[1].Should().BeNull();
        p.ArticleUpserts[0].Characteristics["tension"].Should().Be("24");
        p.ArticleUpserts[0].LayoutKey.Should().Be("lk");
        p.ArticleUpserts[0].Price.Should().Be(0.0345m);
        p.ArticleUpserts[1].Should().Match<Article>(a => a.Unit == ArticleUnit.Meter && a.Obsolete && a.Size == new Dimensions(10, 20, 30) && a.Price == 1.5m);
        p.CanApply.Should().BeFalse();
        ImportPlanner.PlanArticles(t, Opt(ExchangeKind.Articles, p: ImportPolicy.SkipInvalidRows), cat).CanApply.Should().BeTrue();
    }

    [Fact]
    public void Articles_catalog_without_currency_refuses_a_filled_currency_column_and_duplicates_are_refused()
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "A-1" } });
        var p = ImportPlanner.PlanArticles(Tab(new[] { "Référence", "Devise" }, new[] { "A-1", "EUR" }, new[] { "X", "" }, new[] { "x", "" }), Opt(ExchangeKind.Articles), cat);
        p.Messages.Select(m => m.Code).Should().BeEquivalentTo("value.currency", "row.key-duplicate", "row.key-duplicate");
        ImportPlanner.PlanArticles(Tab(new[] { "Référence", "Remplacement" }, new[] { "R-1", "r-1" }), Opt(ExchangeKind.Articles), cat)
            .Messages.Single().Code.Should().Be("row.invalid-entity", "un article ne peut pas se remplacer lui-même");
        ImportPlanner.PlanArticles(Tab(new[] { "Référence", "Fiche technique" }, new[] { "R-2", "ftp://x" }), Opt(ExchangeKind.Articles), cat)
            .Messages.Single().Code.Should().Be("value.url");
    }

    // ------------------------------------------------------------------ invariants

    [Fact]
    public void Invariant3_round_trip_of_every_export_gives_zero_changes_and_all_rows_unchanged()
    {
        var (es, by) = Golden();
        es.Add(new Cable { Id = EntityId.New(), Tag = "W2", CoreCount = 2, From = by["X1"].Id, To = by["K1"].Id, Attributes = ValueMap.Empty.With("Couleur", "gris") });
        es = es.Select(e => e is Component { Tag: "K2" } c ? c with { Attributes = ValueMap.Empty.With("Puissance", "5").With("description", "relais").With("location", "+CAB2") } : e).ToList();
        foreach (var k in new[] { ExchangeKind.Components, ExchangeKind.Terminals, ExchangeKind.Cables })
        {
            var table = FromTable(ExchangeTables.Build(k, es, Cat(), Lib));
            table.Rows.Should().NotBeEmpty();
            var plan = ImportPlanner.Plan(table, Opt(k), es, Cat(), Lib);
            plan.Messages.Where(m => m.Severity == ImportSeverity.Error).Should().BeEmpty($"{k}");
            plan.Rows.Should().OnlyContain(r => r.Action == RowAction.Unchanged, $"{k}");
            (plan.Added.Count + plan.Updated.Count + plan.Removed.Count).Should().Be(0);
        }
        var art = ImportPlanner.PlanArticles(FromTable(ExchangeTables.Build(ExchangeKind.Articles, es, Cat(), Lib)), Opt(ExchangeKind.Articles), Cat());
        art.Rows.Should().NotBeEmpty().And.OnlyContain(r => r.Action == RowAction.Unchanged);
        art.ArticleUpserts.Should().BeEmpty();
    }

    [Fact]
    public void Invariant3_idempotence_after_a_first_import()
    {
        var (es, _) = LockedGolden();
        var plan = ImportPlanner.Plan(G1(Golden().By), Opt(ExchangeKind.Components, p: ImportPolicy.SkipInvalidRows), es, Cat(), Lib);
        var after = Apply(es, plan);
        var again = ImportPlanner.Plan(Tab(new[] { "Repere", "Description" }, new[] { "K9", "Nouveau" }, new[] { "Q1", "Disjoncteur départ" }), Opt(ExchangeKind.Components), after, Cat(), Lib);
        again.Rows.Should().OnlyContain(r => r.Action == RowAction.Unchanged);
        var exported = FromTable(ExchangeTables.Build(ExchangeKind.Components, after, Cat(), Lib));
        ImportPlanner.Plan(exported, Opt(ExchangeKind.Components), after, Cat(), Lib).Rows.Should().OnlyContain(r => r.Action == RowAction.Unchanged);
    }

    [Fact]
    public void Invariant3_modified_cell_in_an_exported_file_gives_exactly_one_field_change()
    {
        var (es, _) = Golden();
        var t = ExchangeTables.Build(ExchangeKind.Terminals, es, Cat(), Lib);
        var rows = ToRows(t);
        int col = t.Columns.ToList().FindIndex(c => c.Field == "kind");
        rows[1][col] = "fusible";
        var plan = ImportPlanner.Plan(Tab(t.Columns.Select(c => c.Header).ToArray(), rows), Opt(ExchangeKind.Terminals), es, Cat(), Lib);
        plan.Rows.SelectMany(r => r.Changes).Should().Equal(new FieldChange("kind", "traversante", "fusible"));
        plan.Updated.Should().ContainSingle();
    }

    [Fact]
    public void Invariant5_row_order_does_not_change_the_plan()
    {
        var (es, by) = Golden();
        var rows = new List<string[]>
        {
            new[] { "", "N1", "a" }, new[] { "", "N2", "b" }, new[] { "", "K1", "c" }, new[] { "", "K2", "d" }, new[] { "", "N1", "dup" },
            new[] { by["K3"].Id.ToString(), "K3", "e" }, new[] { "", "M1", "" }, new[] { "", "Q1", "z" }, new[] { "", "", "bad" },
        };
        ImportPlan Plan(IEnumerable<string[]> r) => ImportPlanner.Plan(Tab(new[] { "Identifiant", "Repère", "Description" }, r.ToArray()), Opt(ExchangeKind.Components, p: ImportPolicy.SkipInvalidRows), es, Cat(), Lib);
        var reference = Plan(rows);
        var rnd = new Random(42);
        for (int i = 0; i < 20; i++)
        {
            var shuffled = Plan(rows.OrderBy(_ => rnd.Next()));
            shuffled.Added.Should().Equal(reference.Added);
            shuffled.Updated.Should().Equal(reference.Updated);
            shuffled.Messages.Select(m => (m.Column, m.Severity, m.Code)).OrderBy(x => x.ToString()).Should().Equal(reference.Messages.Select(m => (m.Column, m.Severity, m.Code)).OrderBy(x => x.ToString()));
            shuffled.Rows.Select(r => (r.Action, r.Key)).OrderBy(x => x.ToString()).Should().Equal(reference.Rows.Select(r => (r.Action, r.Key)).OrderBy(x => x.ToString()));
        }
    }

    [Fact]
    public void Invariant6_all_or_nothing_with_one_error_cannot_apply_but_the_plan_still_lists_everything()
    {
        var (es, _) = Golden();
        var t = Tab(new[] { "Repère", "Description" }, new[] { "K1", "ok" }, new[] { "K2", "a\tb" });
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Components), es, null, Lib);
        p.CanApply.Should().BeFalse();
        p.Rows.Select(r => r.Action).Should().Equal(RowAction.Update, RowAction.Rejected);
        ImportPlanner.Plan(t, Opt(ExchangeKind.Components, p: ImportPolicy.SkipInvalidRows), es, null, Lib).CanApply.Should().BeTrue();
    }

    [Fact]
    public void Read_messages_are_copied_and_formula_lines_become_rejected_rows()
    {
        var (es, _) = Golden();
        var read = ValueList.Of(new ImportMessage(3, "B", ImportSeverity.Error, "file.formula", "cellule B3 : formule refusée"));
        var t = new TabularTable(ValueList.Of("Repère", "Description"), ValueList.Of(new TabularLine(2, ValueList.Of("K1", "x"))), new TabularSource("f.xlsx", "xlsx", "", null, "S", read));
        var p = ImportPlanner.Plan(t, Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Should().ContainSingle().Which.Code.Should().Be("file.formula");
        p.Rows.Select(r => (r.Line, r.Action)).Should().Equal((2, RowAction.Update), (3, RowAction.Rejected));
        p.CanApply.Should().BeFalse();
    }

    [Fact]
    public void Control_and_bidi_characters_in_a_tag_are_refused_with_no_write()
    {
        var (es, _) = Golden();
        var p = ImportPlanner.Plan(Tab(new[] { "Repère" }, new[] { "K‮1" }), Opt(ExchangeKind.Components), es, null, Lib);
        p.Messages.Single().Code.Should().Be("value.control-char");
        p.Added.Should().BeEmpty();
    }

    [Fact]
    public void Generated_content_is_never_an_import_target()
    {
        var (es, by) = Golden();
        var gen = (SymbolInstance)by["K1.coil"] with { Layer = "gen.test" };
        es = es.Select(e => e.Id == gen.Id ? gen : e).ToList();
        var model = ExchangeTables.Equipment(es, Lib);
        model.Should().NotBeEmpty();
    }
}
