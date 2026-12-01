using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI.ViewModels;

/// <summary>Une ligne de l'onglet Folio : rôle, couleur effective, surcharge éventuelle et contraste avec le papier.</summary>
public sealed record FolioRoleRow(FolioRole Role, string Label, RgbColor Color, bool Overridden, double? Ratio, bool Low)
{
    public string Hex => Color.ToString();
}

/// <summary>
/// Modèle de la fenêtre « Apparence » (P16/L6-d, ADR-0020). Le brouillon EST l'apparence aperçue : chaque modification est appliquée aussitôt à la fenêtre
/// principale (<see cref="MainViewModel.PreviewAppearance"/>) sans écrire <c>ui.json</c> ; <see cref="Ok"/> enregistre, <see cref="Cancel"/> restaure
/// exactement l'instantané d'avant. Hors document (A4) : aucune transaction, aucun <c>ChangeSet</c>. Les thèmes passent par les commandes <c>appearance.theme.*</c>.
/// </summary>
public sealed class AppearanceViewModel : ObservableObject
{
    /// <summary>Les 8 pastilles d'accent (contraste vérifié avec les fonds de chaque mode par le compositeur).</summary>
    public static readonly IReadOnlyList<RgbColor> AccentPresets = new[]
    {
        new RgbColor(0x00, 0x63, 0xB1), new RgbColor(0x2D, 0x7F, 0xF9), new RgbColor(0x00, 0x80, 0x8A), new RgbColor(0x2E, 0x7D, 0x32),
        new RgbColor(0xB2, 0x6A, 0x00), new RgbColor(0xC0, 0x40, 0x00), new RgbColor(0xC6, 0x28, 0x28), new RgbColor(0x6A, 0x3F, 0xB5),
    };

