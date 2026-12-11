using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de la liste des bases.</summary>
public sealed record SymbolBaseRow(string Id, string Name, string Detail, string Description, int Count, bool IsActive)
{
    public bool IsShipped => ProjectSymbolBases.IsShipped(Id);
    public bool IsProject => Id == SymbolBasesViewModel.ProjectId;
    public bool IsPersonal => Id == ProjectSymbolBases.Personal;
    public bool IsAvailable { get; init; } = true;
    public bool IsShared { get; init; }
    public bool IsWorking { get; init; }
    /// <summary>Vrai si des symboles peuvent y être enregistrés, copiés ou supprimés.</summary>
    public bool CanWrite => !IsShipped && !IsProject && IsAvailable;
    /// <summary>Vrai si la base peut être renommée ou retirée.</summary>
    public bool CanManage => !IsShipped && !IsProject && !IsPersonal;
}

/// <summary>Élément affiché : contenu d'une base, ou écart entre deux bases (<see cref="State"/> renseigné).</summary>
public sealed class BaseSymbolRow
{
    private readonly Func<ImageSource?> _thumbnail;
    public BaseSymbolRow(BaseItem item, BaseContentKind kind, string state, Func<ImageSource?> thumbnail)
    {
        Item = item; State = state; _thumbnail = thumbnail;
        Detail = kind != BaseContentKind.Symbols ? string.Join(" · ", new[] { item.Category, item.Words }.Where(t => t.Length > 0))
            : item.Category.Length > 0 ? item.Category + " · " + item.Key : item.Key;
    }
    public BaseItem Item { get; }
    public string Key => Item.Key;
    public string Name => Item.Name;
    public string Detail { get; }
    public string State { get; }
    public ImageSource? Thumbnail => _thumbnail();
}

/// <summary>
/// « Bases de symboles » : activer une base pour le projet, fixer la priorité, choisir la base de travail, créer, partager, comparer et copier des
/// symboles, blocs et macros d'une base à l'autre. Chaque action s'applique aussitôt ; <see cref="Status"/> dit ce qui a été fait ou pourquoi c'est refusé.
/// </summary>
public sealed class SymbolBasesViewModel : ObservableObject
{
    /// <summary>Pseudo-base : symboles enregistrés dans le projet ouvert.</summary>
    public const string ProjectId = "projet";

    private readonly MainViewModel _main;
    private string _selected, _search = "", _status = "";
    private string? _compareWith;
    private BaseContentKind _kind;
    private readonly Dictionary<(string Base, BaseContentKind Kind, string Key), ImageSource?> _thumbs = new();

    public SymbolBasesViewModel(MainViewModel main)
    {
        _main = main ?? throw new ArgumentNullException(nameof(main));
        _selected = main.WorkingBase.Id;
        Refresh();
    }

    public MainViewModel Main => _main;
    public IReadOnlyList<SymbolBaseRow> Rows { get; private set; } = Array.Empty<SymbolBaseRow>();
    public IReadOnlyList<BaseSymbolRow> Symbols { get; private set; } = Array.Empty<BaseSymbolRow>();
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Listes reconstruites.</summary>
    public event Action? Changed;

    public SymbolBaseRow Selected => Rows.FirstOrDefault(r => r.Id == _selected) ?? Rows[0];

    public void Select(string id)
    {
        if (id == _selected || Rows.All(r => r.Id != id)) return;
        _selected = id;
        _compareWith = null;
        Refresh();
    }

    /// <summary>Type de contenu affiché : symboles, blocs ou macros.</summary>
    public BaseContentKind Kind
    {
        get => _kind;
        set
        {
            if (!SetProperty(ref _kind, value)) return;
            _compareWith = null;
            Refresh();
        }
    }

    public string Search
    {
        get => _search;
        set { if (SetProperty(ref _search, value ?? "")) Refresh(); }
    }

    /// <summary>Base comparée à la base choisie, ou nul.</summary>
    public SymbolBaseRow? ComparedWith => _compareWith == null ? null : Rows.FirstOrDefault(r => r.Id == _compareWith);

