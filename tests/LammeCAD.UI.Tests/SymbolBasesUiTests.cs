using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Projects;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Bases de symboles par projet, choix visuel d'un symbole, dessin propre au projet, liens et renumérotation.</summary>
[Collection("MainWindow")]
public class SymbolBasesUiTests
{
    private const string Breaker = "iec.prot.breaker3p";
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(Iec.Value);
        vm.SymbolEditorOpener = null;
        return vm;
    }

    private static SymbolInstance Place(MainViewModel vm, string key, double x = 100, string tag = "Q1")
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = key, Position = new Point2(x, 100), Tag = tag };
        using (var tx = vm.Doc.Begin("init")) { tx.Add(s); tx.Commit(); }
        vm.ActiveFolio!.Selection.Set(new[] { s.Id });
        return s;
    }

    private static void SaveTo(MainViewModel vm, string path)
    {
        ((FakeUi)vm.Ui).SaveFile = path;
        vm.Registry.Execute("file.save.as").Should().BeTrue();
        File.Exists(path).Should().BeTrue();
    }

    private static SymbolDefinition Sym(string key, string name = "Maison") => UserSymbolFactory.Copy(Iec.Value.Find(Breaker)!, _ => false) with { Key = key, Name = name };

    // ---------- registre ----------

    [Fact]
    public void Registry_creates_links_and_removes_bases_without_erasing_symbols()
    {
        using var rig = new Rig();
        var shared = new List<string>();
        var reg = new SymbolBaseRegistry(Path.Combine(rig.Root, "perso"), Path.Combine(rig.Root, "bases"), () => shared);
        reg.List().Should().ContainSingle(b => b.IsPersonal);
        var b = reg.Create("Atelier nord", "Armoires").Value!;
        reg.Create("atelier NORD").IsOk.Should().BeFalse("nom déjà pris");
        reg.Store(b).Save(Sym("user.un"), false).Should().BeNull();
        reg.Update(b.Id, "Atelier sud", "").Should().BeNull();

        var folder = Directory.CreateDirectory(Path.Combine(rig.Root, "reseau", "Equipe")).FullName;
        var linked = reg.Link(folder).Value!;
        linked.Name.Should().Be("Equipe");
        shared.Add(folder);
        reg.Link(folder).IsOk.Should().BeFalse("déjà ajoutée");
        reg.List().Select(x => x.Name).Should().Contain(new[] { "Atelier sud", "Equipe" });

        reg.Remove(b.Id).Should().BeNull();
        reg.List().Should().NotContain(x => x.Id == b.Id);
        Directory.EnumerateFiles(Path.Combine(rig.Root, "bases", SymbolBaseRegistry.RemovedFolder), "*.vsym", SearchOption.AllDirectories).Should().ContainSingle();
        Directory.Delete(folder, true);
        reg.List().Single(x => x.IsShared).IsAvailable.Should().BeFalse("dossier partagé injoignable : signalé, pas d'erreur");
    }

    [Fact]
    public void A_damaged_header_is_reported_and_ignored()
    {
        using var rig = new Rig();
        var dir = Directory.CreateDirectory(Path.Combine(rig.Root, "bases", "x")).FullName;
        File.WriteAllText(Path.Combine(dir, SymbolBaseRegistry.HeaderFile), "{ pas du json");
        var log = new List<string>();
        new SymbolBaseRegistry(Path.Combine(rig.Root, "perso"), Path.Combine(rig.Root, "bases"), null, log.Add).List().Should().ContainSingle();
        log.Should().ContainSingle();
    }

    // ---------- choix par projet ----------

    [Fact]
    public void Active_bases_decide_which_symbols_are_offered_and_undo_restores_them()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("Pompes").Should().BeTrue(bases.Status);
        var id = bases.Selected.Id;
        bases.Selected.IsActive.Should().BeTrue();
        bases.Selected.IsWorking.Should().BeTrue();
        bases.Select(ProjectSymbolBases.ShippedId(SymbolStandard.Iec));
        bases.CopyTo(id, new[] { Breaker }).Should().BeTrue(bases.Status);
        var key = vm.VisibleSymbols.All.Single(d => d.Key.StartsWith("user.", StringComparison.Ordinal)).Key;

        bases.SetActive(id, false).Should().BeTrue();
        vm.VisibleSymbols.Find(key).Should().BeNull();
        vm.Doc.Undo();
        vm.VisibleSymbols.Find(key).Should().NotBeNull("l'annulation rend la base");

        bases.SetActive(ProjectSymbolBases.ShippedId(SymbolStandard.Iec), false).Should().BeTrue();
        vm.VisibleSymbols.Find(Breaker).Should().BeNull("plus proposé");
        vm.Catalog.Find(Breaker).Should().NotBeNull("toujours dessiné s'il est déjà posé");
    }

    [Fact]
    public void Two_projects_keep_their_own_choice()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("Client A");
        var id = bases.Selected.Id;
        vm.SetActiveBases(new[] { id }).Should().BeNull();
        SaveTo(vm, rig.Project("a.vcad"));
        vm.Registry.Execute("file.new");
        vm.ActiveBases().Count.Should().Be(vm.KnownBases().Count, "nouveau projet : toutes les bases");
        vm.Open(rig.Project("a.vcad"));
        vm.ActiveBases().Select(b => b.Id).Should().Equal(id);
    }

    [Fact]
    public void Removing_a_base_keeps_its_used_symbols_in_the_project()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("Temporaire");
        var b = vm.UserBases.Single(x => x.Id == bases.Selected.Id);
        vm.SymbolBases.Store(b).Save(Sym("user.garde"), false).Should().BeNull();
        vm.RefreshUserSymbols();
        Place(vm, "user.garde");
        bases.Refresh();
        bases.Remove().Should().BeTrue(bases.Status);
        vm.UserBases.Should().NotContain(x => x.Id == b.Id);
        vm.Catalog.Find("user.garde").Should().NotBeNull();
        vm.Doc.All<EmbeddedSymbol>().Should().ContainSingle(e => e.Definition.Key == "user.garde");
    }

    [Fact]
    public void Priority_decides_between_two_bases_with_the_same_key_and_the_compare_view_copies()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("A"); var a = bases.Selected.Id;
        bases.Create("B"); var b = bases.Selected.Id;
        SymbolBase Base(string id) => vm.UserBases.Single(x => x.Id == id);
        vm.SymbolBases.Store(Base(a)).Save(Sym("user.x", "version A"), false);
        vm.SymbolBases.Store(Base(b)).Save(Sym("user.x", "version B"), false);
        vm.SymbolBases.Store(Base(b)).Save(Sym("user.y"), false);
        vm.SetActiveBases(new[] { a, b }).Should().BeNull();
        vm.RefreshUserSymbols();
        vm.Catalog.Find("user.x")!.Name.Should().Be("version A");
        bases.Move(b, -1).Should().BeTrue();
        vm.Catalog.Find("user.x")!.Name.Should().Be("version B");

        bases.Select(a);
        bases.Compare(b);
        bases.Symbols.Select(s => s.Key).Should().BeEquivalentTo("user.x", "user.y");
        bases.CopyTo(a, new[] { "user.y" }).Should().BeTrue(bases.Status);
        bases.Symbols.Select(s => s.Key).Should().Equal("user.x");
        bases.Compare(null);
        bases.Delete(new[] { "user.x" }).Should().BeTrue();
        bases.Symbols.Select(s => s.Key).Should().Equal("user.y");
    }

    [Fact]
    public void Moving_a_symbol_refused_on_conflict_keeps_both_bases_unchanged()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("A"); var a = bases.Selected.Id;
        bases.Create("B"); var b = bases.Selected.Id;
        var sa = vm.SymbolBases.Store(vm.UserBases.Single(x => x.Id == a));
        var sb = vm.SymbolBases.Store(vm.UserBases.Single(x => x.Id == b));
        sa.Save(Sym("user.x", "A"), false); sb.Save(Sym("user.x", "B"), false);
        bases.Select(a);
        ui.YesNo = false;
        bases.CopyTo(b, new[] { "user.x" }, move: true).Should().BeFalse();
        (sa.List().Single().Name, sb.List().Single().Name).Should().Be(("A", "B"));
        ui.YesNo = true;
        bases.CopyTo(b, new[] { "user.x" }, move: true).Should().BeTrue();
        sa.List().Should().BeEmpty();
        sb.List().Single().Name.Should().Be("A");
    }

    [Fact]
    public void Project_symbols_are_updated_from_the_base_on_request()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var store = vm.SymbolBases.Store(vm.WorkingBase);
        store.Save(Sym("user.maj", "v1"), false);
        vm.RefreshUserSymbols();
        Place(vm, "user.maj");
        SaveTo(vm, rig.Project());
        vm.OutdatedSymbols().Should().BeEmpty();
        store.Save(Sym("user.maj", "v2"), true);
        vm.RefreshUserSymbols();
        vm.Catalog.Find("user.maj")!.Name.Should().Be("v1", "jamais de remplacement silencieux");
        vm.Registry.Execute("symbol.project.update").Should().BeTrue();
        vm.Catalog.Find("user.maj")!.Name.Should().Be("v2");
        vm.OutdatedSymbols().Should().BeEmpty();
    }

    // ---------- dessin propre au projet ----------

    [Fact]
    public void A_shipped_symbol_redrawn_from_the_folio_changes_only_this_project()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Place(vm, Breaker, 60, "Q2");
        var s = Place(vm, Breaker);
        vm.Registry.Execute("symbol.edit.drawing").Should().BeTrue();
        var e = vm.LastSymbolEditor!;
        e.Destination.Id.Should().BeEmpty("ce projet seulement");
        e.SameOnFolios.Should().Be(2);
        e.NameFr = "Disjoncteur spécial";
        e.Save().Should().BeTrue(e.Status);
        var key = vm.Doc.Get<SymbolInstance>(s.Id)!.SymbolKey;
        key.Should().StartWith("user.");
        vm.Doc.All<SymbolInstance>().Count(x => x.SymbolKey == Breaker).Should().Be(1, "l'autre occurrence garde le symbole livré");
        vm.UserBases.SelectMany(b => vm.SymbolBases.Store(b).List()).Should().BeEmpty("aucune base modifiée");
        vm.Doc.All<EmbeddedSymbol>().Should().ContainSingle(x => x.Definition.Key == key);
        vm.Doc.Undo();
        vm.Doc.Get<SymbolInstance>(s.Id)!.SymbolKey.Should().Be(Breaker, "une seule étape d'annulation");
    }

    [Fact]
    public void Redrawing_can_replace_every_occurrence_and_save_in_a_base()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        Place(vm, Breaker, 60, "Q2");
        Place(vm, Breaker);
        vm.Registry.Execute("symbol.edit.drawing");
        var e = vm.LastSymbolEditor!;
        e.Destination = e.Destinations.Single(d => d.Id == ProjectSymbolBases.Personal);
        e.ReplaceAll = true;
        e.Save().Should().BeTrue(e.Status);
        vm.Doc.All<SymbolInstance>().Should().OnlyContain(x => x.SymbolKey.StartsWith("user."));
        vm.SymbolBases.Store(vm.UserBases[0]).List().Should().ContainSingle();
    }

    // ---------- choix visuel ----------

    [Fact]
    public void The_picker_offers_compatible_symbols_first_and_searches_without_accents()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Place(vm, Breaker);
        var def = vm.Catalog.Find(Breaker)!;
        var pin = def.ConnectionPoints[0];
        var at = s.Transform.Apply(pin.Position);
        using (var tx = vm.Doc.Begin("fil"))
        {
            tx.Add(new Wire { Id = EntityId.New(), FolioId = s.FolioId, Points = new ValueList<Point2>(new[] { at, new Point2(at.X, at.Y - 20) }) });
            tx.Commit();
        }
        var picker = new SymbolPickerViewModel(vm, s);
        picker.Results.Should().NotBeEmpty().And.OnlyContain(r => r.IsCompatible && r.Key != Breaker && r.Symbol.Pin(pin.Id) != null);
        picker.Results[0].Symbol.Role.Should().Be(def.Role);
        int compatible = picker.Results.Count;
        picker.CompatibleOnly = false;
        picker.Results.Count.Should().BeGreaterThan(compatible);
        picker.Search = "sectionneur";
        picker.Results.Should().NotBeEmpty();
        picker.Search = "zzzz";
        picker.Results.Should().BeEmpty();
        picker.Selected.Should().BeNull();
    }

    [Fact]
    public void Replacing_a_symbol_uses_the_picked_drawing_and_cancelling_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SymbolPick = _ => null };
        var vm = Vm(rig, ui);
        var s = Place(vm, Breaker);
        vm.Registry.Execute("symbol.replace");
        vm.Doc.Get<SymbolInstance>(s.Id)!.SymbolKey.Should().Be(Breaker);
        string? key = null;
        ui.SymbolPick = p => key = p.Results[0].Key;
        vm.Registry.Execute("symbol.replace").Should().BeTrue();
        vm.Doc.Get<SymbolInstance>(s.Id)!.SymbolKey.Should().Be(key);
        vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("Q1");
        vm.Catalog.Find(key!)!.ConnectionPoints.Select(c => c.Id).Should().BeEquivalentTo(vm.Catalog.Find(Breaker)!.ConnectionPoints.Select(c => c.Id), "le même brochage vient en premier");
    }

    // ---------- liens, repères, fenêtre ----------

    [Fact]
    public void A_link_is_stored_opened_and_removed_and_programs_are_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var s = Place(vm, Breaker);
        SaveTo(vm, rig.Project());
        vm.Registry.CanExecute("component.link.open").Should().BeFalse();
        ui.Prompt = "virus.exe";
        vm.Registry.Execute("component.link.set");
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes.Should().NotContainKey(ElementLinks.Attribute);

        var doc = Path.Combine(rig.Root, "notice.pdf");
        File.WriteAllText(doc, "x");
        ui.Prompt = doc;
        vm.Registry.Execute("component.link.set");
        vm.Doc.Get<SymbolInstance>(s.Id)!.Attributes[ElementLinks.Attribute].Should().Be("notice.pdf", "relatif au projet");
        ui.YesNo = false;
        vm.Registry.Execute("component.link.open");
        ui.OpenedDocuments.Should().BeEmpty("l'utilisateur a refusé");
        ui.YesNo = true;
        vm.Registry.Execute("component.link.open").Should().BeTrue();
        ui.OpenedDocuments.Should().Equal(doc);
        ui.Prompt = "";
        vm.Registry.Execute("component.link.set");
        vm.Registry.CanExecute("component.link.open").Should().BeFalse();
    }

    [Fact]
    public void Datasheet_of_the_article_opens_in_the_browser()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"), Ui = ui, AutosaveTimer = false,
            LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"), SymbolsDirectory = Path.Combine(rig.Root, "symbols"), Clipboard = new FakeClipboard(),
        });
        vm.UseCatalog(Iec.Value);
        var catalog = Path.Combine(rig.Root, "articles.vlib");
        LammeCAD.Infrastructure.Articles.SqliteArticleCatalog.Create(catalog);
        vm.Registry.Execute("catalog.open", catalog);
        var s = Place(vm, Breaker);
        vm.Registry.CanExecute("component.datasheet.open").Should().BeFalse();
        var article = new LammeCAD.Domain.Articles.Article { Reference = "R1", DatasheetUrl = "https://example.org/r1.pdf" };
        vm.ArticleCatalog!.Upsert(article);
        using (var tx = vm.Doc.Begin("ref")) { tx.Update(vm.Doc.Get<SymbolInstance>(s.Id)! with { Attributes = ValueMap.Empty.With("article", "R1") }); tx.Commit(); }
        vm.Registry.Execute("component.datasheet.open").Should().BeTrue();
        ui.OpenedDocuments.Should().Equal("https://example.org/r1.pdf");
    }

    [Fact]
    public void Folios_are_renumbered_from_the_chosen_one_and_other_tabs_close()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        for (int i = 0; i < 3; i++) vm.Registry.Execute("folio.add");
        ui.FormEdit = f => { FakeUi.Fill(f, Text.Get("renumber.first"), "100"); FakeUi.Fill(f, Text.Get("renumber.step"), "10"); };
        vm.Registry.Execute("folio.renumber.from", vm.Doc.Folios.ElementAt(1).Id).Should().BeTrue();
        vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 100, 110, 120);
        vm.Registry.Execute("window.close.all").Should().BeTrue();
        vm.OpenFolios.Should().ContainSingle();
        vm.Doc.Folios.Should().HaveCount(4, "fermer un onglet ne supprime rien");
    }

    [Fact]
    public void Tags_of_the_active_folio_are_renumbered_and_locked_ones_stay()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var free = Place(vm, "iec.coil.contactor", 60, "K7");
        var locked = Place(vm, "iec.coil.contactor", 120, "K9");
        vm.Registry.Execute("tag.lock").Should().BeTrue();
        vm.Registry.Execute("tag.renumber.sheet").Should().BeTrue();
        vm.Doc.Get<SymbolInstance>(locked.Id)!.Tag.Should().Be("K9");
        vm.Doc.Get<SymbolInstance>(free.Id)!.Tag.Should().NotBe("K7");
    }

    [Fact]
    public void Closing_a_project_asks_to_save_and_starts_a_blank_one()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = null };
        var vm = Vm(rig, ui);
        Place(vm, Breaker);
        vm.Registry.Execute("file.close");
        vm.Doc.All<SymbolInstance>().Should().ContainSingle("annulé : rien ne se ferme");
        ui.YesNoCancel = false;
        vm.Registry.Execute("file.close");
        vm.Doc.All<SymbolInstance>().Should().BeEmpty();
        vm.IsModified.Should().BeFalse();
    }

    // ---------- fenêtres ----------

    private static void Flush() { for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

    private static void Shot(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("LAMMECAD_SHOTS") is not { Length: > 0 } dir) return;
        var root = (FrameworkElement)w.Content;
        int width = (int)w.ActualWidth, height = (int)w.ActualHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
        }
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        Directory.CreateDirectory(dir);
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
    }

    private static T Open<T>(T w) where T : Window
    {
        w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = 0; w.Top = 0;
        w.Show();
        Flush();
        return w;
    }

    [Fact]
    public void Windows_show_the_bases_their_symbols_and_the_picker() => StaHost.Run(() =>
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        ChromeResources.Apply(vm.Tokens);
        var bases = new SymbolBasesViewModel(vm);
        bases.Create("Pompes et forages");
        var id = bases.Selected.Id;
        bases.Select(ProjectSymbolBases.ShippedId(SymbolStandard.Iec));
        bases.CopyTo(id, bases.Symbols.Take(6).Select(s => s.Key).ToList()).Should().BeTrue(bases.Status);
        bases.Select(id);
        var w = Open(new SymbolBasesWindow(bases));
        w.BaseList.Children.Count.Should().Be(bases.Rows.Count);
        w.SymbolList.Items.Count.Should().Be(6);
        w.SymbolList.SelectedIndex = 0;
        Flush();
        Shot(w, "bases");
        bases.Select(ProjectSymbolBases.ShippedId(SymbolStandard.Iec));
        Flush();
        w.SymbolList.Items.Count.Should().BeGreaterThan(300);
        w.SymbolList.ItemContainerGenerator.ContainerFromIndex(250).Should().BeNull("liste virtualisée");
        vm.Doc.Undo();
        Flush();
        w.Close();

        var s = Place(vm, Breaker);
        var p = Open(new SymbolPickerWindow(new SymbolPickerViewModel(vm, s)));
        p.List.SelectedIndex.Should().Be(0);
        p.AcceptButton.IsEnabled.Should().BeTrue();
        p.List.ActualHeight.Should().BeGreaterThan(200);
        p.List.ItemContainerGenerator.ContainerFromIndex(0).Should().NotBeNull("les vignettes sont affichées");
        Shot(p, "remplacer");
        p.Close();
        return true;
    });

    [Fact]
    public void F11_covers_the_screen_and_gives_the_window_back() => StaHost.Run(() =>
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var w = Open(new MainWindow(vm, null) { Width = 1366, Height = 768, ShowInTaskbar = false });
        var before = (w.WindowStyle, w.WindowState, w.ResizeMode);
        vm.Registry.Execute("view.fullscreen").Should().BeTrue();
        Flush();
        w.IsFullScreen.Should().BeTrue();
        (w.WindowStyle, w.WindowState).Should().Be((WindowStyle.None, WindowState.Maximized));
        vm.Registry.Execute("view.fullscreen");
        Flush();
        (w.WindowStyle, w.WindowState, w.ResizeMode).Should().Be(before);

        // bouton « Bases » du panneau Bibliothèque
        w.Library.BasesText.Text.Should().Contain(Text.Get("bases.all"));
        var menu = w.Library.BuildBasesMenu(vm);
        var ansi = menu.Items.OfType<MenuItem>().ElementAt(1);
        ansi.IsChecked = false;
        ansi.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        vm.ActiveBases().Should().HaveCount(vm.KnownBases().Count - 1);
        Flush();
        w.Library.BasesText.Text.Should().NotContain(Text.Get("bases.all"));
        Shot(w, "principale");
        w.Close();
        return true;
    });
}
