using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>
/// Options de lecture BMEcat. <see cref="MaxBytes"/> : taille maximale du fichier ; <see cref="MaxArticles"/> : au-delà, la lecture s'arrête (avertissement) ;
/// <see cref="Mapping"/> : table classe ETIM → famille (nulle : aucune famille déduite) ; <see cref="SourceName"/> : nom de fichier (sans chemin) porté par la caractéristique « Source » ;
/// <see cref="ResolveExternal"/> : référence du catalogue pour un identifiant fournisseur absent du fichier (articles associés), nul si inconnu ;
/// <see cref="Currency"/> : devise du catalogue cible (vide : non précisée ; un prix d'une autre devise, PRICE_CURRENCY sinon CATALOG/CURRENCY de l'en-tête, est ignoré, jamais converti) ;
/// <see cref="Today"/> : date de référence des blocs de prix datés (nul : aujourd'hui).
/// </summary>
public sealed record BmecatOptions(long MaxBytes = BmecatReader.DefaultMaxBytes, int MaxArticles = BmecatReader.DefaultMaxArticles, EtimMapping? Mapping = null,
    string SourceName = "", Func<string, string?>? ResolveExternal = null, string Currency = "", DateOnly? Today = null);

/// <summary>Résultat de lecture : articles valides, lignes refusées (<see cref="MergeLine"/> ignorées avec raison), avertissements (champs tronqués, classes sans famille…).</summary>
public sealed record BmecatRead(IReadOnlyList<Article> Articles, IReadOnlyList<MergeLine> Rejected, IReadOnlyList<string> Warnings, string Version, string Supplier, int Products, bool Truncated);

/// <summary>
/// Lecteur BMEcat 1.2 et 2005 (ETIM compris) EN FLUX : <see cref="XmlReader"/> sans DTD ni résolveur, un seul produit à la fois en mémoire (le fichier n'est
/// jamais chargé en entier). Entrée non fiable : taille bornée, aucune entité externe, tout défaut de forme → <see cref="InvalidDataException"/>.
/// Rien n'est inventé : référence = MANUFACTURER_AID/PID sinon SUPPLIER_AID/PID. Prix : ARTICLE_PRICE/PRODUCT_PRICE (type net_customer, net_list, gros_list, nrp dans cet ordre ;
/// palier sans borne inférieure ou ≤ 1) ÷ PRICE_QUANTITY, devise vérifiée, jamais convertie. Poids et dimensions : ARTICLE_LOGISTIC_DETAILS/ARTICLE_DIMENSIONS
/// (WEIGHT, WIDTH, HEIGHT, DEPTH ; mètres et kilogrammes selon la norme BMEcat, attribut <c>unit</c> facultatif : mm, cm, m, in ; g, kg, t, lb), convertis en mm/kg ;
/// dimensions retenues seulement si les trois sont valides (LENGTH jamais attribuée à une autre cote). Valeur absente, illisible ou hors bornes : ignorée avec avertissement.
/// Chaque article porte « Source » et « Statut = À VALIDER » (<see cref="ArticleKeys"/>).
/// </summary>
public static class BmecatReader
{
    public const long DefaultMaxBytes = 512L * 1024 * 1024;
    /// <summary>Taille maximale d'un produit (octets lus pendant sa lecture, tampon du lecteur XML compris) : un produit géant n'est jamais chargé en mémoire.</summary>
    public const long MaxProductBytes = 4L * 1024 * 1024;
    public const int DefaultMaxArticles = 200_000;
    public const string EtimClassKey = "Classe ETIM", EtimSystemKey = "Système de caractéristiques";
    private const int MaxWarnings = 200, MaxFeatures = ArticleValidator.MaxCharacteristics - 6;

    public static BmecatRead Read(string path, BmecatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var o = options ?? new BmecatOptions();
        FileStream fs;
        try
        {
            if (new FileInfo(path).Length > o.MaxBytes) throw new InvalidDataException($"fichier trop volumineux (> {o.MaxBytes} octets)");
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("fichier illisible : " + e.Message, e);
        }
        using (fs) return Read(fs, o with { SourceName = o.SourceName.Length > 0 ? o.SourceName : Path.GetFileName(path) });
    }

