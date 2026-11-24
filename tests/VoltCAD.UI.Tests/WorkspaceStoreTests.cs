using System.Text;
using AvalonDock.Layout;
using FluentAssertions;
using VoltCAD.UI.Workspaces;
using Xunit;

namespace VoltCAD.UI.Tests;

/// <summary>Spec 15 § 6.3 : espaces de travail (fichiers <c>.layout.xml</c>), entrée non fiable (I14), écriture atomique (I13).</summary>
public class WorkspaceStoreTests
{
    private const string Layout = "<LayoutRoot><RootPanel Orientation=\"Horizontal\"><LayoutAnchorablePane DockWidth=\"200\"><LayoutAnchorable ContentId=\"explorer\" /></LayoutAnchorablePane></RootPanel></LayoutRoot>";

    private static WorkspaceStore Store(Rig rig) => new(Path.Combine(rig.Root, "workspaces"));

    [Fact]
    public void Save_then_list_load_and_delete_round_trip_the_xml_exactly()
    {
        using var rig = new Rig();
        var s = Store(rig);
        s.List().Should().BeEmpty();
        s.Save("Dessin", Layout);
        s.Save("alpha", Layout);
        s.List().Should().Equal("alpha", "Dessin");
        var r = s.Load("Dessin");
        r.IsOk.Should().BeTrue();
        r.Value.Should().Be(Layout);
        File.Exists(Path.Combine(rig.Root, "workspaces", "Dessin.layout.xml")).Should().BeTrue();
        s.Delete("Dessin");
        s.List().Should().Equal("alpha");
        s.Delete("Dessin");      // idempotent
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a:b")]
    [InlineData("a\"b")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a|b")]
    [InlineData("a?b")]
    [InlineData("a*b")]
    [InlineData("a\tb")]
    [InlineData("CON")]
    [InlineData("CONIN$")]
    [InlineData("conout$")]
    [InlineData("COM0")]
    [InlineData("lpt0.x")]
    [InlineData("COM²")]
    [InlineData("con")]
    [InlineData("Nul")]
    [InlineData("COM1")]
    [InlineData("lpt9")]
    [InlineData("aux.txt")]
    [InlineData(" espace")]
    [InlineData("espace ")]
    [InlineData("point.")]
    [InlineData("last")]
    [InlineData("LAST")]
    public void Invalid_names_are_refused_and_write_nothing(string name)
    {
        using var rig = new Rig();
        var s = Store(rig);
        WorkspaceStore.CheckName(name).Should().NotBeNull();
        FluentActions.Invoking(() => s.Save(name, Layout)).Should().Throw<ArgumentException>();
        s.Load(name).IsOk.Should().BeFalse();
        s.List().Should().BeEmpty();
        Directory.Exists(Path.Combine(rig.Root, "workspaces")).Should().BeFalse("un refus ne crée rien");
    }

    [Fact]
    public void Name_of_64_chars_is_accepted_and_65_refused()
    {
        WorkspaceStore.CheckName(new string('a', 64)).Should().BeNull();
        WorkspaceStore.CheckName(new string('a', 65)).Should().NotBeNull();
        WorkspaceStore.CheckName("Espace été 2").Should().BeNull();
    }

    [Fact]
    public void Hostile_xml_is_refused_on_load_and_on_save()
    {
        using var rig = new Rig();
        var s = Store(rig);
        var dir = Path.Combine(rig.Root, "workspaces");
        s.Save("ok", Layout);
        Directory.CreateDirectory(dir);
        var dtd = "<!DOCTYPE LayoutRoot [<!ENTITY x \"boum\">]><LayoutRoot>&x;</LayoutRoot>";
        File.WriteAllText(Path.Combine(dir, "dtd.layout.xml"), dtd);
        File.WriteAllText(Path.Combine(dir, "tronque.layout.xml"), Layout[..(Layout.Length / 2)]);
        File.WriteAllText(Path.Combine(dir, "racine.layout.xml"), "<Autre/>");
        File.WriteAllBytes(Path.Combine(dir, "gros.layout.xml"), Encoding.UTF8.GetBytes("<LayoutRoot>" + new string('a', 2 * 1024 * 1024) + "</LayoutRoot>"));
        File.WriteAllBytes(Path.Combine(dir, "bin.layout.xml"), new byte[] { 0xFF, 0xFE, 0, 1, 2, 3, 0x80 });
        foreach (var n in new[] { "dtd", "tronque", "racine", "gros", "bin" })
        {
            var r = s.Load(n);
            r.IsOk.Should().BeFalse(n);
            r.Error.Should().NotBeNullOrWhiteSpace(n);
        }
        FluentActions.Invoking(() => s.Save("dtd2", dtd)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => s.Save("gros2", "<LayoutRoot>" + new string('a', 2 * 1024 * 1024) + "</LayoutRoot>")).Should().Throw<ArgumentException>();
        File.Exists(Path.Combine(dir, "dtd2.layout.xml")).Should().BeFalse();
        s.Load("ok").IsOk.Should().BeTrue();
    }

    [Fact]
    public void Mutated_files_never_throw_on_load()
    {
        using var rig = new Rig();
        var s = Store(rig);
        s.Save("base", Layout);
        var file = Path.Combine(rig.Root, "workspaces", "base.layout.xml");
        var original = File.ReadAllBytes(file);
        var rnd = new Random(15);
        for (int i = 0; i < 300; i++)
        {
            var b = (byte[])original.Clone();
            for (int k = 0; k < 1 + rnd.Next(5); k++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
            File.WriteAllBytes(file, b);
            FluentActions.Invoking(() => s.Load("base")).Should().NotThrow();
        }
    }

    [Fact]
    public void Failed_write_keeps_the_previous_workspace_and_leaves_no_temporary()
    {
        using var rig = new Rig();
        var s = Store(rig);
        s.Save("x", Layout);
        var dir = Path.Combine(rig.Root, "workspaces");
        var other = Layout.Replace("200", "300");
        FluentActions.Invoking(() => s.Save("x", other, _ => throw new IOException("disque plein simulé"))).Should().Throw<IOException>();
        s.Load("x").Value.Should().Be(Layout);
        Directory.GetFiles(dir).Select(Path.GetFileName).Should().Equal("x.layout.xml");
    }

    [Fact]
    public void Orphan_temporaries_and_foreign_files_are_not_listed()
    {
        using var rig = new Rig();
        var s = Store(rig);
        s.Save("a", Layout);
        var dir = Path.Combine(rig.Root, "workspaces");
        File.WriteAllText(Path.Combine(dir, "a.layout.xml.0123.tmp"), "x");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(dir, "CON.layout.xml"), "x");
        s.List().Should().Equal("a");
    }

    [Fact]
    public void Last_layout_is_stored_apart_and_never_listed()
    {
        using var rig = new Rig();
        var s = Store(rig);
        s.LoadLast().IsOk.Should().BeFalse("rien d'enregistré");
        s.SaveLast(Layout);
        s.List().Should().BeEmpty();
        s.LoadLast().Value.Should().Be(Layout);
        File.Exists(Path.Combine(rig.Root, "workspaces", "last.layout.xml")).Should().BeTrue();
    }

    [Fact]
    public void Missing_workspace_gives_a_message_not_an_exception()
    {
        using var rig = new Rig();
        var r = Store(rig).Load("absent");
        r.IsOk.Should().BeFalse();
        r.Error.Should().NotBeNullOrWhiteSpace();
    }
}

/// <summary>D7 : sérialisation et restauration réelles de la disposition AvalonDock (fenêtre principale affichée hors activation).</summary>
[Collection("MainWindow")]
public class WorkspaceLayoutWindowTests
{
    private static T OnSta<T>(Func<T> f)
    {
        T? result = default; Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                lock (ThemeTests.PackLock)
                    if (System.Windows.Application.Current == null) _ = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                result = f();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        if (error != null) throw new InvalidOperationException(error.Message, error);
        return result!;
    }

    private static MainWindow Show(VoltCAD.UI.ViewModels.MainViewModel vm)
    {
        var win = new MainWindow(vm, null)
        {
            WindowStyle = System.Windows.WindowStyle.None, ResizeMode = System.Windows.ResizeMode.NoResize, Width = 1366, Height = 768,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = 0, Top = 0,
        };
        win.Show();
        for (int i = 0; i < 3; i++) System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        return win;
    }

    /// <summary>Panneaux et emplacements seuls : les documents (folios) et les identifiants/horodatages générés à la sérialisation sont écartés.</summary>
    private static string Panels(string xml)
    {
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        doc.Descendants().Where(e => e.Name.LocalName == "LayoutDocument").ToList().ForEach(e => e.Remove());
        foreach (var e in doc.Descendants().Where(e => e.Name.LocalName.EndsWith("Pane", StringComparison.Ordinal))) e.Attribute("Id")?.Remove();
        return doc.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
    }

    [Fact]
    public void D7_layout_round_trips_ignores_unknown_panels_never_touches_folios_and_refuses_garbage()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        var (before, after, afterUnknown, withoutHistory, restored, folios, docsAfter, garbage, afterGarbage) = OnSta(() =>
        {
            var win = Show(vm);
            try
            {
                int Docs() => win.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutDocument>().Count();
                var xml = win.CaptureLayout();
                win.ApplyLayout(xml).Should().BeNull();
                var again = win.CaptureLayout();

                var doc = System.Xml.Linq.XDocument.Parse(xml);
                var pane = doc.Descendants().First(e => e.Name.LocalName == "LayoutAnchorablePane");
                pane.Add(new System.Xml.Linq.XElement("LayoutAnchorable", new System.Xml.Linq.XAttribute("ContentId", "inconnu")));
                win.ApplyLayout(doc.ToString(System.Xml.Linq.SaveOptions.DisableFormatting)).Should().BeNull();
                var unknown = win.CaptureLayout();

                var cut = System.Xml.Linq.XDocument.Parse(xml);
                cut.Descendants().Where(e => (string?)e.Attribute("ContentId") == "history").ToList().ForEach(e => e.Remove());
                win.ApplyLayout(cut.ToString(System.Xml.Linq.SaveOptions.DisableFormatting)).Should().BeNull();
                var noHistory = win.CaptureLayout();

                win.ApplyLayout(xml).Should().BeNull();                 // le panneau omis revient avec l'espace complet
                var back = win.CaptureLayout();
                var docs = Docs();

                var err = win.ApplyLayout("<LayoutRoot><pas-ferme>");
                var afterBad = win.CaptureLayout();
                return (xml, again, unknown, noHistory, back, vm.Folios.Count, docs, err, afterBad);
            }
            finally { win.Hide(); win.Close(); }
        });
        Panels(after).Should().Be(Panels(before), "enregistré puis rechargé : mêmes panneaux et mêmes emplacements");
        afterUnknown.Should().NotContain("inconnu");
        Panels(afterUnknown).Should().Be(Panels(before));
        withoutHistory.Should().NotContain("ContentId=\"history\"");
        Panels(restored).Should().Be(Panels(before));
        docsAfter.Should().Be(folios, "un onglet par folio, ni créé ni fermé par un espace");
        garbage.Should().NotBeNullOrEmpty();
        Panels(afterGarbage).Should().Be(Panels(before), "échec : disposition courante inchangée");
    }
}
