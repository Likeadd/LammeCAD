using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P14 L4-a : modèles de projet et propriétés au registre de commandes (A1, A5, A7, A8).</summary>
public class ProjectCommandsUiTests
{
    private static readonly string[] Ids = { "file.new.template", "file.template.save", "file.template.delete", "file.project.properties" };

    private sealed class Env : IDisposable
    {
        private readonly Rig _rig = new();
        public FakeUi Ui { get; } = new();
        public MainViewModel Vm { get; }
        public string Templates => Path.Combine(_rig.Root, "templates");

        public Env()
        {
            Vm = new MainViewModel(new MainViewModelOptions
            {
                SettingsDirectory = _rig.Settings, UiSettingsDirectory = _rig.UiDir, AutosaveDirectory = _rig.Autosave, LibraryDirectory = Path.Combine(_rig.Root, "lib"),
                Ui = Ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(_rig.Root, "assets-articles"),
                CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), TemplatesDirectory = Templates,
            });
        }

        public void Dispose() { Vm.Shutdown(); _rig.Dispose(); }
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static ValueMap Map(params (string, string)[] kv) => new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));

    private static ProjectProperties Props(ProjectInfo i, string? name = null, ValueMap? settings = null) =>
        new(name ?? i.Name, i.Client, i.Job, i.Standard, i.Language, settings ?? i.Settings);

    [Fact]
    public void Commands_have_fr_en_titles_no_shortcut_and_live_in_the_file_menu()
    {
        using var env = new Env();
        var reg = env.Vm.Registry;
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            reg.Find(id)!.DefaultShortcut.Should().BeNull(id);
            reg.Find(id)!.Menu.Should().Be("Fichier");
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        reg.Find("file.new")!.Menu.Should().Be("Fichier");
    }

    [Fact]
    public void Properties_apply_is_one_named_undo_step_and_undo_is_exact()
    {
        using var env = new Env();
        var vm = env.Vm;
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("file.project.properties", Props(vm.Doc.Info!, "Renommé", Map((ProjectKeys.Author, "Moi")))).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.UndoName.Should().Be("Propriétés du projet");
        vm.Doc.Info!.Name.Should().Be("Renommé");
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Properties_refused_writes_nothing_and_warns()
    {
        using var env = new Env();
        int steps = env.Vm.Doc.UndoHistory.Count;
        env.Vm.Registry.Execute("file.project.properties", Props(env.Vm.Doc.Info!, ""));
        env.Vm.Doc.UndoHistory.Count.Should().Be(steps);
        env.Ui.Messages.Should().Contain(m => m.StartsWith("warn: "));
    }

    [Fact]
    public void Properties_dialog_accepts_decimal_comma_and_reports_refusals()
    {
        using var env = new Env();
        env.Ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.l4a.props.width"), "594,5");
        env.Vm.Registry.Execute("file.project.properties", null);
        env.Vm.Doc.Info!.Settings[ProjectKeys.FolioWidth].Should().Be("594.5");

        int steps = env.Vm.Doc.UndoHistory.Count;
        env.Ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.l4a.props.width"), "10");
        env.Vm.Registry.Execute("file.project.properties", null);
        env.Vm.Doc.UndoHistory.Count.Should().Be(steps);
        env.Ui.Messages.Should().Contain(m => m.StartsWith("form: "));
    }

    [Fact]
    public void A7_folio_add_uses_project_defaults_and_ignores_unreadable_values()
    {
        using var env = new Env();
        var vm = env.Vm;
        vm.Registry.Execute("file.project.properties", Props(vm.Doc.Info!, settings: Map((ProjectKeys.FolioWidth, "594"), (ProjectKeys.FolioColumns, "12"))));
        vm.Registry.Execute("folio.add", null).Should().BeTrue();
        var added = vm.Doc.Folios.OrderBy(f => f.Number).Last();
        added.Width.Should().Be(594);
        added.Columns.Should().Be(12);
        vm.Doc.Folios.OrderBy(f => f.Number).First().Width.Should().Be(420, "folios existants inchangés");

        using (var tx = vm.Doc.Begin("x")) { tx.Update(vm.Doc.Info! with { Settings = Map((ProjectKeys.FolioWidth, "abc")) }); tx.Commit(); }
        vm.Registry.Execute("folio.add", null);
        vm.Doc.Folios.OrderBy(f => f.Number).Last().Width.Should().Be(420);
    }

    [Fact]
    public void A1_save_as_template_then_create_from_it_replaces_the_document_cleanly()
    {
        using var env = new Env();
        var vm = env.Vm;
        vm.Registry.Execute("folio.add", null);
        var source = vm.Doc.Entities.Where(e => e is not ProjectInfo).OrderBy(e => e.Id.Value).ToList();
        vm.IsModified.Should().BeTrue();
        vm.Registry.Execute("file.template.save", new SaveTemplateArgs("Mon modèle", "desc")).Should().BeTrue();
        vm.IsModified.Should().BeTrue("l'enregistrement d'un modèle ne marque rien « enregistré »");
        env.Ui.Messages.Should().NotContain(m => m.StartsWith("warn: ") || m.StartsWith("error: "));
        var id = vm.Templates.List().Single().Id;

        env.Ui.YesNoCancel = false;   // « ne pas enregistrer »
        vm.Registry.Execute("file.new.template", new NewFromTemplateArgs(id, "Neuf")).Should().BeTrue();
        vm.Doc.Info!.Name.Should().Be("Neuf");
        vm.IsModified.Should().BeFalse();
        vm.Doc.CanUndo.Should().BeFalse();
        vm.Doc.Entities.Where(e => e is not ProjectInfo).OrderBy(e => e.Id.Value).Should().Equal(source);
    }

    [Fact]
    public void Create_from_builtin_template_gives_expected_document()
    {
        using var env = new Env();
        env.Ui.YesNoCancel = false;
        env.Vm.Registry.Execute("file.new.template", new NewFromTemplateArgs("ansi-b", "US")).Should().BeTrue();
        var info = env.Vm.Doc.Info!;
        info.Name.Should().Be("US");
        info.Standard.Should().Be("ANSI");
        var f = env.Vm.Doc.Folios.Single();
        (f.Width, f.Height).Should().Be((431.8, 279.4));
        env.Vm.IsModified.Should().BeFalse();
    }

    [Fact]
    public void Create_from_template_cancelled_discard_keeps_document()
    {
        using var env = new Env();
        env.Vm.Registry.Execute("folio.add", null);
        var before = Snap(env.Vm);
        env.Ui.YesNoCancel = null;
        env.Vm.Registry.Execute("file.new.template", new NewFromTemplateArgs("iec-a3", "X"));
        Snap(env.Vm).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Unknown_template_or_bad_name_asks_no_question_and_changes_nothing()
    {
        using var env = new Env();
        env.Vm.Registry.Execute("folio.add", null);
        var before = Snap(env.Vm);
        env.Vm.Registry.Execute("file.new.template", new NewFromTemplateArgs("inconnu", "X"));
        env.Vm.Registry.Execute("file.new.template", new NewFromTemplateArgs("iec-a3", "  "));
        Snap(env.Vm).Should().BeEquivalentTo(before);
        env.Ui.Questions.Should().Be(0);
        env.Ui.Messages.Count(m => m.StartsWith("warn: ")).Should().Be(2);
    }

    [Fact]
    public void Overwrite_asks_confirmation_and_declining_keeps_old_template()
    {
        using var env = new Env();
        var vm = env.Vm;
        vm.Registry.Execute("file.template.save", new SaveTemplateArgs("M", "ancien"));
        env.Ui.YesNo = false;
        vm.Registry.Execute("file.template.save", new SaveTemplateArgs("m", "nouveau"));
        env.Ui.Questions.Should().Be(1);
        vm.Templates.List().Single().Description.Should().Be("ancien");
        env.Ui.YesNo = true;
        vm.Registry.Execute("file.template.save", new SaveTemplateArgs("m", "nouveau"));
        vm.Templates.List().Single().Description.Should().Be("nouveau");
    }

    [Fact]
    public void Delete_template_needs_confirmation()
    {
        using var env = new Env();
        var vm = env.Vm;
        vm.Registry.Execute("file.template.save", new SaveTemplateArgs("M"));
        var id = vm.Templates.List().Single().Id;
        env.Ui.YesNo = false;
        vm.Registry.Execute("file.template.delete", id);
        vm.Templates.List().Should().HaveCount(1);
        env.Ui.YesNo = true;
        vm.Registry.Execute("file.template.delete", id);
        vm.Templates.List().Should().BeEmpty();
        vm.Registry.Execute("file.template.delete", null);
        env.Ui.Messages.Should().Contain(m => m.StartsWith("info: "));
    }

    [Fact]
    public void Interactive_new_from_template_form_picks_builtin_by_label()
    {
        using var env = new Env();
        env.Ui.YesNoCancel = false;
        env.Ui.FormEdit = f =>
        {
            FakeUi.Fill(f, Text.Get("p14.l4a.tpl.choose"), f[0].Choices![1]);
            FakeUi.Fill(f, Text.Get("p14.l4a.tpl.name"), "Dialogue");
        };
        env.Vm.Registry.Execute("file.new.template", null);
        env.Vm.Doc.Info!.Name.Should().Be("Dialogue");
        env.Vm.Doc.Info.Standard.Should().Be("ANSI");
    }
}