    public bool HasMissing => _main.MissingBases().Count > 0;
    public string MissingText => HasMissing ? Text.Format("bases.missing", string.Join(", ", _main.MissingBases().Select(m => m.Name.Length > 0 ? m.Name : m.Id))) : "";
    public int Outdated => _main.OutdatedSymbols().Count;

    /// <summary>Bases où copier des symboles, sauf la base choisie.</summary>
    public IReadOnlyList<SymbolBaseRow> Targets => Rows.Where(r => r.CanWrite && r.Id != Selected.Id).ToList();

    // ---------- listes ----------

    public void Refresh()
    {
        _thumbs.Clear();
        var active = _main.ActiveBases().Select(b => b.Id).ToList();
        var working = _main.WorkingBase.Id;
        var byStandard = _main.ShippedCatalog.All.GroupBy(d => d.Standard).ToDictionary(g => g.Key, g => g.Count());
        var rows = new List<SymbolBaseRow>();
        foreach (var s in ProjectSymbolBases.Standards)
        {
            var id = ProjectSymbolBases.ShippedId(s);
            int symbols = byStandard.GetValueOrDefault(s), macros = s == SymbolStandard.Iec ? BaseShelf.Starters.List().Count : 0;
            rows.Add(new SymbolBaseRow(id, MainViewModel.ShippedBaseName(s), Counts(symbols, 0, macros) + " · " + Text.Get("bases.detail.shipped"), Text.Get("bases.shipped.desc"),
                Pick(symbols, 0, macros), active.Contains(id)));
        }
        foreach (var b in _main.UserBases)
        {
            int symbols = 0, blocks = 0, macros = 0;
            if (b.IsAvailable) (symbols, blocks, macros) = (_main.SymbolBases.Store(b).List().Count, _main.BlocksOf(b).List().Count, _main.MacrosOf(b).List().Count);
            var detail = !b.IsAvailable ? Text.Get("bases.detail.offline") : Counts(symbols, blocks, macros);
            if (b.IsAvailable && b.IsShared) detail += " · " + Text.Get("bases.detail.shared");
            if (b.Id == working) detail += " · " + Text.Get("bases.detail.working");
            rows.Add(new SymbolBaseRow(b.Id, b.Name, detail, b.Description, Pick(symbols, blocks, macros), active.Contains(b.Id)) { IsAvailable = b.IsAvailable, IsShared = b.IsShared, IsWorking = b.Id == working });
        }
        // actives d'abord, dans l'ordre de priorité du projet
        rows = rows.OrderBy(r => active.IndexOf(r.Id) is var i && i < 0 ? int.MaxValue : i).ToList();
        int embedded = _main.Doc.All<EmbeddedSymbol>().Count(), inProject = _main.ProjectMacros.List().Count;
        rows.Add(new SymbolBaseRow(ProjectId, Text.Get("bases.project"), Counts(embedded, 0, inProject), Text.Get("bases.project.desc"), Pick(embedded, 0, inProject), true));
        Rows = rows;
        Symbols = BuildSymbols();
        OnPropertyChanged(nameof(Selected));
        Changed?.Invoke();
    }

    private int Pick(int symbols, int blocks, int macros) => _kind switch { BaseContentKind.Blocks => blocks, BaseContentKind.Macros => macros, _ => symbols };

    /// <summary>« 12 symboles · 3 blocs · 2 macros » : les types absents ne sont pas cités, sauf si la base est vide.</summary>
    private static string Counts(int symbols, int blocks, int macros)
    {
        var parts = new List<string>();
        if (symbols > 0 || blocks + macros == 0) parts.Add(Text.Format("bases.count.symbols", symbols));
        if (blocks > 0) parts.Add(Text.Format("bases.count.blocks", blocks));
        if (macros > 0) parts.Add(Text.Format("bases.count.macros", macros));
        return string.Join(" · ", parts);
    }

