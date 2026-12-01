using System.Globalization;

namespace LammeCAD.Domain.Exchange.Dxf;

/// <summary>
/// Lecteur DXF ASCII borné (spec P15 § 5.3). Entrée NON FIABLE : aucune exception ne sort (refus = <see cref="Result{T,TError}"/> en échec avec le n° de ligne) ;
/// formats binaires refusés par signature avant toute analyse ; toutes les bornes de <see cref="DxfLimits"/> sont vérifiées avant d'allouer ; nombres finis et
/// |v| ≤ 1e9 ; développement des blocs compté en saturation (<see cref="DxfExpansion"/>) ; jamais de troncature silencieuse.
/// Ne lit que ce qui est utilisé : un groupe non utilisé n'est pas interprété.
/// </summary>
public static class DxfReader
{
    public const string BinaryDxfMessage = "DXF binaire non pris en charge : enregistrez le dessin au format DXF ASCII, puis utilisez Importer un dessin DXF.";

    public const string ProprietaryBinaryMessage = "Format de dessin binaire propriétaire non pris en charge : convertissez-le en DXF ASCII avec un outil tiers disposant de la licence adéquate, puis utilisez Importer un dessin DXF.";

    /// <summary>Motif de refus d'après les premiers octets (sentinelle du DXF binaire ; signature <c>AC10</c> du format de dessin binaire propriétaire), ou nul.</summary>
    public static string? DetectRefusedFormat(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("AutoCAD Binary DXF"u8)) return BinaryDxfMessage;
        if (head.StartsWith("AC10"u8)) return ProprietaryBinaryMessage;
        return null;
    }

    public static Result<DxfModel, string> Read(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return Result<DxfModel, string>.Fail("fichier vide");
        if (data.Length > DxfLimits.MaxFileBytes) return Result<DxfModel, string>.Fail($"fichier de plus de {DxfLimits.MaxFileBytes / (1024 * 1024)} Mio : refusé");
        if (DetectRefusedFormat(data) is { } refused) return Result<DxfModel, string>.Fail(refused);
        try
        {
            var model = new Parser(data.ToArray()).Parse();
            return DxfExpansion.Check(model) is { } error ? Result<DxfModel, string>.Fail(error) : Result<DxfModel, string>.Ok(model);
        }
        catch (DxfRefusal r)
        {
            return Result<DxfModel, string>.Fail(r.Message);
        }
    }

    /// <summary>Refus interne (jamais exposé) : message avec n° de ligne.</summary>
    private sealed class DxfRefusal : Exception
    {
        public DxfRefusal(string message) : base(message) { }
    }

    private sealed class Common
    {
        public string Layer = "0", LineType = "";
        public int Color = 256, Weight = -1;
        public uint? True;
        public bool Paper;
        public double Ex, Ey, Ez = 1;

        /// <summary>0 : extrusion (0, 0, 1) ; 1 : (0, 0, -1) ; 2 : autre.</summary>
        public int Extrusion()
        {
            if (Math.Abs(Ex) > 1e-9 || Math.Abs(Ey) > 1e-9 || Math.Abs(Math.Abs(Ez) - 1) > 1e-9) return 2;
            return Ez > 0 ? 0 : 1;
        }
    }

    private sealed class Parser
    {
        private readonly byte[] _d;
        private int _pos, _line, _pairs, _raw, _vs, _vl, _codeLine, _valLine;
        private bool _utf8, _eof;
        private int _code;
        private string _version = "";
        private int? _units;
        private string? _codePage;
        private readonly List<string> _warnings = new();
        private readonly List<DxfLayer> _layers = new();
        private readonly Dictionary<string, DxfBlock> _blocks = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _intern = new(StringComparer.Ordinal);

        public Parser(byte[] d) => _d = d;

        // ---------- pas de lecture ----------

        private DxfRefusal Fail(string message, int line) => new($"ligne {line} : {message}");

        private void ReadLine(out int start, out int length)
        {
            _line++;
            start = _pos;
            int nl = Array.IndexOf(_d, (byte)'\n', _pos);
            int end = nl < 0 ? _d.Length : nl;
            _pos = nl < 0 ? _d.Length : nl + 1;
            if (end > start && _d[end - 1] == (byte)'\r') end--;
            length = end - start;
            if (length > DxfLimits.MaxLine) throw Fail($"ligne de plus de {DxfLimits.MaxLine} caractères", _line);
        }

        /// <summary>Lit la paire suivante (code, valeur) ; fin de données avant un code → <c>Eof</c>.</summary>
        private void Advance()
        {
            if (_pos >= _d.Length) { _eof = true; _code = -1; return; }
            ReadLine(out int s, out int l);
            _codeLine = _line;
            int code = 0, i = s, e = s + l, digits = 0;
            while (i < e && (_d[i] == (byte)' ' || _d[i] == (byte)'\t')) i++;
            for (; i < e && _d[i] >= (byte)'0' && _d[i] <= (byte)'9'; i++)
            {
                code = (code * 10) + (_d[i] - (byte)'0');
                if (++digits > 6) throw Fail("code de groupe invalide", _codeLine);
            }
            while (i < e && (_d[i] == (byte)' ' || _d[i] == (byte)'\t')) i++;
            if (digits == 0 || i != e) throw Fail("code de groupe invalide (entier attendu)", _codeLine);
            if (code > 1071) throw Fail($"code de groupe {code} hors de [0 ; 1071]", _codeLine);
            if (_pos >= _d.Length) throw Fail("valeur manquante après le code de groupe", _codeLine + 1);
            ReadLine(out _vs, out _vl);
            _valLine = _line;
            if (++_pairs > DxfLimits.MaxPairs) throw Fail($"plus de {DxfLimits.MaxPairs} paires code/valeur : fichier refusé", _line);
            _code = code;
        }

        private ReadOnlySpan<byte> Val => new(_d, _vs, _vl);

        private string Str() => DxfStrings.Decode(Val, _utf8);

        private string Word() => Str().Trim().ToUpperInvariant();

        private string Intern(string s)
        {
            if (_intern.TryGetValue(s, out var hit)) return hit;
            if (_intern.Count < 100_000) _intern[s] = s;
            return s;
        }

        private double Num()
        {
            var t = Val;
            while (t.Length > 0 && (t[0] == (byte)' ' || t[0] == (byte)'\t')) t = t[1..];
            while (t.Length > 0 && (t[^1] == (byte)' ' || t[^1] == (byte)'\t')) t = t[..^1];
            if (t.Length == 0 || t.Length > 40) throw Fail("nombre invalide", _valLine);
            Span<char> c = stackalloc char[t.Length];
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] > 0x7E) throw Fail("nombre invalide", _valLine);
                c[i] = (char)t[i];
            }
            if (!double.TryParse(c, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
                throw Fail($"nombre invalide ou non fini « {new string(c)} »", _valLine);
            if (Math.Abs(v) > DxfLimits.MaxCoordinate) throw Fail($"valeur hors limites (|v| > {DxfLimits.MaxCoordinate:0e0}) « {new string(c)} »", _valLine);
            return v;
        }

        private int Int()
        {
            var s = Str().Trim();
            if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)) throw Fail($"entier invalide « {Clip(s)} »", _valLine);
            return v;
        }

        private static string Clip(string s) => s.Length > 30 ? s[..30] + "…" : s;

        private bool Take(Common c)
        {
            switch (_code)
            {
                case 8: c.Layer = Intern(Str()); return true;
                case 62: { int v = Int(); c.Color = v == int.MinValue ? 256 : Math.Abs(v); return true; }
                case 420: c.True = DxfColors.FromTrueColor(unchecked((uint)Int())); return true;
                case 6: c.LineType = Intern(Str().Trim()); return true;
                case 370: c.Weight = Int(); return true;
                case 67: c.Paper = Int() == 1; return true;
                case 210: c.Ex = Num(); return true;
                case 220: c.Ey = Num(); return true;
                case 230: c.Ez = Num(); return true;
                default: return false;
            }
        }

        private void SkipGroups()
        {
            Advance();
            while (!_eof && _code != 0) Advance();
        }

        // ---------- structure ----------

        public DxfModel Parse()
        {
            if (_d.Length >= 3 && _d[0] == 0xEF && _d[1] == 0xBB && _d[2] == 0xBF) { _pos = 3; _utf8 = true; }
            Advance();
            var entities = new List<DxfEntity>();
            var ignored = new Dictionary<string, int>(StringComparer.Ordinal);
            bool any = false;
            while (true)
            {
                if (_eof) break;
                if (_code != 0) throw Fail("« 0 » (début de section ou EOF) attendu", _codeLine);
                var kw = Word();
                if (kw == "EOF") break;
                if (kw != "SECTION") throw Fail($"« SECTION » attendu, « {Clip(kw)} » trouvé", _valLine);
                Advance();
                if (_eof || _code != 2) throw Fail("nom de section attendu (groupe 2)", _eof ? _line : _codeLine);
                var name = Word();
                Advance();
                any = true;
                switch (name)
                {
                    case "HEADER": ReadHeader(); break;
                    case "TABLES": ReadTables(); break;
                    case "BLOCKS": ReadBlocks(); break;
                    case "ENTITIES": ReadEntityList(entities, ignored, null); EndSection(); break;
                    default: SkipSection(); break;
                }
            }
            if (!any) throw new DxfRefusal("aucune section DXF reconnue : fichier refusé");
            return new DxfModel(_version, _units, _layers, _blocks, entities, ignored, _warnings);
        }

        private void EndSection()
        {
            if (_eof) throw Fail("fin de fichier inattendue : section non terminée (ENDSEC manquant)", _line);
            if (_code != 0 || Word() != "ENDSEC") throw Fail("« ENDSEC » attendu", _valLine);
            Advance();
        }

        private void SkipSection()
        {
            while (true)
            {
                if (_eof) throw Fail("fin de fichier inattendue : section non terminée (ENDSEC manquant)", _line);
                if (_code == 0 && Word() == "ENDSEC") { Advance(); return; }
                Advance();
            }
        }

        private void ReadHeader()
        {
            string variable = "";
            while (true)
            {
                if (_eof) throw Fail("fin de fichier inattendue : section HEADER non terminée", _line);
                if (_code == 0)
                {
                    if (Word() == "ENDSEC") { Advance(); break; }
                    Advance();
                    continue;
                }
                if (_code == 9) variable = Word();
                else if (variable == "$ACADVER" && _code == 1) _version = Str().Trim().ToUpperInvariant();
                else if (variable == "$DWGCODEPAGE" && _code == 3) _codePage = Str().Trim();
                else if (variable == "$INSUNITS" && _code == 70) _units = Int();
                Advance();
            }
            if (_version.Length == 6 && _version.StartsWith("AC", StringComparison.Ordinal)
                && int.TryParse(_version.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1021) _utf8 = true;
            if (!_utf8 && _codePage != null && !string.Equals(_codePage, "ANSI_1252", StringComparison.OrdinalIgnoreCase))
                _warnings.Add($"page de code « {DxfStrings.Name(_codePage, 40)} » non prise en charge : textes décodés en Windows-1252");
        }

        private void ReadTables()
        {
            while (true)
            {
                if (_eof) throw Fail("fin de fichier inattendue : section TABLES non terminée", _line);
                if (_code != 0) throw Fail("« 0 » attendu dans la section TABLES", _codeLine);
                var kw = Word();
                if (kw == "ENDSEC") { Advance(); return; }
                if (kw != "LAYER") { SkipGroups(); continue; }
                string name = "0"; int flags = 0, color = 7; uint? tc = null;
                Advance();
                while (!_eof && _code != 0)
                {
                    switch (_code)
                    {
                        case 2: name = Str(); break;
                        case 70: flags = Int(); break;
                        case 62: color = Int(); break;
                        case 420: tc = DxfColors.FromTrueColor(unchecked((uint)Int())); break;
                    }
                    Advance();
                }
                if (_layers.Count >= DxfLimits.MaxLayers) throw Fail($"plus de {DxfLimits.MaxLayers} calques : fichier refusé", _line);
                _layers.Add(new DxfLayer(name, color, tc, flags));
            }
        }

        private void ReadBlocks()
        {
            while (true)
            {
                if (_eof) throw Fail("fin de fichier inattendue : section BLOCKS non terminée", _line);
                if (_code != 0) throw Fail("« 0 » attendu dans la section BLOCKS", _codeLine);
                var kw = Word();
                if (kw == "ENDSEC") { Advance(); return; }
                if (kw != "BLOCK") { SkipGroups(); continue; }
                string name = ""; double bx = 0, by = 0;
                Advance();
                while (!_eof && _code != 0)
                {
                    switch (_code)
                    {
                        case 2: name = Str(); break;
                        case 10: bx = Num(); break;
                        case 20: by = Num(); break;
                    }
                    Advance();
                }
                var list = new List<DxfEntity>();
                var ign = new Dictionary<string, int>(StringComparer.Ordinal);
                ReadEntityList(list, ign, "ENDBLK");
                if (Word() != "ENDBLK") throw Fail("« ENDBLK » attendu : bloc non terminé", _valLine);
                SkipGroups();
                if (++_raw > DxfLimits.MaxRawEntities) throw Fail($"plus de {DxfLimits.MaxRawEntities} entités : fichier refusé", _line);
                if (_blocks.ContainsKey(name)) throw Fail($"bloc « {DxfStrings.Name(name, 40)} » défini deux fois", _line);
                _blocks[name] = new DxfBlock(name, new DxfPoint(bx, by), list, ign);
            }
        }

        // ---------- entités ----------

        private void Ignore(Dictionary<string, int> into, string type)
        {
            if (++_raw > DxfLimits.MaxRawEntities) throw Fail($"plus de {DxfLimits.MaxRawEntities} entités : fichier refusé", _line);
            var key = DxfStrings.Name(type, 32).ToUpperInvariant();
            if (key.Length == 0 || (!into.ContainsKey(key) && into.Count >= DxfLimits.MaxIgnoredKinds)) key = "INCONNU";
            into[key] = into.GetValueOrDefault(key) + 1;
        }

        private void Add(List<DxfEntity> into, DxfEntity e)
        {
            if (++_raw > DxfLimits.MaxRawEntities) throw Fail($"plus de {DxfLimits.MaxRawEntities} entités : fichier refusé", _line);
            into.Add(e);
        }

        /// <summary>Lit des entités jusqu'à ENDSEC (ou <paramref name="stopAt"/>) sans consommer la paire de fin.</summary>
        private void ReadEntityList(List<DxfEntity> into, Dictionary<string, int> ignored, string? stopAt)
        {
            while (true)
            {
                if (_eof) throw Fail("fin de fichier inattendue : section non terminée (ENDSEC manquant)", _line);
                if (_code != 0) throw Fail("« 0 » (type d'entité) attendu", _codeLine);
                var type = Word();
                if (type == "ENDSEC" || type == stopAt) return;
                switch (type)
                {
                    case "LINE": ReadLineEntity(into, ignored); break;
                    case "CIRCLE": ReadCircle(into, ignored); break;
                    case "ARC": ReadArc(into, ignored); break;
                    case "ELLIPSE": ReadEllipse(into, ignored); break;
                    case "LWPOLYLINE": ReadLwPolyline(into, ignored); break;
                    case "POLYLINE": ReadPolyline(into, ignored); break;
                    case "TEXT": ReadText(into, ignored, false, null); break;
                    case "ATTRIB": ReadText(into, ignored, true, null); break;
                    case "MTEXT": ReadMText(into, ignored); break;
                    case "INSERT": ReadInsert(into, ignored); break;
                    case "VERTEX" or "SEQEND" or "ENDBLK" or "BLOCK": SkipGroups(); break;
                    default: Ignore(ignored, type); SkipGroups(); break;
                }
            }
        }

        private void ReadLineEntity(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code) { case 10: x1 = Num(); break; case 20: y1 = Num(); break; case 11: x2 = Num(); break; case 21: y2 = Num(); break; }
                Advance();
            }
            if (c.Paper) { Ignore(ignored, "LINE"); return; }
            Add(into, new DxfLine(new DxfPoint(x1, y1), new DxfPoint(x2, y2)) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight });
        }

        private void ReadCircle(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); double x = 0, y = 0, r = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c)) switch (_code) { case 10: x = Num(); break; case 20: y = Num(); break; case 40: r = Num(); break; }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2) { Ignore(ignored, "CIRCLE"); return; }
            Add(into, new DxfCircle(new DxfPoint(x, y), r) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        private void ReadArc(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); double x = 0, y = 0, r = 0, a1 = 0, a2 = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code) { case 10: x = Num(); break; case 20: y = Num(); break; case 40: r = Num(); break; case 50: a1 = Num(); break; case 51: a2 = Num(); break; }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2) { Ignore(ignored, "ARC"); return; }
            Add(into, new DxfArc(new DxfPoint(x, y), r, a1, a2) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        private void ReadEllipse(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); double x = 0, y = 0, mx = 1, my = 0, ratio = 1, p0 = 0, p1 = 2 * Math.PI;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code)
                    {
                        case 10: x = Num(); break; case 20: y = Num(); break; case 11: mx = Num(); break; case 21: my = Num(); break;
                        case 40: ratio = Num(); break; case 41: p0 = Num(); break; case 42: p1 = Num(); break;
                    }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2) { Ignore(ignored, "ELLIPSE"); return; }
            Add(into, new DxfEllipse(new DxfPoint(x, y), new DxfPoint(mx, my), ratio, p0, p1) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        private void ReadLwPolyline(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); var xs = new List<double>(); var ys = new List<double>(); var bs = new List<double>(); int flags = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code)
                    {
                        case 70: flags = Int(); break;
                        case 10:
                            if (xs.Count >= DxfLimits.MaxVertices) throw Fail($"plus de {DxfLimits.MaxVertices} sommets dans une polyligne : fichier refusé", _codeLine);
                            xs.Add(Num()); ys.Add(0); bs.Add(0);
                            break;
                        case 20: if (ys.Count > 0) ys[^1] = Num(); break;
                        case 42: if (bs.Count > 0) bs[^1] = Num(); break;
                    }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2 || xs.Count < 2) { Ignore(ignored, "LWPOLYLINE"); return; }
            var verts = new DxfVertex[xs.Count];
            for (int i = 0; i < verts.Length; i++) verts[i] = new DxfVertex(new DxfPoint(xs[i], ys[i]), bs[i]);
            Add(into, new DxfPolyline(verts, (flags & 1) != 0) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        private void ReadPolyline(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); int flags = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c) && _code == 70) flags = Int();
                Advance();
            }
            var verts = new List<DxfVertex>();
            while (!_eof && _code == 0)
            {
                var t = Word();
                if (t == "SEQEND") { SkipGroups(); break; }
                if (t != "VERTEX") break;   // polyligne sans SEQEND : l'entité suivante n'est pas consommée
                double x = 0, y = 0, b = 0; int vf = 0;
                Advance();
                while (!_eof && _code != 0)
                {
                    switch (_code) { case 10: x = Num(); break; case 20: y = Num(); break; case 42: b = Num(); break; case 70: vf = Int(); break; }
                    Advance();
                }
                if ((vf & 16) != 0) continue;   // point de contrôle de courbe lissée
                if (verts.Count >= DxfLimits.MaxVertices) throw Fail($"plus de {DxfLimits.MaxVertices} sommets dans une polyligne : fichier refusé", _line);
                verts.Add(new DxfVertex(new DxfPoint(x, y), b));
            }
            int ext = c.Extrusion();
            if ((flags & (8 | 16 | 64)) != 0) { Ignore(ignored, "POLYLINE3D"); return; }
            if (c.Paper || ext == 2 || verts.Count < 2) { Ignore(ignored, "POLYLINE"); return; }
            Add(into, new DxfPolyline(verts, (flags & 1) != 0) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        /// <summary>TEXT, ou ATTRIB (<paramref name="attribs"/> non nul : ajouté à la liste de l'INSERT au lieu du conteneur).</summary>
        private void ReadText(List<DxfEntity> into, Dictionary<string, int> ignored, bool attrib, List<DxfText>? attribs)
        {
            var c = new Common(); double x = 0, y = 0, ax = 0, ay = 0, h = 0, rot = 0; int ha = 0, va = 0, flags = 0; string text = ""; bool hasAlign = false;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code)
                    {
                        case 1: text = DxfStrings.Plain(Str()); break;
                        case 10: x = Num(); break; case 20: y = Num(); break;
                        case 11: ax = Num(); hasAlign = true; break; case 21: ay = Num(); hasAlign = true; break;
                        case 40: h = Num(); break; case 50: rot = Num(); break;
                        case 72: ha = Int(); break;
                        case 73: if (!attrib) va = Int(); break;
                        case 74: if (attrib) va = Int(); break;
                        case 70: if (attrib) flags = Int(); break;
                    }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2 || (attrib && (flags & 1) != 0)) { Ignore(ignored, attrib ? "ATTRIB" : "TEXT"); return; }
            bool aligned = hasAlign && (ha != 0 || va != 0) && ha is not (3 or 5);
            var t = new DxfText(aligned ? new DxfPoint(ax, ay) : new DxfPoint(x, y), text, h, rot, ha, va)
            { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 };
            if (attribs != null) { if (++_raw > DxfLimits.MaxRawEntities) throw Fail($"plus de {DxfLimits.MaxRawEntities} entités : fichier refusé", _line); attribs.Add(t); }
            else Add(into, t);
        }

        private void ReadMText(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); double x = 0, y = 0, h = 0, rot = 0, dx = 0, dy = 0; int att = 1; bool dir = false; var raw = new System.Text.StringBuilder();
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code)
                    {
                        case 1 or 3:
                            raw.Append(Str());
                            if (raw.Length > DxfLimits.MaxText) throw Fail($"MTEXT de plus de {DxfLimits.MaxText} caractères : fichier refusé", _valLine);
                            break;
                        case 10: x = Num(); break; case 20: y = Num(); break;
                        case 11: dx = Num(); dir = true; break; case 21: dy = Num(); dir = true; break;
                        case 40: h = Num(); break; case 50: rot = Num(); break; case 71: att = Int(); break;
                    }
                Advance();
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2) { Ignore(ignored, "MTEXT"); return; }
            if (dir && (dx != 0 || dy != 0)) rot = Math.Atan2(dy, dx) * 180 / Math.PI;
            var paragraphs = DxfStrings.MText(raw.ToString());
            Add(into, new DxfMText(new DxfPoint(x, y), paragraphs, h, rot, att) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }

        private void ReadInsert(List<DxfEntity> into, Dictionary<string, int> ignored)
        {
            var c = new Common(); string block = ""; double x = 0, y = 0, sx = 1, sy = 1, rot = 0, cs = 0, rs = 0; int cols = 1, rows = 1, attrFlag = 0;
            Advance();
            while (!_eof && _code != 0)
            {
                if (!Take(c))
                    switch (_code)
                    {
                        case 2: block = Str(); break;
                        case 10: x = Num(); break; case 20: y = Num(); break;
                        case 41: sx = Num(); break; case 42: sy = Num(); break; case 50: rot = Num(); break;
                        case 66: attrFlag = Int(); break;
                        case 70: cols = Int(); break; case 71: rows = Int(); break;
                        case 44: cs = Num(); break; case 45: rs = Num(); break;
                    }
                Advance();
            }
            var attribs = new List<DxfText>();
            if (attrFlag == 1)
            {
                while (!_eof && _code == 0)
                {
                    var t = Word();
                    if (t == "SEQEND") { SkipGroups(); break; }
                    if (t != "ATTRIB") break;
                    ReadText(into, ignored, true, attribs);
                }
            }
            int ext = c.Extrusion();
            if (c.Paper || ext == 2) { Ignore(ignored, "INSERT"); return; }
            cols = Math.Max(1, cols); rows = Math.Max(1, rows);
            if ((long)cols * rows > DxfLimits.MaxArrayCells) throw Fail($"tableau d'insertion de {(long)cols * rows} cellules (maximum {DxfLimits.MaxArrayCells}) : fichier refusé", _line);
            Add(into, new DxfInsert(block, new DxfPoint(x, y), sx, sy, rot, cols, rows, cs, rs, attribs) { Layer = c.Layer, Color = c.Color, TrueColor = c.True, LineType = c.LineType, Weight = c.Weight, FlipX = ext == 1 });
        }
    }
}
