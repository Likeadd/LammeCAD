using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Settings;

namespace LammeCAD.UI.ViewModels;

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
        // Ctrl+Maj+, : « OemComma » est le nom de touche produit par Gestures ; aucun autre raccourci du registre ne l'utilise.
        Reg("appearance.open", "Apparence…", V, "F-17", "Ctrl+Shift+OemComma", _ => OpenAppearanceWindow());
        Reg("appearance.interface.set", "Thème de l'interface", V, "F-17", null, p => SetInterfaceTheme(p as string));
        Reg("appearance.folio.set", "Thème du folio", V, "F-17", null, p => SetFolioTheme(p as string));
        Reg("appearance.folio.color", "Couleur du folio", V, "F-17", null, p => SetFolioColor(p as string));
        Reg("appearance.reset", "Réinitialiser l'apparence", V, "F-17", null, _ => ResetAppearance());
        Reg("appearance.theme.save", "Enregistrer le thème…", V, "F-17", null, p => SaveTheme(p as string));
        Reg("appearance.theme.apply", "Appliquer un thème", V, "F-17", null, p => ApplyTheme(p as string));
        Reg("appearance.theme.import", "Importer un thème…", V, "F-17", null, p => ImportTheme(p as string));
        Reg("appearance.theme.export", "Exporter le thème…", V, "F-17", null, p => ExportTheme(p as string));
        Reg("appearance.theme.delete", "Supprimer un thème", V, "F-17", null, p => DeleteTheme(p as string));
    }

    /// <summary>Applique et enregistre une apparence ; notifie la fenêtre, les folios (nouvelle palette = nouvelle clé du cache de raster, ADR-0015) et l'aperçu de symbole.</summary>
    private void ApplyAppearance(AppearanceSettings settings)
    {
        var validated = settings.Validated();
        if (validated == _appearance)
        {
            // Sans effet : ui.json n'est pas réécrit (un objet de version future reste conservé tant que rien ne change, D3).
            Log(Text.Get("appearance.unchanged"));
            return;
        }
        _appearance = validated;
        ApplyThemeChoice();
        PersistAppearance();
        PublishAppearance();
    }

    private void PersistAppearance()
    {
        UiPrefs.Appearance = _appearance;
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.035") + ex.Message); }
    }

    private void PublishAppearance()
    {
        OnPropertyChanged(nameof(Appearance));
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsHighContrast));
        OnPropertyChanged(nameof(ThemeSetting));
        OnPropertyChanged(nameof(Tokens));
        ThemeChanged?.Invoke();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>
    /// Aperçu en direct (fenêtre « Apparence ») : applique l'apparence à la fenêtre et aux folios SANS écrire <c>ui.json</c>.
    /// Hors document (A4) : aucune transaction. <see cref="CommitAppearance"/> enregistre ; un nouvel appel avec l'instantané d'avant restaure exactement l'état.
    /// </summary>
    public void PreviewAppearance(AppearanceSettings settings)
    {
        var validated = settings.Validated();
        if (validated == _appearance) return;
        _appearance = validated;
        ApplyThemeChoice();
        PublishAppearance();
    }

    /// <summary>Applique puis enregistre l'apparence (OK de la fenêtre) ; <c>ui.json</c> n'est réécrit que si elle diffère de l'apparence enregistrée.</summary>
    public void CommitAppearance(AppearanceSettings settings)
    {
        PreviewAppearance(settings);
        if (_appearance != UiPrefs.Appearance) PersistAppearance();
    }

    /// <summary>Fenêtre « Apparence » (modale : l'aperçu en direct se fait sur la fenêtre principale).</summary>
    private void OpenAppearanceWindow() => Ui.ShowAppearanceWindow(this);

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
        if (color == null) { ApplyAppearance(candidate); return; }
        var validated = candidate.Validated();

        // A5 : refus si la paire touchée par ce rôle rend le dessin invisible dans le mode courant ou dans un autre mode où les surcharges s'appliquent
        // (« suivre l'interface » : clair, sombre et noir et blanc ; palette prédéfinie : une seule palette).
        var pair = role.ToString().ToLowerInvariant() + "/paper";
        bool Touched(ContrastIssue i) => role == FolioRole.Paper ? i.Pair is "ink/paper" or "wire/paper" : i.Pair == pair;
        var refusals = FolioContrast.RefusalsAcrossModes(validated, _activeMode, Touched);
        if (refusals.Count > 0)
        {
            var msg = Text.Format("appearance.contrast.refused", Describe(refusals));
            Log(msg); Ui.Warn(msg);
            return;
        }
        var report = FolioContrast.Evaluate(AppearanceComposer.Folio(validated, _activeMode));
        var warnings = role switch
        {
            FolioRole.Background => new List<ContrastIssue>(),
            FolioRole.Paper => report.Warnings.ToList(),
            _ => report.Warnings.Where(w => w.Pair == pair).ToList(),
        };
        if (warnings.Count > 0)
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

    // ---------- thèmes (P16/L6-c) : fichiers .vctheme non fiables, jamais dans le document ----------

    private ThemeStore? _themes;

    /// <summary>Magasin des thèmes enregistrés (<c>themes</c> à côté de <c>ui.json</c> ; par défaut le dossier <c>themes</c> du profil LammeCAD).</summary>
    public ThemeStore Themes => _themes ??= new ThemeStore(_opt.UiSettingsDirectory == null ? null : Path.Combine(_opt.UiSettingsDirectory, "themes"));

    /// <summary>Noms des thèmes disponibles : les cinq intégrés puis les thèmes enregistrés (triés).</summary>
    public IReadOnlyList<string> ThemeNames() => Themes.BuiltIn.Select(t => t.Name).Concat(Themes.List().Select(t => t.Name)).ToList();

    private static string RuleText(ThemeStoreException ex)
    {
        var key = "appearance.rule." + ex.Rule;
        var text = Text.Get(key);
        return ex.Detail.Length == 0 ? text : $"{text} ({ex.Detail})";
    }

    private void Refuse(string key, ThemeStoreException ex)
    {
        var msg = Text.Format(key, RuleText(ex));
        Log(msg); Ui.Warn(msg);
    }

    private void Fail(string key, string arg)
    {
        var msg = Text.Format(key, arg);
        Log(msg); Ui.Warn(msg);
    }

    private void WarnWeakContrast(ThemeFile theme)
    {
        var warnings = ThemeFileCodec.TryParse(ThemeFileCodec.Serialize(theme)).Warnings;
        if (warnings.Count == 0) return;
        var msg = Describe(warnings);
        Log(msg); Ui.Warn(msg);
    }

    private void SaveTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.theme.save"), Text.Get("appearance.prompt.theme.name"), "");
        if (arg == null) return;
        try
        {
            var saved = Themes.Save(ThemeFile.From(arg, _appearance));
            Log(Text.Format("appearance.saved", saved.Name));
        }
        catch (ThemeStoreException ex) { Refuse("appearance.save.failed", ex); }
    }

    private void ApplyTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.theme.apply"), Text.Format("appearance.prompt.theme.apply", string.Join(", ", ThemeNames())), "");
        if (arg == null) return;
        var theme = Themes.Find(arg.Trim());
        if (theme == null) { Fail("appearance.theme.unknown", arg.Trim()); return; }
        ApplyAppearance(theme.ToAppearance(_appearance));
        Log(Text.Format("appearance.theme.applied", theme.Name));
    }

    private void ImportTheme(string? path)
    {
        path ??= Ui.PickOpenFile(Text.Get("appearance.theme.filter"), Text.Get("cmd.appearance.theme.import"));
        if (path == null) return;
        try
        {
            var stored = Themes.Import(path);
            Log(Text.Format("appearance.import.ok", stored.Name));
            WarnWeakContrast(stored);
        }
        catch (ThemeStoreException ex) { Refuse("appearance.import.refused", ex); }
    }

    private void ExportTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.theme.export"), Text.Format("appearance.prompt.theme.apply", string.Join(", ", ThemeNames())), "");
        if (arg == null) return;
        var theme = Themes.Find(arg.Trim());
        if (theme == null) { Fail("appearance.theme.unknown", arg.Trim()); return; }
        var slug = ThemeStore.Slug(theme.Name);
        var path = Ui.PickSaveFile(Text.Get("appearance.theme.filter"), Text.Get("cmd.appearance.theme.export"), "vctheme", (slug.Length == 0 ? "theme" : slug) + ThemeStore.Extension);
        if (path == null) return;
        try
        {
            Themes.Export(theme, path);
            Log(Text.Format("appearance.export.ok", theme.Name, path));
        }
        catch (ThemeStoreException ex) { Refuse("appearance.theme.failed", ex); }
    }

    private void DeleteTheme(string? arg)
    {
        arg ??= Ui.PromptText(Text.Get("cmd.appearance.theme.delete"), Text.Format("appearance.prompt.theme.apply", string.Join(", ", Themes.List().Select(t => t.Name))), "");
        if (arg == null) return;
        var name = arg.Trim();
        try
        {
            var theme = Themes.Find(name);
            if (theme == null) { Fail("appearance.theme.unknown", name); return; }
            if (Themes.BuiltIn.Any(b => b.Name == theme.Name)) throw new ThemeStoreException("builtin");
            if (!Ui.AskYesNo(Text.Format("appearance.theme.delete.confirm", theme.Name), warning: true)) return;
            if (Themes.Delete(theme.Name)) Log(Text.Format("appearance.theme.deleted", theme.Name));
        }
        catch (ThemeStoreException ex) { Refuse("appearance.theme.failed", ex); }
    }
}
