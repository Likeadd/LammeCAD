using System.Text;
using System.Text.Json.Nodes;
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
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Projet vierge, bibliothèque IEC complète, services réels (spec 20).</summary>
internal sealed class MacroEnv
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("P");
    public InMemorySymbolCatalog Catalog => Iec.Value;
    public EntityId Folio { get; }
    public TaggingService Tagging { get; }
    public ClipboardService Clip { get; }
    public MacroService Svc { get; }

    public MacroEnv()
    {
        Folio = Doc.Folios.First().Id;
        Tagging = new TaggingService(Doc, Catalog);
        Clip = new ClipboardService(Doc, Catalog, Tagging, new MemClipboard());
        Svc = new MacroService(Doc, Catalog, Clip, Tagging);
    }

    public List<Entity> Snapshot() => Doc.Entities.OrderBy(e => e.Id.Value).ToList();

    public PotentialResult Potentials() => new PotentialEngine(Catalog).Compute(Doc.All<FolioEntity>());

    /// <summary>Potentiels décrits par la géométrie (clé de symbole + position + broche ; fil = points), indépendants des identifiants.</summary>
    public HashSet<string> GeometricPartition()
    {
        string Key(NodeRef n) => Doc.Get(n.Entity) switch
        {
            SymbolInstance s => FormattableString.Invariant($"{s.SymbolKey}@{s.Position.X},{s.Position.Y}:{n.Pin}"),
            Wire w => "W@" + string.Join(";", w.Points.Select(p => FormattableString.Invariant($"{p.X},{p.Y}"))),
            var e => e?.GetType().Name ?? "?",
        };
        return Potentials().Potentials.Select(p => string.Join("|", p.Members.Select(Key).Order(StringComparer.Ordinal))).ToHashSet();
    }

    public List<string> ComponentTags() => Doc.All<Component>().Select(c => c.Tag).Order(StringComparer.Ordinal).ToList();
}

/// <summary>Spec 20 § 4-5 : création depuis la sélection, insertion en une transaction, repérage, borniers, câbles, variables, macros de départ.</summary>
public class MacroServiceTests
{
    private static Macro Direct => StarterMacros.Find(StarterMacros.DirectStarter)!;

    [Fact]
    public void Starter_macros_are_valid_files_using_only_existing_iec_symbols()
    {
        var t = new MacroEnv();
        StarterMacros.All.Select(m => m.Header.Name).Should().Equal(StarterMacros.DirectStarter, StarterMacros.DriveStarter, StarterMacros.StartStop,
            StarterMacros.EmergencyStop, StarterMacros.PilotLight, StarterMacros.Supply24V, StarterMacros.ReversingStarter, StarterMacros.StarDeltaStarter,
            StarterMacros.SoftStarter, StarterMacros.PumpStation, StarterMacros.ImpulseLighting, StarterMacros.SafetyRelay);
        StarterMacros.SymbolKeys.Where(k => t.Catalog.Find(k) == null).Should().BeEmpty();
        foreach (var m in StarterMacros.All)
        {
            MacroRules.ValidateHeader(m.Header).Should().BeNull(m.Header.Name);
            m.Header.Description.Should().Contain("À VALIDER");
            var r = MacroCodec.TryDecode(MacroCodec.Encode(m));
            r.IsOk.Should().BeTrue(r.Error);
            r.Value!.Logic.Should().Be(m.Logic);
            m.Fragment.Items.OfType<Wire>().Should().OnlyContain(w => Wire.IsOrthogonal(w.Points));
        }
    }

