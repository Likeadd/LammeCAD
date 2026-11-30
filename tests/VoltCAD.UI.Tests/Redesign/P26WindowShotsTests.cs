using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using VoltCAD.Application.Appearance;
using VoltCAD.Application.Localization;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.TestSupport;
using VoltCAD.UI.Panels;
using VoltCAD.UI.ViewModels;
using Xunit;
using Xunit.Abstractions;
using static VoltCAD.TestSupport.LayoutKit;

namespace VoltCAD.UI.Tests.Redesign;

/// <summary>
/// P26 : audit des fenêtres ajoutées en P22 à P25 (import de catalogue, génération depuis un tableau, dossier, implantation, macros, inspecteur avec
/// libellés de broches, révisions du cartouche) en thème clair et sombre, à l'échelle d'interface 100 % et 150 %. L'audit structurel (pinceaux hors
/// jetons, champs sans nom d'automatisation, textes et contrôles rognés par la mise en page) s'exécute partout ; les planches PNG
/// (<c>artifacts/ui-shots/p26</c>, rendu hors écran RenderTargetBitmap) seulement dans une session avec écran (<see cref="ScreenTheoryAttribute"/>).
/// </summary>
[Collection("MainWindow")]
public class P26WindowShotsTests
{
    private readonly ITestOutputHelper _output;

    public P26WindowShotsTests(ITestOutputHelper output) => _output = output;

    public static readonly string[] Windows =
    {
        "catalog-import", "generation-prompt", "dossier-section", "dossier-number", "layout", "layout-ductfill", "macros", "main-inspector",
        "revisions", "revision-new",
    };

