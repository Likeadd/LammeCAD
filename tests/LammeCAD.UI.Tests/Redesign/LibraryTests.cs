using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 6 (L7-e) : bibliothèque visuelle (index, recherche, vignettes virtualisées, favoris, historique, fiche, glisser).</summary>
[Collection("MainWindow")]
public class LibraryTests
{
    private readonly ITestOutputHelper _output;

    public LibraryTests(ITestOutputHelper output) => _output = output;

    private static SymbolDefinition Def(string key, string name, string category, SymbolStandard standard = SymbolStandard.Iec) => new()
    {
        Key = key, Name = name, Category = category, Standard = standard,
        Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 5)) }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Label = "13", Position = new Point2(0, 0) },
            new ConnectionPoint { Id = "2", Label = "14", Position = new Point2(10, 5) }),
    };

    private static List<SymbolDefinition> Many(int count) => Enumerable.Range(0, count)
        .Select(i => Def($"gen.s{i:0000}", $"Symbole éclairé {i}", $"Catégorie {i % 30}", (SymbolStandard)(i % 4))).ToList();

    /// <summary>Catalogue complet des assets du dépôt (644 symboles à la rédaction).</summary>
    private static SqliteSymbolCatalog FullCatalog(Rig rig)
    {
        Directory.CreateDirectory(rig.Root);
        var vlib = Path.Combine(rig.Root, "full.vlib");
        LibraryBuilder.Build(Path.Combine(RealSymbols.Root(), "assets"), vlib);
        return new SqliteSymbolCatalog(vlib);
    }

    private static MainViewModel Vm(Rig rig, ISymbolCatalog catalog)
    {
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });
        vm.UseCatalog(catalog);
        vm.Library.SetCatalog(catalog);
        return vm;
    }

    private static IEnumerable<CategoryNode> AllGroups(IEnumerable<CategoryNode> roots) => roots.SelectMany(r => new[] { r }.Concat(AllGroups(r.Groups)));
    private static IEnumerable<SymbolNode> AllSymbols(IEnumerable<CategoryNode> roots) => AllGroups(roots).SelectMany(g => g.Items);

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    private static void Settle(Window win)
    {
        ThemeHotSwitchTests.Flush();
        win.UpdateLayout();
        ThemeHotSwitchTests.Flush();
    }

    // ---------- index ----------

    [Fact]
    public void The_index_groups_by_standard_category_and_sub_category()
    {
        var index = new LibraryIndex(new[]
        {
            Def("iec.a", "Bobine", "Commande/Relais"), Def("iec.b", "Contact", "Commande"), Def("ansi.c", "Coil", "Control", SymbolStandard.Ansi),
        });
        var tree = index.Tree(null);
        tree.Select(g => g.Name).Should().Equal("IEC", "ANSI");
        var commande = tree[0].Groups.Single();
        commande.Name.Should().Be("Commande");
        commande.Count.Should().Be(2);
        commande.Symbols.Select(s => s.Key).Should().Equal("iec.b");
        commande.Groups.Single().Name.Should().Be("Relais");
        commande.Groups.Single().Symbols.Single().Key.Should().Be("iec.a");
    }

    [Fact]
    public void Search_ignores_case_and_accents_requires_every_word_and_can_be_cancelled()
    {
        var index = new LibraryIndex(Many(50).Append(Def("iec.k", "Bobine de contacteur", "Commande")));
        index.Search("BOBINE contacteur").Select(s => s.Key).Should().Equal("iec.k");
        index.Search("eclaire 7").Should().NotBeEmpty();
        index.Search("bobine zzz").Should().BeEmpty();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        FluentActions.Invoking(() => index.Search("a", cts.Token)).Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public async Task A_newer_query_cancels_the_previous_one()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(700)));
        vm.Library.SearchText = "symbole";
        var first = vm.Library.SearchTask;
        vm.Library.SearchText = "gen.s0042";
        await first;
        await vm.Library.SearchTask;
        AllSymbols(vm.Library.Categories).Select(s => s.Key).Should().Equal("gen.s0042");
    }

    [Fact]
    public async Task Typing_gives_a_first_answer_within_60_ms_on_700_symbols()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(700)));
        var times = new List<double>();
        foreach (var query in new[] { "s", "sy", "sym", "symb", "symbo", "eclaire 1", "gen.s06", "", "x" })
        {
            var sw = Stopwatch.StartNew();
            vm.Library.SearchText = query;
            await vm.Library.SearchTask;
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        _output.WriteLine($"recherche sur 700 symboles, ms : {string.Join(" ; ", times.Select(t => t.ToString("F1")))}");
        times.Order().ElementAt(times.Count / 2).Should().BeLessOrEqualTo(60, string.Join(" ; ", times.Select(t => t.ToString("F1"))));
    }

    // ---------- virtualisation des gabarits communs (Controls.xaml) ----------

    [Theory]
    [InlineData("ListBox")]
    [InlineData("ListView")]
    [InlineData("TreeView")]
    public void The_shared_control_templates_virtualize_their_items(string kind)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (containers, logical) = StaHost.Run(() =>
        {
            ChromeResources.Apply(vm.Tokens);
            ItemsControl control = kind switch { "ListBox" => new ListBox(), "ListView" => new ListView { View = Grid() }, _ => new TreeView() };
            control.ItemsSource = Enumerable.Range(0, 2000).Select(i => "élément " + i).ToList();
            var win = new Window { Content = control, Width = 300, Height = 300, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            win.Show();
            try
            {
                Settle(win);
                var count = kind switch
                {
                    "ListBox" => Descendants<ListBoxItem>(control).Count(),
                    "ListView" => Descendants<ListViewItem>(control).Count(),
                    _ => Descendants<TreeViewItem>(control).Count(),
                };
                return (count, Descendants<ScrollViewer>(control).First().CanContentScroll);
            }
            finally { win.Close(); }
        });
        logical.Should().BeTrue();
        containers.Should().BeInRange(1, 100);
    }

    private static GridView Grid()
    {
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Nom", Width = 200 });
        return view;
    }

    // ---------- vignettes ----------

    [Fact]
    public void Opening_the_library_with_every_symbol_expanded_renders_at_most_60_thumbnails()
    {
        using var rig = new Rig();
        var catalog = FullCatalog(rig);
        catalog.Count.Should().BeGreaterOrEqualTo(644);
        var vm = Vm(rig, catalog);
        foreach (var g in AllGroups(vm.Library.Categories)) g.IsExpanded = true;
        var (rendered, images, items, elapsed) = StaHost.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.LibraryPane.IsActive = true;
                Settle(win);
                sw.Stop();
                var tree = win.LibTree;
                return (vm.Library.Thumbnails!.RenderCount, Descendants<Image>(tree).Count(i => i.Source != null),
                    Descendants<TreeViewItem>(tree).Count(), sw.Elapsed.TotalMilliseconds);
            }
            finally { win.Close(); }
        });
        _output.WriteLine($"{catalog.Count} symboles : {rendered} vignettes tracées, {items} conteneurs, fenêtre ouverte en {elapsed:F0} ms");
        images.Should().BeGreaterThan(0, "des vignettes sont affichées");
        rendered.Should().BeInRange(1, 60);
        items.Should().BeLessOrEqualTo(100, $"{AllSymbols(vm.Library.Categories).Count()} symboles, ouverture {elapsed:F0} ms");
    }

    [Fact]
    public void The_thumbnail_cache_is_a_256_entry_lru_keyed_by_symbol_palette_and_dpi()
    {
        StaHost.Run(() =>
        {
            var cache = new SymbolThumbnailCache((_, _, size) => System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4));
            var defs = Many(SymbolThumbnailCache.Capacity + 1);
            var theme = LammeCAD.Rendering.Theme.Light;
            foreach (var d in defs.Take(SymbolThumbnailCache.Capacity)) cache.Get(d, theme, 1);
            cache.RenderCount.Should().Be(256);
            cache.Get(defs[0], theme, 1);
            cache.RenderCount.Should().Be(256, "présent");
            cache.Get(defs[256], theme, 1);
            cache.Count.Should().Be(256);
            cache.Get(defs[0], theme, 1);
            cache.RenderCount.Should().Be(257, "le plus récemment utilisé est gardé");
            cache.Get(defs[1], theme, 1);
            cache.RenderCount.Should().Be(258, "le moins récemment utilisé est parti");
            cache.Get(defs[0], LammeCAD.Rendering.Theme.Dark, 1);
            cache.Get(defs[0], theme, 1.5);
            cache.RenderCount.Should().Be(260, "palette et DPI font partie de la clé");
            return 0;
        });
    }

    [Fact]
    public void A_thumbnail_is_drawn_on_the_paper_of_the_theme()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(1)));
        var distinct = StaHost.Run(() =>
        {
            var bmp = (System.Windows.Media.Imaging.BitmapSource)AllSymbols(vm.Library.Categories).First().Thumbnail!;
            var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
            var paper = vm.Options.Theme.Paper;
            (pixels[0], pixels[1], pixels[2]).Should().Be((paper.Blue, paper.Green, paper.Red));
            return Enumerable.Range(0, pixels.Length / 4).Select(i => BitConverter.ToUInt32(pixels, i * 4)).Distinct().Count();
        });
        distinct.Should().BeGreaterThan(1, "le symbole est tracé");
    }

    // ---------- favoris, historique ----------

    private static string PrefsFile(Rig rig) => Path.Combine(rig.Settings, LibraryPrefsStore.FileName);

    [Fact]
    public void Favorites_are_listed_first_persisted_and_never_touch_the_document()
    {
        using var rig = new Rig();
        var catalog = new InMemorySymbolCatalog(Many(10));
        var vm = Vm(rig, catalog);
        var steps = vm.Doc.UndoHistory.Count;
        vm.Library.ToggleFavorite("gen.s0003");
        vm.Library.IsFavorite("gen.s0003").Should().BeTrue();
        var first = vm.Library.Categories[0];
        first.Kind.Should().Be(LibraryGroupKind.Favorites);
        first.Items.Single().Key.Should().Be("gen.s0003");
        first.Items.Single().IsFavorite.Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);

        var again = Vm(rig, catalog);
        again.Library.IsFavorite("gen.s0003").Should().BeTrue();
        again.Library.ToggleFavorite("gen.s0003");
        again.Library.Categories.Should().NotContain(c => c.Kind == LibraryGroupKind.Favorites);
    }

    [Fact]
    public void Inserted_symbols_are_remembered_most_recent_first()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(10)));
        var f = vm.ActiveFolio!;
        void Insert(string key, double x)
        {
            vm.Registry.Execute("symbol.insert", key).Should().BeTrue();
            var p = new Point2(x, 100);
            f.PointerMove(p, System.Windows.Input.ModifierKeys.None);
            f.PointerDown(p, System.Windows.Input.ModifierKeys.None);
            f.PointerUp(p, System.Windows.Input.ModifierKeys.None);
            f.ExitTool();
        }
        Insert("gen.s0001", 50);
        Insert("gen.s0002", 100);
        Insert("gen.s0001", 150);
        vm.Library.Recent.Should().Equal("gen.s0001", "gen.s0002");
        var group = vm.Library.Categories.Single(c => c.Kind == LibraryGroupKind.Recent);
        group.Items.Select(i => i.Key).Should().Equal("gen.s0001", "gen.s0002");
        new LibraryPrefsStore(rig.Settings).Load().Recent.Should().Equal("gen.s0001", "gen.s0002");

        // une annulation ou un rétablissement n'est pas une insertion
        vm.Registry.Execute("edit.undo");
        vm.Registry.Execute("edit.redo");
        vm.Library.Recent.Should().Equal("gen.s0001", "gen.s0002");
    }

    [Fact]
    public void Unknown_keys_are_hidden_but_kept_and_a_corrupt_file_is_empty()
    {
        using var rig = new Rig();
        new LibraryPrefsStore(rig.Settings).Save(new LibraryPrefs(new[] { "ancien.disparu" }, new[] { "ancien.disparu" }));
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(4)));
        vm.Library.Categories.Should().NotContain(c => c.Kind != LibraryGroupKind.Standard);
        vm.Library.ToggleFavorite("gen.s0001");
        new LibraryPrefsStore(rig.Settings).Load().Favorites.Should().Contain("ancien.disparu").And.Contain("gen.s0001");

        File.WriteAllText(PrefsFile(rig), "{ corrompu");
        var other = Vm(rig, new InMemorySymbolCatalog(Many(4)));
        other.Library.Categories.Should().OnlyContain(c => c.Kind == LibraryGroupKind.Standard);
    }

    // ---------- fiche et glisser ----------

    [Fact]
    public void The_card_gives_name_key_standard_category_pins_and_dimensions()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(new[] { Def("iec.x", "Contact NO", "Contacts/Auxiliaires") }));
        vm.Library.Details.Should().BeNull();
        vm.Library.SelectedKey = "iec.x";
        var d = vm.Library.Details!;
        (d.Name, d.Key, d.Standard, d.Category).Should().Be(("Contact NO", "iec.x", "IEC", "Contacts/Auxiliaires"));
        d.Pins.Should().Contain("2").And.Contain("13").And.Contain("14");
        d.Dimensions.Should().Contain("10").And.Contain("5").And.Contain("mm");
        vm.Library.SelectedKey = null;
        vm.Library.Details.Should().BeNull();
    }

    [Fact]
    public void Dragging_a_symbol_carries_its_key_in_the_internal_format()
    {
        var data = StaHost.Run(() =>
        {
            var d = Panels.LibraryPanel.DragData("iec.contact.no");
            return (d.GetDataPresent(DragFormats.SymbolKey), d.GetData(DragFormats.SymbolKey) as string);
        });
        data.Should().Be((true, "iec.contact.no"));
    }

    [Fact]
    public void The_library_and_preview_panels_pass_the_theme_audit_and_show_the_card()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new InMemorySymbolCatalog(Many(6)));
        vm.Library.ToggleFavorite("gen.s0000");
        foreach (var g in AllGroups(vm.Library.Categories)) g.IsExpanded = true;
        vm.Library.SelectedKey = "gen.s0000";
        var (stale, card) = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.LibraryPane.IsActive = true;
                win.PreviewPane.IsActive = true;
                Settle(win);
                var found = ThemeAudit.FindStaleBrushes(win, vm.Tokens).Select(s => s.ToString()).ToList();
                var texts = Descendants<TextBlock>(win.PreviewHost).Select(t => t.Text).ToList();
                return (found, texts);
            }
            finally { win.Close(); }
        });
        stale.Should().BeEmpty();
        card.Should().Contain("gen.s0000").And.Contain("Symbole éclairé 0");
    }
}
