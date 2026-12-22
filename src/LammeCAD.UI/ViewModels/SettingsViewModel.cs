using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Tagging;
using LammeCAD.Infrastructure.Settings;

namespace LammeCAD.UI.ViewModels;

public enum SettingKind { Toggle, Number, Choice, Text, Path, Info, Action }

public sealed record SettingChoice(string Value, string Label);

/// <summary>Définition d'un réglage : clé stable, section, genre, défaut, validation, lecture et application. Les libellés sont les ressources <c>set.&lt;clé&gt;</c>.</summary>
public sealed class SettingDef
{
    public required string Key { get; init; }
    public required string Section { get; init; }
    public required SettingKind Kind { get; init; }
    /// <summary>Valeur par défaut, en texte invariant (« true », « 5 », « A3 »).</summary>
    public string Default { get; init; } = "";
    public double Min { get; init; }
    public double Max { get; init; } = double.MaxValue;
    public bool Integer { get; init; }
    public Func<IReadOnlyList<SettingChoice>>? Choices { get; init; }
    /// <summary>Clé de <see cref="UiSettings.Prefs"/> si le réglage n'a pas déjà de stockage propre ; sinon <see cref="Get"/> et <see cref="Apply"/> utilisent celui d'origine.</summary>
    public string? PrefKey { get; init; }
    /// <summary>Lecture de l'état courant (réglages à stockage d'origine, info) ; ignorée si <see cref="PrefKey"/> est posé.</summary>
    public Func<string>? Get { get; init; }
    /// <summary>Application d'une valeur déjà validée (effet immédiat, et stockage pour les réglages à stockage d'origine).</summary>
    public Action<string>? Apply { get; init; }
    /// <summary>Retour au défaut propre au réglage (sinon <see cref="Apply"/> du défaut).</summary>
    public Action? Reset { get; init; }
    /// <summary>Commande exécutée par un bouton (<see cref="SettingKind.Action"/>).</summary>
    public string? CommandId { get; init; }

    public bool IsEditable => Kind is SettingKind.Toggle or SettingKind.Number or SettingKind.Choice or SettingKind.Text or SettingKind.Path;

    /// <summary>Valeur normalisée, ou nulle si <paramref name="raw"/> n'est pas admise (type, plage, liste, caractères de contrôle, chemin non absolu).</summary>
    public string? Validate(string? raw)
    {
        if (raw == null || raw.Length > 400) return null;
        raw = raw.Trim();
        switch (Kind)
        {
            case SettingKind.Toggle:
                return raw.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : raw.Equals("false", StringComparison.OrdinalIgnoreCase) ? "false" : null;
            case SettingKind.Number:
                if (!double.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var d)
                    && !double.TryParse(raw.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d)) return null;
                if (!double.IsFinite(d) || d < Min || d > Max) return null;
                return (Integer ? Math.Round(d) : d).ToString("0.###", CultureInfo.InvariantCulture);
            case SettingKind.Choice:
                return Choices?.Invoke().FirstOrDefault(c => string.Equals(c.Value, raw, StringComparison.OrdinalIgnoreCase))?.Value;
            case SettingKind.Text:
                return raw.Length <= 256 && !raw.Any(char.IsControl) ? raw : null;
            case SettingKind.Path:
                if (raw.Length == 0) return "";
                return raw.Length <= 260 && !raw.Any(char.IsControl) && raw.IndexOfAny(Path.GetInvalidPathChars()) < 0 && LocalPaths.IsLocalAbsolute(raw) ? raw : null;
            default:
                return null;
        }
    }
}

/// <summary>Un réglage affiché : valeur courante, libellé localisé, erreur de saisie.</summary>
public sealed class SettingItem : ObservableObject
{
    private string _value = "";
    private string? _error;

    public SettingItem(SettingDef def) => Def = def;

