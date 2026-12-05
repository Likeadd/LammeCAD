using LammeCAD.Application.Appearance;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

internal static class Helpers
{
    public const string Sym = "t.sym";

    public static InMemorySymbolCatalog Catalog() => new(new[]
    {
        new SymbolDefinition
        {
            Key = Sym, Name = "Test",
            Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -5), new Point2(5, 5)) }),
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A", Label = "A1", Position = new Point2(0, -10) }, new ConnectionPoint { Id = "B", Position = new Point2(5, 10) }),
        },
    });

    public static T Add<T>(this MainViewModel vm, T e) where T : Entity
    {
        using var tx = vm.Doc.Begin("add");
        tx.Add(e);
        tx.Commit();
        return e;
    }

    public static SymbolInstance AddSymbol(this MainViewModel vm, EntityId folio, double x, double y, string tag = "")
        => vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = Sym, Position = new Point2(x, y), Tag = tag });

    public static Wire AddWire(this MainViewModel vm, EntityId folio, params (double X, double Y)[] pts)
        => vm.Add(new Wire { Id = EntityId.New(), FolioId = folio, Points = new ValueList<Point2>(pts.Select(p => new Point2(p.X, p.Y))) });
}

public class FileTests
{
    [Fact]
    public void New_project_has_one_folio_is_clean_and_titled()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Folios.Should().HaveCount(1);
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[0]);
        vm.IsModified.Should().BeFalse();
        vm.Title.Should().Be("Nouveau projet — LammeCAD");
        vm.Issues.Should().BeEmpty();
        vm.CurrentPath.Should().BeNull();
    }

    [Fact]
    public void SaveAs_then_open_in_a_new_session_round_trips_the_whole_document()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project() };
        var vm = rig.Vm(ui);
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!.FolioId;
        vm.AddSymbol(f, 100, 100, "K1");
        vm.AddWire(f, (105, 110), (105, 140));
        vm.Registry.Execute("folio.add");
        vm.IsModified.Should().BeTrue();
        vm.Title.Should().StartWith("*");

        vm.Registry.Execute("file.save").Should().BeTrue();
        File.Exists(rig.Project()).Should().BeTrue();
        vm.IsModified.Should().BeFalse();
        vm.Title.Should().Be("p.vcad — LammeCAD");
        vm.CurrentPath.Should().Be(rig.Project());
        File.Exists(rig.Project() + ".lock").Should().BeTrue("le verrou est tenu pendant la session");
        var expected = vm.Doc.Entities.OrderBy(e => e.Id.Value).ToList();
        vm.Shutdown();

        var vm2 = rig.Vm();
        vm2.Open(rig.Project());
        vm2.Doc.Entities.OrderBy(e => e.Id.Value).Should().Equal(expected);
        vm2.Folios.Should().HaveCount(2);
        vm2.IsModified.Should().BeFalse();
        vm2.CurrentPath.Should().Be(rig.Project());
    }

    [Fact]
    public void Save_again_writes_to_the_same_path_without_asking_again()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project() };
        var vm = rig.Vm(ui);
        vm.Save().Should().BeTrue();
        ui.SaveFile = null;                                  // un second sélecteur annulerait l'enregistrement
        vm.Registry.Execute("folio.add");
        vm.Save().Should().BeTrue();
        vm.IsModified.Should().BeFalse();
        var vm2 = rig.Vm();
        vm.Shutdown();
        vm2.Open(rig.Project());
        vm2.Folios.Should().HaveCount(2);
    }

    [Fact]
    public void SaveAs_cancelled_keeps_the_project_modified_and_unsaved()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { SaveFile = null });
        vm.Registry.Execute("folio.add");
        vm.Save().Should().BeFalse();
        vm.IsModified.Should().BeTrue();
        vm.CurrentPath.Should().BeNull();
    }

    [Fact]
    public void Save_failure_is_reported_and_leaves_state_unchanged()
    {
        using var rig = new Rig();
        File.WriteAllText(rig.Project("blocker"), "x");
        var ui = new FakeUi { SaveFile = Path.Combine(rig.Project("blocker"), "p.vcad") };   // le « dossier » parent est un fichier
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Save().Should().BeFalse();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") || m.StartsWith("error:"));
        vm.CurrentPath.Should().BeNull();
        vm.IsModified.Should().BeTrue();
    }

    [Fact]
    public void Open_missing_file_warns_without_asking_to_save_first()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Open(rig.Project("absent.vcad"));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains("introuvable"));
        ui.Questions.Should().Be(0);
        vm.Folios.Should().HaveCount(2);
    }

    [Fact]
    public void Open_corrupt_file_reports_error_keeps_current_project_and_releases_the_lock()
    {
        using var rig = new Rig();
        File.WriteAllText(rig.Project("bad.vcad"), "pas du sqlite");
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Open(rig.Project("bad.vcad"));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("error:"));
        vm.CurrentPath.Should().BeNull();
        File.Exists(rig.Project("bad.vcad") + ".lock").Should().BeFalse();
        vm.Settings.RecentProjects.Should().BeEmpty();
    }

    [Fact]
    public void Open_a_project_already_open_elsewhere_proposes_read_only_and_opens_nothing_when_declined()
    {
        using var rig = new Rig();
        var a = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        a.Save().Should().BeTrue();
        var ui = new FakeUi { YesNo = false };
        var b = rig.Vm(ui);
        b.Open(rig.Project());
        ui.Questions.Should().Be(1, "lecture seule proposée");
        b.CurrentPath.Should().BeNull();
        b.IsReadOnly.Should().BeFalse();
    }

    [Fact]
    public void Open_via_command_with_picker_when_modified_asks_and_honours_cancel_and_no()
    {
        using var rig = new Rig();
        var seed = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        seed.Save();
        seed.Shutdown();

        var ui = new FakeUi { OpenFile = rig.Project(), YesNoCancel = null };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("file.open");
        ui.Questions.Should().Be(1);
        vm.CurrentPath.Should().BeNull("annuler = on reste sur le projet modifié");
        vm.Folios.Should().HaveCount(2);

        ui.YesNoCancel = false;                              // « non » = abandonner les modifications
        vm.Registry.Execute("file.open");
        vm.CurrentPath.Should().Be(rig.Project());
        vm.Folios.Should().HaveCount(1);
    }

    [Fact]
    public void New_project_when_modified_with_yes_saves_first_and_cancel_keeps_everything()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project(), YesNoCancel = null };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("file.new");
        vm.Folios.Should().HaveCount(2);
        ui.YesNoCancel = true;
        vm.Registry.Execute("file.new");
        File.Exists(rig.Project()).Should().BeTrue("« oui » enregistre avant de remplacer");
        vm.Folios.Should().HaveCount(1);
        vm.CurrentPath.Should().BeNull();
        vm.IsModified.Should().BeFalse();
    }

    [Fact]
    public void Recent_projects_are_tracked_persisted_and_feed_the_jump_list()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project() };
        var vm = rig.Vm(ui);
        vm.Save();
        vm.RecentProjects.Should().Equal(Path.GetFullPath(rig.Project()));
        ui.JumpLists.Last().Should().Equal(Path.GetFullPath(rig.Project()));
        vm.Shutdown();
        rig.Vm().RecentProjects.Should().Equal(Path.GetFullPath(rig.Project()));
    }

    [Fact]
    public void Startup_with_argument_opens_that_file()
    {
        using var rig = new Rig();
        var seed = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        seed.Registry.Execute("folio.add");
        seed.Save();
        seed.Shutdown();
        var vm = rig.Vm();
        vm.Startup(rig.Project());
        vm.Folios.Should().HaveCount(2);
    }

    [Fact]
    public void File_association_command_reports_success_and_failure()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("tools.register-file-association");
        ui.Association.Should().NotBeNull();
        ui.Messages.Last().Should().StartWith("info:");
        ui.AssociationFails = true;
        vm.Registry.Execute("tools.register-file-association");
        ui.Messages.Last().Should().StartWith("warn:");
    }
}

