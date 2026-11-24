using System.Windows;
using System.Windows.Media;
using FluentAssertions;
using SkiaSharp;
using VoltCAD.Application.Appearance;
using VoltCAD.Application.Localization;
using VoltCAD.Rendering;
using VoltCAD.TestSupport;
using VoltCAD.UI.ViewModels;
using Xunit;

namespace VoltCAD.UI.Tests;

/// <summary>P16/L6-a : folio personnalisable, theme noir et blanc, commandes appearance.*, invariants A1/A3/A4/A10.</summary>
public class FolioAppearanceTests
{
    private static T OnSta<T>(Func<T> f)
    {
        T? result = default; Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                lock (ThemeTests.PackLock)
                    if (System.Windows.Application.Current == null) _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                result = f();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        if (error != null) throw new InvalidOperationException(error.Message, error);
        return result!;
    }

    private static RgbColor Rgb(Color c) => new(c.R, c.G, c.B);

    // ---------- A1 : defaut identique ----------

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.HighContrast)] [InlineData(ThemeMode.Monochrome)]
    public void A1_default_appearance_gives_exactly_the_current_canvas_palette(ThemeMode m)
    {
        var s = AppearanceSettings.Default with { Interface = new InterfaceAppearance(m) };
        FolioThemeMapper.ToTheme(AppearanceComposer.Folio(s, m)).Should().Be(AppThemes.For(m));
    }

    [Fact]
    public void A1_the_application_copies_of_the_builtin_palettes_equal_the_rendering_ones()
    {
        FolioThemeMapper.ToTheme(FolioPresets.Light).Should().Be(AppThemes.Light);
        FolioThemeMapper.ToTheme(FolioPresets.Dark).Should().Be(AppThemes.Dark);
        FolioThemeMapper.ToTheme(FolioPresets.HighContrast).Should().Be(AppThemes.HighContrast);
        AppThemes.Light.Should().Be(Theme.Light with { Grid = new SKColor(0x7A, 0x86, 0x92) }, "le moteur de rendu n'est pas modifie");
    }

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.HighContrast)] [InlineData(ThemeMode.Monochrome)]
    public void A1_the_eleven_system_colors_of_each_xaml_dictionary_equal_the_interface_palette(ThemeMode m)
    {
        var p = InterfacePalettes.For(m);
        var found = OnSta(() =>
        {
            var d = ThemeDictionaries.Load(m);
            RgbColor C(ResourceKey k) => Rgb(((SolidColorBrush)d[k]).Color);
            return new[]
            {
                C(SystemColors.MenuBrushKey), C(SystemColors.MenuBarBrushKey), C(SystemColors.ControlBrushKey), C(SystemColors.MenuTextBrushKey),
                C(SystemColors.ControlTextBrushKey), C(SystemColors.WindowBrushKey), C(SystemColors.WindowTextBrushKey), C(SystemColors.HighlightBrushKey),
                C(SystemColors.HighlightTextBrushKey), C(SystemColors.ControlLightBrushKey), C(SystemColors.GrayTextBrushKey),
            };
        });
        found.Should().Equal(p.Surface, p.Surface, p.Surface, p.Text, p.Text, p.Window, p.Text, p.Highlight, p.HighlightText, p.SurfaceAlt, p.TextMuted);
    }

    // ---------- commandes ----------

    [Fact]
    public void Interface_set_mono_gives_black_and_white_interface_and_sheet_and_is_persisted()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        int raised = 0; vm.ThemeChanged += () => raised++;
        vm.Registry.Execute("appearance.interface.set", "mono").Should().BeTrue();
        vm.ActiveThemeMode.Should().Be(ThemeMode.Monochrome);
        vm.ThemeSetting.Should().Be(ThemeMode.Monochrome);
        vm.IsDark.Should().BeFalse("le noir et blanc est un fond clair");
        vm.IsHighContrast.Should().BeFalse();
        vm.Options.Theme.Should().Be(FolioThemeMapper.ToTheme(FolioPresets.MonoBlackOnWhite));
        vm.Options.Theme.Ink.Should().Be(SKColors.Black);
        raised.Should().Be(1);
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Monochrome);
        rig.Vm().ActiveThemeMode.Should().Be(ThemeMode.Monochrome, "restaure au demarrage");
    }

    [Theory]
    [InlineData("light", ThemeMode.Light)] [InlineData("DARK", ThemeMode.Dark)] [InlineData("high-contrast", ThemeMode.HighContrast)]
    [InlineData("system", ThemeMode.System)] [InlineData(" mono ", ThemeMode.Monochrome)]
    public void Interface_set_accepts_the_five_ids(string arg, ThemeMode expected)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", arg);
        vm.ThemeSetting.Should().Be(expected);
    }

    [Fact]
    public void Interface_set_unknown_value_changes_nothing_and_is_logged_and_the_prompt_is_used_without_argument()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.interface.set", "klingon");
        vm.ThemeSetting.Should().Be(ThemeMode.Light);
        vm.Results.Should().Contain(m => m.Contains("klingon"));
        ui.Prompt = "dark";
        vm.Registry.Execute("appearance.interface.set");
        vm.ThemeSetting.Should().Be(ThemeMode.Dark);
        ui.Prompt = null;
        vm.Registry.Execute("appearance.interface.set");
        vm.ThemeSetting.Should().Be(ThemeMode.Dark, "invite annulee");
    }

    [Fact]
    public void Folio_set_applies_a_preset_independent_of_the_interface_and_follow_goes_back()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", "dark");
        vm.Registry.Execute("appearance.folio.set", "light");
        vm.Options.Theme.Should().Be(AppThemes.Light, "interface sombre, folio blanc");
        vm.ActiveThemeMode.Should().Be(ThemeMode.Dark);
        vm.Registry.Execute("appearance.interface.set", "light");
        vm.Registry.Execute("appearance.folio.set", "dark");
        vm.Options.Theme.Should().Be(AppThemes.Dark, "interface claire, folio noir = palette sombre actuelle");
        vm.Registry.Execute("appearance.folio.set", "mono-white-on-black");
        vm.Options.Theme.Should().Be(FolioThemeMapper.ToTheme(FolioPresets.MonoWhiteOnBlack));
        vm.Registry.Execute("appearance.folio.set", "follow");
        vm.Options.Theme.Should().Be(AppThemes.Light);
        vm.Registry.Execute("appearance.folio.set", "nope");
        vm.Options.Theme.Should().Be(AppThemes.Light);
        UiSettings.Load(rig.UiDir).Appearance.Folio.Should().Be(new FolioAppearance());
    }

    [Fact]
    public void Folio_color_overrides_one_role_and_default_removes_it_and_a_preset_change_clears_all()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000").Should().BeTrue();
        vm.Options.Theme.Wire.Should().Be(new SKColor(255, 0, 0));
        vm.Options.Theme.Ink.Should().Be(AppThemes.Light.Ink);
        vm.Registry.Execute("appearance.folio.color", "GRID #101010");
        vm.Appearance.Folio.Overrides.Should().Be(new FolioOverrides(Wire: new RgbColor(255, 0, 0), Grid: new RgbColor(16, 16, 16)));
        UiSettings.Load(rig.UiDir).Appearance.Folio.Overrides!.Wire.Should().Be(new RgbColor(255, 0, 0));
        vm.Registry.Execute("appearance.folio.color", "wire default");
        vm.Options.Theme.Wire.Should().Be(AppThemes.Light.Wire);
        vm.Registry.Execute("appearance.folio.set", "dark");
        vm.Appearance.Folio.Overrides.Should().BeNull("changer de palette efface les surcharges");
        vm.Options.Theme.Should().Be(AppThemes.Dark);
    }

    [Fact]
    public void Folio_color_refuses_invisible_drawing_with_nothing_changed_and_warns_on_weak_contrast()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.folio.color", "ink #FFFFFF");   // encre blanche sur papier blanc
        vm.Options.Theme.Should().Be(AppThemes.Light);
        vm.Appearance.Should().Be(AppearanceSettings.Default);
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeFalse("rien n'est ecrit");

        ui.Messages.Clear();
        vm.Registry.Execute("appearance.folio.color", "wire #B0B0B0");   // ~2,2:1 : accepte avec avertissement
        vm.Options.Theme.Wire.Should().Be(new SKColor(0xB0, 0xB0, 0xB0));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        vm.Results.Should().Contain(m => m.Contains("2,2") || m.Contains("2.2"), "avertissement journalise");
    }

    [Theory]
    [InlineData("")] [InlineData("wire")] [InlineData("wire red")] [InlineData("wire #12")] [InlineData("sky #FF0000")] [InlineData("wire #FF0000 x")] [InlineData("wire url(x)")]
    public void Folio_color_bad_arguments_change_nothing(string arg)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.folio.color", arg);
        vm.Appearance.Should().Be(AppearanceSettings.Default);
        vm.Results.Should().NotBeEmpty();
    }

    [Fact]
    public void Reset_asks_for_confirmation_then_goes_back_to_default_light()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.interface.set", "mono");
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        ui.YesNo = false;
        vm.Registry.Execute("appearance.reset");
        vm.ThemeSetting.Should().Be(ThemeMode.Monochrome, "refus : rien ne change");
        ui.YesNo = true;
        vm.Registry.Execute("appearance.reset");
        vm.Appearance.Should().Be(AppearanceSettings.Default);
        vm.Options.Theme.Should().Be(AppThemes.Light);
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(AppearanceSettings.Default);
    }

    [Fact]
    public void Toggle_cycle_is_unchanged_monochrome_leaves_it_for_light_and_the_folio_choice_survives()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", "mono");
        vm.Registry.Execute("view.theme.toggle");
        vm.ThemeSetting.Should().Be(ThemeMode.Light);
        var seen = new List<ThemeMode>();
        for (int i = 0; i < 4; i++) { vm.Registry.Execute("view.theme.toggle"); seen.Add(vm.ThemeSetting); }
        seen.Should().Equal(ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.System, ThemeMode.Light);

        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        vm.Registry.Execute("view.theme.toggle");
        vm.Options.Theme.Wire.Should().Be(new SKColor(255, 0, 0), "la surcharge suit le changement de mode d'interface");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Dark);
    }

    [Fact]
    public void A6_high_contrast_follow_ignores_color_overrides()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        vm.Registry.Execute("appearance.interface.set", "high-contrast");
        vm.Options.Theme.Should().Be(AppThemes.HighContrast);
        vm.Appearance.Folio.Overrides.Should().NotBeNull("conservees pour le retour a un autre mode");
    }

    [Fact]
    public void System_mode_resolves_through_the_probe_and_the_composer()
    {
        using var rig = new Rig();
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = new FakeUi(), AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero,
            SystemTheme = () => new SystemThemeInfo(false, true),
        });
        vm.Registry.Execute("appearance.interface.set", "system");
        vm.ActiveThemeMode.Should().Be(ThemeMode.Dark);
        vm.Options.Theme.Should().Be(AppThemes.Dark);
        vm.Shutdown();
    }

    [Fact]
    public void Every_appearance_command_has_a_localized_title_a_menu_and_a_parity_module()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "appearance.interface.set", "appearance.folio.set", "appearance.folio.color", "appearance.reset" })
        {
            var d = vm.Registry.Find(id);
            d.Should().NotBeNull(id);
            d!.Module.Should().Be("F-17");
            Text.Has("cmd." + id, Text.French).Should().BeTrue(); Text.Has("cmd." + id, Text.English).Should().BeTrue();
        }
    }

    // ---------- A4 : hors document ----------

    [Fact]
    public void A4_appearance_commands_write_no_changeset_and_do_not_touch_revision_or_undo()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        var rev = vm.Doc.Revision; var undo = vm.Doc.UndoName; var dirty = vm.Doc.IsDirty;
        vm.Registry.Execute("appearance.interface.set", "mono");
        vm.Registry.Execute("appearance.folio.set", "mono-white-on-black");
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        vm.Registry.Execute("view.theme.toggle");
        vm.Registry.Execute("appearance.reset");
        vm.Doc.Revision.Should().Be(rev);
        vm.Doc.UndoName.Should().Be(undo);
        vm.Doc.IsDirty.Should().Be(dirty);
        vm.Doc.CanRedo.Should().BeFalse();
        vm.Registry.Execute("edit.undo");
        vm.Appearance.Should().Be(AppearanceSettings.Default, "Ctrl+Z n'annule jamais l'apparence");
        vm.Doc.Folios.Should().HaveCount(1, "Ctrl+Z annule bien la creation du folio");
    }

    [Fact]
    public void A4_the_project_file_never_contains_the_appearance()
    {
        using var rig = new Rig();
        var path = rig.Project();
        var vm = rig.Vm(new FakeUi { SaveFile = path });
        vm.Registry.Execute("appearance.interface.set", "mono");
        vm.Registry.Execute("appearance.folio.color", "wire #123456");
        vm.Registry.Execute("file.save.as").Should().BeTrue();
        File.Exists(path).Should().BeTrue();
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        text.Should().NotContain("Monochrome").And.NotContain("#123456").And.NotContain("AppearanceVersion");
    }

    // ---------- A3 : sorties independantes ----------

    [Fact]
    public void A3_pdf_and_dxf_exports_are_identical_whatever_the_appearance()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
        var svc = new VoltCAD.Application.Exchange.ExportService(vm.Doc, vm.Catalog, vm.PrintSvc, new VoltCAD.Infrastructure.Export.ListWorkbookExport(), new VoltCAD.Infrastructure.Export.DxfFileWriter(), new PdfFolioExport(), new VoltCAD.Infrastructure.Exchange.AtomicFileWriter(), clock: new FixedClock());
        var n = 0;
        (byte[] Pdf, string[] Dxf) Export(Action style)
        {
            style();
            var pdf = rig.Project($"a{n}.pdf");
            svc.ExportPdf(pdf, VoltCAD.Domain.Printing.FolioSelection.Parse("1").Sel, false);
            var dir = rig.Project($"dxf{n++}");
            vm.Registry.Execute("file.export.dxf", new ExportDxfArgs(dir)).Should().BeTrue();
            return (File.ReadAllBytes(pdf), Directory.GetFiles(dir, "*.dxf").OrderBy(x => x).Select(File.ReadAllText).ToArray());
        }
        var c = Export(() => { });
        var a = Export(() => { vm.Registry.Execute("appearance.interface.set", "mono"); vm.Registry.Execute("appearance.folio.set", "mono-white-on-black"); });
        var b = Export(() => { vm.Registry.Execute("appearance.interface.set", "high-contrast"); vm.Registry.Execute("appearance.folio.color", "wire #FF00FF"); });
        a.Pdf.Should().Equal(c.Pdf, "PDF : octets egaux (horloge figee)");
        b.Pdf.Should().Equal(c.Pdf);
        a.Dxf.Should().Equal(c.Dxf);
        b.Dxf.Should().Equal(c.Dxf);
    }

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); }

    // ---------- A10 : cle du cache ----------

    [Fact]
    public void A10_changing_one_palette_color_changes_the_rendered_image_and_raises_a_redraw_on_every_folio()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
        var redraws = new List<int>();
        for (int i = 0; i < vm.Folios.Count; i++) { int k = i; vm.Folios[i].Redraw += () => redraws.Add(k); }

        var before = RenderBytes(vm);
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        var after = RenderBytes(vm);
        after.Should().NotEqual(before, "la cle du cache de raster porte la palette");
        redraws.Distinct().Should().BeEquivalentTo(Enumerable.Range(0, vm.Folios.Count));
        vm.Registry.Execute("appearance.folio.color", "wire default");
        RenderBytes(vm).Should().Equal(before, "retour a la palette d'origine : image d'origine");
    }

    internal static byte[] RenderBytes(MainViewModel vm, int w = 640, int h = 400)
    {
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp)) vm.Folios[0].Render(canvas, w, h);
        return bmp.Bytes;
    }

    // ---------- references et planches ----------

    private static string Root() => RealSymbols.Root();

    private static void CompareWithReference(byte[] pixels, string name, int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bmp.GetPixels(), pixels.Length);
        using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        var dir = Path.Combine(Root(), "tests", "VoltCAD.UI.Tests", "references");
        var path = Path.Combine(dir, name);
        if (Environment.GetEnvironmentVariable("VOLTCAD_UPDATE_REFERENCES") == "1") { Directory.CreateDirectory(dir); File.WriteAllBytes(path, data.ToArray()); }
        File.Exists(path).Should().BeTrue("reference " + name);
        using var expected = SKBitmap.Decode(path);
        expected.Width.Should().Be(w); expected.Height.Should().Be(h);
        int diff = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (expected.GetPixel(x, y) != bmp.GetPixel(x, y)) diff++;
        diff.Should().Be(0, "pixels differents de " + name);
    }

    [Fact]
    public void Reference_mono_black_on_white_sheet()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
        vm.Registry.Execute("appearance.interface.set", "mono");
        CompareWithReference(RenderBytes(vm), "folio-mono-black-on-white.png", 640, 400);
    }

    [Fact]
    public void Reference_mono_white_on_black_sheet()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
        vm.Registry.Execute("appearance.interface.set", "mono");
        vm.Registry.Execute("appearance.folio.set", "mono-white-on-black");
        CompareWithReference(RenderBytes(vm), "folio-mono-white-on-black.png", 640, 400);
    }

    /// <summary>
    /// Planches du folio (blanc, noir, personnalise, noir et blanc) : rendu Skia hors ecran, PNG ecrits dans artifacts/ui-shots/appearance/
    /// puis relus par l'auteur du lot. Pas de fenetre : disponible en session deconnectee.
    /// </summary>
    [Fact]
    public void Boards_of_the_sheet_are_rendered_to_png_for_visual_control()
    {
        var dir = Path.Combine(Root(), "artifacts", "ui-shots", "appearance");
        Directory.CreateDirectory(dir);
        var cases = new (string File, string Label, string[] Commands)[]
        {
            ("folio-white.png", "Folio blanc (palette Clair)", new[] { "appearance.interface.set light" }),
            ("folio-black.png", "Folio noir (palette Sombre)", new[] { "appearance.interface.set light", "appearance.folio.set dark" }),
            ("folio-custom.png", "Folio personnalise (Clair, fils #D62828, grille #2A9D8F, fond #FFF3C4)", new[] { "appearance.interface.set light", "appearance.folio.color wire #D62828", "appearance.folio.color grid #2A9D8F", "appearance.folio.color background #FFF3C4" }),
            ("folio-mono.png", "Noir et blanc (interface et folio)", new[] { "appearance.interface.set mono" }),
            ("folio-mono-inverse.png", "Noir et blanc, folio blanc sur noir", new[] { "appearance.interface.set mono", "appearance.folio.set mono-white-on-black" }),
        };
        var tiles = new List<(string Label, SKBitmap Bmp)>();
        foreach (var (file, label, commands) in cases)
        {
            using var rig = new Rig();
            var vm = rig.Vm();
            ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId);
            foreach (var c in commands) { var i = c.IndexOf(' '); vm.Registry.Execute(c[..i], c[(i + 1)..]); }
            var bmp = new SKBitmap(640, 400);
            using (var canvas = new SKCanvas(bmp)) vm.Folios[0].Render(canvas, 640, 400);
            using (var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(Path.Combine(dir, file), data.ToArray());
            tiles.Add((label, bmp));
        }
        const int margin = 8, labelH = 22, cols = 2, rows = 3;
        using var sheet = new SKBitmap((cols * 640) + ((cols + 1) * margin), (rows * (400 + labelH)) + ((rows + 1) * margin));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(SKColors.Gray);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont { Size = 14 };
            for (int i = 0; i < tiles.Count; i++)
            {
                int x = margin + ((i % cols) * (640 + margin)), y = margin + ((i / cols) * (400 + labelH + margin));
                canvas.DrawText(tiles[i].Label, x, y + 15, font, paint);
                canvas.DrawBitmap(tiles[i].Bmp, x, y + labelH);
            }
        }
        using var png = SKImage.FromBitmap(sheet).Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(dir, "folio-boards.png"), png.ToArray());
        foreach (var t in tiles) t.Bmp.Dispose();
        File.Exists(Path.Combine(dir, "folio-boards.png")).Should().BeTrue();
    }
}
