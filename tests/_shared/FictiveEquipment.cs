using System.Globalization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;

namespace LammeCAD.TestSupport;

/// <summary>
/// Matériel ENTIÈREMENT FICTIF (fabricants « DEMO … » et « FICTIF … », références inventées) pour tester la base de départ et un grand catalogue :
/// mêmes familles, critères et volumes qu'un catalogue réel, aucune donnée de fabricant. Écrit une fois par processus à côté des tests.
/// </summary>
public static class FictiveEquipment
{
    public const string Electric = "DEMO ELECTRIC", Modular = "DEMO MODULAIRE", Motor = "DEMO MOTEUR", Compact = "DEMO COMPACT";
    public const string Terminals = "FICTIF BORNES", Din = "FICTIF RAIL", Boxes = "FICTIF COFFRETS";
    /// <summary>Disjoncteurs 1P+N 2 A et 3P 16 A courbe C (base de départ) ; disjoncteur différentiel 1P+N et borne (catalogue).</summary>
    public const string Breaker1PN2AC = "DEMO-DJ-1PN02C", Breaker3P16AC = "DEMO-DJ-3P16C", Rcbo = "FICT-DD-0001", Terminal = "FICT-BO-0001";
    /// <summary>Nomenclature fictive : contacteur, référence sans fabricant, référence sans désignation ; fabricants de 3 et de 2 articles.</summary>
    public const string Power = "FICTIF PUISSANCE", Protection = "FICTIF PROTECTION", Sensors = "FICTIF CAPTEURS", UserSource = "nomenclature fictive";
    public const string Contactor = "FICTIF-KM09BL", NoManufacturer = "FICTIF-DMM-02", NoDesignation = "FICTIF-SD-01";
    public const int UserCount = 41, StartCount = 149, CatalogueCount = 10_319;

    private static readonly Lazy<string> Root = new(Write);

    /// <summary>Base de départ : nomenclature de <see cref="UserCount"/> références + <see cref="StartCount"/> références de fabricants, toutes fictives.</summary>
    public static string StartFolder => Path.Combine(Root.Value, "articles-start");
    /// <summary>Grand catalogue : <see cref="CatalogueCount"/> références fictives.</summary>
    public static string CatalogueFolder => Path.Combine(Root.Value, "articles-catalogue");

