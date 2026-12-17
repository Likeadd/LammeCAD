using LammeCAD.Application.Commands;
using LammeCAD.Application.Plc;
using LammeCAD.UI;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Tests;

/// <summary>Doublure de <see cref="IUiServices"/> : réponses programmées, messages enregistrés ; aucune fenêtre n'est créée.</summary>
public sealed class FakeUi : IUiServices
{
    public List<string> Messages { get; } = new();
    public bool? YesNoCancel { get; set; } = true;
    public bool YesNo { get; set; } = true;
    public int Questions { get; private set; }
    public string? OpenFile { get; set; }
    public string? SaveFile { get; set; }
    public string? Prompt { get; set; }
    public string? ChosenCommand { get; set; }
    public List<string[]> JumpLists { get; } = new();
    public string? Association { get; private set; }
    public bool AssociationFails { get; set; }
    public int ShortcutEditors { get; private set; }
    /// <summary>Simule la saisie dans la fenêtre des réglages de repérage ; nul = fenêtre annulée.</summary>
    public Action<TagSettingsDraft>? TagSettingsEdit { get; set; }

    /// <summary>Simule le dialogue « Nouveau projet » (remplit le formulaire et rend vrai/faux) ; nul = dialogue non fourni (formulaire générique).</summary>
    public Func<NewProjectForm, bool>? NewProject { get; set; }
    public bool? AskNewProject(NewProjectForm form) => NewProject?.Invoke(form);
    /// <summary>Simule le dialogue « Nouveau folio » (remplit le formulaire et rend vrai/faux) ; nul = dialogue non fourni (schéma en fin de projet).</summary>
    public Func<NewFolioForm, bool>? NewFolio { get; set; }
    public bool? AskNewFolio(NewFolioForm form) => NewFolio?.Invoke(form);
    /// <summary>Simule la fenêtre de mise à jour ; nul = fenêtre non fournie (question générique).</summary>
    public Func<UpdateOffer, UpdateChoice>? Update { get; set; }
    public UpdateOffer? LastOffer { get; private set; }
    public UpdateChoice? AskUpdate(UpdateOffer offer) { LastOffer = offer; return Update?.Invoke(offer); }

    /// <summary>Choix successifs de l'écran d'accueil obligatoire (nul ou file épuisée = écran fermé) ; nul = écran non fourni, pas d'obligation.</summary>
    public Queue<(string Id, object? Parameter)>? RequiredStarts { get; set; }
    public int RequiredStartScreens { get; private set; }
    public bool RequiresProjectAtStart => RequiredStarts != null;
    public (string Id, object? Parameter)? PickRequiredStart(MainViewModel vm)
    {
        RequiredStartScreens++;
        return RequiredStarts is { Count: > 0 } q ? q.Dequeue() : null;
    }

