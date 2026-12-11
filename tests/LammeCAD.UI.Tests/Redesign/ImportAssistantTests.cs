using System.Text;
using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec 18 § 8 (L7-g) : assistant d'import et export XML, côté interface (sans boîte de dialogue).</summary>
[Collection("MainWindow")]
public class ImportAssistantTests
{
    private const string GoodXml = "<lammecad-exchange xmlns=\"urn:lammecad:exchange:1\" version=\"1\"><info name=\"Projet X\"/><folio id=\"f\" name=\"F\"/><component id=\"k\" tag=\"K1\"/></lammecad-exchange>";
    private static string LossyXml => GoodXml.Replace("<component", "<placement id=\"p\" folio=\"f\" symbol=\"absent\" x=\"0\" y=\"0\"/><component");

    private static string Write(Rig rig, string name, string content)
    {
        var p = Path.Combine(rig.Root, name);
        File.WriteAllText(p, content, new UTF8Encoding(false));
        return p;
    }

    /// <summary>Aperçu attendu sans changer de thread : le modèle de vue principal appartient au thread du test (vues de collection WPF).</summary>
    private static void Run(ImportAssistantViewModel a) => Wait(Task.Run(() => a.PreviewAsync()));

    private static void Wait(Task t) => t.GetAwaiter().GetResult();

    private static ImportAssistantViewModel Previewed(MainViewModel vm, string path)
    {
        var a = new ImportAssistantViewModel(vm);
        a.SelectFile(path);
        Run(a);
        return a;
    }

    [Fact]
    public void Seexpprj_is_offered_by_the_assistant_in_both_languages()
    {
        using var rig = new Rig();
        using var a = new ImportAssistantViewModel(rig.Vm());
        a.SelectFile(Write(rig, "a.seexpprj", "x"));
        Run(a);
        a.CanCreate.Should().BeFalse("le contenu n'est pas une base lisible");
        foreach (var lang in new[] { Text.French, Text.English })
        {
            Text.Get("exchange.w.filter", lang).Should().Contain("*.seexpprj");
            Text.Get("exchange.probe.seexpprj", lang).Should().Contain("LammeCAD");
        }
    }