    /// <summary>Dossier <c>assets</c> du dépôt.</summary>
    public static string RepoAssets()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException("racine de la solution introuvable") : Path.Combine(d.FullName, "assets");
    }

    private static string Write()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fictive-equipment");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(Path.Combine(root, "articles-start"));
        Directory.CreateDirectory(Path.Combine(root, "articles-catalogue"));
        Save(Path.Combine(root, "articles-start", "nomenclature-fictive.json"), User());
        Save(Path.Combine(root, "articles-start", "fabricants-fictifs.json"), Start());
        foreach (var g in Catalogue().GroupBy(a => a.Manufacturer))
            Save(Path.Combine(root, "articles-catalogue", g.Key.Replace(' ', '-').ToLowerInvariant() + ".json"), g);
        return root;
    }

    private static void Save(string path, IEnumerable<Article> articles) => File.WriteAllText(path, ArticleJson.Write(new ArticleFile { Articles = articles.ToValueList() }));

    private static Article A(string manufacturer, string reference, string family, string designation, params (string K, string V)[] c)
    {
        var url = "https://catalogue.fabricant-fictif.example/" + reference.ToLowerInvariant();
        return new Article
        {
            Reference = reference, Manufacturer = manufacturer, Family = family, Designation = designation, DatasheetUrl = url,
            Characteristics = c.Append((ArticleKeys.Source, "donnée fictive de test : " + url)).Append((ArticleKeys.Status, ArticleKeys.ToValidate))
                .Aggregate(ValueMap.Empty, (m, x) => m.With(x.Item1, x.Item2)),
        };
    }

    /// <summary>Ligne de nomenclature : fabricant, famille ou désignation absents quand le texte d'origine ne les donne pas.</summary>
    private static Article U(string manufacturer, string reference, string family = "", string designation = "", params (string K, string V)[] c) => new()
    {
        Reference = reference, Manufacturer = manufacturer, Family = family, Designation = designation,
        Characteristics = c.Append((ArticleKeys.Source, UserSource)).Append((ArticleKeys.Status, ArticleKeys.ToValidate)).Aggregate(ValueMap.Empty, (m, x) => m.With(x.Item1, x.Item2)),
    };

    private const string Network = "FICTIF RESEAU", Router = "FICTIF ROUTEUR";

    /// <summary>Mêmes familles et mêmes trous (fabricant, désignation) qu'une nomenclature réelle de 41 lignes.</summary>
    private static IEnumerable<Article> User() =>
    [
        U(Protection, "FICTIF-RP-01", "Répartiteur", "REPARTITEUR FICTIF TETRAPOLAIRE 125A", ("In", "125A")),
        U(Protection, "FICTIF-CC-01", "Coupe-circuit", "COUPE-CIRCUIT FICTIF 1P+N 500VAC", ("Pôles", "1P+N"), ("Ue", "500VAC")),
        U(Protection, "FICTIF-CC-02", "Coupe-circuit", "COUPE-CIRCUIT FICTIF 3P 500VAC", ("Pôles", "3P"), ("Ue", "500VAC")),
        U(Network, "FICTIF-RS-01", "Réseau", "COMMUTATEUR RESEAU FICTIF 24V AC/DC", ("Alimentation", "24V AC/DC")),
        U("", "FICTIF-ES-01", "", "Entrée fictive, 16 voies"),
        U(Network, "FICTIF-ES-02", "Automate", "MODULE DE SORTIES FICTIF 24VDC 2A", ("Sortie", "4S 24VDC 2A")),
        U(Network, "FICTIF-AL-01", "Alimentation", "ALIMENTATION FICTIVE TRIPHASEE 24VDC 20A", ("Ue", "320-575VAC"), ("Tension de sortie", "24VDC")),
        U(Network, NoDesignation),
        U(Power, "FICTIF-PC-01", "Prise de courant", "PRISE FICTIVE 16A 2P+T 250V", ("In", "16A"), ("Ue", "250V")),
        .. Row(5, i => U(Power, $"FICTIF-VV-{i + 1:00}", "Variateur", $"VARIATEUR FICTIF {Pick(i, "0.37", "3", "4", "7.5", "11")}kW 380...500VAC TRI", ("Puissance moteur", Pick(i, "0.37", "3", "4", "7.5", "11") + "kW"), ("Ue", "380...500VAC"))),
        U(Power, "FICTIF-AL-02", "Alimentation", "MODULE D'ALIMENTATION FICTIF 24VDC"),
        U(Power, "FICTIF-AP-01", "Automate", "MODULE DE COMMUNICATION FICTIF"),
        U(Power, "FICTIF-AP-02", "Automate", "MODULE PROCESSEUR FICTIF"),
        U("", "FICTIF-AP-03", "Automate", "RACK FICTIF 4 EMPLACEMENTS"),
        U(Sensors, "FICTIF-SC-01", "Sécurité", "RELAIS SECURITE FICTIF 24V", ("Tension", "24V")),
        U(Sensors, "FICTIF-SC-02", "Sécurité", "DETECTEUR SECURITE FICTIF"),
        U(Power, "FICTIF-SC-03", "Sécurité", "MODULE DE SECURITE FICTIF 2NO + 3NO", ("Contacts", "2NO + 3NO")),
        U(Power, "FICTIF-DMM-01", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE FICTIF"),
        U("", NoManufacturer, "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE FICTIF 2,5A", ("In", "2,5A")),
        U(Power, "FICTIF-DMM-03", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE FICTIF 14A", ("In", "14A")),
        U("", "FICTIF-DMM-04", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE FICTIF 32A", ("In", "32A")),
        U(Power, "FICTIF-DMM-05", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE THERMIQUE FICTIF"),
        U(Power, "FICTIF-DMM-06", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE THERMIQUE FICTIF"),
        U(Power, "FICTIF-DMM-07", "Disjoncteur moteur", "DISJONCTEUR MOTEUR MAGNETIQUE FICTIF 18.5kW 40A", ("In", "40A"), ("Puissance moteur", "18.5kW")),
        U(Power, "FICTIF-DMA-01", "Accessoire disjoncteur moteur", "ADDITIF FRONTAL FICTIF F+O", ("Contacts", "F+O")),
        U(Power, Contactor, "Contacteur", "CONTACTEUR DE PUISSANCE FICTIF 9A 1F+1O 24V", ("In", "9A"), ("Contacts", "1F+1O"), ("Tension bobine", "24V")),
        U("", "FICTIF-SD-02"),
        U("", "FICTIF-SD-03"),
        U(Power, "FICTIF-CP-01", "Contact de porte", "CONTACT DE PORTE FICTIF NO+NF 10A 500V", ("Contacts", "NO+NF"), ("In", "10A"), ("Ue", "500V")),
        U(Router, "FICTIF-RS-02", "Réseau", "ROUTEUR FICTIF 10-30VDC", ("Alimentation", "10-30VDC")),
        U(Power, "FICTIF-RB-01", "Relais", "RELAIS BORNE FICTIF 24VCC", ("Tension bobine", "24VCC")),
        U(Power, "FICTIF-IS-01", "Interrupteur-sectionneur", "INTERRUPTEUR-SECTIONNEUR FICTIF 3P 690V 125A", ("Pôles", "3P"), ("In", "125 A"), ("Ue", "690 V")),
        U(Power, "FICTIF-IS-02", "Interrupteur-sectionneur", "POLE NEUTRE FICTIF 80 A", ("In", "80 A")),
        U(Power, "FICTIF-IS-03", "Interrupteur-sectionneur", "BARRETTE DE TERRE FICTIVE 80 A", ("In", "80 A")),
        U(Power, "FICTIF-OV-01", "Option variateur", "CARTE OPTION FICTIVE"),
        U(Power, "FICTIF-AU-01", "Arrêt d'urgence", "ARRET D'URGENCE FICTIF ROUGE 1O+1F", ("Contacts", "1O+1F"), ("Couleur", "ROUGE")),
        U(Power, "FICTIF-VO-01", "Voyant", "VOYANT FICTIF BLANC 24V IP66", ("IP", "IP66"), ("Couleur", "BLANC"), ("Tension", "24V")),
    ];

    private static T Pick<T>(int i, params T[] values) => values[i % values.Length];

    // ---------- base de départ ----------

    private static readonly string[] Ranges =
        ["0,1..0,16A", "0,16..0,25A", "0,25..0,4A", "0,4..0,63A", "0,63..1A", "1..1,6A", "1,6..2,5A", "2,5..4A", "4..6,3A", "6..10A", "9..14A", "13..18A", "17..23A", "20..25A"];

    private static Article Breaker(string poles, int amps) =>
        A(Electric, $"DEMO-DJ-{poles.Replace("+", "", StringComparison.Ordinal)}{amps:00}C", "Disjoncteur modulaire", $"Gamme fictive - disjoncteur - {poles} - {amps}A - courbe C",
            ("Pôles", poles), ("Calibre", amps + " A"), ("Courbe", "C"), ("Pouvoir de coupure", poles == "1P+N" ? "4500A/6kA" : "6000A/50kA"), ("Gamme", "Fictive"));

    private static IEnumerable<Article> Start() => new[]
    {
        Row(14, i => A(Electric, $"DEMO-DM-{i + 1:00}", "Disjoncteur moteur", $"Gamme fictive - disj. moteur - {Ranges[i]} - 3P 3d", ("Plage de réglage", Ranges[i]), ("Pôles", "3P"))),
        Row(10, i => A(Electric, $"DEMO-CT-{i + 1:00}", "Contacteur", $"Gamme fictive - contacteur - 3P - bobine {Pick(i, "230Vca", "24Vcc")}",
            ("Pôles", "3P"), ("Tension bobine", Pick(i, "230Vca", "24Vcc")), ("Courant AC-3", Pick(i / 2, "9A", "12A", "18A", "25A", "32A")), ("Tension AC-3", "440V"))),
        Row(2, i => A(Electric, $"DEMO-CA-{i + 1:00}", "Bloc de contacts auxiliaires", "Bloc contacts auxiliaires frontaux fictif", ("Contacts auxiliaires", Pick(i, "1F+1O", "2F+2O")))),
        Row(9, i => A(Electric, $"DEMO-RT-{i + 1:00}", "Relais thermique", $"Relais de protection thermique fictif - {Ranges[i + 4]}", ("Plage de réglage", Ranges[i + 4]), ("Classe", "10A"))),
        Row(7, i => Breaker("1P+N", Pick(i, 2, 4, 6, 10, 16, 20, 32))),
        [Breaker("1P", 2), Breaker("1P", 10), Breaker("3P", 16), Breaker("3P", 32)],
        Row(2, i => A(Electric, $"DEMO-BP-{i + 1:00}", "Bouton poussoir", "Bouton poussoir à impulsion fictif", ("Couleur", Pick(i, "vert", "rouge")), ("Contacts", Pick(i, "1F", "1O")))),
        [A(Electric, "DEMO-AU-01", "Arrêt d'urgence", "Bouton arrêt urgence fictif", ("Couleur", "rouge"), ("Contacts", "1O"), ("Déverrouillage", "tourner"))],
        Row(6, i => A(Electric, $"DEMO-VO-{i + 1:00}", "Voyant", "Voyant lumineux DEL fictif", ("Couleur", Pick(i, "vert", "rouge", "jaune")), ("Tension", Pick(i / 3, "24 V AC/DC", "230 V AC")))),
        Row(2, i => A(Electric, $"DEMO-SE-{i + 1:00}", "Sélecteur", "Bouton tournant manette fictif", ("Positions", Pick(i, "2", "3")), ("Contacts", Pick(i, "1F", "2F")))),
        Row(10, i => A(Electric, $"DEMO-VAR{i + 1:00}X", "Variateur", "Gamme fictive - variateur - 380/500V tri",
            ("Puissance moteur", Pick(i, "0,37", "0,75", "1,5", "2,2", "4", "5,5", "7,5", "11", "15", "22") + " kW"), ("Tension", "380/500V tri"))),
        Row(7, i => A(Electric, $"DEMO-AP-{i + 1:00}", "Automate", "Contrôleur programmable fictif", ("E/S TOR", Pick(i, "16", "24", "40")), ("Alimentation", "24 V DC"), ("Ethernet", "oui"))),

        Row(6, i => A(Modular, $"DEMO-MD-{i + 1:00}", "Disjoncteur modulaire", $"Disjoncteur phase neutre fictif {Pick(i, 2, 10, 16, 20, 25, 32)}A courbe C",
            ("Pôles", "1P+N"), ("Calibre", $"{Pick(i, 2, 10, 16, 20, 25, 32)} A"), ("Courbe", "C"), ("Pouvoir de coupure", "4500 A/6 kA"))),
        Row(5, i => A(Modular, $"DEMO-ID-{i + 1:00}", "Interrupteur différentiel", "Interrupteur différentiel fictif",
            ("Pôles", Pick(i, "2P", "4P")), ("Calibre", Pick(i, "25 A", "40 A", "63 A")), ("Sensibilité", Pick(i, "30 mA", "300 mA")), ("Type", Pick(i, "AC", "A", "F")))),

        Row(26, i => A(Motor, $"DEMO-MM-{i + 1:00}", "Disjoncteur moteur", "CIRCUIT-BREAKER fictif",
            ("Plage de réglage", Pick(i, Ranges)), ("Déclencheur magnétique", "13 In"), ("Taille", Pick(i, "S00", "S0")), ("Classe", "10"))),
        Row(9, i => A(Motor, $"DEMO-MC-{i + 1:00}", "Contacteur", "CONTACTOR fictif", ("Courant AC-3", Pick(i, "7 A", "9 A", "12 A")), ("Puissance AC-3 400 V", Pick(i, "3 kW", "4 kW", "5,5 kW")),
            ("Pôles", "3P"), ("Tension bobine", Pick(i, "AC 230 V", "DC 24 V")), ("Contacts auxiliaires", "1 NO"))),
        Row(17, i => A(Motor, $"DEMO-MB-{i + 1:00}", "Disjoncteur modulaire", "CIRCUIT BREAKER fictif 6KA",
            ("Pôles", Pick(i, "1P", "2P", "3P")), ("Courbe", Pick(i, "B", "C")), ("Calibre", Pick(i, "6 A", "10 A", "16 A", "20 A", "25 A")), ("Pouvoir de coupure", "6 kA"))),
        // caractéristiques lues dans la désignation seule
        Row(12, i => A(Compact, $"DEMO-CB-{i + 1:00}", "Disjoncteur modulaire", $"Disjoncteur fictif {Pick(i, "1P", "3P", "4P")} {Pick(i, 6, 10, 16, 20)} A courbe C")),
    }.SelectMany(x => x);

    private static IEnumerable<Article> Row(int n, Func<int, Article> make) => Enumerable.Range(0, n).Select(make);

    // ---------- grand catalogue ----------

    /// <summary><paramref name="n"/> articles d'une famille ; <paramref name="c"/> donne les caractéristiques du rang i.</summary>
    private static IEnumerable<Article> Many(string manufacturer, string code, string family, int n, Func<int, string> designation, Func<int, (string, string)[]>? c = null) =>
        Row(n, i => A(manufacturer, $"FICT-{code}-{i + 1:0000}", family, designation(i), c?.Invoke(i) ?? []));

    private static (string, string)[] Wiring(int i) =>
    [
        ("Conducteurs", Pick(i, "2", "3", "4")), ("Section max", Pick(i / 3, "1,5 mm²", "2,5 mm²", "4 mm²", "6 mm²", "10 mm²")), ("Section min", "0,25 mm²"),
        ("Couleur", Pick(i, "Gris", "Bleu", "Vert-jaune", "Orange", "Rouge")), ("Raccordement", Pick(i, "Ressort", "Vis")),
    ];

    private static (string, string)[] Box(int i) =>
    [
        ("Matériau", Pick(i, "ABS", "PC", "acier")), ("Gamme", Pick(i, "Fictive A", "Fictive B")), ("IP", Pick(i, "IP65", "IP66", "IP67")), ("IK", "IK08"), ("Couvercle", Pick(i, "opaque", "transparent")),
        ("Largeur", $"{100 + 50 * (i % 12)} mm"), ("Hauteur", $"{100 + 50 * (i / 12 % 12)} mm"), ("Profondeur", $"{60 + 30 * (i % 6)} mm"),
    ];

    private static IEnumerable<Article> Catalogue()
    {
        (string, string) ip = ("IP", "IP20");
        return new[]
        {
            Many(Terminals, "AB", "Accessoire de borne", 1483, _ => "Plaque d'extrémité fictive", i => [("Couleur", Pick(i, "gris", "orange", "bleu"))]),
            Many(Terminals, "BO", "Borne", 3535, i => $"Borne de passage fictive pour {Pick(i, 2, 3, 4)} conducteurs", i => [.. Wiring(i), ("Type", Pick(i, "passage", "terre", "sectionnable")), ("Étages", Pick(i / 7, "1", "2", "3"))]),
            Many(Terminals, "CN", "Connecteur", 898, _ => "Connecteur fictif", i => [.. Wiring(i), ("Nombre de pôles", (i % 24 + 1).ToString(CultureInfo.InvariantCulture)), ("Pas", Pick(i, "3,5 mm", "5 mm", "7,5 mm"))]),
            Many(Terminals, "BF", "Borne à fusible", 208, _ => "Borne à fusible fictive", i => [.. Wiring(i), ("Type", "fusible"), ("Étages", "1")]),
            Many(Terminals, "FF", "Fusible", 50, _ => "Fiche à fusible fictive", i => [("Couleur", Pick(i, "gris", "rouge"))]),
            Many(Terminals, "RE", "Relais", 255, _ => "Module relais fictif", i => [("Tension bobine", Pick(i, "DC 24 V", "AC 230 V", "AC/DC 24 V")), ("Contacts", Pick(i, "1 CO", "2 CO", "1 NO")), ("Calibre", Pick(i, "6 A", "8 A", "16 A"))]),
            Many(Terminals, "RS", "Relais statique et optocoupleur", 71, _ => "Module relais statique fictif", i => [("Tension bobine", Pick(i, "DC 24 V", "DC 5 V")), ("Calibre", Pick(i, "0,1 A", "2 A")), ("Contacts", "1 NO")]),
            Many(Terminals, "AR", "Accessoire de relais", 19, _ => "Embase fictive"),
            Many(Terminals, "AL", "Alimentation", 142, i => $"Alimentation à découpage fictive; Tension de sortie {Pick(i, 24, 12, 48)} V DC; Courant de sortie {Pick(i / 3, 10, 5, 20, 2)} A",
                i => [("Tension de sortie", $"{Pick(i, 24, 12, 48)} V DC"), ("Courant de sortie", $"{Pick(i / 3, 10, 5, 20, 2)} A"), ("Phases", Pick(i, "1", "3")), ("Gamme", Pick(i, "Fictive Éco", "Fictive Pro")), ("Tension d'entrée", Pick(i, "AC 230 V", "AC 400 V"))]),
            Many(Terminals, "DE", "Disjoncteur électronique", 60, _ => "Disjoncteur électronique fictif", i => [("Tension d'entrée", "24 V DC"), ("Canaux", Pick(i, "2", "4", "8")), ("Plage de réglage", Pick(i, "1..6A", "2..10A")), ("Calibre", Pick(i, "6 A", "10 A"))]),
            Many(Terminals, "AS", "Alimentation secourue", 26, _ => "ASC fictive", i => [("Tension de sortie", "24 V DC"), ("Courant de sortie", Pick(i, "10 A", "20 A")), ("Tension d'entrée", "24 V DC")]),
            Many(Terminals, "AA", "Accessoire d'alimentation", 34, _ => "Adaptateur de fixation fictif"),
            Many(Terminals, "TT", "Relais temporisé", 7, _ => "Module relais temporisé fictif", _ => [("Tension bobine", "DC 24 V"), ("Calibre", "6 A")]),
            Many(Terminals, "SS", "Relais de sécurité", 5, _ => "Module relais à contacts guidés fictif", _ => [("Tension bobine", "DC 24 V"), ("Contacts", "2 NO + 1 NC"), ("Calibre", "6 A")]),
            Many(Terminals, "DC", "Convertisseur DC/DC", 15, _ => "Convertisseur DC-DC fictif", i => [("Tension d'entrée", "24 V DC"), ("Tension de sortie", Pick(i, "12 V DC", "5 V DC")), ("Courant de sortie", "0,5 A"), ("Gamme", "Fictive Éco")]),
            Many(Terminals, "CB", "Câble", 33, _ => "Câble de raccordement fictif", i => [("Longueur", Pick(i, "1 m", "2 m", "5 m")), ("Nombre de pôles", Pick(i, "3", "5", "12"))]),
            Many(Terminals, "RP", "Répartiteur capteurs/actionneurs", 34, _ => "Répartiteur fictif pour capteurs/actionneurs"),
            Many(Terminals, "PF", "Parafoudre", 7, _ => "Module parafoudre fictif", _ => [("Ue", "24 V DC")]),
            Many(Terminals, "PO", "Porte-fusible", 12, _ => "Porte-fusible fictif", _ => [("Conducteurs", "2"), ("Nombre de pôles", "1"), ("Section max", "6 mm²"), ("Section min", "0,5 mm²")]),

            Many(Din, "AM", "Accessoire modulaire", 100, _ => "Dispositif de réenclenchement fictif", _ => [ip]),
            Many(Din, "DO", "Domotique", 97, _ => "Module domotique fictif", _ => [ip]),
            Many(Din, "CL", "Câble", 17, _ => "Câble de liaison fictif", _ => [ip]),
            Many(Din, "IF", "Interrupteur différentiel", 61, _ => "Interrupteur différentiel fictif",
                i => [("Calibre", Pick(i, "25 A", "40 A", "63 A")), ("Pôles", Pick(i, "2P", "4P")), ("Sensibilité", Pick(i, "30 mA", "300 mA")), ("Type", Pick(i, "AC", "A", "B", "B+", "F")), ("Pouvoir de coupure", "10 kA"), ip]),
            Many(Din, "LO", "Logiciel et documentation", 8, _ => "Étiquette d'avertissement fictive"),
            Many(Din, "CX", "Contact auxiliaire", 14, _ => "Contact auxiliaire fictif", _ => [ip]),
            Many(Din, "CF", "Contrôleur différentiel", 18, _ => "Contrôleur fictif", _ => [ip]),
            Many(Din, "CP", "Capteur", 20, _ => "Capteur fictif", i => [("IP", Pick(i, "IP20", "IP54"))]),
            Many(Din, "HO", "Horloge et crépusculaire", 35, _ => "Interrupteur crépusculaire fictif", i => [("IP", Pick(i, "IP20", "IP54"))]),
            Many(Din, "TL", "Télérupteur", 25, _ => "Télérupteur fictif", i => [("Calibre", Pick(i, "8 A", "16 A")), ("Contacts", Pick(i, "1 NO", "2 NO")), ("Tension bobine", Pick(i, "230 V AC", "24 V DC")), ip]),
            Many(Din, "TM", "Relais temporisé", 12, _ => "Relais temporisé modulaire fictif", _ => [ip]),
            Many(Din, "IS", "Interrupteur-sectionneur", 39, _ => "Interrupteur-sectionneur fictif", i => [("Pôles", Pick(i, "2P", "3P", "4P")), ("Calibre", Pick(i, "63 A", "100 A")), ip]),
            Many(Din, "DJ", "Disjoncteur modulaire", 34, _ => "Disjoncteur modulaire fictif",
                i => [("Courbe", Pick(i, "B", "C", "D")), ("Calibre", Pick(i, "80 A", "100 A", "125 A")), ("Pôles", Pick(i, "1P", "2P", "3P", "4P")), ("Pouvoir de coupure", "10 kA"), ip]),
            Many(Din, "PG", "Peigne de raccordement", 80, _ => "Peigne fictif", _ => [ip]),
            Many(Din, "CO", "Coffret", 3, _ => "Coffret de distribution mobile fictif", _ => [("IP", "IP44")]),
            // rang 0 (Rcbo) : 1P+N, 13 A, 30 mA, courbe C et type B, à ne pas confondre ; aucun calibre de 2 A dans la famille
            Many(Din, "DD", "Disjoncteur différentiel", 223, _ => "Disjoncteur différentiel fictif",
                i => [("Courbe", Pick(i, "C", "B")), ("Calibre", Pick(i, "13 A", "16 A", "20 A", "32 A")), ("Sensibilité", Pick(i, "30 mA", "300 mA", "10 mA")), ("Pôles", Pick(i, "1P+N", "3P+N")), ("Type", Pick(i, "B", "A", "AC")),
                    ("Pouvoir de coupure", "10 kA"), ip]),
            Many(Din, "PC", "Prise de courant", 2, _ => "Prise de courant modulaire fictive", _ => [ip]),
            Many(Din, "TR", "Transformateur", 6, _ => "Transformateur de sonnerie fictif", _ => [ip]),
            Many(Din, "SF", "Interrupteur-sectionneur à fusibles", 38, _ => "Interrupteur-sectionneur à fusibles fictif", i => [("Calibre", "63 A"), ("Pôles", Pick(i, "1P", "3P")), ip]),
            Many(Din, "FU", "Fusible", 37, _ => "Jeu de fusibles enfichables fictif", i => [("Calibre", Pick(i, "16 A", "25 A", "35 A"))]),
            Many(Din, "VO", "Voyant", 4, _ => "Voyant modulaire fictif", _ => [ip]),
            Many(Din, "RM", "Relais de mesure et de contrôle", 4, _ => "Relais de délestage fictif", _ => [ip]),
            Many(Din, "CM", "Contacteur modulaire", 46, _ => "Contacteur modulaire fictif", i => [("Tension bobine", Pick(i, "24 V AC", "230 V AC")), ("Calibre", Pick(i, "20 A", "25 A", "40 A")), ("Contacts", Pick(i, "2 NO", "1 NO + 1 NC", "4 NO")), ip]),
            Many(Din, "RI", "Relais", 17, _ => "Relais modulaire fictif", i => [("Contacts", Pick(i, "1 NO", "2 NO")), ("Tension bobine", Pick(i, "8 V", "12 V AC")), ("Calibre", "20 A"), ip]),
            Many(Din, "CT", "Commutateur modulaire", 13, _ => "Interrupteur de commande modulaire fictif", i => [("Contacts", Pick(i, "1 NO", "1 CO")), ip]),

            Many(Boxes, "BX", "Coffret", 1080, _ => "Coffret fictif", Box),
            Many(Boxes, "BA", "Accessoire de coffret", 897, _ => "Joint fictif", i => [("Matériau", Pick(i, "ABS", "PC", "acier")), ("Gamme", Pick(i, "Fictive A", "Fictive B")), ("IP", "IP65"), ("IK", "IK08")]),
            Many(Boxes, "AX", "Armoire", 495, _ => "Armoire fictive", Box),
        }.SelectMany(x => x);
    }
}
