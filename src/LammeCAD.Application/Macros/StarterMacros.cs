using LammeCAD.Domain;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Potentials;

namespace LammeCAD.Application.Macros;

/// <summary>
/// Macros de départ livrées (spec 20 § 7), dessinées en code avec les symboles IEC du dépôt (assets/symbols/iec) : aucun contenu de logiciel tiers.
/// Source : schémas de principe usuels (démarrage direct, auto-maintien, arrêt d'urgence, signalisation, alimentation 24 V) ; articles
/// <c>DEMO-…</c> fictifs de la base de démonstration. // À VALIDER par un électricien/BE avant usage réel
/// Lecture seule ; repères « ? » attribués à l'insertion selon les règles du projet ; point d'insertion = coin haut-gauche.
/// </summary>
public static class StarterMacros
{
    public const string Source = "LammeCAD — schémas de principe usuels, valeurs indicatives (À VALIDER)";

    public const string DirectStarter = "Départ moteur direct", DriveStarter = "Départ moteur variateur", StartStop = "Commande marche/arrêt auto-maintien",
        EmergencyStop = "Arrêt d'urgence", PilotLight = "Voyant de signalisation", Supply24V = "Alimentation 24 V";

    private static readonly Lazy<IReadOnlyList<Macro>> Built = new(BuildAll);

    /// <summary>Les six macros de départ, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<Macro> All => Built.Value;

