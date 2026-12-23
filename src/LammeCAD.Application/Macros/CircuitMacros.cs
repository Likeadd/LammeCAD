using LammeCAD.Domain;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;

namespace LammeCAD.Application.Macros;

/// <summary>
/// Circuits terminaux dessinés par « Schéma depuis la liste des récepteurs » : un par usage, sous disjoncteur différentiel ou sous interrupteur
/// différentiel et disjoncteur. Absents de la bibliothèque : l'assistant choisit la variante d'après le matériel trouvé.
/// </summary>
public static partial class StarterMacros
{
    private static readonly Lazy<IReadOnlyList<Macro>> BuiltCircuits = new(() =>
        Enum.GetValues<CircuitUse>().SelectMany(u => new[] { Circuit(u, false), Circuit(u, true) }).ToList());

    public static IReadOnlyList<Macro> Circuits => BuiltCircuits.Value;

    /// <summary>Nom du schéma d'un usage ; <paramref name="separate"/> : interrupteur différentiel séparé du disjoncteur.</summary>
    public static string CircuitName(CircuitUse use, bool separate) => use switch
    {
        CircuitUse.Lighting => "Circuit éclairage",
        CircuitUse.Sockets => "Circuit prises de courant",
        CircuitUse.ThreePhaseSocket => "Circuit prise triphasée",
        _ => "Circuit chauffage",
    } + (separate ? " (différentiel et disjoncteur)" : " (disjoncteur différentiel)");

    private static Macro Circuit(CircuitUse use, bool separate)
    {
        bool three = use == CircuitUse.ThreePhaseSocket;
        var k = new Sketch();
        k.Text(0, -36, "{{DEPART}}", 3);
        int live = three ? 4 : 2;
        string[] labels = three ? new[] { "L1", "L2", "L3", "N" } : new[] { "{{PHASE}}", "N" };
        double mid = (live - 1) * 5, pe = live * 10;
        void Column(double y1, double y2) { for (int i = 0; i < live; i++) k.Wire((i * 10, y1), (i * 10, y2)); }
        for (int i = 0; i < live; i++)
        {
            double y = (i - live + 1) * 10;
            k.Flag("iec.term.flag_in", i * 10, y, labels[i]);
            k.Wire((i * 10, y), (i * 10, 20));
        }
        double at = 30;
        if (separate)
        {
            k.Sym(three ? "iec.prot.rcd4p" : "iec.prot.rcd2p", mid, at, k.Comp("-Q?", "{{ART_ID}}"));
            Column(at + 10, at + 20);
            at += 30;
            k.Sym(three ? "iec.prot.breaker4p" : "iec.prot.breaker1pn", mid, at, k.Comp("-Q?", "{{ART_Q}}"));
        }
        else k.Sym(three ? "iec.prot.rcbo4p" : "iec.prot.rcbo1pn", mid, at, k.Comp("-Q?", "{{ART_Q}}"));
        Column(at + 10, at + 20);
        double term = at + 30;
        k.Flag("iec.term.flag_in", pe, term - 20, "PE");
        k.Wire((pe, term - 20), (pe, term - 10));
        k.CircuitOutput(use, live, term);
        k.Text(-8, term + 62, "{{@CABLE}}", 2.5);   // sous le circuit : le texte n'atteint pas le voisin
        k.Text(-8, term + 68, "{{PUISSANCE}} kW", 2.5);
        var vars = new List<MacroVariable>
        {
            Var("DEPART", "Libellé du circuit", "Circuit"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"), Var("ART_Q", "Article du disjoncteur", ""),
        };
        if (!three) vars.Add(Var("PHASE", "Phase", "L1"));
        if (separate) vars.Add(Var("ART_ID", "Article de l'interrupteur différentiel", ""));
        return k.Build(CircuitName(use, separate), "Circuits terminaux",
            "Circuit terminal protégé à 30 mA : protection, bornier, câble avec conducteur de protection, récepteur." + Note, vars.ToArray());
    }

    private sealed partial class Sketch
    {
        /// <summary>Bornes -X1 (phases, neutre, PE) centrées en <paramref name="y"/>, câble -W? et récepteur de l'usage ; une âme par borne.</summary>
        public void CircuitOutput(CircuitUse use, int live, double y)
        {
            var strip = new TerminalStrip { Id = EntityId.New(), Tag = "-X1", Description = "Bornier puissance" };
            _strips.Add(strip);
            var terms = new List<SymbolInstance>();
            for (int i = 0; i <= live; i++)
            {
                var ts = Sym(i == live ? "iec.term.pe" : "iec.term.single", i * 10, y, tag: i == 0 ? "-X1" : "");
                terms.Add(ts);
                _terms.Add(new Terminal
                {
                    Id = EntityId.New(), StripId = strip.Id, Number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Order = i + 1,
                    Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(ts.Id) }),
                });
            }
            double from = y + 10, load = y + 40, pe = live * 10;
            var comp = Comp(use is CircuitUse.Sockets or CircuitUse.ThreePhaseSocket ? "-XS?" : "-E?", "");
            _comps[^1] = comp with { Attributes = comp.Attributes.With("power", "{{PUISSANCE}} kW") };
            var ends = new List<SymbolLink>();
            var wires = new List<Wire>();
            void Core(SymbolInstance symbol, string pin, params (double, double)[] points) { wires.Add(Wire(points)); ends.Add(new SymbolLink(symbol.Id, pin)); }
            switch (use)
            {
                case CircuitUse.Sockets:
                    var socket = Sym("iec.term.socket_2pt", 5, load, comp);
                    Core(socket, "1", (0, from), (0, load - 10));
                    Core(socket, "2", (10, from), (10, load - 10));
                    Core(socket, "3", (pe, from), (pe, load + 15), (5, load + 15), (5, load + 10));
                    break;
                case CircuitUse.ThreePhaseSocket:
                    var big = Sym("iec.term.socket_3pnt", 15, load, comp);
                    string[] pins = { "L1", "L2", "L3", "N" };
                    for (int i = 0; i < 4; i++) Core(big, pins[i], (i * 10, from), (i * 10, load - 20), (7.5 + i * 5, load - 20), (7.5 + i * 5, load - 10));
                    Core(big, "PE", (pe, from), (pe, load + 15), (15, load + 15), (15, load + 10));
                    break;
                default:
                    var one = Sym(use == CircuitUse.Lighting ? "iec.signal.lamp" : "iec.sens.heater_resistor", 0, load, comp);
                    var frame = Sym("iec.term.earth_frame", pe, load);
                    Core(one, use == CircuitUse.Lighting ? "X1" : "1", (0, from), (0, load - 10));
                    Core(one, use == CircuitUse.Lighting ? "X2" : "2", (10, from), (10, load + 15), (0, load + 15), (0, load + 10));
                    Core(frame, "1", (pe, from), (pe, load - 5));
                    break;
            }
            var cable = new Cable
            {
                Id = EntityId.New(), Tag = "-W?", Type = "U-1000 R2V", CoreCount = live + 1, CrossSection = 2.5, HasProtectiveCore = true, From = strip.Id, To = comp.Id,
                Attributes = ValueMap.Empty.With(MacroRules.CrossSectionAttribute, "{{SECTION}}"),
            };
            _cables.Add(cable);
            string[] colors = live == 4 ? new[] { "BN", "BK", "GY", "BU", "GNYE" } : new[] { "BN", "BU", "GNYE" };
            for (int i = 0; i <= live; i++)
                _cores.Add(new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = i + 1, Color = colors[i], Wire = wires[i].Id, From = new SymbolLink(terms[i].Id, "2"), To = ends[i] });
        }
    }
}
