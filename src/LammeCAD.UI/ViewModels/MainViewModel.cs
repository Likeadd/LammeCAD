using LammeCAD.Application.Localization;
using LammeCAD.Application.Appearance;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Revisions;
using LammeCAD.Application.Scene;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Diagnostics;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Dossiers et services de la fenêtre principale. Tous nuls = production (profil utilisateur, boîtes de dialogue WPF, minuterie d'autosave) ;
/// les tests fournissent des dossiers temporaires, une doublure de <see cref="IUiServices"/> et désactivent minuterie et bibliothèque.
/// </summary>
public sealed record MainViewModelOptions
{
    public string? SettingsDirectory { get; init; }
    /// <summary>Dossier du journal d'événements (<c>events.log</c>) ; nul : celui des réglages s'il est donné, sinon aucun journal persistant.</summary>
    public string? EventLogDirectory { get; init; }
    public string? UiSettingsDirectory { get; init; }
    /// <summary>Habillage (<c>epure</c> ou <c>classic</c>) quand <c>ui.json</c> n'en enregistre aucun, sans rien écrire (tests) ; nul = premier lancement : « épuré ».</summary>
    public string? InterfaceMode { get; init; }
    public string? AutosaveDirectory { get; init; }
    public string? LibraryDirectory { get; init; }
    /// <summary>Dossier des modèles de projet (nul : %APPDATA%\LammeCAD\templates).</summary>
    public string? TemplatesDirectory { get; init; }
    public IUiServices? Ui { get; init; }
    public bool AutosaveTimer { get; init; } = true;
    public bool LoadLibrary { get; init; } = true;
    /// <summary>Base d'articles : ouverture / proposition de la base de démonstration au démarrage (faux dans les tests).</summary>
    public bool LoadArticles { get; init; } = true;
    /// <summary>Recherche automatique de mise à jour au démarrage (vrai pour l'application ; faux par défaut : aucun accès réseau dans les tests).</summary>
    public bool CheckUpdatesAtStartup { get; init; }
    /// <summary>Dossier des JSON de la base de démonstration (nul : assets/articles à côté de l'exe).</summary>
    public string? ArticleAssetsDirectory { get; init; }
    /// <summary>Dossier des JSON de la base de départ (livrée vide ; nul : assets/articles-start à côté de l'exe).</summary>
    public string? ArticleStartDirectory { get; init; }
    /// <summary>Dossier du catalogue de matériel livré (nul : assets/articles-catalogue à côté de l'exe, sauf si <see cref="ArticleStartDirectory"/> est imposé).</summary>
    public string? ArticleCatalogueDirectory { get; init; }
    /// <summary>Anti-rebond du recalcul des renvois croisés (nul : 150 ms ; zéro : synchrone, pour les tests).</summary>
    public TimeSpan? CrossRefDebounce { get; init; }
    /// <summary>Dossier des extensions déclaratives (nul : %LOCALAPPDATA%\LammeCAD\plugins).</summary>
    public string? PluginsDirectory { get; init; }
    /// <summary>Réglages Windows pour le thème « système » (nul : lecture réelle ; injectable pour les tests).</summary>
    public Func<SystemThemeInfo>? SystemTheme { get; init; }
    /// <summary>Presse-papiers (nul : presse-papiers Windows ; doublure dans les tests).</summary>
    public LammeCAD.Application.Clipboard.IClipboardPort? Clipboard { get; init; }
    /// <summary>Bibliothèque de blocs (nul : %APPDATA%\LammeCAD\blocks ; dossier temporaire dans les tests).</summary>
    public string? BlocksDirectory { get; init; }
    /// <summary>Bibliothèque de macros (nul : %APPDATA%\LammeCAD\macros ; dossier temporaire dans les tests).</summary>
    public string? MacrosDirectory { get; init; }
    /// <summary>Bibliothèque des symboles utilisateur (nul : %APPDATA%\LammeCAD\symbols ; dossier temporaire dans les tests).</summary>
    public string? SymbolsDirectory { get; init; }
}

/// <summary>Modèle de la fenêtre principale : projet courant, onglets de folio, commandes du registre, fichiers, anomalies.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static string FileFilter => Text.Get("x.filter.FileFilter");
    private readonly MainViewModelOptions _opt;
    private readonly AutosaveManager _autosave;
    private readonly List<string> _order = new();
    private readonly HashSet<string> _sepBefore = new();
    private readonly DispatcherTimer? _autosaveTimer;
    private string? _path;
    private ProjectFileLock? _lock;
    private bool _recovered;
    private AppearanceSettings _appearance;
    private ThemeMode _activeMode;
    private FolioViewModel? _active;
    private string _issueSummary = Text.Get("mainviewmodel.007");

    public MainViewModel() : this(new MainViewModelOptions { EventLogDirectory = AppSettings.DefaultDirectory, CheckUpdatesAtStartup = true }) { }

    public MainViewModel(MainViewModelOptions options)
    {
        _opt = options;
        Ui = options.Ui ?? new WpfUiServices();
        _autosave = new AutosaveManager(options.AutosaveDirectory);
        Settings = AppSettings.Load(options.SettingsDirectory);
        if ((options.EventLogDirectory ?? options.SettingsDirectory) is { } logDir) EventLog = new EventLogFile(logDir);
        UiPrefs = UiSettings.Load(options.UiSettingsDirectory);
        _appearance = UiPrefs.Appearance;
        ApplyThemeChoice();
        Cmd = new CommandSet(Registry);
        Chrome = new ChromeViewModel(this);
        Library = new LibraryViewModel();
        Properties = new PropertiesViewModel(this);
        // Ctrl+S et Ctrl+Z restent actifs depuis un champ de l'inspecteur : la saisie est appliquée avant
        Registry.Executing += id => { if (id is "file.save" or "file.save.as" or "edit.undo" or "edit.redo") Properties.CommitDraft(); };
        History = new HistoryViewModel(this);
        FolioListView = (ListCollectionView)new CollectionViewSource { Source = Folios }.View;
        FolioListView.SortDescriptions.Add(new SortDescription(nameof(FolioViewModel.Number), ListSortDirection.Ascending));
        FolioListView.Filter = o => o is FolioViewModel f && (_explorerFilter.Length == 0 || f.Title.Contains(_explorerFilter, StringComparison.CurrentCultureIgnoreCase));
        Components = new ComponentTreeViewModel(this);
        Trees = new ElectricalTreesViewModel(this);
        if (options.LoadLibrary) LoadPlcTemplates();
        Options.ShowGrid = UiPrefs.ShowGrid;
        Options.ShowRulers = UiPrefs.ShowRulers;
        LoadDrawPrefs();
        RegisterCommands();
        RegisterEditCommands();
        RegisterTaggingCommands();
        RegisterAspectCommands();
        RegisterElectricalCommands();
        RegisterExchangeCommands();
        RegisterPowerCommands();
        RegisterReportCommands();
        RegisterDossierCommands();
        RegisterLocationCommands();
        RegisterBreakerCommands();
        RegisterLayoutCommands();
        RegisterVerificationCommands();
        RegisterOutputCommands();
        RegisterDailyCommands();
        RegisterCableCommands();
        RegisterTerminalCommands();
        RegisterTerminalV6Commands();
        RegisterTerminalLinkCommands();
        RegisterConnectorCommands();
        RegisterPlcCommands();
        RegisterProjectCommands();
        RegisterTitleBlockCommands();
        RegisterFileCommands();
        RegisterCloudCommands();
        RegisterBlockCommands();
        RegisterMacroCommands();
        RegisterSymbolEditorCommands();
        RegisterSymbolBaseCommands();
        RegisterVariantCommands();
        RegisterLinkCommands();
        RegisterLayerCommands();
        RegisterDxfImportCommands();
        RegisterAppearanceCommands();
        RegisterRedesignCommands();
        RegisterKeyCommands();
        RegisterErgonomicCommands();
        RegisterGettingStartedCommands();
        RegisterSimpleCommands();
        RegisterSettingsCommands();
        if (Settings.ShortcutOverrides.Count > 0)
            Registry.LoadOverrides(Settings.ShortcutOverrides.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value)));
        Registry.Changed += (_, _) => { Settings.ShortcutOverrides = new Dictionary<string, string>(Registry.Overrides); SaveSettings(); MenusChanged?.Invoke(); };
        SetDocument(NewProjectDocument(), null, null, false);
        if (options.AutosaveTimer)
        {
            _autosaveTimer = new DispatcherTimer { Interval = AutosaveInterval };
            _autosaveTimer.Tick += async (_, _) => await AutosaveInBackgroundAsync();
            if (Settings.AutosaveEnabled) _autosaveTimer.Start();
        }
    }

    // ---------- état ----------

    public IUiServices Ui { get; }
    public CommandRegistry Registry { get; } = new();
    public CommandSet Cmd { get; }
    public AppSettings Settings { get; }
    public UiSettings UiPrefs { get; }

    /// <summary>Habillage « épuré » : rail, panneau volant, éléments flottants (spec 19).</summary>
    public ChromeViewModel Chrome { get; }

    /// <summary>Habillage imposé par les options à défaut de choix enregistré.</summary>
    internal string? InitialInterface => _opt.InterfaceMode;
    public SwitchableCatalog Catalog { get; } = new();
    public RenderOptions Options { get; } = new();
    public LibraryViewModel Library { get; }
    public PropertiesViewModel Properties { get; }
    public HistoryViewModel History { get; }

    /// <summary>Vue des folios de l'explorateur (indépendante de celle des onglets de documents) : tri par numéro, filtre par titre.</summary>
    public ListCollectionView FolioListView { get; }
    private string _explorerFilter = "";
    public string ExplorerFilter { get => _explorerFilter; set { if (SetProperty(ref _explorerFilter, value ?? "")) FolioListView.Refresh(); } }

    /// <summary>Texte de la barre d'état : chemin du projet, ou mention « non enregistré ».</summary>
    public string ProjectPathText => _path ?? Text.Get("mainwindowui.033");
    public string SelectionText => Text.Format("mainwindowui.034", _active?.Selection.Count ?? 0);
    public ObservableCollection<FolioViewModel> Folios { get; } = new();
    public ObservableCollection<string> Results { get; } = new();

    /// <summary>Anomalies du moteur de potentiels (panneau Résultats) ; double-clic = <see cref="NavigateTo(IssueRow)"/>.</summary>
    public ObservableCollection<IssueRow> Issues { get; } = new();
    public string IssueSummary { get => _issueSummary; private set => SetProperty(ref _issueSummary, value); }

    public ProjectDocument Doc { get; private set; } = null!;
    public SceneIndex Index { get; private set; } = null!;
    public Snapper Snapper { get; private set; } = null!;
    public PotentialService Potentials { get; private set; } = null!;

    /// <summary>Chemin du projet courant, nul s'il n'a jamais été enregistré.</summary>
    public string? CurrentPath => _path;

    /// <summary>Fenêtre propriétaire des boîtes de dialogue (sans effet avec une doublure de <see cref="IUiServices"/>).</summary>
    public Window? Owner { get => (Ui as WpfUiServices)?.Owner; set { if (Ui is WpfUiServices w) w.Owner = value; } }

    public event Action<FolioViewModel>? ActivateRequested;
    public event Action? ExitRequested;
    public event Action? ThemeChanged;
    public event Action? MenusChanged;

    /// <summary>Thème choisi (peut être « système »).</summary>
    public ThemeMode ThemeSetting => _appearance.Interface.Mode;
    /// <summary>Thème effectif (système résolu).</summary>
    public ThemeMode ActiveThemeMode => _activeMode;
    /// <summary>Vrai pour les thèmes à fond d'interface sombre (sombre, contraste élevé ; jamais le noir et blanc).</summary>
    public bool IsDark => InterfacePalettes.IsDark(_activeMode);
    public bool IsHighContrast => _activeMode == ThemeMode.HighContrast;
    /// <summary>Jetons d'interface effectifs (réglages d'apparence × thème effectif), convertis en ressources <c>Volt.*</c> par la fenêtre.</summary>
    public InterfaceTokens Tokens => AppearanceComposer.Tokens(_appearance, _activeMode);

    /// <summary>Mode « système » : relit les réglages Windows (thème des applications, contraste élevé) et, si le thème effectif change, applique la bascule à chaud (H6).</summary>
    public void RefreshSystemTheme()
    {
        if (_appearance.Interface.Mode != ThemeMode.System) return;
        var before = _activeMode;
        ApplyThemeChoice();
        if (_activeMode == before) return;
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsHighContrast));
        ThemeChanged?.Invoke();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    private void ApplyThemeChoice()
    {
        _activeMode = ThemeResolver.Resolve(_appearance.Interface.Mode, (_opt.SystemTheme ?? ThemeResolver.QuerySystem)());
        Options.Theme = FolioThemeMapper.ToTheme(AppearanceComposer.FolioSafe(_appearance, _activeMode));
    }
    public bool IsModified => Doc.IsDirty || Revisions.IsDirty || _recovered;

    public string Title => Text.Format("mainviewmodel.006", (IsModified ? "*" : ""), (_path != null ? Path.GetFileName(_path) : Doc.Info?.Name ?? "Sans titre")
        + (Doc.IsReadOnly ? " " + Text.Get("ro.title") : ""));

    public FolioViewModel? ActiveFolio
    {
        get => _active;
        set
        {
            if (ReferenceEquals(_active, value)) return;
            if (_active != null) _active.Selection.Changed -= OnSelectionChanged;
            _active = value;
            if (_active != null) _active.Selection.Changed += OnSelectionChanged;
            if (_active != null) OpenFolioTab(_active);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectionText));
            if (Power != null) NotifyCalcBanner();
            Properties.Refresh();
            if (value != null) ActivateRequested?.Invoke(value);
        }
    }

    private void OnSelectionChanged(object? s, EventArgs e) { Properties.ClearLogical(); Properties.Refresh(); OnPropertyChanged(nameof(SelectionText)); }

    public IReadOnlyList<string> MenuOrder => _order;
    public bool SeparatorBefore(string id) => _sepBefore.Contains(id);

    public const int MaxJournalLines = 2000;

    /// <summary>Journal d'événements persistant (nul : non configuré, par exemple en test sans dossier de réglages).</summary>
    public EventLogFile? EventLog { get; }

    public void Log(string message)
    {
        var now = DateTime.Now;
        EventLog?.Append(now, message);
        Results.Add($"{now:HH:mm:ss}  {message}");
        while (Results.Count > MaxJournalLines) Results.RemoveAt(0);
    }

    /// <summary>Retire un projet de la liste des récents (fichier déplacé ou supprimé) et enregistre la liste.</summary>
    internal void ForgetRecent(string path)
    {
        if (Settings.RecentProjects.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) == 0) return;
        SaveSettings();
        MenusChanged?.Invoke();
    }

    private void SaveSettings()
    {
        try { Settings.Save(_opt.SettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mainviewmodel.005") + ex.Message); }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ProjectPathText));
        OnPropertyChanged(nameof(ReadOnlyBannerVisibility));
        OnPropertyChanged(nameof(ReadOnlyBannerText));
        History?.Rebuild();
        _layersVm?.Rebuild();
        CommandManager.InvalidateRequerySuggested();
    }

    // ---------- document ----------

    private void SetDocument(ProjectDocument doc, string? path, ProjectFileLock? lk, bool recovered, RevisionLog? revisions = null)
    {
        ClearFolioTabs();   // avant la désactivation : le docking peut réactiver un onglet encore ouvert pendant les retraits
        ActiveFolio = null;
        foreach (var f in Folios) f.Dispose();
        Folios.Clear();
        if (Doc != null) Doc.Changed -= OnDocChanged;
        Index?.Dispose();
        if (Potentials != null) { Potentials.Updated -= OnPotentialsUpdated; Potentials.Dispose(); }
        if (CrossRefs != null) { CrossRefs.Updated -= OnCrossRefsUpdated; CrossRefs.Dispose(); }
        _lock?.Dispose();
        Doc = doc; _path = path; _lock = lk; _recovered = recovered; _readOnlyReason = null;
        // Symboles utilisateur embarqués dans le projet (revue P20 symed I3) : ils font foi pour ce projet, avant la création des services.
        if (doc.All<EmbeddedSymbol>().Any() || Catalog.Inner is LayeredSymbolCatalog) Catalog.Set(ComposeCatalog(ShippedCatalog));
        else NoteAppliedBases();
        if (Catalog.Inner is LayeredSymbolCatalog) Library.SetCatalog(VisibleSymbols);   // bases actives propres au projet
        ReportEmbeddedSymbols();
        Index = new SceneIndex(doc, Catalog);
        Snapper = new Snapper(doc, Index) { ObjectSnapEnabled = _objectSnap };
        Potentials = new PotentialService(doc, Catalog);
        Potentials.Updated += OnPotentialsUpdated;
        Tagging = new TaggingService(doc, Catalog, Potentials);
        CrossRefs = new CrossReferenceService(doc, Catalog, Potentials, _opt.CrossRefDebounce);
        CrossRefs.Updated += OnCrossRefsUpdated;
        CreateEditServices();
        CreateElectricalServices();
        CreateLayoutServices();
        CreateOutputServices();
        CreateVerificationServices(revisions ?? new RevisionLog());
        CreateDailyServices();
        doc.Changed += OnDocChanged;
        Trees.Rebuild();
        SyncFolios();
        RefreshIssues();
        RefreshCrossRefs();
        Refresh();
    }

    private void OnDocChanged(object? sender, DocumentChangedEventArgs e)
    {
        bool folioChange = e.Kind == ChangeKind.Load || e.Effective.Changes.Any(c => (c.After ?? c.Before) is Folio or ProjectInfo);
        if (folioChange) { SyncFolios(); RefreshIssues(); OnBasesDocChanged(); }
        OnElectricalDocChanged(e);
        OnLayoutDocChanged(e);
        OnVerificationDocChanged();
        StopSimulation();                          // la simulation porte sur un instantané : toute modification l'arrête
        OnLayersDocChanged(e);
        Properties.Refresh();
        GettingStarted.Refresh();
        Refresh();
    }

    private void OnPotentialsUpdated(object? sender, EventArgs e)
    {
        RefreshIssues();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Reconstruit la liste des anomalies et donne le résultat courant au rendu.</summary>
    private void RefreshIssues()
    {
        var result = Potentials.Result;
        Options.Potentials = result;
        Issues.Clear();
        foreach (var i in result.Issues)
            if (!LammeCAD.Application.Power.GeneratedContent.IsExcluded(Doc, i.Subject.Entity, i.FolioId)) Issues.Add(IssueRow.From(i, Doc, Catalog)); // calques gen.* : pas de double comptage
        IssueSummary = Text.Format("mainviewmodel.004", Issues.Count);
    }

    /// <summary>Navigation depuis le panneau Résultats : active le folio de l'entité, la sélectionne et la cadre. Faux si l'entité n'existe plus.</summary>
    public bool NavigateTo(IssueRow row) => NavigateTo(row.Target);

    /// <summary>Active le folio de l'entité, la sélectionne et la cadre. Faux si l'entité n'existe plus.</summary>
    public bool NavigateTo(EntityId target)
    {
        if (Doc.Get(target) is LayoutItem or LayoutDimension)
        {
            foreach (var f in Folios)
            {
                if (!Index.IsLayoutSource(f.FolioId, target)) continue;
                ActiveFolio = f;
                f.Selection.Set(new[] { target });
                f.ZoomToBounds(Index.BoundsIn(f.FolioId, target));
                return true;
            }
            return false;
        }
        if (Doc.Get<FolioEntity>(target) is not { } entity) return false;
        var folio = Folios.FirstOrDefault(f => f.FolioId == entity.FolioId);
        if (folio == null) return false;
        ActiveFolio = folio;
        folio.Selection.Set(new[] { entity.Id });
        folio.ZoomToEntity(entity.Id);
        return true;
    }

    private void SyncFolios()
    {
        var wanted = Doc.Folios.ToList();
        bool initial = OpenFolios.Count == 0;
        foreach (var vm in Folios.Where(v => wanted.All(f => f.Id != v.FolioId)).ToList()) { DropFolioTab(vm); _tabRecency.Remove(vm); Folios.Remove(vm); vm.Dispose(); }
        FolioViewModel? added = null;
        foreach (var f in wanted)
        {
            var vm = Folios.FirstOrDefault(v => v.FolioId == f.Id);
            if (vm != null) vm.Refresh(f);
            else
            {
                added = new FolioViewModel(this, f);
                Folios.Add(added);
                if (!initial || OpenFolios.Count < MaxFolioTabs) OpenFolioTab(added);   // nouveau folio = ouvert ; au chargement : les 30 premiers
            }
        }
        if (initial || _active == null || !Folios.Contains(_active)) ActiveFolio = Folios.FirstOrDefault();
        else if (added != null) ActiveFolio = added;
    }

    public string? PromptText(string label) => Ui.PromptText(Text.Get("mainviewmodel.003"), label);

    // ---------- bibliothèque ----------

    /// <summary>Installe un nouveau contenu de catalogue : index spatial et potentiels sont recalculés (le cache local en dépend, ADR-0004).</summary>
    public void UseCatalog(ISymbolCatalog catalog)
    {
        Catalog.Set(catalog);
        LayoutSvc.InvalidateCatalog();
        Index.SetCatalog(Catalog);
        Potentials.Recompute();
        CrossRefs.Recompute();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Recalcule potentiels et renvois puis redessine tous les folios ouverts (rien n'est écrit dans le projet).</summary>
    public void RefreshDisplay()
    {
        Potentials.Recompute();
        CrossRefs.Recompute();
        foreach (var f in Folios) f.RaiseRedraw();
        Log(Text.Format("view.refresh.done", Folios.Count));
    }

    public async Task LoadLibraryAsync()
    {
        try
        {
            var shipped = await Task.Run(() =>
            {
                var dir = _opt.LibraryDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD");
                Directory.CreateDirectory(dir);
                var vlib = Path.Combine(dir, "library.vlib");
                var assets = Path.Combine(AppContext.BaseDirectory, "assets");
                var symbols = Path.Combine(assets, "symbols");
                bool stale = Directory.Exists(symbols) && Directory.EnumerateFiles(symbols, "*.json", SearchOption.AllDirectories)
                    .Any(f => File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(vlib));
                if (!File.Exists(vlib) || stale) LibraryBuilder.Build(assets, vlib);
                return new SqliteSymbolCatalog(vlib);
            });
            // symboles utilisateur (spec 21) lus ici, sur le fil de l'interface : le journal des fichiers omis alimente le panneau Résultats
            var layered = ComposeCatalog(shipped);
            UseCatalog(layered);
            Library.SetCatalog(VisibleSymbols);
            Log(Text.Format("mainviewmodel.002", layered.Count));
        }
        catch (Exception ex)
        {
            Library.SetError(Text.Get("mainviewmodel.001") + ex.Message);
            Log(Text.Get("mainviewmodel.001") + ex.Message);
        }
    }
}