    [Theory]
    [InlineData(StarterMacros.DirectStarter)]
    [InlineData(StarterMacros.DriveStarter)]
    [InlineData(StarterMacros.StartStop)]
    [InlineData(StarterMacros.EmergencyStop)]
    [InlineData(StarterMacros.PilotLight)]
    [InlineData(StarterMacros.Supply24V)]
    [InlineData(StarterMacros.ReversingStarter)]
    [InlineData(StarterMacros.StarDeltaStarter)]
    [InlineData(StarterMacros.SoftStarter)]
    [InlineData(StarterMacros.PumpStation)]
    [InlineData(StarterMacros.ImpulseLighting)]
    [InlineData(StarterMacros.SafetyRelay)]
    public void Each_starter_macro_inserts_fully_wired_in_one_undo_step(string name)
    {
        var t = new MacroEnv();
        var before = t.Snapshot();
        var r = t.Svc.Insert(StarterMacros.Find(name)!, t.Folio, new Vector2(100, 50), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Should().HaveCount(1);
        t.Potentials().Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty("chaque broche de la macro est câblée");
        TagEngine.Plan(t.Doc.Entities, t.Catalog).Issues.Where(i => i.Kind == TagIssueKind.DuplicateTag).Should().BeEmpty();
        t.Doc.All<TextItem>().Should().NotContain(x => x.Text.Contains("{{", StringComparison.Ordinal), "variables remplacées par leurs défauts");
        t.Doc.Undo();
        t.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Direct_starter_gets_the_next_free_tags_and_coil_and_contacts_share_the_same_tag()
    {
        var t = new MacroEnv();
        var r = t.Svc.Insert(Direct, t.Folio, new Vector2(100, 50), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        t.ComponentTags().Should().Equal("KM1", "M1", "Q1", "S1", "S2");
        var km = t.Doc.All<Component>().Single(c => c.Tag == "KM1");
        var members = t.Doc.All<SymbolInstance>().Where(s => s.ComponentId == km.Id).ToList();
        members.Select(s => s.SymbolKey).Should().BeEquivalentTo(new[] { "iec.contact.power3p", "iec.contact.no", "iec.coil.contactor" });
        members.Should().OnlyContain(s => s.Tag == "KM1");
        km.FunctionCode.Should().Be("KM", "lettres de la macro conservées (M3)");
        km.ArticleRef.Should().Be("DEMO-CT-3P-09-24DC", "référence d'article conservée (défaut de variable)");
        r.Renamed.Should().Contain(("-KM?", "KM1"));

        var strip = t.Doc.All<TerminalStrip>().Single();
        strip.Tag.Should().Be("X1", "règles du projet : gabarit {L}{N}");
        var terms = t.Doc.All<Terminal>().Where(x => x.StripId == strip.Id).OrderBy(x => x.Order).ToList();
        terms.Select(x => x.Number).Should().Equal("1", "2", "3");
        terms.Select(x => t.Doc.Get<SymbolInstance>(x.Levels[0].Symbol!.Symbol)!.Tag).Where(tag => tag.Length > 0).Should().Equal("X1");

        var cable = t.Doc.All<Cable>().Single();
        cable.Tag.Should().Be("W1");
        cable.From.Should().Be(strip.Id);
        cable.To.Should().Be(t.Doc.All<Component>().Single(c => c.Tag == "M1").Id);
        var cores = t.Doc.All<CableCore>().Where(k => k.CableId == cable.Id).OrderBy(k => k.Index).ToList();
        cores.Should().HaveCount(4);
        cores.Take(3).Should().OnlyContain(k => k.Wire != null && t.Doc.Get<Wire>(k.Wire.Value) != null, "âmes reliées aux nouveaux fils");
        t.Doc.All<TextItem>().Select(x => x.Text).Should().Contain(new[] { "Moteur", "1,5 kW", "W1 H07RN-F 4G2,5 mm²" });
    }

    [Fact]
    public void Two_insertions_never_collide_and_terminals_continue_in_the_same_strip()
    {
        var t = new MacroEnv();
        t.Svc.Insert(Direct, t.Folio, new Vector2(30, 40), 0, false).Ok.Should().BeTrue();
        var r = t.Svc.Insert(Direct, t.Folio, new Vector2(130, 40), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        t.Doc.UndoHistory.Should().HaveCount(2);
        t.ComponentTags().Should().Equal("KM1", "KM2", "M1", "M2", "Q1", "Q2", "S1", "S2", "S3", "S4");
        TagEngine.Plan(t.Doc.Entities, t.Catalog).Issues.Where(i => i.Kind == TagIssueKind.DuplicateTag).Should().BeEmpty();
        var strip = t.Doc.All<TerminalStrip>().Single();
        t.Doc.All<Terminal>().OrderBy(x => x.Order).Select(x => x.Number).Should().Equal("1", "2", "3", "4", "5", "6");
        t.Doc.All<Terminal>().Should().OnlyContain(x => x.StripId == strip.Id);
        t.Doc.All<Cable>().Select(c => c.Tag).Order(StringComparer.Ordinal).Should().Equal("W1", "W2");
        var k2 = t.Doc.All<Component>().Single(c => c.Tag == "KM2");
        t.Doc.All<SymbolInstance>().Where(s => s.ComponentId == k2.Id).Should().HaveCount(3).And.OnlyContain(s => s.Tag == "KM2");
    }

    [Fact]
    public void Potentials_match_an_equivalent_manual_drawing()
    {
        var offset = new Vector2(60, 40);
        var viaMacro = new MacroEnv();
        viaMacro.Svc.Insert(Direct, viaMacro.Folio, offset, 0, false).Ok.Should().BeTrue();

        var manual = new MacroEnv();
        var m = MacroRules.ApplyVariables(Direct, null).Value!;
        var inst = (m.Fragment with { Anchor = m.Header.InsertionPoint }).Instantiate(manual.Doc.Entities, manual.Folio, offset, 0, false, EntityId.New);
        using (var tx = manual.Doc.Begin("dessin manuel"))
        {
            foreach (var c in inst.Components) tx.Add(c);
            foreach (var e in inst.Items) tx.Add(e);
            tx.Commit();
        }
        viaMacro.GeometricPartition().Should().BeEquivalentTo(manual.GeometricPartition());
        viaMacro.Potentials().Potentials.Should().HaveCount(manual.Potentials().Potentials.Count);
    }

    [Fact]
    public void Rotation_and_mirror_turn_around_the_insertion_point()
    {
        var t = new MacroEnv();
        var light = StarterMacros.Find(StarterMacros.PilotLight)!;
        t.Svc.Insert(light, t.Folio, new Vector2(200, 100), 1, false).Ok.Should().BeTrue();
        var lamp = t.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.signal.lamp");
        var source = light.Fragment.Items.OfType<SymbolInstance>().Single(s => s.SymbolKey == "iec.signal.lamp");
        var turned = ((SymbolInstance)source.RotateAround(light.Header.InsertionPoint, 1)).Position;
        lamp.Position.Should().Be(new Point2(turned.X + 200, turned.Y + 100), "pivot = point d'insertion, puis translation");
        lamp.Rotation.Should().NotBe(source.Rotation);
        t.Potentials().Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty();
    }

    [Fact]
    public void Variables_are_replaced_in_texts_and_article_references()
    {
        var t = new MacroEnv();
        var values = new Dictionary<string, string> { ["PUISSANCE"] = "7,5", ["DEPART"] = "Pompe P1", ["ART_KM"] = "DEMO-CT-3P-18-24DC" };
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false, values).Ok.Should().BeTrue();
        t.Doc.All<TextItem>().Select(x => x.Text).Should().Contain(new[] { "Pompe P1", "7,5 kW" });
        t.Doc.All<Component>().Single(c => c.Tag == "KM1").ArticleRef.Should().Be("DEMO-CT-3P-18-24DC");
        t.Doc.All<Component>().Single(c => c.Tag == "M1").Attributes["power"].Should().Be("7,5 kW");
    }

    [Fact]
    public void Refused_insertion_leaves_no_change_set()
    {
        var t = new MacroEnv();
        var before = t.Snapshot();
        var r = t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false, new Dictionary<string, string> { ["DEPART"] = "a\u0000b" });
        r.Ok.Should().BeFalse();
        r.Message.Should().NotBeNullOrWhiteSpace();
        t.Doc.UndoHistory.Should().BeEmpty();
        t.Snapshot().Should().Equal(before);
        t.Svc.Insert(Direct, EntityId.New(), default, 0, false).Ok.Should().BeFalse("folio inconnu");
        t.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void Wires_are_numbered_in_the_same_transaction_when_the_setting_is_on()
    {
        var t = new MacroEnv();
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false, autoNumberWires: true).Ok.Should().BeTrue();
        t.Doc.UndoHistory.Should().HaveCount(1);
        t.Doc.All<Wire>().Should().OnlyContain(w => !string.IsNullOrEmpty(w.Number));
        var off = new MacroEnv();
        off.Svc.Insert(Direct, off.Folio, new Vector2(60, 40), 0, false).Ok.Should().BeTrue();
        off.Doc.All<Wire>().Should().OnlyContain(w => w.Number == null);
    }

    [Fact]
    public void Create_from_selection_carries_terminals_cables_articles_and_detected_variables_without_touching_the_document()
    {
        var t = new MacroEnv();
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false).Ok.Should().BeTrue();
        var text = t.Doc.All<TextItem>().First();
        using (var tx = t.Doc.Begin("jeton")) { tx.Update(text with { Text = "Départ {{REPERE}}" }); tx.Commit(); }
        int rev = t.Doc.Revision, undo = t.Doc.UndoHistory.Count;
        var selection = t.Doc.All<FolioEntity>().Select(e => e.Id).ToList();
        var r = t.Svc.Create(t.Folio, selection, new MacroDraft(" Mon départ ", "Moteurs", "copie", MacroAnchor.TopLeft, RenumberTags: false));
        r.IsOk.Should().BeTrue(r.Error);
        t.Doc.Revision.Should().Be(rev);
        t.Doc.UndoHistory.Should().HaveCount(undo);
        var m = r.Value!;
        m.Header.Name.Should().Be("Mon départ");
        m.Header.RenumberTags.Should().BeFalse();
        m.Header.Variables.Select(v => v.Name).Should().Equal("REPERE");
        m.Logic.Strips.Should().ContainSingle(s => s.Tag == "X1");
        m.Logic.Terminals.Should().HaveCount(3);
        m.Logic.Cables.Should().ContainSingle(c => c.Tag == "W1");
        m.Logic.Cores.Should().HaveCount(4);
        m.Fragment.Components.Should().Contain(c => c.ArticleRef == "DEMO-DM-4A");
        m.Header.InsertionPoint.X.Should().Be(Math.Round(m.Header.InsertionPoint.X / 5) * 5, "accroché à la grille");
        MacroCodec.TryDecode(MacroCodec.Encode(m)).IsOk.Should().BeTrue();
        t.Svc.Create(t.Folio, selection, new MacroDraft("")).IsOk.Should().BeFalse("nom vide");
        t.Svc.Create(t.Folio, Array.Empty<EntityId>(), new MacroDraft("x")).IsOk.Should().BeFalse("rien de copiable");
    }

    [Fact]
    public void Free_manual_tags_are_kept_when_renumbering_is_off_and_conflicts_get_the_next_free_tag()
    {
        var t = new MacroEnv();
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false).Ok.Should().BeTrue();   // Q1, KM1, M1, S1, S2
        var selection = t.Doc.All<FolioEntity>().Select(e => e.Id).ToList();
        var copy = t.Svc.Create(t.Folio, selection, new MacroDraft("copie", RenumberTags: false)).Value!;
        var fresh = new MacroEnv();
        fresh.Svc.Insert(copy, fresh.Folio, new Vector2(60, 40), 0, false).Ok.Should().BeTrue();
        fresh.ComponentTags().Should().Equal(new[] { "KM1", "M1", "Q1", "S1", "S2" }, "repères libres conservés");
        fresh.Svc.Insert(copy, fresh.Folio, new Vector2(160, 40), 0, false).Ok.Should().BeTrue();
        fresh.ComponentTags().Should().Equal("KM1", "KM2", "M1", "M2", "Q1", "Q2", "S1", "S2", "S3", "S4");
        fresh.Doc.All<Terminal>().Select(x => x.Number).Order(StringComparer.Ordinal).Should().Equal("1", "2", "3", "4", "5", "6");
        fresh.Doc.All<Cable>().Select(c => c.Tag).Order(StringComparer.Ordinal).Should().Equal(new[] { "W1", "W2" }, "repère de câble pris : prochain libre");
    }

