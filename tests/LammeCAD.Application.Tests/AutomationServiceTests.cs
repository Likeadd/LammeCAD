using FluentAssertions;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Automation;
using LammeCAD.Application.Generation;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Automatismes guidés par la référence : report, propositions, départ-moteur terminé, installation complète.</summary>
public class AutomationServiceTests
{
    private sealed class Env
    {
        public MacroEnv M { get; } = new();
        public InMemoryArticleCatalog Articles { get; } = AutomationKit.Catalog();
        public AutomationService Auto { get; }
        public InstallationPlanner Planner { get; }

        public Env()
        {
            Auto = new AutomationService(M.Doc, M.Catalog, () => Articles);
            var gen = new FolioGenerationService(M.Doc, M.Catalog, M.Svc, n => StarterMacros.Find(n) is { } m ? Result<Macro, string>.Ok(m) : Result<Macro, string>.Fail("?"));
            Planner = new InstallationPlanner(M.Doc, gen, Auto);
        }

        /// <summary>Départ posé puis terminé comme par l'assistant.</summary>
        public MotorFeederDesign Feeder(double kw, MotorStart start = MotorStart.Direct, double x = 100, double? length = null, double volts = 400)
        {
            var design = Auto.Selector.Design(new MotorFeederRequest(kw, start, volts, Length: length));
            using var tx = M.Doc.Begin("départ");
            var r = M.Svc.Insert(StarterMacros.Find(InstallationPlanner.MacroOf(start))!, M.Folio, new Vector2(x, 80), 0, false, InstallationPlanner.Values(design, "Pompe"), allowNested: true);
            r.Ok.Should().BeTrue(r.Message);
            Auto.FinishFeeder(r.Pasted, design);
            tx.Commit();
            return design;
        }

        public Component Comp(string prefix) => M.Doc.All<Component>().Single(c => c.Tag.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') == prefix);
        public Device DeviceOf(Component c) => DeviceModel.Build(M.Doc.Entities.ToList(), M.Catalog).Devices.Single(d => d.Id == c.Id);
        public void Update(Entity e) { using var tx = M.Doc.Begin("x"); tx.Update(e); tx.Commit(); }
        public List<Advice> Of(AdviceKind k) => Auto.Proposals().Where(a => a.Kind == k).ToList();
    }