public class RecoveryTests
{
    [Fact]
    public void Crash_then_restart_offers_the_untitled_copy_and_restores_it_as_modified()
    {
        using var rig = new Rig();
        var a = rig.Vm();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.AbandonWithoutCleanup();                           // arrêt brutal : pas de Discard

        var ui = new FakeUi { YesNo = true };
        var b = rig.Vm(ui);
        b.Startup(null);
        ui.Questions.Should().Be(1);
        b.Folios.Should().HaveCount(2);
        b.IsModified.Should().BeTrue("une copie récupérée doit être enregistrée");
        b.CurrentPath.Should().BeNull();
        ui.SaveFile = rig.Project();
        b.Save().Should().BeTrue();
        b.IsModified.Should().BeFalse();
        rig.Vm().Startup(null);                              // plus rien à proposer
    }

    [Fact]
    public void Declining_recovery_discards_the_copy()
    {
        using var rig = new Rig();
        var a = rig.Vm();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.AbandonWithoutCleanup();

        var ui = new FakeUi { YesNo = false };
        var b = rig.Vm(ui);
        b.Startup(null);
        b.Folios.Should().HaveCount(1);
        var c = rig.Vm(ui);
        c.Startup(null);
        ui.Questions.Should().Be(1, "la copie refusée n'est plus proposée");
    }

