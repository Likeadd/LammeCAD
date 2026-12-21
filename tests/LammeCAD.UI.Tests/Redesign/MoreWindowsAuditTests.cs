using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>
/// ComplÃ©ment de <see cref="FullUiAuditTests"/> : fenÃªtres ouvertes par une commande (repÃ©rage, automate, attributs, propriÃ©tÃ©s, articles,
/// Ã©diteurs de symbole et de cartouche, blocs, variantes, bases, DXFâ€¦). MÃªmes planches (<c>artifacts/ui-shots/full</c>) et mÃªme relevÃ©.
/// </summary>
[Collection("MainWindow")]
public class MoreWindowsAuditTests
{
    private readonly ITestOutputHelper _output;
    public MoreWindowsAuditTests(ITestOutputHelper output) => _output = output;

    private static string Dir => Path.Combine(RealSymbols.Root(), "artifacts", "ui-shots", "full");

    public static readonly string[] Windows =
    {
        "tag-settings", "plc-wizard", "plc-config", "attributes", "component-properties", "equipment-picker", "symbol-picker", "symbol-bases",
        "symbol-editor", "titleblock-designer", "project-images", "block-library", "block-insert", "variants", "catalog-duplicates", "dxf-import", "splash",
    };

    public static IEnumerable<object[]> Cases() => Windows.Select(w => new object[] { w });

