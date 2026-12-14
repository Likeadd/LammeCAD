using System.Buffers.Binary;
using System.Globalization;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Exchange.See;
using LammeCAD.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace LammeCAD.Infrastructure.Import.Adapters;

/// <summary>
/// Projet SEE Electrical Expert de l'utilisateur (<c>.seexpprj</c>, base SQLite) lu en lecture seule sur la copie privée (ADR-0022) : données de conception seulement,
/// jamais le dessin des symboles ni des cartouches. La structure n'est vérifiée que pour <see cref="VerifiedVersion"/> ; une autre version est lue avec un avertissement.
/// </summary>
public sealed class SeeExpertProjectAdapter : IProjectAdapter
{
    public const string Extension = ".seexpprj", VerifiedVersion = "5250000";
    private const int MaxRows = 500_000, MaxText = 4000;

    private static readonly string[] Tables =
    {
        "SEE_PROJECTS", "SEE_SHEET", "SEE_SYMBOL", "SEE_DEF_SYMBOL", "SEE_FAMILY", "SEE_TAG", "SEE_LOCATION", "SEE_REFERENCE", "SEE_TEXT_VALUE", "SEE_TEXT", "SEE_ELECTRICAL_POINT",
        "SEE_POINT_XY", "SEE_SEGMENT", "SEE_EQUIPOTENTIAL", "SEE_OFF_PAGE_REFERENCE", "SEE_TERMINAL_STRIP", "SEE_TERMINAL", "SEE_CABLE", "SEE_WIRE", "SEE_WIRE_LINK", "SEE_WIRE_EXTREMITY",
        "SEE_EQUIPMENT", "SEE_GRAPHICAL_OBJECT", "SEE_REVISION",
    };

