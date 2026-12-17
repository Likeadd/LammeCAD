using LammeCAD.Application.Units;
using LammeCAD.Application.Localization;
using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using Component = LammeCAD.Domain.Entities.Component;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Une ligne de l'inspecteur ; la saisie est appliquée par transaction par un délégué (retourne un message d'erreur ou nul).
/// Saisie refusée : le texte est conservé, l'erreur est exposée sous le champ et rien n'est écrit.
/// </summary>
public sealed class PropertyRow : ObservableObject, INotifyDataErrorInfo
{
    private Func<string, string?>? _apply;
    private string _committed;
    private string? _draft;
    private string? _error;
    private string _reason;

    public PropertyRow(string name, string text, Func<string, string?>? apply, string? reason = null)
    {
        Name = name;
        _committed = text;
        _apply = apply;
        _reason = apply != null ? "" : reason ?? Text_("inspector.ro.computed");
    }

    private static string Text_(string key) => LammeCAD.Application.Localization.Text.Get(key);

    public string Name { get; }
    public string SectionId { get; internal set; } = InspectorSectionIds.General;
    public bool ReadOnly => _apply == null;

    /// <summary>Motif d'une propriété non modifiable (vide si elle l'est).</summary>
    public string Reason => _reason;

    /// <summary>Valeur affichée ; l'écrire applique immédiatement.</summary>
    public string Text
    {
        get => _draft ?? _committed;
        set
        {
            if (_apply == null) return;
            if (value == _committed) { Revert(); return; }
            _draft = value;
            var error = _apply(value);
            if (error == null) { if (_draft == value) { _committed = value; _draft = null; } }
            else if (_draft == null) _draft = value;
            SetError(error);
            Changed();
        }
    }

    /// <summary>Texte du champ pendant la frappe : rien n'est appliqué avant <see cref="Commit"/>.</summary>
    public string Draft
    {
        get => Text;
        set
        {
            if (_apply == null || value == Text) return;
            _draft = value == _committed ? null : value;
            SetError(null);
            Changed();
        }
    }

    /// <summary>Vrai si une saisie attend d'être appliquée (une saisie refusée n'est pas rejouée).</summary>
    public bool HasPending => _draft != null && _error == null;

    public void Commit()
    {
        if (HasPending) Text = _draft!;
    }

    public void Revert()
    {
        _draft = null;
        SetError(null);
        Changed();
    }

    /// <summary>Reprend l'état d'une ligne reconstruite de la MÊME cible (le champ et le focus sont conservés).</summary>
    internal void Update(PropertyRow fresh)
    {
        _apply = fresh._apply;
        if (_reason != fresh._reason) { _reason = fresh._reason; OnPropertyChanged(nameof(Reason)); OnPropertyChanged(nameof(ReadOnly)); }
        if (_committed != fresh._committed || _apply == null)
        {
            _committed = fresh._committed;
            _draft = null;
            SetError(null);
            Changed();
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Draft));
    }

    // ---------- INotifyDataErrorInfo ----------

    public string Error => _error ?? "";
    public bool HasErrors => _error != null;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public IEnumerable GetErrors(string? propertyName) =>
        _error != null && propertyName is null or "" or nameof(Text) or nameof(Draft) ? new[] { _error } : Array.Empty<string>();

    private void SetError(string? error)
    {
        if (_error == error) return;
        _error = error;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasErrors));
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Draft)));
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Text)));
    }
}

/// <summary>
/// Inspecteur : entité(s) sélectionnée(s), objet logique ou folio courant, en sections. Les propriétés simples sont éditables par
/// réflexion sur le record ; toute écriture passe par une transaction.
/// </summary>
public sealed class PropertiesViewModel : ObservableObject
{
    private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly HashSet<string> Hidden = new() { "Id", "FolioId", "EqualityContract", "ComponentId", "StripId", "CableId", "PlcId", "ModuleId", "MateId", "From", "To", "Wire", "Symbol",
        // ADR-0023 (revue lot 1 M5) : modifiés par terminal.capacity et terminal.levels.naming, qui gardent les invariants
        "BridgeRanksLeft", "BridgeRanksRight", "MaxWiresPerSide", "FirstLevel", "LevelOrder" };
    private static readonly HashSet<string> Fixed = new() { "SymbolKey", "Kind" };
    /// <summary>Identifient un objet ou le placent : jamais communs à plusieurs objets.</summary>
    private static readonly HashSet<string> SingleOnly = new() { "Tag", "Number", "Position" };
    private static readonly string[] ManagedAttributes = { TagEngine.FunctionAttribute, TagEngine.LocationAttribute, TagEngine.LockedAttribute };

