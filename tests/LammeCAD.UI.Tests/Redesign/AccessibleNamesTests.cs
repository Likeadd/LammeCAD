using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>
/// Chaque champ, liste, grille ou bouton sans texte de toutes les fenêtres auditées (<see cref="FullUiAuditTests"/>, <see cref="MoreWindowsAuditTests"/>)
/// a un nom lu par le lecteur d'écran (nom d'automatisation ou libellé associé). Structurel : s'exécute aussi sans écran.
/// </summary>
[Collection("MainWindow")]
public class AccessibleNamesTests
{
    private readonly ITestOutputHelper _output;
    public AccessibleNamesTests(ITestOutputHelper output) => _output = output;

    public static IEnumerable<object[]> Cases() =>
        FullUiAuditTests.Windows.Select(w => new object[] { "full", w })
            .Concat(MoreWindowsAuditTests.Windows.Select(w => new object[] { "more", w }));

    private static IEnumerable<DependencyObject> Tree(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Tree(c)) yield return x;
        }
    }

    private static string Where(FrameworkElement e)
    {
        var chain = new List<string>();
        for (var p = VisualTreeHelper.GetParent(e) as FrameworkElement; p != null && chain.Count < 4; p = VisualTreeHelper.GetParent(p) as FrameworkElement)
            chain.Add(p.GetType().Name + (p.Name.Length > 0 ? "#" + p.Name : ""));
        var tip = e.ToolTip is string t ? " (" + t + ")" : "";
        return e.GetType().Name + (e.Name.Length > 0 ? "#" + e.Name : "") + tip + " < " + string.Join(" < ", chain);
    }

    internal static List<string> Unnamed(FrameworkElement root) =>
        Tree(root).OfType<FrameworkElement>()
            .Where(e => e.IsVisible && e is TextBox or ComboBox or ListBox or DataGrid or Slider or PasswordBox or TreeView or CheckBox or RadioButton or ButtonBase)
            .Where(e => e.TemplatedParent == null && e is not (ComboBoxItem or ListBoxItem) && e is not GridViewColumnHeader { Role: GridViewColumnHeaderRole.Padding })   // en-tête de remplissage, ni focalisable ni lu
            .Where(e => AutomationProperties.GetName(e).Length == 0 && AutomationProperties.GetLabeledBy(e) == null
                        && e is not ContentControl { Content: string { Length: > 0 } } && e is not ContentControl { Content: TextBlock { Text.Length: > 0 } })
            .Select(Where).Distinct().ToList();

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_field_has_an_accessible_name(string set, string name)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var missing = StaHost.Run(() =>
        {
            var vm = name.StartsWith("epure", StringComparison.Ordinal) ? rig.Vm(ui, interfaceMode: "epure") : rig.Vm(ui);
            vm.UseCatalog(SymbolCatalog());
            vm.Catalog.Set(RealSymbols.FullIec());
            vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Mode = ThemeMode.Dark, Scale = 1.0 } });
            ChromeResources.Apply(vm.Tokens);
            var win = set == "full" ? FullUiAuditTests.Open(name, vm) : MoreWindowsAuditTests.Open(name, vm, ui, rig.Root);
            try
            {
                var root = (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
                var list = Unnamed(root);
                if (name == "epure-spaces")
                    foreach (var sp in vm.Chrome.Spaces.ToList())
                    {
                        if (vm.Chrome.OpenSpaceId != sp.Id) vm.Registry.Execute("window.space.toggle", sp.Id);
                        ThemeHotSwitchTests.Flush();
                        list.AddRange(Unnamed(root));
                    }
                if (win is SettingsWindow settings)
                    foreach (var item in settings.SectionList.Items.Cast<object>().ToList())
                    {
                        settings.SectionList.SelectedItem = item;
                        ThemeHotSwitchTests.Flush();
                        list.AddRange(Unnamed(root));
                    }
                return list.Distinct().ToList();
            }
            finally
            {
                if (win.IsLoaded) win.Close();
                ThemeHotSwitchTests.Flush();
            }
        });
        foreach (var m in missing) _output.WriteLine(name + " | " + m);
        missing.Should().BeEmpty(name);
    }
}
