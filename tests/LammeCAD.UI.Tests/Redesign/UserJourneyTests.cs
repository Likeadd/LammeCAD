using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Commands;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;
using Component = LammeCAD.Domain.Entities.Component;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>
/// Parcours complet d'un utilisateur (P19/d) sur une vraie fenêtre principale, en interface Épurée et Classique : folios, schéma de commande moteur
/// (puissance + commande 24 V), raccourcis, base d'articles, paramètres persistants, panneaux, enregistrement / réouverture, import / export, thèmes à chaud.
/// Clics du canevas par le <see cref="FolioViewModel"/> actif (ce qu'appelle <see cref="FolioCanvas"/>), touches par la fenêtre (<see cref="Keys"/>).
/// </summary>
[Collection("MainWindow")]
public class UserJourneyTests
{
    internal sealed class Journey
    {
        public required Rig Rig;
        public required FakeUi Ui;
        public required MainViewModel Vm;
        public required MainWindow Win;
        public required string Mode;
        public readonly Dictionary<string, SymbolInstance> S = new();
        public string Path = "";

        public FolioViewModel Folio => Vm.ActiveFolio!;
        public void Run(string id, object? p = null)
        {
            Vm.Registry.Execute(id, p).Should().BeTrue("commande " + id);
            ThemeHotSwitchTests.Flush();
        }
        public bool Press(string gesture, UIElement? target = null)
        {
            var handled = Keys.Press(Win, gesture, target).Handled;
            ThemeHotSwitchTests.Flush();
            return handled;
        }
        public void Click(double x, double y, ModifierKeys m = ModifierKeys.None) => Click(new Point2(x, y), m);
        public void Click(Point2 p, ModifierKeys m = ModifierKeys.None)
        {
            Folio.PointerMove(p, m);
            Folio.PointerDown(p, m);
            Folio.PointerUp(p, m);
        }
        public SymbolInstance Now(string name) => Vm.Doc.Get<SymbolInstance>(S[name].Id)!;
        public Point2 Pin(string name, string pin)
        {
            var now = Now(name);
            var def = Vm.Catalog.Find(now.SymbolKey)!;
            return now.Transform.Apply(def.ConnectionPoints.Single(c => c.Id == pin).Position);
        }
        public string Tag(string name) => Vm.TagOf(Now(name));
        public FolioViewModel FolioNo(int number) => Vm.Folios.Single(f => f.Number == number);
        /// <summary>Folio actif à 100 % : la tolérance d'accrochage (en pixels) ne dépend pas de la taille de l'écran de la machine de test.</summary>
        public void Activate(int number) { Vm.ActiveFolio = FolioNo(number); ThemeHotSwitchTests.Flush(); Folio.ZoomToPercent(100); ThemeHotSwitchTests.Flush(); }

        /// <summary>Pose un symbole : touche S impossible sans recherche (doublure) → commande d'insertion avec clé, puis clic, puis Échap.</summary>
        public SymbolInstance Place(string name, string key, double x, double y)
        {
            Run("symbol.insert", key);
            Folio.Tool.Should().BeOfType<InsertSymbolTool>();
            var before = Vm.Doc.All<SymbolInstance>().Select(s => s.Id).ToHashSet();
            Click(x, y);
            Press("Escape");
            Folio.Tool.Should().BeOfType<SelectTool>(name);
            var added = Vm.Doc.All<SymbolInstance>().Where(s => !before.Contains(s.Id)).Should().ContainSingle(name).Which;
            added.Position.Should().Be(new Point2(x, y), name);
            S[name] = added;
            return added;
        }

        /// <summary>Fil d'une broche à l'autre : W, clic, clic (la broche d'arrivée termine), Échap.</summary>
        public Wire Wire(string a, string pa, string b, string pb)
        {
            if (Folio.Tool is not WireTool) Press("W").Should().BeTrue("W prend l'outil Fil");
            Folio.Tool.Should().BeOfType<WireTool>();
            var before = Vm.Doc.All<Wire>().Select(w => w.Id).ToHashSet();
            var from = Pin(a, pa); var to = Pin(b, pb);
            Click(from);
            Click(to);
            var w = Vm.Doc.All<Wire>().Where(x => !before.Contains(x.Id)).Should().ContainSingle($"{a}.{pa} → {b}.{pb}").Which;
            w.Points[0].Should().Be(from);
            w.Points[^1].Should().Be(to);
            return w;
        }

        public LammeCAD.Domain.Potentials.Potential? PotentialOf(string name, string pin) =>
            Vm.Potentials.Result.Potentials.SingleOrDefault(p => p.Members.Any(m => m.Entity == S[name].Id && m.Pin == pin));
    }

