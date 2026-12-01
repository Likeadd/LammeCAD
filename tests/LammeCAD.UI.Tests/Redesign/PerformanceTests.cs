using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Mesure définie en Release (spec 18 § 9) : ignorée avec son motif dans une compilation Debug, jamais simulée.</summary>
public sealed class ReleaseFactAttribute : FactAttribute
{
    public ReleaseFactAttribute()
    {
#if DEBUG
        Skip = "Mesure de performance définie en Release : dotnet test -c Release --filter Category=Perf.";
#endif
    }
}

[CollectionDefinition("perf-ui", DisableParallelization = true)]
public sealed class PerfUiCollection { }

/// <summary>
/// Spec 18 § 9 : mesures de la fenêtre principale sur un projet de 200 folios, 20 000 symboles et 40 000 fils (médiane de 5). Les seuils sont ceux
/// de la spec, mesurés en Release ; une mesure dépassée fait échouer le test (consignée dans PROGRESS, jamais neutralisée).
/// </summary>
[Collection("perf-ui")]
public class PerformanceTests
{
    private const int FolioCount = 200, SymbolsPerFolio = 100;

    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    private static void BuildProject(string path)
    {
        var doc = ProjectDocument.CreateNew("Perf");
        using (var tx = doc.Begin("jeu de mesure"))
        {
            var folios = new List<EntityId> { doc.Folios.Single().Id };
            for (int n = 2; n <= FolioCount; n++)
            {
                var folio = ProjectDefaults.NewFolio(doc.Info, EntityId.New(), "F" + n, n);
                tx.Add(folio);
                folios.Add(folio.Id);
            }
            foreach (var folio in folios)
            {
                for (int i = 0; i < SymbolsPerFolio; i++)
                {
                    double x = 20 + (25 * (i % 10)), y = 25 + (25 * (i / 10));
                    tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = ElectricalScene.Term, Position = new Point2(x, y) });
                    tx.Add(new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(x, y - 5), new Point2(x, y - 10)) });
                    tx.Add(new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(x, y + 5), new Point2(x, y + 10)) });
                }
            }
            tx.Commit();
        }
        ProjectStore.Save(doc, new LammeCAD.Application.Revisions.RevisionLog(), path);
    }

    private static double Time(Action a)
    {
        var watch = Stopwatch.StartNew();
        a();
        ThemeHotSwitchTests.Flush();
        return watch.Elapsed.TotalMilliseconds;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static long Memory()
    {
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        return GC.GetTotalMemory(true);
    }

    [ReleaseFact]
    [Trait("Category", "Perf")]
    public void Large_project_measures_stay_within_the_spec_thresholds()
    {
        using var rig = new Rig();
        var path = rig.Project("perf.vcad");
        BuildProject(path);
        var results = new List<(string Name, double Value, double Limit, string Unit)>();
        StaHost.Run(() =>
        {
            // fenêtre utilisable : création, affichage, ouverture du projet, premier rendu
            var opening = new List<double>();
            MainViewModel? vm = null;
            MainWindow? win = null;
            for (int run = 0; run < 5; run++)
            {
                if (win != null) { win.Close(); vm!.Shutdown(); ThemeHotSwitchTests.Flush(); }
                opening.Add(Time(() =>
                {
                    vm = rig.Vm(new FakeUi { YesNoCancel = false });
                    vm.UseCatalog(ElectricalScene.Catalog());
                    win = ThemeHotSwitchTests.Show(vm, 1366, 768);
                    vm.Open(path);
                }));
            }
            results.Add(("fenêtre utilisable", Median(opening), 5000, "ms"));
            try
            {
                vm!.Folios.Should().HaveCount(FolioCount);
                vm.Doc.All<SymbolInstance>().Should().HaveCount(FolioCount * SymbolsPerFolio);
                vm.Doc.All<Wire>().Should().HaveCount(2 * FolioCount * SymbolsPerFolio);

                results.Add(("bascule de thème", Median(Enumerable.Range(0, 5).Select(i =>
                    Time(() => vm.Registry.Execute("appearance.interface.set", i % 2 == 0 ? "dark" : "light")))), 300, "ms"));
                results.Add(("changement de folio", Median(Enumerable.Range(0, 5).Select(i => Time(() => vm.ActiveFolio = vm.Folios[5 + i]))), 200, "ms"));
                // jusqu'à l'inactivité (même borne que les autres mesures) ; la durée jusqu'au rendu seul est consignée à titre indicatif
                var rendered = new List<double>();
                results.Add(("afficher / masquer un panneau", Median(Enumerable.Range(0, 6).Select(_ => Time(() =>
                {
                    var watch = Stopwatch.StartNew();
                    vm.Registry.Execute("window.panel.library");
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                    rendered.Add(watch.Elapsed.TotalMilliseconds);
                }))), 100, "ms"));
                _output.WriteLine($"panneau rendu à l'écran : médiane {Median(rendered):0} ms");
                // décomposition indicative : Hide / Show d'AvalonDock seuls, que la commande n'emploie plus pour un panneau seul dans son volet (P26, DockCollapse) :
                // le Show rend le volet visible et AvalonDock reconstruit les grilles jusqu'à la racine (≈ 200 ms quel que soit le contenu)
                foreach (var pid in new[] { "library", "results" })
                {
                    var lib = win!.Dock.Layout.Descendents().OfType<LayoutAnchorable>().SingleOrDefault(a => a.ContentId == pid);
                    if (lib == null) { _output.WriteLine("panneau " + pid + " absent"); continue; }
                    var hide = new List<double>(); var show = new List<double>();
                    for (int k = 0; k < 6; k++)
                    {
                        var w = Stopwatch.StartNew(); lib.Hide(); ThemeHotSwitchTests.Flush(); hide.Add(w.Elapsed.TotalMilliseconds);
                        w.Restart(); lib.Show(); ThemeHotSwitchTests.Flush(); show.Add(w.Elapsed.TotalMilliseconds);
                    }
                    _output.WriteLine($"décomposition AvalonDock {pid} : Hide {Median(hide):0} ms, Show {Median(show):0} ms");
                }

                // clic de panneau sans effet sur le dessin : aucun repaint demandé
                int redraws = 0;
                var folio = vm.ActiveFolio!;
                void Count() => redraws++;
                folio.Redraw += Count;
                win!.ExplorerTabs.SelectedIndex = 1; ThemeHotSwitchTests.Flush();
                win.ResultsTabs.SelectedIndex = 4; ThemeHotSwitchTests.Flush();
                ((LayoutAnchorable)win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a => a.ContentId == "history")).IsActive = true;
                ThemeHotSwitchTests.Flush();
                win.ExplorerTabs.SelectedIndex = 0; ThemeHotSwitchTests.Flush();
                folio.Redraw -= Count;
                results.Add(("repaints pour un clic de panneau", redraws, 0, "repaint(s)"));

                // mémoire : 50 bascules de thème et de panneau, après une première série de mise en régime
                void Toggle(int n)
                {
                    for (int i = 0; i < n; i++)
                    {
                        vm.Registry.Execute("appearance.interface.set", i % 2 == 0 ? "dark" : "light");
                        vm.Registry.Execute("window.panel.library");
                        ThemeHotSwitchTests.Flush();
                    }
                }
                Toggle(10);
                long before = Memory();
                Toggle(50);
                long after = Memory();
                _output.WriteLine($"mémoire gérée : {before / 1048576.0:0.0} Mio puis {after / 1048576.0:0.0} Mio");
                results.Add(("variation de mémoire après 50 bascules", Math.Abs(after - before) * 100.0 / before, 10, "%"));

                // netteté : le canevas rend en pixels physiques (taille × DPI), sans mise à l'échelle d'une image
                var canvas = Descendants<FolioCanvas>(win.Dock).First(c => c.IsVisible);
                var dpi = VisualTreeHelper.GetDpi(canvas);
                canvas.IgnorePixelScaling.Should().BeFalse();
                canvas.InvalidateVisual();
                ThemeHotSwitchTests.Flush();
                ((double)canvas.CanvasSize.Width).Should().BeApproximately(canvas.ActualWidth * dpi.DpiScaleX, 1);
                ((double)canvas.CanvasSize.Height).Should().BeApproximately(canvas.ActualHeight * dpi.DpiScaleY, 1);
                _output.WriteLine($"netteté vérifiée à {dpi.DpiScaleX * 100:0} % seulement (DPI de la session)");
            }
            finally { win!.Close(); }
            return 0;
        });
        foreach (var r in results) _output.WriteLine($"{r.Name} : {r.Value:0.#} {r.Unit} (seuil {r.Limit:0.#})");
        results.Where(r => r.Value > r.Limit).Select(r => $"{r.Name} : {r.Value:0.#} {r.Unit} > {r.Limit:0.#}").Should().BeEmpty();
    }

    [Fact]
    public void The_application_declares_no_animation_of_its_own()
    {
        // spec : animations ≤ 150 ms et nulles quand Windows les désactive. LammeCAD n'en déclare aucune ; les popups à gabarit sont sans animation.
        var ui = Path.Combine(RealSymbols.Root(), "src", "LammeCAD.UI");
        var sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(ui, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                && !f.Contains($"{sep}obj{sep}", StringComparison.Ordinal) && !f.Contains($"{sep}bin{sep}", StringComparison.Ordinal)).ToList();
        files.Should().NotBeEmpty();
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            foreach (var word in new[] { "Storyboard", "BeginAnimation", "DoubleAnimation", "ColorAnimation", "PopupAnimation=\"Fade\"", "PopupAnimation=\"Slide\"" })
                text.Should().NotContain(word, Path.GetFileName(f));
        }
    }
}
