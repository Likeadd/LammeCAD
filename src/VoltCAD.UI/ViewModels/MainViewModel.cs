using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using VoltCAD.Application;
using VoltCAD.Application.Commands;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Scene;
using VoltCAD.Application.Tools;
using VoltCAD.Domain.Entities;
using VoltCAD.Infrastructure.Libraries;
using VoltCAD.Infrastructure.Locking;
using VoltCAD.Infrastructure.Persistence;
using VoltCAD.Infrastructure.Recovery;
using VoltCAD.Infrastructure.Settings;
using VoltCAD.Rendering;

namespace VoltCAD.UI.ViewModels;

/// <summary>Modèle de la fenêtre principale : projet courant, onglets de folio, commandes du registre, fichiers.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const string FileFilter = "Projet VoltCAD (*.vcad)|*.vcad";
    private readonly AutosaveManager _autosave = new();
    private readonly List<string> _order = new();
    private readonly HashSet<string> _sepBefore = new();
    private readonly DispatcherTimer _autosaveTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private string? _path;
    private ProjectFileLock? _lock;
    private bool _recovered;
    private bool _dark;
    private FolioViewModel? _active;

    public MainViewModel()
    {
        Settings = AppSettings.Load();
        Cmd = new CommandSet(Registry);
        Library = new LibraryViewModel();
        Properties = new PropertiesViewModel(this);
        RegisterCommands();
        if (Settings.ShortcutOverrides.Count > 0)
            Registry.ImportShortcutProfile(JsonSerializer.Serialize(Settings.ShortcutOverrides));
        Registry.Changed += (_, _) => { Settings.ShortcutOverrides = new Dictionary<string, string>(Registry.Overrides); SaveSettings(); MenusChanged?.Invoke(); };
        SetDocument(ProjectDocument.CreateNew("Nouveau projet"), null, null, false);
        _autosaveTimer.Tick += (_, _) => AutosaveNow();
        _autosaveTimer.Start();
    }

    // ---------- état ----------

    public CommandRegistry Registry { get; } = new();
    public CommandSet Cmd { get; }
    public AppSettings Settings { get; }
    public SwitchableCatalog Catalog { get; } = new();
    public RenderOptions Options { get; } = new();
    public LibraryViewModel Library { get; }
    public PropertiesViewModel Properties { get; }
    public ObservableCollection<FolioViewModel> Folios { get; } = new();
    public ObservableCollection<string> Results { get; } = new();

    public ProjectDocument Doc { get; private set; } = null!;
    public SceneIndex Index { get; private set; } = null!;
    public Snapper Snapper { get; private set; } = null!;

    /// <summary>Fenêtre propriétaire des boîtes de dialogue.</summary>
    public Window? Owner { get; set; }

    public event Action<FolioViewModel>? ActivateRequested;
    public event Action? ExitRequested;
    public event Action? ThemeChanged;
    public event Action? MenusChanged;

    public bool IsDark => _dark;
    public bool IsModified => Doc.IsDirty || _recovered;

    public string Title => $"{(IsModified ? "*" : "")}{(_path != null ? Path.GetFileName(_path) : Doc.Info?.Name ?? "Sans titre")} — VoltCAD";

    public FolioViewModel? ActiveFolio
    {
        get => _active;
        set
        {
            if (ReferenceEquals(_active, value)) return;
            if (_active != null) _active.Selection.Changed -= OnSelectionChanged;
            _active = value;
            if (_active != null) _active.Selection.Changed += OnSelectionChanged;
            OnPropertyChanged();
            Properties.Refresh();
            if (value != null) ActivateRequested?.Invoke(value);
        }
    }

    private void OnSelectionChanged(object? s, EventArgs e) => Properties.Refresh();

    public IReadOnlyList<string> MenuOrder => _order;
    public bool SeparatorBefore(string id) => _sepBefore.Contains(id);

    public void Log(string message) => Results.Add($"{DateTime.Now:HH:mm:ss}  {message}");

    private void SaveSettings()
    {
        try { Settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Préférences non enregistrées : " + ex.Message); }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        CommandManager.InvalidateRequerySuggested();
    }

    // ---------- document ----------

    private void SetDocument(ProjectDocument doc, string? path, ProjectFileLock? lk, bool recovered)
    {
        foreach (var f in Folios) f.Dispose();
        Folios.Clear();
        ActiveFolio = null;
        if (Doc != null) Doc.Changed -= OnDocChanged;
        Index?.Dispose();
        _lock?.Dispose();
        Doc = doc; _path = path; _lock = lk; _recovered = recovered;
        Index = new SceneIndex(doc, Catalog);
        Snapper = new Snapper(doc, Index);
        doc.Changed += OnDocChanged;
        SyncFolios();
        Refresh();
    }

    private void OnDocChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind == ChangeKind.Load || e.Effective.Changes.Any(c => (c.After ?? c.Before) is Folio)) SyncFolios();
        Properties.Refresh();
        Refresh();
    }

    private void SyncFolios()
    {
        var wanted = Doc.Folios.ToList();
        foreach (var vm in Folios.Where(v => wanted.All(f => f.Id != v.FolioId)).ToList()) { Folios.Remove(vm); vm.Dispose(); }
        FolioViewModel? added = null;
        foreach (var f in wanted)
        {
            var vm = Folios.FirstOrDefault(v => v.FolioId == f.Id);
            if (vm != null) vm.Refresh(f);
            else { added = new FolioViewModel(this, f); Folios.Add(added); }
        }
        if (_active == null || !Folios.Contains(_active)) ActiveFolio = Folios.FirstOrDefault();
        else if (added != null) ActiveFolio = added;
    }

    public string? PromptText(string label) => PromptWindow.Ask(Owner, "Texte", label);

    // ---------- bibliothèque ----------

    public async Task LoadLibraryAsync()
    {
        try
        {
            var catalog = await Task.Run(() =>
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoltCAD");
                Directory.CreateDirectory(dir);
                var vlib = Path.Combine(dir, "library.vlib");
                var assets = Path.Combine(AppContext.BaseDirectory, "assets");
                var symbols = Path.Combine(assets, "symbols");
                bool stale = Directory.Exists(symbols) && Directory.EnumerateFiles(symbols, "*.json", SearchOption.AllDirectories)
                    .Any(f => File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(vlib));
                if (!File.Exists(vlib) || stale) LibraryBuilder.Build(assets, vlib);
                return new SqliteSymbolCatalog(vlib);
            });
            Catalog.Set(catalog);
            Index.SetCatalog(Catalog);
            Library.SetCatalog(catalog);
            foreach (var f in Folios) f.RaiseRedraw();
            Log($"Bibliothèque chargée : {catalog.Count} symboles.");
        }
        catch (Exception ex)
        {
            Library.SetError("Bibliothèque indisponible : " + ex.Message);
            Log("Bibliothèque indisponible : " + ex.Message);
        }
    }

}