    private BaseShelf ShelfOf(SymbolBaseRow row)
    {
        if (row.IsProject)
            return _kind switch
            {
                BaseContentKind.Symbols => BaseShelf.Of(() => _main.Doc.All<EmbeddedSymbol>().Select(e => e.Definition)),
                BaseContentKind.Macros => BaseShelf.Of(_main.ProjectMacros),
                _ => BaseShelf.Empty,
            };
        if (row.IsShipped)
            return _kind == BaseContentKind.Symbols ? BaseShelf.Of(() => _main.ShippedCatalog.All.Where(d => ProjectSymbolBases.ShippedId(d.Standard) == row.Id))
                : _kind == BaseContentKind.Macros && row.Id == ProjectSymbolBases.ShippedId(SymbolStandard.Iec) ? BaseShelf.Starters : BaseShelf.Empty;
        if (BaseOf(row) is not { } b) return BaseShelf.Empty;
        return _kind switch
        {
            BaseContentKind.Blocks => BaseShelf.Of(_main.BlocksOf(b)),
            BaseContentKind.Macros => BaseShelf.Of(_main.MacrosOf(b)),
            _ => BaseShelf.Of(_main.SymbolBases.Store(b), _main.ShippedCatalog),
        };
    }

    private SymbolBase? BaseOf(SymbolBaseRow row) => _main.UserBases.FirstOrDefault(b => b.Id == row.Id && b.IsAvailable);

    private List<BaseSymbolRow> BuildSymbols()
    {
        var mine = Selected;
        var left = ShelfOf(mine);
        IEnumerable<(BaseItem Item, SymbolBaseRow From, BaseShelf Shelf, string State)> source;
        if (ComparedWith is { } other)
        {
            var right = ShelfOf(other);
            source = SymbolBaseComparer.Compare(left.List(), right.List(), x => x.Key, (a, b) => BaseShelf.Same(left.Load(a.Key), right.Load(b.Key))).Select(d => d.Kind switch
            {
                SymbolBaseDifference.OnlyLeft => (d.Left!, mine, left, Text.Format("bases.diff.only", mine.Name)),
                SymbolBaseDifference.OnlyRight => (d.Right!, other, right, Text.Format("bases.diff.only", other.Name)),
                _ => (d.Left!, mine, left, Text.Get("bases.diff.changed")),
            });
        }
        else source = left.List().Select(x => (x, mine, left, ""));
        var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return source.Where(x => words.All(w => Has(x.Item.Name, w) || Has(x.Item.Key, w) || Has(x.Item.Category, w) || Has(x.Item.Words, w)))
            .OrderBy(x => x.Item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Item.Key, StringComparer.Ordinal)
            .Select(x => new BaseSymbolRow(x.Item, _kind, x.State, () => Thumb(x.From.Id, x.Item.Key, x.Shelf))).ToList();
    }

    private ImageSource? Thumb(string baseId, string key, BaseShelf shelf)
    {
        var id = (baseId, _kind, key);
        return _thumbs.TryGetValue(id, out var hit) ? hit : _thumbs[id] = BaseShelf.Draw(shelf.Load(key), _main);
    }

    private static bool Has(string text, string word) =>
        text.Length > 0 && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    internal static bool Match(SymbolDefinition d, string word) => Has(d.Name, word) || Has(d.Key, word) || Has(d.Category, word) || d.Keywords.Any(k => Has(k, word));

    private bool Done(string? error, string success)
    {
        if (error != null) _main.ReloadSymbolBases();
        Refresh();
        Status = error ?? success;
        return error == null;
    }

    // ---------- projet : bases actives ----------

    public bool SetActive(string id, bool active)
    {
        var ids = _main.ActiveBases().Select(b => b.Id).Where(i => i != id).ToList();
        if (active) ids.Add(id);
        var name = Rows.FirstOrDefault(r => r.Id == id)?.Name ?? id;
        return Done(_main.SetActiveBases(ids), Text.Format(active ? "bases.done.on" : "bases.done.off", name));
    }

    /// <summary>Monte (−1) ou descend (+1) une base active : à clé égale, la plus haute l'emporte.</summary>
    public bool Move(string id, int delta)
    {
        var ids = _main.ActiveBases().Select(b => b.Id).ToList();
        int i = ids.IndexOf(id), j = i + delta;
        if (i < 0 || j < 0 || j >= ids.Count) return false;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        return Done(_main.SetActiveBases(ids), Text.Get("bases.done.order"));
    }

    public void UseForNewProjects() { _main.UseBasesForNewProjects(); Status = Text.Get("bases.default.done"); }

