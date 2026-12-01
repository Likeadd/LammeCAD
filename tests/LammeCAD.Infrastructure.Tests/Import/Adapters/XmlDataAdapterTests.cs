using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import.Adapters;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Import.Adapters;

/// <summary>Mesures de mémoire et de temps : hors exécution parallèle.</summary>
[CollectionDefinition("xml-limits", DisableParallelization = true)]
public sealed class XmlLimitsCollection { }

/// <summary>Spec 18 § 8 : XML d'échange non fiable, aller-retour, refus intégral, bornes de temps et de mémoire.</summary>
[Collection("xml-limits")]
public class XmlDataAdapterTests
{
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d!.FullName;
    }

    private static readonly Guid Seed = new("0a0b0c0d-0102-0304-0506-070809101112");
    private const string Ns = "xmlns=\"urn:lammecad:exchange:1\"";
    private const string Info = "<info name=\"P\"/>";

    private static SymbolDefinition Symbol(string key, SymbolRole role, params (string Id, double X, double Y)[] pins) => new()
    {
        Key = key, Role = role, ConnectionPoints = pins.Select(p => new ConnectionPoint { Id = p.Id, Position = new Point2(p.X, p.Y) }).ToValueList(),
        InternalLinks = role == SymbolRole.Terminal ? ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }) : default,
    };

    private static InMemorySymbolCatalog Catalog() => new(new[]
    {
        Symbol("t", SymbolRole.Terminal, ("1", 0, -5), ("2", 0, 5)), Symbol("k", SymbolRole.Coil, ("A1", 0, -5), ("A2", 0, 5)), Symbol("pe", SymbolRole.Earth, ("1", 0, 0)),
        Symbol("out", SymbolRole.OffPageOut, ("1", 0, 0)), Symbol("in", SymbolRole.OffPageIn, ("1", 0, 0)),
    });

    private static string Xml(string body, string info = Info, string version = "1") => $"<lammecad-exchange {Ns} version=\"{version}\">{info}{body}</lammecad-exchange>";

    private static Result<ExchangePlan, ConversionReport> Plan(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return XmlDataAdapter.Plan(ms, Catalog(), Seed, "x.xml", CancellationToken.None);
    }

    private static Result<ExchangePlan, ConversionReport> Plan(string xml) => Plan(Encoding.UTF8.GetBytes(xml));

    private static ExchangePlan Ok(string xml)
    {
        var r = Plan(xml);
        r.IsOk.Should().BeTrue(r.IsOk ? "" : r.Error!.Items.First(i => i.Outcome == ItemOutcome.Error).Message);
        r.Value!.Report.SourceCount.Should().Be(r.Value.Report.Items.Count);
        return r.Value;
    }

    private const string F = "<folio id=\"f\"/>";

    /// <summary>Un seul fil de 499 000 points en créneaux de <paramref name="step"/> mm dans ±990 000 mm (programme d'essai du relecteur).</summary>
    private static string Crenels(int step, bool connection)
    {
        var sb = new StringBuilder(F);
        if (connection)
            sb.Append("<placement id=\"a\" folio=\"f\" symbol=\"pe\" x=\"-999990\" y=\"-999990\"/><placement id=\"b\" folio=\"f\" symbol=\"pe\" x=\"-999990\" y=\"-999980\"/>")
              .Append("<connection id=\"c\" from=\"a\" fromPin=\"1\" to=\"b\" toPin=\"1\"/>");
        sb.Append("<wire id=\"w\" folio=\"f\">");
        int x = -990_000, y = -990_000, n = 0;
        bool up = true;
        void P() { sb.Append("<point x=\"").Append(x).Append("\" y=\"").Append(y).Append("\"/>"); n++; }
        P();
        while (n < 499_000)
        {
            x += step; P();
            y += up ? step : -step; up = !up; P();
            if (x > 990_000) { y += 700; P(); x = -990_000; P(); up = true; }
        }
        return sb.Append("</wire>").ToString();
    }

    public static IEnumerable<object[]> Hostile()
    {
        string W(string points, string attrs = "") => $"{F}<wire id=\"w\" folio=\"f\" {attrs}>{points}</wire>";
        var cases = new Dictionary<string, string>
        {
            ["XXE fichier"] = "<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]>" + Xml("<component id=\"a\" tag=\"&x;\"/>"),
            ["XXE réseau"] = "<!DOCTYPE a SYSTEM \"http://127.0.0.1:9/x.dtd\">" + Xml(""),
            ["DTD vide"] = "<!DOCTYPE lammecad-exchange>" + Xml(""),
            ["expansion exponentielle"] = "<!DOCTYPE a [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">]>" + Xml("<component id=\"a\" tag=\"&c;\"/>"),
            ["entité inconnue"] = Xml("<component id=\"a\" tag=\"&inconnue;\"/>"),
            ["profondeur 17"] = Xml(string.Concat(Enumerable.Repeat("<x>", 17)) + string.Concat(Enumerable.Repeat("</x>", 17))),
            ["profondeur 1 000 000"] = Xml(string.Concat(Enumerable.Repeat("<x>", 1_000_000))),
            ["trop d'éléments"] = Xml(string.Concat(Enumerable.Repeat("<z/>", 500_001))),
            ["trop de folios"] = Xml(string.Concat(Enumerable.Range(0, 10_001).Select(i => $"<folio id=\"f{i}\"/>"))),
            ["trop d'attributs"] = Xml("<z " + string.Join(' ', Enumerable.Range(0, 65).Select(i => $"a{i}=\"\"")) + "/>"),
            ["balise géante"] = Xml("<z " + string.Join(' ', Enumerable.Range(0, 200_000).Select(i => $"a{i}=\"\"")) + "/>"),
            ["attribut trop long"] = Xml($"<component id=\"a\" tag=\"{new string('x', 4097)}\"/>"),
            ["attribut inconnu trop long"] = Xml($"<z><y a=\"{new string('x', 4097)}\"/></z>"),
            ["texte trop long"] = Xml($"<z>{new string('x', 4097)}</z>"),
            ["CDATA géant"] = Xml($"<z><![CDATA[{string.Concat(Enumerable.Repeat("<a>", 2_000_000))}]]></z>"),
            ["textes sans fin"] = Xml(string.Concat(Enumerable.Repeat("x<!---->", 100_001))),
            ["version 2"] = Xml("", version: "2"),
            ["version absente"] = $"<lammecad-exchange {Ns}>{Info}</lammecad-exchange>",
            ["racine inconnue"] = $"<projet {Ns} version=\"1\"/>",
            ["espace de noms inconnu"] = "<lammecad-exchange xmlns=\"urn:autre\" version=\"1\"><info/></lammecad-exchange>",
            ["sans espace de noms"] = "<lammecad-exchange version=\"1\"><info/></lammecad-exchange>",
            ["racine multiple"] = Xml("") + Xml(""),
            // revue L7-g B1 : un fil de 499 000 points en créneaux couvre des dizaines de millions de cases d'index (310 mm : relevé du relecteur ; 300 mm : pire cas du moteur)
            ["créneaux de 310 mm"] = Xml(Crenels(310, false)),
            ["créneaux de 300 mm avec calcul de potentiels"] = Xml(Crenels(300, true)),
            ["tronqué"] = Xml(F)[..^10],
            ["vide"] = "",
            ["blancs"] = "   ",
            ["pas du XML"] = "0\r\nSECTION\r\n2\r\nENTITIES",
            ["binaire"] = "SQLite format 3\0\0\0",
            ["info absent"] = Xml(F, info: ""),
            ["info double"] = Xml(Info),
            ["id absent"] = Xml("<folio/>"),
            ["id vide"] = Xml("<folio id=\"\"/>"),
            ["id interdit"] = Xml("<folio id=\"a/b\"/>"),
            ["id trop long"] = Xml($"<folio id=\"{new string('a', 65)}\"/>"),
            ["id double"] = Xml(F + F),
            ["id double entre natures"] = Xml(F + "<component id=\"f\"/>"),
            ["attribut double"] = Xml("<component id=\"a\" id=\"b\"/>"),
            ["attr double"] = Xml("<component id=\"a\"><attr name=\"n\" value=\"\"/><attr name=\"n\" value=\"\"/></component>"),
            ["folio orphelin"] = Xml("<placement id=\"p\" folio=\"non\" symbol=\"t\" x=\"0\" y=\"0\"/>"),
            ["composant orphelin"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"0\" y=\"0\" component=\"non\"/>"),
            ["cycle d'appariement"] = Xml("<strip id=\"s\" kind=\"Connector\" mate=\"s\"/>"),
            ["cycle de parents"] = Xml("<module id=\"m\" plc=\"n\"/><io id=\"n\" module=\"m\"/>"),
            ["borne de son propre bornier"] = Xml("<terminal id=\"t\" strip=\"t\"/>"),
            ["NaN"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"NaN\" y=\"0\"/>"),
            ["infini"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"1e999\" y=\"0\"/>"),
            ["hors borne"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"1000001\" y=\"0\"/>"),
            ["nombre illisible"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"1,5\" y=\"0\"/>"),
            ["entier débordant"] = Xml("<folio id=\"f\" number=\"99999999999\"/>"),
            ["énumération inconnue"] = Xml("<folio id=\"f\" kind=\"Autre\"/>"),
            ["énumération numérique"] = Xml("<folio id=\"f\" kind=\"1\"/>"),
            ["rotation 45"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"0\" y=\"0\" rotation=\"45\"/>"),
            ["booléen illisible"] = Xml(F + "<placement id=\"p\" folio=\"f\" symbol=\"t\" x=\"0\" y=\"0\" mirror=\"oui\"/>"),
            ["fil à un point"] = Xml(W("<point x=\"0\" y=\"0\"/>")),
            ["fil oblique"] = Xml(W("<point x=\"0\" y=\"0\"/><point x=\"5\" y=\"5\"/>")),
            ["couleur de fil"] = Xml(W("<point x=\"0\" y=\"0\"/><point x=\"5\" y=\"0\"/>", "color=\"ROUGE\"")),
            ["folio de taille nulle"] = Xml("<folio id=\"f\" width=\"0\"/>"),
            ["propriété de folio trop longue"] = Xml($"<folio id=\"f\"><attr name=\"{new string('n', 65)}\" value=\"\"/></folio>"),
            ["âmes négatives"] = Xml("<cable id=\"c\" coreCount=\"-1\"/>"),
            ["gabarit d'adresse"] = Xml("<plc id=\"p\" di=\"{Z}\"/>"),
            ["bloc de voies nul"] = Xml("<plc id=\"p\"/><module id=\"m\" plc=\"p\"><block type=\"DI\" count=\"0\"/></module>"),
            ["symboles empilés"] = Xml(F + string.Concat(Enumerable.Range(0, 150_000).Select(i => $"<placement id=\"p{i}\" folio=\"f\" symbol=\"t\" x=\"0\" y=\"0\"/>")) + "<connection id=\"c\" from=\"p0\" fromPin=\"1\" to=\"p1\" toPin=\"1\"/>"),
            ["encodage déclaré"] = "<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>" + Xml(F),
            ["XML 1.1"] = "<?xml version=\"1.1\"?>" + Xml(F),
            ["caractère interdit"] = Xml("<component id=\"a\" tag=\"&#1;\"/>"),
            ["préfixe non déclaré"] = Xml("<q:z/>"),
        };
        foreach (var (name, xml) in cases) yield return new object[] { name, Encoding.UTF8.GetBytes(xml) };
        yield return new object[] { "UTF-16 avec BOM", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(Xml(F))).ToArray() };
        yield return new object[] { "UTF-16 sans BOM", Encoding.Unicode.GetBytes(Xml(F)) };
        yield return new object[] { "UTF-16 BE", Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(Xml(F))).ToArray() };
        yield return new object[] { "UTF-8 invalide", Encoding.Latin1.GetBytes(Xml("<component id=\"a\" tag=\"é\"/>")) };
        yield return new object[] { "UTF-32", Encoding.UTF32.GetBytes(Xml(F)) };
    }

    [Fact]
    public void At_least_thirty_hostile_files_are_covered() => Hostile().Count().Should().BeGreaterOrEqualTo(30);

    [Fact]
    public void Hostile_files_are_refused_as_a_whole_without_any_exception_in_bounded_time_and_memory()
    {
        foreach (var c in Hostile())
        {
            var name = (string)c[0];
            var bytes = (byte[])c[1];
            GC.Collect();
            long before = GC.GetTotalMemory(true), peak = before;
            using var sampler = new Timer(_ => { var m = GC.GetTotalMemory(false); if (m > peak) peak = m; }, null, 0, 20);
            var sw = Stopwatch.StartNew();
            var r = Plan(bytes);
            sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), name);
            (peak - before).Should().BeLessThan(300L * 1024 * 1024, name);
            r.IsOk.Should().BeFalse(name);
            r.Error!.HasErrors.Should().BeTrue(name);
            r.Error.SourceCount.Should().Be(r.Error.Items.Count, name);
        }
    }

    [Fact]
    public void Largest_admissible_contents_stay_within_the_time_and_memory_bounds()
    {
        // 499 000 points d'un seul fil (cas le plus coûteux en nœuds), puis 490 000 noms d'éléments distincts inconnus
        var sb = new StringBuilder("<wire id=\"w\" folio=\"f\">");
        for (int i = 0; i < 499_000; i++) sb.Append("<point x=\"").Append(i).Append("\" y=\"0\"/>");
        var wire = Xml(F + sb.Append("</wire>"));
        sb.Clear();
        for (int i = 0; i < 490_000; i++) sb.Append("<nom-inconnu-tres-long-").Append(i).Append("/>");
        var names = Xml(sb.ToString());
        // densité proche du plafond de travail (9 fils par case de 10 mm) avec calcul de potentiels, puis densité maximale partout (refusée)
        sb.Clear();
        sb.Append(F).Append("<placement id=\"a\" folio=\"f\" symbol=\"pe\" x=\"-100\" y=\"0\"/><placement id=\"b\" folio=\"f\" symbol=\"pe\" x=\"-100\" y=\"50\"/><connection id=\"c\" from=\"a\" fromPin=\"1\" to=\"b\" toPin=\"1\"/>");
        for (int i = 0; i < 160_000; i++)
        {
            int x = 5 + (i / 9 * 10);
            sb.Append("<wire id=\"w").Append(i).Append("\" folio=\"f\"><point x=\"").Append(x).Append("\" y=\"1\"/><point x=\"").Append(x).Append("\" y=\"2\"/></wire>");
        }
        var dense = Xml(sb.ToString());
        sb.Clear();
        sb.Append(F);
        for (int i = 0; i < 160_000; i++) sb.Append($"<wire id=\"w{i}\" folio=\"f\"><point x=\"{5 + (i / 200 * 10)}\" y=\"1\"/><point x=\"{5 + (i / 200 * 10)}\" y=\"2\"/></wire>");
        var tooDense = Stopwatch.StartNew();
        Plan(Xml(sb.ToString())).IsOk.Should().BeFalse();
        tooDense.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        foreach (var xml in new[] { wire, names, dense })
        {
            var bytes = Encoding.UTF8.GetBytes(xml);
            GC.Collect();
            long before = GC.GetTotalMemory(true), peak = before;
            using var sampler = new Timer(_ => { var m = GC.GetTotalMemory(false); if (m > peak) peak = m; }, null, 0, 20);
            var sw = Stopwatch.StartNew();
            Plan(bytes).IsOk.Should().BeTrue();
            sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
            (peak - before).Should().BeLessThan(300L * 1024 * 1024);
        }
    }

