using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>
/// Audit visuel de toutes les fenêtres (thème sombre, 100 %) : planches PNG dans <c>artifacts/ui-shots/full</c> et relevé des défauts
/// (<c>findings.txt</c>) : ceux de <see cref="P26WindowShotsTests.Findings"/> plus les pastilles ovales (cercle ou bouton rond dont largeur ≠ hauteur).
/// Session avec écran seulement (<see cref="ScreenTheoryAttribute"/>).
/// </summary>
[Collection("MainWindow")]
public class FullUiAuditTests
{
    private readonly ITestOutputHelper _output;
    public FullUiAuditTests(ITestOutputHelper output) => _output = output;

    private static string Dir => System.IO.Path.Combine(RealSymbols.Root(), "artifacts", "ui-shots", "full");

    public static readonly string[] Windows =
    {
        "main", "epure", "epure-1920", "epure-spaces", "start", "new-project", "new-folio", "update", "settings", "appearance", "power", "layout", "reports", "revisions", "plugins",
        "import", "export-lists", "export-pdf", "export-dxf", "page-setup", "page-setup-titleblock", "print-preview", "explorer", "catalog",
        "goto", "shortcuts", "shortcut-sheet", "folio-explorer", "data-explorer", "palette", "message", "prompt", "import-assistant", "catalog-versions", "catalog-import",
    };

    public static IEnumerable<object[]> Cases() => Windows.Select(w => new object[] { w });

