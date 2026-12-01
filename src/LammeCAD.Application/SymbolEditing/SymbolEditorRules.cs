using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.SymbolEditing;

public enum SymbolIssueSeverity { Error, Warning }

/// <summary>Anomalie du symbole en cours d'édition ; <see cref="Item"/> = élément à sélectionner au clic (nul : métadonnée ou symbole entier).</summary>
public sealed record SymbolIssue(SymbolIssueSeverity Severity, string Message, SymbolItemRef? Item = null)
{
    public bool IsBlocking => Severity == SymbolIssueSeverity.Error;
}

/// <summary>Contexte de validation : clés du catalogue livré, clés des autres symboles utilisateur, broches héritées (copie d'un symbole livré).</summary>
public sealed record SymbolEditorContext(Func<string, bool> IsShippedKey, Func<string, bool> IsOtherUserKey, IReadOnlyList<ConnectionPoint>? InheritedPins = null)
{
    public static readonly SymbolEditorContext None = new(_ => false, _ => false);
}

/// <summary>
/// Règles de l'éditeur (spec 21 § 3) : <see cref="SymbolValidator"/> (bloquant) + grille de raccordement de 5 mm, espace de noms <c>user.</c>,
/// unicité de la clé, protection du catalogue livré et bornes des entrées non fiables (mêmes bornes que la lecture des fichiers).
/// </summary>
public static partial class SymbolEditorRules
{
    public const string UserPrefix = "user.";
    public const int MaxPrimitives = 2000, MaxPins = 256, MaxText = 256, MaxKeywords = 16, MaxKeyword = 64, MaxName = 128, MaxAttribute = 1024, MaxAttributes = 32;

    /// <summary>Attributs de métadonnées portés par <see cref="SymbolDefinition.Attributes"/> (Domain inchangé).</summary>
    public const string NameEnAttribute = "name.en", FamilyAttribute = "family", AssociatedAttribute = "associated", SourceKeyAttribute = "source.key";

    [GeneratedRegex(@"primitive (\d+) :")]
    private static partial Regex PrimitiveRx();

    [GeneratedRegex(@"^broche en double : (.+)$")]
    private static partial Regex DuplicatePinRx();

    [GeneratedRegex(@"^broche .+ hors grille")]
    private static partial Regex OffGridRx();

    [GeneratedRegex(@"^\[[^\]]*\] ")]
    private static partial Regex PrefixRx();