    /// <summary>Action du bouton « licences » de la dernière fenêtre « À propos ».</summary>
    public Action? AboutLicenses { get; private set; }
    public void ShowAbout(string text, string licensesLabel, Action openLicenses) { Messages.Add("info: " + text); AboutLicenses = openLicenses; }
    public void Info(string text) => Messages.Add("info: " + text);
    public void Warn(string text) => Messages.Add("warn: " + text);
    public void Error(string text) => Messages.Add("error: " + text);
    public bool? AskYesNoCancel(string text) { Questions++; return YesNoCancel; }
    public bool AskYesNo(string text, bool warning = false) { Questions++; return YesNo; }
    public string? PickOpenFile(string filter, string title) => OpenFile;
    public string? PickSaveFile(string filter, string title, string defaultExt, string fileName) => SaveFile;
    public string? PromptText(string title, string label, string initial = "") => Prompt;
    public string? ChooseCommand(CommandRegistry registry) => ChosenCommand;
    public void ShowShortcutsEditor(MainViewModel vm) => ShortcutEditors++;
    public int GlobalSearches { get; private set; }
    public void ShowGlobalSearch(MainViewModel vm) => GlobalSearches++;
    public List<string> OpenedDocuments { get; } = new();
    public void OpenDocument(string path) => OpenedDocuments.Add(path);
    public Func<PlcIoWizard, bool>? WizardEdit { get; set; }
    public bool RunPlcWizard(PlcIoWizard wizard) => WizardEdit?.Invoke(wizard) ?? false;
    /// <summary>Simule le configurateur d'automate (remplit puis rend vrai/faux) ; nul = annulé.</summary>
    public Func<PlcConfigurator, bool>? PlcConfigure { get; set; }
    /// <summary>Simule le choix du matériel ; nul = fenêtre annulée.</summary>
    public Func<EquipmentPickerViewModel, bool>? EquipmentPick { get; set; }
    /// <summary>Simule le choix d'un symbole (clé, nul = annulé) ; nul ici = fenêtre non fournie. </summary>
    public Func<SymbolPickerViewModel, string?>? SymbolPick { get; set; }
    public string? PickSymbol(SymbolPickerViewModel picker) => SymbolPick == null ? "" : SymbolPick(picker);
    public bool PickEquipment(EquipmentPickerViewModel picker) => EquipmentPick?.Invoke(picker) ?? false;
    /// <summary>Simule la fenêtre des propriétés ; nul = fenêtre non fournie (formulaire générique <see cref="FormEdit"/>).</summary>
    public Func<ComponentPropertiesForm, bool>? ComponentEdit { get; set; }
    public bool? EditComponentProperties(ComponentPropertiesForm form) => ComponentEdit?.Invoke(form);
    public bool EditPlcConfiguration(PlcConfigurator configurator) => PlcConfigure?.Invoke(configurator) ?? false;
    public bool EditTagSettings(TagSettingsDraft draft) { if (TagSettingsEdit == null) return false; TagSettingsEdit(draft); return true; }
    /// <summary>Simule la saisie dans la grille d'attributs ; nul = fenêtre annulée.</summary>
    public Action<AttributeGridViewModel>? AttributesEdit { get; set; }
    public bool EditAttributes(AttributeGridViewModel grid, Func<string?> validate)
    {
        if (AttributesEdit == null) return false;
        AttributesEdit(grid);
        var error = validate();
        if (error != null) { Messages.Add("form: " + error); return false; }
        return true;
    }
    public int PowerWindows { get; private set; }
    public void ShowPowerWindow(MainViewModel vm) => PowerWindows++;
    public int LayoutWindows { get; private set; }
    public void ShowLayoutWindow(MainViewModel vm) => LayoutWindows++;
    public int RevisionWindows { get; private set; }
    public int PluginWindows { get; private set; }
    public void ShowRevisionWindow(MainViewModel vm) => RevisionWindows++;
    public void ShowPluginWindow(MainViewModel vm) => PluginWindows++;
    public int ImportWindows { get; private set; }
    public LammeCAD.Domain.Exchange.ExchangeKind? ImportKind { get; private set; }
    public void ShowImportWindow(MainViewModel vm, LammeCAD.Domain.Exchange.ExchangeKind? kind) { ImportWindows++; ImportKind = kind; }
    public List<string> DxfImportWindows { get; } = new();
    public void ShowDxfImportWindow(MainViewModel vm, string path) => DxfImportWindows.Add(path);
    public List<ExportMode> ExportWindows { get; } = new();
    public void ShowExportWindow(MainViewModel vm, ExportMode mode) => ExportWindows.Add(mode);
    public List<bool> PageSetupWindows { get; } = new();
    public void ShowPageSetupWindow(MainViewModel vm, bool titleBlock) => PageSetupWindows.Add(titleBlock);
    public int PreviewWindows { get; private set; }
    public void ShowPrintPreviewWindow(MainViewModel vm) => PreviewWindows++;
    public List<LammeCAD.Application.Printing.PrintPlan> Printed { get; } = new();
    public void PrintPages(MainViewModel vm, LammeCAD.Application.Printing.PrintPlan plan) => Printed.Add(plan);
    public int ReportsWindows { get; private set; }
    public int ExplorerWindows { get; private set; }
    public int CatalogWindows { get; private set; }
    public int GoToWindows { get; private set; }
    public void ShowReportsWindow(MainViewModel vm) => ReportsWindows++;
    public void ShowExplorerWindow(MainViewModel vm) => ExplorerWindows++;
    public void ShowCatalogWindow(MainViewModel vm) => CatalogWindows++;
    public void ShowGoToWindow(MainViewModel vm) => GoToWindows++;
    public int SettingsWindows { get; private set; }
    public string? SettingsSection { get; private set; }
    public void ShowSettingsWindow(MainViewModel vm, string? section = null) { SettingsWindows++; SettingsSection = section; }
    public int ShortcutSheets { get; private set; }
    public void ShowShortcutSheet(MainViewModel vm) => ShortcutSheets++;
    public int SymbolSearches { get; private set; }
    /// <summary>Vrai : la recherche de symbole « est affichée » (sinon la bibliothèque s'ouvre, comme avant).</summary>
    public bool SymbolSearchAvailable { get; set; }
    public bool ShowSymbolSearch(MainViewModel vm) { SymbolSearches++; return SymbolSearchAvailable; }
    public string? DefaultDirectory { get; private set; }
    public void SetDefaultDirectory(string? directory) => DefaultDirectory = directory;
    public int AppearanceWindows { get; private set; }
    public void ShowAppearanceWindow(MainViewModel vm) => AppearanceWindows++;
    /// <summary>Simule la saisie d'un formulaire (valeurs posées par libellé) ; nul = formulaire annulé.</summary>
    public Action<IReadOnlyList<FormField>>? FormEdit { get; set; }
    public bool EditForm(string title, IReadOnlyList<FormField> fields, Func<string?> validate)
    {
        if (FormEdit == null) return false;
        foreach (var f in fields) f.Text = f.Get();
        FormEdit(fields);
        foreach (var f in fields) f.Set(f.Text);
        var error = validate();
        if (error != null) { Messages.Add("form: " + error); return false; }
        return true;
    }
    public static void Fill(IReadOnlyList<FormField> fields, string label, string value) => fields.Single(f => f.Label.StartsWith(label, StringComparison.Ordinal)).Text = value;
    public void UpdateJumpList(IEnumerable<string> recent) => JumpLists.Add(recent.ToArray());
    public void RegisterFileAssociation(string exePath)
    {
        if (AssociationFails) throw new UnauthorizedAccessException("refusé");
        Association = exePath;
    }
}