    public void UpdateProject() { _main.UpdateProjectSymbols(); Refresh(); }

    // ---------- gestion des bases ----------

    public bool SetWorking(string id)
    {
        if (Rows.FirstOrDefault(r => r.Id == id) is not { CanWrite: true } row) return false;
        if (!row.IsActive && !SetActive(id, true)) return false;
        _main.SetWorkingBase(id);
        return Done(null, Text.Format("bases.done.working", row.Name));
    }

    /// <summary>Crée une base, l'active dans le projet et en fait la base de travail.</summary>
    public bool Create(string? name = null)
    {
        name ??= _main.Ui.PromptText(Text.Get("bases.new"), Text.Get("bases.name"));
        if (name == null) return false;
        var r = _main.SymbolBases.Create(name);
        return r.IsOk ? Adopt(r.Value!, Text.Format("bases.done.created", r.Value!.Name)) : Done(r.Error, "");
    }

    /// <summary>Ajoute un dossier partagé (lecteur réseau, dossier synchronisé) ; un dossier sans base en devient une.</summary>
    public bool Link(string? folder = null)
    {
        folder ??= _main.Ui.PickFolder(Text.Get("bases.link"));
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var r = _main.SymbolBases.Link(folder);
        if (!r.IsOk) return Done(r.Error, "");
        _main.Settings.SymbolBaseFolders.Add(r.Value!.Directory);
        _main.SaveSettingsNow();
        return Adopt(r.Value!, Text.Format("bases.done.linked", r.Value!.Name));
    }

    private bool Adopt(SymbolBase b, string message)
    {
        _main.ReloadSymbolBases();
        _selected = b.Id;
        _compareWith = null;
        Refresh();
        if (!SetActive(b.Id, true)) return false;
        _main.SetWorkingBase(b.Id);
        return Done(null, message);
    }

    public bool Rename(string? name = null)
    {
        var row = Selected;
        if (!row.CanManage) return Done(Text.Get("bases.err.fixed"), "");
        name ??= _main.Ui.PromptText(Text.Get("bases.rename"), Text.Get("bases.name"), row.Name);
        if (name == null) return false;
        var err = _main.SymbolBases.Update(row.Id, name, row.Description);
        _main.ReloadSymbolBases();
        return Done(err, Text.Format("bases.done.renamed", name));
    }

    /// <summary>Retire la base choisie ; les symboles utilisés restent dans le projet et les fichiers ne sont pas effacés.</summary>
    public bool Remove()
    {
        var row = Selected;
        if (!row.CanManage) return Done(Text.Get("bases.err.fixed"), "");
        if (!_main.Ui.AskYesNo(Text.Format(row.IsShared ? "bases.remove.shared" : "bases.remove.local", row.Name, row.Count), warning: true)) return false;
        // d'abord hors du projet : ses symboles utilisés y sont copiés avant que la base disparaisse
        if (row.IsActive && row.IsAvailable && _main.SetActiveBases(_main.ActiveBases().Select(b => b.Id).Where(i => i != row.Id)) is { } no) return Done(no, "");
        var b = _main.UserBases.First(x => x.Id == row.Id);
        if (_main.SymbolBases.Remove(b.Id) is { } err) return Done(err, "");
        if (b.IsShared)
        {
            _main.Settings.SymbolBaseFolders.RemoveAll(f => string.Equals(f, b.Directory, StringComparison.OrdinalIgnoreCase));
            _main.SaveSettingsNow();
        }
        _main.ReloadSymbolBases();
        _selected = _main.WorkingBase.Id;
        _compareWith = null;
        return Done(null, Text.Format("bases.done.removed", row.Name));
    }

    private string Filter => Text.Get(_kind switch { BaseContentKind.Blocks => "p14.l4c.filter", BaseContentKind.Macros => "p20.filter", _ => "symed.filter" });

    public bool Import(string? path = null)
    {
        if (Selected is not { CanWrite: true } row || ShelfOf(row).Import is not { } import) return Done(Text.Get("bases.err.fixed"), "");
        path ??= _main.Ui.PickOpenFile(Filter, Text.Get("bases.import"));
        if (string.IsNullOrEmpty(path)) return false;
        var (count, error) = import(path);
        if (error == null) _main.RefreshUserSymbols();
        return Done(error, Text.Format("bases.done.imported", count, Path.GetFileName(path)));
    }