    internal static InMemorySymbolCatalog FullCatalog()
    {
        var dir = System.IO.Path.Combine(RealSymbols.Root(), "assets", "symbols", "iec");
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols)
                if (catalog.Find(s.Key) == null) catalog.Add(s);
        return catalog;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Theory]
    [InlineData("epure")]
    [InlineData("classic")]
    public void A_real_user_journey_runs_end_to_end(string mode)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false, YesNo = true };
        StaHost.Run(() =>
        {
            CopyDir(LammeCAD.TestSupport.FictiveEquipment.StartFolder, System.IO.Path.Combine(rig.Root, "assets-articles-start"));
            var vm = rig.Vm(ui, interfaceMode: mode);
            var catalog = FullCatalog();
            vm.UseCatalog(catalog);
            vm.Library.SetCatalog(catalog);   // comme LoadLibraryAsync en production
            var win = ThemeHotSwitchTests.Show(vm, 1366, 768);
            var j = new Journey { Rig = rig, Ui = ui, Vm = vm, Win = win, Mode = mode };
            try
            {
                var steps = new (string Name, Action<Journey> Body)[]
                {
                    ("1 folios", Folios), ("2a puissance", PowerCircuit), ("2b commande", ControlCircuit), ("2c repérage et renvois", TagsAndCrossRefs), ("2d renvois de folio", OffPage),
                    ("3a raccourcis nouveaux", NewShortcuts), ("3b raccourcis anciens", OldShortcuts), ("3c champ de saisie", NoShortcutInTextFields),
                    ("4 articles", Articles), ("5 paramètres", SettingsPersist), ("6a espaces et panneaux", Spaces), ("6b sélection, glisser, flottants", CanvasChrome),
                    ("7a enregistrer et rouvrir", SaveAndReopen), ("7b import et export", ImportExport), ("8 thèmes à chaud", Themes), ("9 tuiles du panneau volant", Tiles),
                };
                foreach (var (name, body) in steps)
                {
                    try { body(j); ThemeHotSwitchTests.Flush(); }
                    catch (Exception ex) { throw new Xunit.Sdk.XunitException($"[{mode}] {name} : {ex}"); }
                }
                return 0;
            }
            finally { win.Close(); }
        });
    }

    // ---------- 1. folios ----------

    private static void Folios(Journey j)
    {
        j.Run("file.new");
        j.Vm.Folios.Should().ContainSingle();
        for (int i = 0; i < 3; i++) j.Run("folio.add");
        j.Vm.Folios.Should().HaveCount(4);
        j.Folio.Number.Should().Be(4, "le nouveau folio devient actif");
        var start = Snap(j.Vm);

        // renommer le folio 2
        j.Activate(2);
        j.Ui.Prompt = "Commande 24 V";
        j.Run("folio.rename");
        j.Vm.Doc.Folios.Single(f => f.Number == 2).Name.Should().Be("Commande 24 V");
        j.FolioNo(2).Name.Should().Be("Commande 24 V", "le folio affiché suit le renommage");
        Tabs(j).Should().Contain(t => t.Contains("Commande 24 V"), "l'onglet suit le renommage");

        // réordonner : le folio 4 glissé sur le folio 1 dans l'explorateur
        var explorer = j.Vm.ProjectExplorer;
        explorer.Rebuild();
        ThemeHotSwitchTests.Flush();
        var nodes = explorer.Folios.Roots.SelectMany(r => new[] { r }.Concat(r.Children)).Where(n => n.Kind == ExplorerKind.Folio).ToList();
        var f4 = j.Vm.Doc.Folios.Single(f => f.Number == 4);
        var f1 = j.Vm.Doc.Folios.Single(f => f.Number == 1);
        var dragged = ProjectExplorerViewModel.DragData(nodes.Single(n => n.Entity == f4.Id));
        explorer.Drop(dragged, nodes.Single(n => n.Entity == f1.Id)).Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        j.Vm.Doc.Folios.First().Id.Should().Be(f4.Id, "le folio déposé prend la place de la cible");

        // supprimer le folio actif (confirmé)
        var victim = j.Vm.Doc.Folios.Last();
        j.Vm.ActiveFolio = j.Vm.Folios.Single(f => f.FolioId == victim.Id);
        j.Run("folio.delete");
        j.Vm.Folios.Should().HaveCount(3);
        j.Vm.Doc.Get<Folio>(victim.Id).Should().BeNull();
        j.Vm.ActiveFolio.Should().NotBeNull();

        // annuler les trois opérations, puis rétablir
        var after = Snap(j.Vm);
        j.Run("edit.undo"); j.Run("edit.undo"); j.Run("edit.undo");
        Snap(j.Vm).Should().Equal(start);
        j.Vm.Folios.Should().HaveCount(4);
        j.Vm.OpenFolios.Should().BeEquivalentTo(j.Vm.Folios, "le folio rétabli par l'annulation est rouvert");
        Tabs(j).Should().HaveCount(4).And.NotContain(t => t.Contains("Commande 24 V"));
        j.FolioNo(2).Name.Should().NotBe("Commande 24 V");
        j.Run("edit.redo"); j.Run("edit.redo"); j.Run("edit.redo");
        Snap(j.Vm).Should().Equal(after);
        j.Vm.Folios.Should().HaveCount(3);
        Tabs(j).Should().HaveCount(3).And.Contain(t => t.Contains("Commande 24 V"));

        // remise en ordre pour la suite : on garde deux folios numérotés 1 (puissance) et 2 (commande)
        j.Run("folio.renumber");
        while (j.Vm.Folios.Count > 2) { j.Vm.ActiveFolio = j.Vm.Folios.Single(f => f.Number == j.Vm.Folios.Max(x => x.Number)); j.Run("folio.delete"); }
        j.Activate(1);
        j.Ui.Prompt = "Puissance"; j.Run("folio.rename");
        j.Activate(2);
        j.Ui.Prompt = "Commande 24 V"; j.Run("folio.rename");
        j.Vm.Folios.Select(f => f.Name).Should().BeEquivalentTo("Puissance", "Commande 24 V");
    }

    /// <summary>Libellés des onglets de folios affichés (barre d'onglets épurée ou documents AvalonDock).</summary>
    private static List<string> Tabs(Journey j)
    {
        ThemeHotSwitchTests.Flush();
        if (j.Vm.Chrome.IsEpure) return j.Win.FolioTabs.TabButtons.Select(b => b.Content as string ?? "").ToList();
        return j.Win.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutDocument>().Select(d => d.Title ?? "").ToList();
    }

    // ---------- 2. schéma de commande moteur ----------

    private static void PowerCircuit(Journey j)
    {
        j.Activate(1);
        j.Place("Q1", "iec.prot.disconnector4p", 95, 40);
        j.Place("QM1", "iec.prot.breaker_motor3p", 90, 80);
        j.Place("KM1p", "iec.relay.contact_power_3p", 90, 120);
        j.Place("F1", "iec.prot.thermal_relay3p", 90, 160);
        j.Place("X1a", "iec.term.single", 80, 200);
        j.Place("X1b", "iec.term.single", 90, 200);
        j.Place("X1c", "iec.term.single", 100, 200);
        j.Place("M1", "iec.motor.3ph", 90, 240);

        foreach (var (a, b) in new[] { ("2", "1"), ("4", "3"), ("6", "5") }) j.Wire("Q1", a, "QM1", b);
        foreach (var (a, b) in new[] { ("2", "1"), ("4", "3"), ("6", "5") }) j.Wire("QM1", a, "KM1p", b);
        foreach (var (a, b) in new[] { ("2", "1"), ("4", "3"), ("6", "5") }) j.Wire("KM1p", a, "F1", b);
        j.Wire("F1", "2", "X1a", "1"); j.Wire("F1", "4", "X1b", "1"); j.Wire("F1", "6", "X1c", "1");
        j.Wire("X1a", "2", "M1", "U"); j.Wire("X1b", "2", "M1", "V"); j.Wire("X1c", "2", "M1", "W");
        j.Press("Escape");
        j.Folio.Tool.Should().BeOfType<SelectTool>();
        j.Vm.Doc.All<Wire>().Should().HaveCount(15);

        // potentiels : une phase continue de QM1 au moteur par les fils, distincte des autres
        var l1 = j.PotentialOf("KM1p", "2");
        l1.Should().NotBeNull();
        j.PotentialOf("F1", "1").Should().BeSameAs(l1);
        j.PotentialOf("F1", "3").Should().NotBeSameAs(l1);
        j.PotentialOf("X1a", "2").Should().BeSameAs(j.PotentialOf("M1", "U"));
        j.PotentialOf("X1a", "2").Should().NotBeSameAs(j.PotentialOf("X1b", "2"));
    }

    private static void ControlCircuit(Journey j)
    {
        j.Activate(2);
        j.Place("S0", "iec.ctrl.estop", 60, 40);
        j.Place("F1c", "iec.relay.contact_thermal_nc", 60, 80);
        j.Place("S1", "iec.contact.nc", 60, 120);
        j.Place("S2", "iec.control.pushbutton_no", 60, 160);
        j.Place("KM1a", "iec.contact.no", 90, 160);
        j.Place("KM1", "iec.coil.contactor", 60, 210);
        j.Place("H1", "iec.signal.lamp", 110, 210);

        j.Wire("S0", "12", "F1c", "95");
        j.Wire("F1c", "96", "S1", "11");
        j.Wire("S1", "12", "S2", "13");
        j.Wire("S2", "14", "KM1", "A1");
        j.Wire("KM1a", "13", "S2", "13");   // auto-maintien
        j.Wire("KM1a", "14", "S2", "14");
        j.Wire("H1", "X1", "KM1", "A1");
        j.Wire("H1", "X2", "KM1", "A2");
        j.Press("Escape");

        var a1 = j.PotentialOf("KM1", "A1");
        a1.Should().NotBeNull();
        j.PotentialOf("S2", "14").Should().BeSameAs(a1);
        j.PotentialOf("KM1a", "14").Should().BeSameAs(a1);
        j.PotentialOf("H1", "X1").Should().BeSameAs(a1);
        j.PotentialOf("KM1a", "13").Should().BeSameAs(j.PotentialOf("S1", "12"));
        j.PotentialOf("H1", "X2").Should().BeSameAs(j.PotentialOf("KM1", "A2"));
    }

    private static void TagsAndCrossRefs(Journey j)
    {
        // repérage de tout le projet (N), puis rattachement des contacts à leur appareil
        j.Folio.Selection.Clear();
        j.Press("N").Should().BeTrue("N = repérer tout le projet");
        foreach (var name in j.S.Keys.Where(n => !n.StartsWith("X1", StringComparison.Ordinal))) j.Tag(name).Should().NotBeNullOrEmpty(name);   // les bornes sont repérées par leur bornier

        void Assign(int folio, string tag, params string[] names)
        {
            j.Activate(folio);
            j.Folio.Selection.Set(names.Select(n => j.S[n].Id));
            j.Run("component.assign", tag);
        }
        Assign(2, "KM1", "KM1", "KM1a");
        Assign(1, "KM1", "KM1p");
        Assign(1, "F1", "F1");
        Assign(2, "F1", "F1c");
        foreach (var n in new[] { "KM1", "KM1a", "KM1p" }) j.Tag(n).Should().Be("KM1", n);

        // tableau de contacts sous la bobine, renvois entre les deux folios
        var xr = j.Vm.CrossRefs.Current;
        var coil = xr.ForTag("KM1");
        coil.Should().NotBeNull();
        CrossRefText.Location(coil!.Location).Should().StartWith("/2.");
        var contacts = coil.Contacts.Select(CrossRefText.Contact).ToList();
        contacts.Should().Contain(c => c.StartsWith("13-14 /2.")).And.Contain(c => c.StartsWith("1-2") && c.Contains("/1."));
        CrossRefText.Location(xr.ForSymbol(j.S["KM1p"].Id)!.Location).Should().StartWith("/2.", "le contact de puissance renvoie à sa bobine du folio 2");

        // numérotation des fils (commande du registre) : tous numérotés, un numéro par potentiel
        j.Run("wire.number.auto");
        var wires = j.Vm.Doc.All<Wire>().ToList();
        wires.Should().OnlyContain(w => !string.IsNullOrEmpty(w.Number));
        foreach (var g in wires.GroupBy(w => j.Vm.Potentials.Result.OfWire(w.Id)))
            g.Select(w => w.Number).Distinct().Should().ContainSingle("un numéro par potentiel");
    }

    // ---------- 3. raccourcis ----------

    internal static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static void NewShortcuts(Journey j)
    {
        j.Activate(2);
        j.Folio.Selection.Clear();
        j.Place("H2", "iec.signal.lamp", 150, 170);
        var recent = j.Vm.Library.Recent.ToList();
        recent.Take(3).Should().Equal("iec.signal.lamp", "iec.term.flag_in", "iec.flag.offpage_out");

        // S : recherche au curseur (ou bibliothèque si l'interface ne la fournit pas)
        int searches = j.Ui.SymbolSearches;
        j.Ui.SymbolSearchAvailable = true;
        j.Press("S").Should().BeTrue();
        j.Ui.SymbolSearches.Should().Be(searches + 1);

        // Maj+S : dernier symbole ; clic pose ; Échap ; Entrée répète
        j.Press("Shift+S").Should().BeTrue();
        j.Folio.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be("iec.signal.lamp");
        int lamps = j.Vm.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == "iec.signal.lamp");
        j.Click(150, 210);
        j.Press("Escape");
        j.Folio.Tool.Should().BeOfType<SelectTool>();
        j.Vm.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == "iec.signal.lamp").Should().Be(lamps + 1);
        j.Press("Enter").Should().BeTrue("Entrée sur un canevas vide = répéter");
        j.Folio.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be("iec.signal.lamp");
        j.Click(150, 250);
        j.Press("Escape");
        j.Folio.Tool.Should().BeOfType<SelectTool>();
        j.Vm.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == "iec.signal.lamp").Should().Be(lamps + 2);

        // Ctrl+2 : deuxième symbole récent
        j.Press("Ctrl+2").Should().BeTrue();
        j.Folio.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be(j.Vm.Library.Recent[1]);
        j.Press("Escape");
        // Ctrl+9 sans 9e récent : rien ne casse, l'outil ne change pas
        if (j.Vm.Library.Recent.Count < 9) { j.Press("Ctrl+9"); j.Folio.Tool.Should().BeOfType<SelectTool>(); }

        // C : nouveau câble (saisie annulée = rien)
        int steps = j.Vm.Doc.UndoHistory.Count;
        j.Ui.Prompt = null;
        j.Press("C").Should().BeTrue();
        j.Vm.Doc.UndoHistory.Count.Should().Be(steps);
        // B sans bornier : commande indisponible, la touche ne fait rien
        j.Press("B");
        j.Vm.Doc.UndoHistory.Count.Should().Be(steps);
        // N : repérage (rien à changer)
        j.Press("N").Should().BeTrue();

        // F8 : ortho (bascule, aller-retour)
        bool ortho = j.Vm.OrthoMode;
        j.Press("F8").Should().BeTrue();
        j.Vm.OrthoMode.Should().Be(!ortho);
        j.Press("F8");
        j.Vm.OrthoMode.Should().Be(ortho);

        // Z : zoom sur la sélection
        j.Run("view.zoom.fit");
        double fit = j.Folio.Camera.Zoom;
        j.Folio.Selection.Set(new[] { j.S["KM1"].Id });
        j.Press("Z").Should().BeTrue();
        j.Folio.Camera.Zoom.Should().BeGreaterThan(fit);
        j.Folio.Selection.Clear();
        j.Press("Z");
        j.Folio.Camera.Zoom.Should().BeApproximately(fit, 1e-6, "sans sélection : zoom étendu");

        // Ctrl+Virgule, Maj+F1
        int settings = j.Ui.SettingsWindows, sheets = j.Ui.ShortcutSheets;
        j.Press("Ctrl+OemComma").Should().BeTrue();
        j.Ui.SettingsWindows.Should().Be(settings + 1);
        j.Press("Shift+F1").Should().BeTrue();
        j.Ui.ShortcutSheets.Should().Be(sheets + 1);
        j.Vm.IsModified.Should().BeTrue();
    }

    private static void OldShortcuts(Journey j)
    {
        j.Activate(2);
        var lamp = j.Vm.Doc.All<SymbolInstance>().Where(s => s.SymbolKey == "iec.signal.lamp" && s.Id != j.S["H1"].Id && s.Id != j.S["H2"].Id).ToList();
        lamp.Should().HaveCount(2);
        int steps = j.Vm.Doc.UndoHistory.Count;
        j.Folio.Selection.Set(lamp.Select(l => l.Id));
        j.Press("R").Should().BeTrue();
        j.Vm.Doc.Get<SymbolInstance>(lamp[0].Id)!.Rotation.Should().NotBe(lamp[0].Rotation);
        j.Press("M").Should().BeTrue();
        j.Press("Ctrl+D").Should().BeTrue();
        j.Vm.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == "iec.signal.lamp").Should().Be(6);
        j.Press("Delete").Should().BeTrue("Suppr efface la sélection (les copies)");
        j.Vm.Doc.All<SymbolInstance>().Count(s => s.SymbolKey == "iec.signal.lamp").Should().Be(4);
        j.Folio.Selection.Set(lamp.Select(l => l.Id));
        j.Press("Delete").Should().BeTrue();
        j.Vm.Doc.All<SymbolInstance>().Should().NotContain(s => lamp.Select(l => l.Id).Contains(s.Id));
        j.Press("Ctrl+Z").Should().BeTrue();
        j.Vm.Doc.Get<SymbolInstance>(lamp[0].Id).Should().NotBeNull();
        j.Press("Ctrl+Y").Should().BeTrue();
        j.Vm.Doc.Get<SymbolInstance>(lamp[0].Id).Should().BeNull();
        j.Vm.Doc.UndoHistory.Count.Should().BeGreaterThan(steps);
        j.Press("Ctrl+A").Should().BeTrue();
        j.Folio.Selection.Count.Should().BeGreaterThan(10);
        j.Press("Escape").Should().BeTrue();
        j.Folio.Selection.Count.Should().Be(0, "Échap vide la sélection");
        bool grid = j.Vm.Options.ShowGrid;
        j.Press("F7").Should().BeTrue();
        j.Vm.Options.ShowGrid.Should().Be(!grid);
        j.Press("F7");
        bool snap = j.Vm.Snapper.GridEnabled;
        j.Press("F9").Should().BeTrue();
        j.Vm.Snapper.GridEnabled.Should().Be(!snap);
        j.Press("F9");
        j.Vm.Snapper.GridEnabled.Should().Be(snap);
    }

    private static void NoShortcutInTextFields(Journey j)
    {
        j.Activate(2);
        j.Folio.Selection.Set(new[] { j.S["KM1"].Id });
        // épuré : la recherche de la bibliothèque est dans le panneau volant « Symboles »
        if (j.Vm.Chrome.IsEpure) { j.Vm.Chrome.Open("symbols").Should().BeTrue(); ThemeHotSwitchTests.Flush(); }
        var box = Descendants<System.Windows.Controls.TextBox>(j.Win).First(t => t.IsVisible && t.IsEnabled && !t.IsReadOnly);
        box.Focus().Should().BeTrue();
        Keyboard.FocusedElement.Should().BeSameAs(box);
        var before = Snap(j.Vm);
        bool ortho = j.Vm.OrthoMode, grid = j.Vm.Options.ShowGrid;
        int searches = j.Ui.SymbolSearches;
        double zoom = j.Folio.Camera.Zoom;
        foreach (var g in new[] { "S", "Shift+S", "W", "N", "C", "B", "R", "M", "Z", "Enter", "Delete", "F8", "Ctrl+1", "Ctrl+2", "Ctrl+Z", "Ctrl+Y", "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X" })
            j.Press(g, box).Should().BeFalse(g + " reste au champ de saisie");
        Snap(j.Vm).Should().Equal(before);
        j.Folio.Tool.Should().BeOfType<SelectTool>();
        j.Folio.Selection.Ids.Should().Equal(j.S["KM1"].Id);
        (j.Vm.OrthoMode, j.Vm.Options.ShowGrid, j.Ui.SymbolSearches).Should().Be((ortho, grid, searches));
        j.Folio.Camera.Zoom.Should().Be(zoom);
        // les raccourcis à Ctrl restent actifs
        int global = j.Ui.GlobalSearches;
        j.Press("Ctrl+K", box).Should().BeTrue();
        j.Ui.GlobalSearches.Should().Be(global + 1);
        Keyboard.ClearFocus();
        j.Folio.Selection.Clear();

        // liste / arbre : Entrée sur un symbole de la bibliothèque l'insère (la touche n'est pas « Répéter la dernière commande »)
        j.Press("W"); j.Press("Escape");
        j.Vm.LastRepeatableCommand.Should().Be("draw.wire");
        if (j.Vm.Chrome.IsClassic && !j.Win.Library.IsVisible) j.Run("window.panel.library");
        var library = j.Vm.Chrome.IsEpure ? j.Win.Flyout.LibraryPanelInstance! : j.Win.Library;
        library.IsVisible.Should().BeTrue();
        var group = j.Vm.Library.Categories.First(c => c.Kind == LibraryGroupKind.Standard);
        group.IsExpanded = true;
        foreach (var g in group.Groups.Take(1)) g.IsExpanded = true;
        ThemeHotSwitchTests.Flush();
        var item = Descendants<System.Windows.Controls.TreeViewItem>(library).FirstOrDefault(t => t.DataContext is SymbolNode);
        item.Should().NotBeNull("un symbole de la bibliothèque est affiché");
        var key = ((SymbolNode)item!.DataContext).Key;
        item.IsSelected = true;
        item.Focus().Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        MainWindow.ClassifyFocus(Keyboard.FocusedElement).Should().Be(KeyFocus.ItemList);
        Keys.Press(j.Win, "Enter", item);
        ThemeHotSwitchTests.Flush();
        j.Folio.Tool.Should().BeOfType<InsertSymbolTool>("Entrée dans l'arbre de la bibliothèque insère le symbole choisi").Which.SymbolKey.Should().Be(key);
        j.Press("Escape");
        Keyboard.ClearFocus();
        j.Vm.Chrome.Close();
        j.Folio.Tool.Should().BeOfType<SelectTool>();
    }

    internal static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)), true);
    }

    // ---------- 4. base d'articles ----------

    private static string? ArticleOf(Journey j, string name)
    {
        var s = j.Now(name);
        Entity holder = s.ComponentId is { } c && j.Vm.Doc.Get<Component>(c) is { } comp ? comp : s;
        return LammeCAD.Domain.Navigation.BulkEdit.Read(holder, LammeCAD.Domain.Navigation.BulkEdit.Article);
    }

    private static void Articles(Journey j)
    {
        j.Run("catalog.starter");
        j.Vm.ArticleCatalog.Should().NotBeNull();
        var panel = j.Vm.CatalogPanel;
        panel.Text = "fictif-km09";
        panel.Articles.Select(a => a.Reference).Should().Contain(LammeCAD.TestSupport.FictiveEquipment.Contactor);
        panel.Selected = panel.Articles.First(a => a.Reference == LammeCAD.TestSupport.FictiveEquipment.Contactor);

        j.Activate(2);
        j.Folio.Selection.Set(new[] { j.S["KM1"].Id });
        ThemeHotSwitchTests.Flush();
        int steps = j.Vm.Doc.UndoHistory.Count;
        j.Ui.YesNo = false;   // pas de proposition d'article compatible
        j.Ui.Prompt = LammeCAD.TestSupport.FictiveEquipment.Contactor;
        j.Run("component.article.assign");
        j.Ui.YesNo = true;
        j.Vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        ArticleOf(j, "KM1").Should().Be(LammeCAD.TestSupport.FictiveEquipment.Contactor);
        ArticleOf(j, "KM1p").Should().Be(LammeCAD.TestSupport.FictiveEquipment.Contactor, "les contacts partagent l'article de leur appareil");
        if (j.Vm.Chrome.IsEpure)
        {
            // indicateur de la carte : l'article de l'appareil (porté par le composant) est affiché pour la bobine sélectionnée
            ThemeHotSwitchTests.Flush();
            j.Folio.Selection.Ids.Should().Equal(j.S["KM1"].Id);
            var card = Host(j).PropertyCardView;
            card.IsVisible.Should().BeTrue();
            card.ArticleInfo.Text.Should().Contain(LammeCAD.TestSupport.FictiveEquipment.Contactor);
        }

        // nomenclature
        j.Run("report.bom");
        j.Vm.ReportPanel.Rows.Should().Contain(r => r.Cells.Any(c => c.Contains(LammeCAD.TestSupport.FictiveEquipment.Contactor)));

        // annuler
        j.Run("edit.undo");
        string.IsNullOrEmpty(ArticleOf(j, "KM1")).Should().BeTrue();
        j.Run("edit.redo");
        ArticleOf(j, "KM1").Should().Be(LammeCAD.TestSupport.FictiveEquipment.Contactor);
        j.Folio.Selection.Clear();
    }

    // ---------- 5. paramètres ----------

    private static void SettingsPersist(Journey j)
    {
        var settings = new SettingsViewModel(j.Vm);
        settings.Set("draw.grid.step", "2.5").Should().BeTrue();
        settings.Set("draw.ortho", "true").Should().BeTrue();
        settings.Set("draw.wire.color", "BU").Should().BeTrue();
        settings.Set("project.folio.format", "A4").Should().BeTrue();
        settings.Set("draw.grid.show", "false").Should().BeTrue();
        settings.Set("draw.grid.step", "abc").Should().BeFalse();
        j.Vm.OrthoMode.Should().BeTrue();
        j.Vm.Options.ShowGrid.Should().BeFalse();
        j.Vm.DefaultWireColor.Should().Be("BU");
        // le fil tracé prend la couleur par défaut
        j.Activate(2);
        j.Press("W");
        j.Click(30, 250); j.Click(30, 280);
        j.Press("Enter");
        j.Press("Escape");
        var drawn = j.Vm.Doc.All<Wire>().Single(w => w.Points[0] == new Point2(30, 250));
        drawn.Color.Should().Be("BU");
        j.Run("edit.undo");
        // folio ajouté après le réglage : même couleur
        j.Run("folio.add");
        j.Press("W");
        j.Click(30, 250); j.Click(30, 280);
        j.Press("Enter");
        j.Press("Escape");
        j.Vm.Doc.All<Wire>().Single(w => w.FolioId == j.Folio.FolioId).Color.Should().Be("BU", "folio créé après le réglage");
        j.Run("edit.undo"); j.Run("edit.undo");
        j.Vm.Folios.Should().HaveCount(2);

        // « redémarrage » : un nouveau ViewModel sur le même dossier de préférences
        var again = j.Rig.Vm(new FakeUi(), interfaceMode: j.Mode);
        try
        {
            again.Chrome.IsEpure.Should().Be(j.Mode == "epure", "l'habillage choisi est conservé");
            again.OrthoMode.Should().BeTrue();
            again.Options.ShowGrid.Should().BeFalse();
            again.DefaultWireColor.Should().Be("BU");
            again.Folios.Should().OnlyContain(f => f.Context.DefaultWireColor == "BU", "les outils du projet de démarrage suivent le réglage");
            var s2 = new SettingsViewModel(again);
            s2.Find("draw.grid.step")!.Value.Should().Be("2.5");
            s2.Find("project.folio.format")!.Value.Should().Be("A4");
            again.Doc.Folios.Should().OnlyContain(f => f.Width == 297 && f.Height == 210 && f.GridSpacing == 2.5, "nouveau projet du démarrage : réglages par défaut appliqués");
            again.IsModified.Should().BeFalse();
            again.Doc.CanUndo.Should().BeFalse("les réglages d'un projet neuf ne sont pas une étape que Ctrl+Z défait");
            again.Registry.Execute("folio.add").Should().BeTrue();
            again.Doc.Folios.Should().HaveCount(2).And.OnlyContain(f => f.Width == 297 && f.Height == 210 && f.GridSpacing == 2.5, "un folio ajouté suit les réglages du projet");
        }
        finally { again.Shutdown(); }

        // habillage changé à chaud depuis les paramètres, puis rétabli
        string other = j.Mode == "epure" ? "classic" : "epure";
        settings.Set("interface.mode", other).Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        j.Vm.Chrome.IsEpure.Should().Be(other == "epure");
        j.Win.Rail.IsVisible.Should().Be(other == "epure");
        Host(j).IsVisible.Should().BeTrue("le folio actif reste affiché");
        Tabs(j).Should().HaveCount(j.Vm.OpenFolios.Count);
        settings.Set("interface.mode", j.Mode).Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        j.Vm.Chrome.IsEpure.Should().Be(j.Mode == "epure");
        j.Win.Rail.IsVisible.Should().Be(j.Mode == "epure");
        Host(j).IsVisible.Should().BeTrue();
        Tabs(j).Should().HaveCount(j.Vm.OpenFolios.Count);

        // retour aux défauts pour la suite du parcours
        foreach (var k in new[] { "draw.grid.step", "draw.ortho", "draw.wire.color", "project.folio.format", "draw.grid.show" }) settings.Reset(k);
        j.Vm.OrthoMode.Should().BeFalse();
        j.Vm.Options.ShowGrid.Should().BeTrue();
    }

    // ---------- 6. rail, panneau volant, dock, carte, mini-barre ----------

    private static void Invoke(System.Windows.Controls.Primitives.ButtonBase b)
    {
        if (b is System.Windows.Controls.Button button)
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        else if (b is System.Windows.Controls.Primitives.ToggleButton t)
        {
            // clic réel d'un bouton à bascule : OnClick (IsChecked + événement Click + commande)
            typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(t, null);
        }
        ThemeHotSwitchTests.Flush();
    }

    private static Panels.FolioHost Host(Journey j) =>
        Descendants<Panels.FolioHost>(j.Win).Single(h => h.IsVisible && ReferenceEquals(h.DataContext, j.Folio));

    private static void Spaces(Journey j)
    {
        var doc = Snap(j.Vm);
        if (j.Vm.Chrome.IsEpure)
        {
            j.Win.Rail.IsVisible.Should().BeTrue();
            var buttons = j.Win.Rail.SpaceButtons;
            buttons.Should().HaveCount(j.Vm.Chrome.Spaces.Count);
            for (int i = 0; i < buttons.Count; i++)
            {
                var id = j.Vm.Chrome.Spaces[i].Id;
                Invoke(buttons[i]);
                j.Vm.Chrome.OpenSpaceId.Should().Be(id, "clic sur " + id);
                j.Win.Flyout.IsVisible.Should().BeTrue(id);
                buttons[i].IsChecked.Should().BeTrue(id);
                buttons.Where((_, k) => k != i).Should().OnlyContain(b => b.IsChecked == false, id);
                Invoke(buttons[i]);
                j.Vm.Chrome.OpenSpaceId.Should().BeNull("second clic sur " + id);
                j.Win.Flyout.IsVisible.Should().BeFalse(id);
                buttons[i].IsChecked.Should().BeFalse(id);
            }
            // Échap dans le panneau volant le ferme
            Invoke(buttons[0]);
            var inside = Descendants<System.Windows.Controls.Control>(j.Win.Flyout).First(c => c.IsVisible && c.Focusable);
            inside.Focus();
            j.Press("Escape", inside).Should().BeTrue();
            j.Vm.Chrome.IsFlyoutOpen.Should().BeFalse();
            buttons[0].IsChecked.Should().BeFalse("le bouton du rail suit la fermeture par Échap");
        }
        else
        {
            foreach (var id in new[] { "explorer", "history", "layers", "results", "properties", "library", "preview" })
            {
                j.Run("window.panel." + id);
                j.Run("window.panel." + id);
            }
        }
        Snap(j.Vm).Should().Equal(doc, "les panneaux sont hors document");
    }

    private static void CanvasChrome(Journey j)
    {
        j.Activate(2);
        j.Folio.Selection.Clear();
        ThemeHotSwitchTests.Flush();
        var host = Host(j);

        // glisser un symbole depuis la bibliothèque (survol puis dépôt)
        var canvas = Descendants<FolioCanvas>(host).Single();
        var (vx, vy) = j.Folio.Camera.WorldToView(new Point2(200, 120));
        var dip = VisualTreeHelper.GetDpi(canvas).DpiScaleX;
        canvas.SymbolOver(new DataObject(DragFormats.SymbolKey, "iec.signal.lamp"), new System.Windows.Point(vx / dip, vy / dip), ModifierKeys.None).Should().Be(DragDropEffects.Copy);
        j.Folio.DropSymbol(new Point2(200, 120), ModifierKeys.None).Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        var dropped = j.Vm.Doc.All<SymbolInstance>().Single(s => s.Position == new Point2(200, 120));
        dropped.SymbolKey.Should().Be("iec.signal.lamp");
        j.Folio.Tool.Should().BeOfType<SelectTool>();

        // sélection multiple au rectangle (zone vide → glisser)
        j.Folio.Selection.Clear();
        var a = new Point2(40, 25); var b = new Point2(125, 100);
        j.Folio.PointerMove(a, ModifierKeys.None);
        j.Folio.PointerDown(a, ModifierKeys.None);
        j.Folio.PointerMove(new Point2(80, 60), ModifierKeys.None);
        j.Folio.PointerMove(b, ModifierKeys.None);
        j.Folio.PointerUp(b, ModifierKeys.None);
        ThemeHotSwitchTests.Flush();
        j.Folio.Selection.Ids.Should().Contain(new[] { j.S["S0"].Id, j.S["F1c"].Id });
        j.Folio.Selection.Ids.Should().NotContain(j.S["KM1"].Id);
        // Maj+clic ajoute
        j.Click(j.Vm.Index.BoundsOf(j.S["KM1"].Id).Center, ModifierKeys.Shift);
        j.Folio.Selection.Ids.Should().Contain(j.S["KM1"].Id);
        ThemeHotSwitchTests.Flush();

        if (j.Vm.Chrome.IsEpure)
        {
            host.MiniBar.Visibility.Should().Be(Visibility.Visible, "mini-barre au-dessus de la sélection");
            host.PropertyCardView.IsVisible.Should().BeTrue("carte de propriétés de la sélection");
            host.Dock.IsVisible.Should().BeTrue();
        }

        // suppression puis annulation
        var selected = j.Folio.Selection.Ids.ToList();
        j.Press("Delete").Should().BeTrue();
        selected.Should().OnlyContain(id => j.Vm.Doc.Get(id) == null);
        j.Press("Ctrl+Z").Should().BeTrue();
        selected.Should().OnlyContain(id => j.Vm.Doc.Get(id) != null);
        j.Press("Escape");
        j.Folio.Selection.Clear();
        ThemeHotSwitchTests.Flush();
        if (j.Vm.Chrome.IsEpure)
        {
            host.MiniBar.Visibility.Should().Be(Visibility.Collapsed, "sans sélection");
            // dock : l'outil Fil
            var wireButton = host.Dock.ToolButtons[j.Vm.Chrome.DockTools.ToList().IndexOf("draw.wire")];
            Invoke(wireButton);
            j.Folio.Tool.Should().BeOfType<WireTool>();
            wireButton.IsChecked.Should().BeTrue();
            j.Press("Escape");
            j.Folio.Tool.Should().BeOfType<SelectTool>();
            ThemeHotSwitchTests.Flush();
            wireButton.IsChecked.Should().BeFalse();
        }
        // la lampe déposée est retirée (fin de l'étape)
        j.Folio.Selection.Set(new[] { dropped.Id });
        j.Press("Delete");
    }

    // ---------- 7. enregistrer, rouvrir, import / export ----------

    private static List<string> Nets(MainViewModel vm) =>
        vm.Potentials.Result.Potentials.Select(p => string.Join(",", p.Members.Where(m => !m.IsWire).Select(m => $"{m.Entity}:{m.Pin}").Order(StringComparer.Ordinal)))
            .Where(x => x.Length > 0).Order(StringComparer.Ordinal).ToList();

    private static List<string> Tags(MainViewModel vm) => vm.Doc.All<SymbolInstance>().Select(s => $"{s.Id}={vm.TagOf(s)}").Order(StringComparer.Ordinal).ToList();

    private static void SaveAndReopen(Journey j)
    {
        var saved = Snap(j.Vm);
        var nets = Nets(j.Vm);
        var tags = Tags(j.Vm);
        string? article = ArticleOf(j, "KM1");
        article.Should().Be(LammeCAD.TestSupport.FictiveEquipment.Contactor);
        var contacts = j.Vm.CrossRefs.Current.ForTag("KM1")!.Contacts.Select(CrossRefText.Contact).ToList();
        j.Path = j.Rig.Project("moteur.vcad");
        j.Ui.SaveFile = j.Path;
        j.Press("Ctrl+S").Should().BeTrue();
        File.Exists(j.Path).Should().BeTrue();
        j.Vm.IsModified.Should().BeFalse();
        j.Vm.CurrentPath.Should().Be(j.Path);

        j.Press("Ctrl+N").Should().BeTrue();
        j.Vm.Doc.All<SymbolInstance>().Should().BeEmpty();
        j.Ui.OpenFile = j.Path;
        j.Press("Ctrl+O").Should().BeTrue();
        ThemeHotSwitchTests.Flush();
        Snap(j.Vm).Should().Equal(saved);
        Nets(j.Vm).Should().Equal(nets);
        Tags(j.Vm).Should().Equal(tags);
        ArticleOf(j, "KM1").Should().Be(article);
        j.Vm.CrossRefs.Current.ForTag("KM1")!.Contacts.Select(CrossRefText.Contact).Should().Equal(contacts);
        j.Vm.IsModified.Should().BeFalse();
        j.Vm.Folios.Select(f => f.Name).Should().BeEquivalentTo("Puissance", "Commande 24 V");
        Host(j).Should().NotBeNull("le folio rouvert est affiché");

        // fermé ici (le verrou du projet est libéré), rouvert par un autre lancement
        j.Press("Ctrl+N").Should().BeTrue();
        var otherUi = new FakeUi();
        var other = j.Rig.Vm(otherUi, interfaceMode: j.Mode);
        try
        {
            other.UseCatalog(FullCatalog());
            other.Registry.Execute("file.open", j.Path).Should().BeTrue();
            otherUi.Messages.Should().BeEmpty();
            other.CurrentPath.Should().Be(j.Path);
            var got = Snap(other);
            var diff = saved.Keys.Union(got.Keys).Where(k => saved.GetValueOrDefault(k) != got.GetValueOrDefault(k))
                .Select(k => $"AVANT {saved.GetValueOrDefault(k)} APRÈS {got.GetValueOrDefault(k)}").ToList();
            diff.Should().BeEmpty();
            Nets(other).Should().Equal(nets);
        }
        finally { other.Shutdown(); }
        j.Ui.Messages.Clear();
        j.Press("Ctrl+O").Should().BeTrue();
        j.Ui.Messages.Should().BeEmpty("l'autre lancement a fermé le projet");
        Snap(j.Vm).Should().Equal(saved);
    }

    private static void ImportExport(Journey j)
    {
        var dxf = System.IO.Path.Combine(j.Rig.Root, "plan.dxf");
        File.WriteAllBytes(dxf, DxfKit.Bytes(DxfKit.File(DxfKit.Header("AC1015", 4), DxfKit.LayerTable(("Murs", 1, 0)), "", DxfKit.Line("Murs", 0, 0, 100, 0), DxfKit.Circle("Murs", 50, 50, 20), DxfKit.TextEnt("0", 10, 10, 2.5, "Armoire"))));
        // par le menu : fenêtre d'aperçu (doublure) ; puis l'import confirmé
        j.Ui.OpenFile = dxf;
        j.Run("file.import.dxf");
        j.Ui.DxfImportWindows.Should().Contain(dxf);
        int folios = j.Vm.Folios.Count, steps = j.Vm.Doc.UndoHistory.Count;
        j.Run("file.import.dxf", new DxfImportArgs(dxf, new LammeCAD.Domain.Exchange.Dxf.DxfImportOptions(null)));
        j.Vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        j.Vm.Folios.Should().HaveCount(folios + 1);
        j.Vm.Doc.All<GraphicShape>().Should().HaveCountGreaterThanOrEqualTo(2);

        var pdf = System.IO.Path.Combine(j.Rig.Root, "moteur.pdf");
        j.Run("file.export.pdf", new ExportPdfArgs(pdf, "tous", UsePrintLayout: true));
        File.ReadAllBytes(pdf).Take(5).Should().Equal("%PDF-"u8.ToArray());
        var dir = System.IO.Path.Combine(j.Rig.Root, "dxf");
        j.Run("file.export.dxf", new ExportDxfArgs(dir));
        Directory.GetFiles(dir, "*.dxf").Should().HaveCount(folios + 1);
        j.Ui.Messages.Where(m => m.StartsWith("error", StringComparison.Ordinal)).Should().BeEmpty();
        j.Run("edit.undo");
        j.Vm.Folios.Should().HaveCount(folios);
    }

    // ---------- 8. thèmes à chaud pendant un outil actif ----------

    private static void Themes(Journey j)
    {
        j.Activate(2);
        j.Press("W");
        j.Click(30, 250);   // fil commencé
        var tool = j.Folio.Tool;
        tool.Should().BeOfType<WireTool>();
        tool.Preview.Should().BeEmpty();
        j.Folio.PointerMove(new Point2(30, 280), ModifierKeys.None);
        tool.Preview.Should().NotBeEmpty();
        var corners = new Dictionary<string, SkiaSharp.SKColor>();
        foreach (var (mode, id) in new[] { (ThemeMode.Dark, "dark"), (ThemeMode.Monochrome, "mono"), (ThemeMode.HighContrast, "high-contrast"), (ThemeMode.Light, "light") })
        {
            j.Run("appearance.interface.set", id);
            using (var bmp = new SkiaSharp.SKBitmap(320, 200))
            {
                using (var c = new SkiaSharp.SKCanvas(bmp)) j.Folio.Render(c, 320, 200, j.Vm.CanvasTheme(j.Vm.Options.Theme));
                corners[id] = bmp.GetPixel(2, 2);
            }
            j.Vm.ActiveThemeMode.Should().Be(mode);
            ThemeAudit.FindStaleBrushes(j.Win, j.Vm.Tokens).Should().BeEmpty(id);
            j.Folio.Tool.Should().BeSameAs(tool, "l'outil actif survit au changement de thème : " + id);
            tool.Preview.Should().NotBeEmpty(id);
        }
        corners["dark"].Should().NotBe(corners["light"], "le fond du canevas suit le thème");
        j.Press("Escape");
        j.Press("Escape");
        j.Folio.Tool.Should().BeOfType<SelectTool>();
        j.Vm.Doc.All<Wire>().Should().NotContain(w => w.Points[0] == new Point2(30, 250), "fil abandonné");
    }

    // ---------- 9. chaque tuile de chaque espace (épuré) ----------

    private static void Tiles(Journey j)
    {
        if (!j.Vm.Chrome.IsEpure) return;
        j.Ui.Messages.Clear();
        j.Ui.Prompt = null;
        j.Ui.YesNo = false;
        var clicked = new List<string>();
        for (int i = 0; i < j.Vm.Chrome.Spaces.Count; i++)
        {
            var space = j.Vm.Chrome.Spaces[i];
            for (int t = 0; ; t++)
            {
                if (j.Vm.Chrome.OpenSpaceId != space.Id) { j.Vm.Chrome.Open(space.Id); ThemeHotSwitchTests.Flush(); }
                var tiles = j.Win.Flyout.TileButtons;
                if (t >= tiles.Count) break;
                if (!tiles[t].IsEnabled) continue;
                clicked.Add($"{space.Id}#{t}");
                Invoke(tiles[t]);
                if (j.Folio.Tool is not SelectTool) { j.Press("Escape"); j.Press("Escape"); }
            }
        }
        clicked.Should().NotBeEmpty();
        j.Ui.Messages.Where(m => m.StartsWith("error", StringComparison.Ordinal)).Should().BeEmpty();
        j.Vm.Chrome.Close();
        j.Ui.YesNo = true;
    }

    private static void OffPage(Journey j)
    {
        j.Activate(1);
        var outFlag = j.Place("OUT", "iec.flag.offpage_out", 140, 20);
        j.Wire("OUT", "1", "Q1", "1");
        void Label(SymbolInstance flag)
        {
            j.Folio.Selection.Set(new[] { flag.Id });
            j.Ui.AttributesEdit = g => g.SymbolRows.Add(new AttributeRow { Key = "label", Value = "L24V" });
            j.Run("component.attribute.edit");
            j.Ui.AttributesEdit = null;
            j.Folio.Selection.Clear();
        }
        Label(outFlag);
        j.Activate(2);
        var inFlag = j.Place("IN", "iec.term.flag_in", 60, 15);
        j.Wire("IN", "1", "S0", "11");
        Label(inFlag);
        j.Press("Escape");

        // même potentiel des deux côtés du renvoi, renvois croisés vers l'autre folio
        j.PotentialOf("S0", "11").Should().NotBeNull().And.BeSameAs(j.PotentialOf("Q1", "1"));
        CrossRefText.Ends(j.Vm.CrossRefs.Current.OppositeEnds(inFlag.Id)).Should().StartWith("/1.");
        CrossRefText.Ends(j.Vm.CrossRefs.Current.OppositeEnds(outFlag.Id)).Should().StartWith("/2.");
    }
}

