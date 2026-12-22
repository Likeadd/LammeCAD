using LammeCAD.Application.SymbolEditing;
using LammeCAD.Application.Units;
using LammeCAD.Domain.Symbols;
using System.Globalization;
using System.Text.Json;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.UI.ViewModels;

/// <summary>Clés des réglages de la fenêtre « Paramètres » enregistrés dans <see cref="UiSettings.Prefs"/> (ceux qui avaient déjà un champ gardent leur stockage d'origine).</summary>
public static class PrefKeys
{
    public const string Ortho = "draw.ortho", GridStep = "draw.grid.step", SnapObjects = "draw.snap.objects", WireColor = "draw.wire.color", WireAuto = "draw.wire.autonumber", InsertOnWire = "draw.insert.onwire",
        TextHeight = "draw.text.height", ShowTags = "draw.show.tags", ShowWireNumbers = "draw.show.wirenumbers", ShowPinLabels = "draw.show.pinlabels",
        ShowCrossRefs = "draw.show.crossrefs", ShowJunctions = "draw.show.junctions", ShowUnconnected = "draw.show.unconnected",
        FolioFormat = "project.folio.format", FolioOrientation = "project.folio.orientation", TitleBlock = "project.titleblock", TagScheme = "project.tag.scheme",
        WireScheme = "project.wire.scheme", XrefFormat = "project.xref.format", FrameStyle = "project.frame.style", DefaultDir = "files.defaultdir",
        StartScreen = "interface.startscreen", UpdateAuto = "general.update.auto", UpdateSkip = "general.update.skip", UpdateLast = "general.update.last",
        GettingStarted = "help.gettingstarted.startup", SimpleView = "interface.simple",
        GridStyle = "draw.grid.style", GridMajor = "draw.grid.major", GridIntensity = "draw.grid.intensity";

    /// <summary>Formats de folio proposés (ISO 216, mm, dimension longue × courte).</summary>
    public static readonly IReadOnlyDictionary<string, (double Long, double Short)> Formats = new Dictionary<string, (double, double)>
    {
        ["A4"] = (297, 210), ["A3"] = (420, 297), ["A2"] = (594, 420), ["A1"] = (841, 594), ["A0"] = (1189, 841),
    };
}

/// <summary>Chemins admis pour un dossier choisi dans les paramètres (entrée non fiable à l'import).</summary>
public static class LocalPaths
{
    /// <summary>
    /// Vrai pour un chemin absolu sur un lecteur local (<c>C:\dossier</c>) : refuse les chemins réseau UNC (<c>\\hôte\partage</c>, <c>//hôte</c>), les
    /// périphériques et chemins longs (<c>\\.\</c>, <c>\\?\</c>), les chemins relatifs au lecteur (<c>C:dossier</c>) ou à la racine (<c>\dossier</c>) et les flux
    /// secondaires (<c>:</c> après le lecteur). Purement textuel : aucun accès disque ni réseau.
    /// </summary>
    public static bool IsLocalAbsolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length < 3) return false;
        if (!char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')) return false;
        if (path.IndexOf(':', 2) >= 0) return false;
        return Path.IsPathFullyQualified(path);
    }
}

/// <summary>Application des paramètres utilisateur (P19/c) : options de rendu, outils de dessin, réglages par défaut des nouveaux projets, dossier par défaut.</summary>
public sealed partial class MainViewModel
{
    internal void StorePreference(string key, bool value) => StorePref(key, value);
    internal void StorePreference(string key, double value) => StorePref(key, value);
    internal void StorePreference(string key, string value) => StorePref(key, value);

    /// <summary>Retire un réglage enregistré (retour au défaut).</summary>
    internal void RemovePreference(string key)
    {
        if (UiPrefs.RemovePref(key)) SaveUiPrefs();
    }

    private void StorePref(string key, bool value) => StorePref(key, JsonSerializer.SerializeToElement(value));
    private void StorePref(string key, double value) => StorePref(key, JsonSerializer.SerializeToElement(value));
    private void StorePref(string key, string value) => StorePref(key, JsonSerializer.SerializeToElement(value));

    private void StorePref(string key, JsonElement value)
    {
        UiPrefs.SetPref(key, value);
        SaveUiPrefs();
    }

    /// <summary>Valeurs enregistrées → état d'exécution (au démarrage) : options de rendu, accrochage aux objets, ortho, dossier par défaut.</summary>
    private void LoadDrawPrefs()
    {
        _ortho = UiPrefs.PrefBool(PrefKeys.Ortho, false);
        _objectSnap = UiPrefs.PrefBool(PrefKeys.SnapObjects, true);
        ApplyRenderPrefs();
        Ui.SetDefaultDirectory(ValidDirectory(UiPrefs.PrefText(PrefKeys.DefaultDir, "")));
    }