    /// <summary>Symboles : un seul fichier. Blocs et macros : un fichier par élément dans le dossier choisi (question unique avant d'en remplacer).</summary>
    public bool Export(string? path = null)
    {
        if (Selected is not { IsShipped: false } row) return Done(Text.Get("bases.err.fixed"), "");
        var shelf = ShelfOf(row);
        var items = shelf.List();
        if (items.Count == 0) return Done(Text.Get("bases.export.none"), "");
        if (_kind == BaseContentKind.Symbols)
        {
            path ??= _main.Ui.PickSaveFile(Filter, Text.Get("symed.export.title"), UserSymbolStore.BatchExtension, NewProjectForm.FileNameOf(row.Name));
            if (string.IsNullOrEmpty(path)) return false;
            var symbols = items.Select(i => shelf.Load(i.Key)).OfType<SymbolDefinition>().ToList();
            return Done(_main.SymbolBases.Store(_main.UserBases[0]).ExportBatch(symbols, path), Text.Format("bases.done.exported", symbols.Count, Path.GetFileName(path)));
        }
        if (shelf.ExportFile is not { } export) return Done(Text.Get("bases.err.fixed"), "");
        path ??= _main.Ui.PickFolder(Text.Get("bases.export.folder"));
        if (string.IsNullOrEmpty(path)) return false;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = items.Select(i =>
        {
            var stem = NewProjectForm.FileNameOf(i.Name);
            var name = stem;
            for (int n = 2; !used.Add(name); n++) name = stem + " " + n;   // deux noms différents peuvent donner le même nom de fichier
            return (i.Key, File: Path.Combine(path, name + BaseShelf.ExtensionOf(_kind)));
        }).ToList();
        int present = files.Count(f => File.Exists(f.File));
        if (present > 0 && !_main.Ui.AskYesNo(Text.Format("bases.export.replace", present), warning: true)) return false;
        foreach (var f in files) if (export(f.Key, f.File) is { } err) return Done(err, "");
        return Done(null, Text.Format("bases.done.exported", files.Count, path));
    }

    // ---------- éléments ----------