    [Fact]
    public void Crash_of_a_saved_project_restores_the_newer_copy_under_the_original_path()
    {
        using var rig = new Rig();
        var a = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        a.Save();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.AbandonWithoutCleanup();

        var b = rig.Vm(new FakeUi { YesNo = true });
        b.Startup(null);
        b.Folios.Should().HaveCount(2, "la copie est plus récente que le fichier enregistré (1 folio)");
        b.CurrentPath.Should().Be(rig.Project());
        b.IsModified.Should().BeTrue();
    }

    [Fact]
    public void Autosave_does_nothing_when_the_project_is_clean()
    {
        using var rig = new Rig();
        var a = rig.Vm();
        a.AutosaveNow();
        a.AbandonWithoutCleanup();
        var ui = new FakeUi();
        rig.Vm(ui).Startup(null);
        ui.Questions.Should().Be(0);
    }

    [Fact]
    public void Clean_shutdown_removes_the_recovery_copy()
    {
        using var rig = new Rig();
        var a = rig.Vm();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.Shutdown();
        var ui = new FakeUi();
        rig.Vm(ui).Startup(null);
        ui.Questions.Should().Be(0);
    }
}

public class EditingTests
{
    [Fact]
    public void Undo_redo_through_registry_commands_follow_document_state()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.CanExecute("edit.undo").Should().BeFalse();
        vm.Registry.Execute("edit.undo").Should().BeFalse("rien à annuler");
        vm.Registry.Execute("folio.add");
        vm.Folios.Should().HaveCount(2);
        vm.Registry.CanExecute("edit.undo").Should().BeTrue();
        vm.Registry.Execute("edit.undo");
        vm.Folios.Should().HaveCount(1);
        vm.IsModified.Should().BeFalse("revenir à l'état d'origine par annulation = propre");
        vm.Registry.CanExecute("edit.redo").Should().BeTrue();
        vm.Registry.Execute("edit.redo");
        vm.Folios.Should().HaveCount(2);
        vm.IsModified.Should().BeTrue();
        vm.Registry.CanExecute("edit.redo").Should().BeFalse();
    }

    [Fact]
    public void Folio_add_rename_renumber_delete()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "Puissance" };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Folios.Select(f => f.Title).Should().Equal("1 - Folio 1", "2 - Folio 2");
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[1], "le nouveau folio devient actif");

        vm.Registry.Execute("folio.rename");
        vm.Folios[1].Title.Should().Be("2 - Puissance");
        ui.Prompt = "  ";
        vm.Registry.Execute("folio.rename");
        vm.Folios[1].Name.Should().Be("Puissance", "un nom blanc est refusé");

        vm.Registry.CanExecute("folio.delete").Should().BeTrue();
        ui.YesNo = false;
        vm.Registry.Execute("folio.delete");
        vm.Folios.Should().HaveCount(2);
        ui.YesNo = true;
        vm.Registry.Execute("folio.delete");
        vm.Folios.Should().HaveCount(1);
        vm.Registry.CanExecute("folio.delete").Should().BeFalse("le dernier folio ne se supprime pas");

        vm.Registry.Execute("edit.undo");
        vm.Folios.Should().HaveCount(2);
        vm.Registry.Execute("edit.undo");                    // annule le renommage
        vm.Folios[1].Name.Should().Be("Folio 2");
    }

    [Fact]
    public void Deleting_a_folio_removes_its_entities_and_its_issues_and_undo_restores_them()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNo = true });
        vm.UseCatalog(Helpers.Catalog());
        vm.Registry.Execute("folio.add");
        var f2 = vm.ActiveFolio!.FolioId;
        vm.AddSymbol(f2, 100, 100);
        vm.Issues.Should().NotBeEmpty();
        vm.Registry.Execute("folio.delete");
        vm.Issues.Should().BeEmpty();
        vm.Registry.Execute("edit.undo");
        vm.Issues.Should().NotBeEmpty();
    }

    [Fact]
    public void Renumber_folios_makes_numbers_contiguous()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("folio.add");
        var middle = vm.Doc.Folios.ElementAt(1);
        using (var tx = vm.Doc.Begin("x")) { tx.Update(middle with { Number = 9 }); tx.Commit(); }
        vm.Registry.Execute("folio.renumber");
        vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void Folio_cycling_wraps_around()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.CanExecute("window.folio.next").Should().BeFalse();
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("folio.add");
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[2]);
        vm.Registry.Execute("window.folio.next");
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[0]);
        vm.Registry.Execute("window.folio.previous");
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[2]);
    }

    [Fact]
    public void Select_all_and_delete_selection_are_one_undo_step()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!.FolioId;
        vm.AddWire(f, (10, 10), (50, 10));
        vm.AddWire(f, (10, 20), (50, 20));
        vm.Registry.CanExecute("edit.delete").Should().BeFalse();
        vm.Registry.Execute("edit.select.all");
        vm.ActiveFolio!.Selection.Count.Should().Be(2);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("edit.delete");
        vm.Doc.EntitiesOf(f).Should().BeEmpty();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Registry.Execute("edit.undo");
        vm.Doc.EntitiesOf(f).Should().HaveCount(2);
    }

    [Fact]
    public void Tool_commands_switch_the_active_tool_and_escape_returns_to_selection()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        f.Tool.Should().BeOfType<SelectTool>();
        vm.Registry.Execute("draw.wire");
        f.Tool.Should().BeOfType<WireTool>();
        f.ToolName.Should().Be(f.Tool.Name);
        vm.Registry.Execute("draw.line"); f.Tool.Should().BeOfType<LineTool>();
        vm.Registry.Execute("draw.rect"); f.Tool.Should().BeOfType<RectTool>();
        vm.Registry.Execute("draw.circle"); f.Tool.Should().BeOfType<CircleTool>();
        vm.Registry.Execute("draw.arc"); f.Tool.Should().BeOfType<ArcTool>();
        vm.Registry.Execute("draw.polyline"); f.Tool.Should().BeOfType<PolylineTool>();
        vm.Registry.Execute("draw.text"); f.Tool.Should().BeOfType<TextTool>();
        vm.HandleToolKey("Escape").Should().BeTrue();
        f.Tool.Should().BeOfType<SelectTool>();
        vm.HandleToolKey("F9").Should().BeFalse();
        vm.Registry.Execute("draw.wire");
        vm.Registry.Execute("draw.select");
        f.Tool.Should().BeOfType<SelectTool>();
    }

    [Fact]
    public void Insert_symbol_needs_a_known_key_otherwise_it_shows_the_library()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        int shown = 0; vm.ShowLibraryRequested += () => shown++;
        vm.Registry.Execute("symbol.insert");
        shown.Should().Be(1);
        vm.Registry.Execute("symbol.insert", "inconnu");
        shown.Should().Be(2);
        vm.UseCatalog(Helpers.Catalog());
        vm.Registry.Execute("symbol.insert", Helpers.Sym);
        vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>();
    }

    [Fact]
    public void Pointer_events_drive_the_wire_tool_end_to_end_and_potentials_follow()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        var sym = vm.AddSymbol(f.FolioId, 100, 100);
        vm.Registry.Execute("draw.wire");
        f.PointerMove(new Point2(105, 110), System.Windows.Input.ModifierKeys.None);
        f.PointerDown(new Point2(105, 110), System.Windows.Input.ModifierKeys.None);
        f.PointerUp(new Point2(105, 110), System.Windows.Input.ModifierKeys.None);
        f.PointerMove(new Point2(105, 140), System.Windows.Input.ModifierKeys.None);
        f.PointerDown(new Point2(105, 140), System.Windows.Input.ModifierKeys.None);
        f.PointerUp(new Point2(105, 140), System.Windows.Input.ModifierKeys.None);
        f.SendKey(ToolKey.Enter);
        vm.Doc.EntitiesOf(f.FolioId).OfType<Wire>().Should().HaveCount(1);
        vm.Issues.Should().NotContain(i => i.Kind == IssueKind.UnconnectedPin && i.Target == sym.Id && i.Subject.EndsWith("B"));
        vm.Issues.Should().Contain(i => i.Kind == IssueKind.UnconnectedPin && i.Subject.EndsWith("A1"), "la broche A (libellé A1) n'est pas câblée");
    }

    [Fact]
    public void Properties_panel_edits_by_transaction_and_reports_bad_input()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        var s = vm.AddSymbol(f.FolioId, 100, 100, "K1");
        f.Selection.Set(new[] { s.Id });
        var tag = vm.Properties.Rows.Single(r => r.Name == "Tag");
        tag.ReadOnly.Should().BeFalse();
        tag.Text = "K2";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("K2");
        vm.Doc.UndoName.Should().Be("Modifier Tag");
        vm.Properties.Rows.Single(r => r.Name == "SymbolKey").ReadOnly.Should().BeTrue();

        var pos = vm.Properties.Rows.Single(r => r.Name == "Position");
        int log = vm.Results.Count;
        pos.Text = "pas un point";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Position.Should().Be(new Point2(100, 100));
        vm.Results.Count.Should().Be(log + 1, "l'erreur est journalisée");
        vm.Properties.Rows.Single(r => r.Name == "Position").Text = "120,5 ; 80";
        vm.Doc.Get<SymbolInstance>(s.Id)!.Position.Should().Be(new Point2(120.5, 80));
    }

    [Fact]
    public void Rendering_a_folio_to_an_offscreen_bitmap_uses_theme_and_stores_view_size()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        using var bmp = new SKBitmap(400, 300);
        using (var canvas = new SKCanvas(bmp)) f.Render(canvas, 400, 300);
        f.ViewWidth.Should().Be(400);
        bmp.GetPixel(2, 2).Should().Be(Theme.Light.Background);
        vm.Registry.Execute("view.theme.toggle");
        using (var canvas = new SKCanvas(bmp)) f.Render(canvas, 400, 300);
        bmp.GetPixel(2, 2).Should().Be(AppThemes.Dark.Background, "palette sombre de l'interface");
        f.ZoomBy(1.25);
        vm.Registry.Execute("view.zoom.in"); vm.Registry.Execute("view.zoom.out"); vm.Registry.Execute("view.zoom.fit");
    }
}

