using VoltCAD.Application.Appearance;
using VoltCAD.Application.Localization;

namespace VoltCAD.UI.ViewModels;

/// <summary>
/// Apparence (P16/L6-a, ADR-0020) : thème d'interface, palette du folio, couleurs personnalisées. Hors document : aucune transaction,
/// aucun <c>ChangeSet</c>, jamais annulable. Enregistrée dans <c>ui.json</c> ; un échec d'écriture est journalisé et l'apparence reste appliquée pour la session.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Apparence courante (bornée).</summary>
    public AppearanceSettings Appearance => _appearance;

    private static readonly (string Id, ThemeMode Mode)[] InterfaceIds =
    {
        ("light", ThemeMode.Light), ("dark", ThemeMode.Dark), ("mono", ThemeMode.Monochrome), ("high-contrast", ThemeMode.HighContrast), ("system", ThemeMode.System),
    };

    private void RegisterAppearanceCommands()
    {
        const string V = "Affichage";
        Reg("appearance.interface.set", "Thème de l'interface", V, "F-17", null, p => SetInterfaceTheme(p as string));
        Reg("appearance.folio.set", "Thème du folio", V, "F-17", null, p => SetFolioTheme(p as string));
        Reg("appearance.folio.color", "Couleur du folio", V, "F-17", null, p => SetFolioColor(p as string));
        Reg("appearance.reset", "Réinitialiser l'apparence", V, "F-17", null, _ => ResetAppearance());
    }

    /// <summary>Applique et enregistre une apparence ; notifie la fenêtre, les folios (nouvelle palette = nouvelle clé du cache de raster, ADR-0015) et l'aperçu de symbole.</summary>
    private void ApplyAppearance(AppearanceSettings settings)
    {
        _appearance = settings.Validated();
        ApplyThemeChoice();
        UiPrefs.Appearance = _appearance;
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.035") + ex.Message); }
        OnPropertyChanged(nameof(Appearance));
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsHighContrast));
        OnPropertyChanged(nameof(ThemeSetting));
        ThemeChanged?.Invoke();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    private void SetInterfaceMode(ThemeMode mode) =>
        ApplyAppearance(_appearance with { Interface = _appearance.Interface with { Mode = mode } });

    private void SetInterfaceTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.interface.set"), Text.Get("appearance.prompt.interface"), InterfaceIds.First(i => i.Mode == _appearance.Interface.Mode).Id);
        if (arg == null) return;
        var id = arg.Trim().ToLowerInvariant();
        var hit = InterfaceIds.FirstOrDefault(i => i.Id == id);
        if (hit.Id == null) { Log(Text.Format("appearance.arg.invalid", arg.Trim())); return; }
        SetInterfaceMode(hit.Mode);
        Log(Text.Format("appearance.applied", Text.Get("cmd.appearance.interface.set"), Text.Get("appearance.mode." + id)));
    }

    private void SetFolioTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.folio.set"), Text.Get("appearance.prompt.folio"), _appearance.Folio.Source == FolioSource.Preset ? _appearance.Folio.PresetId! : "follow");
        if (arg == null) return;
        var id = arg.Trim().ToLowerInvariant();
        FolioAppearance folio;
        if (id == "follow") folio = new FolioAppearance();
        else if (FolioPresets.Find(id) != null) folio = new FolioAppearance(FolioSource.Preset, id);
        else { Log(Text.Format("appearance.arg.invalid", arg.Trim())); return; }
        ApplyAppearance(_appearance with { Folio = folio });
        Log(Text.Format("appearance.applied", Text.Get("cmd.appearance.folio.set"), Text.Get(id == "follow" ? "appearance.folio.follow" : "appearance.preset." + id)));
    }

    /// <summary>« &lt;rôle&gt; &lt;#RRGGBB|default&gt; » : refus sous 1,5:1 (dessin invisible), avertissement et journal entre 1,5:1 et le seuil de lisibilité (A5).</summary>
    private void SetFolioColor(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.folio.color"), Text.Get("appearance.prompt.color"), "wire #1F2FBF");
        if (arg == null) return;
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !parts[0].All(char.IsLetter) || !Enum.TryParse<FolioRole>(parts[0], ignoreCase: true, out var role) || !Enum.IsDefined(role))
        { Log(Text.Format("appearance.arg.invalid", arg.Trim())); return; }
        RgbColor? color = null;
        if (!parts[1].Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            if (!RgbColor.TryParse(parts[1], out var parsed)) { Log(Text.Format("appearance.arg.invalid", arg.Trim())); return; }
            color = parsed;
        }
        var folio = _appearance.Folio with { Overrides = (_appearance.Folio.Overrides ?? new FolioOverrides()).With(role, color) };
        var candidate = _appearance with { Folio = folio };
        var report = FolioContrast.Evaluate(AppearanceComposer.Folio(candidate.Validated(), _activeMode));
        if (report.Refusals.Count > 0)
        {
            var msg = Text.Format("appearance.contrast.refused", Describe(report.Refusals));
            Log(msg); Ui.Warn(msg);
            return;
        }
        var pair = role.ToString().ToLowerInvariant() + "/paper";
        var warnings = role switch
        {
            FolioRole.Background or FolioRole.Muted => new List<ContrastIssue>(),
            FolioRole.Paper => report.Warnings.ToList(),
            _ => report.Warnings.Where(w => w.Pair == pair).ToList(),
        };
        if (color != null && warnings.Count > 0)
        {
            var msg = Describe(warnings);
            Log(msg); Ui.Warn(msg);
        }
        ApplyAppearance(candidate);
    }

    private static string Describe(IEnumerable<ContrastIssue> issues) =>
        string.Join(" ; ", issues.Select(i => $"{i.Pair} : " + Text.Format("appearance.contrast.low", i.Ratio, i.Minimum)));

    private void ResetAppearance()
    {
        if (!Ui.AskYesNo(Text.Get("appearance.reset.confirm"))) return;
        ApplyAppearance(AppearanceSettings.Default);
    }
}