    /// <summary>
    /// Copie des éléments de la base choisie (ou, en comparaison, de la base où ils existent) vers <paramref name="targetId"/>. Un symbole livré
    /// est copié sous une clé <c>user.*</c> ; un bloc ou une macro emporte les symboles utilisateur qui lui manqueraient. Question unique avant de
    /// remplacer des éléments déjà présents et différents.
    /// </summary>
    public bool CopyTo(string targetId, IReadOnlyList<string> keys, bool move = false)
    {
        if (Rows.FirstOrDefault(r => r.Id == targetId) is not { CanWrite: true } target || BaseOf(target) is not { } into || ShelfOf(target) is not { Save: { } save } to)
            return Done(Text.Get("bases.err.fixed"), "");
        var from = ComparedWith != null && targetId == Selected.Id ? ComparedWith : Selected;
        var shelf = ShelfOf(from);
        var existing = to.List().Select(i => i.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = new List<(string Key, object Value)>();
        foreach (var k in keys)
        {
            if (shelf.Load(k) is not { } value) continue;
            if (from.IsShipped && value is SymbolDefinition d) { var copy = UserSymbolFactory.Copy(d, existing.Contains); chosen.Add((copy.Key, copy)); }
            else chosen.Add((k, value));
        }
        var same = chosen.Where(x => existing.Contains(x.Key) && BaseShelf.Same(to.Load(x.Key), x.Value)).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int conflicts = chosen.Count(x => existing.Contains(x.Key) && !same.Contains(x.Key));
        if (conflicts > 0 && !_main.Ui.AskYesNo(Text.Format("bases.copy.replace", conflicts, target.Name), warning: true)) return false;
        // symboles d'un bloc ou d'une macro : d'abord ceux de la base d'origine, sinon ceux du projet
        var own = BaseOf(from) is { } source ? _main.SymbolBases.Store(source).List() : Array.Empty<SymbolDefinition>();
        SymbolDefinition? Find(string key) => own.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase)) ?? _main.Catalog.Find(key);
        string? error = null;
        int n = 0;
        foreach (var x in chosen)
        {
            if (BaseShelf.FragmentOf(x.Value) is { } fragment && (error = _main.CarrySymbols(fragment, into, Find)) != null) break;
            if (same.Contains(x.Key)) continue;
            if ((error = save(x.Value, existing.Contains(x.Key))) != null) break;
            n++;
        }
        // déplacement : l'original n'est supprimé qu'une fois la copie écrite
        if (move && error == null && from.CanWrite && shelf.Delete is { } delete)
            foreach (var x in chosen) if ((error = delete(x.Key)) != null) break;
        _main.RefreshUserSymbols();
        return Done(error, Text.Format(move ? "bases.done.moved" : "bases.done.copied", move ? chosen.Count : n, target.Name));
    }

    /// <summary>Supprime des éléments de la base ; les symboles que le projet ouvert utilise y sont d'abord copiés.</summary>
    public bool Delete(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0) return false;
        if (Selected is not { CanWrite: true } row || ShelfOf(row).Delete is not { } delete) return Done(Text.Get("bases.err.fixed"), "");
        if (!_main.Ui.AskYesNo(Text.Format(_kind == BaseContentKind.Symbols ? "bases.delete.ask" : "bases.delete.ask.items", keys.Count, row.Name), warning: true)) return false;
        if (_kind == BaseContentKind.Symbols) _main.EmbedUserSymbols();
        string? error = null;
        foreach (var k in keys) if ((error = delete(k)) != null) break;
        _main.RefreshUserSymbols();
        return Done(error, Text.Format("bases.done.deleted", keys.Count));
    }

    /// <summary>Renomme un bloc ou une macro de la base choisie.</summary>
    public bool RenameItem(string key, string? name = null)
    {
        if (Selected is not { CanWrite: true } row || ShelfOf(row).Rename is not { } rename) return Done(Text.Get("bases.err.fixed"), "");
        name ??= _main.Ui.PromptText(Text.Get("bases.rename"), Text.Get("bases.item.name"), key);
        if (string.IsNullOrWhiteSpace(name)) return false;
        var error = rename(key, name.Trim());
        _main.NoteBaseContent();
        return Done(error, Text.Format("bases.done.item.renamed", name.Trim()));
    }

    public void Compare(string? otherId)
    {
        _compareWith = otherId == null || otherId == Selected.Id || Rows.All(r => r.Id != otherId) ? null : otherId;
        Refresh();
        Status = ComparedWith is { } o ? Symbols.Count == 0 ? Text.Format("bases.diff.none", o.Name) : Text.Format("bases.diff.count", Symbols.Count, o.Name) : "";
    }

    /// <summary>Pose l'élément sur le folio ; une base inactive est d'abord activée, ses symboles seraient sinon inconnus.</summary>
    public void Insert(string key)
    {
        if (!Selected.IsActive && !SetActive(Selected.Id, true)) return;
        if (_kind == BaseContentKind.Symbols) { _main.StartSymbolInsertion(key); return; }
        if (_main.ActiveFolio == null) { Done(Text.Get("bases.err.nofolio"), ""); return; }
        switch (ShelfOf(Selected).Load(key))
        {
            case LammeCAD.Domain.Blocks.Block b: _main.PlaceBlock(b); break;
            case LammeCAD.Domain.Macros.Macro m: _main.PlaceMacro(m); break;
            default: Done(Text.Format("bases.err.unreadable", key), ""); break;
        }
    }

    /// <summary>Ouvre l'éditeur : le symbole lui-même s'il est d'une base active de l'utilisateur, sinon une copie.</summary>
    public void Edit(string key) => _main.Registry.Execute(Selected.CanWrite && Selected.IsActive && _main.IsUserSymbol(key) ? "symbol.editor.edit" : "symbol.editor.copy", key);
}