    private static MainViewModel Vm(Rig rig, FakeUi ui, ThemeMode mode, double scale)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(SymbolCatalog());
        vm.Catalog.Set(RealSymbols.FullIec());
        vm.MacroWindowOpener = null;
        vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Mode = mode, Scale = scale } });
        ChromeResources.Apply(vm.Tokens);
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.LayoutSvc.InvalidateCatalog();
        using (var tx = vm.Doc.Begin("jeu d'audit"))
        {
            for (int i = 1; i <= 3; i++) tx.Add(Comp(i, "K" + i, Contactor));
            tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = "iec.contact.no", Position = new Point2(100, 100) });
            tx.Commit();
        }
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Plates = 2, Doors = 2 })).Should().BeTrue();
        return vm;
    }

    private static IReadOnlyList<FormField> Form(MainViewModel vm, FakeUi ui, string command)
    {
        IReadOnlyList<FormField>? fields = null;
        ui.FormEdit = f => fields = f.ToList();
        vm.Registry.Execute(command);
        ui.FormEdit = null;
        fields.Should().NotBeNull("le formulaire de " + command + " est demandé");
        return fields!;
    }

    private static Window Prompt(string title, string label) =>
        (Window)typeof(PromptWindow).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(string), typeof(string), typeof(string) })!
            .Invoke(new object[] { title, label, "" });

    /// <summary>Fenêtre à auditer, affichée ; la racine rendue est sa zone cliente (ou le panneau de la fenêtre principale).</summary>
    private static (Window Window, FrameworkElement Root) Open(string name, MainViewModel vm, FakeUi ui)
    {
        Window win;
        switch (name)
        {
            case "catalog-import": win = new CatalogImportWindow(vm); break;
            case "generation-prompt": win = Prompt(Text.Get("gen.pick.title"), Text.Get("gen.macro.prompt")); break;
            case "dossier-section": win = Prompt(Text.Get("dossier.section.prompt.title"), Text.Get("dossier.section.prompt")); break;
            case "dossier-number": win = new FormWindow(Text.Get("dossier.number.title"), Form(vm, ui, "folio.number.set"), () => null); break;
            case "layout": win = new LayoutWindow(vm); break;
            case "layout-ductfill": win = new FormWindow(Text.Get("cmd.layout.ductfill.settings"), Form(vm, ui, "layout.ductfill.settings"), () => null); break;
            case "revisions": win = new RevisionWindow(vm); break;
            case "revision-new": win = new FormWindow(Text.Get("cmd.titleblock.revision.new"), Form(vm, ui, "titleblock.revision.new"), () => null); break;
            case "macros":
                // même fenêtre que MacroWindows.Show (qui prend pour propriétaire la fenêtre principale de l'application, absente ici)
                win = new Window { Title = Text.Get("p20.panel.name"), Width = 340, Height = 560, Content = new MacroPanel { DataContext = vm, Margin = new Thickness(6) } };
                win.SetResourceReference(Window.BackgroundProperty, "Volt.Surface");
                break;
            case "main-inspector":
                var main = ThemeHotSwitchTests.Show(vm, 1366, 768);
                var symbol = vm.Doc.All<SymbolInstance>().Single();
                vm.ActiveFolio!.Selection.Set(new[] { symbol.Id });
                ThemeHotSwitchTests.Flush();
                return (main, main.Inspector);   // seul l'inspecteur (libellés de broches) relève de l'audit P22-P25
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = 0; win.Top = 0;
        if (!win.IsVisible) win.Show();
        ThemeHotSwitchTests.Flush();
        return (win, (FrameworkElement)VisualTreeHelper.GetChild(win, 0));
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Visuals(c)) yield return x;
        }
    }

    private static string Describe(FrameworkElement e) =>
        e.GetType().Name + (e.Name.Length > 0 ? "#" + e.Name : "") + (e switch
        {
            TextBlock t => " « " + t.Text + " »",
            ContentControl { Content: string s } => " « " + s + " »",
            _ => AutomationProperties.GetName(e) is { Length: > 0 } n ? " [" + n + "]" : "",
        });

    /// <summary>Défauts visibles sans pixels : pinceaux hors jetons, champs sans nom d'automatisation, éléments rognés ou débordant de la fenêtre.</summary>
    internal static List<string> Findings(Window win, FrameworkElement root, InterfaceTokens tokens)
    {
        var list = ThemeAudit.FindStaleBrushes(win, tokens).Select(s => "pinceau : " + s.Element + " " + s.Property + " " + s.Reason + " " + s.Color).ToList();
        var all = Visuals(root).OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
        foreach (var e in all)
        {
            // champ ou contrôle sans nom accessible (le texte d'un bouton ou d'une case lui en tient lieu)
            if (e is TextBox or ComboBox or ListBox or DataGrid or Slider or PasswordBox or TreeView or CheckBox or RadioButton or Button or ToggleButton
                && e.TemplatedParent == null && e is not (ComboBoxItem or ListBoxItem)
                && AutomationProperties.GetName(e).Length == 0 && AutomationProperties.GetLabeledBy(e) == null
                && e is not ContentControl { Content: string { Length: > 0 } }
                && e is not ContentControl { Content: TextBlock { Text.Length: > 0 } })
                list.Add("sans nom d'automatisation : " + Describe(e));
        }
        foreach (var e in all.Where(e => e is TextBlock or ButtonBase or TextBox or ComboBox or Label && e.TemplatedParent is not (ComboBox or TextBoxBase)))
        {
            if (e.ActualWidth <= 0 || e.ActualHeight <= 0) continue;
            if (Ancestor<ScrollViewer>(e) is { } sv && sv.TemplatedParent is not (TextBoxBase or ComboBox) && IsInside(sv, root)) { }   // contenu défilant : jamais « débordant »
            else
            {
                var r = e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                if (r.Right > root.ActualWidth + 0.5 || r.Bottom > root.ActualHeight + 0.5) list.Add($"déborde de la fenêtre ({r.Right:0}×{r.Bottom:0} > {root.ActualWidth:0}×{root.ActualHeight:0}) : " + Describe(e));
            }
            if (e is TextBlock tb && tb.TemplatedParent == null)
            {
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double natural = tb.DesiredSize.Width - tb.Margin.Left - tb.Margin.Right;   // DesiredSize compte la marge, ActualWidth non
                // retour à la ligne ou points de suspension : coupure voulue et signalée
                if (tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None && natural > tb.ActualWidth + 1) list.Add($"texte coupé ({natural:0} > {tb.ActualWidth:0}) : " + Describe(tb));
                tb.InvalidateMeasure();
            }
            else if (LayoutInformation.GetLayoutClip(e) != null && e is not TextBlock) list.Add("contrôle rogné : " + Describe(e));
        }
        return list.Distinct().ToList();
    }

    private static bool IsInside(DependencyObject e, DependencyObject root)
    {
        for (var c = e; c != null; c = VisualTreeHelper.GetParent(c)) if (ReferenceEquals(c, root)) return true;
        return false;
    }

    private static T? Ancestor<T>(DependencyObject d) where T : DependencyObject
    {
        for (var c = VisualTreeHelper.GetParent(d); c != null; c = VisualTreeHelper.GetParent(c)) if (c is T t) return t;
        return null;
    }

    private static void Close(Window win)
    {
        if (win.IsLoaded) win.Close();
        ThemeHotSwitchTests.Flush();
    }

    public static IEnumerable<object[]> Cases() =>
        from w in Windows from mode in new[] { ThemeMode.Light, ThemeMode.Dark } from scale in new[] { 1.0, 1.5 } select new object[] { w, mode, scale };

    [Theory]
    [MemberData(nameof(Cases))]
    public void P22_to_p25_windows_have_no_off_token_brush_unnamed_field_or_clipped_text(string name, ThemeMode mode, double scale)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var findings = StaHost.Run(() =>
        {
            var vm = Vm(rig, ui, mode, scale);
            var (win, root) = Open(name, vm, ui);
            try { return Findings(win, root, vm.Tokens); }
            finally { Close(win); }
        });
        foreach (var f in findings) _output.WriteLine(f);
        findings.Except(Reported.Where(r => r.Window == name).Select(r => r.Finding)).Should().BeEmpty($"{name} {mode} {scale:0.0}");
    }

    /// <summary>
    /// Défauts relevés mais non corrigés ici : fichier modifié en parallèle par un autre lot (Panels/MacroPanel.xaml, lot macros), consignés dans PROGRESS (P26 interface).
    /// Le test échoue dès qu'un nouveau défaut apparaît ; retirer la ligne une fois corrigé.
    /// </summary>
    private static readonly (string Window, string Finding)[] Reported =
    {
        ("macros", "sans nom d'automatisation : ListBox#List"),
    };

    [Fact]
    public void Reported_findings_are_still_present_so_the_list_stays_honest()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var findings = StaHost.Run(() =>
        {
            var vm = Vm(rig, ui, ThemeMode.Light, 1.0);
            var (win, root) = Open("macros", vm, ui);
            try { return Findings(win, root, vm.Tokens); }
            finally { Close(win); }
        });
        findings.Should().Contain(Reported.Select(r => r.Finding), "un défaut corrigé est retiré de la liste des défauts consignés");
    }

    [ScreenTheory]
    [MemberData(nameof(Cases))]
    public void Shot_p22_to_p25_windows(string name, ThemeMode mode, double scale)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var path = Path.Combine(RealSymbols.Root(), "artifacts", "ui-shots", "p26", $"{name}-{(mode == ThemeMode.Dark ? "dark" : "light")}-{scale * 100:0}.png");
        StaHost.Run(() =>
        {
            var vm = Vm(rig, ui, mode, scale);
            var (win, root) = Open(name, vm, ui);
            try
            {
                root.UpdateLayout();
                // l'échelle est celle de l'interface (jeton Volt.Scale : polices, marges, icônes), qui change la mise en page ; rendu à 96 ppp
                const double dpi = 96;
                int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                var bmp = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
                bmp.Render(visual);
                var px = new byte[w * h * 4];
                bmp.CopyPixels(px, w * 4, 0);
                px.Any(b => b != 0).Should().BeTrue("capture réelle non transparente");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(path);
                enc.Save(fs);
            }
            finally { Close(win); }
            return 0;
        });
        File.Exists(path).Should().BeTrue();
    }
}
