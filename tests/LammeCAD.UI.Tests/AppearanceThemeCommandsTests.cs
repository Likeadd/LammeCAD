using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Settings;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P16/L6-c : commandes appearance.theme.* (sans fenêtre) ; un thème n'altère jamais le document (A4), un fichier refusé ne change rien (A8).</summary>
public class AppearanceThemeCommandsTests
{
    private static string ThemesDir(Rig rig) => Path.Combine(rig.UiDir, "themes");
    private static string[] ThemeFiles(Rig rig) => Directory.Exists(ThemesDir(rig)) ? Directory.GetFiles(ThemesDir(rig)).Select(f => Path.GetFileName(f)!).OrderBy(x => x, StringComparer.Ordinal).ToArray() : Array.Empty<string>();

    private static string Write(Rig rig, string name, string content)
    {
        var p = Path.Combine(rig.Root, name);
        File.WriteAllText(p, content);
        return p;
    }

    private const string Atelier = """{"format":"lammecad-theme/1","name":"Atelier","interface":{"mode":"Dark","accent":"#2D7FF9","scale":1.25},"folio":{"source":"Preset","presetId":"mono-white-on-black"}}""";

    // ---------- enregistrer ----------

    [Fact]
    public void Save_stores_the_current_appearance_under_the_given_name_without_touching_it()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.interface.set", "dark");
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        var current = vm.Appearance;
        vm.Registry.Execute("appearance.theme.save", "Mon thème").Should().BeTrue();
        vm.Appearance.Should().Be(current);
        ThemeFiles(rig).Should().Equal("mon-theme.vctheme");
        var stored = new ThemeStore(ThemesDir(rig)).Find("Mon thème")!;
        stored.ToAppearance().Should().Be(current);
        vm.Results.Should().Contain(m => m.Contains("Mon thème"));
    }

    [Fact]
    public void Save_prompts_without_argument_and_a_cancelled_prompt_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        ui.Prompt = null;
        vm.Registry.Execute("appearance.theme.save");
        ThemeFiles(rig).Should().BeEmpty();
        ui.Prompt = "Via invite";
        vm.Registry.Execute("appearance.theme.save");
        ThemeFiles(rig).Should().Equal("via-invite.vctheme");
    }

    [Fact]
    public void Save_with_an_existing_name_adds_a_suffix_and_says_so()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.theme.save", "Atelier");
        vm.Registry.Execute("appearance.theme.save", "Atelier");
        ThemeFiles(rig).Should().Equal("atelier-2.vctheme", "atelier.vctheme");
        vm.Results.Should().Contain(m => m.Contains("Atelier (2)"));
    }

    [Theory]
    [InlineData("../evil")] [InlineData("CON")] [InlineData("")] [InlineData("a:b")]
    public void Save_refuses_bad_names_with_a_warning_and_writes_nothing(string name)
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.save", name);
        ThemeFiles(rig).Should().BeEmpty();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
    }

    // ---------- appliquer ----------

    [Fact]
    public void Apply_replaces_interface_and_folio_persists_and_a_builtin_theme_resets_customisations()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        vm.Registry.Execute("appearance.theme.apply", "Sombre").Should().BeTrue();
        vm.Appearance.Should().Be(AppearanceSettings.Default with { Interface = new InterfaceAppearance(ThemeMode.Dark) });
        vm.ThemeSetting.Should().Be(ThemeMode.Dark);
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
        vm.Registry.Execute("appearance.theme.apply", "noir et blanc");
        vm.ThemeSetting.Should().Be(ThemeMode.Monochrome);
        vm.Registry.Execute("appearance.theme.apply", "Système");
        vm.ThemeSetting.Should().Be(ThemeMode.System);
    }

    [Fact]
    public void Apply_keeps_the_workstation_window_frame_through_the_command_and_the_dialog_model()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { WindowFrame = WindowFrameMode.Custom } });
        vm.Registry.Execute("appearance.theme.apply", "Sombre").Should().BeTrue();
        vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
        vm.Appearance.Interface.WindowFrame.Should().Be(WindowFrameMode.Custom);
        var dlg = new LammeCAD.UI.ViewModels.AppearanceViewModel(vm, new[] { "Segoe UI" });
        dlg.ApplyTheme("Clair").Should().BeTrue();
        vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Light);
        vm.Appearance.Interface.WindowFrame.Should().Be(WindowFrameMode.Custom);
        dlg.Cancel();
    }

    [Fact]
    public void Apply_a_saved_theme_gives_exactly_its_appearance_and_raises_the_theme_change()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.theme.import", Write(rig, "a.vctheme", Atelier));
        int raised = 0; vm.ThemeChanged += () => raised++;
        vm.Registry.Execute("appearance.theme.apply", "atelier");
        vm.Appearance.Interface.Should().Be(new InterfaceAppearance(ThemeMode.Dark, new RgbColor(0x2D, 0x7F, 0xF9), null, 13, Density.Normal, 1.25));
        vm.Appearance.Folio.Should().Be(new FolioAppearance(FolioSource.Preset, "mono-white-on-black"));
        raised.Should().Be(1);
    }

    [Fact]
    public void Apply_unknown_name_changes_nothing_and_prompts_listing_the_available_themes()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.save", "Perso");
        vm.Registry.Execute("appearance.theme.apply", "inconnu");
        vm.Appearance.Should().Be(AppearanceSettings.Default);
        vm.Results.Should().Contain(m => m.Contains("inconnu"));
        vm.ThemeNames().Should().Equal("Clair", "Sombre", "Noir et blanc", "Contraste élevé", "Système", "Perso");
        ui.Prompt = "perso";
        vm.Registry.Execute("appearance.theme.apply");
        vm.Appearance.Should().Be(AppearanceSettings.Default, "Perso = apparence par défaut enregistrée");
        ui.Prompt = "Sombre";
        vm.Registry.Execute("appearance.theme.apply");
        vm.ThemeSetting.Should().Be(ThemeMode.Dark);
        ui.Prompt = null;
        vm.Registry.Execute("appearance.theme.apply");
        vm.ThemeSetting.Should().Be(ThemeMode.Dark, "invite annulée");
    }

    // ---------- importer ----------

    [Fact]
    public void Import_stores_a_normalised_copy_does_not_apply_it_and_never_touches_the_document()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var rev = vm.Doc.Revision; var undo = vm.Doc.UndoName; var dirty = vm.Doc.IsDirty;
        var src = Write(rig, "x.vctheme", Atelier);
        vm.Registry.Execute("appearance.theme.import", src).Should().BeTrue();
        ThemeFiles(rig).Should().Equal("atelier.vctheme");
        File.ReadAllBytes(Path.Combine(ThemesDir(rig), "atelier.vctheme")).Should().NotEqual(File.ReadAllBytes(src));
        vm.Appearance.Should().Be(AppearanceSettings.Default, "importer n'applique pas");
        vm.Doc.Revision.Should().Be(rev); vm.Doc.UndoName.Should().Be(undo); vm.Doc.IsDirty.Should().Be(dirty);
        vm.Results.Should().Contain(m => m.Contains("Atelier"));
        ui.Messages.Should().BeEmpty();
    }

    [Fact]
    public void Import_without_argument_uses_the_file_picker_and_a_cancelled_picker_does_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        ui.OpenFile = null;
        vm.Registry.Execute("appearance.theme.import");
        ThemeFiles(rig).Should().BeEmpty();
        ui.OpenFile = Write(rig, "p.vctheme", Atelier);
        vm.Registry.Execute("appearance.theme.import");
        ThemeFiles(rig).Should().Equal("atelier.vctheme");
    }

    [Theory]
    [InlineData("not json", "syntax")]
    [InlineData("""{"format":"lammecad-theme/2","name":"A"}""", "newer")]
    [InlineData("""{"format":"lammecad-theme/1","name":"..\\x"}""", "name")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","interface":{"fontFamily":"..\\..\\x"}}""", "font")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","interface":{"accent":"url(x)"}}""", "color")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"ink":"#FFFFFF"}}}""", "contrast")]
    public void A_refused_import_shows_the_rule_and_changes_neither_the_appearance_nor_the_folder(string content, string rule)
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.save", "Existant");
        var before = ThemeFiles(rig); var appearance = vm.Appearance;
        vm.Registry.Execute("appearance.theme.import", Write(rig, "bad.vctheme", content));
        ThemeFiles(rig).Should().Equal(before);
        vm.Appearance.Should().Be(appearance);
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains(Text.Get("appearance.rule." + rule)));
        vm.Results.Should().Contain(m => m.Contains(Text.Get("appearance.rule." + rule)));
    }

    [Fact]
    public void A_missing_or_oversized_file_is_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.import", Path.Combine(rig.Root, "absent.vctheme"));
        var big = Path.Combine(rig.Root, "big.vctheme"); File.WriteAllBytes(big, new byte[ThemeFileCodec.MaxBytes + 1]);
        vm.Registry.Execute("appearance.theme.import", big);
        ui.Messages.Should().HaveCount(2).And.OnlyContain(m => m.StartsWith("warn:"));
        ThemeFiles(rig).Should().BeEmpty();
    }

    [Fact]
    public void Import_of_weak_contrast_is_accepted_with_a_warning()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.import", Write(rig, "w.vctheme", """{"format":"lammecad-theme/1","name":"Pâle","folio":{"overrides":{"wire":"#B0B0B0"}}}"""));
        ThemeFiles(rig).Should().Equal("pale.vctheme");
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains("wire/paper"));
    }

    // ---------- exporter ----------

    [Fact]
    public void Export_writes_the_canonical_file_to_the_chosen_path_and_the_exported_file_can_be_imported_back()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.import", Write(rig, "a.vctheme", Atelier));
        ui.SaveFile = Path.Combine(rig.Root, "out.vctheme");
        vm.Registry.Execute("appearance.theme.export", "Atelier").Should().BeTrue();
        var stored = File.ReadAllBytes(Path.Combine(ThemesDir(rig), "atelier.vctheme"));
        File.ReadAllBytes(ui.SaveFile).Should().Equal(stored, "export canonique = copie normalisée");
        vm.Results.Should().Contain(m => m.Contains("out.vctheme"));
        // export d'un thème intégré
        ui.SaveFile = Path.Combine(rig.Root, "sombre.vctheme");
        vm.Registry.Execute("appearance.theme.export", "Sombre");
        ThemeFileCodec.TryParse(File.ReadAllBytes(ui.SaveFile)).Theme!.Interface.Mode.Should().Be(ThemeMode.Dark);
        // réimport sous un autre nom de fichier source : suffixe
        vm.Registry.Execute("appearance.theme.import", ui.SaveFile);
        new ThemeStore(ThemesDir(rig)).List().Select(t => t.Name).Should().Equal("Atelier", "Sombre (2)");
    }

    [Fact]
    public void Export_unknown_theme_or_cancelled_picker_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        ui.SaveFile = Path.Combine(rig.Root, "none.vctheme");
        vm.Registry.Execute("appearance.theme.export", "inconnu");
        File.Exists(ui.SaveFile).Should().BeFalse();
        ui.SaveFile = null;
        vm.Registry.Execute("appearance.theme.export", "Sombre");
        Directory.GetFiles(rig.Root, "*.vctheme").Should().BeEmpty();
    }

    // ---------- supprimer ----------

    [Fact]
    public void Delete_asks_for_confirmation_removes_the_saved_theme_and_refuses_builtin_ones()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.theme.save", "Perso");
        ui.YesNo = false;
        vm.Registry.Execute("appearance.theme.delete", "Perso");
        ThemeFiles(rig).Should().Equal("perso.vctheme");
        ui.YesNo = true;
        vm.Registry.Execute("appearance.theme.delete", "perso");
        ThemeFiles(rig).Should().BeEmpty();
        ui.Messages.Clear();
        vm.Registry.Execute("appearance.theme.delete", "Clair");
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        vm.Registry.Execute("appearance.theme.delete", "fantome");
        vm.Results.Should().Contain(m => m.Contains("fantome"));
    }

    // ---------- invariants ----------

    [Fact]
    public void A4_theme_commands_write_no_changeset_and_do_not_touch_revision_undo_or_the_project_file()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var rev = vm.Doc.Revision; var undo = vm.Doc.UndoName; var dirty = vm.Doc.IsDirty;
        ui.SaveFile = Path.Combine(rig.Root, "e.vctheme");
        vm.Registry.Execute("appearance.theme.save", "T");
        vm.Registry.Execute("appearance.theme.import", Write(rig, "a.vctheme", Atelier));
        vm.Registry.Execute("appearance.theme.apply", "Atelier");
        vm.Registry.Execute("appearance.theme.export", "Atelier");
        vm.Registry.Execute("appearance.theme.delete", "T");
        vm.Doc.Revision.Should().Be(rev); vm.Doc.UndoName.Should().Be(undo); vm.Doc.IsDirty.Should().Be(dirty); vm.Doc.CanRedo.Should().BeFalse();
        vm.Registry.Execute("edit.undo");
        vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark, "Ctrl+Z n'annule jamais l'apparence");
    }

    [Fact]
    public void A_theme_changes_the_screen_palette_only_never_the_print_palette_inputs()
    {
        // La palette d'impression ne dépend pas de l'apparence (A3) : appliquer un thème sombre à folio « blanc sur noir » ne change que Options.Theme.
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.theme.import", Write(rig, "a.vctheme", Atelier));
        var before = vm.Options.Theme;
        vm.Registry.Execute("appearance.theme.apply", "Atelier");
        vm.Options.Theme.Should().NotBe(before);
        vm.Options.Theme.Should().Be(FolioThemeMapper.ToTheme(FolioPresets.MonoWhiteOnBlack));
    }

    [Fact]
    public void Theme_commands_are_registered_with_localised_labels_in_the_view_menu()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "save", "apply", "import", "export", "delete" })
        {
            var c = vm.Registry.Find("appearance.theme." + id);
            c.Should().NotBeNull(id);
            Text.Get("cmd.appearance.theme." + id).Should().NotBeNullOrEmpty();
        }
    }

    [Fact]
    public void A_write_failure_of_the_store_is_a_message_and_the_session_continues()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(ThemesDir(rig), "un fichier à la place du dossier");   // le dossier ne peut pas être créé
        vm.Registry.Execute("appearance.theme.save", "T");
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        vm.Registry.Execute("appearance.interface.set", "dark");
        vm.ThemeSetting.Should().Be(ThemeMode.Dark);
    }
}
