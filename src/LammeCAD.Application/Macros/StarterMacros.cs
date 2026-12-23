using LammeCAD.Domain;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Potentials;

namespace LammeCAD.Application.Macros;

/// <summary>
/// Macros de départ livrées (spec 20 § 7), dessinées en code avec les symboles IEC du dépôt (assets/symbols/iec) : aucun contenu de logiciel tiers.
/// Source : schémas de principe usuels (démarrages direct, inverseur, étoile-triangle et progressif, auto-maintien, arrêt d'urgence,
/// télérupteur, pompe de relevage, signalisation, alimentation 24 V) ; articles
/// <c>DEMO-…</c> fictifs de la base de démonstration. // À VALIDER par un électricien/BE avant usage réel
/// Lecture seule ; repères « ? » attribués à l'insertion selon les règles du projet ; point d'insertion = coin haut-gauche.
/// </summary>
public static partial class StarterMacros
{
    public const string Source = "LammeCAD — schémas de principe usuels, valeurs indicatives (À VALIDER)";

    public const string DirectStarter = "Départ moteur direct", DriveStarter = "Départ moteur variateur", StartStop = "Commande marche/arrêt auto-maintien",
        EmergencyStop = "Arrêt d'urgence", PilotLight = "Voyant de signalisation", Supply24V = "Alimentation 24 V",
        ReversingStarter = "Départ moteur inverseur", StarDeltaStarter = "Départ moteur étoile-triangle", SoftStarter = "Départ moteur démarreur progressif",
        PumpStation = "Pompe de relevage", ImpulseLighting = "Éclairage par télérupteur", SafetyRelay = "Arrêt d'urgence avec relais de sécurité";

    private static readonly Lazy<IReadOnlyList<Macro>> Built = new(BuildAll);

    /// <summary>Les macros de départ, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<Macro> All => Built.Value;

