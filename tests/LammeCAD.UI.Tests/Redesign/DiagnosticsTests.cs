using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 7 (L7-f) : centre de diagnostic (compteurs, navigation depuis chaque onglet, journal borné, virtualisation).</summary>
[Collection("MainWindow")]
public class DiagnosticsTests
{
    private static T OnSta<T>(Func<T> f) => ThemeHotSwitchTests.OnSta(f);

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static (MainViewModel Vm, ElectricalScene.Cabling Drawing, EntityId Second) Scene(Rig rig)
    {
        var vm = rig.Vm();
        vm.UseCatalog(ElectricalScene.Catalog());
        var d = ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId, 2);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(2));
        var strip = vm.Doc.All<TerminalStrip>().Single();
        var terminals = LammeCAD.Domain.Terminals.TerminalNumbering.Ordered(vm.Doc.Entities.ToList(), strip.Id);
        vm.Registry.Execute("terminal.assign-symbols", new AssignSymbolsArgs(terminals.Select(t => t.Id).ToList(), d.Top.Select(s => s.Id).ToList()));
        vm.Registry.Execute("folio.add");
        return (vm, d, vm.ActiveFolio!.FolioId);
    }

    private static ListViewItem Container(ListView list, object row)
    {
        list.ScrollIntoView(row);
        list.UpdateLayout();
        ThemeHotSwitchTests.Flush();
        var item = Descendants<ListViewItem>(list).FirstOrDefault(i => ReferenceEquals(i.Content, row));
        item.Should().NotBeNull("conteneur de la ligne");
        return item!;
    }

    private static void Click(UIElement target) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });

    private static void Enter(UIElement target) =>
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    [Fact]
    public void A_connection_row_carries_the_entity_it_comes_from()
    {
        using var rig = new Rig();
        var (vm, drawing, second) = Scene(rig);
        vm.Registry.Execute("report.connections");
        vm.ConnectionRows.Should().NotBeEmpty().And.OnlyContain(r => vm.Doc.Contains(r.Item));
        var row = vm.ConnectionRows.First(r => r.Kind == "Bornier");
        vm.ActiveFolio!.FolioId.Should().Be(second);
        vm.NavigateToDiagnostic(row).Should().BeTrue();
        vm.ActiveFolio!.FolioId.Should().Be(vm.Folios[0].FolioId);
        vm.ActiveFolio.Selection.Ids.Should().ContainSingle().Which.Should().Be(drawing.Top[0].Id);
    }

    [Fact]
    public void A_missing_object_gives_a_message_and_no_exception()
    {
        using var rig = new Rig();
        var (vm, _, _) = Scene(rig);
        var gone = EntityId.New();
        object[] rows =
        {
            new IssueRow(default, "k", "s", "f", "d", gone, gone),
            new TagIssueRow(default, "k", "s", "f", "d", gone),
            new TagIssueRow(default, "k", "s", "f", "d", null),
            new ElectricalIssueRow("o", "k", "s", "d", gone, null),
            ConnectionTableRow.Of("k", "l", new LammeCAD.Domain.Terminals.ConnectionRow(gone, 1, "A", "", "", "", "", "", "", "", 0)),
        };
        foreach (var row in rows)
        {
            int lines = vm.Results.Count;
            vm.NavigateToDiagnostic(row).Should().BeFalse();
            vm.Results.Count.Should().Be(lines + 1);
        }
    }

    [Fact]
    public void Click_and_enter_navigate_from_each_of_the_five_tabs()
    {
        using var rig = new Rig();
        var (vm, drawing, second) = Scene(rig);
        vm.Registry.Execute("report.connections");
        vm.Registry.Execute("check.project");
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var target = drawing.Bottom[1];
                vm.TagIssues.Clear();
                vm.TagIssues.Add(new TagIssueRow(default, "k", "s", "f", "d", target.Id));
                vm.ElectricalIssues.Clear();
                vm.ElectricalIssues.Add(new ElectricalIssueRow("o", "k", "s", "d", target.Id, target.Id));
                var finding = vm.CheckPanel.Rows.First(r => r.Target is { } t && vm.Doc.Get(t) is FolioEntity f && f.FolioId != second);
                var tabs = new (ListView List, object Row)[]
                {
                    (win.IssuesList, vm.Issues.First(r => r.FolioId != second)),
                    (win.TagIssuesList, vm.TagIssues[0]),
                    (win.ElectricalIssuesList, vm.ElectricalIssues[0]),
                    (win.ConnectionList, vm.ConnectionRows.First(r => r.Kind == "Bornier")),
                    (win.FindingsList, finding),
                };
                for (int i = 0; i < tabs.Length; i++)
                {
                    foreach (var keyboard in new[] { false, true })
                    {
                        var (list, row) = tabs[i];
                        win.ResultsTabs.SelectedIndex = i;
                        ThemeHotSwitchTests.Flush();
                        vm.ActiveFolio = vm.Folios.Single(f => f.FolioId == second);
                        ThemeHotSwitchTests.Flush();
                        var item = Container(list, row);
                        list.SelectedItem = row;
                        if (keyboard) Enter(item); else Click(item);
                        ThemeHotSwitchTests.Flush();
                        vm.ActiveFolio!.FolioId.Should().NotBe(second, $"onglet {i}, clavier {keyboard}");
                        vm.ActiveFolio.Selection.Count.Should().Be(1, $"onglet {i}, clavier {keyboard}");
                    }
                }
                return 0;
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Tab_badges_show_the_counts_and_hide_at_zero()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(ElectricalScene.Catalog());
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                Border Badge(int tab) => Descendants<Border>((DependencyObject)((TabItem)win.ResultsTabs.Items[tab]).Header).Single(b => b.Tag as string == "Badge");
                string Count(int tab) => ((TextBlock)Badge(tab).Child).Text;
                for (int i = 0; i < 5; i++) Badge(i).Visibility.Should().Be(Visibility.Collapsed, $"onglet {i} : texte '{Count(i)}'");
                win.ResultsTabs.Items.Count.Should().Be(6, "index conservés");

                ElectricalScene.DrawCabling(vm.Doc, vm.Folios[0].FolioId, 2);
                vm.TagIssues.Add(new TagIssueRow(default, "k", "s", "f", "d", null));
                ThemeHotSwitchTests.Flush();
                vm.Issues.Should().NotBeEmpty();
                Badge(0).Visibility.Should().Be(Visibility.Visible);
                Count(0).Should().Be(vm.Issues.Count.ToString());
                Count(1).Should().Be(vm.TagIssues.Count.ToString());
                vm.Registry.Execute("check.project");
                ThemeHotSwitchTests.Flush();
                int total = vm.CheckPanel.Rows.Count;
                total.Should().BePositive();
                vm.CheckPanel.FilterText = "zzz-aucun";
                ThemeHotSwitchTests.Flush();
                Count(4).Should().Be(total.ToString(), "le filtre ne change pas le compteur");
                return 0;
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Journal_keeps_at_most_two_thousand_lines()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        for (int i = 0; i < 2500; i++) vm.Log("ligne " + i);
        vm.Results.Count.Should().Be(2000);
        vm.Results[^1].Should().EndWith("ligne 2499");
        vm.Results[0].Should().EndWith("ligne 500");
    }

    [Fact]
    public void Ten_thousand_findings_realize_at_most_a_hundred_containers()
    {
        using var rig = new Rig();
        var (vm, _, _) = Scene(rig);
        vm.Registry.Execute("check.project");
        var model = vm.CheckPanel.Rows.First().Finding;
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.ResultsTabs.SelectedIndex = 4;
                vm.CheckPanel.Rows.Clear();
                var view = System.Windows.Data.CollectionViewSource.GetDefaultView(vm.CheckPanel.Rows);
                using (view.DeferRefresh()) { }
                for (int i = 0; i < 10_000; i++) vm.CheckPanel.Rows.Add(new FindingRow(model, "s" + i, "F1"));
                ThemeHotSwitchTests.Flush();
                win.FindingsList.UpdateLayout();
                System.Windows.Controls.VirtualizingPanel.GetIsVirtualizingWhenGrouping(win.FindingsList).Should().BeTrue();
                Descendants<ListViewItem>(win.FindingsList).Count().Should().BeInRange(1, 100);
                return 0;
            }
            finally { win.Close(); }
        });
    }
}
