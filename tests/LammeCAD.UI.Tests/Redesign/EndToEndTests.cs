using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Component = LammeCAD.Domain.Entities.Component;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>
/// Frappe réelle sur la fenêtre : l'état clavier du thread est posé (Ctrl, Alt, Maj) puis un <c>PreviewKeyDown</c> est levé sur la fenêtre,
/// exactement le chemin <c>Window_PreviewKeyDown</c> → <c>Gestures.From</c> → registre.
/// </summary>
internal static class Keys
{
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    public static (ModifierKeys Modifiers, Key Key) Parse(string gesture)
    {
        var parts = gesture.Split('+');
        var m = ModifierKeys.None;
        foreach (var p in parts[..^1])
            m |= p switch { "Ctrl" => ModifierKeys.Control, "Shift" => ModifierKeys.Shift, "Alt" => ModifierKeys.Alt, _ => throw new ArgumentException(gesture) };
        var name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        return (m, Enum.Parse<Key>(name, ignoreCase: true));
    }

    /// <summary>Lève le geste et rend (traité, geste lu par l'application).</summary>
    public static (bool Handled, string? Read) Press(Window window, string gesture, UIElement? target = null)
    {
        var (modifiers, key) = Parse(gesture);
        var previous = new byte[256];
        GetKeyboardState(previous);
        var state = new byte[256];
        void Down(params int[] keys) { foreach (var k in keys) state[k] = 0x80; }
        if (modifiers.HasFlag(ModifierKeys.Control)) Down(0x11, 0xA2);
        if (modifiers.HasFlag(ModifierKeys.Shift)) Down(0x10, 0xA0);
        if (modifiers.HasFlag(ModifierKeys.Alt)) Down(0x12, 0xA4);
        SetKeyboardState(state);
        try
        {
            Keyboard.Modifiers.Should().Be(modifiers, "l'état clavier simulé est celui que lit l'application");
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            if (modifiers == ModifierKeys.Alt || key == Key.F10) typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(e, null);
            var read = Gestures.From(e);
            (target ?? window).RaiseEvent(e);
            return (e.Handled, read);
        }
        finally { SetKeyboardState(previous); }
    }
}

/// <summary>
/// Spec 18 § 9 (L7-h) : les 14 scénarios de bout en bout, joués d'affilée sur UNE vraie fenêtre principale (affichée hors activation, sans dépendance
/// à l'écran). Les clics du canevas passent par le <see cref="FolioViewModel"/> actif (ce qu'appelle <see cref="FolioCanvas"/>), les raccourcis par la fenêtre.
/// </summary>
[Collection("MainWindow")]
public class EndToEndTests
{
    private sealed class Session
    {
        public required Rig Rig;
        public required FakeUi Ui;
        public required MainViewModel Vm;
        public required MainWindow Win;
        public SymbolInstance Coil = null!, Contact = null!, Dropped = null!;
        public Wire Wire = null!;
        public string Path = "";

        public FolioViewModel Folio => Vm.ActiveFolio!;
        public void Run(string id, object? p = null)
        {
            Vm.Registry.Execute(id, p).Should().BeTrue("commande " + id);
            ThemeHotSwitchTests.Flush();
        }
        public void Click(double x, double y, ModifierKeys m = ModifierKeys.None)
        {
            var p = new Point2(x, y);
            Folio.PointerMove(p, m);
            Folio.PointerDown(p, m);
            Folio.PointerUp(p, m);
        }
        public Point2 Pin(SymbolInstance s, int index)
        {
            var now = Vm.Doc.Get<SymbolInstance>(s.Id)!;
            return now.Transform.Apply(Vm.Catalog.Find(now.SymbolKey)!.ConnectionPoints[index].Position);
        }
        public FolioCanvas Canvas() => Descendants<FolioCanvas>(Win.Dock).Single(c => c.IsVisible && ReferenceEquals(c.DataContext, Folio));
        public PropertyRow Row(string name) => Vm.Properties.Rows.Single(r => r.Name == name);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static bool Visible(MainWindow win, string id) => win.IsPanelShown(id);   // replié par l'application (P26) ou masqué par AvalonDock