    private static SymbolInstance PlaceOne(MainViewModel vm)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = "iec.contact.no", Position = new Point2(100, 100) };
        using (var tx = vm.Doc.Begin("jeu d'audit"))
        {
            tx.Add(Comp(1, "K1", Contactor));
            tx.Add(s);
            tx.Commit();
        }
        vm.ActiveFolio!.Selection.Set(new[] { s.Id });
        return s;
    }

    /// <summary>FenÃªtre ouverte comme par l'application : la commande remplit le modÃ¨le par la doublure, la vraie fenÃªtre est construite dessus.</summary>
    internal static Window Open(string name, MainViewModel vm, FakeUi ui, string root)
    {
        Window? win = null;
        switch (name)
        {
            case "tag-settings": ui.TagSettingsEdit = d => win = new TagSettingsWindow(d); vm.Registry.Execute("tag.settings"); break;
            case "plc-wizard": ui.WizardEdit = w => { win = new PlcWizardWindow(w); return false; }; vm.Registry.Execute("plc.io.wizard"); break;
            case "plc-config": ui.PlcConfigure = c => { win = new PlcConfiguratorWindow(c); return false; }; vm.Registry.Execute("plc.configure.new"); break;
            case "attributes": PlaceOne(vm); ui.AttributesEdit = g => win = new AttributesWindow(g, () => null); vm.Registry.Execute("component.attribute.edit"); break;
            case "component-properties": PlaceOne(vm); ui.ComponentEdit = f => { win = new ComponentPropertiesWindow(f); return false; }; vm.Registry.Execute("component.edit.properties"); break;
            case "equipment-picker":
                vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(root, "articles.vlib"), "EUR"));
                foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
                win = new EquipmentPickerWindow(new EquipmentPickerViewModel(LammeCAD.Domain.Articles.EquipmentItem.Index(vm.ArticleCatalog!.All), null, "K1")); break;
            case "symbol-picker": win = new SymbolPickerWindow(new SymbolPickerViewModel(vm, PlaceOne(vm))); break;
            case "symbol-bases": win = new SymbolBasesWindow(new SymbolBasesViewModel(vm)); break;
            case "symbol-editor": vm.SymbolEditorOpener = e => win = new SymbolEditorWindow(e); vm.Registry.Execute("symbol.editor.new"); break;
            case "titleblock-designer": ui.FormEdit = _ => { }; vm.TitleBlockDesignerOpener = (m, d) => win = new TitleBlockDesignerWindow(m, d); vm.Registry.Execute("titleblock.design"); break;
            case "project-images": win = new ProjectImagesWindow(vm); break;
            case "block-library": win = new BlockLibraryWindow(vm, false); break;
            case "block-insert": win = new BlockLibraryWindow(vm, true); break;
            case "variants": win = new VariantsWindow(new VariantsViewModel(vm)); break;
            case "catalog-duplicates": win = new CatalogDuplicatesWindow(Array.Empty<LammeCAD.Domain.Articles.DuplicateGroup>()); break;
            case "dxf-import": win = new DxfImportWindow(vm, Path.Combine(RealSymbols.Root(), "tests", "LammeCAD.Infrastructure.Tests", "references", "g5.dxf")); break;
            case "splash": win = new SplashWindow(); break;
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
        win.Should().NotBeNull(name + " : la commande ouvre sa fenÃªtre");
        win!.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = 0; win.Top = 0;
        if (!win.IsVisible) win.Show();
        ThemeHotSwitchTests.Flush();
        return win;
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
        using var fs = File.Create(Path.Combine(Dir, file));
        enc.Save(fs);
    }

    /// <summary>Audit du 2026-12-21 : la mise en page d'impression affichait les noms internes (« Fit », « FitReduceOnly », « Custom »…).</summary>
    [Fact]
    public void Page_setup_choices_are_translated()
    {
        using var _ = LammeCAD.Application.Localization.Text.Use(LammeCAD.Application.Localization.Text.French);
        foreach (var v in Enum.GetValues<LammeCAD.Domain.Printing.PaperKind>()) PageSetupWindow.Label(v).Should().NotStartWith("print.choice");
        foreach (var v in Enum.GetValues<LammeCAD.Domain.Printing.PaperOrientation>()) PageSetupWindow.Label(v).Should().NotStartWith("print.choice");
        foreach (var v in Enum.GetValues<LammeCAD.Domain.Printing.ScaleMode>()) PageSetupWindow.Label(v).Should().NotBe(v.ToString()).And.NotStartWith("print.choice");
        PageSetupWindow.Label(LammeCAD.Domain.Printing.PaperKind.Custom).Should().NotBe("Custom");
    }

    [Fact]
    public void Amounts_and_bulk_fields_follow_the_interface_language()
    {
        using var _ = LammeCAD.Application.Localization.Text.Use(LammeCAD.Application.Localization.Text.French);
        ReportTexts.Money(0m).Should().Be("0,00");
        ReportTexts.Cell("12.50", 12.5m).Should().Be("12,50");
        ReportTexts.Cell("A.1", null).Should().Be("A.1");
        var conv = new BulkFieldLabel();
        foreach (var f in LammeCAD.Domain.Navigation.BulkEdit.Fields)
        {
            var label = BulkFieldLabel.Of(f);
            label.Should().NotBe(f).And.NotStartWith("bulk.field");
            conv.ConvertBack(label, typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture).Should().Be(f);
        }
        conv.ConvertBack("attr.marque", typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture).Should().Be("attr.marque");
    }

    [ScreenTheory]
    [MemberData(nameof(Cases))]
    public void Audit_window(string name)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var report = StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            vm.UseCatalog(SymbolCatalog());
            vm.Catalog.Set(RealSymbols.FullIec());
            vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Mode = ThemeMode.Dark, Scale = 1.0 } });
            ChromeResources.Apply(vm.Tokens);
            var win = Open(name, vm, ui, rig.Root);
            try
            {
                var root = (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
                Shot(root, name + ".png");
                return P26WindowShotsTests.Findings(win, root, vm.Tokens).Concat(FullUiAuditTests.Ovals(root)).Select(f => $"{name} | {f}").Distinct().ToList();
            }
            finally
            {
                if (win.IsLoaded) win.Close();
                ThemeHotSwitchTests.Flush();
            }
        });
        File.WriteAllLines(Path.Combine(Dir, name + ".findings.txt"), report);
        foreach (var l in report) _output.WriteLine(l);
        File.Exists(Path.Combine(Dir, name + ".png")).Should().BeTrue();
    }
}
