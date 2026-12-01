using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class TaggingUiTests
{
    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(RealSymbols.Catalog());
        return vm;
    }

    /// <summary>Insertion par l'outil du registre (une pose = un clic), sur le folio donné.</summary>
    private static SymbolInstance Place(MainViewModel vm, FolioViewModel folio, string key, double x, double y)
    {
        vm.ActiveFolio = folio;
        vm.Registry.Execute("symbol.insert", key);
        var p = new Point2(x, y);
        folio.PointerMove(p, ModifierKeys.None);
        folio.PointerDown(p, ModifierKeys.None);
        folio.PointerUp(p, ModifierKeys.None);
        folio.ExitTool();
        return vm.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == key && s.Position == p && s.FolioId == folio.FolioId);
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void Acceptance_P4_two_folios_coil_and_three_contacts_tag_crossrefs_wire_numbers_undo_redo()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f1 = vm.Folios[0];
        var initial = Snap(vm);
        vm.Registry.Execute("folio.add").Should().BeTrue();
        var f2 = vm.Folios[1];

        // pose des symboles : chaque insertion (symbole + repérage automatique) est UNE étape d'annulation
        int steps = vm.Doc.UndoHistory.Count;
        var coil = Place(vm, f1, RealSymbols.Coil, 50, 100);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<SymbolInstance>(coil.Id)!.Tag.Should().Be("-K1", "repérage à l'insertion (projet neuf : gabarit -{L}{N})");
        var no1 = Place(vm, f1, RealSymbols.ContactNo, 200, 100);
        var nc1 = Place(vm, f1, RealSymbols.ContactNc, 250, 100);
        var no2 = Place(vm, f2, RealSymbols.ContactNo, 100, 100);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 4);
        new[] { coil, no1, nc1, no2 }.Select(s => vm.Doc.Get<SymbolInstance>(s.Id)!.Tag).Should().Equal(new[] { "-K1", "-K2", "-K3", "-K4" }, "chaque pose repère son équipement sans toucher aux autres");

        // rattachement au composant KM1 (sélection par folio)
        vm.ActiveFolio = f1;
        f1.Selection.Set(new[] { coil.Id, no1.Id, nc1.Id });
        vm.Registry.Execute("component.assign", "KM1").Should().BeTrue();
        vm.ActiveFolio = f2;
        f2.Selection.Set(new[] { no2.Id });
        vm.Registry.Execute("component.assign", "KM1").Should().BeTrue();
        vm.Doc.All<Component>().Should().ContainSingle(c => c.Tag == "KM1");

        // repérage de tout le projet : repère identique composant / contacts, rien à changer
        int before = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("tag.auto").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(before, "repères déjà cohérents : aucune étape");
        foreach (var s in new[] { coil, no1, nc1, no2 }) vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("KM1");

        // renvois croisés dans les deux sens
        var xr = vm.CrossRefs.Current;
        var entry = xr.ForTag("KM1")!;
        CrossRefText.Location(entry.Location).Should().Be("/1.2");
        entry.Contacts.Select(CrossRefText.Contact).Should().Equal("13-14 /1.10", "13-14 /2.5", "11-12 /1.13");
        foreach (var c in new[] { no1, nc1, no2 })
        {
            xr.ForSymbol(c.Id)!.Coil.Should().Be(coil.Id);
            CrossRefText.Location(xr.ForSymbol(c.Id)!.Location).Should().Be("/1.2", "à côté de chaque contact : l'emplacement de sa bobine");
        }
        vm.Options.CrossRefs.Should().BeSameAs(xr, "le rendu reçoit les renvois courants");

        // numérotation des fils cohérente avec les potentiels
        var w1 = vm.Add(new Wire { Id = EntityId.New(), FolioId = f1.FolioId, Points = ValueList.Of(new Point2(50, 90), new Point2(50, 60), new Point2(200, 60), new Point2(200, 90)) });
        var w2 = vm.Add(new Wire { Id = EntityId.New(), FolioId = f1.FolioId, Points = ValueList.Of(new Point2(200, 60), new Point2(250, 60), new Point2(250, 90)) });
        var w3 = vm.Add(new Wire { Id = EntityId.New(), FolioId = f1.FolioId, Points = ValueList.Of(new Point2(50, 110), new Point2(50, 140), new Point2(200, 140), new Point2(200, 110)) });
        vm.Potentials.Result.OfWire(w1.Id).Should().BeSameAs(vm.Potentials.Result.OfWire(w2.Id));
        vm.Potentials.Result.OfWire(w3.Id).Should().NotBeSameAs(vm.Potentials.Result.OfWire(w1.Id));
        int wiresBefore = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("wire.number.auto").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(wiresBefore + 1);
        string N(Wire w) => vm.Doc.Get<Wire>(w.Id)!.Number!;
        N(w1).Should().Be("1");
        N(w2).Should().Be("1");
        N(w3).Should().Be("2");

        // le renommage manuel se propage aux quatre représentations et aux renvois
        vm.ActiveFolio = f1;
        f1.Selection.Set(new[] { coil.Id });
        vm.Registry.Execute("component.rename", "KM7").Should().BeTrue();
        foreach (var s in new[] { coil, no1, nc1, no2 }) vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("KM7");
        vm.CrossRefs.Current.ForTag("KM7")!.Contacts.Should().HaveCount(3);
        vm.CrossRefs.Current.ForTag("KM1").Should().BeNull();

        // undo / redo complets
        var final = Snap(vm);
        while (vm.Doc.CanUndo) vm.Doc.Undo();
        Snap(vm).Should().Equal(initial, "tout l'historique défait ramène le projet vide");
        vm.CrossRefs.Current.Coils.Should().BeEmpty();
        while (vm.Doc.CanRedo) vm.Doc.Redo();
        Snap(vm).Should().Equal(final);
        vm.CrossRefs.Current.ForTag("KM7")!.Contacts.Select(CrossRefText.Contact).Should().Equal("13-14 /1.10", "13-14 /2.5", "11-12 /1.13");
    }

    [Fact]
    public void Tag_auto_with_renumber_replaces_existing_tags_in_one_undoable_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var a = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100), Tag = "Z9" });
        var b = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(150, 100), Tag = "Z8" });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("tag.auto", true);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("-K1");
        vm.Doc.Get<SymbolInstance>(b.Id)!.Tag.Should().Be("-K2");
        vm.Doc.Undo();
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("Z9");
        vm.Doc.Get<SymbolInstance>(b.Id)!.Tag.Should().Be("Z8");
    }

    [Fact]
    public void Commands_are_registered_in_their_menus_and_depend_on_the_selection()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in new[] { "tag.auto", "tag.auto.selection", "tag.clear", "component.assign", "component.rename", "tag.lock", "tag.unlock", "tag.settings" })
            vm.Registry.Find(id)!.Menu.Should().Be("Composants", id);
        vm.Registry.Find("wire.number.auto")!.Menu.Should().Be("Fils/Câbles");
        vm.Registry.CanExecute("tag.auto").Should().BeTrue();
        foreach (var id in new[] { "tag.auto.selection", "tag.clear", "component.assign", "component.rename", "tag.lock", "tag.unlock" })
            vm.Registry.CanExecute(id).Should().BeFalse(id + " sans sélection");
        var s = vm.AddSymbol(vm.ActiveFolio!.FolioId, 50, 100);   // symbole de test sans rôle
        vm.ActiveFolio.Selection.Set(new[] { s.Id });
        foreach (var id in new[] { "tag.auto.selection", "tag.clear", "component.assign", "component.rename", "tag.lock", "tag.unlock" })
            vm.Registry.CanExecute(id).Should().BeTrue(id);
    }

    [Fact]
    public void Rename_to_a_taken_tag_is_refused_with_a_message_and_prompt_is_used_when_no_parameter()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var f = vm.ActiveFolio!;
        var a = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100), Tag = "K1" });
        vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(150, 100), Tag = "K2" });
        f.Selection.Set(new[] { a.Id });
        ui.Prompt = "K2";
        vm.Registry.Execute("component.rename");
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains("K2"));
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("K1");
        ui.Prompt = "K10";
        vm.Registry.Execute("component.rename");
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("K10");
        ui.Prompt = null;
        vm.Registry.Execute("component.rename");   // saisie annulée : rien
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("K10");
    }

    [Fact]
    public void Lock_and_clear_commands_work_on_the_selection()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var a = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100), Tag = "K5" });
        f.Selection.Set(new[] { a.Id });
        vm.Registry.Execute("tag.lock");
        vm.Registry.Execute("tag.clear");
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("K5", "verrouillé : pas effacé");
        vm.Registry.Execute("tag.unlock");
        vm.Registry.Execute("tag.clear");
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().BeEmpty();
        vm.Registry.Execute("tag.auto.selection");
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("-K1");
    }

    [Fact]
    public void Tag_settings_dialog_writes_project_settings_in_one_step_and_cancel_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var f = vm.ActiveFolio!;
        var a = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100) });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("tag.settings");                 // fenêtre annulée
        vm.Doc.UndoHistory.Count.Should().Be(steps);

        ui.TagSettingsEdit = d =>
        {
            d.TagScheme = TagScheme.Iec81346;
            d.ProjectFunction = "A1";
            d.FolioLocation = "L2";
            d.WireScheme = WireNumberScheme.FolioColumn;
        };
        vm.Registry.Execute("tag.settings");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var s = vm.Doc.Info!.Settings;
        s["tag.scheme"].Should().Be("iec81346");
        s["wire.scheme"].Should().Be("folioColumn");
        s[$"tag.folio.{f.FolioId}.location"].Should().Be("L2");
        vm.Registry.Execute("tag.auto", true);
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("=A1+L2-K1", "aspects du projet et du folio");

        // la fenêtre est rouverte avec les réglages courants
        TagSettingsDraft? seen = null;
        ui.TagSettingsEdit = d => seen = d;
        vm.Registry.Execute("tag.settings");
        seen!.TagScheme.Should().Be(TagScheme.Iec81346);
        seen.FolioLocation.Should().Be("L2");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 2, "inchangé : pas d'étape de plus que le repérage");
    }

    [Fact]
    public void L4_blank_template_removes_key_in_one_undoable_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        ui.TagSettingsEdit = d => { d.TagTemplate = "{L}-{N}"; d.WireTemplate = "W{N}"; };
        vm.Registry.Execute("tag.settings");
        vm.Doc.Info!.Settings["tag.template"].Should().Be("{L}-{N}");
        int steps = vm.Doc.UndoHistory.Count;

        ui.TagSettingsEdit = d => { d.TagTemplate.Should().Be("{L}-{N}"); d.TagTemplate = "   "; d.WireTemplate = ""; };
        vm.Registry.Execute("tag.settings");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Info!.Settings.ContainsKey("tag.template").Should().BeFalse();
        vm.Doc.Info.Settings.ContainsKey("wire.template").Should().BeFalse();
        vm.Doc.Undo();
        vm.Doc.Info!.Settings["tag.template"].Should().Be("{L}-{N}");
    }

    [Fact]
    public void L4_hint_follows_scheme()
    {
        var d = new TagSettingsDraft { TagScheme = TagScheme.Sequential, WireScheme = WireNumberScheme.Sequential };
        d.TagTemplateHint.Should().Be("{L}{N}");
        d.WireTemplateHint.Should().Be("{N}");
        d.TagScheme = TagScheme.PerFolio; d.WireScheme = WireNumberScheme.FolioColumn;
        d.TagTemplateHint.Should().Be("{L}{F}{N:2}");
        d.WireTemplateHint.Should().Be("{F}{C:2}");
    }

    [Fact]
    public void L4_invalid_template_is_refused_with_named_key_and_no_transaction()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        int steps = vm.Doc.UndoHistory.Count;
        ui.TagSettingsEdit = d => d.TagTemplate = "{X}";
        vm.Registry.Execute("tag.settings");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn: ") && m.Contains("tag.template"));
        vm.Doc.Info!.Settings["tag.template"].Should().Be(TagSettings.NewProjectTemplate, "gabarit du projet neuf inchangé");
    }

    [Fact]
    public void Components_tab_lists_devices_with_their_symbols_and_navigates_on_double_click()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f1 = vm.Folios[0];
        vm.Registry.Execute("folio.add");
        var f2 = vm.Folios[1];
        var coil = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f1.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100) });
        var no = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f2.FolioId, SymbolKey = RealSymbols.ContactNo, Position = new Point2(100, 100) });
        vm.ActiveFolio = f1;
        f1.Selection.Set(new[] { coil.Id });
        vm.Registry.Execute("component.assign", "KM1");
        vm.ActiveFolio = f2;
        f2.Selection.Set(new[] { no.Id });
        vm.Registry.Execute("component.assign", "KM1");
        vm.ActiveFolio = f1;
        f1.Selection.Clear();

        var node = vm.Components.Nodes.Should().ContainSingle(n => n.Text.StartsWith("KM1")).Subject;
        node.Children.Should().HaveCount(2);
        node.Children.Select(c => c.Text).Should().Contain(t => t.EndsWith("/2.5"));
        var child = node.Children.Single(c => c.Target == no.Id);
        vm.Components.Navigate(child).Should().BeTrue();
        vm.ActiveFolio.Should().BeSameAs(f2);
        f2.Selection.Ids.Should().Equal(no.Id);
        vm.Components.Navigate(node).Should().BeTrue("un équipement mène à son ancre (la bobine)");
        vm.ActiveFolio.Should().BeSameAs(f1);
        f1.Selection.Ids.Should().Equal(coil.Id);

        node.IsExpanded = true;
        vm.Registry.Execute("tag.auto", true);                     // reconstruction de l'arbre : l'état déplié est conservé
        vm.Components.Nodes.Single().IsExpanded.Should().BeTrue();
    }

    [Fact]
    public void Properties_panel_shows_component_tag_lock_and_aspects_and_edits_them()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var coil = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100) });
        var no = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.ContactNo, Position = new Point2(150, 100) });
        f.Selection.Set(new[] { coil.Id, no.Id });
        vm.Registry.Execute("component.assign", "KM1");
        f.Selection.Set(new[] { no.Id });
        PropertyRow Row(string n) => vm.Properties.Rows.Single(r => r.Name == n);

        Row("Repère du composant").Text.Should().Be("KM1");
        Row("Repère du composant").Text = "KM3";
        vm.Doc.Get<SymbolInstance>(coil.Id)!.Tag.Should().Be("KM3");
        Row("Repère du composant").Text.Should().Be("KM3");

        Row("Repère verrouillé").Text.Should().Be("false");
        Row("Repère verrouillé").Text = "true";
        Row("Repère verrouillé").Text.Should().Be("true");
        vm.Doc.All<Component>().Single().Attributes["tagLocked"].Should().Be("true");

        Row("Fonction (IEC 81346)").Text = "A2";
        Row("Localisation (IEC 81346)").Text = "L9";
        var comp = vm.Doc.All<Component>().Single();
        comp.Attributes["function"].Should().Be("A2");
        comp.Attributes["location"].Should().Be("L9");

        int log = vm.Results.Count;
        Row("Repère du composant").Text = "";
        vm.Results.Count.Should().Be(log + 1, "repère vide refusé et journalisé");
        vm.Doc.Get<SymbolInstance>(no.Id)!.Tag.Should().Be("KM3");
        Row("Repère verrouillé").Text = "peut-être";
        vm.Results.Count.Should().Be(log + 2);
    }

    [Fact]
    public void Results_panel_lists_tag_and_crossref_issues_and_double_click_navigates()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        vm.TagIssues.Should().BeEmpty();
        vm.TagIssueSummary.Should().Be("Repérage (0)");
        var orphan = vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.ContactNo, Position = new Point2(150, 100), Tag = "K9" });
        var coil = vm.Add(new SymbolInstance
        {
            Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 100), Tag = "K1",
            Attributes = ValueMap.Empty.With("contacts", "abc"),
        });

        vm.TagIssues.Select(r => r.Kind).Should().BeEquivalentTo(new[] { TagIssueKind.OrphanContact, TagIssueKind.InvalidContactCapacity });
        vm.TagIssueSummary.Should().Be("Repérage (2)");
        var row = vm.TagIssues.Single(r => r.Kind == TagIssueKind.OrphanContact);
        row.KindText.Should().Be("Contact sans bobine");
        row.Subject.Should().Be("K9");
        row.FolioText.Should().Be("1 - Folio 1");
        f.Selection.Clear();
        vm.NavigateTo(row).Should().BeTrue();
        f.Selection.Ids.Should().Equal(orphan.Id);
        vm.NavigateTo(vm.TagIssues.Single(r => r.Kind == TagIssueKind.InvalidContactCapacity)).Should().BeTrue();
        f.Selection.Ids.Should().Equal(coil.Id);

        vm.Doc.Undo();
        vm.TagIssues.Single().Kind.Should().Be(TagIssueKind.OrphanContact);
    }
}