    /// <summary>Macro de départ ou schéma de circuit terminal (<see cref="Circuits"/>).</summary>
    public static Macro? Find(string? name) => All.Concat(Circuits).FirstOrDefault(m => string.Equals(m.Header.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Clés de symboles utilisées (contrôle de présence dans la bibliothèque).</summary>
    public static IEnumerable<string> SymbolKeys => All.SelectMany(m => m.Fragment.Items.OfType<SymbolInstance>().Select(s => s.SymbolKey)).Distinct(StringComparer.Ordinal);

    private const string Note = " Valeurs et articles DEMO indicatifs : À VALIDER par un électricien/BE avant usage réel.";
    private static readonly DateTimeOffset Date = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<Macro> BuildAll() => new[]
    {
        Direct(), Drive(), Command(), Emergency(), Light(), Supply(),
        Reversing(), StarDelta(), Soft(), Pump(), Lighting(), Safety(),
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

    // ----- départ moteur variateur : Q, KM de ligne, variateur, X1, câble, M 3~, commande marche/arrêt -----
    private static Macro Drive()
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
        k.Sym("iec.mach.vfd", 10, 95, k.Comp("-T?", "{{ART_VF}}"));
        k.Wires3(110, 120);
        k.MotorOutput(130, 155, 170);
        k.StartStopCircuit(65, km);
        return k.Build(DriveStarter, "Départs moteurs",
            "Départ par variateur de fréquence : disjoncteur moteur, contacteur de ligne, variateur, bornier, câble 4G, moteur M 3~ et commande marche/arrêt du contacteur (ordre de marche, réglages et entrée de sécurité du variateur non dessinés)." + Note,
            Var("DEPART", "Libellé du départ", "Moteur variateur"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_KM", "Article du contacteur", "DEMO-CT-3P-09-24DC"), Var("ART_VF", "Article du variateur", "DEMO-VF-T400-1.5"));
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

    // ----- inverseur : KM1 avant, KM2 arrière (phases 1 et 3 croisées à la sortie), verrouillage électrique par les contacts NF -----
    private static Macro Reversing()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        k.Sym("iec.prot.breaker_motor3p", 10, 30, k.Comp("-Q?", "{{ART_Q}}"));
        k.Wires3(40, 60);
        var forward = k.Comp("-KM?", "{{ART_KM}}");
        var reverse = k.Comp("-KM?", "{{ART_KM}}");
        k.Sym("iec.contact.power3p", 10, 70, forward);
        k.Sym("iec.contact.power3p", 50, 70, reverse);
        k.Wires3(80, 105);
        for (int i = 0; i < 3; i++)
        {
            double from = i * 10, to = 40 + i * 10, crossed = 20 - i * 10;
            k.Wire((from, 45 + i * 5), (to, 45 + i * 5), (to, 60));
            k.Wire((to, 80), (to, 95 - i * 5), (crossed, 95 - i * 5));
        }
        k.MotorOutput(115, 140, 155);

        const double x = 95;
        k.Flag("iec.term.flag_in", x, 0, "24V");
        k.Wire((x, 0), (x, 10));
        k.Sym("iec.ctrl.pb_nc", x, 20, k.Comp("-S?", "DEMO-BP-O-ROUGE"));
        k.Wire((x, 30), (x, 45));
        k.Wire((x, 40), (x + 55, 40), (x + 55, 45));
        k.Wire((x + 40, 40), (x + 40, 45));
        foreach (var (at, own, other, label) in new[] { (x, forward, reverse, "Avant"), (x + 40, reverse, forward, "Arrière") })
        {
            k.Sym("iec.ctrl.pb_no", at, 55, k.Comp("-S?", "DEMO-BP-F-VERT"));
            k.Sym("iec.contact.no", at + 15, 55, own);
            k.Wire((at + 15, 65), (at + 15, 70), (at, 70));
            k.Wire((at, 65), (at, 80));
            k.Sym("iec.contact.nc", at, 90, other);
            k.Wire((at, 100), (at, 110));
            k.Sym("iec.coil.contactor", at, 120, own);
            k.Text(at + 9, 121, label, 2.5);
            k.Wire((at, 130), (at, 155));  // sous le tableau des contacts de la bobine
            k.Flag("iec.term.flag_in", at, 155, "0V");
        }
        k.Wire((x, 35), (x + 15, 35), (x + 15, 45));
        return k.Build(ReversingStarter, "Départs moteurs",
            "Deux sens de marche : deux contacteurs dont le second croise deux phases, commande avant/arrière/arrêt avec auto-maintien et verrouillage électrique. Prévoir aussi un verrouillage mécanique." + Note,
            Var("DEPART", "Libellé du départ", "Moteur deux sens"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_KM", "Article des contacteurs", "DEMO-CT-3P-09-24DC"));
    }

    // ----- étoile-triangle : KM1 ligne, KM2 triangle (U1-W2, V1-U2, W1-V2), KM3 étoile, passage par temporisation à l'appel -----
    private static Macro StarDelta()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        k.Sym("iec.prot.breaker_motor3p", 10, 30, k.Comp("-Q?", ""));
        k.Wires3(40, 60);
        var line = k.Comp("-KM?", "{{ART_KM}}");
        var delta = k.Comp("-KM?", "{{ART_KM}}");
        var star = k.Comp("-KM?", "{{ART_KM}}");
        var timer = k.Comp("-KT?", "");
        k.Sym("iec.contact.power3p", 10, 70, line);
        k.Sym("iec.contact.power3p", 50, 70, delta);
        k.Wires3(80, 95);
        var m = k.Comp("-M?", "");
        k.Sym("iec.mach.motor_squirrel_6t", 10, 110, m);
        k.Text(25, 104, "{{PUISSANCE}} kW", 2.5);
        k.Sym("iec.contact.power3p", 90, 110, star);
        for (int i = 0; i < 3; i++)
        {
            double pin = i * 10, d = 40 + i * 10, s = 80 + i * 10, low = 145 - i * 5;
            k.Wire((pin, 45 + i * 5), (d, 45 + i * 5), (d, 60));
            k.Wire((pin, 125), (pin, low), (d, low), (d, 80));
            k.Wire((d, low), (s, low), (s, 120));
        }
        k.Wire((80, 100), (80, 90), (100, 90), (100, 100));
        k.Wire((90, 90), (90, 100));

        const double x = 125;
        k.Flag("iec.term.flag_in", x, 0, "24V");
        k.Wire((x, 0), (x, 10));
        k.Sym("iec.ctrl.pb_nc", x, 20, k.Comp("-S?", "DEMO-BP-O-ROUGE"));
        k.Wire((x, 30), (x, 45));
        k.Sym("iec.ctrl.pb_no", x, 55, k.Comp("-S?", "DEMO-BP-F-VERT"));
        k.Sym("iec.contact.no", x + 15, 55, line);
        k.Wire((x, 35), (x + 15, 35), (x + 15, 45));
        k.Wire((x + 15, 65), (x + 15, 70), (x, 70));
        k.Wire((x, 65), (x, 130));
        k.Wire((x, 75), (x + 90, 75), (x + 90, 80));
        k.Wire((x + 30, 75), (x + 30, 130));
        k.Wire((x + 60, 75), (x + 60, 80));
        k.Sym("iec.relay.contact_nc_delay_on", x + 60, 90, timer);
        k.Sym("iec.relay.contact_no_delay_on", x + 90, 90, timer);
        k.Sym("iec.contact.nc", x + 60, 115, delta);
        k.Sym("iec.contact.nc", x + 90, 115, star);
        foreach (var at in new[] { x + 60, x + 90 })
        {
            k.Wire((at, 100), (at, 105));
            k.Wire((at, 125), (at, 130));
        }
        k.Sym("iec.coil.contactor", x, 140, line);
        k.Sym("iec.relay.coil_delay_on", x + 30, 140, timer);
        k.Sym("iec.coil.contactor", x + 60, 140, star);
        k.Sym("iec.coil.contactor", x + 90, 140, delta);
        string[] labels = { "Ligne", "{{TEMPO}}", "Étoile", "Triangle" };
        for (int i = 0; i < 4; i++)
        {
            k.Text(x + i * 30 + 8, 135, labels[i], 2.5);   // au-dessus du repère de la bobine voisine
            k.Wire((x + i * 30, 150), (x + i * 30, 170));  // sous le tableau des contacts de la bobine
            k.Flag("iec.term.flag_in", x + i * 30, 170, "0V");
        }
        return k.Build(StarDeltaStarter, "Départs moteurs",
            "Démarrage étoile-triangle d'un moteur à 6 bornes : contacteurs de ligne, d'étoile et de triangle, passage temporisé, verrouillage électrique entre étoile et triangle. Le moteur doit être prévu pour un couplage triangle sur le réseau." + Note,
            Var("DEPART", "Libellé du départ", "Moteur étoile-triangle"), Var("PUISSANCE", "Puissance (kW)", "7,5"), Var("TEMPO", "Temporisation", "5 s"),
            Var("ART_KM", "Article des contacteurs", "DEMO-CT-3P-09-24DC"));
    }

    // ----- démarreur progressif : Q, KM de ligne, démarreur, X1, câble, M 3~, commande marche/arrêt -----
    private static Macro Soft()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        k.Sym("iec.prot.breaker_motor3p", 10, 30, k.Comp("-Q?", "{{ART_Q}}"));
        k.Wires3(40, 50);
        var km = k.Comp("-KM?", "{{ART_KM}}");
        k.Sym("iec.contact.power3p", 10, 60, km);
        k.Wires3(70, 80);
        k.Sym("iec.mach.soft_starter", 10, 95, k.Comp("-T?", ""));
        k.Wires3(110, 120);
        k.MotorOutput(130, 155, 170);
        k.StartStopCircuit(65, km);
        return k.Build(SoftStarter, "Départs moteurs",
            "Démarrage progressif : disjoncteur moteur, contacteur de ligne, démarreur progressif, bornier, câble 4G, moteur M 3~ et commande marche/arrêt (réglages et commande propre du démarreur non dessinés)." + Note,
            Var("DEPART", "Libellé du départ", "Moteur démarrage progressif"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_KM", "Article du contacteur", "DEMO-CT-3P-09-24DC"));
    }

    // ----- pompe de relevage : le niveau haut démarre, l'auto-maintien tient jusqu'au niveau bas -----
    private static Macro Pump()
    {
        var k = new Sketch();
        k.Text(0, -26, "{{DEPART}}", 3);
        k.Phases();
        k.Sym("iec.prot.breaker_motor3p", 10, 30, k.Comp("-Q?", "{{ART_Q}}"));
        k.Wires3(40, 50);
        var km = k.Comp("-KM?", "{{ART_KM}}");
        k.Sym("iec.contact.power3p", 10, 60, km);
        k.Wires3(70, 80);
        k.MotorOutput(90, 115, 130);
        k.HoldCircuit(65, km, ("iec.sens.level_switch_no", "-B?", ""), ("iec.sens.level_switch_no", "-B?", ""));
        k.Text(75, 21, "Niveau bas", 2.5);
        k.Text(90, 56, "Niveau haut", 2.5);
        return k.Build(PumpStation, "Pompes",
            "Vidange automatique d'une fosse : le contact de niveau haut démarre la pompe, l'auto-maintien la garde en marche jusqu'à l'ouverture du contact de niveau bas (les deux contacts se ferment quand l'eau monte)." + Note,
            Var("DEPART", "Libellé du départ", "Pompe de relevage"), Var("PUISSANCE", "Puissance (kW)", "1,5"), Var("SECTION", "Section du câble (mm²)", "2,5"),
            Var("ART_Q", "Article du disjoncteur moteur", "DEMO-DM-4A"), Var("ART_KM", "Article du contacteur", "DEMO-CT-3P-09-24DC"));
    }

    // ----- éclairage commandé par télérupteur : deux boutons en parallèle, deux points lumineux -----
    private static Macro Lighting()
    {
        var k = new Sketch();
        k.Flag("iec.term.flag_in", 0, -10, "L1");
        k.Flag("iec.term.flag_in", 10, 0, "N");
        k.Wire((0, -10), (0, 20));
        k.Wire((10, 0), (10, 20));
        k.Sym("iec.prot.breaker1pn", 5, 30, k.Comp("-Q?", ""));
        k.Text(22, 20, "{{CIRCUIT}}", 3);
        k.Wire((0, 40), (0, 55), (75, 55), (75, 60));
        k.Wire((10, 40), (10, 125), (95, 125), (95, 110));
        var relay = k.Comp("-K?", "");
        foreach (double x in new[] { 35.0, 55.0 })
        {
            k.Wire((x, 55), (x, 60));
            k.Sym("iec.ctrl.pb_no", x, 70, k.Comp("-S?", ""));
        }
        k.Wire((55, 80), (55, 85), (35, 85));
        k.Wire((35, 80), (35, 90));
        k.Sym("iec.relay.coil_impulse", 35, 100, relay);
        k.Wire((35, 110), (35, 125));
        k.Sym("iec.relay.contact_no_impulse", 75, 70, relay);
        k.Wire((75, 80), (75, 90));
        k.Wire((75, 85), (95, 85), (95, 90));
        foreach (double x in new[] { 75.0, 95.0 }) k.Sym("iec.signal.lamp", x, 100, k.Comp("-E?", ""));
        k.Wire((75, 110), (75, 125));
        return k.Build(ImpulseLighting, "Éclairage",
            "Éclairage 230 V commandé de deux endroits : chaque appui sur un bouton fait basculer le télérupteur. Conducteur de protection non dessiné." + Note,
            Var("CIRCUIT", "Nom du circuit", "Éclairage couloir"));
    }

    // ----- arrêt d'urgence à deux canaux sur relais de sécurité, deux contacteurs en sortie -----
    private static Macro Safety()
    {
        var k = new Sketch();
        k.Flag("iec.term.flag_in", 30, 0, "24V");
        k.Wire((30, 0), (30, 60));
        k.Sym("iec.safe.estop_2nc", 75, 25, k.Comp("-S?", ""));
        k.Sym("iec.safe.safety_relay_module", 40, 70, k.Comp("-K?", ""));
        k.Wire((35, 60), (35, 5), (70, 5), (70, 15));
        k.Wire((70, 35), (70, 45), (40, 45), (40, 60));
        k.Wire((45, 60), (45, 50), (95, 50), (95, 10), (80, 10), (80, 15));
        k.Wire((80, 35), (80, 55), (50, 55), (50, 60));
        k.Wire((30, 80), (30, 140));
        k.Flag("iec.term.flag_in", 30, 140, "0V");
        k.Flag("iec.term.flag_in", 10, 80, "24V");
        k.Wire((10, 80), (10, 90), (45, 90), (45, 80));
        k.Wire((35, 80), (35, 90));
        k.Wire((40, 80), (40, 95), (75, 95), (75, 105));
        k.Wire((50, 80), (50, 85), (105, 85), (105, 105));
        foreach (double x in new[] { 75.0, 105.0 })
        {
            k.Sym("iec.coil.contactor", x, 115, k.Comp("-KM?", "{{ART_KM}}"));
            k.Wire((x, 125), (x, 140));
            k.Flag("iec.term.flag_in", x, 140, "0V");
        }
        return k.Build(SafetyRelay, "Sécurité",
            "Arrêt d'urgence à deux contacts NF surveillés par un relais de sécurité, qui coupe deux contacteurs redondants. Réarmement et boucle de retour des contacteurs à ajouter selon la notice du relais ; ne remplace pas une étude de sécurité." + Note,
            Var("ART_KM", "Article des contacteurs", "DEMO-CT-3P-09-24DC"));
    }

    private static MacroVariable Var(string name, string label, string value) => new(name, label, value);

    /// <summary>Esquisse d'une macro : entités du fragment et objets logiques, folio fictif (remplacé à l'insertion).</summary>
    private sealed partial class Sketch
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
        public void StartStopCircuit(double x, Component km) =>
            HoldCircuit(x, km, ("iec.ctrl.pb_nc", "-S?", "DEMO-BP-O-ROUGE"), ("iec.ctrl.pb_no", "-S?", "DEMO-BP-F-VERT"));

        /// <summary>Même circuit avec d'autres contacts d'arrêt et de marche (symbole, repère, article) : détecteurs de niveau d'une pompe.</summary>
        public void HoldCircuit(double x, Component km, (string Key, string Tag, string Article) stop, (string Key, string Tag, string Article) start)
        {
            Flag("iec.term.flag_in", x, 0, "24V");
            Wire((x, 0), (x, 10));
            Sym(stop.Key, x, 20, Comp(stop.Tag, stop.Article));
            Wire((x, 30), (x, 45));
            Sym(start.Key, x, 55, Comp(start.Tag, start.Article));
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