    public string Id => SeeProjectConverter.AdapterId;
    public ValueList<string> Extensions => ValueList.Of(Extension);
    public long MaxBytes => 512L * 1024 * 1024;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).Equals(Extension, StringComparison.OrdinalIgnoreCase)
        ? new ProbeResult(ProbeStatus.Supported, SeeProjectConverter.Format, null, "exchange.probe.seexpprj", default) : ProbeResult.Unknown;

    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            var data = Read(source.Path, Path.GetFileNameWithoutExtension(source.FileName), cancel);
            var plan = SeeProjectConverter.Convert(data, options.Symbols, options.Seed, cancel);
            if (!plan.IsOk) return Result<AdapterPreview, ConversionReport>.Fail(plan.Error!);
            var report = plan.Value!.Report;
            if (data.Version != VerifiedVersion)
                report = report.With(Id, report.Format, data.Version, new[] { new ConversionItem(ItemOutcome.Converted, "version", data.Version, $"version {data.Version} du format non vérifiée (vérifiée : {VerifiedVersion}) : contrôlez le résultat") });
            return Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForNewProject(report, plan.Value.Entities));
        }
        catch (Exception ex) when (ex is ProjectCorruptedException or SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, SeeProjectConverter.Format, "", source.FileName,
                ex.Message.Replace(source.Path, source.FileName, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>Lecture seule stricte : <c>immutable=1</c> n'écrit aucun fichier annexe, même pour une base en mode journal WAL.</summary>
    internal static SeeProjectData Read(string path, string fallbackName, CancellationToken cancel)
    {
        using var c = SqliteFile.Connect(new Uri(Path.GetFullPath(path)).AbsoluteUri + "?immutable=1", SqliteOpenMode.ReadOnly);
        SqliteFile.CheckIntegrity(c);
        foreach (var t in Tables)
            if (!SqliteFile.IsTable(c, t)) throw new InvalidDataException($"ce fichier n'est pas un projet {SeeProjectConverter.Format} lisible : table {t} absente");

        // colonnes facultatives (selon la version de SEE) : lues si présentes, valeur neutre sinon ; noms de tables et colonnes constants
        var columns = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        bool Has(string table, string column)
        {
            if (!columns.TryGetValue(table, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (SqliteFile.IsTable(c, table))
                {
                    using var q = c.CreateCommand();
                    q.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
                    using var rr = q.ExecuteReader();
                    while (rr.Read()) set.Add(rr.GetString(0));
                }
                columns[table] = set;
            }
            return set.Contains(column);
        }
        string Col(string table, string alias, string column, string fallback = "NULL") => Has(table, column) ? $"{alias}.{column}" : fallback;

        List<T> Rows<T>(string sql, Func<Row, T> map)
        {
            var list = new List<T>();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            var row = new Row(r);
            while (r.Read())
            {
                if ((list.Count & 1023) == 0) cancel.ThrowIfCancellationRequested();
                if (list.Count >= MaxRows) throw new InvalidDataException($"projet trop volumineux : plus de {MaxRows} lignes dans une table");
                list.Add(map(row));
            }
            return list;
        }

        var projects = Rows("SELECT PROJECT_NAME, VERSION FROM SEE_PROJECTS ORDER BY ID_PROJECT LIMIT 1", r => (Name: r.Text(0), Version: r.Text(1)));
        if (projects.Count == 0) throw new InvalidDataException("le fichier ne contient aucun projet");

        // textes portés par les objets : titre de folio (2), libellé de révision (12), attributs de symbole (16)
        var values = new Dictionary<(long Type, long Object, string Name), string>();
        foreach (var v in Rows("SELECT r.OBJECT_TYPE, r.ID_OBJECT, r.NAME, v.VALUE FROM SEE_REFERENCE r JOIN SEE_TEXT_VALUE v ON v.OBJECT_TYPE=21 AND v.ID_OBJECT=r.ID_REFERENCE "
            + "WHERE r.OBJECT_TYPE IN (2,12,16) ORDER BY r.ID_REFERENCE, v.ID_LANGUAGE, v.ID_TEXT_VALUE", r => (Key: (r.Long(0), r.Long(1), r.Text(2)), Value: r.Text(3))))
            if (v.Value.Length > 0) values.TryAdd(v.Key, v.Value);
        var attributes = values.Where(v => v.Key.Type == 16 && v.Key.Name is "STATION" or "RACK" or "MODULE" or "CODE" or "MANUFACT" or "CHANNEL" or "ADDRESS" or "COMMENT1" or "COMMENT2" or "NOTE")
            .ToLookup(v => v.Key.Object, v => (v.Key.Name, v.Value));
        // cartouche : premier folio (ordre du dossier) qui porte le champ
        var order = Rows("SELECT ID_SHEET FROM SEE_SHEET ORDER BY ORDER_NUMBER, ID_SHEET", r => r.Long(0)).Select((id, i) => (id, i)).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().i);
        var info = values.Where(v => v.Key.Type == 2 && (v.Key.Name is "DATEAFFCREA" || (v.Key.Name.Length == 2 && v.Key.Name.All(char.IsAsciiDigit))))
            .OrderBy(v => order.GetValueOrDefault(v.Key.Object, int.MaxValue)).GroupBy(v => v.Key.Name).Aggregate(ValueMap.Empty, (m, g) => m.With(g.Key, g.First().Value));
        var labels = values.Where(v => v.Key.Type == 12).OrderBy(v => v.Key.Name, StringComparer.Ordinal).GroupBy(v => v.Key.Object).ToDictionary(g => g.Key, g => g.First().Value);

        var revisions = Rows("SELECT ID_REVISION, OBJECT_TYPE, ID_OBJECT, IDX, ORDER_1, PERSON_1, DATE FROM SEE_REVISION ORDER BY ORDER_1, ID_REVISION",
            r => (Id: r.Long(0), Type: r.Long(1), Object: r.Long(2), Index: r.Text(3), Order: r.Int(4), Author: r.Text(5), Date: DateOf(r.Long(6))));
        var last = revisions.Where(r => r.Type == 2).GroupBy(r => r.Object).ToDictionary(g => g.Key, g => g.Last().Index);

        string Sign(string column, string fallback) => Col("SEE_SHEET", "h", column, fallback);
        bool voltages = Has("SEE_EQUIPOTENTIAL", "ID_VOLTAGE") && Has("SEE_VOLTAGE", "NAME");
        bool associations = Has("SEE_SYMBOL", "ID_CABLE_ASSOCIATION") && Has("SEE_CABLE_ASSOCIATION", "TWISTED") && Has("SEE_CABLE_ASSOCIATION", "SHIELDED");
        var sheets = Rows("SELECT h.ID_SHEET, h.TYPE, h.FUNCTIONAL_GROUP, h.NUMBER, h.ORDER_NUMBER, h.STEP, " + Sign("REALISATOR", "''") + ", " + Sign("CREATION_DATE", "0") + ", "
            + Sign("VERIFICATOR", "''") + ", " + Sign("VERIFICATION_DATE", "0") + ", " + Sign("ORIGINATOR", "''") + ", " + Sign("APPROBATION_DATE", "0") + " FROM SEE_SHEET h ORDER BY h.ID_SHEET", r =>
        {
            var id = r.Long(0);
            double step = r.Real(5);
            return new SeeSheet(id, r.Int(1), r.Text(2), r.Text(3), r.Int(4), step is > 0 and <= 100 ? step : 5, values.GetValueOrDefault((2, id, "$FOLTITRE"), ""), last.GetValueOrDefault(id, ""))
            {
                DrawnBy = r.Text(6), DrawnDate = DateOf(r.Long(7)), CheckedBy = r.Text(8), CheckedDate = DateOf(r.Long(9)), ApprovedBy = r.Text(10), ApprovedDate = DateOf(r.Long(11)),
            };
        });

        const string definition = "LEFT JOIN (SELECT f.NAME AS F, d.NAME AS N, min(d.ID_DEF_SYMBOL) AS I FROM SEE_DEF_SYMBOL d JOIN SEE_FAMILY f ON f.ID_FAMILY=d.ID_FAMILY GROUP BY 1,2) k "
            + "ON k.F=s.FAMILY_NAME AND k.N=s.SYMBOL_NAME LEFT JOIN SEE_DEF_SYMBOL d ON d.ID_DEF_SYMBOL=k.I ";
        var symbols = Rows("SELECT s.ID_SYMBOL, s.ID_SHEET, t.TAG, t.TYPE, s.ID_OFF_PAGE_REFERENCE, s.POS_X1, s.POS_Y1, s.ANGLE, s.SIZE_X, s.SIZE_Y, s.FUNCTION, d.RECT_LEFT, d.RECT_BOTTOM, d.RECT_RIGHT, d.RECT_TOP, l.NAME "
            + "FROM SEE_SYMBOL s LEFT JOIN SEE_TAG t ON t.ID_TAG=s.ID_TAG LEFT JOIN SEE_LOCATION l ON l.ID_LOCATION=s.ID_LOCATION " + definition + "WHERE s.ID_SHEET IS NOT NULL ORDER BY s.ID_SYMBOL", r =>
        {
            var id = r.Long(0);
            var map = attributes[id].Aggregate(ValueMap.Empty, (m, a) => m.With(a.Name, a.Value));
            double Scale(int i) => r.Real(i) is var v && Math.Abs(v) is > 0.001 and <= 1000 ? v : 1;
            return new SeeSymbol(id, r.Long(1), r.Text(2), r.Int(3), r.Id(4), r.Real(5), r.Real(6), r.Int(7), Scale(8), Scale(9), r.Int(10), r.Real(11), r.Real(12), r.Real(13), r.Real(14), r.Text(15), map);
        });

        var segments = Rows("SELECT g.ID_SEGMENT, g.ID_SHEET, a.POS_X, a.POS_Y, b.POS_X, b.POS_Y, g.ID_EQUIPOTENTIAL, g.ID_POINT_XY_1, g.ID_POINT_XY_2 FROM SEE_SEGMENT g "
            + "JOIN SEE_POINT_XY a ON a.ID_POINT_XY=g.ID_POINT_XY_1 JOIN SEE_POINT_XY b ON b.ID_POINT_XY=g.ID_POINT_XY_2 ORDER BY g.ID_SEGMENT",
            r => (Segment: new SeeSegment(r.Long(0), r.Long(1), r.Real(2), r.Real(3), r.Real(4), r.Real(5), r.Id(6)), A: r.Long(7), B: r.Long(8)));
        var netAt = new Dictionary<long, long>();
        foreach (var s in segments)
            if (s.Segment.NetId is { } n) { netAt.TryAdd(s.A, n); netAt.TryAdd(s.B, n); }

        // une broche sans type est un repère de dessin, pas un raccordement
        var pins = Rows("SELECT p.ID_ELECTRICAL_POINT, p.ID_SYMBOL, p.VALUE, x.POS_X, x.POS_Y, p.ID_POINT_XY, p.ID_EQUIPOTENTIAL FROM SEE_ELECTRICAL_POINT p "
            + "JOIN SEE_POINT_XY x ON x.ID_POINT_XY=p.ID_POINT_XY JOIN SEE_SYMBOL s ON s.ID_SYMBOL=p.ID_SYMBOL WHERE s.ID_SHEET IS NOT NULL AND p.TYPE IS NOT NULL ORDER BY p.ID_ELECTRICAL_POINT",
            r => new SeePin(r.Long(0), r.Long(1), r.Text(2), r.Real(3), r.Real(4), netAt.TryGetValue(r.Long(5), out var n) ? n : r.Id(6)));

        // les deux extrémités d'une âme peuvent être sur des bornes : toutes gardées, dans l'ordre
        var ends = Rows("SELECT ID_WIRE, ID_TERMINAL FROM SEE_WIRE_EXTREMITY WHERE ID_TERMINAL IS NOT NULL ORDER BY ID_WIRE_EXTREMITY", r => (Wire: r.Long(0), Terminal: r.Long(1)))
            .GroupBy(x => x.Wire).ToDictionary(g => g.Key, g => g.Select(x => x.Terminal).Distinct().ToList());
        var marks = new Dictionary<long, (long Mark, long? Segment)>();
        foreach (var x in Rows("SELECT l.ID_WIRE, s.ID_SYMBOL, s.ID_SEGMENT FROM SEE_WIRE_LINK l JOIN SEE_SYMBOL s ON s.ID_SYMBOL=l.ID_SYMBOL WHERE l.ID_WIRE IS NOT NULL AND s.ID_SHEET IS NOT NULL ORDER BY l.ID_WIRE_LINK",
            r => (Wire: r.Long(0), Mark: r.Long(1), Segment: r.Id(2)))) marks.TryAdd(x.Wire, (x.Mark, x.Segment));

        return new SeeProjectData(projects[0].Name.Length > 0 ? projects[0].Name : fallbackName, projects[0].Version)
        {
            Info = info,
            Sheets = sheets.ToValueList(),
            Symbols = symbols.ToValueList(),
            Pins = pins.ToValueList(),
            Segments = segments.Select(s => s.Segment).ToValueList(),
            Nets = Rows("SELECT e.ID_EQUIPOTENTIAL, t.LABEL, e.SIGNAL_TYPE, e.GAUGE, " + (voltages ? "u.NAME" : "''") + " FROM SEE_EQUIPOTENTIAL e LEFT JOIN SEE_TAG t ON t.ID_TAG=e.ID_TAG "
                + (voltages ? "LEFT JOIN SEE_VOLTAGE u ON u.ID_VOLTAGE=e.ID_VOLTAGE " : "") + "ORDER BY 1",
                r => new SeeNet(r.Long(0), r.Text(1), r.Int(2), r.Text(3)) { Voltage = r.Text(4) }).ToValueList(),
            References = Rows("SELECT ID_OFF_PAGE_REFERENCE, TAG FROM SEE_OFF_PAGE_REFERENCE ORDER BY 1", r => new SeeReference(r.Long(0), r.Text(1))).ToValueList(),
            Strips = Rows("SELECT p.ID_TERMINAL_STRIP, t.TAG, " + Col("SEE_TERMINAL_STRIP", "p", "STOP_CLASS", "''") + ", " + Col("SEE_TERMINAL_STRIP", "p", "STOP_CODE", "''") + ", "
                + Col("SEE_TERMINAL_STRIP", "p", "STOP_BEGIN", "0") + ", " + Col("SEE_TERMINAL_STRIP", "p", "STOP_END", "0") + " FROM SEE_TERMINAL_STRIP p LEFT JOIN SEE_SYMBOL s ON s.ID_SYMBOL=p.ID_SYMBOL "
                + "LEFT JOIN SEE_TAG t ON t.ID_TAG=s.ID_TAG ORDER BY 1",
                r => new SeeStrip(r.Long(0), r.Text(1)) { StopClass = r.Text(2), StopCode = r.Text(3), Stops = (r.Int(4) != 0 ? 1 : 0) + (r.Int(5) != 0 ? 1 : 0) }).ToValueList(),
            Terminals = Rows("SELECT ID_TERMINAL, ID_TERMINAL_STRIP, NUMBER, TYPE, POSITION, ID_SYMBOL FROM SEE_TERMINAL ORDER BY 1",
                r => new SeeTerminal(r.Long(0), r.Long(1), r.Text(2), r.Int(3), r.Int(4), r.Id(5))).ToValueList(),
            Cables = Rows("SELECT c.ID_CABLE, c.ID_SYMBOL, t.TAG, c.TYPE, c.GAUGE, c.LENGTH, a.NAME, b.NAME, " + (associations ? "k.TWISTED, k.SHIELDED" : "0, 0")
                + " FROM SEE_CABLE c LEFT JOIN SEE_SYMBOL s ON s.ID_SYMBOL=c.ID_SYMBOL "
                + "LEFT JOIN SEE_TAG t ON t.ID_TAG=s.ID_TAG LEFT JOIN SEE_LOCATION a ON a.ID_LOCATION=c.ID_LOCATION_1 LEFT JOIN SEE_LOCATION b ON b.ID_LOCATION=c.ID_LOCATION_2 "
                + (associations ? "LEFT JOIN SEE_CABLE_ASSOCIATION k ON k.ID_CABLE_ASSOCIATION=s.ID_CABLE_ASSOCIATION " : "") + "ORDER BY 1",
                r => new SeeCable(r.Long(0), r.Id(1), r.Text(2), r.Text(3), r.Text(4), r.Real(5), r.Text(6), r.Text(7)) { Twisted = r.Int(8) != 0, Shielded = r.Int(9) != 0 }).ToValueList(),
            Cores = Rows("SELECT w.ID_WIRE, w.ID_CABLE, w.POSITION, w.TAG, w.COLOR_CODE, w.GAUGE, e.SIGNAL_TYPE FROM SEE_WIRE w LEFT JOIN SEE_EQUIPOTENTIAL e ON e.ID_EQUIPOTENTIAL=w.ID_EQUIPOTENTIAL "
                + "WHERE w.ID_CABLE IS NOT NULL ORDER BY 1", r =>
            {
                var id = r.Long(0);
                var mark = marks.TryGetValue(id, out var m) ? m : default((long Mark, long? Segment)?);
                return new SeeCore(id, r.Long(1), r.Int(2), r.Text(3), r.Text(4), r.Text(5), r.Int(6) == 8, mark?.Segment, mark?.Mark, ends.TryGetValue(id, out var t) ? t[0] : (long?)null)
                    { OtherTerminals = t == null ? default : t.Skip(1).ToValueList() };
            }).ToValueList(),
            Articles = Rows("SELECT ID_SYMBOL, CLASS, CODE, QUANTITY FROM SEE_EQUIPMENT WHERE ID_SYMBOL IS NOT NULL ORDER BY ID_EQUIPMENT", r => new SeeArticle(r.Long(0), r.Text(1), r.Text(2), r.Int(3)))
                .Where(a => a.Code.Length > 0 || a.Class.Length > 0).ToValueList(),
            Language = Has("SEE_TEXT_VALUE", "ID_LANGUAGE")
                ? LanguageOf(Rows("SELECT ID_LANGUAGE FROM SEE_TEXT_VALUE WHERE ID_LANGUAGE IS NOT NULL GROUP BY 1 ORDER BY count(*) DESC, 1 LIMIT 1", r => r.Long(0)).FirstOrDefault()) : "",
            Texts = Texts(Rows("SELECT x.ID_TEXT, x.ID_SHEET, v.VALUE, v.POS_X, v.POS_Y, x.FONT_SIZE, x.FONT_ANGLE, " + Col("SEE_TEXT_VALUE", "v", "ID_LANGUAGE", "0") + " FROM SEE_TEXT x JOIN SEE_TEXT_VALUE v "
                + "ON v.OBJECT_TYPE=1 AND v.ID_OBJECT=x.ID_TEXT WHERE x.ID_SHEET IS NOT NULL ORDER BY x.ID_TEXT, v.ID_TEXT_VALUE",
                r => (Text: new SeeText(r.Long(0), r.Long(1), r.Text(2), r.Real(3), r.Real(4), r.Int(5), r.Int(6)), Language: r.Long(7)))),
            Graphics = Rows("SELECT ID_GRAPHICAL_OBJECT, ID_SHEET, TYPE, CASE WHEN length(BINARY_DATA)<=64 THEN BINARY_DATA END FROM SEE_GRAPHICAL_OBJECT WHERE ID_SHEET IS NOT NULL ORDER BY 1",
                r => new SeeGraphic(r.Long(0), r.Long(1), r.Int(2), r.Floats(3))).ToValueList(),
            // images posées sur les folios : taille bornée dans la requête (au-delà, l'image figure dans les pertes), contenu relu par le domaine
            Images = Has("SEE_GRAPHICAL_OBJECT", "BINARY_DATA")
                ? Rows("SELECT ID_GRAPHICAL_OBJECT, ID_SHEET, BINARY_DATA FROM SEE_GRAPHICAL_OBJECT WHERE TYPE=16 AND ID_SHEET IS NOT NULL AND length(BINARY_DATA) <= "
                    + (ImageFormats.MaxBytes + 4096).ToString(CultureInfo.InvariantCulture) + " ORDER BY 1 LIMIT 64",
                    r => SeeImageBlob.Parse(r.Long(0), r.Long(1), r.Blob(2))).OfType<SeeImage>().ToValueList()
                : default,
            Plans = Has("SEE_PLAN", "ID_SHEET") && Has("SEE_PLAN", "SHEET_MAX_Y") && Has("SEE_PLAN", "PLAN_MAX_Y")
                ? Rows("SELECT ID_SHEET, PLAN_MIN_X, PLAN_MIN_Y, PLAN_MAX_X, PLAN_MAX_Y, SHEET_MIN_X, SHEET_MIN_Y, SHEET_MAX_X, SHEET_MAX_Y FROM SEE_PLAN WHERE ID_SHEET IS NOT NULL ORDER BY ID_PLAN LIMIT 1000",
                    r => new SeePlan(r.Long(0), r.Real(1), r.Real(2), r.Real(3), r.Real(4), r.Real(5), r.Real(6), r.Real(7), r.Real(8))).ToValueList()
                : default,
            Rails = Has("SEE_RAIL", "ID_RAIL") ? Rows("SELECT count(*) FROM SEE_RAIL", r => r.Int(0)).FirstOrDefault() : 0,
            Revisions = revisions.Where(r => r.Type == 2).Select(r => new SeeRevision(r.Index, r.Order, r.Date, r.Author, labels.GetValueOrDefault(r.Id, ""))).Distinct().ToValueList(),
        };
    }

    /// <summary>Code de langue des identifiants Windows (LCID) relevés dans SEE ; inconnu : « ».</summary>
    internal static string LanguageOf(long lcid) => (lcid & 0x3FF) switch { 0x0C => "fr", 0x09 => "en", 0x07 => "de", 0x0A => "es", _ => "" };

    /// <summary>
    /// Un texte par identifiant : sa valeur dans la langue principale du projet (la plus fréquente), les autres langues connues en traductions.
    /// </summary>
    internal static ValueList<SeeText> Texts(IReadOnlyList<(SeeText Text, long Language)> rows)
    {
        if (rows.Count == 0) return ValueList<SeeText>.Empty;
        var main = rows.GroupBy(r => r.Language).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        var list = new List<SeeText>();
        foreach (var g in rows.GroupBy(r => r.Text.Id))
        {
            var primary = g.FirstOrDefault(r => r.Language == main);
            if (primary.Text == null) primary = g.First();
            var translations = ValueMap.Empty;
            foreach (var r in g.Where(r => r.Language != primary.Language))
                if (LanguageOf(r.Language) is { Length: > 0 } code && !translations.ContainsKey(code) && r.Text.Value.Trim().Length > 0)
                    translations = translations.With(code, r.Text.Value);
            list.Add(primary.Text with { Translations = translations });
        }
        return list.ToValueList();
    }

    /// <summary>Date codée sur des mois de 31 jours depuis 1700 (relevée dans un projet : 119275 = 19/08/2020) ; vide si hors du calendrier.</summary>
    internal static string DateOf(long v)
    {
        if (v is <= 0 or > 372 * 500) return "";
        int year = 1700 + (int)(v / 372), month = (int)(v % 372 / 31) + 1, day = (int)(v % 31) + 1;
        return year >= 1980 && day <= DateTime.DaysInMonth(year, month) ? new DateTime(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
    }

    /// <summary>Valeurs d'une base non fiable : un type inattendu donne une valeur vide, jamais une exception.</summary>
    private sealed class Row(SqliteDataReader r)
    {
        public long Long(int i) => r.GetValue(i) switch
        {
            long v => v,
            double d when Math.Abs(d) < 1e15 => (long)d,
            string s when long.TryParse(Unquote(s), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) => v,
            _ => 0,
        };
        public long? Id(int i) => r.IsDBNull(i) || Long(i) == 0 ? null : Long(i);
        public int Int(int i) => (int)Math.Clamp(Long(i), -1_000_000_000, 1_000_000_000);
        public double Real(int i) => r.GetValue(i) switch
        {
            double d when double.IsFinite(d) && Math.Abs(d) < 1e6 => d,
            long v when Math.Abs((double)v) < 1e6 => v,
            string s when double.TryParse(Unquote(s), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && Math.Abs(d) < 1e6 => d,
            _ => 0,
        };
        public string Text(int i) => r.GetValue(i) switch
        {
            string s => Unquote(s),
            long v => v.ToString(CultureInfo.InvariantCulture),
            double d when double.IsFinite(d) => d.ToString(CultureInfo.InvariantCulture),
            _ => "",
        };
        public byte[] Blob(int i) => r.GetValue(i) as byte[] ?? Array.Empty<byte>();
        public ValueList<double> Floats(int i)
        {
            if (r.GetValue(i) is not byte[] b || b.Length % 4 != 0) return default;
            return Enumerable.Range(0, b.Length / 4).Select(k => (double)BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(k * 4, 4))).ToValueList();
        }

        private static string Unquote(string s)
        {
            if (s.Length > MaxText) s = s[..MaxText];
            s = s.Trim();
            return (s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1] : s).Trim();
        }
    }
}