    internal static Window Open(string name, MainViewModel vm)
    {
        Window win = name switch
        {
            "main" or "epure" or "epure-spaces" => ThemeHotSwitchTests.Show(vm, 1366, 768),
            "epure-1920" => ThemeHotSwitchTests.Show(vm, 1920, 1080),
            "start" => new StartWindow(vm),
            "new-project" => new NewProjectWindow(new NewProjectForm { Name = "Projet", Templates = new[] { ("", "Projet vierge"), ("tpl", "Armoire de commande") } }),
            "new-folio" => new NewFolioWindow(new NewFolioForm { Name = "Folio 2", DefaultName = "Folio 2", CanInsertAfter = true }),
            "update" => new UpdateWindow(new UpdateOffer("0.3.0", "0.3.1", "de l'installation", 93.9, "## Nouveautés\n* Fenêtre **Nouveau folio**\n* Boutons en haut à droite\n* Audit visuel complet\n\n**Full Changelog**: https://github.com/Likeadd/LammeCAD/compare/v0.3.0...v0.3.1", true)),
            "settings" => new SettingsWindow(vm),
            "appearance" => new AppearanceWindow(new AppearanceViewModel(vm, AppearanceViewModel.InstalledFontNames())),
            "power" => new PowerWindow(vm),
            "layout" => new LayoutWindow(vm),
            "reports" => new ReportsWindow(vm),
            "revisions" => new RevisionWindow(vm),
            "plugins" => new PluginWindow(vm),
            "import" => new ImportWindow(vm, null),
            "export-lists" => new ExportWindow(vm, ExportMode.Lists),
            "export-pdf" => new ExportWindow(vm, ExportMode.Pdf),
            "export-dxf" => new ExportWindow(vm, ExportMode.Dxf),
            "page-setup" => new PageSetupWindow(vm, false),
            "page-setup-titleblock" => new PageSetupWindow(vm, true),
            "print-preview" => new PrintPreviewWindow(vm),
            "explorer" => new ExplorerWindow(vm),
            "catalog" => new CatalogWindow(vm),
            "goto" => new GoToWindow(vm),
            "shortcuts" => new ShortcutsWindow(vm),
            "shortcut-sheet" => new ShortcutSheetWindow(vm),
            "folio-explorer" => new FolioExplorerWindow(vm),
            "data-explorer" => new DataExplorerWindow(vm),
            "palette" => new PaletteWindow(vm.Registry),
            "message" => Private<MessageWindow>(new object[] { "Enregistrer les modifications du projet avant de fermer ?", "LammeCAD", MessageButtons.YesNoCancel, MessageKind.Question }),
            "prompt" => Private<PromptWindow>(new object[] { "Renommer le folio", "Nom du folio :", "Folio 1" }),
            "import-assistant" => new ImportAssistantWindow(vm),
            "catalog-versions" => new CatalogVersionsWindow(vm),
            "catalog-import" => new CatalogImportWindow(vm),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = 0; win.Top = 0;
        if (!win.IsVisible) win.Show();
        ThemeHotSwitchTests.Flush();
        return win;
    }

    private static T Private<T>(object[] args) where T : Window =>
        (T)typeof(T).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single(c => c.GetParameters().Length == args.Length).Invoke(args);

    private static IEnumerable<DependencyObject> Tree(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Tree(c)) yield return x;
        }
    }

    /// <summary>Cercles et pastilles d'icône (coins arrondis à la demi-hauteur, sans texte) dont largeur et hauteur diffèrent : ovales.</summary>
    internal static List<string> Ovals(FrameworkElement root)
    {
        var list = new List<string>();
        foreach (var e in Tree(root).OfType<FrameworkElement>().Where(e => e.IsVisible && e.ActualWidth > 0 && e.ActualHeight > 0))
        {
            double w = e.ActualWidth, h = e.ActualHeight;
            if (Math.Abs(w - h) <= 1) continue;
            string where = Owner(e);
            if (e is Ellipse) list.Add($"ellipse {w:0}×{h:0} dans {where}");
            else if (e is Border b && b.CornerRadius.TopLeft >= Math.Min(w, h) / 2 - 0.5 && b.CornerRadius.TopLeft > 2
                     && !Tree(b).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Trim().Length > 0) && Math.Max(w, h) < 80)
                list.Add($"pastille ovale {w:0}×{h:0} (rayon {b.CornerRadius.TopLeft:0}) dans {where}");
        }
        return list.Distinct().ToList();
    }

    private static string Owner(FrameworkElement e)
    {
        var host = e.TemplatedParent as FrameworkElement ?? e;
        var text = host switch
        {
            ContentControl { Content: string s } => " « " + s + " »",
            HeaderedItemsControl { Header: string h } => " « " + h + " »",
            _ => "",
        };
        var tip = host.ToolTip is string t ? " (" + t + ")" : "";
        var name = System.Windows.Automation.AutomationProperties.GetName(host) is { Length: > 0 } n ? " [" + n + "]" : "";
        var parent = VisualTreeHelper.GetParent(host) is FrameworkElement p ? " < " + p.GetType().Name + (p.Name.Length > 0 ? "#" + p.Name : "") : "";
        return host.GetType().Name + (host.Name.Length > 0 ? "#" + host.Name : "") + name + text + tip + parent;
    }

    private static void Shot(FrameworkElement root, string file)
    {
        root.UpdateLayout();
        int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
        if (w <= 0 || h <= 0) return;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        Directory.CreateDirectory(Dir);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(System.IO.Path.Combine(Dir, file));
        enc.Save(fs);
    }

    [ScreenTheory]
    [MemberData(nameof(Cases))]
    public void Audit_window(string name)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var report = StaHost.Run(() =>
        {
            var vm = name.StartsWith("epure", StringComparison.Ordinal) ? rig.Vm(ui, interfaceMode: "epure") : rig.Vm(ui);
            vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Mode = ThemeMode.Dark, Scale = 1.0 } });
            ChromeResources.Apply(vm.Tokens);
            var win = Open(name, vm);
            var lines = new List<string>();
            try
            {
                var pages = new List<(string Suffix, Action? Go)> { ("", null) };
                if (name == "epure-spaces")
                {
                    pages.Clear();
                    foreach (var sp in vm.Chrome.Spaces.ToList())
                        pages.Add(($"-{sp.Id}", () => { if (vm.Chrome.OpenSpaceId != sp.Id) vm.Registry.Execute("window.space.toggle", sp.Id); }));
                }
                if (win is SettingsWindow settings)
                {
                    pages.Clear();
                    int i = 0;
                    foreach (var item in settings.SectionList.Items.Cast<object>().ToList()) pages.Add(($"-{i++:00}", () => settings.SectionList.SelectedItem = item));
                }
                foreach (var (suffix, go) in pages)
                {
                    go?.Invoke();
                    ThemeHotSwitchTests.Flush();
                    var root = (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
                    Shot(root, $"{name}{suffix}.png");
                    foreach (var f in P26WindowShotsTests.Findings(win, root, vm.Tokens).Concat(Ovals(root))) lines.Add($"{name}{suffix} | {f}");
                }
            }
            finally
            {
                if (win.IsLoaded) win.Close();
                ThemeHotSwitchTests.Flush();
            }
            return lines.Distinct().ToList();
        });
        Directory.CreateDirectory(Dir);
        File.WriteAllLines(System.IO.Path.Combine(Dir, name + ".findings.txt"), report);
        foreach (var l in report) _output.WriteLine(l);
        Directory.GetFiles(Dir, name + "*.png").Should().NotBeEmpty();
    }
}