    public static BmecatRead Read(Stream stream, BmecatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var o = options ?? new BmecatOptions();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = o.MaxBytes,
            MaxCharactersFromEntities = 0,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = false,
        };
        var st = new State(o);
        try
        {
            var limited = new LimitedStream(stream, o.MaxBytes);
            st.Stream = limited;
            using var r = XmlReader.Create(limited, settings);
            Run(r, st);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException($"XML invalide (ligne {e.LineNumber}) : {e.Message}", e);
        }
        return st.Finish();
    }

    private static void Run(XmlReader r, State st)
    {
        var info = (IXmlLineInfo)r;
        bool root = false;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            var name = r.LocalName;
            if (!root)
            {
                if (name != "BMECAT") throw new InvalidDataException($"ce fichier n'est pas un catalogue BMEcat (racine « {Clip(name, 40)} »)");
                root = true;
                st.Version = r.GetAttribute("version") ?? "";
                if (!(st.Version.StartsWith("1.2", StringComparison.Ordinal) || st.Version.StartsWith("2005", StringComparison.Ordinal)))
                    throw new InvalidDataException($"version BMEcat non prise en charge : « {Clip(st.Version, 20)} » (1.2 et 2005 seulement)");
                continue;
            }
            if (name is "ARTICLE" or "PRODUCT")
            {
                st.InProducts = true;
                if (st.Products >= st.O.MaxArticles) { st.Truncated = true; st.Warn($"lecture arrêtée : plus de {st.O.MaxArticles} produits"); return; }
                int line = info.LineNumber;
                XElement el;
                st.Stream?.OpenWindow(MaxProductBytes);
                try { using (var sub = r.ReadSubtree()) el = XElement.Load(sub, LoadOptions.None); }
                finally { st.Stream?.CloseWindow(); }
                st.Products++;
                st.Add(el, line);
            }
            else if (name == "CURRENCY" && !st.InProducts && st.HeaderCurrency.Length == 0)
            {
                XElement el;
                using (var sub = r.ReadSubtree()) el = XElement.Load(sub, LoadOptions.None);
                st.HeaderCurrency = Clean(el.Value, 8).ToUpperInvariant();
            }
            else if (name == "SUPPLIER_NAME" && !st.InProducts && st.Supplier.Length == 0)
            {
                XElement el;
                using (var sub = r.ReadSubtree()) el = XElement.Load(sub, LoadOptions.None);
                st.Supplier = Clean(el.Value, ArticleValidator.MaxText);
            }
        }
        if (!root) throw new InvalidDataException("fichier vide ou sans élément BMECAT");
    }

    // ------------------------------------------------------------------ état

    private sealed class State(BmecatOptions o)
    {
        public readonly BmecatOptions O = o;
        public LimitedStream? Stream;
        public string Version = "", Supplier = "";
        public bool InProducts, Truncated;
        public int Products;
        private readonly List<Article> _articles = [];
        private readonly List<MergeLine> _rejected = [];
        private readonly List<string> _warnings = [];
        private readonly Dictionary<string, string> _supplierToRef = new(StringComparer.Ordinal);
        private readonly List<(int Index, string From, string To, decimal Qty)> _links = [];
        private readonly Dictionary<string, int> _unmapped = new(StringComparer.Ordinal);
        private int _noClass, _truncated, _noDatasheet, _featureOverflow;

        public void Warn(string w)
        {
            if (_warnings.Count < MaxWarnings) _warnings.Add(w);
            else if (_warnings.Count == MaxWarnings) _warnings.Add("… autres avertissements non détaillés");
        }

        private void Reject(string reference, int line, string why) =>
            _rejected.Add(new MergeLine(reference, MergeOutcome.Ignored, $"ligne {line} : {why}"));

        public void Add(XElement el, int line)
        {
            var supplierId = Clean(Text(el, "SUPPLIER_AID", "SUPPLIER_PID"), ArticleValidator.MaxText);
            var details = Child(el, "ARTICLE_DETAILS") ?? Child(el, "PRODUCT_DETAILS");
            var mfrId = Clean(Text(details, "MANUFACTURER_AID", "MANUFACTURER_PID"), ArticleValidator.MaxReference);
            var reference = mfrId.Length > 0 ? mfrId : supplierId;
            if (reference.Length == 0) { Reject("", line, "référence absente (ni MANUFACTURER_AID/PID ni SUPPLIER_AID/PID)"); return; }
            var shortD = Text(details, "DESCRIPTION_SHORT");
            var longD = Text(details, "DESCRIPTION_LONG");
            var designation = Clean(shortD.Length > 0 ? shortD : longD, ArticleValidator.MaxDesignation, out var cut);
            if (cut) _truncated++;
            var manufacturer = Clean(Text(details, "MANUFACTURER_NAME"), ArticleValidator.MaxText);

            var ch = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [ArticleKeys.Source] = Clean("Import BMEcat : " + O.SourceName, ArticleValidator.MaxCharacteristicValue),
                [ArticleKeys.Status] = ArticleKeys.ToValidate,
            };
            string? etimClass = null;
            int features = 0;
            foreach (var block in el.Elements().Where(e => e.Name.LocalName is "ARTICLE_FEATURES" or "PRODUCT_FEATURES"))
            {
                var system = Clean(Text(block, "REFERENCE_FEATURE_SYSTEM_NAME"), ArticleValidator.MaxCharacteristicValue);
                var group = Text(block, "REFERENCE_FEATURE_GROUP_ID");
                var cls = EtimMapping.ExtractClass(group) ?? EtimMapping.ExtractClass(Text(block, "REFERENCE_FEATURE_GROUP_NAME"));
                if (cls != null && etimClass == null)
                {
                    etimClass = cls;
                    ch[EtimClassKey] = cls;
                    if (system.Length > 0) ch[EtimSystemKey] = system;
                }
                foreach (var f in block.Elements().Where(e => e.Name.LocalName == "FEATURE"))
                {
                    var fname = Clean(Text(f, "FNAME"), ArticleValidator.MaxCharacteristicKey);
                    if (fname.Length == 0) continue;
                    var values = f.Elements().Where(e => e.Name.LocalName == "FVALUE").Select(e => Clean(e.Value, ArticleValidator.MaxCharacteristicValue)).Where(v => v.Length > 0).ToList();
                    if (values.Count == 0) continue;
                    var unit = Clean(Text(f, "FUNIT"), 32);
                    var key = fname is ArticleKeys.Source or ArticleKeys.Status or EtimClassKey or EtimSystemKey or ArticleKeys.Deduced ? "Fichier : " + fname : fname;
                    var text = string.Join(" ; ", values) + (unit.Length > 0 ? " " + unit : "");
                    if (ch.TryGetValue(key, out var prev)) text = prev + " | " + text;
                    else if (features >= MaxFeatures) { _featureOverflow++; continue; }
                    else features++;
                    ch[Truncate(key, ArticleValidator.MaxCharacteristicKey)] = Truncate(text, ArticleValidator.MaxCharacteristicValue);
                }
            }
            string family = "";
            if (etimClass == null) _noClass++;
            else if (O.Mapping?.FamilyOf(etimClass) is { } fam) family = fam;
            else _unmapped[etimClass] = _unmapped.GetValueOrDefault(etimClass) + 1;

            var datasheet = "";
            foreach (var m in el.Descendants().Where(e => e.Name.LocalName == "MIME"))
            {
                var purpose = Text(m, "MIME_PURPOSE");
                var src = Text(m, "MIME_SOURCE").Trim();
                if (!string.Equals(purpose, "data_sheet", StringComparison.OrdinalIgnoreCase) || src.Length == 0) continue;
                if (IsHttpUrl(src)) { datasheet = src; break; }
                _noDatasheet++;
            }

            var index = _articles.Count;
            foreach (var rf in el.Elements().Where(e => e.Name.LocalName is "ARTICLE_REFERENCE" or "PRODUCT_REFERENCE"))
            {
                if (!string.Equals((string?)rf.Attribute("type"), "accessories", StringComparison.OrdinalIgnoreCase)) continue;
                var to = Clean(Text(rf, "ART_ID_TO", "PROD_ID_TO"), ArticleValidator.MaxReference);
                if (to.Length == 0) continue;
                decimal q = 1;
                var qt = Text(rf, "QUANTITY").Trim();
                if (qt.Length > 0 && !(decimal.TryParse(qt, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out q) && q > 0 && q <= ArticleRefText.MaxQuantity)) q = 1;
                _links.Add((index, reference, to, q));
            }

            var unitCode = Text(Child(el, "ARTICLE_ORDER_DETAILS") ?? Child(el, "PRODUCT_ORDER_DETAILS"), "ORDER_UNIT").Trim();
            var price = ReadPrice(el);
            var (weight, size) = ReadLogistics(el);
            var article = new Article
            {
                Price = price,
                Weight = weight,
                Size = size,
                Reference = reference,
                Manufacturer = manufacturer,
                Family = family,
                Designation = designation,
                Supplier = Supplier,
                SupplierReference = supplierId,
                Unit = unitCode.Equals("MTR", StringComparison.OrdinalIgnoreCase) ? ArticleUnit.Meter : ArticleUnit.Piece,
                DatasheetUrl = datasheet,
                Characteristics = new ValueMap(ch),
            };
            if (ArticleValidator.Error(article) is { } err) { Reject(reference, line, err); return; }
            _articles.Add(article);
            if (supplierId.Length > 0) _supplierToRef.TryAdd(supplierId, reference);
        }

        private static readonly string[] PriceTypes = ["net_customer", "net_list", "gros_list", "nrp"];
        private int _priceBad, _priceCurrency, _logisticBad, _sizeIncomplete, _priced;
        private readonly SortedSet<string> _currencies = new(StringComparer.Ordinal);

        private static bool TryNumber(string s, out decimal v) =>
            decimal.TryParse(s.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

        /// <summary>Prix unitaire = PRICE_AMOUNT ÷ PRICE_QUANTITY (quantité de base, défaut 1), 6 décimales ; nul si absent, illisible, hors bornes ou d'une autre devise.</summary>
        private decimal? ReadPrice(XElement el)
        {
            var block = PriceBlock(el);
            if (block == null) return null;
            var prices = block.Elements().Where(e => e.Name.LocalName is "ARTICLE_PRICE" or "PRODUCT_PRICE").ToList();
            XElement? chosen = null;
            foreach (var t in PriceTypes)
            {
                chosen = prices.FirstOrDefault(p => string.Equals((string?)p.Attribute("price_type"), t, StringComparison.OrdinalIgnoreCase) && FirstTier(p));
                if (chosen != null) break;
            }
            if (chosen == null) return null;
            var order = Child(el, "ARTICLE_ORDER_DETAILS") ?? Child(el, "PRODUCT_ORDER_DETAILS");
            // quantité de base (prix valable pour N unités de commande), unités de contenu par unité de commande, facteur de prix : tout défaut = prix ignoré
            decimal baseQty = 1, perOrderUnit = 1, factor = 1;
            var bq = Text(order, "PRICE_QUANTITY").Trim();
            if (bq.Length > 0 && !(TryNumber(bq, out baseQty) && baseQty >= MinBaseQuantity && baseQty <= ArticleRefText.MaxQuantity)) { _priceBad++; return null; }
            var cu = Text(order, "NO_CU_PER_OU").Trim();
            if (cu.Length > 0 && !(TryNumber(cu, out perOrderUnit) && perOrderUnit >= MinBaseQuantity && perOrderUnit <= MaxFactor)) { _priceBad++; return null; }
            var pf = Text(chosen, "PRICE_FACTOR").Trim();
            if (pf.Length > 0 && !(TryNumber(pf, out factor) && factor > 0 && factor <= MaxFactor)) { _priceBad++; return null; }
            if (!TryNumber(Text(chosen, "PRICE_AMOUNT"), out var amount) || amount < 0 || amount > ArticleValidator.MaxPrice) { _priceBad++; return null; }
            var cur = Clean(Text(chosen, "PRICE_CURRENCY"), 8).ToUpperInvariant();
            if (cur.Length == 0) cur = HeaderCurrency;   // PRICE_CURRENCY facultatif : devise par défaut du catalogue (CATALOG/CURRENCY)
            if (O.Currency.Length > 0 && cur.Length > 0 && !string.Equals(cur, O.Currency, StringComparison.OrdinalIgnoreCase)) { _priceCurrency++; return null; }
            if (O.Currency.Length > 0 && cur.Length == 0) _priceNoCurrency++;
            decimal unit;
            try { unit = Math.Round(amount * factor / baseQty / perOrderUnit, 6, MidpointRounding.AwayFromZero); }
            catch (OverflowException) { _priceBad++; return null; }
            if (unit > ArticleValidator.MaxPrice) { _priceBad++; return null; }
            if (cur.Length > 0) _currencies.Add(cur);
            _priced++;
            return unit;
        }

        private const decimal MinBaseQuantity = 0.0001m, MaxFactor = 1_000_000m;
        public string HeaderCurrency = "";
        private int _priceNoCurrency, _priceExpired;

        /// <summary>
        /// Bloc de prix à utiliser : sans date de validité, le premier ; avec dates (DATETIME valid_start_date / valid_end_date), celui valable aujourd'hui
        /// (début le plus récent), sinon un bloc sans date, sinon aucun (prix ignoré avec avertissement).
        /// </summary>
        private XElement? PriceBlock(XElement el)
        {
            var blocks = el.Elements().Where(e => e.Name.LocalName is "ARTICLE_PRICE_DETAILS" or "PRODUCT_PRICE_DETAILS").ToList();
            if (blocks.Count == 0) return null;
            var today = O.Today ?? DateOnly.FromDateTime(DateTime.UtcNow);
            DateOnly? Bound(XElement b, string type, out bool present, out bool bad)
            {
                var dt = b.Elements().FirstOrDefault(e => e.Name.LocalName == "DATETIME" && string.Equals((string?)e.Attribute("type"), type, StringComparison.OrdinalIgnoreCase));
                present = dt != null; bad = false;
                if (dt == null) return null;
                var date = Text(dt, "DATE").Trim();
                if (date.Length >= 10 && DateOnly.TryParseExact(date[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
                bad = true;
                return null;
            }
            if (blocks.Count == 1)
            {
                // un seul bloc sans date : comme avant ; avec date : valable ou ignoré
                var only = blocks[0];
                var s0 = Bound(only, "valid_start_date", out var ps0, out var bs0);
                var e0 = Bound(only, "valid_end_date", out var pe0, out var be0);
                if (!ps0 && !pe0) return only;
                if (!bs0 && !be0 && (s0 == null || s0 <= today) && (e0 == null || e0 >= today)) return only;
                _priceExpired++;
                return null;
            }
            XElement? undated = null, best = null;
            DateOnly bestStart = DateOnly.MinValue;
            foreach (var b in blocks)
            {
                var s = Bound(b, "valid_start_date", out var ps, out var bs);
                var e = Bound(b, "valid_end_date", out var pe, out var be);
                if (!ps && !pe) { undated ??= b; continue; }
                if (bs || be) continue;
                if ((s == null || s <= today) && (e == null || e >= today) && (best == null || (s ?? DateOnly.MinValue) > bestStart)) { best = b; bestStart = s ?? DateOnly.MinValue; }
            }
            var chosen = best ?? undated;
            if (chosen == null) _priceExpired++;
            return chosen;
        }

        private static bool FirstTier(XElement p)
        {
            var lb = Text(p, "LOWER_BOUND").Trim();
            return lb.Length == 0 || (TryNumber(lb, out var v) && v <= 1);
        }

        private static double? ToMm(double v, string unit) => unit.ToUpperInvariant() switch
        {
            "" or "M" or "MTR" => v * 1000,
            "MM" or "MMT" => v,
            "CM" or "CMT" => v * 10,
            "IN" or "INCH" or "INH" => v * 25.4,
            _ => null,
        };

        private static double? ToKg(double v, string unit) => unit.ToUpperInvariant() switch
        {
            "" or "KG" or "KGM" => v,
            "G" or "GRM" => v / 1000,
            "T" or "TNE" => v * 1000,
            "LB" or "LBR" => v * 0.45359237,
            _ => null,
        };

        private (double? Weight, Dimensions? Size) ReadLogistics(XElement el)
        {
            var dims = Child(Child(el, "ARTICLE_LOGISTIC_DETAILS") ?? Child(el, "PRODUCT_LOGISTIC_DETAILS"), "ARTICLE_DIMENSIONS")
                ?? Child(Child(el, "ARTICLE_LOGISTIC_DETAILS") ?? Child(el, "PRODUCT_LOGISTIC_DETAILS"), "PRODUCT_DIMENSIONS");
            if (dims == null) return (null, null);
            double? Read(string name, Func<double, string, double?> conv, double min, double max, out bool present)
            {
                var c = Child(dims, name);
                var txt = c?.Value.Trim() ?? "";
                present = txt.Length > 0;
                if (!present) return null;
                var unit = Clean((string?)c!.Attribute("unit") ?? "", 16);
                if (!(TryNumber(txt, out var d) && conv((double)d, unit) is { } v && double.IsFinite(v) && v >= min && v <= max)) { _logisticBad++; return null; }
                return v;
            }
            var weight = Read("WEIGHT", ToKg, 0, ArticleValidator.MaxWeight, out _);
            var w = Read("WIDTH", ToMm, 0.001, ArticleValidator.MaxDimension, out var pw);
            var h = Read("HEIGHT", ToMm, 0.001, ArticleValidator.MaxDimension, out var ph);
            var d3 = Read("DEPTH", ToMm, 0.001, ArticleValidator.MaxDimension, out var pd);
            Dimensions? size = null;
            if (w != null && h != null && d3 != null) size = new Dimensions(Math.Round(w.Value, 3), Math.Round(h.Value, 3), Math.Round(d3.Value, 3));
            else if (pw || ph || pd) _sizeIncomplete++;
            return (weight is { } kg ? Math.Round(kg, 3) : null, size);
        }

        public BmecatRead Finish()
        {
            if (_priceBad > 0) Warn($"{_priceBad} prix ignoré(s) : montant ou quantité de base illisible ou hors bornes");
            if (_priceExpired > 0) Warn($"{_priceExpired} prix ignoré(s) : aucun bloc de prix valable à la date du jour (dates de validité)");
            if (_priceNoCurrency > 0) Warn($"{_priceNoCurrency} prix sans devise (ni PRICE_CURRENCY ni CATALOG/CURRENCY) importé(s) comme étant en {O.Currency} : à vérifier");
            if (_priceCurrency > 0) Warn($"{_priceCurrency} prix ignoré(s) : devise différente de celle du catalogue ({O.Currency}), aucune conversion");
            if (_priced > 0 && O.Currency.Length == 0)
                Warn($"{_priced} prix lu(s) {(_currencies.Count > 0 ? "en " + string.Join(", ", _currencies) : "sans devise")} (devise du catalogue non précisée : à vérifier)");
            if (_logisticBad > 0) Warn($"{_logisticBad} poids ou dimension(s) ignoré(s) : valeur ou unité illisible, ou hors bornes");
            if (_sizeIncomplete > 0) Warn($"{_sizeIncomplete} article(s) : dimensions incomplètes (largeur, hauteur et profondeur requises), ignorées");
            // associés : identifiant fournisseur → référence de l'article (fichier, sinon catalogue) ; sinon ignoré (jamais de référence devinée)
            var assoc = new Dictionary<int, List<ArticleAccessory>>();
            int dropped = 0;
            foreach (var (index, from, to, qty) in _links)
            {
                var target = _supplierToRef.GetValueOrDefault(to) ?? O.ResolveExternal?.Invoke(to);
                if (target == null || ArticleValidator.Error(new Article { Reference = target }) != null || CatalogText.Key(target) == CatalogText.Key(from)) { dropped++; continue; }
                var list = assoc.TryGetValue(index, out var l) ? l : assoc[index] = [];
                if (list.Count < ArticleValidator.MaxAccessories && !list.Any(x => CatalogText.Key(x.Reference) == CatalogText.Key(target))) list.Add(new ArticleAccessory(target, qty));
            }
            foreach (var (index, list) in assoc) _articles[index] = _articles[index] with { Associated = list.ToValueList() };
            if (dropped > 0) Warn($"{dropped} article(s) associé(s) ignoré(s) : cible absente du fichier et du catalogue");
            if (_truncated > 0) Warn($"{_truncated} désignation(s) tronquée(s) à {ArticleValidator.MaxDesignation} caractères");
            if (_noDatasheet > 0) Warn($"{_noDatasheet} fiche(s) technique(s) ignorée(s) : URL http(s) absolue attendue");
            if (_featureOverflow > 0) Warn($"{_featureOverflow} caractéristique(s) au-delà de {MaxFeatures} par article ignorée(s)");
            if (_noClass > 0) Warn($"{_noClass} article(s) sans classe ETIM : famille non déterminée");
            if (_unmapped.Count > 0)
                Warn($"{_unmapped.Values.Sum()} article(s) dont la classe ETIM n'est pas dans la table de correspondance (famille vide) : "
                    + string.Join(", ", _unmapped.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Take(10).Select(k => $"{k.Key} ({k.Value})")) + (_unmapped.Count > 10 ? ", …" : ""));
            return new BmecatRead(_articles, _rejected, _warnings, Version, Supplier, Products, Truncated);
        }
    }

    // ------------------------------------------------------------------ utilitaires

    private static XElement? Child(XElement? e, string local) => e?.Elements().FirstOrDefault(c => c.Name.LocalName == local);

    private static string Text(XElement? e, params string[] locals)
    {
        if (e == null) return "";
        foreach (var l in locals)
            if (Child(e, l) is { } c && c.Value.Trim().Length > 0) return c.Value;
        return "";
    }

    private static string Clean(string s, int max) => Clean(s, max, out _);

    /// <summary>Texte rogné, contrôles remplacés par une espace, espaces réduits, borné à <paramref name="max"/> (<paramref name="cut"/> si tronqué). Substitut isolé → U+FFFD.</summary>
    private static string Clean(string s, int max, out bool cut)
    {
        cut = false;
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 8));
        bool space = false;
        foreach (var ch in CatalogTextClean(s))
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(ch);
        }
        var t = sb.ToString();
        if (t.Length > max) { cut = true; t = Truncate(t, max); }
        return t;
    }

    private static string CatalogTextClean(string s)
    {
        var c = s.ToCharArray();
        for (int i = 0; i < c.Length; i++)
        {
            if (!char.IsSurrogate(c[i])) continue;
            if (char.IsHighSurrogate(c[i]) && i + 1 < c.Length && char.IsLowSurrogate(c[i + 1])) { i++; continue; }
            c[i] = '�';
        }
        return new string(c);
    }

    private static string Truncate(string s, int max)
    {
        if (s.Length <= max) return s;
        int n = max;
        if (char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n].TrimEnd();
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static bool IsHttpUrl(string s) =>
        s.Length <= ArticleValidator.MaxUrl && !s.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
        && Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.UserInfo.Length == 0;

    /// <summary>Flux borné : lève <see cref="InvalidDataException"/> au-delà de la taille permise (fichier qui grossit pendant la lecture, flux sans taille).</summary>
    private sealed class LimitedStream(Stream inner, long max) : Stream
    {
        private long _read, _windowEnd = long.MaxValue;
        /// <summary>Budget d'un élément : au-delà de <paramref name="bytes"/> octets lus à partir de maintenant, lecture refusée.</summary>
        public void OpenWindow(long bytes) => _windowEnd = _read + bytes;
        public void CloseWindow() => _windowEnd = long.MaxValue;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));
        private int Count(int n)
        {
            _read += n;
            if (_read > max) throw new InvalidDataException($"fichier trop volumineux (> {max} octets)");
            if (_read > _windowEnd) throw new InvalidDataException($"produit trop volumineux (> {MaxProductBytes} octets)");
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