/// <summary>Défauts trouvés par le parcours utilisateur (P19/d), chacun isolé.</summary>
[Collection("MainWindow")]
public class UserJourneyFindingsTests
{
    /// <summary>Défaut 1 : les réglages par défaut d'un projet neuf formaient une étape d'annulation (Ctrl+Z ramenait le folio A3 et rendait le projet « modifié »).</summary>
    [Fact]
    public void A_new_project_with_saved_defaults_has_nothing_to_undo()
    {
        using var rig = new Rig();
        var first = rig.Vm();
        var settings = new SettingsViewModel(first);
        settings.Set("project.folio.format", "A4").Should().BeTrue();
        settings.Set("draw.grid.step", "2.5").Should().BeTrue();
        first.Registry.Execute("file.new").Should().BeTrue();
        foreach (var vm in new[] { first, rig.Vm() })
        {
            vm.Doc.Folios.Should().ContainSingle().Which.Width.Should().Be(297);
            vm.Doc.Folios.Single().GridSpacing.Should().Be(2.5);
            vm.Doc.CanUndo.Should().BeFalse();
            vm.IsModified.Should().BeFalse();
            vm.Registry.CanExecute("edit.undo").Should().BeFalse();
        }
    }

    /// <summary>Défaut 3 : Entrée dans une liste ou un arbre (bibliothèque) ré-exécutait la dernière commande au lieu de valider l'élément.</summary>
    [Fact]
    public void Enter_in_a_list_is_left_to_the_list_even_when_a_command_can_be_repeated()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("draw.wire").Should().BeTrue();
        vm.ActiveFolio!.ExitTool();
        vm.LastRepeatableCommand.Should().Be("draw.wire");
        vm.HandleKey("Enter", KeyFocus.ItemList).Should().BeFalse();
        vm.ActiveFolio.Tool.Should().BeOfType<SelectTool>();
        vm.HandleKey("Enter", KeyFocus.Canvas).Should().BeTrue("sur le canevas, Entrée répète toujours");
        vm.ActiveFolio.Tool.Should().BeOfType<WireTool>();
    }

    /// <summary>Défaut 2 : la carte de propriétés lisait la référence d'article sur le symbole alors qu'elle est portée par le composant de l'appareil.</summary>
    [Fact]
    public void The_card_shows_the_article_of_the_device_of_the_selected_symbol()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            UserJourneyTests.CopyDir(LammeCAD.TestSupport.FictiveEquipment.StartFolder, System.IO.Path.Combine(rig.Root, "assets-articles-start"));
            var vm = rig.Vm(new FakeUi(), interfaceMode: "epure");
            vm.UseCatalog(RealSymbols.Catalog());
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var f = vm.ActiveFolio!;
                vm.Registry.Execute("symbol.insert", RealSymbols.Coil).Should().BeTrue();
                var p = new Point2(100, 80);
                f.PointerMove(p, ModifierKeys.None); f.PointerDown(p, ModifierKeys.None); f.PointerUp(p, ModifierKeys.None);
                f.ExitTool();
                var coil = vm.Doc.All<SymbolInstance>().Single();
                f.Selection.Set(new[] { coil.Id });
                vm.Registry.Execute("component.assign", "KM1").Should().BeTrue();
                vm.Registry.Execute("catalog.starter").Should().BeTrue();
                vm.ArticleCatalog.Should().NotBeNull();
                vm.Registry.Execute("component.article.assign", LammeCAD.TestSupport.FictiveEquipment.Contactor).Should().BeTrue();
                vm.Doc.Get<SymbolInstance>(coil.Id)!.ComponentId.Should().NotBeNull();
                ThemeHotSwitchTests.Flush();
                var card = UserJourneyTests.Descendants<Panels.FolioHost>(win).Single(h => h.IsVisible).PropertyCardView;
                card.IsVisible.Should().BeTrue();
                card.ArticleInfo.Text.Should().Contain(LammeCAD.TestSupport.FictiveEquipment.Contactor);
                return 0;
            }
            finally { win.Close(); }
        });
    }
}