/// <summary>Presse-papiers en mémoire (aucun accès au presse-papiers Windows pendant les tests).</summary>
public sealed class FakeClipboard : LammeCAD.Application.Clipboard.IClipboardPort
{
    public byte[]? Data { get; set; }
    public string? PlainText { get; private set; }
    public bool Fails { get; set; }
    public bool Write(byte[] fragment, string text)
    {
        if (Fails) return false;
        Data = fragment; PlainText = text;
        return true;
    }
    public byte[]? Read() => Data;
}

/// <summary>Dossiers temporaires (réglages, interface, autosave, projets) et fabrique de <see cref="MainViewModel"/> sans écran.</summary>
public sealed class Rig : IDisposable
{
    private readonly List<MainViewModel> _vms = new();

    public Rig()
    {
        Root = Path.Combine(Path.GetTempPath(), "lammecad-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public string Settings => Path.Combine(Root, "settings");
    public string UiDir => Path.Combine(Root, "ui");
    public string Autosave => Path.Combine(Root, "autosave");
    public string Project(string name = "p.vcad") => Path.Combine(Root, name);

    /// <summary>Habillage de départ : « auto » = « classic » (les tests P17 visent les panneaux ancrés, la barre d'état et les onglets AvalonDock) ; la variable d'environnement <c>LAMMECAD_TEST_INTERFACE=epure</c> ne REJOUE PAS ces tests en épuré : une soixantaine échouent faute de ces éléments, seuls les scénarios de bout en bout y passent ; les vues du panneau volant ont leurs propres tests (<c>EpureReviewTests</c>) ; « epure » ; nul = premier lancement (aucun réglage enregistré).</summary>
    public MainViewModel Vm(FakeUi? ui = null, FakeClipboard? clipboard = null, TimeSpan? crossRefDebounce = null, string? interfaceMode = "auto")
    {
        if (interfaceMode == "auto") interfaceMode = Environment.GetEnvironmentVariable("LAMMECAD_TEST_INTERFACE") is "epure" ? "epure" : "classic";
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = Settings, UiSettingsDirectory = UiDir, InterfaceMode = interfaceMode, AutosaveDirectory = Autosave, LibraryDirectory = Path.Combine(Root, "lib"),
            Ui = ui ?? new FakeUi(), AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(Root, "assets-articles"), ArticleStartDirectory = Path.Combine(Root, "assets-articles-start"), CrossRefDebounce = crossRefDebounce ?? TimeSpan.Zero,
            Clipboard = clipboard ?? new FakeClipboard(), BlocksDirectory = Path.Combine(Root, "blocks"), MacrosDirectory = Path.Combine(Root, "macros"), SymbolsDirectory = Path.Combine(Root, "symbols"),
        });
        _vms.Add(vm);
        return vm;
    }

    public void Dispose()
    {
        foreach (var vm in _vms) vm.Shutdown();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