public class ThemeAndShortcutTests
{
    [Fact]
    public void Theme_toggle_updates_render_options_raises_event_and_persists_in_ui_json()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.IsDark.Should().BeFalse();
        int raised = 0; vm.ThemeChanged += () => raised++;
        vm.Registry.Execute("view.theme.toggle");
        vm.IsDark.Should().BeTrue();
        vm.Options.Theme.Should().Be(AppThemes.Dark);
        raised.Should().Be(1);
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeTrue();
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Dark);

        var vm2 = rig.Vm();
        vm2.IsDark.Should().BeTrue("le thème est restauré au démarrage");
        vm2.Options.Theme.Should().Be(AppThemes.Dark);
        vm2.Registry.Execute("view.theme.toggle");
        vm2.Registry.Execute("view.theme.toggle");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.System);
        vm2.Registry.Execute("view.theme.toggle");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Light);
    }

    [Fact]
    public void Corrupt_or_missing_ui_json_falls_back_to_light()
    {
        using var rig = new Rig();
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Light);
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(UiSettings.FilePath(rig.UiDir), "{ pas du json");
        rig.Vm().IsDark.Should().BeFalse();
    }

    [Fact]
    public void Theme_save_failure_does_not_break_the_toggle()
    {
        using var rig = new Rig();
        File.WriteAllText(rig.UiDir, "un fichier à la place du dossier");
        var vm = rig.Vm();
        vm.Registry.Execute("view.theme.toggle");
        vm.IsDark.Should().BeTrue();
        vm.Results.Should().Contain(m => m.Contains("Thème non enregistré"));
    }

    [Fact]
    public void Command_palette_search_finds_commands_by_title_id_and_menu_and_runs_the_chosen_one()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Search("rect").Select(d => d.Id).Should().Contain("draw.rect");
        vm.Registry.Search("thème").Select(d => d.Id).Should().BeEquivalentTo("view.theme.toggle", "appearance.interface.set", "appearance.folio.set",
            "appearance.theme.save", "appearance.theme.apply", "appearance.theme.import", "appearance.theme.export", "appearance.theme.delete");
        vm.Registry.Search("zoom ét").Select(d => d.Id).Should().Equal("view.zoom.fit");
        vm.Registry.Search("introuvable-xyz").Should().BeEmpty();
        vm.Registry.Search("").Count.Should().BeGreaterThan(20);
        vm.Registry.Search("fichier").Select(d => d.Id).Should().Contain(new[] { "file.new", "file.open", "file.save" });

        ui.ChosenCommand = "folio.add";
        vm.Registry.Execute("tools.command-palette");
        vm.Folios.Should().HaveCount(2);
        ui.ChosenCommand = null;
        vm.Registry.Execute("tools.command-palette");
        vm.Folios.Should().HaveCount(2);
    }

    [Fact]
    public void Shortcut_override_is_persisted_reloaded_and_shown_as_typed()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.SetShortcut("draw.rect", "Ctrl+Shift+R").Should().BeNull();
        vm.Registry.ShortcutOf("draw.rect").Should().Be("Ctrl+Shift+R", "affichage dans les menus et infobulles");
        vm.Registry.CommandFor("shift+ctrl+r").Should().Be("draw.rect");
        File.ReadAllText(Path.Combine(rig.Settings, "settings.json")).Should().Contain("draw.rect");

        var vm2 = rig.Vm();
        vm2.Registry.ShortcutOf("draw.rect").Should().Be("Ctrl+Shift+R");
        vm2.Registry.CommandFor("Ctrl+Shift+R").Should().Be("draw.rect");
    }

    [Fact]
    public void Shortcut_conflict_is_reported_and_reset_restores_defaults()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.SetShortcut("draw.rect", "Ctrl+S").Should().Be("file.save");
        vm.Registry.ResetShortcuts();
        vm.Registry.ShortcutOf("draw.rect").Should().BeNull();
        vm.Registry.ShortcutOf("file.save").Should().Be("Ctrl+S");
        File.ReadAllText(Path.Combine(rig.Settings, "settings.json")).Should().NotContain("draw.rect");
    }

    [Fact]
    public void Shortcut_profile_export_import_round_trip_ignores_unknown_commands_and_survives_garbage()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = Path.Combine(rig.Root, "profile.json") };
        var a = rig.Vm(ui);
        a.Registry.SetShortcut("draw.circle", "Ctrl+Alt+C");
        a.Registry.SetShortcut("draw.line", "");             // retrait
        a.Registry.Execute("tools.shortcuts.export");
        File.Exists(ui.SaveFile).Should().BeTrue();

        File.WriteAllText(ui.SaveFile, File.ReadAllText(ui.SaveFile).Replace("{", "{ \"cmd.inconnue\": \"F12\","));
        var ui2 = new FakeUi { OpenFile = ui.SaveFile };
        var b = new Rig();
        try
        {
            var vb = b.Vm(ui2);
            vb.Registry.Execute("tools.shortcuts.import");
            vb.Registry.ShortcutOf("draw.circle").Should().Be("Ctrl+Alt+C");
            vb.Registry.ShortcutOf("draw.line").Should().BeNull();
            vb.Results.Last().Should().Contain("cmd.inconnue");

            File.WriteAllText(ui2.OpenFile!, "pas du json");
            vb.Registry.Execute("tools.shortcuts.import");
            ui2.Messages.Should().ContainSingle(m => m.StartsWith("error:"));
            vb.Registry.ShortcutOf("draw.circle").Should().Be("Ctrl+Alt+C");
        }
        finally { b.Dispose(); }
    }

    [Fact]
    public void Shortcut_editor_and_about_go_through_the_ui_service()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("env.shortcuts.config");
        ui.ShortcutEditors.Should().Be(1);
        vm.Registry.Execute("help.about");
        ui.Messages.Should().ContainSingle(m => m.StartsWith("info:") && m.Contains("LammeCAD"));
    }

    [Fact]
    public void Registry_commands_adapt_to_ICommand()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var undo = vm.Cmd["edit.undo"];
        undo.CanExecute(null).Should().BeFalse();
        vm.Registry.Execute("folio.add");
        undo.CanExecute(null).Should().BeTrue();
        undo.Execute(null);
        vm.Folios.Should().HaveCount(1);
        vm.Cmd["edit.undo"].Should().BeSameAs(undo);
    }

    [Fact]
    public void AppSettings_recent_list_is_deduplicated_bounded_and_survives_corruption()
    {
        using var rig = new Rig();
        var s = new LammeCAD.Infrastructure.Settings.AppSettings();
        for (int i = 0; i < 15; i++) s.AddRecent(rig.Project($"p{i}.vcad"));
        s.AddRecent(rig.Project("p14.vcad").ToUpperInvariant());
        s.RecentProjects.Should().HaveCount(10);
        s.RecentProjects[0].Should().Be(Path.GetFullPath(rig.Project("p14.vcad").ToUpperInvariant()));
        s.RecentProjects.Count(p => p.Equals(rig.Project("p14.vcad"), StringComparison.OrdinalIgnoreCase)).Should().Be(1);
        s.Save(rig.Settings);
        LammeCAD.Infrastructure.Settings.AppSettings.Load(rig.Settings).RecentProjects.Should().Equal(s.RecentProjects);
        File.WriteAllText(Path.Combine(rig.Settings, "settings.json"), "{ cassé");
        LammeCAD.Infrastructure.Settings.AppSettings.Load(rig.Settings).RecentProjects.Should().BeEmpty();
    }
}