    [Fact]
    public void A_placeholder_strip_tag_creates_a_new_strip_at_the_next_free_tag()
    {
        var t = new MacroEnv();
        var m = Direct with { Logic = Direct.Logic with { Strips = Direct.Logic.Strips.Select(s => s with { Tag = "-X?" }).ToValueList() } };
        t.Svc.Insert(m, t.Folio, new Vector2(30, 40), 0, false).Ok.Should().BeTrue();
        t.Svc.Insert(m, t.Folio, new Vector2(130, 40), 0, false).Ok.Should().BeTrue();
        t.Doc.All<TerminalStrip>().Select(s => s.Tag).Order(StringComparer.Ordinal).Should().Equal("X1", "X2");
        foreach (var s in t.Doc.All<TerminalStrip>())
            t.Doc.All<Terminal>().Where(x => x.StripId == s.Id).Select(x => x.Number).Order(StringComparer.Ordinal).Should().Equal("1", "2", "3");
        t.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.term.single" && s.Tag.Length > 0).Select(s => s.Tag).Distinct().Order(StringComparer.Ordinal).Should().Equal("X1", "X2");
    }

    private static void UseTemplate(MacroEnv t, string template)
    {
        using var tx = t.Doc.Begin("gabarit");
        tx.Update(t.Doc.Info! with { Settings = t.Doc.Info!.Settings.With(TagSettings.TemplateKey, template) });
        tx.Commit();
    }