#if DEBUG
    [Fact(Skip = "Mesure de mémoire définie en Release, hors charge : dotnet test -c Release --filter Category=Perf.")]
#else
    [Fact]
#endif
    [Trait("Category", "Perf")]
    public void Several_dense_folios_with_a_connection_stay_within_the_memory_bound()
    {
        // revue L7-g, écart mesuré : 3 grands folios denses et une connexion → ≈ 490 Mio au pic (déchets du moteur entre folios)
        var sb = new StringBuilder();
        for (int f = 0; f < 3; f++)
        {
            sb.Append("<folio id=\"f").Append(f).Append("\"/>");
            sb.Append($"<placement id=\"a{f}\" folio=\"f{f}\" symbol=\"pe\" x=\"-100\" y=\"0\"/><placement id=\"b{f}\" folio=\"f{f}\" symbol=\"pe\" x=\"-100\" y=\"50\"/>");
            sb.Append($"<connection id=\"c{f}\" from=\"a{f}\" fromPin=\"1\" to=\"b{f}\" toPin=\"1\"/>");
            for (int i = 0; i < 34_000; i++)
            {
                // fils de 300 mm (≈ 33 cases d'index chacun) : ≈ 1,1 M cases par folio, densité faible
                int x = (i / 3000) * 400, y = 5 + (i % 3000) * 10;
                sb.Append($"<wire id=\"w{f}_{i}\" folio=\"f{f}\"><point x=\"{x}\" y=\"{y}\"/><point x=\"{x + 300}\" y=\"{y}\"/></wire>");
            }
        }
        var bytes = Encoding.UTF8.GetBytes(Xml(sb.ToString()));
        sb.Clear();
        // départ propre : tas des grands objets compacté (les tests précédents de la collection en laissent de gros fragments)
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        long before = GC.GetTotalMemory(true), peak = before;
        using (var sampler = new Timer(_ => { var m = GC.GetTotalMemory(false); if (m > peak) peak = m; }, null, 0, 20))
        {
            var r = Plan(bytes);
            r.IsOk.Should().BeTrue(r.IsOk ? "" : r.Error!.Items.First(i => i.Outcome == ItemOutcome.Error).Message);
        }
        // avant réutilisation des index du moteur entre folios : ≈ 390 Mio ; après : ≈ 250 Mio
        ((peak - before) / 1048576.0).Should().BeLessThan(300, "pic de mémoire gérée (Mio)");
    }

    [Fact]
    public void A_large_realistic_project_and_long_separate_wires_on_one_row_are_accepted_within_the_bounds()
    {
        // 2 500 folios : 10 barres de 400 mm, 40 descentes et 40 symboles par folio (≈ 478 000 éléments, mesure du relecteur)
        var sb = new StringBuilder();
        for (int f = 0; f < 2500; f++)
        {
            sb.Append("<folio id=\"f").Append(f).Append("\"/>");
            for (int q = 0; q < 10; q++) sb.Append($"<wire id=\"r{f}_{q}\" folio=\"f{f}\"><point x=\"10\" y=\"{10 + q * 5}\"/><point x=\"410\" y=\"{10 + q * 5}\"/></wire>");
            for (int d = 0; d < 40; d++)
            {
                int x = 20 + d * 10, y0 = 10 + (d % 10) * 5;
                sb.Append($"<wire id=\"d{f}_{d}\" folio=\"f{f}\"><point x=\"{x}\" y=\"{y0}\"/><point x=\"{x}\" y=\"150\"/></wire>");
                sb.Append($"<placement id=\"p{f}_{d}\" folio=\"f{f}\" symbol=\"pe\" x=\"{x}\" y=\"150\"/>");
            }
        }
        var real = Xml(sb.ToString());
        sb.Clear().Append(F);
        for (int i = 0; i < 201; i++) sb.Append($"<wire id=\"w{i}\" folio=\"f\"><point x=\"{i * 1000}\" y=\"5\"/><point x=\"{i * 1000 + 400}\" y=\"5\"/></wire>");
        var row = Xml(sb.ToString());
        foreach (var xml in new[] { real, row })
        {
            var bytes = Encoding.UTF8.GetBytes(xml);
            GC.Collect();
            long before = GC.GetTotalMemory(true), peak = before;
            using var sampler = new Timer(_ => { var m = GC.GetTotalMemory(false); if (m > peak) peak = m; }, null, 0, 20);
            var sw = Stopwatch.StartNew();
            var r = Plan(bytes);
            r.IsOk.Should().BeTrue(r.IsOk ? "" : r.Error!.Items.First(i => i.Outcome == ItemOutcome.Error).Message);
            sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
            (peak - before).Should().BeLessThan(300L * 1024 * 1024);
        }
    }

    /// <summary>Flux qui annule le jeton une fois <paramref name="after"/> octets lus : annulation déterministe pendant la lecture.</summary>
    private sealed class CancellingStream(byte[] bytes, CancellationTokenSource cts, long after) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) { Check(); return base.Read(buffer, offset, count); }
        public override int Read(Span<byte> buffer) { Check(); return base.Read(buffer); }
        private void Check() { if (Position >= after) cts.Cancel(); }
    }

    [Fact]
    public void A_cancellation_during_the_reading_stops_it()
    {
        var bytes = Encoding.UTF8.GetBytes(Xml(F + string.Concat(Enumerable.Range(0, 50_000).Select(i => $"<component id=\"k{i}\"/>"))));
        using var cts = new CancellationTokenSource();
        using var s = new CancellingStream(bytes, cts, bytes.Length / 4);
        FluentActions.Invoking(() => XmlDataAdapter.Plan(s, Catalog(), Seed, "x.xml", cts.Token)).Should().Throw<OperationCanceledException>();
        s.Position.Should().BeLessThan(bytes.Length, "la lecture s'arrête avant la fin");
    }

    [Fact]
    public void A_file_over_fifty_mebibytes_is_refused_before_parsing()
    {
        using var ms = new MemoryStream();
        ms.SetLength(XmlDataAdapter.MaxFileBytes + 1L);
        XmlDataAdapter.Plan(ms, Catalog(), Seed, "x", default).IsOk.Should().BeFalse();
        ms.Position.Should().Be(0, "rien n'est lu");
    }

    [Fact]
    public void Ten_thousand_mutations_never_throw_an_unexpected_exception()
    {
        var (seed, _) = XmlExchangeWriter.Encode(Fixture().Entities.ToList(), Catalog());
        var rnd = new Random(20261125);
        var sw = Stopwatch.StartNew();
        int accepted = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var b = (byte[])seed.Clone();
            for (int k = rnd.Next(1, 6); k > 0; k--)
                switch (rnd.Next(4))
                {
                    case 0: b[rnd.Next(b.Length)] = (byte)rnd.Next(256); break;
                    case 1: b[rnd.Next(b.Length)] ^= (byte)(1 << rnd.Next(8)); break;
                    case 2:
                        int from = rnd.Next(b.Length), len = Math.Min(rnd.Next(1, 40), b.Length - from), to = rnd.Next(b.Length - len + 1);
                        Array.Copy(b, from, b, to, len);
                        break;
                    default: b = b[..Math.Max(1, rnd.Next(b.Length))]; break;
                }
            var r = Plan(b);   // toute exception échoue le test
            var report = r.IsOk ? r.Value!.Report : r.Error!;
            report.SourceCount.Should().Be(report.Items.Count);
            if (r.IsOk) { accepted++; ProjectDocument.ValidateWhole(r.Value!.Entities); } else report.HasErrors.Should().BeTrue();
        }
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(100));
        accepted.Should().BeGreaterThan(0, "les mutations ne sont pas toutes rejetées à l'en-tête");
    }

    [Fact]
    public void Unknown_nodes_are_counted_and_skipped_potentials_are_ignored()
    {
        var plan = Ok(Xml(F + "<z a=\"1\"><y><folio id=\"caché\"/></y></z><q:z xmlns:q=\"urn:q\"/><component id=\"c\" couleur=\"x\"><autre/></component>texte<potential id=\"p\" name=\"24V\"/>"));
        plan.Report.Count(ItemOutcome.Unrecognized).Should().Be(5, "2 éléments, 1 attribut, 1 enfant, 1 texte");
        plan.Report.Items.Single(i => i.Kind == "potential").Outcome.Should().Be(ItemOutcome.Converted);
        plan.Entities.OfType<Folio>().Should().ContainSingle();
        plan.Report.HasLosses.Should().BeTrue();
        plan.Report.AdapterId.Should().Be("xml");
    }

    [Fact]
    public void Unknown_symbol_and_unknown_pin_follow_the_specification()
    {
        var plan = Ok(Xml(F + "<component id=\"k\" tag=\"K1\"/><placement id=\"a\" folio=\"f\" symbol=\"absent\" x=\"0\" y=\"0\" component=\"k\"/><placement id=\"b\" folio=\"f\" symbol=\"t\" x=\"50\" y=\"0\"/>"
            + "<connection id=\"c1\" from=\"a\" fromPin=\"1\" to=\"b\" toPin=\"1\"/><connection id=\"c2\" from=\"b\" fromPin=\"9\" to=\"b\" toPin=\"1\"/>"));
        plan.Entities.OfType<Component>().Should().ContainSingle();
        plan.Entities.OfType<SymbolInstance>().Should().ContainSingle();
        plan.Report.Lost.Select(l => l.SourceId).Should().Equal("c1", "c2");
    }

    // ---------- aller-retour ----------

    private static EntityId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));

    private static ProjectDocument Fixture()
    {
        var doc = new ProjectDocument();
        SymbolInstance S(int id, int folio, string key, double x, double y, EntityId? c = null, string? label = null) => new()
        {
            Id = Id(id), FolioId = Id(folio), SymbolKey = key, Position = new Point2(x, y), ComponentId = c, Rotation = id % 2 == 0 ? Rotation90.R0 : Rotation90.R180, Mirror = id % 3 == 0, ZOrder = id,
            Tag = "T" + id, Attributes = label == null ? ValueMap.Empty.With("p", "é & <\"> \n fin") : ValueMap.Empty.With("label", label),
        };
        Wire W(int id, int folio, params Point2[] pts) => new() { Id = Id(id), FolioId = Id(folio), Points = pts.ToValueList(), WireType = "H07V-K", Number = "12", NumberLocked = true, Color = "BU", Layer = "Puissance" };
        doc.Load(new Entity[]
        {
            new ProjectInfo { Id = Id(1), Name = "Aller-retour & co", Client = "C", Job = "J", Settings = ValueMap.Empty.With("a", "b") },
            new Folio { Id = Id(2), Number = 1, Name = "F1", Title = "Un", Kind = FolioKind.Plc, GridSpacing = 2.5, Properties = ValueMap.Empty.With("var.X", "1") },
            new Folio { Id = Id(3), Number = 2, Name = "F2", Width = 297, Height = 210 },
            new Component { Id = Id(10), Tag = "-K1", FunctionCode = "K", ArticleRef = "ART", Attributes = ValueMap.Empty.With("x", "y") },
            S(20, 2, "t", 50, 100), S(22, 2, "k", 50, 200, Id(10)), S(24, 2, "out", 100, 50, label: "L1"), S(26, 3, "in", 100, 50, label: "L1"), S(28, 3, "pe", 10, 10), S(21, 3, "k", 10.123456789, 20),
            W(30, 2, new Point2(50, 105), new Point2(50, 195)), W(31, 2, new Point2(50, 95), new Point2(50, 50), new Point2(100, 50)), W(32, 3, new Point2(10, 10), new Point2(10, 15)),
            new TerminalStrip { Id = Id(40), Tag = "X1", Location = "+A", Description = "d", FirstNumber = "01", Attributes = ValueMap.Empty.With("k", "v") },
            new TerminalStrip { Id = Id(41), Tag = "J1", Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male, MateId = Id(42) },
            new TerminalStrip { Id = Id(42), Tag = "J2", Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Female, MateId = Id(41) },
            new Terminal { Id = Id(50), StripId = Id(40), Number = "1", NumberLocked = true, Order = 3, Kind = TerminalKind.Fuse, Reserved = true, ArticleRef = "B", Levels = ValueList.Of(
                new TerminalLevel { Name = "a", Bridge = "b", Jumper = "j", Symbol = new SymbolLink(Id(20), "1") }, new TerminalLevel { Symbol = new SymbolLink(Id(20)) }) },
            new Cable { Id = Id(60), Tag = "W1", Reference = "R", Type = "H07RN-F", CoreCount = 5, CrossSection = 2.5, HasProtectiveCore = true, Length = 12.5, From = Id(40), To = Id(10) },
            new CableCore { Id = Id(61), CableId = Id(60), Index = 2, Color = "BK", Marking = "m", CrossSection = 1.5, Wire = Id(30), From = new SymbolLink(Id(20), "2"), To = new SymbolLink(Id(22), "A1") },
            new PlcDevice { Id = Id(70), Tag = "A1", Family = "f", Manufacturer = "m", Addressing = PlcAddressFormat.Simple, InputStart = 4, OutputStart = 8 },
            new IoModule { Id = Id(71), PlcId = Id(70), Rack = 1, Slot = 2, Tag = "M", TemplateKey = "tk", Designation = "de", Blocks = ValueList.Of(new IoBlock(IoType.DI, 8), new IoBlock(IoType.AO, 2)), InputStart = 16 },
            new IoPoint { Id = Id(72), ModuleId = Id(71), Type = IoType.AO, Channel = 1, Address = "QW8", AddressLocked = true, Signal = "s", Comment = "c", Symbol = new SymbolLink(Id(22), "A2") },
        });
        return doc;
    }

    /// <summary>Entité sans identifiants : ceux-ci sont remplacés par un rang stable (nature, contenu hors identifiants).</summary>
    private static List<string> Canonical(IEnumerable<Entity> entities, Func<EntityId, string> name) =>
        entities.Select(e => System.Text.RegularExpressions.Regex.Replace(DomainJson.Serialize(e), "\"([0-9a-f]{32})\"", m => "\"" + name(EntityId.Parse(m.Groups[1].Value)) + "\"")).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Round_trip_keeps_the_entities_of_the_scope_and_the_potential_networks()
    {
        var doc = Fixture();
        var (bytes, result) = XmlExchangeWriter.Encode(doc.Entities.ToList(), Catalog());
        result.Notes.Should().BeEmpty();
        var r = Plan(bytes);
        r.IsOk.Should().BeTrue();
        var back = r.Value!;
        back.Report.Items.Should().OnlyContain(i => i.Outcome == ItemOutcome.Imported);
        back.Report.Lost.Count.Should().Be(0);

        // l'identifiant source du fichier (N du GUID d'origine) relie chaque entité importée à l'originale : même ordre par nature dans le fichier
        var map = new Dictionary<EntityId, string>();
        foreach (var t in doc.Entities.GroupBy(e => e.GetType()))
            foreach (var (o, n) in t.OrderBy(e => e.Id.Value).Zip(back.Entities.Where(e => e.GetType() == t.Key)))
            {
                map[o.Id] = o.Id.ToString();
                map[n.Id] = o.Id.ToString();
            }
        Canonical(back.Entities, i => map[i]).Should().Equal(Canonical(doc.Entities, i => map[i]));

        List<string> Networks(IEnumerable<Entity> es) => new PotentialEngine(Catalog()).Compute(es.OfType<FolioEntity>()).Potentials
            .Select(p => string.Join(",", p.Members.Select(m => map[m.Entity] + ":" + m.Pin).Order(StringComparer.Ordinal)) + "|" + string.Join(",", p.Names)).Order(StringComparer.Ordinal).ToList();
        Networks(back.Entities).Should().Equal(Networks(doc.Entities));
    }

    [Fact]
    public void Export_is_deterministic_independent_of_order_and_counts_what_is_out_of_scope()
    {
        var all = Fixture().Entities.ToList();
        var a = XmlExchangeWriter.Encode(all, Catalog()).Bytes;
        all.Reverse();
        XmlExchangeWriter.Encode(all, Catalog()).Bytes.Should().Equal(a);
        all.Add(new TextItem { Id = Id(90), FolioId = Id(2), Text = "note" });
        all.Add(new Wire { Id = Id(91), FolioId = Id(2), Layer = "gen.sld", Points = ValueList.Of(new Point2(0, 0), new Point2(1, 0)) });
        var (b, result) = XmlExchangeWriter.Encode(all, Catalog());
        b.Should().Equal(a);
        result.Notes.Should().HaveCount(2).And.Contain(n => n.StartsWith("TextItem × 1")).And.Contain(n => n.StartsWith("contenu généré × 1"));
    }

    [Fact]
    public void Export_refuses_what_the_import_would_refuse_and_writes_nothing()
    {
        using var dir = new TempDir();
        var path = dir.File("x.xml");
        foreach (var tag in new[] { new string('x', 5000), "a\u0001b" })
        {
            FluentActions.Invoking(() => XmlExchangeWriter.Write(new Entity[] { new Component { Id = Id(1), Tag = tag } }, Catalog(), new AtomicFileWriter(), path, false)).Should().Throw<InvalidDataException>();
            Directory.GetFiles(dir.Path).Should().BeEmpty();
        }
        XmlExchangeWriter.Write(Fixture().Entities.ToList(), Catalog(), new AtomicFileWriter(), path, false).Elements.Should().BeGreaterThan(20);
        Directory.GetFiles(dir.Path).Should().ContainSingle();
        FluentActions.Invoking(() => XmlExchangeWriter.Write(Fixture().Entities.ToList(), Catalog(), new AtomicFileWriter(), path, false)).Should().Throw<IOException>();
    }

    [Fact]
    public void Export_with_an_absent_weak_target_is_counted_not_invented()
    {
        var (bytes, result) = XmlExchangeWriter.Encode(new Entity[]
        {
            new TerminalStrip { Id = Id(1), Tag = "X1" },
            new Terminal { Id = Id(2), StripId = Id(1), Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(Id(99), "1") }) },
        }, Catalog());
        result.Notes.Should().ContainSingle().Which.Should().Contain("× 1");
        Plan(bytes).Value!.Entities.OfType<Terminal>().Single().Levels[0].Symbol.Should().BeNull();
    }

    [Fact]
    public void Export_reports_what_its_own_read_back_loses()
    {
        // symbole dont la bibliothèque n'est pas chargée : la relecture le marque manquant, ses connexions sont perdues
        var all = Fixture().Entities.ToList();
        var folio = all.OfType<Folio>().First().Id;
        all.Add(new SymbolInstance { Id = Id(95), FolioId = folio, SymbolKey = "bibliotheque.absente", Position = new Point2(500, 500) });
        var (_, result) = XmlExchangeWriter.Encode(all, Catalog());
        result.HasLosses.Should().BeTrue();
        result.Notes.Should().Contain(n => n.Contains("manquant"));
        XmlExchangeWriter.Encode(Fixture().Entities.ToList(), Catalog()).Result.HasLosses.Should().BeFalse();
    }

    [Fact]
    public void The_exported_file_is_valid_against_the_documented_schema()
    {
        var xsd = Path.Combine(Root(), "docs", "formats", "lammecad-exchange-1.xsd");
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        settings.Schemas.Add(XmlDataAdapter.NamespaceUri, xsd);
        var errors = new List<string>();
        settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);
        settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
        using var r = XmlReader.Create(new MemoryStream(XmlExchangeWriter.Encode(Fixture().Entities.ToList(), Catalog()).Bytes), settings);
        while (r.Read()) { }
        errors.Should().BeEmpty();
    }
}