    [Fact]
    public void A_finished_feeder_carries_its_references_and_their_data_in_one_undo_step()
    {
        var e = new Env();
        var before = e.M.Snapshot();
        e.Feeder(4);
        var q = e.Comp("Q");
        var km = e.Comp("KM");
        q.ArticleRef.Should().Be("A-DM-6-10");
        q.Attributes[ReferenceData.Rating].Should().Be("10");
        km.ArticleRef.Should().Be("A-CT-9-24Vcc");
        km.Attributes[ReferenceData.Contacts].Should().Be("3P+1NO+1NC");
        e.Comp("M").Attributes["power"].Should().Be("4 kW");
        e.M.Doc.All<Component>().Should().NotContain(c => c.ArticleRef != null && c.ArticleRef.StartsWith("DEMO-", StringComparison.Ordinal), "article fictif absent de la base : jamais laissé sur un vrai départ");
        e.M.Doc.Undo();
        e.M.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void The_reference_limits_the_contacts_that_can_still_be_placed()
    {
        var e = new Env();
        e.Feeder(4);
        var coil = e.DeviceOf(e.Comp("KM")).Coils[0].Symbol.Id;
        var free = new ContactFromCoilServiceProbe(e.M).Free(coil);
        free.Should().BeEquivalentTo(new Dictionary<ContactKind, int> { [ContactKind.NormallyClosed] = 1 }, "le contact d'auto-maintien et les pôles sont déjà dessinés");
    }

    private sealed class ContactFromCoilServiceProbe(MacroEnv env)
    {
        public Dictionary<ContactKind, int> Free(EntityId coil) =>
            new LammeCAD.Application.Tagging.ContactFromCoilService(env.Doc, env.Catalog).Available(coil).Where(c => c.Free is > 0).ToDictionary(c => c.Kind, c => c.Free!.Value);
    }

    [Fact]
    public void A_sound_feeder_gives_no_correction()
    {
        var e = new Env();
        e.Feeder(4);
        e.Auto.Proposals().Select(a => a.Kind).Distinct().Should().BeSubsetOf(new[] { AdviceKind.ReferenceMissing });
    }

    [Fact]
    public void A_bigger_motor_proposes_the_breaker_the_contactor_and_the_cable_then_applies_them()
    {
        var e = new Env();
        e.Feeder(1.5);
        var m = e.Comp("M");
        e.Update(m with { Attributes = m.Attributes.With("power", "7,5 kW") });
        var all = e.Auto.Proposals();
        all.Single(a => a.Kind == AdviceKind.BreakerRange).Reference.Should().Be("A-DM-13-18");
        all.Single(a => a.Kind == AdviceKind.ContactorRating).Reference.Should().Be("A-CT-18-24Vcc");
        all.Should().Contain(a => a.Kind == AdviceKind.CableSection);
        AutomationTexts.Describe(all.Single(a => a.Kind == AdviceKind.BreakerRange)).Should().Contain("15,5");

        int steps = e.M.Doc.UndoHistory.Count;
        e.Auto.Apply(all).Should().Be(all.Count(a => a.IsAutomatic));
        e.M.Doc.UndoHistory.Count.Should().Be(steps + 1);
        e.Comp("Q").ArticleRef.Should().Be("A-DM-13-18");
        e.Comp("Q").Attributes[ReferenceData.Rating].Should().Be("18", "les données suivent la référence");
        e.M.Doc.All<Cable>().Single().CrossSection.Should().BeGreaterThan(1.5);
        e.Auto.Proposals().Should().NotContain(a => a.IsAutomatic, "une proposition appliquée ne revient pas");
    }

    [Fact]
    public void Replacing_a_reference_keeps_its_accessories()
    {
        var e = new Env();
        e.Feeder(1.5);
        var q = e.Comp("Q");
        e.Update(q with { ArticleRef = q.ArticleRef + "; 2*ACCESSOIRE" });
        var m = e.Comp("M");
        e.Update(m with { Attributes = m.Attributes.With("power", "4 kW") });
        e.Auto.Apply(e.Of(AdviceKind.BreakerRange)).Should().Be(1);
        e.Comp("Q").ArticleRef.Should().Be("A-DM-6-10; 2*ACCESSOIRE");
    }

    [Fact]
    public void A_coil_of_the_wrong_voltage_is_reported()
    {
        var e = new Env();
        e.Feeder(4);
        e.Update(e.Comp("KM") with { ArticleRef = "A-CT-9-230Vca" });
        e.Of(AdviceKind.CoilVoltage).Should().ContainSingle().Which.Args.Should().Equal("A-CT-9-230Vca", "230 V AC", "24 V");
    }

    [Fact]
    public void Two_feeders_on_the_same_mains_are_not_mixed_up()
    {
        var e = new Env();
        e.Feeder(4);
        e.Feeder(0.75, x: 220);
        e.Auto.Proposals().Should().NotContain(a => a.Kind == AdviceKind.BreakerRange || a.Kind == AdviceKind.ContactorRating);
    }

    [Fact]
    public void Synchronising_keeps_typed_values_and_unknown_references()
    {
        var e = new Env();
        e.Feeder(4);
        var km = e.Comp("KM");
        e.Update(km with { ArticleRef = "A-CT-18-24Vcc", Attributes = km.Attributes.With(ReferenceData.Contacts, "3P+4NO") });
        e.Auto.SyncReferences(new[] { km.Id }).Should().Be(1);
        e.Comp("KM").Attributes[ReferenceData.Rating].Should().Be("18");
        e.Comp("KM").Attributes[ReferenceData.Contacts].Should().Be("3P+4NO");
        e.Auto.SyncReferences().Should().Be(0);
        e.Update(e.Comp("KM") with { ArticleRef = "INCONNUE" });
        e.Auto.SyncReferences().Should().Be(0);
    }

    [Fact]
    public void An_article_without_a_drawing_is_insertable()
    {
        var e = new Env();
        var svc = new ArticleService(e.M.Doc, e.M.Catalog, () => e.Articles);
        svc.InsertableArticles().Select(a => a.Reference).Should().Contain(new[] { "A-DM-6-10", "A-CT-9-24Vcc", "A-VF-4" });
    }

    // ---------- installation ----------

    [Fact]
    public void A_list_of_loads_becomes_a_sized_schematic_in_one_undo_step()
    {
        var e = new Env();
        var before = e.M.Snapshot();
        var (loads, errors) = InstallationPlanner.ParseReceivers("Pompe ; 4\nConvoyeur;1,5;deux sens\nVentilateur;3;variateur\nBroyeur;7,5;étoile-triangle\nExtracteur;5,5;progressif");
        errors.Should().BeEmpty();
        var plan = e.Planner.Plan(new InstallationRequest(loads));
        int steps = e.M.Doc.UndoHistory.Count;
        var r = e.Planner.Generate(plan);
        r.Applied.Should().BeTrue(r.Describe());
        r.Folios.Should().Equal("Alimentation", "Pompe", "Convoyeur", "Ventilateur", "Broyeur", "Extracteur");
        e.M.Doc.UndoHistory.Count.Should().Be(steps + 1);

        var comps = e.M.Doc.All<Component>().ToList();
        comps.Count(c => c.Tag.StartsWith("Q", StringComparison.Ordinal) && c.ArticleRef?.StartsWith("A-DM-", StringComparison.Ordinal) == true).Should().Be(5, "un disjoncteur moteur par départ, étoile-triangle compris");
        comps.Select(c => c.Tag).Should().OnlyHaveUniqueItems();
        comps.Where(c => c.Attributes.ContainsKey("power")).Select(c => c.Attributes["power"]).Should().BeEquivalentTo("4 kW", "1,5 kW", "3 kW", "7,5 kW", "5,5 kW");
        e.Auto.Proposals().Should().NotContain(a => a.IsAutomatic);

        e.M.Doc.Undo();
        e.M.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void The_emergency_stop_cuts_every_control_circuit()
    {
        var e = new Env();
        e.Planner.Generate(e.Planner.Plan(new InstallationRequest(new[] { new Receiver("A", 1.5), new Receiver("B", 4, MotorStart.Reversing), new Receiver("C", 3, MotorStart.Drive) }))).Applied.Should().BeTrue();
        var pots = e.M.Potentials();
        foreach (var d in DeviceModel.Build(e.M.Doc.Entities.ToList(), e.M.Catalog).Devices.Where(d => d.Coils.Count > 0))
            d.Tag.Should().StartWith("KM");
        var stops = e.M.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.ctrl.pb_nc").ToList();
        stops.Should().HaveCount(3, "le variateur est coupé par son contacteur de ligne");
        stops.Should().OnlyContain(s => e.M.Catalog.Find(s.SymbolKey)!.ConnectionPoints.Any(c => pots.OfPin(s.Id, c.Id)!.Names.Contains(InstallationPlanner.ProtectedSupply)));
        e.M.Doc.All<SymbolInstance>().Count(s => s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var l) && l == InstallationPlanner.ControlSupply)
            .Should().Be(2, "sortie de l'alimentation et entrée de l'arrêt d'urgence seulement");
    }

    [Fact]
    public void Without_a_catalog_the_schematic_is_drawn_without_false_references()
    {
        var env = new MacroEnv();
        var auto = new AutomationService(env.Doc, env.Catalog, () => null);
        var gen = new FolioGenerationService(env.Doc, env.Catalog, env.Svc, n => Result<Macro, string>.Ok(StarterMacros.Find(n)!));
        var planner = new InstallationPlanner(env.Doc, gen, auto);
        planner.Generate(planner.Plan(new InstallationRequest(new[] { new Receiver("Pompe", 4) }))).Applied.Should().BeTrue();
        env.Doc.All<Component>().Should().OnlyContain(c => c.ArticleRef == null);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("FICTIF B", 2)]
    public void Lighting_sockets_and_heating_become_protected_circuits(string manufacturer, int devices)
    {
        var env = new MacroEnv();
        var articles = new InMemoryArticleCatalog(AutomationKit.CircuitArticles());
        var auto = new AutomationService(env.Doc, env.Catalog, () => articles);
        var planner = new InstallationPlanner(env.Doc, new FolioGenerationService(env.Doc, env.Catalog, env.Svc, n => Result<Macro, string>.Ok(StarterMacros.Find(n)!)), auto);
        var (loads, errors) = InstallationPlanner.ParseReceivers("Bureaux;0,8;éclairage\nPostes;3;prises\nAccueil;2;chauffage\nAtelier;9;prise triphasée");
        errors.Should().BeEmpty();
        loads.Select(l => l.Circuit).Should().Equal(CircuitUse.Lighting, CircuitUse.Sockets, CircuitUse.Heating, CircuitUse.ThreePhaseSocket);
        var before = env.Snapshot();
        var r = planner.Generate(planner.Plan(new InstallationRequest(loads, Manufacturer: manufacturer)));
        r.Applied.Should().BeTrue(r.Describe());
        env.Doc.All<SymbolInstance>().Should().NotContain(s => s.SymbolKey == "iec.ctrl.estop", "aucun moteur : ni 24 V ni arrêt d'urgence");

        var protections = env.Doc.All<Component>().Where(c => c.ArticleRef != null).ToList();
        protections.Should().HaveCount(4 * devices).And.OnlyContain(c => c.Tag.StartsWith("Q", StringComparison.Ordinal) && c.Attributes.ContainsKey(ReferenceData.Rating));
        env.Doc.All<Cable>().Should().HaveCount(4).And.OnlyContain(c => c.HasProtectiveCore);
        env.Doc.All<Cable>().Select(c => c.CrossSection).Min().Should().Be(1.5);
        env.Potentials().Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty();
        var labels = env.Doc.All<SymbolInstance>().Select(s => s.Attributes.TryGetValue(PotentialEngine.LabelAttribute, out var l) ? l : "").ToList();
        foreach (var phase in new[] { "L1", "L2", "L3" }) labels.Count(l => l == phase).Should().Be(2, "un circuit par phase et la prise triphasée");

        env.Doc.Undo();
        env.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Every_circuit_schematic_is_valid_and_fully_wired()
    {
        StarterMacros.Circuits.Select(m => m.Header.Name).Should().OnlyHaveUniqueItems().And.HaveCount(8);
        foreach (var m in StarterMacros.Circuits)
        {
            var env = new MacroEnv();
            MacroRules.ValidateHeader(m.Header).Should().BeNull(m.Header.Name);
            m.Fragment.Items.OfType<SymbolInstance>().Should().OnlyContain(s => env.Catalog.Find(s.SymbolKey) != null);
            m.Fragment.Items.OfType<Wire>().Should().OnlyContain(w => Wire.IsOrthogonal(w.Points));
            env.Svc.Insert(m, env.Folio, new Vector2(100, 80), 0, false).Ok.Should().BeTrue(m.Header.Name);
            env.Potentials().Issues.Where(i => i.Kind == IssueKind.UnconnectedPin).Should().BeEmpty(m.Header.Name);
        }
    }

    [Fact]
    public void A_refused_feeder_leaves_nothing_behind()
    {
        var env = new MacroEnv();
        var auto = new AutomationService(env.Doc, env.Catalog, () => null);
        var gen = new FolioGenerationService(env.Doc, env.Catalog, env.Svc, n => n == StarterMacros.DirectStarter ? Result<Macro, string>.Fail("absente") : Result<Macro, string>.Ok(StarterMacros.Find(n)!));
        var planner = new InstallationPlanner(env.Doc, gen, auto);
        var before = env.Snapshot();
        planner.Generate(planner.Plan(new InstallationRequest(new[] { new Receiver("Pompe", 4) }))).Applied.Should().BeFalse();
        env.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Unreadable_loads_are_listed_with_their_line()
    {
        var (ok, errors) = InstallationPlanner.ParseReceivers("Pompe;4;direct;9,2\n;3\nX;beaucoup\nY;2;à la main\nZ;2;;zéro\nV;2;direct;;loin\nW;2;direct;;35 m\n");
        ok.Should().Equal(new Receiver("Pompe", 4, MotorStart.Direct, 9.2), new Receiver("W", 2, Length: 35));
        errors.Select(e => e.Line).Should().Equal(2, 3, 4, 5, 6);
    }

    [Fact]
    public void Every_advice_note_and_start_has_a_text()
    {
        foreach (var culture in new[] { Text.French, Text.English })
        {
            using var _ = Text.Use(culture);
            foreach (var k in Enum.GetValues<AdviceKind>()) AutomationTexts.Describe(new Advice(k, EntityId.New(), "-Q1", new[] { "1", "2", "3", "4", "5" })).Should().StartWith("-Q1");
            foreach (var a in new[] { new Advice(AdviceKind.CableSection, EntityId.New(), "-W1", new[] { "1", "2", "3", "4", "5" }), new Advice(AdviceKind.VoltageDrop, EntityId.New(), "-W1", new[] { "1", "2", "3", "4", "5" }, Section: 4) })
                AutomationTexts.Describe(a).Should().StartWith("-W1");
            foreach (var n in Enum.GetValues<FeederNote>()) AutomationTexts.Note(n).Should().NotStartWith("auto.");
            foreach (var n in Enum.GetValues<CircuitNote>()) Text.Get("auto.circuit.note." + n.ToString().ToLowerInvariant()).Should().NotStartWith("auto.");
            foreach (var u in Enum.GetValues<CircuitUse>()) InstallationPlanner.ParseUse(InstallationPlanner.UseLabel(u)).Should().Be(u);
            foreach (var s in Enum.GetValues<MotorStart>()) InstallationPlanner.ParseStart(InstallationPlanner.StartLabel(s)).Should().Be(s);
        }
    }

    [Fact]
    public void The_length_is_written_on_the_cable_and_the_feeder_needs_no_correction()
    {
        var e = new Env();
        e.Feeder(4, length: 150);
        var cable = e.M.Doc.All<Cable>().Single();
        (cable.Length, cable.CrossSection).Should().Be((150, 2.5));
        e.Auto.Proposals().Should().NotContain(a => a.Kind == AdviceKind.VoltageDrop || a.Kind == AdviceKind.CableSection);
    }

    [Fact]
    public void A_cable_that_becomes_too_long_is_reported_then_enlarged_once()
    {
        var e = new Env();
        e.Feeder(4);
        var cable = e.M.Doc.All<Cable>().Single();
        e.Update(cable with { Length = 150 });
        var a = e.Of(AdviceKind.VoltageDrop).Single();
        a.Section.Should().Be(2.5);
        AutomationTexts.Describe(a).Should().Contain("7,3 %").And.Contain("150 m");
        e.Auto.Apply(new[] { a }).Should().Be(1);
        e.M.Doc.All<Cable>().Single().CrossSection.Should().Be(2.5);
        e.Of(AdviceKind.VoltageDrop).Should().BeEmpty();

        e.Update(e.M.Doc.All<Cable>().Single() with { Length = 100000 });
        e.Of(AdviceKind.VoltageDrop).Single().IsAutomatic.Should().BeFalse("aucune section ne convient");
    }

    [Fact]
    public void A_cable_too_small_and_too_long_is_corrected_in_one_proposal()
    {
        var e = new Env();
        e.Feeder(1.5);
        var m = e.Comp("M");
        e.Update(m with { Attributes = m.Attributes.With("power", "7,5 kW") });
        e.Update(e.M.Doc.All<Cable>().Single() with { Length = 200 });
        e.Auto.Apply(e.Auto.Proposals());
        e.Auto.Proposals().Should().NotContain(a => a.IsAutomatic);
    }

    [Fact]
    public void A_motor_on_230_V_is_checked_at_its_own_voltage()
    {
        var e = new Env();
        var d = e.Feeder(1.5, length: 100, volts: 230);
        e.Comp("M").Attributes["voltage"].Should().Be("230 V");
        d.Drop!.Fits.Should().BeTrue();
        e.Auto.Proposals().Should().NotContain(a => a.IsAutomatic);
        // une section de moins ne tient plus en 230 V, alors qu'elle tiendrait en 400 V
        var cable = e.M.Doc.All<Cable>().Single();
        CableDrop.Motor(1.5, 100, d.Current!.Value, 400).Fits.Should().BeTrue();
        e.Update(cable with { CrossSection = 1.5 });
        e.Auto.Proposals().Should().Contain(a => a.Subject == cable.Id && a.Section == d.Section);
    }

    [Fact]
    public void The_list_writes_the_length_of_motor_and_circuit_cables()
    {
        var e = new Env();
        foreach (var x in AutomationKit.CircuitArticles()) e.Articles.Upsert(x);
        var before = e.M.Snapshot();
        var (loads, _) = InstallationPlanner.ParseReceivers("Pompe;4;direct;;150\nBureaux;0,8;éclairage;;100\nPostes;3;prises");
        e.Planner.Generate(e.Planner.Plan(new InstallationRequest(loads))).Applied.Should().BeTrue();
        e.M.Doc.All<Cable>().Select(c => (c.Length, c.CrossSection)).Should().BeEquivalentTo(new[] { (150, 2.5), (100, 2.5), (0.0, 2.5) });
        e.M.Doc.Undo();
        e.M.Snapshot().Should().Equal(before);
    }
}