    public SettingDef Def { get; }
    public string Key => Def.Key;
    public string Label => Text.Get("set." + Def.Key);
    public string Hint => Text.Has("set." + Def.Key + ".hint", Text.Current) ? Text.Get("set." + Def.Key + ".hint") : "";
    public string Value { get => _value; internal set { if (SetProperty(ref _value, value)) { OnPropertyChanged(nameof(BoolValue)); OnPropertyChanged(nameof(Display)); } } }
    public bool BoolValue => string.Equals(_value, "true", StringComparison.Ordinal);
    public string? Error { get => _error; internal set => SetProperty(ref _error, value); }

    /// <summary>Texte affiché pour un réglage de type liste ou information.</summary>
    public string Display => Def.Kind == SettingKind.Choice ? Def.Choices?.Invoke().FirstOrDefault(c => c.Value == _value)?.Label ?? _value : _value;
}

public sealed class SettingsSection
{
    public SettingsSection(string id, IReadOnlyList<SettingItem> items, bool isShortcuts = false) { Id = id; Items = items; IsShortcuts = isShortcuts; }

    public string Id { get; }
    public string Title => Text.Get("set.section." + Id);
    public IReadOnlyList<SettingItem> Items { get; }
    /// <summary>Section dont le contenu est l'éditeur de raccourcis.</summary>
    public bool IsShortcuts { get; }
}

public sealed record SectionView(SettingsSection Section, IReadOnlyList<SettingItem> Items);

/// <summary>Bilan d'un import de paramètres : réglages appliqués, clés inconnues, valeurs refusées, bilan des raccourcis ; <see cref="Error"/> si le fichier est illisible (rien n'est changé).</summary>
public sealed record SettingsImportResult(int Applied, IReadOnlyList<string> Ignored, IReadOnlyList<string> Invalid, ShortcutImportResult? Shortcuts, string? Error);