    /// <summary>Options de rendu depuis les préférences (aucune valeur enregistrée = défaut du moteur : tout affiché) ; les folios sont redessinés.</summary>
    internal void ApplyRenderPrefs()
    {
        Options.ShowTags = UiPrefs.PrefBool(PrefKeys.ShowTags, true);
        Options.ShowWireNumbers = UiPrefs.PrefBool(PrefKeys.ShowWireNumbers, true);
        Options.ShowPinLabels = UiPrefs.PrefBool(PrefKeys.ShowPinLabels, true);
        Options.ShowCrossRefs = UiPrefs.PrefBool(PrefKeys.ShowCrossRefs, true);
        Options.ShowJunctions = UiPrefs.PrefBool(PrefKeys.ShowJunctions, true);
        Options.ShowUnconnectedPins = UiPrefs.PrefBool(PrefKeys.ShowUnconnected, true);
        Options.GridDots = UiPrefs.PrefText(PrefKeys.GridStyle, "lines") == "dots";
        Options.GridMajorEvery = (int)Math.Clamp(UiPrefs.PrefNumber(PrefKeys.GridMajor, 5), 2, 10);
        Options.GridIntensity = UiPrefs.PrefText(PrefKeys.GridIntensity, "normal") switch { "low" => 0.6, "high" => 1.7, _ => 1.0 };
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Écran d'accueil à l'ouverture du logiciel.</summary>
    public bool ShowStartScreenAtLaunch => UiPrefs.PrefBool(PrefKeys.StartScreen, true);

    /// <summary>Couleur de fil par défaut : code IEC 60757 canonique ou vide.</summary>
    public string DefaultWireColor => WireColors.Normalize(UiPrefs.PrefText(PrefKeys.WireColor, "")) ?? "";

    public bool AutoNumberWires => UiPrefs.PrefBool(PrefKeys.WireAuto, false);

    /// <summary>Hauteur du texte saisi par l'outil Texte (mm) ; une valeur enregistrée hors de [1, 50] est ignorée.</summary>
    public double DefaultTextHeight => UiPrefs.PrefNumber(PrefKeys.TextHeight, 3.5) is var h && h >= 1 && h <= 50 ? h : 3.5;

    /// <summary>Applique les préférences d'outils à un contexte (création d'un folio, changement d'un réglage).</summary>
    internal void ApplyToolPrefs(ToolContext c)
    {
        c.DefaultWireColor = DefaultWireColor;
        c.AutoNumberWires = AutoNumberWires;
        c.InsertOnWire = UiPrefs.PrefBool(PrefKeys.InsertOnWire, true);   // pose sur fil : coupe du fil (Alt à la pose l'évite ponctuellement)
        c.CurrentWireClass = _wireClass;
        c.WireClassColor = id => LammeCAD.Domain.Wiring.WireClasses.Find(LammeCAD.Domain.Wiring.WireClasses.Of(Doc.Info), id)?.ConductorColor;
        if (Math.Abs(c.Style.TextHeight - DefaultTextHeight) > 1e-9) c.Style = c.Style with { TextHeight = DefaultTextHeight };
    }

    internal void ApplyToolPrefs()
    {
        foreach (var f in Folios) ApplyToolPrefs(f.Context);
    }

    /// <summary>Accrochage aux objets (enregistré) ; la propriété de vue <see cref="ObjectSnapEnabled"/> est le point d'entrée.</summary>
    internal void SetObjectSnapPref(bool value)
    {
        ObjectSnapEnabled = value;
        StorePref(PrefKeys.SnapObjects, value);
    }

    /// <summary>Dossier existant (chemin absolu) ou nul : un dossier disparu n'empêche jamais d'ouvrir ou d'enregistrer.</summary>
    private static string? ValidDirectory(string? path) =>
        path != null && LocalPaths.IsLocalAbsolute(path) && Directory.Exists(path) ? path : null;   // jamais de sonde sur un chemin refusé (réseau, périphérique)

    internal void ApplyDefaultDirectory() => Ui.SetDefaultDirectory(ValidDirectory(UiPrefs.PrefText(PrefKeys.DefaultDir, "")));

    // ---------- réglages par défaut d'un nouveau projet ----------

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// Projet NEUF portant les réglages par défaut choisis (format et orientation des folios, pas de grille, cartouche, schémas de repérage et de numérotation des fils)
    /// sous forme de propriétés du projet — jamais de nouveau champ. Rien n'est écrit tant que tout est aux valeurs d'origine. Les réglages font partie de l'état
    /// chargé : aucune étape d'annulation (Ctrl+Z ne ramène pas le format d'origine) et le projet n'est pas « modifié ».
    /// </summary>
    internal ProjectDocument NewProjectDocument()
    {
        var doc = ProjectDocument.CreateNew(Text.Get("mvm-commands.026"));
        var info = doc.Info!;
        var format = UiPrefs.PrefText(PrefKeys.FolioFormat, "A3");
        if (!PrefKeys.Formats.TryGetValue(format, out var size)) size = PrefKeys.Formats["A3"];
        bool portrait = UiPrefs.PrefText(PrefKeys.FolioOrientation, "landscape") == "portrait";
        double width = portrait ? size.Short : size.Long, height = portrait ? size.Long : size.Short;
        double grid = UiPrefs.PrefNumber(PrefKeys.GridStep, 5);
        if (grid < ProjectPropertiesRules.MinGrid || grid > ProjectPropertiesRules.MaxGrid) grid = 5;   // valeur enregistrée hors plage : défaut
        var map = info.Settings;
        void Put(string key, string value, string builtin) { if (value != builtin) map = map.With(key, value); }
        Put(LammeCAD.Application.SymbolEditing.ProjectSymbolBases.SettingKey, Settings.SymbolBasesDefault, "");
        Put(ProjectKeys.FolioWidth, Num(width), "420");
        Put(ProjectKeys.FolioHeight, Num(height), "297");
        Put(ProjectKeys.FolioGrid, Num(grid), "5");
        var titleBlock = UiPrefs.PrefText(PrefKeys.TitleBlock, LammeCAD.Domain.Drawing.TitleBlocks.Default.Id);
        var tbId = LammeCAD.Domain.Drawing.TitleBlocks.IsBuiltInId(titleBlock) ? titleBlock.Trim().ToLowerInvariant() : LammeCAD.Domain.Drawing.TitleBlocks.Default.Id;
        Put(LammeCAD.Domain.Drawing.TitleBlocks.SettingTemplate, tbId, LammeCAD.Domain.Drawing.TitleBlocks.Fallback.Id);
        // Style B : palette verte pour les projets neufs (les projets existants, sans clé, gardent le noir et blanc).
        Put(LammeCAD.Domain.Drawing.DrawingThemes.PresetKey, LammeCAD.Domain.Drawing.DrawingThemes.Default.Id, "");
        var tag = UiPrefs.PrefText(PrefKeys.TagScheme, nameof(TagScheme.Sequential));
        Put(TagSettings.SchemeKey, Enum.TryParse<TagScheme>(tag, false, out var ts) && Enum.IsDefined(ts) ? ts.ToString() : nameof(TagScheme.Sequential), nameof(TagScheme.Sequential));
        if (!map.ContainsKey(TagSettings.SchemeKey)) map = map.With(TagSettings.TemplateKey, TagSettings.NewProjectTemplate);   // schéma séquentiel : « -{L}{N} » (projets neufs seulement)
        var wire = UiPrefs.PrefText(PrefKeys.WireScheme, nameof(WireNumberScheme.Sequential));
        Put(WireNumberSettings.SchemeKey, Enum.TryParse<WireNumberScheme>(wire, false, out var ws) && Enum.IsDefined(ws) ? ws.ToString() : nameof(WireNumberScheme.Sequential), nameof(WireNumberScheme.Sequential));
        var xref = UiPrefs.PrefText(PrefKeys.XrefFormat, nameof(CrossRefFormat.SlashDot));
        Put(CrossRefFormats.SettingKey, Enum.TryParse<CrossRefFormat>(xref, false, out var xf) && Enum.IsDefined(xf) ? xf.ToString() : nameof(CrossRefFormat.SlashDot), nameof(CrossRefFormat.SlashDot));
        // Cadre : bande de colonnes par défaut pour les projets neufs ; les projets existants (clé absente) gardent colonnes et rangées.
        Put(LammeCAD.Domain.Drawing.FolioFrameStyles.SettingKey,
            (LammeCAD.Domain.Drawing.FolioFrameStyles.Parse(UiPrefs.PrefText(PrefKeys.FrameStyle, "Columns")) ?? LammeCAD.Domain.Drawing.FolioFrameStyle.Columns).ToString(), "Grid");
        if (map == info.Settings) return doc;
        doc.Load(doc.Entities.Select(e => e switch
        {
            ProjectInfo p => p with { Settings = map },
            Folio f => f with { Width = width, Height = height, GridSpacing = grid },
            _ => e,
        }).ToList());
        return doc;
    }

    // ---------- accès des paramètres aux états existants ----------

    internal void SetShowGrid(bool on)
    {
        Options.ShowGrid = UiPrefs.ShowGrid = on;
        SaveUiPrefs();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    internal void SetSnapGrid(bool on)
    {
        Snapper.GridEnabled = UiPrefs.SnapToGrid = on;
        SaveUiPrefs();
        OnPropertyChanged(nameof(SnapStatusText));
    }

    internal void SetSymbolSnap(bool on)
    {
        if (Snapper.SymbolGridEnabled != on) ToggleSymbolSnap();
    }

    internal void SetTextSnap(bool on)
    {
        if (Snapper.TextGridEnabled != on) ToggleTextSnap();
    }

    internal string InterfaceThemeId => InterfaceIds.First(i => i.Mode == _appearance.Interface.Mode).Id;

    internal static IReadOnlyList<string> InterfaceThemeIds => InterfaceIds.Select(i => i.Id).ToList();

    internal void ApplyInterfaceTheme(string id)
    {
        if (id != InterfaceThemeId) SetInterfaceTheme(id);
    }

    /// <summary>Folio dessiné par la carte graphique (ADR-0024). Coupé par la vue elle-même si le poste ne s'y prête pas.</summary>
    public bool GpuCanvas
    {
        get => UiPrefs.GpuCanvas;
        set
        {
            if (UiPrefs.GpuCanvas == value) return;
            UiPrefs.GpuCanvas = value;
            SaveUiPrefs();
            OnPropertyChanged();
        }
    }

    internal void SetShowRulers(bool on)
    {
        Options.ShowRulers = UiPrefs.ShowRulers = on;
        SaveUiPrefs();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    internal void ApplyInterface(string id) => SetInterface(id);

    /// <summary>Langue d'interface remise à celle du système (le choix enregistré est effacé ; appliqué au prochain démarrage).</summary>
    internal void ResetLanguage()
    {
        UiPrefs.Language = null;
        SaveUiPrefs();
    }

    /// <summary>Enregistrement automatique (préférences d'application) : valeurs bornées, minuterie et copies de récupération mises à jour.</summary>
    internal void SetAutosave(bool? enabled = null, int? interval = null, int? keep = null)
    {
        if (enabled is { } e) Settings.AutosaveEnabled = e;
        if (interval is { } i) Settings.AutosaveIntervalSeconds = i;
        if (keep is { } k) Settings.BackupKeep = k;
        ApplyAutosaveSettings();
        SaveSettings();
        MenusChanged?.Invoke();
    }

    /// <summary>Dossier des bibliothèques de symboles (information : il n'est pas configurable).</summary>
    public string LibraryLocation => _opt.LibraryDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD");

    // ---------- commande « Paramètres » ----------

    /// <summary>Unité d'affichage des longueurs (curseur, inspecteur) ; le modèle et les documents produits restent en millimètres.</summary>
    public LengthUnit DisplayUnit => LengthDisplay.Parse(UiPrefs.LengthUnit) ?? LengthUnit.Millimetre;

    /// <summary>« mm » ou « in » ; sans paramètre : choix dans un formulaire. Préférence de poste (ui.json), sans effet sur le projet.</summary>
    private void SetDisplayUnit(string? id)
    {
        if (id == null)
        {
            var labels = new[] { Text.Get("units.mm"), Text.Get("units.in") };
            string choice = labels[DisplayUnit == LengthUnit.Inch ? 1 : 0];
            if (!Ui.EditForm(Text.Get("cmd.env.units.set"), new List<FormField> { new(Text.Get("units.field"), () => choice, v => choice = v, labels) }, () => null)) return;
            id = choice == labels[1] ? "in" : "mm";
        }
        var unit = LengthDisplay.Parse(id) ?? throw new ArgumentException(Text.Format("units.unknown", id));
        UiPrefs.LengthUnit = LengthDisplay.Id(unit);
        SaveUiPrefs();
        Properties.Refresh();
        Log(Text.Format("units.done", LengthDisplay.Id(unit)));
    }

    /// <summary>
    /// Norme de dessin du projet (IEC, ANSI, JIC, ISO) : la base livrée de cette norme devient la seule base livrée active, en tête ;
    /// les bases personnelles actives sont gardées. Une étape d'annulation ; les symboles déjà posés sont d'abord copiés dans le projet.
    /// </summary>
    private void SetDrawingStandard(object? p)
    {
        SymbolStandard? std = p switch { SymbolStandard s => s, string t when Enum.TryParse<SymbolStandard>(t, true, out var s) => s, _ => null };
        if (std == null)
        {
            var names = ProjectSymbolBases.Standards.Select(s => s.ToString().ToUpperInvariant()).ToList();
            var current = ActiveBases().Select(b => b.Id).FirstOrDefault(ProjectSymbolBases.IsShipped);
            string choice = current != null ? current[ProjectSymbolBases.ShippedPrefix.Length..].ToUpperInvariant() : names[0];
            if (!Ui.EditForm(Text.Get("cmd.env.standards.set"), new List<FormField> { new(Text.Get("standards.field"), () => choice, v => choice = v, names) }, () => null)) return;
            std = Enum.Parse<SymbolStandard>(choice, true);
        }
        var ids = new[] { ProjectSymbolBases.ShippedId(std.Value) }.Concat(ActiveBases().Select(b => b.Id).Where(id => !ProjectSymbolBases.IsShipped(id)));
        if (SetActiveBases(ids) is { } err) throw new InvalidOperationException(err);
        Log(Text.Format("standards.done", std.Value.ToString().ToUpperInvariant()));
    }

    private void RegisterSettingsCommands()
    {
        Reg("settings.open", "Paramètres…", "Outils", "F-21", "Ctrl+OemComma", _ => Ui.ShowSettingsWindow(this));
        Reg("env.settings.general", "Réglages généraux…", "Outils", "F-21", null, _ => Ui.ShowSettingsWindow(this, "general"));
        Reg("env.paths.config", "Configurer les chemins…", "Outils", "F-21", null, _ => Ui.ShowSettingsWindow(this, "files"));
        Reg("env.units.set", "Choisir les unités d'affichage…", "Outils", "F-21", null, p => Guard(() => SetDisplayUnit(p as string)));
        Reg("env.standards.set", "Choisir la norme de dessin…", "Outils", "F-21", null, p => Guard(() => SetDrawingStandard(p)), _ => Doc is { IsReadOnly: false });
        RegisterWireClassCommands();
        RegisterProjectContentCommands();
        RegisterUpdateCommands();
        Reg("view.frame.style", "Cadre des folios : bande de colonnes / colonnes et rangées", "Affichage", "F-21", null, p => SetFrameStyle(p as string), _ => Doc.Info != null);
    }

    /// <summary>Hauteur (mm) d'un texte généré du projet ouvert (<see cref="LammeCAD.Domain.Drawing.TextSizes"/>) ; une étape d'annulation, valeur hors plage ignorée.</summary>
    internal void SetProjectTextSize(string key, string value)
    {
        if (Doc.Info is not { } info || LammeCAD.Domain.Drawing.TextSizes.Parse(value) is not { } h) return;
        var text = h.ToString(CultureInfo.InvariantCulture);
        var current = LammeCAD.Domain.Drawing.TextSizes.Parse(info.Settings.TryGetValue(key, out var old) ? old : null) ?? LammeCAD.Domain.Drawing.TextSizes.Default switch
        {
            var d when key == LammeCAD.Domain.Drawing.TextSizes.TagKey => d.Tag,
            var d when key == LammeCAD.Domain.Drawing.TextSizes.WireNumberKey => d.WireNumber,
            var d => d.PinLabel,
        };
        if (Math.Abs(current - h) < 1e-9) return;   // valeur effective inchangée : aucune étape d'annulation, projet non modifié
        using var tx = Doc.Begin(Text.Get("set.project.text.undo"));
        tx.Update(info with { Settings = info.Settings.With(key, text) });
        tx.Commit();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Style du cadre de tous les folios du projet (bascule sans paramètre) ; une étape d'annulation. Les colonnes et les renvois ne changent pas.</summary>
    private void SetFrameStyle(string? style)
    {
        var info = Doc.Info!;
        var current = LammeCAD.Domain.Drawing.FolioFrameStyles.Parse(info.Settings.TryGetValue(LammeCAD.Domain.Drawing.FolioFrameStyles.SettingKey, out var v) ? v : null)
            ?? LammeCAD.Domain.Drawing.FolioFrameStyle.Grid;
        var next = LammeCAD.Domain.Drawing.FolioFrameStyles.Parse(style)
            ?? (current == LammeCAD.Domain.Drawing.FolioFrameStyle.Columns ? LammeCAD.Domain.Drawing.FolioFrameStyle.Grid : LammeCAD.Domain.Drawing.FolioFrameStyle.Columns);
        if (next == current) return;
        using var tx = Doc.Begin(Text.Get("cmd.view.frame.style"));
        tx.Update(info with { Settings = info.Settings.With(LammeCAD.Domain.Drawing.FolioFrameStyles.SettingKey, next.ToString()) });
        tx.Commit();
    }
}