    public static Macro? Find(string? name) => All.FirstOrDefault(m => string.Equals(m.Header.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Clés de symboles utilisées (contrôle de présence dans la bibliothèque).</summary>
    public static IEnumerable<string> SymbolKeys => All.SelectMany(m => m.Fragment.Items.OfType<SymbolInstance>().Select(s => s.SymbolKey)).Distinct(StringComparer.Ordinal);

    private const string Note = " Valeurs et articles DEMO indicatifs : À VALIDER par un électricien/BE avant usage réel.";
    private static readonly DateTimeOffset Date = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<Macro> BuildAll() => new[]
    {
        Direct(), Drive(), Command(), Emergency(), Light(), Supply(),
    };

    // ----- départ moteur direct : puissance (Q, KM, X1, câble, M 3~) + commande marche/arrêt auto-maintien sur le même KM -----
    private static Macro Direct()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        var q = k.Comp("-Q?", "{{ART_Q}}");
        k.Sym("iec.prot.breaker_motor3p", 10, 30, q);
        k.Wires3(40, 50);
        var km = k.Comp("-KM?", "{{ART_KM}}");
        k.Sym("iec.contact.power3p", 10, 60, km);
        k.Wires3(70, 80);
        k.MotorOutput(90, 115, 130);
        k.StartStopCircuit(65, km);
        return k.Build(DirectStarter, "Départs moteurs",
            "Démarrage direct : disjoncteur moteur, contacteur, bornier, câble 4G, moteur M 3~, commande marche/arrêt avec auto-maintien sur le même contacteur." + Note,
            Var("DEPART", "Libellé du départ", "Moteur"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_KM", "Article du contacteur", "DEMO-CT-3P-09-24DC"));
    }

    // ----- départ moteur variateur : Q, variateur, X1, câble, M 3~ -----
    private static Macro Drive()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        var q = k.Comp("-Q?", "{{ART_Q}}");
        k.Sym("iec.prot.breaker_motor3p", 10, 30, q);
        k.Wires3(40, 50);
        var vf = k.Comp("-T?", "{{ART_VF}}");
        k.Sym("iec.mach.vfd", 10, 65, vf);
        k.Wires3(80, 90);
        k.MotorOutput(100, 125, 140);
        return k.Build(DriveStarter, "Départs moteurs",
            "Départ par variateur de fréquence : disjoncteur moteur, variateur, bornier, câble 4G, moteur M 3~ (commande du variateur non dessinée)." + Note,
            Var("DEPART", "Libellé du départ", "Moteur variateur"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_VF", "Article du variateur", "DEMO-VF-T400-1.5"));
    }

    // ----- commande marche/arrêt avec auto-maintien seule -----
    private static Macro Command()
    {
        var k = new Sketch();
        var km = k.Comp("-KM?", "{{ART_KM}}");
        k.StartStopCircuit(0, km);
        k.Text(20, 92, "{{FONCTION}}", 2.5);
        return k.Build(StartStop, "Commande",
            "Arrêt (NF) puis marche (NO) en série, contact auxiliaire 13-14 du contacteur en auto-maintien, bobine A1-A2, entre les renvois 24V et 0V." + Note,
            Var("FONCTION", "Fonction commandée", "Marche moteur"), Var("ART_KM", "Article du contacteur", "DEMO-CT-3P-09-24DC"));
    }

    // ----- arrêt d'urgence : coup de poing NF entre 24V et un renvoi de départ -----
    private static Macro Emergency()
    {
        var k = new Sketch();
        k.Flag("iec.term.flag_in", 0, 0, "24V");
        k.Wire((0, 0), (0, 10));
        var s = k.Comp("-S?", "");
        k.Sym("iec.ctrl.estop", 0, 20, s);
        k.Text(8, 22, "Arrêt d'urgence", 2.5);
        k.Wire((0, 30), (0, 40));
        k.Flag("iec.flag.offpage_out", 0, 40, "{{SORTIE}}");
        return k.Build(EmergencyStop, "Sécurité",
            "Arrêt d'urgence coup de poing (contact NF 11-12) coupant le potentiel de sortie ; ne remplace pas une étude de la chaîne de sécurité." + Note,
            Var("SORTIE", "Renvoi de sortie", "24V-AU"));
    }

    // ----- voyant de signalisation entre 24V et 0V -----
    private static Macro Light()
    {
        var k = new Sketch();
        k.Flag("iec.term.flag_in", 0, 0, "24V");
        k.Wire((0, 0), (0, 10));
        var h = k.Comp("-H?", "{{ART_H}}");
        k.Sym("iec.signal.lamp", 0, 20, h);
        k.Text(8, 22, "{{LIBELLE}}", 2.5);
        k.Wire((0, 30), (0, 40));
        k.Flag("iec.term.flag_in", 0, 40, "0V");
        return k.Build(PilotLight, "Signalisation", "Voyant lumineux X1-X2 alimenté entre les renvois 24V et 0V." + Note,
            Var("LIBELLE", "Libellé du voyant", "Marche"), Var("ART_H", "Article du voyant", "DEMO-VY-VERT-24"));
    }

    // ----- alimentation 24 V : disjoncteur 2P, alimentation à découpage, renvois 24V / 0V -----
    private static Macro Supply()
    {
        var k = new Sketch();
        // renvois décalés en hauteur : le libellé du second (à gauche de son renvoi) ne recouvre pas le premier
        k.Flag("iec.term.flag_in", 0, -10, "L1");
        k.Flag("iec.term.flag_in", 10, 0, "N");
        k.Wire((0, -10), (0, 20));
        k.Wire((10, 0), (10, 20));
        var q = k.Comp("-Q?", "{{ART_Q}}");
        k.Sym("iec.prot.breaker2p", 5, 30, q);
        k.Wire((0, 40), (0, 50));
        k.Wire((10, 40), (10, 50));
        var g = k.Comp("-G?", "{{ART_G}}");
        k.Sym("iec.mach.smps_24v", 5, 65, g);
        k.Text(18, 67, "24 V DC", 2.5);
        k.Wire((0, 80), (0, 100));
        k.Wire((10, 80), (10, 90));
        k.Flag("iec.flag.offpage_out", 0, 100, "24V");
        k.Flag("iec.flag.offpage_out", 10, 90, "0V");
        return k.Build(Supply24V, "Alimentations", "Alimentation à découpage 230 V AC / 24 V DC protégée par un disjoncteur 2P ; sorties sur les renvois 24V et 0V." + Note,
            Var("ART_Q", "Article du disjoncteur", "DEMO-DJ-2P-C06"), Var("ART_G", "Article de l'alimentation", "DEMO-AL-24-5"));
    }

    private static MacroVariable Var(string name, string label, string value) => new(name, label, value);

    /// <summary>Esquisse d'une macro : entités du fragment et objets logiques, folio fictif (remplacé à l'insertion).</summary>
    private sealed class Sketch
    {
        private static readonly EntityId Folio = new(new Guid("6d1a3c52-7a1f-4f0e-9c39-0b8e6c2a2020"));
        private readonly List<FolioEntity> _items = new();
        private readonly List<Component> _comps = new();
        private readonly List<TerminalStrip> _strips = new();
        private readonly List<Terminal> _terms = new();
        private readonly List<Cable> _cables = new();
        private readonly List<CableCore> _cores = new();

        private int Z => _items.Count;

        public Component Comp(string tag, string article)
        {
            var c = new Component { Id = EntityId.New(), Tag = tag, ArticleRef = article.Length == 0 ? null : article };
            _comps.Add(c);
            return c;
        }

        public SymbolInstance Sym(string key, double x, double y, Component? comp = null, string tag = "")
        {
            var s = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, ZOrder = Z, SymbolKey = key, Position = new Point2(x, y), ComponentId = comp?.Id, Tag = tag };
            _items.Add(s);
            return s;
        }

        public SymbolInstance Flag(string key, double x, double y, string label)
        {
            var s = Sym(key, x, y);
            var labelled = s with { Tag = label, Attributes = s.Attributes.With(PotentialEngine.LabelAttribute, label) };
            _items[^1] = labelled;
            return labelled;
        }

        public Wire Wire(params (double X, double Y)[] pts)
        {
            var w = new Wire { Id = EntityId.New(), FolioId = Folio, ZOrder = Z, Points = pts.Select(p => new Point2(p.X, p.Y)).ToValueList() };
            _items.Add(w);
            return w;
        }

        public void Text(double x, double y, string text, double height) =>
            _items.Add(new TextItem { Id = EntityId.New(), FolioId = Folio, ZOrder = Z, Position = new Point2(x, y), Text = text, Height = height });

        /// <summary>Renvois L1, L2, L3 en x = 0, 10, 20, décalés en hauteur (y = -20, -10, 0) pour que leurs libellés restent lisibles, et fils jusqu'aux bornes amont (y = 20).</summary>
        public void Phases()
        {
            string[] labels = { "L1", "L2", "L3" };
            for (int i = 0; i < 3; i++)
            {
                double y = (i - 2) * 10;
                Flag("iec.term.flag_in", i * 10, y, labels[i]);
                Wire((i * 10, y), (i * 10, 20));
            }
        }

        /// <summary>Trois fils verticaux x = 0, 10, 20 entre <paramref name="y1"/> et <paramref name="y2"/>.</summary>
        public List<Wire> Wires3(double y1, double y2) => Enumerable.Range(0, 3).Select(i => Wire((i * 10, y1), (i * 10, y2))).ToList();

        /// <summary>
        /// Bornier -X1 (3 bornes de passage centrées en <paramref name="yTerm"/>), câble -W? 4G (âmes 1-3 sur les fils des bornes au moteur),
        /// moteur M 3~ centré en (10, <paramref name="yMotor"/>), broches U/V/W en <paramref name="yPins"/>.
        /// </summary>
        public void MotorOutput(double yTerm, double yPins, double yMotor)
        {
            var strip = new TerminalStrip { Id = EntityId.New(), Tag = "-X1", Description = "Bornier puissance" };
            _strips.Add(strip);
            var syms = new List<SymbolInstance>();
            for (int i = 0; i < 3; i++)
            {
                var ts = Sym("iec.term.single", i * 10, yTerm, tag: i == 0 ? "-X1" : "");
                syms.Add(ts);
                _terms.Add(new Terminal
                {
                    Id = EntityId.New(), StripId = strip.Id, Number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Order = i + 1,
                    ArticleRef = "DEMO-BN-2.5-G", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(ts.Id) }),
                });
            }
            var wires = Wires3(yTerm + 10, yPins);
            var m = Comp("-M?", "");
            _comps[^1] = m with { Attributes = m.Attributes.With("power", "{{PUISSANCE}} kW") };
            var motor = Sym("iec.motor.3ph", 10, yMotor, m);
            Text(25, yMotor + 2, "{{PUISSANCE}} kW", 2.5);
            Text(25, yTerm + 18, "{{@CABLE}}", 2.5);
            var cable = new Cable
            {
                Id = EntityId.New(), Tag = "-W?", Type = "H07RN-F", CoreCount = 4, CrossSection = 2.5, HasProtectiveCore = true, From = strip.Id, To = m.Id,
                Attributes = ValueMap.Empty.With(MacroRules.CrossSectionAttribute, "{{SECTION}}"),
            };
            _cables.Add(cable);
            string[] colors = { "BN", "BK", "GY", "GNYE" };
            string[] pins = { "U", "V", "W" };
            for (int i = 0; i < 4; i++)
                _cores.Add(new CableCore
                {
                    Id = EntityId.New(), CableId = cable.Id, Index = i + 1, Color = colors[i],
                    Wire = i < 3 ? wires[i].Id : null, From = i < 3 ? new SymbolLink(syms[i].Id, "2") : null, To = i < 3 ? new SymbolLink(motor.Id, pins[i]) : null,
                });
        }

        /// <summary>
        /// Circuit de commande en x = <paramref name="x"/> : 24V, arrêt NF, marche NO, auto-maintien 13-14 du contacteur en x + 15, bobine, 0V. Les dérivations
        /// de l'auto-maintien arrivent hors du milieu des fils (y = 35 sur 30-45, y = 70 sur 65-80) : les numéros de fil ne tombent pas sur les jonctions (I5).
        /// </summary>
        public void StartStopCircuit(double x, Component km)
        {
            Flag("iec.term.flag_in", x, 0, "24V");
            Wire((x, 0), (x, 10));
            Sym("iec.ctrl.pb_nc", x, 20, Comp("-S?", "DEMO-BP-O-ROUGE"));
            Wire((x, 30), (x, 45));
            Sym("iec.ctrl.pb_no", x, 55, Comp("-S?", "DEMO-BP-F-VERT"));
            Sym("iec.contact.no", x + 15, 55, km);
            Wire((x, 35), (x + 15, 35), (x + 15, 45));
            Wire((x + 15, 65), (x + 15, 70), (x, 70));
            Wire((x, 65), (x, 80));
            Sym("iec.coil.contactor", x, 90, km);
            Wire((x, 100), (x, 125));
            Flag("iec.term.flag_in", x, 125, "0V");
        }

        public Macro Build(string name, string category, string description, params MacroVariable[] vars)
        {
            var ip = new Point2(0, 0);
            var fragment = new ClipboardFragment(ClipboardFragment.CurrentVersion, _items.ToValueList(), _comps.ToValueList(), ip, 5, "");
            var header = new MacroHeader(name, description, category, Date, ip, RenumberTags: true, vars.ToValueList());
            return new Macro(header, fragment, new MacroLogic(_strips.ToValueList(), _terms.ToValueList(), _cables.ToValueList(), _cores.ToValueList()));
        }
    }
}
