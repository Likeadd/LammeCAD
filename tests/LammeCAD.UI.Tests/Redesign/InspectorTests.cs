using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 6 (L7-e) : inspecteur en sections, validation visible, sélection multiple, saisie et changement de sélection.</summary>
[Collection("MainWindow")]
public class InspectorTests
{
    private static void Do(MainViewModel vm, Action<Transaction> a)
    {
        using var tx = vm.Doc.Begin("test");
        a(tx);
        tx.Commit();
    }

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });
        vm.UseCatalog(RealSymbols.Catalog());
        return vm;
    }

    private static T Add<T>(MainViewModel vm, T e) where T : Entity
    {
        Do(vm, tx => tx.Add(e));
        return e;
    }

    private static SymbolInstance Symbol(MainViewModel vm, double x, string tag = "", string key = RealSymbols.Coil) => Add(vm, new SymbolInstance
    {
        Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = key, Position = new Point2(x, 100), Tag = tag,
    });

    private static void Select(MainViewModel vm, params Entity[] entities) => vm.ActiveFolio!.Selection.Set(entities.Select(e => e.Id).ToArray());

    private static PropertyRow Row(MainViewModel vm, string name) => vm.Properties.Rows.Single(r => r.Name == name);

    private static string[] Ids(MainViewModel vm) => vm.Properties.Sections.Select(s => s.Id).ToArray();

    // ---------- sections ----------

    [Fact]
    public void A_symbol_has_its_sections_in_the_fixed_order_with_two_open_by_default()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, "K1");
        Select(vm, s);
        Ids(vm).Should().Equal("general", "tagging", "electrical", "connections", "position");
        vm.Properties.Sections.Where(x => x.IsExpanded).Select(x => x.Id).Should().Equal("general", "tagging");
        vm.Properties.Sections.SelectMany(x => x.Rows).Should().Equal(vm.Properties.Rows);
        vm.Properties.Sections.Single(x => x.Id == "connections").Rows.Should().NotBeEmpty().And.Contain(r => r.ReadOnly);

        Do(vm, tx => tx.Update(s with { Attributes = ValueMap.Empty.With("tension", "24 V") }));
        Ids(vm).Should().Contain("attributes");
        Row(vm, "tension").Text = "230 V";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes["tension"].Should().Be("230 V");
    }

    [Fact]
    public void Wire_text_folio_terminal_and_cable_show_the_expected_sections()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var folio = vm.ActiveFolio!.FolioId;
        var wire = Add(vm, new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(10, 10), new Point2(40, 10)) });
        var text = Add(vm, new TextItem { Id = EntityId.New(), FolioId = folio, Position = new Point2(50, 50), Text = "Repère" });

        Select(vm, wire);
        Ids(vm).Should().Equal("general", "tagging", "electrical", "connections", "position");
        Row(vm, Text.Get("inspector.length")).Text.Should().Be("30 mm");

        Select(vm, text);
        Ids(vm).Should().Equal("general", "position");

        vm.ActiveFolio!.Selection.Clear();
        Ids(vm).Should().Equal("general", "position");
        vm.Properties.Header.Should().Be("Folio");

        vm.Registry.Execute("terminal.strip.new", "X1").Should().BeTrue();
        vm.Registry.Execute("terminal.add", "1").Should().BeTrue();
        vm.Properties.ShowLogical(vm.Doc.All<Terminal>().Single().Id);
        Ids(vm).Should().Equal("general", "tagging", "electrical", "material", "connections", "position");

        vm.Registry.Execute("cable.new", "W1 3G1,5").Should().BeTrue();
        vm.Properties.ShowLogical(vm.Doc.All<Cable>().Single().Id);
        Ids(vm).Should().Equal("general", "tagging", "electrical", "material", "connections", "position");
    }

    [Fact]
    public void Read_only_properties_are_shown_with_their_reason()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, "K1");
        Select(vm, s);
        var key = Row(vm, "SymbolKey");
        (key.ReadOnly, key.Reason).Should().Be((true, Text.Get("inspector.ro.na")));
        Row(vm, Text.Get("inspector.dimensions")).Reason.Should().Be(Text.Get("inspector.ro.computed"));
        Row(vm, "Tag").Reason.Should().BeEmpty();

        vm.Registry.Execute("layer.new", new LayerNewArgs("Verrou")).Should().BeTrue();
        var layer = vm.Doc.All<LayerDefinition>().Single(l => l.Name == "Verrou");
        // un objet d'un calque verrouillé quitte la sélection (P14) : le motif se lit tant que la transaction n'est pas notifiée
        using (var tx = vm.Doc.Begin("test"))
        {
            tx.Update(layer with { Locked = true });
            tx.Update(vm.Doc.Get<SymbolInstance>(s.Id)! with { Layer = "Verrou" });
            vm.Properties.Refresh();
            vm.Properties.Rows.Should().NotBeEmpty().And.Contain(r => r.ReadOnly);
            Row(vm, "Tag").Reason.Should().Be(Text.Get("inspector.ro.locked"));
            Row(vm, Text.Get("panelvms.009")).Reason.Should().Be(Text.Get("inspector.ro.locked"));
        }
    }

    [Fact]
    public void Search_filters_on_label_and_value_and_section_state_is_remembered()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var a = Symbol(vm, 100, "K1");
        var b = Symbol(vm, 150, "K2");
        Select(vm, a);
        vm.Properties.Sections.Single(s => s.Id == "position").IsExpanded = true;
        vm.Properties.Sections.Single(s => s.Id == "general").IsExpanded = false;

        vm.Properties.SearchText = "dimensions";
        Ids(vm).Should().Equal("position");
        vm.Properties.Sections.Single().IsExpanded.Should().BeTrue();
        vm.Properties.SearchText = "k1";
        vm.Properties.Sections.SelectMany(s => s.VisibleRows).Select(r => r.Text).Should().OnlyContain(t => t.Contains("K1"));
        vm.Properties.SearchText = "";

        Select(vm, b);
        vm.Properties.Sections.Single(s => s.Id == "position").IsExpanded.Should().BeTrue();
        vm.Properties.Sections.Single(s => s.Id == "general").IsExpanded.Should().BeFalse();
    }

    // ---------- validation ----------

    [Fact]
    public void Invalid_input_keeps_the_text_shows_the_error_and_writes_nothing()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, "K1");
        Select(vm, s);
        var steps = vm.Doc.UndoHistory.Count;
        var revision = vm.Doc.Revision;
        var row = Row(vm, "Position");
        var original = row.Text;
        var notified = new List<string?>();
        row.ErrorsChanged += (_, e) => notified.Add(e.PropertyName);

        row.Draft = "n'importe quoi";
        vm.Doc.Revision.Should().Be(revision, "rien n'est appliqué pendant la frappe");
        row.Commit();

        row.Text.Should().Be("n'importe quoi");
        row.HasErrors.Should().BeTrue();
        ((INotifyDataErrorInfo)row).GetErrors(nameof(PropertyRow.Draft)).Cast<string>().Single().Should().NotBeNullOrWhiteSpace();
        notified.Should().Contain(nameof(PropertyRow.Draft));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.Doc.Revision.Should().Be(revision);

        row.Draft = "NaN ; 1";
        row.Commit();
        row.HasErrors.Should().BeTrue("coordonnée non finie refusée");
        vm.Doc.Revision.Should().Be(revision);

        row.Draft = original;
        row.HasErrors.Should().BeFalse();
        row.Draft = "130 ; 100";
        row.Commit();
        Row(vm, "Position").Should().BeSameAs(row, "la ligne (et son champ) est conservée pour la même cible");
        row.HasErrors.Should().BeFalse();
        vm.Doc.Get<SymbolInstance>(s.Id)!.Position.Should().Be(new Point2(130, 100));
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
    }

    [Fact]
    public void A_value_refused_by_a_service_is_reported_under_the_field()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var a = Symbol(vm, 100, "K1");
        Symbol(vm, 150, "K2");
        Select(vm, a);
        var steps = vm.Doc.UndoHistory.Count;
        var row = Row(vm, Text.Get("panelvms.009"));
        row.Text = "K2";
        row.HasErrors.Should().BeTrue();
        row.Error.Should().Contain("K2");
        row.Text.Should().Be("K2");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    // ---------- changement de sélection pendant la saisie ----------

    [Fact]
    public void A_pending_input_goes_to_the_original_entity_never_to_the_new_one()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var a = Symbol(vm, 100, "K1");
        var b = Symbol(vm, 150, "K2");
        Select(vm, a);
        Row(vm, "Tag").Draft = "K9";
        Select(vm, b);
        vm.Doc.Get<SymbolInstance>(a.Id)!.Tag.Should().Be("K9");
        vm.Doc.Get<SymbolInstance>(b.Id)!.Tag.Should().Be("K2");
        Row(vm, "Tag").Text.Should().Be("K2");
    }

    [Fact]
    public void A_pending_input_is_abandoned_when_the_original_entity_no_longer_exists()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var a = Symbol(vm, 100, "K1");
        var b = Symbol(vm, 150, "K2");
        Select(vm, a);
        var row = Row(vm, "Tag");
        row.Draft = "K9";
        Do(vm, tx => tx.Remove(a.Id));
        Select(vm, b);
        vm.Doc.Get(a.Id).Should().BeNull();
        vm.Doc.Get<SymbolInstance>(b.Id)!.Tag.Should().Be("K2");
        var steps = vm.Doc.UndoHistory.Count;
        row.Commit();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.Doc.Get<SymbolInstance>(b.Id)!.Tag.Should().Be("K2");
    }

    [Fact]
    public void A_pending_input_never_reaches_a_new_project()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.ActiveFolio!.Selection.Clear();
        var title = Text.Has("prop.Title", Text.French) ? Text.Get("prop.Title") : "Title";
        var row = Row(vm, title);
        row.Draft = "ancien";
        vm.Registry.Execute("file.new").Should().BeTrue();
        row.Commit();
        vm.Doc.Folios.Should().OnlyContain(f => f.Title != "ancien");
        vm.Folios.Count.Should().Be(vm.Doc.Folios.Count());
    }

    // ---------- sélection multiple ----------

    [Fact]
    public void Multiple_selection_edits_common_properties_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var a = Symbol(vm, 100, "K1");
        var b = Symbol(vm, 150, "K2");
        Do(vm, tx => tx.Update(b with { Mirror = true }));
        Select(vm, a, b);
        var mirror = Row(vm, "Mirror");
        mirror.Text.Should().Be(Text.Get("inspector.mixed"));
        Row(vm, "SymbolKey").ReadOnly.Should().BeTrue();
        (Row(vm, "Tag").ReadOnly, Row(vm, "Tag").Reason).Should().Be((true, Text.Get("inspector.ro.multi")));

        var steps = vm.Doc.UndoHistory.Count;
        mirror.Text = "true";
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<SymbolInstance>(a.Id)!.Mirror.Should().BeTrue();
        vm.Doc.Get<SymbolInstance>(b.Id)!.Mirror.Should().BeTrue();
        vm.Registry.Execute("edit.undo");
        vm.Doc.Get<SymbolInstance>(a.Id)!.Mirror.Should().BeFalse();
        vm.Doc.Get<SymbolInstance>(b.Id)!.Mirror.Should().BeTrue();
    }

    [Fact]
    public void Multiple_edition_is_all_or_nothing()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var coil = Symbol(vm, 100, "K1");
        // un renvoi n'a pas d'équipement : la fonction ne peut pas lui être attribuée
        var flag = Symbol(vm, 150, key: RealSymbols.OffPageOut);
        Select(vm, coil, flag);
        var revision = vm.Doc.Revision;
        var row = Row(vm, Text.Get("panelvms.007"));
        row.Text = "A1";
        row.HasErrors.Should().BeTrue();
        vm.Doc.Revision.Should().Be(revision);
        vm.Doc.Get<SymbolInstance>(coil.Id)!.Attributes.ContainsKey("function").Should().BeFalse();
        vm.Doc.Get<SymbolInstance>(coil.Id)!.ComponentId.Should().Be(coil.ComponentId);
        vm.Doc.InTransaction.Should().BeFalse();
    }

    // ---------- panneau ----------

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void The_panel_shows_collapsible_sections_and_the_error_under_the_field()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, "K1");
        Select(vm, s);
        var (headers, errorVisible, errorText, applied, stale) = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.PropsPane.IsActive = true;
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                var headers = Descendants<Expander>(win.Inspector).Count();
                var position = Descendants<TextBox>(win.Inspector).First(t => System.Windows.Automation.AutomationProperties.GetName(t) == "Tag");
                position.Text = "K7";
                var pendingNotApplied = vm.Doc.Get<SymbolInstance>(s.Id)!.Tag == "K1";
                Row(vm, "Tag").Commit();
                var applied = pendingNotApplied && vm.Doc.Get<SymbolInstance>(s.Id)!.Tag == "K7";

                var component = Descendants<TextBox>(win.Inspector).First(t => System.Windows.Automation.AutomationProperties.GetName(t) == Text.Get("panelvms.009"));
                component.Text = "";
                Row(vm, Text.Get("panelvms.009")).Commit();
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                var error = Descendants<TextBlock>(win.Inspector).Where(t => t.Name == "ErrorText" && t.IsVisible).ToList();
                var found = ThemeAudit.FindStaleBrushes(win, vm.Tokens).Select(x => x.ToString()).ToList();
                return (headers, error.Count, component.Text, applied, found);
            }
            finally { win.Close(); }
        });
        headers.Should().Be(5);
        applied.Should().BeTrue();
        errorVisible.Should().Be(1);
        errorText.Should().BeEmpty("le texte saisi est conservé");
        stale.Should().BeEmpty();
    }
}
