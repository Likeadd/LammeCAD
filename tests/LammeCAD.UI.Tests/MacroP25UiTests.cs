using System.Globalization;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P25 : macro multi-folios depuis une sélection par folio, fantôme « +N folios », libellés de broches par instance (inspecteur, anomalies).</summary>
public class MacroP25UiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm();
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    private static SymbolInstance Add(MainViewModel vm, EntityId folio, string key, double x, double y)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = vm.Doc.Begin("s");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    private static void Click(FolioViewModel f, double x, double y)
    {
        f.PointerMove(new Point2(x, y), ModifierKeys.None);
        f.PointerDown(new Point2(x, y), ModifierKeys.None);
        f.PointerUp(new Point2(x, y), ModifierKeys.None);
    }

    [Fact]
    public void New_commands_exist_in_both_languages_and_follow_the_stored_selections()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in new[] { "macro.sources.add", "macro.sources.clear", "macro.create.sources" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("fr")).Should().NotBe("cmd." + id);
        }
        foreach (var key in new[] { "p25.ghost.more", "p25.pin.label", "p25.pin.label.invalid", "p25.sources.added" })
        {
            Text.Get(key, CultureInfo.GetCultureInfo("en")).Should().NotBe(key);
            Text.Get(key, CultureInfo.GetCultureInfo("fr")).Should().NotBe(key);
        }
        vm.Registry.CanExecute("macro.create.sources").Should().BeFalse("aucune sélection mémorisée");
    }

    [Fact]
    public void Selections_of_several_sheets_make_a_multi_sheet_macro_in_the_order_they_were_added()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var f2 = new FolioService(vm.Doc).Insert(f.FolioId, true, "Suite").Id;
        var a1 = Add(vm, f.FolioId, "iec.coil.contactor", 50, 50);
        Add(vm, f.FolioId, "iec.signal.lamp", 120, 50);   // non retenu
        var b1 = Add(vm, f2, "iec.signal.lamp", 80, 80);

        var v2 = vm.Folios.Single(x => x.FolioId == f2);
        vm.ActiveFolio = v2;
        v2.Selection.Set(new[] { b1.Id });
        vm.Registry.Execute("macro.sources.add").Should().BeTrue();
        vm.ActiveFolio = f;
        f.Selection.Set(new[] { a1.Id });
        vm.Registry.Execute("macro.sources.add");
        vm.MacroSources.Select(s => s.Folio).Should().Equal(new[] { f2, f.FolioId }, "ordre d'ajout : le premier ajouté est la page 1");

        // même folio : sa sélection est remplacée, sa place conservée
        vm.ActiveFolio = v2;
        v2.Selection.Set(new[] { b1.Id });
        vm.Registry.Execute("macro.sources.add");
        vm.MacroSources.Should().HaveCount(2);

        vm.Registry.Execute("macro.create.sources", new MacroSourcesArgs("Deux pages", "Essais", "d", InProject: true)).Should().BeTrue();
        var stored = vm.ProjectMacros.Load("Deux pages");
        stored.IsOk.Should().BeTrue(stored.Error);
        stored.Value!.Pages.Select(p => p.Folio).Should().Equal(new[] { f2, f.FolioId });
        stored.Value.Fragment.Items.Should().HaveCount(2, "seuls les éléments sélectionnés");
        vm.MacroSources.Should().BeEmpty("mémoire vidée après la création");
    }

    [Fact]
    public void A_refused_creation_keeps_the_stored_selections_and_clear_empties_them()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var a = Add(vm, f.FolioId, "iec.coil.contactor", 50, 50);
        f.Selection.Set(new[] { a.Id });
        vm.Registry.Execute("macro.sources.add");
        vm.Registry.Execute("macro.create.sources", new MacroSourcesArgs("", InProject: true));
        vm.Doc.All<ProjectMacro>().Should().BeEmpty();
        vm.MacroSources.Should().HaveCount(1, "refus : rien n'est perdu");
        vm.Registry.Execute("macro.sources.clear");
        vm.MacroSources.Should().BeEmpty();
    }

    [Fact]
    public void Multi_sheet_ghost_shows_page_one_only_with_a_label_and_the_pose_stays_unchanged()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var f2 = new FolioService(vm.Doc).Insert(f.FolioId, true, "Suite").Id;
        Add(vm, f.FolioId, "iec.coil.contactor", 50, 50);
        Add(vm, f2, "iec.signal.lamp", 80, 80);
        Add(vm, f2, "iec.signal.lamp", 120, 80);
        vm.Registry.Execute("macro.create.folios", new MacroFoliosArgs("Deux", "1-2", InProject: true));
        vm.ActiveFolio = f;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs("Deux", new Dictionary<string, string>()));
        var tool = f.Tool.Should().BeOfType<PasteTool>().Subject;
        tool.PreviewLabel.Should().BeNull("fantôme absent tant que le pointeur n'est pas entré");
        f.PointerMove(new Point2(200, 100), ModifierKeys.None);
        tool.PreviewLabel.Should().Be(Text.Format("p25.ghost.more", 1));
        tool.PreviewLabelAt.Should().NotBeNull();
        tool.Preview.Should().HaveCount(1, "page 1 seule : un seul élément (la bobine), pas les lampes de la page 2");
        Click(f, 200, 100);
        vm.Doc.Folios.Should().HaveCount(3, "la pose crée toujours les folios suivants");
        tool.PreviewLabel.Should().BeNull("outil terminé");
    }

    [Fact]
    public void A_single_sheet_macro_ghost_has_no_label()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var a = Add(vm, f.FolioId, "iec.coil.contactor", 50, 50);
        f.Selection.Set(new[] { a.Id });
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Seul", InProject: true));
        vm.Registry.Execute("macro.insert", new MacroInsertArgs("Seul", new Dictionary<string, string>()));
        var tool = f.Tool.Should().BeOfType<PasteTool>().Subject;
        f.PointerMove(new Point2(200, 100), ModifierKeys.None);
        tool.PreviewLabel.Should().BeNull();
    }

    // ---------- libellés de broches par instance ----------

    private static (SymbolInstance Sym, string Pin, string DefLabel) Contact(MainViewModel vm)
    {
        var s = Add(vm, vm.ActiveFolio!.FolioId, "iec.contact.no", 100, 100);
        var pin = vm.Catalog.Find(s.SymbolKey)!.ConnectionPoints.First();
        return (s, pin.Id, pin.Label);
    }

    [Fact]
    public void The_inspector_shows_and_edits_the_pin_label_of_the_instance_without_touching_the_definition()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (s, pin, defLabel) = Contact(vm);
        vm.ActiveFolio!.Selection.Set(new[] { s.Id });
        var name = Text.Format("p25.pin.label", pin);
        var row = vm.Properties.Rows.Single(r => r.Name == name);
        row.ReadOnly.Should().BeFalse();
        row.Text.Should().Be(defLabel);

        int steps = vm.Doc.UndoHistory.Count;
        row.Text = "23";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes[PinLabelOverrides.Prefix + pin].Should().Be("23");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Catalog.Find(s.SymbolKey)!.Pin(pin)!.Label.Should().Be(defLabel, "définition inchangée");
        vm.Properties.Rows.Select(r => r.Name).Should().NotContain(PinLabelOverrides.Prefix + pin, "pas de ligne d'attribut brute en double");
        vm.Properties.Rows.Single(r => r.Name == name).Text.Should().Be("23");
        vm.Properties.Rows.Should().Contain(r => r.Name == Text.Format("inspector.pin", "23"), "la ligne de potentiel porte le libellé de l'instance");

        vm.Properties.Rows.Single(r => r.Name == name).Text = "";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes.ContainsKey(PinLabelOverrides.Prefix + pin).Should().BeFalse("vide = surcharge retirée");
        vm.Properties.Rows.Single(r => r.Name == name).Text.Should().Be(defLabel);
    }

    [Fact]
    public void An_invalid_pin_label_is_refused_with_a_visible_error_and_nothing_is_written()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (s, pin, _) = Contact(vm);
        vm.ActiveFolio!.Selection.Set(new[] { s.Id });
        var row = vm.Properties.Rows.Single(r => r.Name == Text.Format("p25.pin.label", pin));
        int steps = vm.Doc.UndoHistory.Count;
        row.Text = new string('9', PinLabelOverrides.MaxLabel + 1);
        row.HasErrors.Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes.ContainsKey(PinLabelOverrides.Prefix + pin).Should().BeFalse();
    }

    [Fact]
    public void Issue_rows_name_the_pin_with_the_instance_label()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (s, pin, defLabel) = Contact(vm);
        var issue = new Issue(IssueKind.UnconnectedPin, vm.ActiveFolio!.FolioId, new NodeRef(s.Id, pin), "");
        var before = IssueRow.From(issue, vm.Doc, vm.Catalog).Subject;
        using (var tx = vm.Doc.Begin("l"))
        {
            tx.Update(PinLabelOverrides.With(s, new[] { new KeyValuePair<string, string>(pin, "43") }));
            tx.Commit();
        }
        var after = IssueRow.From(issue, vm.Doc, vm.Catalog).Subject;
        after.Should().Contain("43").And.NotBe(before);
        if (defLabel.Length > 0) after.Should().NotContain(defLabel);
    }
}