    public static IReadOnlyList<SymbolIssue> Check(SymbolDefinition s, SymbolEditorContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ctx = context ?? SymbolEditorContext.None;
        var issues = new List<SymbolIssue>();
        void Err(string m, SymbolItemRef? item = null) => issues.Add(new SymbolIssue(SymbolIssueSeverity.Error, m, item));
        void Warn(string m, SymbolItemRef? item = null) => issues.Add(new SymbolIssue(SymbolIssueSeverity.Warning, m, item));

        // clé : espace de noms utilisateur, jamais une clé livrée, unique parmi les symboles utilisateur
        if (!s.Key.StartsWith(UserPrefix, StringComparison.Ordinal)) Err(Text.Format("symed.rule.namespace", UserPrefix));
        else if (ctx.IsShippedKey(s.Key)) Err(Text.Format("symed.rule.shipped", s.Key));
        else if (ctx.IsOtherUserKey(s.Key)) Err(Text.Format("symed.rule.duplicatekey", s.Key));

        if (s.Primitives.Count > MaxPrimitives) Err(Text.Format("symed.rule.toomanyprimitives", MaxPrimitives));
        if (s.ConnectionPoints.Count > MaxPins) Err(Text.Format("symed.rule.toomanypins", MaxPins));
        if (issues.Count > 0 && (s.Primitives.Count > MaxPrimitives || s.ConnectionPoints.Count > MaxPins)) return issues;   // entrée hors bornes : aucun parcours détaillé (fichier hostile)
        if (s.Name.Length > MaxName) Err(Text.Format("symed.rule.namelength", MaxName));
        if (s.Attributes.TryGetValue(NameEnAttribute, out var en) && en.Length > MaxName) Err(Text.Format("symed.rule.namelength", MaxName));
        if (s.Category.Length > MaxName) Err(Text.Format("symed.rule.categorylength", MaxName));
        if (s.Keywords.Count > MaxKeywords || s.Keywords.Any(k => k.Length > MaxKeyword)) Err(Text.Format("symed.rule.keywords", MaxKeywords, MaxKeyword));
        if (s.Attributes.Count > MaxAttributes || s.Attributes.Values.Any(v => v.Length > MaxAttribute)) Err(Text.Format("symed.rule.attributes", MaxAttributes, MaxAttribute));
        if (s.FunctionLetter.Length > 3 || s.FunctionLetter.Any(c => !char.IsAsciiLetterUpper(c))) Err(Text.Get("symed.rule.letter"));
        if (HasControl(s.Name) || HasControl(s.Category) || s.Keywords.Any(HasControl) || s.Attributes.Values.Any(HasControl)) Err(Text.Get("symed.rule.control"));

        for (int i = 0; i < s.Primitives.Count; i++)
        {
            var p = s.Primitives[i];
            if (p.Text is { } t && (t.Length > MaxText || HasControl(t))) Err(Text.Format("symed.rule.text", MaxText), SymbolItemRef.Primitive(i));
            if (!double.IsFinite(p.Radius) || !double.IsFinite(p.Start) || !double.IsFinite(p.Sweep) || !double.IsFinite(p.TextHeight) || !double.IsFinite(p.StrokeWidth))
                Err(Text.Get("symed.rule.nonfinite"), SymbolItemRef.Primitive(i));
            if (IsDegenerate(p)) Err(Text.Format("symed.rule.empty", i + 1), SymbolItemRef.Primitive(i));
        }

        for (int i = 0; i < s.ConnectionPoints.Count; i++)
        {
            var c = s.ConnectionPoints[i];
            if (c.Id.Length > 32 || HasControl(c.Id) || c.Label.Length > 32 || HasControl(c.Label)) Err(Text.Get("symed.rule.pintext"), SymbolItemRef.Pin(i));
            if (!double.IsFinite(c.Position.X) || !double.IsFinite(c.Position.Y)) continue;
            if (OnGrid(c.Position.X, SymbolEditorModel.PinGrid) && OnGrid(c.Position.Y, SymbolEditorModel.PinGrid)) continue;
            bool inherited = ctx.InheritedPins?.Any(h => h.Id == c.Id && h.Position == c.Position) == true
                && OnGrid(c.Position.X, SymbolValidator.Grid) && OnGrid(c.Position.Y, SymbolValidator.Grid);
            var msg = Text.Format("symed.rule.pingrid", c.Id, Fmt(c.Position.X), Fmt(c.Position.Y), Fmt(SymbolEditorModel.PinGrid));
            if (inherited) Warn(msg, SymbolItemRef.Pin(i)); else Err(msg, SymbolItemRef.Pin(i));
        }

        Dictionary<string, int>? lastPin = null;
        foreach (var raw in SymbolValidator.Validate(s))
        {
            var m = PrefixRx().Replace(raw, "");
            if (OffGridRx().IsMatch(m)) continue;                       // couvert par la grille de 5 mm, avec l'élément
            if (m.StartsWith("clé invalide", StringComparison.Ordinal)) { Err(Text.Get("symed.rule.key")); continue; }
            SymbolItemRef? item = null;
            if (PrimitiveRx().Match(m) is { Success: true } pm && int.TryParse(pm.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var pi)
                && pi < s.Primitives.Count) item = SymbolItemRef.Primitive(pi);
            else if (DuplicatePinRx().Match(m) is { Success: true } dm)
            {
                if (lastPin == null)
                {
                    lastPin = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int k = 0; k < s.ConnectionPoints.Count; k++) lastPin[s.ConnectionPoints[k].Id] = k;
                }
                if (lastPin.TryGetValue(dm.Groups[1].Value, out var last)) item = SymbolItemRef.Pin(last);
            }
            Err(m, item);
        }
        return issues;
    }

    public static bool HasBlocking(IEnumerable<SymbolIssue> issues) => issues.Any(i => i.IsBlocking);

    /// <summary>Primitive sans surface ni longueur (ligne de longueur nulle, rectangle plat, polyligne réduite à un point).</summary>
    private static bool IsDegenerate(SymbolPrimitive p)
    {
        var pts = p.Points;
        return p.Kind switch
        {
            PrimitiveKind.Line when pts.Count == 2 => pts[0].Near(pts[1], 1e-6),
            PrimitiveKind.Polyline when pts.Count >= 2 => pts.All(q => q.Near(pts[0], 1e-6)),
            PrimitiveKind.Rect when pts.Count == 2 => Math.Abs(pts[0].X - pts[1].X) < 1e-6 || Math.Abs(pts[0].Y - pts[1].Y) < 1e-6,
            PrimitiveKind.Text => string.IsNullOrWhiteSpace(p.Text),
            _ => false,
        };
    }

    private static bool OnGrid(double v, double grid)
    {
        double q = v / grid;
        return Math.Abs(q - Math.Round(q)) < 1e-6;
    }

    private static bool HasControl(string? s) => s != null && s.Any(c => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format);

    private static string Fmt(double v) => v.ToString("0.###", Text.Current);
}