public class ResultsPanelTests
{
    [Fact]
    public void Issues_list_shows_kind_subject_and_folio_and_follows_edits()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!.FolioId;
        var s = vm.AddSymbol(f, 100, 100, "K1");
        vm.Issues.Should().HaveCount(2);
        vm.IssueSummary.Should().Be("Anomalies (2)");
        var rowA = vm.Issues.Single(i => i.Subject == "K1 / broche A1");
        rowA.KindText.Should().Be("Broche non connectée");
        rowA.FolioText.Should().Be("1 - Folio 1");
        rowA.Target.Should().Be(s.Id);
        vm.Issues.Should().Contain(i => i.Subject == "K1 / broche B");

        vm.AddWire(f, (105, 110), (105, 140));
        vm.Issues.Should().Contain(i => i.Kind == IssueKind.FloatingWire == false);
        vm.Issues.Should().NotContain(i => i.Subject == "K1 / broche B");
        vm.Issues.Should().Contain(i => i.Subject == "K1 / broche A1");

        vm.Registry.Execute("edit.undo");
        vm.Issues.Should().Contain(i => i.Subject == "K1 / broche B");
        vm.Options.Potentials.Should().BeSameAs(vm.Potentials.Result);
    }

    [Fact]
    public void Floating_wire_and_unknown_symbol_are_listed_and_folio_rename_refreshes_text()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "Renommé" };
        var vm = rig.Vm(ui);
        var f = vm.ActiveFolio!.FolioId;
        vm.AddWire(f, (10, 10), (50, 10));
        vm.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f, SymbolKey = "zzz", Position = new Point2(200, 100) });
        vm.Issues.Select(i => i.Kind).Should().BeEquivalentTo(new[] { IssueKind.FloatingWire, IssueKind.UnknownSymbol });
        vm.Issues.Should().OnlyContain(i => i.FolioText == "1 - Folio 1");
        vm.Registry.Execute("folio.rename");
        vm.Issues.Should().OnlyContain(i => i.FolioText == "1 - Renommé");
    }

    [Fact]
    public void Catalog_arrival_recomputes_potentials_unknown_symbols_become_known()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!.FolioId;
        vm.AddSymbol(f, 100, 100);
        vm.Issues.Should().ContainSingle(i => i.Kind == IssueKind.UnknownSymbol);
        vm.UseCatalog(Helpers.Catalog());
        vm.Issues.Should().NotContain(i => i.Kind == IssueKind.UnknownSymbol);
        vm.Issues.Should().Contain(i => i.Kind == IssueKind.UnconnectedPin);
    }

    [Fact]
    public void Double_click_navigation_switches_folio_selects_the_entity_and_zooms_on_it()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f1 = vm.ActiveFolio!;
        vm.Registry.Execute("folio.add");
        var f2 = vm.ActiveFolio!;
        var sym = vm.AddSymbol(f2.FolioId, 300, 200, "K9");
        vm.ActiveFolio = f1;
        using var bmp = new SKBitmap(800, 600);
        using (var canvas = new SKCanvas(bmp)) { f1.Render(canvas, 800, 600); f2.Render(canvas, 800, 600); }
        double zoomBefore = f2.Camera.Zoom;

        var row = vm.Issues.First(i => i.Target == sym.Id);
        vm.NavigateTo(row).Should().BeTrue();
        vm.ActiveFolio.Should().BeSameAs(f2);
        f2.Selection.Ids.Should().BeEquivalentTo(new[] { sym.Id });
        f2.Camera.Zoom.Should().BeGreaterThan(zoomBefore, "cadrage sur le symbole");
        f2.Camera.VisibleWorld(800, 600).Contains(new Point2(300, 200)).Should().BeTrue();
        vm.Properties.Header.Should().Contain("K9");
    }

    [Fact]
    public void Sheet_is_centred_with_the_same_logical_margin_at_100_and_150_percent_scaling()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        var sheet = vm.Doc.Get<Folio>(f.FolioId)!;
        foreach (var (scale, w, h) in new[] { (1.0, 1200, 800), (1.5, 1800, 1200) })
        {
            f.DeviceScale = scale;
            using var bmp = new SKBitmap(w, h);
            using (var canvas = new SKCanvas(bmp)) f.Render(canvas, w, h);
            var (x0, y0) = f.Camera.WorldToView(new Point2(0, 0));
            var (x1, y1) = f.Camera.WorldToView(new Point2(sheet.Width, sheet.Height));
            // feuille centrée ; la plus petite marge vaut la marge logique × échelle (même aspect sur les deux écrans)
            ((x0 + x1) / 2).Should().BeApproximately(w / 2.0, 1);
            ((y0 + y1) / 2).Should().BeApproximately(h / 2.0, 1);
            double margin = (24 + (vm.Options.ShowRulers ? LammeCAD.Rendering.SceneRenderer.RulerSize : 0)) * scale;
            Math.Min(Math.Min(x0, y0), Math.Min(w - x1, h - y1)).Should().BeApproximately(margin, 1);
        }
    }

    [Fact]
    public void Navigation_before_the_view_has_a_size_is_applied_at_first_render()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        var sym = vm.AddSymbol(f.FolioId, 300, 200);
        vm.NavigateTo(vm.Issues.First(i => i.Target == sym.Id)).Should().BeTrue();
        using var bmp = new SKBitmap(800, 600);
        using (var canvas = new SKCanvas(bmp)) f.Render(canvas, 800, 600);
        f.Camera.VisibleWorld(800, 600).Contains(new Point2(300, 200)).Should().BeTrue();
        f.Camera.Zoom.Should().BeGreaterThan(3, "zoom serré sur un symbole de 10 mm, pas la feuille entière (≈ 1,9)");
    }

    [Fact]
    public void Navigation_to_a_stale_row_returns_false()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var s = vm.AddSymbol(vm.ActiveFolio!.FolioId, 100, 100);
        var row = vm.Issues.First();
        using (var tx = vm.Doc.Begin("del")) { tx.Remove(s.Id); tx.Commit(); }
        vm.NavigateTo(row).Should().BeFalse();
        vm.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Opening_a_project_rebuilds_potentials_for_the_loaded_document()
    {
        using var rig = new Rig();
        var seed = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        seed.UseCatalog(Helpers.Catalog());
        seed.AddSymbol(seed.ActiveFolio!.FolioId, 100, 100);
        seed.Save();
        seed.Shutdown();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        vm.Issues.Should().BeEmpty();
        vm.Open(rig.Project());
        vm.Issues.Should().HaveCount(2);
        vm.Options.Potentials.Should().BeSameAs(vm.Potentials.Result);
        vm.Registry.Execute("file.new");
        vm.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Moving_a_symbol_in_the_ui_keeps_wires_attached_and_undoes_in_one_step()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        var s = vm.AddSymbol(f.FolioId, 100, 100);
        var w = vm.AddWire(f.FolioId, (105, 110), (105, 140));
        f.Selection.Set(new[] { s.Id });
        int steps = vm.Doc.UndoHistory.Count;
        var none = System.Windows.Input.ModifierKeys.None;
        f.PointerDown(new Point2(100, 100), none);
        f.PointerMove(new Point2(110, 100), none);
        f.PointerMove(new Point2(120, 100), none);
        f.PointerUp(new Point2(120, 100), none);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        Wire.IsOrthogonal(vm.Doc.Get<Wire>(w.Id)!.Points).Should().BeTrue();
        vm.Doc.Get<Wire>(w.Id)!.Points[0].Should().Be(new Point2(125, 110));
        vm.Issues.Should().NotContain(i => i.Subject == "t.sym / broche B");
        vm.Registry.Execute("edit.undo");
        vm.Doc.Get<Wire>(w.Id).Should().Be(w);
    }
}
