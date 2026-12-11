using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Choix guidé du matériel, propriétés ouvertes par un double-clic et ajout unique du catalogue livré à la base de l'utilisateur.</summary>
[Collection("MainWindow")]
public class EquipmentUiTests
{
    private static string Assets(string folder)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles-catalogue"))) d = d.Parent;
        return Path.Combine(d!.FullName, "assets", folder);
    }

    private static MainViewModel Vm(Rig rig, FakeUi ui, bool loadArticles = false) => new(new MainViewModelOptions
    {
        SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
        Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = loadArticles, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
        ArticleStartDirectory = Assets("articles-start"), ArticleCatalogueDirectory = Assets("articles-catalogue"),
        CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
    });

    /// <summary>Folio portant un disjoncteur 3P « Q1 » en (100, 100), sélectionné.</summary>
    private static (SymbolInstance Symbol, EntityId Component) Breaker(MainViewModel vm, string? article = null)
    {
        vm.UseCatalog(RealSymbols.Catalog());
        var comp = new Component { Id = EntityId.New(), Tag = "Q1", ArticleRef = article };
        var q = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = "iec.prot.breaker3p", Position = new Point2(100, 100), Tag = "Q1", ComponentId = comp.Id };
        using (var tx = vm.Doc.Begin("init")) { tx.Add(comp); tx.Add(q); tx.Commit(); }
        vm.ActiveFolio!.Selection.Set(new[] { q.Id });
        return (q, comp.Id);
    }

    [Fact]
    public void Breaker_symbol_opens_the_picker_on_breakers_with_its_poles_and_assigns_in_one_undo_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        try
        {
            vm.Registry.Execute("catalog.starter").Should().BeTrue();
            vm.ArticleCatalog!.Count.Should().BeGreaterThan(10_000, "base de départ et catalogue livré");
            var (_, comp) = Breaker(vm);
            string? reference = null;
            ui.EquipmentPick = p =>
            {
                p.Category.Should().Be("breaker");
                p.Facets.Single(f => f.Facet == EquipmentFacet.Poles).Selected.Should().Be("3P");
                p.Choose(EquipmentFacet.Rating, "16 A");
                p.Choose(EquipmentFacet.Curve, "C");
                p.Results.Should().NotBeEmpty().And.OnlyContain(r => r.Summary.Contains("3P") && r.Summary.Contains("16 A"));
                p.Selected = p.Results[0];
                reference = p.Selected.Reference;
                return p.Accept();
            };
            int steps = vm.Doc.UndoHistory.Count;
            vm.Registry.Execute("component.article.choose").Should().BeTrue();
            vm.Doc.Get<Component>(comp)!.ArticleRef.Should().Be(reference).And.NotBeNullOrEmpty();
            vm.Doc.UndoHistory.Count.Should().Be(steps + 1);

            // une seconde référence s'ajoute à la suite, ou remplace sur demande
            ui.EquipmentPick = p => { p.Current.Should().Be(reference); p.SearchText = "2002-1401"; p.Quantity = "2"; return p.Accept(); };
            vm.Registry.Execute("component.breaker.choose");
            vm.Doc.Get<Component>(comp)!.ArticleRef.Should().Be(reference, "« 2002-1401 » n'est pas un disjoncteur : rien de validé");
            ui.EquipmentPick = p => { p.SelectCategory(null); p.SearchText = "2002-1401"; p.Quantity = "2"; return p.Accept(); };
            vm.Registry.Execute("component.article.choose");
            vm.Doc.Get<Component>(comp)!.ArticleRef.Should().Be(reference + "; 2*2002-1401");
            ui.EquipmentPick = p => { p.Clear(); p.SearchText = "REF-HORS-BASE"; p.FreeReference.Should().Be("REF-HORS-BASE"); p.Replace = true; return p.AcceptFree(); };
            vm.Registry.Execute("component.article.choose");
            vm.Doc.Get<Component>(comp)!.ArticleRef.Should().Be("REF-HORS-BASE");
        }
        finally { vm.Shutdown(); }
    }

    [Fact]
    public void Double_click_edits_name_and_references_together_and_reports_a_refusal()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        try
        {
            vm.Registry.Execute("catalog.starter");
            var (q, comp) = Breaker(vm, "A9F74316");
            vm.ActiveFolio!.Selection.Clear();
            int steps = vm.Doc.UndoHistory.Count;
            ui.EquipmentPick = p => { p.Category.Should().Be("breaker"); p.SelectCategory(null); p.SearchText = "2002-1401"; return p.Accept(); };
            ui.ComponentEdit = form =>
            {
                form.Title.Should().Contain("Q1");
                form.References.Select(r => r.Reference).Should().Equal("A9F74316");
                form.AddReference().Should().BeTrue();
                form.AddReference().Should().BeTrue();
                form.References.Should().HaveCount(2, "même référence : les quantités s'additionnent");
                form.References[1].Quantity.Should().Be("2");
                form.References[1].Quantity = "zéro";
                form.Apply().Should().Be(Text.Get("equip.props.quantity.invalid"));
                form.References[1].Quantity = "3";
                form.Tag = "Q7";
                form.Apply().Should().BeNull();
                return true;
            };
            vm.OpenPropertiesAt(vm.ActiveFolio!, new Point2(100, 100)).Should().BeTrue();
            vm.ActiveFolio!.Selection.Ids.Should().Equal(q.Id);
            var after = vm.Doc.Get<Component>(comp)!;
            after.Tag.Should().Be("Q7");
            after.ArticleRef.Should().Be("A9F74316; 3*2002-1401");
            vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "nom et références en une seule étape");

            // ouvrir puis enregistrer sans rien changer n'écrit rien
            ui.ComponentEdit = form => { form.Changes().IsEmpty.Should().BeTrue(); form.Apply().Should().BeNull(); return true; };
            vm.Registry.Execute("component.edit.properties");
            vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
            vm.OpenPropertiesAt(vm.ActiveFolio!, new Point2(5, 250)).Should().BeFalse("rien sous le curseur");
        }
        finally { vm.Shutdown(); }
    }

    [Fact]
    public void Shipped_catalogue_is_merged_once_into_an_existing_database()
    {
        using var rig = new Rig();
        var first = Vm(rig, new FakeUi(), loadArticles: true);
        first.Registry.Execute("catalog.starter");
        first.Settings.ShippedCatalogVersion.Should().Be(1);
        int count = first.ArticleCatalog!.Count;
        first.ArticleCatalog.Remove("2002-1401");
        first.Shutdown();

        var watch = Stopwatch.StartNew();
        var second = Vm(rig, new FakeUi(), loadArticles: true);
        second.StartArticleCatalog();
        watch.Stop();
        try
        {
            second.ArticleCatalog!.Count.Should().Be(count - 1, "un article supprimé par l'utilisateur ne revient pas");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8), "démarrage avec plus de 10 000 articles");
        }
        finally { second.Shutdown(); }
    }

    [Fact]
    public void Every_category_facet_and_group_has_a_label_in_both_languages()
    {
        foreach (var culture in new[] { Text.French, Text.English })
        {
            foreach (var c in EquipmentCategories.All) { Text.Has("equip.cat." + c.Id, culture).Should().BeTrue(c.Id); Text.Has("equip.group." + c.Group, culture).Should().BeTrue(c.Group); }
            foreach (var f in Enum.GetNames<EquipmentFacet>()) Text.Has("equip.facet." + f.ToLowerInvariant(), culture).Should().BeTrue(f);
        }
    }

    // ---------- fenêtres ----------

    private static void Flush() { for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

    /// <summary>Contenu de la fenêtre en PNG quand <c>LAMMECAD_SHOTS</c> donne un dossier (contrôle visuel manuel).</summary>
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
        w.Width = w is EquipmentPickerWindow ? 1180 : 620; w.Height = w is EquipmentPickerWindow ? 740 : 600;
        w.Show();
        Flush();
        return w;
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => (c is T t ? new[] { t } : []).Concat(All<T>(c)));

    [Fact]
    public void Double_click_on_the_canvas_opens_the_properties_once_and_a_single_click_does_not()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            int opened = 0;
            var ui = new FakeUi { ComponentEdit = _ => { opened++; return false; } };
            var vm = rig.Vm(ui);
            var canvas = new FolioCanvas { DataContext = vm.ActiveFolio };
            var host = new Window { Content = canvas, Width = 600, Height = 400, Left = 0, Top = 0, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            host.Show();
            Flush();
            try
            {
                var (q, _) = Breaker(vm);
                void Click(int count)
                {
                    // le symbole est posé sous le pointeur réel : aucun déplacement de souris n'est simulé
                    var source = PresentationSource.FromVisual(canvas)!.CompositionTarget!.TransformToDevice.M11;
                    var p = System.Windows.Input.Mouse.GetPosition(canvas);
                    var world = vm.ActiveFolio!.Camera.ViewToWorld(p.X * source, p.Y * source);
                    using (var tx = vm.Doc.Begin("place")) { tx.Update(vm.Doc.Get<SymbolInstance>(q.Id)! with { Position = world }); tx.Commit(); }
                    foreach (var (ev, n) in new[] { (UIElement.MouseDownEvent, count), (UIElement.MouseUpEvent, 1) })
                    {
                        var e = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = ev };
                        typeof(System.Windows.Input.MouseButtonEventArgs).GetField("_count", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(e, n);
                        canvas.RaiseEvent(e);
                    }
                    Flush();
                }
                Click(1);
                opened.Should().Be(0);
                Click(2);
                opened.Should().Be(1);
                vm.ActiveFolio!.Selection.Ids.Should().Equal(q.Id);
            }
            finally { host.Close(); }
            return 0;
        });
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Windows_show_the_filters_the_results_and_the_references(string theme)
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var ui = new FakeUi();
            var vm = Vm(rig, ui);
            try
            {
                vm.Registry.Execute("appearance.interface.set", theme);
                ChromeResources.Apply(vm.Tokens);
                vm.Registry.Execute("catalog.starter");
                Breaker(vm, "A9F74316");

                ui.EquipmentPick = p =>
                {
                    var w = Open(new EquipmentPickerWindow(p));
                    try
                    {
                        var chips = All<Button>(w.FacetPanel).ToList();
                        chips.Should().Contain(c => Equals(c.Content, "3P"), "pôles en boutons");
                        w.AcceptButton.IsEnabled.Should().BeFalse("rien de sélectionné");
                        chips.Single(c => Equals(c.Content, "16 A")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Flush();
                        w.ResultGrid.Items.Count.Should().Be(p.Results.Count).And.BeGreaterThan(0);
                        w.ResultGrid.SelectedIndex = 0;
                        Flush();
                        w.AcceptButton.IsEnabled.Should().BeTrue();
                        p.Sheet.Should().NotBeEmpty();
                        Shot(w, "picker-breaker-" + theme);

                        w.CategoryList.SelectedItem = w.CategoryList.Items.OfType<ListBoxItem>().Single(i => i.Tag is EquipmentCategoryRow { Id: "terminal" });
                        Flush();
                        w.ResultGrid.Items.Count.Should().BeGreaterThan(3000);
                        Shot(w, "picker-terminal-" + theme);
                        w.SearchBox.Text = "introuvable-xyz";
                        w.FlushSearch();
                        Flush();
                        w.ResultGrid.Items.Count.Should().Be(0);
                        Shot(w, "picker-empty-" + theme);
                        w.SearchBox.Text = "2002-1401";
                        w.FlushSearch();
                        p.Selected!.Reference.Should().Be("2002-1401", "référence exacte : Entrée suffit");
                        return p.Accept();
                    }
                    finally { w.Close(); }
                };
                ui.ComponentEdit = form =>
                {
                    var w = Open(new ComponentPropertiesWindow(form));
                    try
                    {
                        w.TagBox.Text.Should().Be("Q1");
                        w.AddButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        Flush();
                        w.ReferenceList.Children.Count.Should().Be(2);
                        Shot(w, "properties-" + theme);
                        return w.TrySave();
                    }
                    finally { w.Close(); }
                };
                vm.Registry.Execute("component.edit.properties").Should().BeTrue();
                vm.Doc.All<Component>().Single().ArticleRef.Should().Be("A9F74316; 2002-1401");
            }
            finally { vm.Shutdown(); }
            return 0;
        });
    }
}