/// <summary>
/// Fenêtre « Paramètres » (P19/c) : sections Dessin, Projet, Interface, Fichiers, Raccourcis ; recherche ; chaque réglage est appliqué et enregistré à l'instant ;
/// réinitialisation d'une section ; import/export JSON (entrée non fiable). Réutilise les réglages existants : aucun doublon de stockage.
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    public const int MaxImportChars = 256 * 1024;
    public const string Format = "lammecad-settings";

    /// <summary>Sections par module, dans l'ordre d'affichage (les raccourcis viennent ensuite).</summary>
    public static readonly IReadOnlyList<string> SectionIds = new[] { "general", "draw", "wires", "symbols", "project", "tagging", "interface", "files", "catalog", "cables", "cabinet", "outputs" };

    private readonly MainViewModel _main;
    private readonly List<SettingDef> _defs;
    private string _search = "";
    private string _selected = "general";

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        _defs = Definitions(main);
        var sections = new List<SettingsSection>();
        foreach (var id in SectionIds)
            sections.Add(new SettingsSection(id, _defs.Where(d => d.Section == id).Select(d => new SettingItem(d)).ToList()));
        sections.Add(new SettingsSection("shortcuts", Array.Empty<SettingItem>(), isShortcuts: true));
        Sections = sections;
        Shortcuts = new ShortcutEditorViewModel(main.Registry);
        RefreshAll();
    }

    public IReadOnlyList<SettingsSection> Sections { get; }
    public ShortcutEditorViewModel Shortcuts { get; }
    public IReadOnlyList<SettingDef> Definitions() => _defs;
    public event Action? Changed;

    public string SelectedSectionId { get => _selected; set { if (Sections.Any(s => s.Id == value) && SetProperty(ref _selected, value)) OnPropertyChanged(nameof(Visible)); } }

    /// <summary>Texte de recherche : filtre les réglages de toutes les sections (libellé, aide, clé, titre de section), insensible à la casse et aux accents.</summary>
    public string Search { get => _search; set { if (SetProperty(ref _search, value ?? "")) OnPropertyChanged(nameof(Visible)); } }

    public SettingItem? Find(string key) => Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Key == key);

    private bool Matches(SettingItem item, SettingsSection section)
    {
        if (_search.Trim().Length == 0) return true;
        var cmp = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return _search.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
            cmp.IndexOf(item.Label, w, o) >= 0 || cmp.IndexOf(item.Hint, w, o) >= 0 || cmp.IndexOf(item.Key, w, o) >= 0 || cmp.IndexOf(section.Title, w, o) >= 0);
    }

    /// <summary>Sections à afficher : sans recherche, la section choisie ; avec recherche, toutes celles qui ont au moins un réglage correspondant.</summary>
    public IReadOnlyList<SectionView> Visible
    {
        get
        {
            bool searching = _search.Trim().Length > 0;
            var result = new List<SectionView>();
            foreach (var s in Sections)
            {
                if (!searching && s.Id != _selected) continue;
                if (s.IsShortcuts)
                {
                    var cmp = CultureInfo.CurrentCulture.CompareInfo;
                    if (!searching || cmp.IndexOf(s.Title, _search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0) result.Add(new SectionView(s, Array.Empty<SettingItem>()));
                    continue;
                }
                var items = s.Items.Where(i => Matches(i, s)).ToList();
                if (items.Count > 0) result.Add(new SectionView(s, items));
            }
            return result;
        }
    }

    // ---------- lecture ----------

    private string Current(SettingDef d)
    {
        if (d.PrefKey == null) return d.Get?.Invoke() ?? d.Default;
        var p = _main.UiPrefs;
        string raw = d.Kind switch
        {
            SettingKind.Toggle => p.PrefBool(d.PrefKey, d.Default == "true") ? "true" : "false",
            SettingKind.Number => p.PrefNumber(d.PrefKey, double.Parse(d.Default, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
            _ => p.PrefText(d.PrefKey, d.Default),
        };
        return d.Validate(raw) ?? d.Default;
    }

    private void RefreshAll()
    {
        foreach (var item in Sections.SelectMany(s => s.Items)) { item.Value = Current(item.Def); item.Error = null; }
    }

    /// <summary>Relit tous les réglages depuis leur stockage (après un changement fait ailleurs : menu, raccourci, commande).</summary>
    public void Refresh() { RefreshAll(); Shortcuts.Refresh(); Changed?.Invoke(); }

    // ---------- écriture ----------

    /// <summary>Valide, enregistre et applique. Faux (valeur et état inchangés, erreur sur l'élément) si la saisie n'est pas admise.</summary>
    public bool Set(string key, string? raw)
    {
        var item = Find(key);
        if (item == null || !item.Def.IsEditable) return false;
        var norm = item.Def.Validate(raw);
        if (norm == null)
        {
            item.Error = Text.Get("set.invalid");
            item.Value = Current(item.Def);   // l'éditeur revient à la valeur valide
            Changed?.Invoke();
            return false;
        }
        Commit(item, norm);
        return true;
    }

    private void Commit(SettingItem item, string norm)
    {
        var d = item.Def;
        if (d.PrefKey != null) StoreTyped(d, norm);
        d.Apply?.Invoke(norm);
        item.Value = Current(d);
        item.Error = null;
        Changed?.Invoke();
    }

    private void StoreTyped(SettingDef d, string norm)
    {
        switch (d.Kind)
        {
            case SettingKind.Toggle: _main.StorePreference(d.PrefKey!, norm == "true"); break;
            case SettingKind.Number: _main.StorePreference(d.PrefKey!, double.Parse(norm, CultureInfo.InvariantCulture)); break;
            default: _main.StorePreference(d.PrefKey!, norm); break;
        }
    }

    public void Reset(string key)
    {
        var item = Find(key);
        if (item == null || !item.Def.IsEditable) return;
        var d = item.Def;
        if (d.PrefKey != null) _main.RemovePreference(d.PrefKey);
        if (d.Reset != null) d.Reset(); else d.Apply?.Invoke(d.Default);
        item.Value = Current(d);
        item.Error = null;
        Changed?.Invoke();
    }

    /// <summary>« Réinitialiser la section » : tous ses réglages éditables reviennent au défaut ; la section Raccourcis rétablit tous les raccourcis.</summary>
    public void ResetSection(string sectionId)
    {
        var section = Sections.FirstOrDefault(s => s.Id == sectionId);
        if (section == null) return;
        if (section.IsShortcuts) { Shortcuts.ResetAll(); Changed?.Invoke(); return; }
        foreach (var item in section.Items.Where(i => i.Def.IsEditable)) Reset(item.Key);
    }

    public void ResetAll()
    {
        foreach (var s in Sections) ResetSection(s.Id);
    }

    public void RunAction(string key)
    {
        if (Find(key)?.Def is { Kind: SettingKind.Action, CommandId: { } id }) _main.Registry.Execute(id);
        Refresh();
    }

    // ---------- import / export ----------

    /// <summary>Export JSON : <c>{ "format", "version", "settings": { clé: valeur }, "shortcuts": { commande: raccourci } }</c> (redéfinitions uniquement).</summary>
    public string Export()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", 1);
            w.WriteStartObject("settings");
            foreach (var d in _defs.Where(d => d.IsEditable).OrderBy(d => d.Key, StringComparer.Ordinal))
            {
                var v = Current(d);
                w.WritePropertyName(d.Key);
                switch (d.Kind)
                {
                    case SettingKind.Toggle: w.WriteBooleanValue(v == "true"); break;
                    case SettingKind.Number: w.WriteNumberValue(double.Parse(v, CultureInfo.InvariantCulture)); break;
                    default: w.WriteStringValue(v); break;
                }
            }
            w.WriteEndObject();
            w.WritePropertyName("shortcuts");
            using (var overrides = JsonDocument.Parse(_main.Registry.ExportShortcutProfile())) overrides.RootElement.WriteTo(w);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Import tolérant d'un fichier d'export (entrée non fiable) : taille et profondeur bornées, clés inconnues et valeurs refusées ignorées, chaque réglage validé comme une
    /// saisie. Un texte qui n'est pas un objet JSON ne change rien (<see cref="SettingsImportResult.Error"/>).
    /// </summary>
    public SettingsImportResult Import(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxImportChars) return new SettingsImportResult(0, Array.Empty<string>(), Array.Empty<string>(), null, Text.Get("set.import.bad"));
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }); }
        catch (JsonException) { return new SettingsImportResult(0, Array.Empty<string>(), Array.Empty<string>(), null, Text.Get("set.import.bad")); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new SettingsImportResult(0, Array.Empty<string>(), Array.Empty<string>(), null, Text.Get("set.import.bad"));
            // en-tête facultatif, mais s'il est présent : celui d'un export de paramètres LammeCAD, version 1
            if ((doc.RootElement.TryGetProperty("format", out var format) && (format.ValueKind != JsonValueKind.String || format.GetString() != Format))
                || (doc.RootElement.TryGetProperty("version", out var version) && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1)))
                return new SettingsImportResult(0, Array.Empty<string>(), Array.Empty<string>(), null, Text.Get("set.import.bad"));
            int applied = 0;
            var ignored = new List<string>(); var invalid = new List<string>();
            if (doc.RootElement.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in settings.EnumerateObject().Take(1000))
                {
                    var item = Find(p.Name);
                    if (item == null || !item.Def.IsEditable) { ignored.Add(p.Name.Length > 64 ? p.Name[..64] : p.Name); continue; }
                    string? raw = p.Value.ValueKind switch
                    {
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        JsonValueKind.Number => p.Value.TryGetDouble(out var d) && double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : null,
                        JsonValueKind.String => p.Value.GetString(),
                        _ => null,
                    };
                    var norm = item.Def.Validate(raw);
                    if (norm == null) { invalid.Add(p.Name); continue; }
                    Commit(item, norm);
                    applied++;
                }
            }
            ShortcutImportResult? shortcuts = null;
            if (doc.RootElement.TryGetProperty("shortcuts", out var sc) && sc.ValueKind == JsonValueKind.Object)
            {
                try { shortcuts = _main.Registry.ImportProfile(sc.GetRawText()); Shortcuts.Refresh(); }
                catch (JsonException) { /* sous-objet inexploitable : réglages déjà appliqués conservés */ }
            }
            return new SettingsImportResult(applied, ignored, invalid, shortcuts, null);
        }
    }

    // ---------- définitions ----------

    private static SettingChoice C(string value, string labelKey) => new(value, Text.Get(labelKey));

    private static IReadOnlyList<SettingChoice> Languages() => new[] { new SettingChoice("fr", "Français"), new SettingChoice("en", "English") };

    private static string B(bool v) => v ? "true" : "false";

    private static List<SettingDef> Definitions(MainViewModel m)
    {
        var chrome = m.Chrome;
        const string General = "general", Draw = "draw", Wires = "wires", Symbols = "symbols", Project = "project", Tagging = "tagging", Ui = "interface", Files = "files",
            Catalog = "catalog", Cables = "cables", Cabinet = "cabinet", Outputs = "outputs";
        SettingDef Toggle(string key, string section, bool def, string? pref = null, Func<string>? get = null, Action<string>? apply = null) =>
            new() { Key = key, Section = section, Kind = SettingKind.Toggle, Default = B(def), PrefKey = pref, Get = get, Apply = apply };
        SettingDef Display(string key, string section, string pref) => Toggle(key, section, true, pref, apply: _ => m.ApplyRenderPrefs());
        SettingDef Run(string key, string section, string command) => new() { Key = key, Section = section, Kind = SettingKind.Action, CommandId = command };
        // Hauteur d'un texte généré du projet ouvert (repère, numéro de fil, numéro de borne) : lue et écrite dans le projet, annulable.
        SettingDef ProjectTextSize(string key, string section, string settingKey, double def, Func<TextSizes, double> pick) => new()
        {
            Key = key, Section = section, Kind = SettingKind.Number, Default = def.ToString(CultureInfo.InvariantCulture), Min = TextSizes.Min, Max = TextSizes.Max,
            Get = () => pick(TextSizes.Of(m.Doc.Info)).ToString(CultureInfo.InvariantCulture), Apply = v => m.SetProjectTextSize(settingKey, v),
        };
        return new List<SettingDef>
        {
            // ----- Général -----
            new() { Key = "interface.language", Section = General, Kind = SettingKind.Choice, Default = Text.DefaultLanguage(CultureInfo.InstalledUICulture), Get = () => m.UiPrefs.EffectiveLanguage(),
                    Apply = v => m.SetLanguage(v), Reset = () => m.ResetLanguage(), Choices = Languages },
            new() { Key = "interface.theme", Section = General, Kind = SettingKind.Choice, Default = "light", Get = () => m.InterfaceThemeId, Apply = v => m.ApplyInterfaceTheme(v),
                    Choices = () => MainViewModel.InterfaceThemeIds.Select(i => C(i, "appearance.mode." + i)).ToList() },
            Toggle("interface.startscreen", General, true, PrefKeys.StartScreen),
            Toggle("help.gettingstarted", General, true, get: () => B(m.GettingStarted.ShowAtStartup), apply: v => m.GettingStarted.ShowAtStartup = v == "true"),
            Toggle("interface.simple", General, false, get: () => B(m.SimpleView), apply: v => m.SimpleView = v == "true"),
            Run("general.home", General, "file.home"),
            Run("general.docs", General, "help.docs.open"),
            Run("general.update", General, "help.update.check"),
            Toggle("general.update.auto", General, true, PrefKeys.UpdateAuto),
            Run("general.about", General, "help.about"),

            // ----- Dessin et grille -----
            Toggle("draw.grid.show", Draw, true, get: () => B(m.Options.ShowGrid), apply: v => m.SetShowGrid(v == "true")),
            new() { Key = "draw.grid.style", Section = Draw, Kind = SettingKind.Choice, Default = "lines", PrefKey = PrefKeys.GridStyle, Apply = _ => m.ApplyRenderPrefs(),
                    Choices = () => new[] { C("lines", "set.choice.grid.lines"), C("dots", "set.choice.grid.dots") } },
            new() { Key = "draw.grid.intensity", Section = Draw, Kind = SettingKind.Choice, Default = "normal", PrefKey = PrefKeys.GridIntensity, Apply = _ => m.ApplyRenderPrefs(),
                    Choices = () => new[] { C("low", "set.choice.grid.low"), C("normal", "set.choice.grid.normal"), C("high", "set.choice.grid.high") } },
            new() { Key = "draw.grid.major", Section = Draw, Kind = SettingKind.Number, Default = "5", Min = 2, Max = 10, Integer = true, PrefKey = PrefKeys.GridMajor, Apply = _ => m.ApplyRenderPrefs() },
            new() { Key = "draw.grid.step", Section = Draw, Kind = SettingKind.Number, Default = "5", Min = 0.5, Max = 50, PrefKey = PrefKeys.GridStep },
            Toggle("draw.grid.snap", Draw, true, get: () => B(m.Snapper.GridEnabled), apply: v => m.SetSnapGrid(v == "true")),
            Toggle("draw.snap.symbols", Draw, true, get: () => B(m.Snapper.SymbolGridEnabled), apply: v => m.SetSymbolSnap(v == "true")),
            Toggle("draw.snap.text", Draw, true, get: () => B(m.Snapper.TextGridEnabled), apply: v => m.SetTextSnap(v == "true")),
            Toggle("draw.snap.objects", Draw, true, get: () => B(m.ObjectSnapEnabled), apply: v => m.SetObjectSnapPref(v == "true")),
            Toggle("draw.rulers", Draw, false, get: () => B(m.Options.ShowRulers), apply: v => m.SetShowRulers(v == "true")),
            Toggle("draw.gpu", Draw, false, get: () => B(m.GpuCanvas), apply: v => m.GpuCanvas = v == "true"),
            Toggle("draw.ortho", Draw, false, get: () => B(m.OrthoMode), apply: v => m.OrthoMode = v == "true"),

            // ----- Fils et potentiels -----
            new() { Key = "draw.wire.color", Section = Wires, Kind = SettingKind.Choice, Default = "", PrefKey = PrefKeys.WireColor, Apply = _ => m.ApplyToolPrefs(),
                    Choices = () => new[] { C("", "set.choice.none") }.Concat(WireColors.Codes.Select(c => new SettingChoice(c, c))).ToList() },
            Toggle("draw.wire.autonumber", Wires, false, PrefKeys.WireAuto, apply: _ => m.ApplyToolPrefs()),
            new() { Key = "project.wire.scheme", Section = Wires, Kind = SettingKind.Choice, Default = nameof(WireNumberScheme.Sequential), PrefKey = PrefKeys.WireScheme,
                    Choices = () => Enum.GetValues<WireNumberScheme>().Zip(TagSettingsDraft.WireSchemeLabels, (v, l) => new SettingChoice(v.ToString(), l)).ToList() },
            Display("draw.show.wirenumbers", Wires, PrefKeys.ShowWireNumbers),
            ProjectTextSize("project.text.wirenumber", Wires, TextSizes.WireNumberKey, TextSizes.Default.WireNumber, s => s.WireNumber),
            Display("draw.show.junctions", Wires, PrefKeys.ShowJunctions),
            Display("draw.show.unconnected", Wires, PrefKeys.ShowUnconnected),

            // ----- Symboles et textes -----
            Toggle("draw.insert.onwire", Symbols, true, PrefKeys.InsertOnWire, apply: _ => m.ApplyToolPrefs()),
            new() { Key = "draw.text.height", Section = Symbols, Kind = SettingKind.Number, Default = "3.5", Min = 1, Max = 50, PrefKey = PrefKeys.TextHeight, Apply = _ => m.ApplyToolPrefs() },
            Display("draw.show.tags", Symbols, PrefKeys.ShowTags),
            ProjectTextSize("project.text.tag", Symbols, TextSizes.TagKey, TextSizes.Default.Tag, s => s.Tag),
            Display("draw.show.pinlabels", Symbols, PrefKeys.ShowPinLabels),
            ProjectTextSize("project.text.pin", Symbols, TextSizes.PinLabelKey, TextSizes.Default.PinLabel, s => s.PinLabel),
            Run("symbols.blocks", Symbols, "block.library"),
            new() { Key = "files.library.path", Section = Symbols, Kind = SettingKind.Info, Get = () => m.LibraryLocation },

            // ----- Projet et folios (nouveaux projets) -----
            new() { Key = "project.folio.format", Section = Project, Kind = SettingKind.Choice, Default = "A3", PrefKey = PrefKeys.FolioFormat, Choices = () => PrefKeys.Formats.Keys.Select(k => new SettingChoice(k, k)).ToList() },
            new() { Key = "project.folio.orientation", Section = Project, Kind = SettingKind.Choice, Default = "landscape", PrefKey = PrefKeys.FolioOrientation,
                    Choices = () => new[] { C("landscape", "set.choice.landscape"), C("portrait", "set.choice.portrait") } },
            new() { Key = "project.frame.style", Section = Project, Kind = SettingKind.Choice, Default = "Columns", PrefKey = PrefKeys.FrameStyle,
                    Choices = () => new[] { C("Columns", "set.choice.frame.columns"), C("Grid", "set.choice.frame.grid") } },
            new() { Key = "project.titleblock", Section = Project, Kind = SettingKind.Choice, Default = "minimal", PrefKey = PrefKeys.TitleBlock,
                    Choices = () => new[] { C("minimal", "set.choice.tb.minimal"), C("modern", "set.choice.tb.modern"), C("standard", "set.choice.tb.standard"), C("extended", "set.choice.tb.extended"), C("full", "set.choice.tb.full") } },
            Run("project.properties", Project, "file.project.properties"),
            Run("project.titleblock.edit", Project, "titleblock.settings"),
            Run("project.appearance", Project, "folio.appearance"),
            Run("project.titleblock.design", Project, "titleblock.design"),

            // ----- Repérage et renvois -----
            new() { Key = "project.tag.scheme", Section = Tagging, Kind = SettingKind.Choice, Default = nameof(TagScheme.Sequential), PrefKey = PrefKeys.TagScheme,
                    Choices = () => Enum.GetValues<TagScheme>().Zip(TagSettingsDraft.TagSchemeLabels, (v, l) => new SettingChoice(v.ToString(), l)).ToList() },
            new() { Key = "project.xref.format", Section = Tagging, Kind = SettingKind.Choice, Default = nameof(CrossRefFormat.SlashDot), PrefKey = PrefKeys.XrefFormat,
                    Choices = () => Enum.GetValues<CrossRefFormat>().Zip(TagSettingsDraft.XrefFormatLabels, (v, l) => new SettingChoice(v.ToString(), l)).ToList() },
            Display("draw.show.crossrefs", Tagging, PrefKeys.ShowCrossRefs),

            // ----- Interface -----
            new() { Key = "interface.mode", Section = Ui, Kind = SettingKind.Choice, Default = "epure", Get = () => chrome.IsEpure ? "epure" : "classic", Apply = v => m.ApplyInterface(v),
                    Choices = () => new[] { C("epure", "layouts.preset.epure"), C("classic", "layouts.preset.classic") } },
            Run("interface.appearance", Ui, "appearance.open"),
            Toggle("interface.dock", Ui, true, get: () => B(chrome.ShowDock), apply: v => chrome.ShowDock = v == "true"),
            Toggle("interface.card", Ui, true, get: () => B(chrome.ShowCard), apply: v => chrome.ShowCard = v == "true"),
            Toggle("interface.cardpinned", Ui, true, get: () => B(chrome.CardPinned), apply: v => chrome.CardPinned = v == "true"),
            Toggle("interface.minibar", Ui, true, get: () => B(chrome.ShowMiniBar), apply: v => chrome.ShowMiniBar = v == "true"),
            Toggle("interface.statusbar", Ui, false, get: () => B(chrome.ShowStatusBar), apply: v => chrome.ShowStatusBar = v == "true"),
            Toggle("interface.raillabels", Ui, true, get: () => B(chrome.ShowRailLabels), apply: v => chrome.ShowRailLabels = v == "true"),
            Run("interface.dock.reset", Ui, "view.dock.reset"),
            Run("interface.workspace.reset", Ui, "window.workspace.reset"),

            // ----- Fichiers et sauvegarde -----
            Toggle("files.autosave.enabled", Files, true, get: () => B(m.Settings.AutosaveEnabled), apply: v => m.SetAutosave(enabled: v == "true")),
            new() { Key = "files.autosave.interval", Section = Files, Kind = SettingKind.Number, Default = AppSettings.DefaultAutosaveSeconds.ToString(CultureInfo.InvariantCulture), Integer = true,
                    Min = AppSettings.MinAutosaveSeconds, Max = AppSettings.MaxAutosaveSeconds, Get = () => m.Settings.AutosaveIntervalSeconds.ToString(CultureInfo.InvariantCulture),
                    Apply = v => m.SetAutosave(interval: int.Parse(v, CultureInfo.InvariantCulture)) },
            new() { Key = "files.backup.keep", Section = Files, Kind = SettingKind.Number, Default = AppSettings.DefaultBackupKeep.ToString(CultureInfo.InvariantCulture), Integer = true, Min = 1, Max = 100,
                    Get = () => m.Settings.BackupKeep.ToString(CultureInfo.InvariantCulture), Apply = v => m.SetAutosave(keep: int.Parse(v, CultureInfo.InvariantCulture)) },
            new() { Key = "files.defaultdir", Section = Files, Kind = SettingKind.Path, Default = "", PrefKey = PrefKeys.DefaultDir, Apply = _ => m.ApplyDefaultDirectory() },
            Run("files.backup.create", Files, "file.backup.create"),
            Run("files.backup.restore", Files, "file.backup.restore"),
            Run("files.recovery", Files, "file.recovery.list"),

            // ----- Catalogue d'articles -----
            new() { Key = "files.articles.path", Section = Catalog, Kind = SettingKind.Info, Get = () => m.Settings.ArticleCatalogPath is { Length: > 0 } p ? p : Text.Get("set.none") },
            Run("files.articles.open", Catalog, "catalog.open"),
            Run("files.articles.starter", Catalog, "catalog.starter"),
            Run("catalog.table", Catalog, "catalog.import.table"),
            Run("catalog.bmecat", Catalog, "catalog.import.bmecat"),
            Run("catalog.etim", Catalog, "catalog.import.etim"),
            Run("catalog.versions", Catalog, "catalog.versions"),

            // ----- Borniers, câbles, automates -----
            Run("cables.strip", Cables, "terminal.strip.new"),
            Run("cables.new", Cables, "cable.new"),
            Run("cables.check", Cables, "cable.check"),
            Run("cables.plc", Cables, "plc.new"),
            Run("cables.plc.wizard", Cables, "plc.io.wizard"),
            Run("cables.plc.check", Cables, "plc.io.check"),

            // ----- Armoire et puissance -----
            Run("cabinet.layout", Cabinet, "window.layout"),
            Run("cabinet.thermal", Cabinet, "layout.thermal.settings"),
            Run("cabinet.ducts", Cabinet, "layout.ductfill.settings"),
            Run("cabinet.boards", Cabinet, "power.boards"),
            Run("cabinet.network", Cabinet, "power.network.settings"),

            // ----- Impression et export -----
            Run("outputs.pagesetup", Outputs, "file.page.setup"),
            Run("outputs.pdf", Outputs, "file.export.pdf"),
            Run("outputs.dxf", Outputs, "file.export.dxf"),
            Run("outputs.dwg", Outputs, "file.export.dwg"),
            Run("outputs.data", Outputs, "file.export.data"),
            Run("outputs.dossier", Outputs, "report.dossier.generate"),
        };
    }
}