    [Fact]
    public void The_fourteen_scenarios_run_in_a_row_on_a_real_main_window()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);   // créé sur le thread de l'interface, comme en production
            vm.UseCatalog(RealSymbols.Catalog());
            var win = ThemeHotSwitchTests.Show(vm, 1366, 768);
            var s = new Session { Rig = rig, Ui = ui, Vm = vm, Win = win };
            try
            {
                var steps = new (string Name, Action<Session> Body)[]
                {
                    ("S1 créer un projet", S1), ("S2 ajouter un folio", S2), ("S3 insérer un symbole", S3), ("S4 déplacer et modifier", S4),
                    ("S5 propriétés", S5), ("S6 conducteur", S6), ("S7 connexions", S7), ("S8 repères", S8), ("S9 raccourcis", S9),
                    ("S10 annuler et rétablir", S10), ("S11 zoom et pan", S11), ("S12 enregistrer et rouvrir", S12), ("S13 thème", S13), ("S14 panneaux", S14),
                };
                steps.Should().HaveCount(14);
                foreach (var (name, body) in steps)
                {
                    try { body(s); ThemeHotSwitchTests.Flush(); }
                    catch (Exception ex) { throw new Xunit.Sdk.XunitException($"{name} : {ex}"); }
                }
                return 0;
            }
            finally { win.Close(); }
        });
    }

    private static void S1(Session s)
    {
        s.Vm.Registry.Execute("folio.add");
        var before = s.Vm.Doc;
        s.Run("file.new");
        s.Vm.Doc.Should().NotBeSameAs(before);
        s.Vm.Folios.Should().ContainSingle();
        s.Vm.OpenFolios.Should().Equal(s.Vm.Folios);
        s.Vm.CurrentPath.Should().BeNull();
        s.Win.Title.Should().Be(s.Vm.Title);
        s.Canvas().ActualWidth.Should().BeGreaterThan(100);
    }

    private static void S2(Session s)
    {
        s.Run("folio.add");
        s.Vm.Folios.Should().HaveCount(2);
        s.Folio.Number.Should().Be(2, "le nouveau folio devient actif");
        s.Win.Dock.Layout.Descendents().OfType<LayoutDocument>().Should().HaveCount(2);
        s.Vm.ProjectExplorer.Folios.Roots.Should().HaveCount(2);
        s.Canvas().Should().NotBeNull();
    }

    private static void S3(Session s)
    {
        // par la commande, puis un clic sur le canevas
        s.Run("symbol.insert", RealSymbols.Coil);
        s.Folio.Tool.Should().BeOfType<InsertSymbolTool>();
        s.Click(100, 80);
        s.Folio.ExitTool();
        s.Coil = s.Vm.Doc.All<SymbolInstance>().Should().ContainSingle().Which;
        s.Coil.Position.Should().Be(new Point2(100, 80));
        // par dépôt sur le canevas (même chemin que le glisser depuis la bibliothèque)
        var canvas = s.Canvas();
        var (vx, vy) = s.Folio.Camera.WorldToView(new Point2(200, 80));
        var dip = VisualTreeHelper.GetDpi(canvas).DpiScaleX;
        canvas.SymbolOver(new DataObject(DragFormats.SymbolKey, RealSymbols.ContactNo), new System.Windows.Point(vx / dip, vy / dip), ModifierKeys.None)
            .Should().Be(DragDropEffects.Copy);
        s.Folio.DropSymbol(new Point2(200, 80), ModifierKeys.None).Should().BeTrue();
        s.Contact = s.Vm.Doc.All<SymbolInstance>().Single(x => x.SymbolKey == RealSymbols.ContactNo);
        s.Contact.Position.Should().Be(new Point2(200, 80));
        s.Folio.Tool.Should().BeOfType<SelectTool>();
    }

    private static void S4(Session s)
    {
        s.Folio.Selection.Clear();
        var from = s.Vm.Index.BoundsOf(s.Contact.Id).Center;
        int steps = s.Vm.Doc.UndoHistory.Count;
        s.Folio.PointerMove(from, ModifierKeys.None);
        s.Folio.PointerDown(from, ModifierKeys.None);
        var to = new Point2(from.X + 20, from.Y + 10);
        s.Folio.PointerMove(to, ModifierKeys.None);
        s.Folio.PointerUp(to, ModifierKeys.None);
        var moved = s.Vm.Doc.Get<SymbolInstance>(s.Contact.Id)!;
        moved.Position.Should().Be(new Point2(220, 90));
        s.Vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        s.Folio.Selection.Ids.Should().Equal(s.Contact.Id);
        s.Run("edit.rotate");
        var turned = s.Vm.Doc.Get<SymbolInstance>(s.Contact.Id)!;
        turned.Rotation.Should().NotBe(moved.Rotation);
    }

    private static void S5(Session s)
    {
        s.Folio.Selection.Set(new[] { s.Coil.Id });
        ThemeHotSwitchTests.Flush();
        s.Vm.Properties.Rows.Should().NotBeEmpty();
        int steps = s.Vm.Doc.UndoHistory.Count;
        s.Row("Rotation").Text = "R90";
        s.Vm.Doc.Get<SymbolInstance>(s.Coil.Id)!.Rotation.Should().Be(Rotation90.R90);
        s.Row("Rotation").Text = "abc";
        s.Row("Rotation").HasErrors.Should().BeTrue();
        s.Vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "une saisie refusée n'écrit rien");
        s.Row("Rotation").Text = "R0";
        s.Vm.Doc.Get<SymbolInstance>(s.Coil.Id)!.Rotation.Should().Be(Rotation90.R0);
    }

    private static void S6(Session s)
    {
        // l'outil Fil est pris au clavier (geste du registre)
        Keys.Press(s.Win, "W").Handled.Should().BeTrue();
        s.Folio.Tool.Should().BeOfType<WireTool>();
        var a = s.Pin(s.Coil, 1);
        var b = s.Pin(s.Contact, 0);
        s.Click(a.X, a.Y);
        s.Click(b.X, b.Y);
        Keys.Press(s.Win, "Escape").Handled.Should().BeTrue();
        s.Folio.Tool.Should().BeOfType<SelectTool>();
        s.Wire = s.Vm.Doc.All<Wire>().Should().ContainSingle().Which;
        s.Wire.Points[0].Should().Be(a);
        s.Wire.Points[^1].Should().Be(b);
    }

    private static void S7(Session s)
    {
        // second contact relié en bas de la bobine déjà câblée : dérivation sur le fil existant ou sur la broche
        s.Run("symbol.insert", RealSymbols.ContactNc);
        s.Click(100, 160);
        s.Folio.ExitTool();
        s.Dropped = s.Vm.Doc.All<SymbolInstance>().Single(x => x.SymbolKey == RealSymbols.ContactNc);
        s.Run("draw.wire");
        var from = s.Pin(s.Dropped, 0);
        var to = s.Pin(s.Coil, 1);
        s.Click(from.X, from.Y);
        s.Click(to.X, to.Y);
        if (s.Folio.Tool is WireTool) Keys.Press(s.Win, "Escape");
        s.Folio.ExitTool();
        s.Vm.Doc.All<Wire>().Should().HaveCount(2);
        var net = s.Vm.Potentials.Result.Potentials.Single(p => p.Members.Any(m => m.Entity == s.Coil.Id && m.Pin == s.Vm.Catalog.Find(RealSymbols.Coil)!.ConnectionPoints[1].Id));
        net.Members.Where(m => !m.IsWire).Select(m => m.Entity).Distinct().Should().BeEquivalentTo(new[] { s.Coil.Id, s.Contact.Id, s.Dropped.Id });
    }

    private static void S8(Session s)
    {
        s.Folio.Selection.Clear();
        s.Run("tag.auto");
        var coil = s.Vm.Doc.Get<SymbolInstance>(s.Coil.Id)!;
        s.Vm.TagOf(coil).Should().NotBeNullOrEmpty();
        s.Folio.Selection.Set(new[] { s.Coil.Id });
        s.Ui.Prompt = "KM9";
        s.Run("component.rename");
        s.Vm.TagOf(s.Vm.Doc.Get<SymbolInstance>(s.Coil.Id)!).Should().Be("KM9");
        s.Run("tag.lock");
        s.Run("tag.auto", true);
        s.Vm.TagOf(s.Vm.Doc.Get<SymbolInstance>(s.Coil.Id)!).Should().Be("KM9", "un repère verrouillé est conservé");
        s.Run("wire.number.auto");
        s.Vm.Doc.All<Wire>().Should().OnlyContain(w => !string.IsNullOrEmpty(w.Number));
    }

    private static void S9(Session s)
    {
        s.Folio.Selection.Clear();
        // chaque raccourci par défaut peut être réellement frappé : le geste lu par l'application désigne la commande
        var wrong = new List<string>();
        foreach (var def in s.Vm.Registry.All.Where(d => d.DefaultShortcut != null))
        {
            var (modifiers, key) = Keys.Parse(def.DefaultShortcut!);
            var read = ReadGesture(s.Win, modifiers, key);
            if (read == null || s.Vm.Registry.CommandFor(read) != def.Id) wrong.Add($"{def.Id} : « {def.DefaultShortcut} » lu « {read} »");
        }
        wrong.Should().BeEmpty();

        int searches = s.Ui.GlobalSearches;
        Keys.Press(s.Win, "Ctrl+K").Handled.Should().BeTrue();
        s.Ui.GlobalSearches.Should().Be(searches + 1);
        // depuis un champ de saisie : Ctrl+K reste actif
        s.Win.LibSearch.Focus();
        Keys.Press(s.Win, "Ctrl+K", s.Win.LibSearch);
        s.Ui.GlobalSearches.Should().Be(searches + 2);
        Keyboard.ClearFocus();

        double zoom = s.Folio.Camera.Zoom;
        Keys.Press(s.Win, "Ctrl+Add").Handled.Should().BeTrue();
        s.Folio.Camera.Zoom.Should().BeGreaterThan(zoom);
        var active = s.Folio;
        Keys.Press(s.Win, "Ctrl+PageDown").Handled.Should().BeTrue();
        s.Folio.Should().NotBeSameAs(active);
        Keys.Press(s.Win, "Ctrl+PageUp").Handled.Should().BeTrue();
        s.Folio.Should().BeSameAs(active);
        ThemeHotSwitchTests.Flush();
        bool grid = s.Vm.Options.ShowGrid;
        Keys.Press(s.Win, "F7").Handled.Should().BeTrue();
        s.Vm.Options.ShowGrid.Should().Be(!grid);
        Keys.Press(s.Win, "F7");
        int steps = s.Vm.Doc.UndoHistory.Count;
        Keys.Press(s.Win, "Ctrl+Z").Handled.Should().BeTrue();
        s.Vm.Doc.UndoHistory.Count.Should().Be(steps - 1);
        Keys.Press(s.Win, "Ctrl+Y").Handled.Should().BeTrue();
        s.Vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    /// <summary>Geste lu par l'application pour une frappe, sans exécuter la commande (événement non routé vers la fenêtre).</summary>
    private static string? ReadGesture(Window win, ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        return Keys.Press(win, string.Join('+', parts), new System.Windows.Controls.Border()).Read;
    }

    private static void S10(Session s)
    {
        var after = Snap(s.Vm);
        int steps = s.Vm.Doc.UndoHistory.Count;
        steps.Should().BeGreaterThan(5);
        var states = new List<Dictionary<EntityId, string>> { after };
        for (int i = 0; i < steps; i++) { s.Run("edit.undo"); states.Add(Snap(s.Vm)); }
        s.Vm.Doc.CanUndo.Should().BeFalse();
        s.Vm.Doc.All<SymbolInstance>().Should().BeEmpty();
        s.Vm.Doc.All<Component>().Should().BeEmpty();
        for (int i = steps - 1; i >= 0; i--)
        {
            s.Run("edit.redo");
            Snap(s.Vm).Should().Equal(states[i]);
        }
        s.Vm.Doc.CanRedo.Should().BeFalse();
        Snap(s.Vm).Should().Equal(after);
    }

    private static void S11(Session s)
    {
        s.Vm.ActiveFolio = s.Vm.Folios.Single(f => f.Number == 2);
        ThemeHotSwitchTests.Flush();
        var canvas = s.Canvas();
        s.Run("view.zoom.fit");
        double fit = s.Folio.Camera.Zoom;
        s.Run("view.zoom.in");
        s.Folio.FinishZoomAnimation();   // zoom animé : la cible est atteinte en quelques images
        s.Folio.Camera.Zoom.Should().BeApproximately(fit * 1.25, 1e-9);
        s.Run("view.zoom.out");
        s.Folio.FinishZoomAnimation();
        s.Folio.Camera.Zoom.Should().BeApproximately(fit, 1e-9);
        // molette sur le canevas réel
        canvas.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = Mouse.MouseWheelEvent });
        s.Folio.Camera.Zoom.Should().BeGreaterThan(fit);
        s.Folio.FinishZoomAnimation();
        s.Folio.EndZoomPreview();
        var origin = s.Folio.Camera.WorldToView(new Point2(0, 0));
        s.Folio.PanByPixels(40, -25);
        var panned = s.Folio.Camera.WorldToView(new Point2(0, 0));
        (panned.X - origin.X).Should().BeApproximately(40, 1e-6);
        (panned.Y - origin.Y).Should().BeApproximately(-25, 1e-6);
        Keys.Press(s.Win, "Ctrl+0").Handled.Should().BeTrue();
        s.Folio.Camera.Zoom.Should().BeApproximately(fit, 1e-9);
    }

    private static void S12(Session s)
    {
        var saved = Snap(s.Vm);
        s.Path = s.Rig.Project("e2e.vcad");
        s.Ui.SaveFile = s.Path;
        s.Run("file.save");
        s.Vm.IsModified.Should().BeFalse();
        s.Vm.CurrentPath.Should().Be(s.Path);
        s.Run("file.new");
        s.Vm.Doc.All<SymbolInstance>().Should().BeEmpty();
        s.Run("file.open", s.Path);
        Snap(s.Vm).Should().Equal(saved);
        s.Vm.IsModified.Should().BeFalse();
        s.Vm.Folios.Should().HaveCount(2);
        s.Win.Dock.Layout.Descendents().OfType<LayoutDocument>().Should().HaveCount(2);
        s.Canvas().Should().NotBeNull();
        s.Vm.Potentials.Result.Potentials.Should().NotBeEmpty();
    }

    private static void S13(Session s)
    {
        foreach (var (mode, id) in new[] { (ThemeMode.Dark, "dark"), (ThemeMode.Monochrome, "mono"), (ThemeMode.HighContrast, "high-contrast"), (ThemeMode.Light, "light"), (ThemeMode.Dark, "dark") })
        {
            s.Run("appearance.interface.set", id);
            s.Vm.ActiveThemeMode.Should().Be(mode);
            ThemeAudit.FindStaleBrushes(s.Win, s.Vm.Tokens).Should().BeEmpty(id);
            UiSettings.Load(s.Rig.UiDir).Appearance.Interface.Mode.Should().Be(mode);
        }
        s.Vm.IsModified.Should().BeFalse("l'apparence est hors document");
    }

    private static void S14(Session s)
    {
        var saved = Snap(s.Vm);
        foreach (var id in new[] { "explorer", "history", "layers", "results", "properties", "library", "preview" })
        {
            bool was = Visible(s.Win, id);
            // un onglet à l'arrière-plan serait activé, pas masqué : il est d'abord mis au premier plan
            if (was) s.Win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a => a.ContentId == id).IsSelected = true;
            s.Run("window.panel." + id);
            Visible(s.Win, id).Should().Be(!was, id + " : première bascule");
            s.Run("window.panel." + id);
            Visible(s.Win, id).Should().Be(was, id + " : seconde bascule");
            if (!was) continue;
            s.Win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a => a.ContentId == id).Content.Should().NotBeNull(id);
        }
        Snap(s.Vm).Should().Equal(saved);
        s.Vm.IsModified.Should().BeFalse("les panneaux sont hors document");
        s.Win.Dock.Layout.Descendents().OfType<LayoutDocument>().Should().HaveCount(2, "un panneau masqué ne touche pas les folios");
    }
}