/// <summary>Proposition du choix de symbole.</summary>
public sealed class SymbolPickRow
{
    private readonly Func<SymbolDefinition, ImageSource?> _thumbnail;
    public SymbolPickRow(SymbolDefinition symbol, bool compatible, Func<SymbolDefinition, ImageSource?> thumbnail) { Symbol = symbol; IsCompatible = compatible; _thumbnail = thumbnail; }
    public SymbolDefinition Symbol { get; }
    public bool IsCompatible { get; }
    public string Key => Symbol.Key;
    public string Name => Symbol.Name.Length > 0 ? Symbol.Name : Symbol.Key;
    public string Detail => Symbol.Category + (IsCompatible ? "" : " · " + Text.Get("bases.pick.pins"));
    public ImageSource? Thumbnail => _thumbnail(Symbol);
}

/// <summary>
/// Choix d'un symbole par son dessin. Pour un remplacement, les symboles qui gardent toutes les broches raccordées viennent d'abord, les plus
/// proches (même rôle, même catégorie) en tête.
/// </summary>
public sealed class SymbolPickerViewModel : ObservableObject
{
    public const int MaxResults = 300;
    private readonly MainViewModel _main;
    private readonly IReadOnlySet<string> _pins;
    private string _search = "";
    private bool _compatibleOnly = true;
    private SymbolPickRow? _selected;

    public SymbolPickerViewModel(MainViewModel main, SymbolInstance? replaced = null)
    {
        _main = main ?? throw new ArgumentNullException(nameof(main));
        Current = replaced == null ? null : main.Catalog.Find(replaced.SymbolKey);
        _pins = replaced == null ? new HashSet<string>() : SymbolReplace.ConnectedPins(main.Doc.Entities, main.Catalog, replaced);
        Refresh();
    }

    /// <summary>Symbole à remplacer, ou nul.</summary>
    public SymbolDefinition? Current { get; }
    public string Title => Current == null ? Text.Get("bases.pick.title") : Text.Format("bases.pick.replace", Current.Name.Length > 0 ? Current.Name : Current.Key);
    public IReadOnlyList<SymbolPickRow> Results { get; private set; } = Array.Empty<SymbolPickRow>();
    public string Status { get; private set; } = "";

    public string Search { get => _search; set { if (SetProperty(ref _search, value ?? "")) Refresh(); } }

    /// <summary>Ne proposer que les symboles qui gardent toutes les broches raccordées.</summary>
    public bool CompatibleOnly { get => _compatibleOnly; set { if (SetProperty(ref _compatibleOnly, value)) Refresh(); } }

    public SymbolPickRow? Selected { get => _selected; set => SetProperty(ref _selected, value); }

    /// <summary>Broches présentes d'un seul côté : 0 = même brochage (un 3P est proposé en premier pour un 3P).</summary>
    private static int PinDistance(SymbolDefinition a, SymbolDefinition b) =>
        a.ConnectionPoints.Count(p => b.Pin(p.Id) == null) + b.ConnectionPoints.Count(p => a.Pin(p.Id) == null);

    private void Refresh()
    {
        var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var all = _main.VisibleSymbols.All.Where(d => d.Key != Current?.Key && words.All(w => SymbolBasesViewModel.Match(d, w)))
            .Select(d => (Symbol: d, Ok: _pins.All(p => d.Pin(p) != null))).Where(x => x.Ok || !_compatibleOnly).ToList();
        Results = all.OrderBy(x => x.Ok ? 0 : 1)
            .ThenBy(x => Current != null && x.Symbol.Role == Current.Role ? 0 : 1)
            .ThenBy(x => Current == null ? 0 : PinDistance(Current, x.Symbol))
            .ThenBy(x => Current != null && x.Symbol.Category == Current.Category ? 0 : 1)
            .ThenBy(x => Current != null && x.Symbol.Standard == Current.Standard ? 0 : 1)
            .ThenBy(x => x.Symbol.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxResults).Select(x => new SymbolPickRow(x.Symbol, x.Ok, _main.SymbolThumbnail)).ToList();
        Selected = Results.FirstOrDefault();
        Status = all.Count > MaxResults ? Text.Format("bases.pick.more", MaxResults, all.Count) : Text.Format("bases.pick.count", all.Count);
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(Status));
    }
}