    [Fact]
    public void Strips_and_cables_follow_the_same_template_as_the_devices()
    {
        var t = new MacroEnv();
        UseTemplate(t, TagSettings.NewProjectTemplate);
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false).Ok.Should().BeTrue();
        t.ComponentTags().Should().Equal("-KM1", "-M1", "-Q1", "-S1", "-S2");
        t.Doc.All<TerminalStrip>().Single().Tag.Should().Be("-X1");
        t.Doc.All<Cable>().Single().Tag.Should().Be("-W1");
        t.Doc.All<TextItem>().Select(x => x.Text).Should().Contain("-W1 H07RN-F 4G2,5 mm²");
    }

    [Fact]
    public void Section_variable_sets_the_cable_cross_section_and_its_generated_label()
    {
        var t = new MacroEnv();
        t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false, new Dictionary<string, string> { ["SECTION"] = "16" }).Ok.Should().BeTrue();
        var cable = t.Doc.All<Cable>().Single();
        cable.CrossSection.Should().Be(16);
        cable.Attributes.ContainsKey(MacroRules.CrossSectionAttribute).Should().BeFalse();
        t.Doc.All<TextItem>().Select(x => x.Text).Should().Contain("W1 H07RN-F 4G16 mm²");
        var bad = new MacroEnv();
        var r = bad.Svc.Insert(Direct, bad.Folio, new Vector2(60, 40), 0, false, new Dictionary<string, string> { ["SECTION"] = "seize" });
        r.Ok.Should().BeFalse();
        bad.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void Terminals_never_join_a_connector_of_the_same_tag()
    {
        var t = new MacroEnv();
        var connector = new TerminalStrip { Id = EntityId.New(), Tag = "X1", Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male };
        using (var tx = t.Doc.Begin("connecteur")) { tx.Add(connector); tx.Commit(); }
        var r = t.Svc.Insert(Direct, t.Folio, new Vector2(60, 40), 0, false);
        r.Ok.Should().BeTrue(r.Message);
        r.Warnings.Should().Contain(w => w.Contains("X1") && w.Contains("X2"));
        t.Doc.All<Terminal>().Should().OnlyContain(x => x.StripId != connector.Id);
        t.Doc.All<TerminalStrip>().Single(s => s.Id != connector.Id).Should().Match<TerminalStrip>(s => s.Tag == "X2" && s.Kind == TerminalStripKind.TerminalBlock);
    }

    [Fact]
    public void Structural_mutations_of_the_logic_are_refused_or_insert_cleanly()
    {
        var json = JsonNode.Parse(MacroCodec.Encode(Direct))!;
        var values = new JsonNode?[] { null, 7, -1, 1e300, "", "⁠x", "a\u0000b", "‮x", new string('x', 70), true,
            new JsonArray(), new JsonObject(), "Connector", "Bogus" };
        int accepted = 0, refused = 0;
        foreach (var list in new[] { "strips", "terminals", "cables", "cores" })
        {
            var items = json["logic"]![list]!.AsArray();
            for (int i = 0; i < Math.Min(items.Count, 2); i++)
                foreach (var prop in items[i]!.AsObject().Select(kv => kv.Key).ToList())
                    foreach (var v in values)
                    {
                        var copy = JsonNode.Parse(json.ToJsonString())!;
                        copy["logic"]![list]![i]![prop] = v?.DeepClone();
                        Result<Macro, string> d = default;
                        var decode = () => { d = MacroCodec.TryDecode(Encoding.UTF8.GetBytes(copy.ToJsonString())); };
                        decode.Should().NotThrow($"{list}[{i}].{prop}");
                        if (!d.IsOk) { refused++; d.Error.Should().NotBeNullOrWhiteSpace(); continue; }
                        accepted++;
                        var t = new MacroEnv();
                        PasteResult? r = null;
                        var insert = () => { r = t.Svc.Insert(d.Value!, t.Folio, new Vector2(60, 40), 0, false); };
                        insert.Should().NotThrow($"{list}[{i}].{prop} = {v?.ToJsonString()}");
                        if (!r!.Ok) t.Doc.UndoHistory.Should().BeEmpty("refus sans ChangeSet");
                    }
        }
        refused.Should().BeGreaterThan(0);
        accepted.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Starter_macro_flags_side_by_side_are_staggered_so_their_labels_stay_readable()
    {
        // bêta-test : les renvois N et 0V de « Alimentation 24 V », à 10 mm de L1 et 24V sur la même ligne, recouvraient leurs libellés
        foreach (var m in StarterMacros.All)
        {
            var flags = m.Fragment.Items.OfType<SymbolInstance>().Where(x => x.SymbolKey.Contains("flag", StringComparison.Ordinal)).ToList();
            foreach (var a in flags)
                flags.Where(b => !ReferenceEquals(a, b) && a.Position.Y == b.Position.Y && Math.Abs(a.Position.X - b.Position.X) < 15)
                    .Should().BeEmpty($"{m.Header.Name} : renvoi « {a.Tag} »");
        }
    }
}