/// <summary>Défaut trouvé par S9 : <c>Key.PageDown.ToString()</c> rend « Next », le raccourci « Ctrl+PageDown » n'était jamais reconnu.</summary>
[Collection("MainWindow")]
public class GestureNameTests
{
    [Fact]
    public void Page_keys_read_by_their_registry_name_and_an_older_override_stays_valid()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm();
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var sink = new System.Windows.Controls.Border();
                Keys.Press(win, "Ctrl+PageDown", sink).Read.Should().Be("Ctrl+PageDown");
                Keys.Press(win, "Ctrl+PageUp", sink).Read.Should().Be("Ctrl+PageUp");
                // profil enregistré avant la correction (saisi dans l'éditeur de raccourcis sous les anciens noms)
                vm.Registry.SetShortcut("draw.rect", "Ctrl+Next");
                vm.Registry.CommandFor("Ctrl+PageDown").Should().Be("draw.rect");
                vm.Registry.SetShortcut("draw.circle", "Ctrl+Shift+Prior");
                vm.Registry.CommandFor("Ctrl+Shift+PageUp").Should().Be("draw.circle");
                return 0;
            }
            finally { win.Close(); }
        });
    }
}

/// <summary>
/// Défaut trouvé par S9 : deux changements de folio avant que la fenêtre n'ait traité le premier (répétition de Ctrl+PageDown / PageUp) faisaient
/// s'échanger sans fin le folio actif et l'onglet actif : l'application ne redevenait jamais inactive.
/// </summary>
[Collection("MainWindow")]
public class FolioActivationTests
{
    [Fact]
    public void Quick_successive_folio_switches_settle_on_the_last_one()
    {
        using var rig = new Rig();
        var (changes, settled) = StaHost.Run(() =>
        {
            var vm = rig.Vm(new FakeUi { YesNoCancel = false });
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                vm.Registry.Execute("folio.add");
                ThemeHotSwitchTests.Flush();
                var wanted = vm.ActiveFolio;
                int count = 0;
                vm.PropertyChanged += (_, e) =>
                {
                    // garde-fou du test : un échange sans fin est interrompu au lieu de bloquer la suite
                    if (e.PropertyName == nameof(MainViewModel.ActiveFolio) && ++count > 50) throw new InvalidOperationException("échange sans fin des onglets");
                };
                vm.Registry.Execute("window.folio.next");
                vm.Registry.Execute("window.folio.previous");
                ThemeHotSwitchTests.Flush();
                return (count, ReferenceEquals(vm.ActiveFolio, wanted) && ReferenceEquals(win.Dock.ActiveContent, wanted));
            }
            finally { win.Close(); }
        });
        changes.Should().Be(2);
        settled.Should().BeTrue();
    }
}