    [Fact]
    public void Commands_are_in_the_file_menu_in_both_languages_and_no_command_exports_to_the_proprietary_format()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var (id, fr, en) in new[] { ("file.import.assistant", "Assistant d'import…", "Import assistant…"), ("file.export.xml", "Exporter en XML d'échange…", "Export to exchange XML…") })
        {
            var d = reg.Find(id)!;
            (d.Menu, d.Module, d.DefaultShortcut, d.Title).Should().Be(("Fichier", "F-14", (string?)null, fr));
            Text.Get("cmd." + id, Text.English).Should().Be(en);
            Text.Get("cmd." + id, Text.French).Should().Be(fr);
        }
        reg.All.Should().NotContain(d => d.Id.Contains("see", StringComparison.OrdinalIgnoreCase) || d.Title.Contains("seeprj", StringComparison.OrdinalIgnoreCase));
        reg.Execute("file.import.assistant").Should().BeTrue();
    }

    [Fact]
    public void Xml_becomes_a_modified_project_without_path_only_after_validation()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var doc = vm.Doc;
        using var a = Previewed(vm, Write(rig, "a.xml", GoodXml));
        a.CanCreate.Should().BeFalse("pas encore validé");
        vm.Doc.Should().BeSameAs(doc);
        a.Validate().Should().BeTrue();
        a.CanCreate.Should().BeTrue();
        a.Create().Should().BeTrue();
        vm.Doc.Should().NotBeSameAs(doc);
        vm.Doc.Info!.Name.Should().Be("Projet X");
        vm.CurrentPath.Should().BeNull();
        vm.IsModified.Should().BeTrue();
        vm.Folios.Should().ContainSingle();
    }

    [Fact]
    public void Losses_require_the_acknowledgement()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        using var a = Previewed(vm, Write(rig, "a.xml", LossyXml));
        a.HasLosses.Should().BeTrue();
        a.Validate().Should().BeTrue();
        a.CanCreate.Should().BeFalse();
        a.Create().Should().BeFalse();
        a.Acknowledged = true;
        a.CanCreate.Should().BeTrue();
        a.Create().Should().BeTrue();
        vm.Doc.All<Component>().Should().ContainSingle();
    }

    [Fact]
    public void A_refused_confirmation_keeps_the_modified_current_project_and_the_preview()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = null };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var doc = vm.Doc;
        using var a = Previewed(vm, Write(rig, "a.xml", GoodXml));
        a.Validate();
        a.Create().Should().BeFalse();
        ui.Questions.Should().Be(1);
        vm.Doc.Should().BeSameAs(doc);
        a.CanCreate.Should().BeTrue();
        ui.YesNoCancel = false;
        a.Create().Should().BeTrue();
    }

    [Fact]
    public void A_hostile_or_changed_source_leaves_the_current_document_untouched()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var doc = vm.Doc;
        int revision = doc.Revision;
        using (var a = Previewed(vm, Write(rig, "a.xml", "<!DOCTYPE x>" + GoodXml)))
        {
            a.Rows.Should().Contain(r => r.Outcome == Text.Get("exchange.outcome.Error"));
            a.Validate().Should().BeFalse();
            a.Create().Should().BeFalse();
        }
        var path = Write(rig, "b.xml", GoodXml);
        using (var a = Previewed(vm, path))
        {
            a.Validate();
            File.AppendAllText(path, " ");
            a.Create().Should().BeFalse();
            a.StatusText.Should().Be(Text.Get("exchange.step.source"));
        }
        vm.Doc.Should().BeSameAs(doc);
        doc.Revision.Should().Be(revision);
    }

    [Fact]
    public void A_see_file_is_recognized_explained_and_never_imported()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var path = Write(rig, "a.seeprj", GoodXml);
        using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var a = new ImportAssistantViewModel(vm);
        a.SelectFile(path);
        a.CanPreview.Should().BeFalse();
        a.MessageText.Should().Contain("DXF").And.Contain(Text.Get("exchange.alt.dxf")).And.Contain(Text.Get("exchange.alt.spreadsheet"));
        Run(a);
        a.Validate().Should().BeFalse();
        a.Create().Should().BeFalse();
        a.SelectFile(Path.Combine(rig.Root, "a.sep"));
        a.MessageText.Should().Be(Text.Get("exchange.probe.sep"));
        a.CanPreview.Should().BeFalse();
    }

    [Fact]
    public void Spreadsheet_into_the_current_document_is_one_undo_step()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        using var a = new ImportAssistantViewModel(vm);
        a.SelectFile(Write(rig, "a.csv", "Repère;Description\r\nK1;Contacteur\r\n"));
        a.CanChooseTarget.Should().BeTrue();
        a.IsTable.Should().BeTrue();
        a.Target = ImportTarget.CurrentDocument;
        a.Kind = ExchangeKind.Components;
        Run(a);
        a.Validate().Should().BeTrue(a.StatusText);
        var doc = vm.Doc;
        a.Create().Should().BeTrue(a.StatusText);
        vm.Doc.Should().BeSameAs(doc);
        doc.UndoHistory.Should().ContainSingle();
        doc.All<Component>().Single().Tag.Should().Be("K1");
        a.SelectFile(Path.Combine(rig.Root, "x.xml"));
        a.CanChooseTarget.Should().BeFalse("XML : nouveau projet seulement");
    }

    [Fact]
    public void Changing_an_option_discards_the_validation()
    {
        using var rig = new Rig();
        using var a = new ImportAssistantViewModel(rig.Vm());
        a.SelectFile(Write(rig, "a.csv", "Repère;Description\r\nK1;Contacteur\r\n"));
        Run(a);
        a.Validate().Should().BeTrue();
        a.Target = ImportTarget.CurrentDocument;
        a.CanCreate.Should().BeFalse();
        a.Create().Should().BeFalse();
    }

    [Fact]
    public void Report_csv_neutralizes_formulas_and_lists_lost_relations()
    {
        using var rig = new Rig();
        using var a = Previewed(rig.Vm(), Write(rig, "a.xml", LossyXml.Replace("absent", "=cmd|calc").Replace("</lammecad", "<connection id=\"c\" from=\"p\" fromPin=\"1\" to=\"p\" toPin=\"2\"/><_-x/></lammecad")));
        var csv = Path.Combine(rig.Root, "r.csv");
        a.SaveReport(csv).Should().BeTrue();
        var text = File.ReadAllText(csv);
        text.Should().Contain(Text.Get("exchange.outcome.Missing")).And.Contain(Text.Get("exchange.lost"));
        foreach (var cell in text.Split('\n').SelectMany(l => l.Split(';'))) cell.Should().NotStartWith("=").And.NotStartWith("+").And.NotStartWith("@");
        ImportAssistantViewModel.ReportSheet(ConversionReport.Of("", "", "", new[] { new ConversionItem(ItemOutcome.Missing, "k", "=1+1", "@x") })).Rows[0][2].Should().Be("=1+1");
        LammeCAD.Infrastructure.Export.TableExport.ToCsv(ImportAssistantViewModel.ReportSheet(ConversionReport.Of("", "", "", new[] { new ConversionItem(ItemOutcome.Missing, "k", "=1+1", "@x") }))).Should().Contain("'=1+1").And.Contain("'@x");
    }

    [Fact]
    public void Cancellation_changes_nothing()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var doc = vm.Doc;
        var sb = new StringBuilder();
        for (int i = 0; i < 100_000; i++) sb.Append("<component id=\"k").Append(i).Append("\"/>");
        using var a = new ImportAssistantViewModel(vm);
        a.SelectFile(Write(rig, "a.xml", GoodXml.Replace("<component", sb + "<component")));
        var task = Task.Run(() => a.PreviewAsync());
        SpinWait.SpinUntil(() => a.IsBusy, 5000).Should().BeTrue();
        a.Cancel();
        Wait(task);
        a.StatusText.Should().Be(Text.Get("exchange.w.cancelled"));
        a.IsBusy.Should().BeFalse();
        a.Create().Should().BeFalse();
        vm.Doc.Should().BeSameAs(doc);
        Run(a);
        a.Validate().Should().BeTrue("une annulation n'empêche pas de recommencer");
    }

    [Fact]
    public void Export_xml_writes_a_file_the_assistant_reads_back()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var path = Path.Combine(rig.Root, "e.xml");
        vm.Registry.Execute("file.export.xml", path).Should().BeTrue();
        File.Exists(path).Should().BeTrue();
        vm.Results.Last().Should().Contain("e.xml");
        vm.Doc.IsDirty.Should().BeFalse("l'export ne modifie pas le document");
        var bytes = File.ReadAllBytes(path);
        vm.Registry.Execute("file.export.xml", path);
        ui.Messages.Should().ContainSingle("un fichier existant n'est pas remplacé sans boîte de dialogue");
        File.ReadAllBytes(path).Should().Equal(bytes);
        using var a = Previewed(vm, path);
        a.Validate().Should().BeTrue(a.StatusText);
        a.HasLosses.Should().BeFalse();
    }

    [Fact]
    public void Export_xml_asks_before_writing_a_file_whose_read_back_loses_data()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var folio = vm.Doc.All<Folio>().First().Id;
        using (var tx = vm.Doc.Begin("absent"))
        {
            tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "bibliotheque.absente", Position = new LammeCAD.Domain.Geometry.Point2(50, 50) });
            tx.Commit();
        }
        var path = Path.Combine(rig.Root, "e.xml");
        int asked = ui.Questions;
        vm.Registry.Execute("file.export.xml", path);
        ui.Questions.Should().Be(asked + 1, "la perte est annoncée avant l'écriture");
        File.Exists(path).Should().BeFalse("refus : rien n'est écrit");
        ui.YesNo = true;
        vm.Registry.Execute("file.export.xml", path);
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public void Window_is_modeless_themed_and_its_close_button_closes_it()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var xml = Write(rig, "a.xml", LossyXml);
        ThemeHotSwitchTests.OnSta(() =>
        {
            UiFactories.ImportAssistant.Should().NotBeNull();
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.Monochrome })
            {
                ChromeResources.Apply(AppearanceComposer.Tokens(AppearanceSettings.Default, mode));
                var w = new ImportAssistantWindow(vm) { ShowInTaskbar = false, ShowActivated = false };
                bool closed = false;
                w.Closed += (_, _) => closed = true;
                w.Show();
                w.ViewModel.SelectFile(xml);
                ThemeHotSwitchTests.Flush();
                w.CreateButton.IsEnabled.Should().BeFalse();
                w.AcknowledgeBox.Should().NotBeNull();
                var stale = ThemeAudit.FindStaleBrushes(w, AppearanceComposer.Tokens(AppearanceSettings.Default, mode));
                stale.Should().BeEmpty(string.Join(" ; ", stale.Select(s => s.ToString())));
                w.CloseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                closed.Should().BeTrue();
            }
            ChromeResources.Apply(AppearanceComposer.Tokens(AppearanceSettings.Default, ThemeMode.Light));
            return 0;
        });
    }
}