    private static readonly Dictionary<string, string> SectionOfProperty = BuildSections();

    private readonly MainViewModel _main;
    private readonly Dictionary<string, InspectorSection> _sections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _expanded = new(StringComparer.Ordinal);
    private string _header = Localized("panelvms.022");
    private string _search = "";
    private string _target = "";
    private bool _committing;
    private EntityId? _logical;

    public PropertiesViewModel(MainViewModel main) { _main = main; }

    private static string Localized(string key) => LammeCAD.Application.Localization.Text.Get(key);

    private static Dictionary<string, string> BuildSections()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Put(string section, params string[] names) { foreach (var n in names) map[n] = section; }
        Put(InspectorSectionIds.Tagging, "Tag", "Number", "NumberLocked", "FirstNumber", "Marking", "Index", "Channel", "Address", "AddressLocked");
        Put(InspectorSectionIds.Electrical, "CrossSection", "CoreCount", "HasProtectiveCore", "Reserved", "Signal", "WireType", "FunctionCode", "Gender");
        Put(InspectorSectionIds.Material, "ArticleRef", "Reference", "TemplateKey", "Manufacturer", "Family", "Designation");
        Put(InspectorSectionIds.Position, "Position", "Rotation", "Mirror", "Width", "Height", "Radius", "Length", "StartAngle", "SweepAngle", "Angle",
            "Anchor", "Columns", "Rows", "GridSpacing", "Order", "Rack", "Slot", "InputStart", "OutputStart", "Origin", "Scale");
        return map;
    }

    /// <summary>Toutes les lignes de la cible, dans l'ordre des sections.</summary>
    public ObservableCollection<PropertyRow> Rows { get; } = new();

    /// <summary>Sections non vides, dans l'ordre fixe.</summary>
    public ObservableCollection<InspectorSection> Sections { get; } = new();

    public string Header { get => _header; private set => SetProperty(ref _header, value); }

    /// <summary>Recherche sur le libellé et la valeur.</summary>
    public string SearchText
    {
        get => _search;
        set { if (SetProperty(ref _search, value ?? "")) ShowSections(); }
    }

    /// <summary>Affiche un objet logique (borne, âme, voie…) choisi dans l'explorateur ; un changement de sélection de folio le remplace.</summary>
    public void ShowLogical(EntityId id) { _logical = id; Refresh(); }

    public void ClearLogical() => _logical = null;

    private static bool IsLogical(Entity e) => e is TerminalStrip or Terminal or Cable or CableCore or PlcDevice or IoModule or IoPoint;

    public void Refresh()
    {
        if (_committing) return;
        var key = TargetKey();
        if (key != _target) CommitPending();
        var builder = new InspectorBuilder();
        Header = Describe(builder);
        var same = key == _target;
        _target = key;
        Apply(builder.Build(), same);
    }

    private string TargetKey()
    {
        if (_logical is { } lid) return "L:" + lid;
        var f = _main.ActiveFolio;
        if (f == null) return "";
        return f.Selection.Count == 0 ? "F:" + f.FolioId : "S:" + string.Join(",", f.Selection.Ids.Select(i => i.ToString()).Order(StringComparer.Ordinal));
    }

    /// <summary>Applique la saisie en attente sans changer de cible (avant enregistrement, annulation, rétablissement).</summary>
    internal void CommitDraft()
    {
        if (!Rows.Any(r => r.HasPending)) return;
        CommitPending();
        Refresh();
    }

    /// <summary>
    /// La cible change pendant une saisie : elle est appliquée à l'objet d'origine (les délégués le désignent par identifiant), jamais à la nouvelle.
    /// Sans folio actif (document en cours de remplacement) la saisie est abandonnée.
    /// </summary>
    private void CommitPending()
    {
        var pending = Rows.Where(r => r.HasPending).ToList();
        if (pending.Count == 0 || _main.ActiveFolio == null) return;
        _committing = true;
        try { foreach (var r in pending) r.Commit(); }
        finally { _committing = false; }
    }

    private void Apply(IReadOnlyList<PropertyRow> fresh, bool sameTarget)
    {
        if (sameTarget && fresh.Count == Rows.Count && fresh.Zip(Rows).All(p => p.First.Name == p.Second.Name && p.First.SectionId == p.Second.SectionId))
        {
            for (int i = 0; i < fresh.Count; i++) Rows[i].Update(fresh[i]);
        }
        else
        {
            Rows.Clear();
            foreach (var r in fresh) Rows.Add(r);
        }
        ShowSections();
    }

    private void ShowSections()
    {
        var wanted = new List<InspectorSection>();
        foreach (var id in InspectorSectionIds.Order)
        {
            var rows = Rows.Where(r => r.SectionId == id).ToList();
            if (rows.Count == 0) continue;
            if (!_sections.TryGetValue(id, out var section))
                _sections[id] = section = new InspectorSection(id, _expanded.GetValueOrDefault(id, InspectorSectionIds.OpenByDefault(id)), (s, v) => _expanded[s] = v);
            section.Show(rows, _search);
            if (section.VisibleRows.Count > 0) wanted.Add(section);   // section vide (ou sans résultat) masquée
        }
        if (Sections.SequenceEqual(wanted)) return;
        Sections.Clear();
        foreach (var s in wanted) Sections.Add(s);
    }

    // ---------- descripteurs ----------

    private string Describe(InspectorBuilder b)
    {
        if (_logical is { } lid)
        {
            if (_main.Doc.Get(lid) is { } le && IsLogical(le)) { AddEntity(b, le); return ElectricalIssueRow.Describe(lid, _main.Doc); }
            _logical = null;
        }
        var f = _main.ActiveFolio;
        if (f == null) return Localized("panelvms.021");
        if (f.Selection.Count > 1)
        {
            AddMultiple(b, f.Selection.Ids.Select(i => _main.Doc.Get(i)).Where(x => x != null).Select(x => x!).ToList());
            return LammeCAD.Application.Localization.Text.Format("panelvms.020", f.Selection.Count);
        }
        if (f.Selection.Count == 1)
        {
            if (_main.Doc.Get(f.Selection.Ids.First()) is not { } e) return "";
            AddEntity(b, e);
            return Title(e);
        }
        if (_main.Doc.Get<Folio>(f.FolioId) is { } folio) AddEntity(b, folio);
        return Localized("revisionwindow.006");
    }

    private bool IsLayerLocked(Entity e) =>
        e is FolioEntity fe && _main.Doc.All<LayerDefinition>().Any(d => d.Name == fe.Layer && d.Locked);

    private static IEnumerable<PropertyInfo> PropertiesOf(Entity e) =>
        e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => !Hidden.Contains(p.Name) && p.GetIndexParameters().Length == 0);

    private static bool IsSettable(PropertyInfo p) => p.SetMethod != null && !Fixed.Contains(p.Name) && IsEditable(p.PropertyType);

    private static string SectionOf(Entity e, string property) =>
        property == "Color" && e is Wire or CableCore ? InspectorSectionIds.Electrical
        : property == "Number" && e is Folio ? InspectorSectionIds.General
        : SectionOfProperty.GetValueOrDefault(property, InspectorSectionIds.General);

    private static string Shown(PropertyInfo p, string text) =>
        p.PropertyType.IsEnum && LammeCAD.Application.Localization.Text.Has($"enum.{p.PropertyType.Name}.{text}", LammeCAD.Application.Localization.Text.French)
            ? Localized($"enum.{p.PropertyType.Name}.{text}") : text;

    private void AddEntity(InspectorBuilder b, Entity e)
    {
        var locked = IsLayerLocked(e) ? Localized("inspector.ro.locked") : null;
        var doc = _main.Doc;
        foreach (var p in PropertiesOf(e))
        {
            if (p.PropertyType == typeof(ValueMap)) { AddAttributes(b, e, p, locked, ""); continue; }
            var text = Format(p.GetValue(e));
            if (text == null) continue;
            bool editable = locked == null && IsSettable(p);
            var id = e.Id; var prop = p;
            if (!IsSettable(p)) text = Shown(p, text);
            b.Add(SectionOf(e, p.Name), new PropertyRow(Label(p.Name), text, editable ? s => Edit(doc, id, prop, s) : null, locked ?? Localized("inspector.ro.na")));
        }
        switch (e)
        {
            case SymbolInstance sym: AddSymbolRows(b, sym, locked); break;
            case Wire w: AddWireRows(b, w); break;
            case Terminal or CableCore or IoPoint or Cable or TerminalStrip: AddLogicalRows(b, e); break;
        }
    }

    private void AddAttributes(InspectorBuilder b, Entity e, PropertyInfo p, string? locked, string suffix)
    {
        var map = (ValueMap)p.GetValue(e)!;
        var doc = _main.Doc;
        foreach (var kv in map.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (e is SymbolInstance or Component && ManagedAttributes.Contains(kv.Key)) continue;   // gérés par le repérage
            // libellés de broches propres à l'instance : lignes dédiées de la section Connexions (une clé de broche inconnue reste visible)
            if (e is SymbolInstance owner && kv.Key.StartsWith(PinLabelOverrides.Prefix, StringComparison.Ordinal)
                && _main.Catalog.Find(owner.SymbolKey)?.Pin(kv.Key[PinLabelOverrides.Prefix.Length..]) != null) continue;
            var id = e.Id; var key = kv.Key; var prop = p;
            b.Add(InspectorSectionIds.Attributes, new PropertyRow(key + suffix, kv.Value, locked != null ? null : s => Write(doc, key, () =>
            {
                var current = doc.Get(id) ?? throw Gone();
                var clone = (Entity)Clone.Invoke(current, null)!;
                prop.SetValue(clone, ((ValueMap)prop.GetValue(current)!).With(key, s));
                using var tx = doc.Begin(Localized("panelvms.002") + key);
                tx.Update(clone);
                tx.Commit();
            }), locked));
        }
    }

    /// <summary>Repère du composant (renommage propagé), verrou, fonction et localisation (IEC 81346), article, rôle, broches et dimensions.</summary>
    private void AddSymbolRows(InspectorBuilder b, SymbolInstance sym, string? locked)
    {
        var doc = _main.Doc;
        var comp = sym.ComponentId is { } cid ? doc.Get<Component>(cid) : null;
        string Attr(string key) =>
            comp != null && comp.Attributes.TryGetValue(key, out var c) ? c
            : sym.Attributes.TryGetValue(key, out var v) ? v : "";
        bool tagLocked = new[] { comp?.Attributes, sym.Attributes }.Any(a => a is { } m && m.TryGetValue(TagEngine.LockedAttribute, out var l)
            && (l.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || l.Trim() == "1"));

        void Tagging(string label, string value, string name, Action<string> change) =>
            b.Add(InspectorSectionIds.Tagging, new PropertyRow(label, value, locked != null ? null : t => Write(doc, name, () => change(t)), locked));

        Tagging(Localized("panelvms.009"), _main.TagOf(sym), Localized("panelvms.009"), t => _main.Tagging.RenameComponent(sym.Id, t));
        Tagging(Localized("panelvms.008"), tagLocked ? "true" : "false", Localized("panelvms.008"),
            t => _main.Tagging.SetLocked(new[] { sym.Id }, bool.Parse(t.Trim().ToLowerInvariant())));
        Tagging(Localized("panelvms.007"), Attr(TagEngine.FunctionAttribute), Localized("dialogs.002"), t => _main.Tagging.SetAspect(sym.Id, TagEngine.FunctionAttribute, t));
        Tagging(Localized("panelvms.006"), Attr(TagEngine.LocationAttribute), Localized("dialogs.001"), t => _main.Tagging.SetAspect(sym.Id, TagEngine.LocationAttribute, t));
        // localisation héritée (cadre de localisation, folio, projet) quand l'équipement n'en porte pas : affichée en lecture seule
        if (Attr(TagEngine.LocationAttribute).Trim().Length == 0 && _main.EffectiveLocation(sym, "") is { Value.Length: > 0 } inherited)
            b.Add(InspectorSectionIds.Tagging, new PropertyRow(Localized("location.effective"), "+" + inherited.Value, null, Localized("location.source." + inherited.Source)));

        if (comp != null)
        {
            if (!string.IsNullOrWhiteSpace(comp.ArticleRef))
                b.Add(InspectorSectionIds.Material, new PropertyRow(Localized("inspector.component.article"), comp.ArticleRef!, null, Localized("inspector.ro.na")));
            AddAttributes(b, comp, typeof(Component).GetProperty(nameof(Component.Attributes))!, locked, " " + Localized("inspector.component.suffix"));
        }

        if (_main.Catalog.Find(sym.SymbolKey) is not { } def) return;
        b.Add(InspectorSectionIds.Electrical, new PropertyRow(Localized("inspector.role"), def.Role.ToString(), null));
        var shown = PinLabelOverrides.Apply(def, sym);   // libellés propres à l'instance (pin.label.*, P24)
        foreach (var pin in shown.ConnectionPoints)
        {
            var potential = _main.Potentials.Result.OfPin(sym.Id, pin.Id);
            b.Add(InspectorSectionIds.Connections, new PropertyRow(LammeCAD.Application.Localization.Text.Format("inspector.pin", pin.Label.Length > 0 ? pin.Label : pin.Id),
                PotentialText(potential), null));
            var pinId = pin.Id; var symId = sym.Id;
            var rowName = LammeCAD.Application.Localization.Text.Format("p25.pin.label", pinId);
            b.Add(InspectorSectionIds.Connections, new PropertyRow(rowName, pin.Label,
                locked != null ? null : t => Write(doc, rowName, () => SetPinLabel(doc, symId, pinId, t)), locked));
        }
        var bounds = def.Bounds();
        b.Add(InspectorSectionIds.Position, new PropertyRow(Localized("inspector.dimensions"),
            LengthDisplay.Number(bounds.Width, _main.DisplayUnit) + " × " + LengthDisplay.Format(bounds.Height, _main.DisplayUnit), null));
    }

    /// <summary>Libellé de broche propre à l'instance : vide ou égal à celui de la définition = surcharge retirée ; refus au-delà de <see cref="PinLabelOverrides.MaxLabel"/> ou avec un caractère de contrôle. Une étape d'annulation.</summary>
    private void SetPinLabel(ProjectDocument doc, EntityId id, string pinId, string text)
    {
        var current = doc.Get<SymbolInstance>(id) ?? throw Gone();
        var label = (text ?? "").Trim();
        if (label.Length > PinLabelOverrides.MaxLabel || label.Any(char.IsControl))
            throw new ArgumentException(LammeCAD.Application.Localization.Text.Format("p25.pin.label.invalid", PinLabelOverrides.MaxLabel));
        var key = PinLabelOverrides.Prefix + pinId;
        var defLabel = _main.Catalog.Find(current.SymbolKey)?.Pin(pinId)?.Label ?? "";
        var attrs = label.Length == 0 || label == defLabel ? current.Attributes.Without(key) : current.Attributes.With(key, label);
        if (attrs.Equals(current.Attributes)) return;
        using var tx = doc.Begin(LammeCAD.Application.Localization.Text.Format("p25.tx.pin.label", pinId));
        tx.Update(current with { Attributes = attrs });
        tx.Commit();
    }

    private static string PotentialText(Potential? p)
    {
        if (p == null || p.Members.Count < 2) return Localized("inspector.pin.open");
        var name = p.Number ?? (p.Names.Count > 0 ? string.Join(", ", p.Names) : null);
        return name == null ? Localized("inspector.pin.connected") : LammeCAD.Application.Localization.Text.Format("inspector.pin.potential", name);
    }

    private void AddWireRows(InspectorBuilder b, Wire wire)
    {
        var potential = _main.Potentials.Result.OfWire(wire.Id);
        var name = potential?.Number ?? (potential is { Names.Count: > 0 } ? string.Join(", ", potential.Names) : "");
        b.Add(InspectorSectionIds.Electrical, new PropertyRow(Localized("inspector.potential"), name.Length > 0 ? name : Localized("inspector.potential.unnamed"), null));
        var pins = potential?.Members.Where(m => !m.IsWire).Select(PinText).Order(StringComparer.CurrentCulture).ToList() ?? new List<string>();
        b.Add(InspectorSectionIds.Connections, new PropertyRow(Localized("inspector.connections"),
            pins.Count == 0 ? Localized("inspector.pin.open") : string.Join(", ", pins), null));
        double length = 0;
        for (int i = 1; i < wire.Points.Count; i++) length += wire.Points[i].DistanceTo(wire.Points[i - 1]);
        b.Add(InspectorSectionIds.Position, new PropertyRow(Localized("inspector.length"), LengthDisplay.Format(length, _main.DisplayUnit), null));
    }

    private string PinText(NodeRef node)
    {
        if (_main.Doc.Get<SymbolInstance>(node.Entity) is not { } s) return node.ToString();
        var tag = _main.TagOf(s);
        return (tag.Length > 0 ? tag : s.SymbolKey) + ":" + (_main.Catalog.Find(s.SymbolKey)?.Pin(node.Pin) is { Label.Length: > 0 } p ? p.Label : node.Pin);
    }

    private string? UpdateLogical<T>(ProjectDocument doc, EntityId id, string name, Func<T, T> change) where T : Entity =>
        Write(doc, name, () =>
        {
            using var tx = doc.Begin(name);
            tx.Update(change(doc.Get<T>(id) ?? throw Gone()));
            tx.Commit();
        });

    /// <summary>Niveaux, ponts, fil, extrémités et symbole : valeurs imbriquées ou références que la réflexion n'affiche pas.</summary>
    private void AddLogicalRows(InspectorBuilder b, Entity e)
    {
        var doc = _main.Doc;
        void Computed(string label, string value) => b.Add(InspectorSectionIds.Connections, new PropertyRow(label, value, null));
        switch (e)
        {
            case Terminal t:
                b.Add(InspectorSectionIds.Electrical, new PropertyRow(Localized("panelvms.018"), t.Levels.Count.ToString(CultureInfo.InvariantCulture),
                    s => UpdateLogical<Terminal>(doc, t.Id, Localized("panelvms.017"), x =>
                    {
                        int n = int.Parse(s.Trim(), CultureInfo.InvariantCulture);
                        if (n is < 1 or > 16) throw new ArgumentException(Localized("panelvms.016"));
                        return x with { Levels = Enumerable.Range(0, n).Select(i => i < x.Levels.Count ? x.Levels[i] : new TerminalLevel()).ToValueList() };
                    })));
                for (int i = 0; i < t.Levels.Count; i++)
                {
                    int k = i;
                    var nameLabel = LammeCAD.Application.Localization.Text.Format("panelvms.015", k + 1);
                    var bridgeLabel = LammeCAD.Application.Localization.Text.Format("panelvms.013", k + 1);
                    b.Add(InspectorSectionIds.Electrical, new PropertyRow(nameLabel, t.Levels[k].Name,
                        s => UpdateLogical<Terminal>(doc, t.Id, Localized("panelvms.014"), x => x with { Levels = x.Levels.SetItem(k, x.Levels[k] with { Name = s.Trim() }) })));
                    b.Add(InspectorSectionIds.Electrical, new PropertyRow(bridgeLabel, t.Levels[k].Bridge,
                        s => UpdateLogical<Terminal>(doc, t.Id, Localized("panelvms.012"), x => x with { Levels = x.Levels.SetItem(k, x.Levels[k] with { Bridge = s.Trim() }) })));
                    Computed(LammeCAD.Application.Localization.Text.Format("panelvms.011", k + 1), SymbolText(t.Levels[k].Symbol));
                }
                break;
            case CableCore c:
                Computed(Localized("electricalvms.002"), c.Wire is { } w ? (doc.Get<Wire>(w) is { } wi ? (string.IsNullOrWhiteSpace(wi.Number) ? w.ToString() : wi.Number!) : Localized("inspector.missing")) : "");
                Computed(Localized("inspector.from"), SymbolText(c.From));
                Computed(Localized("inspector.to"), SymbolText(c.To));
                break;
            case Cable cable:
                Computed(Localized("inspector.from"), Reference(cable.From));
                Computed(Localized("inspector.to"), Reference(cable.To));
                break;
            case TerminalStrip { MateId: { } mate }:
                Computed(Localized("inspector.mate"), Reference(mate));
                break;
            case IoPoint p:
                Computed(Localized("panelvms.010"), SymbolText(p.Symbol));
                break;
        }
    }

    private string Reference(EntityId? id) => id is not { } i ? "" : _main.Doc.Get(i) == null ? Localized("inspector.missing") : ElectricalIssueRow.Describe(i, _main.Doc);

    private string SymbolText(SymbolLink? l) => l == null ? "" : _main.Doc.Get<SymbolInstance>(l.Symbol) is { } s ? (s.Tag.Length > 0 ? s.Tag : s.SymbolKey) : Localized("inspector.missing");

    // ---------- sélection multiple ----------

    /// <summary>Propriétés communes (même nom et même type) ; valeurs différentes = « mixte » ; une seule transaction, tout ou rien.</summary>
    private void AddMultiple(InspectorBuilder b, IReadOnlyList<Entity> entities)
    {
        if (entities.Count == 0) return;
        var doc = _main.Doc;
        var ids = entities.Select(e => e.Id).ToList();
        var locked = entities.Any(IsLayerLocked) ? Localized("inspector.ro.locked") : null;
        var byType = entities.GroupBy(e => e.GetType()).Select(g => (First: g.First(), Properties: PropertiesOf(g.First()).ToDictionary(p => p.Name))).ToList();
        foreach (var p in PropertiesOf(entities[0]))
        {
            if (p.PropertyType == typeof(ValueMap) || Format(p.GetValue(entities[0])) == null) continue;
            if (!byType.All(t => t.Properties.TryGetValue(p.Name, out var other) && other.PropertyType == p.PropertyType)) continue;
            var values = entities.Select(e => Format(e.GetType().GetProperty(p.Name)!.GetValue(e))).Distinct().ToList();
            var text = values.Count == 1 ? values[0] ?? "" : Localized("inspector.mixed");
            var reason = locked ?? (SingleOnly.Contains(p.Name) ? Localized("inspector.ro.multi") : null)
                ?? (byType.All(t => IsSettable(t.Properties[p.Name])) ? null : Localized("inspector.ro.na"));
            var name = p.Name;
            if (reason != null && values.Count == 1) text = Shown(p, text);
            b.Add(SectionOf(entities[0], name), new PropertyRow(Label(name), text, reason == null ? s => EditMany(doc, ids, name, s) : null, reason));
        }
        if (!entities.All(e => e is SymbolInstance)) return;
        foreach (var (key, label, txName) in new[] { (TagEngine.FunctionAttribute, "panelvms.007", "dialogs.002"), (TagEngine.LocationAttribute, "panelvms.006", "dialogs.001") })
        {
            var values = entities.Cast<SymbolInstance>().Select(s =>
                s.ComponentId is { } cid && doc.Get<Component>(cid) is { } c && c.Attributes.TryGetValue(key, out var cv) ? cv
                : s.Attributes.TryGetValue(key, out var v) ? v : "").Distinct().ToList();
            b.Add(InspectorSectionIds.Tagging, new PropertyRow(Localized(label), values.Count == 1 ? values[0] : Localized("inspector.mixed"),
                locked != null ? null : s => Write(doc, Localized(txName), () =>
                {
                    using var tx = doc.Begin(Localized(txName));
                    foreach (var id in ids) _main.Tagging.SetAspect(id, key, s);
                    tx.Commit();
                }), locked));
        }
    }

    private string? EditMany(ProjectDocument doc, IReadOnlyList<EntityId> ids, string property, string text) =>
        Write(doc, Label(property), () =>
        {
            using var tx = doc.Begin(Localized("panelvms.002") + property);
            foreach (var id in ids)
            {
                var current = doc.Get(id) ?? throw Gone();
                var p = current.GetType().GetProperty(property)!;
                var clone = (Entity)Clone.Invoke(current, null)!;
                p.SetValue(clone, Parse(p.PropertyType, text));
                tx.Update(clone);
            }
            tx.Commit();
        });

    // ---------- écriture ----------

    private static InvalidOperationException Gone() => new(Localized("panelvms.019"));

    /// <summary>Exécute une écriture ; un refus est journalisé et rendu à la ligne. Un document remplacé entre-temps n'est jamais modifié.</summary>
    private string? Write(ProjectDocument doc, string name, Action action)
    {
        try
        {
            if (!ReferenceEquals(doc, _main.Doc)) throw Gone();
            action();
            return null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException
                                       or System.IO.InvalidDataException or TargetInvocationException)
        {
            var message = Message(ex);
            _main.Log($"{name} : {message}");
            return message;
        }
    }

    private static string Message(Exception ex)
    {
        var inner = ex is TargetInvocationException { InnerException: { } i } ? i : ex;
        // les messages de conversion de .NET ne sont ni localisés ni parlants
        return inner is OverflowException || (inner is FormatException && inner.Message != Localized("panelvms.003")) ? Localized("inspector.err.format") : inner.Message;
    }

    private string? Edit(ProjectDocument doc, EntityId id, PropertyInfo p, string text)
    {
        var error = Write(doc, Label(p.Name), () =>
        {
            var current = doc.Get(id) ?? throw Gone();
            var clone = (Entity)Clone.Invoke(current, null)!;
            p.SetValue(clone, Parse(p.PropertyType, text));
            using var tx = doc.Begin(Localized("panelvms.002") + p.Name);
            tx.Update(clone);
            tx.Commit();
        });
        return error;
    }

    /// <summary>Libellé localisé d'une propriété (clé <c>prop.&lt;Nom&gt;</c>), repli sur le nom de la propriété.</summary>
    private static string Label(string name) => LammeCAD.Application.Localization.Text.Has("prop." + name, LammeCAD.Application.Localization.Text.French) ? Localized("prop." + name) : name;

    private static string Title(Entity e) => e switch
    {
        SymbolInstance s => LammeCAD.Application.Localization.Text.Format("panelvms.005", s.Tag, s.SymbolKey),
        Wire => Localized("electricalvms.002"),
        TextItem => Localized("mainviewmodel.003"),
        GraphicShape g => LammeCAD.Application.Localization.Text.Format("panelvms.004", g.Kind),
        _ => e.GetType().Name,
    };

    private static bool IsEditable(Type t) => t == typeof(string) || t == typeof(double) || t == typeof(int) || t == typeof(bool)
        || t == typeof(uint) || t == typeof(Point2) || t.IsEnum;

    private static string? Format(object? v) => v switch
    {
        null => "",
        string s => s,
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        uint u => "#" + u.ToString("X8", CultureInfo.InvariantCulture),
        Point2 p => FormattableString.Invariant($"{p.X:0.###} ; {p.Y:0.###}"),
        Enum or int => Convert.ToString(v, CultureInfo.InvariantCulture),
        _ => null,   // collections, objets imbriqués : non affichés
    };

    private static double Number(string s)
    {
        var d = double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);
        return double.IsFinite(d) ? d : throw new OverflowException();
    }

    private static object Parse(Type t, string s)
    {
        if (t == typeof(string)) return s;
        if (t.IsEnum)
        {
            var value = Enum.Parse(t, s, true);
            return Enum.IsDefined(t, value) ? value : throw new FormatException();
        }
        if (t == typeof(bool)) return bool.Parse(s);
        if (t == typeof(double)) return Number(s);
        if (t == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
        if (t == typeof(uint)) return uint.Parse(s.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var xy = s.Replace(',', '.').Split(';', StringSplitOptions.TrimEntries);
        if (xy.Length != 2) throw new FormatException(Localized("panelvms.003"));
        return new Point2(Number(xy[0]), Number(xy[1]));
    }
}