    public static readonly IReadOnlyList<ThemeMode> Modes = new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast, ThemeMode.System };
    /// <summary>Identifiant de libellé d'un mode (<c>appearance.mode.&lt;id&gt;</c>).</summary>
    public static string ModeId(ThemeMode mode) => mode switch
    {
        ThemeMode.Dark => "dark", ThemeMode.Monochrome => "mono", ThemeMode.HighContrast => "high-contrast", ThemeMode.System => "system", _ => "light",
    };

    public static readonly IReadOnlyList<string> FolioSourceIds = new[] { "follow" }.Concat(FolioPresets.All.Select(p => p.Id)).ToArray();

    private readonly MainViewModel _main;
    private readonly HashSet<string> _installed;
    private bool _closed;
    private string? _message;
    private bool _messageIsError;

    public AppearanceViewModel(MainViewModel main, IEnumerable<string> installedFonts)
    {
        _main = main;
        Snapshot = main.Appearance;
        var names = installedFonts.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
        _installed = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        Fonts = names;
    }

    /// <summary>Polices installées (affichage de la liste ; « Système » = absence de nom).</summary>
    public static IReadOnlyList<string> InstalledFontNames() =>
        System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).ToArray();

    /// <summary>Apparence au moment de l'ouverture : <see cref="Cancel"/> la restaure exactement.</summary>
    public AppearanceSettings Snapshot { get; }

    /// <summary>Brouillon = apparence aperçue en ce moment.</summary>
    public AppearanceSettings Draft => _main.Appearance;

    public IReadOnlyList<string> Fonts { get; }
    public bool Committed { get; private set; }
    public bool IsClosed => _closed;

    /// <summary>Levé après chaque changement du brouillon (la fenêtre rafraîchit ses contrôles et l'aperçu Skia).</summary>
    public event Action? Changed;

    /// <summary>Dernier message (refus, avertissement) ; nul si rien à signaler.</summary>
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }
    public bool MessageIsError { get => _messageIsError; private set => SetProperty(ref _messageIsError, value); }

    /// <summary>Thème Skia du folio d'aperçu (palette du brouillon, avec le filet A5).</summary>
    public LammeCAD.Rendering.Theme FolioTheme => _main.Options.Theme;

    // ---------- application d'un brouillon ----------

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    private void Fail(string text) { Message = text; MessageIsError = true; Changed?.Invoke(); }
    private void Warn(string text) { Message = text; MessageIsError = false; }

    private bool Apply(AppearanceSettings candidate)
    {
        if (_closed) return false;
        Message = null; MessageIsError = false;
        _main.PreviewAppearance(candidate);
        Refresh();
        return true;
    }

    private bool EditInterface(InterfaceAppearance edited, string label)
    {
        if (edited.Validated() != edited) { if (!_closed) Fail(Text.Format("appearance.arg.invalid", label)); return false; }
        return Apply(Draft with { Interface = edited });
    }

    // ---------- interface ----------

    public ThemeMode Mode { get => Draft.Interface.Mode; set => EditInterface(Draft.Interface with { Mode = value }, value.ToString()); }
    public Density Density { get => Draft.Interface.Density; set => EditInterface(Draft.Interface with { Density = value }, value.ToString()); }
    public IconStyle Icons { get => Draft.Interface.Icons; set => EditInterface(Draft.Interface with { Icons = value }, value.ToString()); }
    public WindowFrameMode WindowFrame { get => Draft.Interface.WindowFrame; set => EditInterface(Draft.Interface with { WindowFrame = value }, value.ToString()); }
    public double FontSize { get => Draft.Interface.FontSize; set => EditInterface(Draft.Interface with { FontSize = Snap(value, 0.5) }, Format(value)); }
    public double Scale { get => Draft.Interface.Scale; set => EditInterface(Draft.Interface with { Scale = Snap(value, 0.05) }, Format(value)); }
    public double CornerRadius { get => Draft.Interface.CornerRadius; set => EditInterface(Draft.Interface with { CornerRadius = value }, Format(value)); }

    private static double Snap(double v, double step) => double.IsFinite(v) ? Math.Round(Math.Round(v / step) * step, 4) : v;
    private static string Format(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Nom de police ; nul ou vide = police de l'interface Windows. Une police absente est acceptée (le nom est conservé) avec avertissement.</summary>
    public string? FontFamily
    {
        get => Draft.Interface.FontFamily;
        set
        {
            var name = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (!EditInterface(Draft.Interface with { FontFamily = name }, value ?? "")) return;
            if (name != null && !_installed.Contains(name)) { Warn(Text.Format("appearance.font.missing", name)); Changed?.Invoke(); }
        }
    }

    /// <summary>Accent personnalisé « #RRGGBB » ; nul = accent du mode.</summary>
    public string? AccentText => Draft.Interface.Accent?.ToString();

    /// <summary>Accent : « default » ou vide = accent du mode ; refus si le contraste avec le fond est inférieur à 1,5:1 ; avertissement sous 3:1.</summary>
    public bool TrySetAccent(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Equals("default", StringComparison.OrdinalIgnoreCase))
            return EditInterface(Draft.Interface with { Accent = null }, "default");
        if (!RgbColor.TryParse(text, out var color)) { if (!_closed) Fail(Text.Format("appearance.arg.invalid", text)); return false; }
        var candidate = Draft.Interface with { Accent = color };
        var bg = AppearanceComposer.Tokens(Draft with { Interface = candidate }, _main.ActiveThemeMode).Bg;
        var ratio = Contrast.Ratio(color, bg);
        if (ratio < FolioContrast.RefusalBelow) { if (!_closed) Fail(Text.Format("appearance.accent.refused", ratio, FolioContrast.RefusalBelow)); return false; }
        if (!EditInterface(candidate, text)) return false;
        if (ratio < InterfaceTokens.StateMinimum) { Warn(Text.Format("appearance.contrast.low", ratio, InterfaceTokens.StateMinimum)); Changed?.Invoke(); }
        return true;
    }

    public double TextContrast { get { var t = _main.Tokens; return Contrast.Ratio(t.Text, t.Bg); } }
    public double AccentContrast { get { var t = _main.Tokens; return Contrast.Ratio(t.Accent, t.Bg); } }
    public string TextContrastText => Text.Get("appearance.contrast.text") + " : " + Text.Format("appearance.contrast.ok", TextContrast);
    public string AccentContrastText => Text.Get("appearance.contrast.accent") + " : " + Text.Format("appearance.contrast.ok", AccentContrast);

    // ---------- folio ----------

    /// <summary>Identifiant de la source du folio : « follow » ou id d'une palette prédéfinie.</summary>
    public string FolioSourceId => Draft.Folio.Source == FolioSource.Preset && Draft.Folio.PresetId != null ? Draft.Folio.PresetId : "follow";

    /// <summary>Source du folio (« follow » ou palette) ; efface les surcharges comme <c>appearance.folio.set</c>.</summary>
    public bool SetFolioSource(string id)
    {
        if (id == "follow") return Apply(Draft with { Folio = new FolioAppearance() });
        if (FolioPresets.Find(id) == null) { if (!_closed) Fail(Text.Format("appearance.arg.invalid", id)); return false; }
        return Apply(Draft with { Folio = new FolioAppearance(FolioSource.Preset, id) });
    }

    public IReadOnlyList<FolioRoleRow> Roles
    {
        get
        {
            var palette = AppearanceComposer.Folio(Draft, _main.ActiveThemeMode);
            var overrides = Draft.Folio.Overrides;
            return Enum.GetValues<FolioRole>().Select(role =>
            {
                var color = palette.Get(role);
                bool overridden = overrides != null && Overridden(overrides, role);
                double? ratio = role is FolioRole.Background or FolioRole.Paper ? null : Contrast.Ratio(color, palette.Paper);
                return new FolioRoleRow(role, Text.Get("appearance.role." + role.ToString().ToLowerInvariant()), color, overridden, ratio, ratio < Threshold(role));
            }).ToList();
        }
    }

    private static bool Overridden(FolioOverrides o, FolioRole role) => role switch
    {
        FolioRole.Background => o.Background != null, FolioRole.Paper => o.Paper != null, FolioRole.Ink => o.Ink != null, FolioRole.Wire => o.Wire != null,
        FolioRole.Grid => o.Grid != null, FolioRole.Accent => o.Accent != null, FolioRole.Pin => o.Pin != null, _ => o.Muted != null,
    };

    private static double Threshold(FolioRole role) => role == FolioRole.Ink ? 4.5 : 3;

    /// <summary>Couleur d'un rôle « #RRGGBB » ou « default » : refus sous 1,5:1 (dessin invisible, A5) ; avertissement entre 1,5:1 et le seuil de lisibilité.</summary>
    public bool TrySetRoleColor(FolioRole role, string? text)
    {
        text = text?.Trim();
        RgbColor? color = null;
        if (!string.IsNullOrEmpty(text) && !text.Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            if (!RgbColor.TryParse(text, out var parsed)) { if (!_closed) Fail(Text.Format("appearance.arg.invalid", text)); return false; }
            color = parsed;
        }
        var overrides = (Draft.Folio.Overrides ?? new FolioOverrides()).With(role, color);
        var candidate = Draft with { Folio = Draft.Folio with { Overrides = overrides.IsEmpty ? null : overrides } };
        if (color == null) return Apply(candidate);

        var validated = candidate.Validated();
        var pair = role.ToString().ToLowerInvariant() + "/paper";
        bool Touched(ContrastIssue i) => role == FolioRole.Paper ? i.Pair is "ink/paper" or "wire/paper" : i.Pair == pair;
        var refusals = FolioContrast.RefusalsAcrossModes(validated, _main.ActiveThemeMode, Touched);
        if (refusals.Count > 0) { if (!_closed) Fail(Text.Format("appearance.contrast.refused", Describe(refusals))); return false; }
        var report = FolioContrast.Evaluate(AppearanceComposer.Folio(validated, _main.ActiveThemeMode));
        var warnings = role switch
        {
            FolioRole.Background => new List<ContrastIssue>(),
            FolioRole.Paper => report.Warnings.ToList(),
            _ => report.Warnings.Where(w => w.Pair == pair).ToList(),
        };
        if (!Apply(candidate)) return false;
        if (warnings.Count > 0) { Warn(Describe(warnings)); Changed?.Invoke(); }
        return true;
    }

    private static string Describe(IEnumerable<ContrastIssue> issues) =>
        string.Join(" ; ", issues.Select(i => $"{i.Pair} : " + Text.Format("appearance.contrast.low", i.Ratio, i.Minimum)));

    /// <summary>Raison qui bloque OK (dessin invisible dans un mode où les réglages s'appliquent), ou nul.</summary>
    public string? BlockReason
    {
        get
        {
            var refusals = FolioContrast.RefusalsAcrossModes(Draft, _main.ActiveThemeMode);
            return refusals.Count == 0 ? null : Text.Format("appearance.contrast.refused", Describe(refusals));
        }
    }

    public bool CanOk => !_closed && BlockReason == null;

    // ---------- thèmes ----------

    public IReadOnlyList<string> ThemeNames => _main.ThemeNames();

    /// <summary>Applique un thème enregistré ou intégré au BROUILLON (aperçu ; enregistré par OK, annulé par Annuler).</summary>
    public bool ApplyTheme(string? name)
    {
        var theme = string.IsNullOrWhiteSpace(name) ? null : _main.Themes.Find(name.Trim());
        if (theme == null) { if (!_closed) Fail(Text.Format("appearance.theme.unknown", name ?? "")); return false; }
        return Apply(theme.ToAppearance(Draft));
    }

    private bool Run(string id, string? arg)
    {
        if (_closed) return false;
        var ok = _main.Registry.Execute(id, arg);
        Refresh();
        return ok;
    }

    /// <summary>Enregistre le brouillon sous un nom (commande <c>appearance.theme.save</c> ; nom nul = invite).</summary>
    public bool SaveThemeAs(string? name) => Run("appearance.theme.save", name);
    public bool ImportTheme(string? path = null) => Run("appearance.theme.import", path);
    public bool ExportTheme(string? name) => Run("appearance.theme.export", name);
    public bool DeleteTheme(string? name) => Run("appearance.theme.delete", name);

    // ---------- pied ----------

    /// <summary>Retour à l'apparence par défaut (mode clair) dans le brouillon, après confirmation.</summary>
    public bool Reset()
    {
        if (_closed || !_main.Ui.AskYesNo(Text.Get("appearance.reset.confirm"))) return false;
        return Apply(AppearanceSettings.Default);
    }

    /// <summary>OK : enregistre le brouillon (<c>ui.json</c>) ; refusé tant que le dessin serait invisible (A5).</summary>
    public bool Ok()
    {
        if (_closed) return false;
        if (BlockReason is { } reason) { Fail(Text.Format("appearance.ok.blocked", reason)); return false; }
        _main.CommitAppearance(Draft);
        Committed = true; _closed = true;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Annuler ou fermeture : restaure exactement l'apparence d'avant l'ouverture, sans rien écrire. Sans effet après OK ou un premier appel.</summary>
    public void Cancel()
    {
        if (_closed) return;
        _closed = true;
        _main.PreviewAppearance(Snapshot);
    }
}
