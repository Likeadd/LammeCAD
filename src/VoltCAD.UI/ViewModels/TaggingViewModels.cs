using VoltCAD.Application.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Application.Documents;
using VoltCAD.Domain;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Tagging;

namespace VoltCAD.UI.ViewModels;

/// <summary>Nœud de l'onglet « Composants » : un équipement (enfants = ses symboles) ou un symbole. <see cref="Target"/> = symbole où naviguer.</summary>
public sealed class ComponentNode : ObservableObject
{
    private bool _expanded;
    public required EntityId Id { get; init; }
    public required EntityId? Target { get; init; }
    public required string Text { get; init; }
    public ObservableCollection<ComponentNode> Children { get; } = new();
    public bool IsExpanded { get => _expanded; set => SetProperty(ref _expanded, value); }
}

/// <summary>Arbre composant → symboles, alimenté par le modèle d'équipements du service de renvois.</summary>
public sealed class ComponentTreeViewModel
{
    private readonly MainViewModel _main;

    public ComponentTreeViewModel(MainViewModel main) { _main = main; }

    public ObservableCollection<ComponentNode> Nodes { get; } = new();

    public void Rebuild(DeviceModel model, ISymbolCatalog catalog)
    {
        var open = Nodes.Where(n => n.IsExpanded).Select(n => n.Id).ToHashSet();
        Nodes.Clear();
        var items = new List<(string Tag, ComponentNode Node)>();
        foreach (var d in model.Devices)
        {
            var node = new ComponentNode
            {
                Id = d.Id, Target = d.Anchor.Symbol.Id, IsExpanded = open.Contains(d.Id),
                Text = Text.Format("taggingvms.020", (d.Tag.Length > 0 ? d.Tag : "(sans repère)"), d.Members.Count, (d.Locked ? " [verrouillé]" : "")),
            };
            foreach (var m in d.Members)
                node.Children.Add(new ComponentNode
                {
                    Id = m.Symbol.Id, Target = m.Symbol.Id,
                    Text = $"{(catalog.Find(m.Symbol.SymbolKey)?.Name is { Length: > 0 } n ? n : m.Symbol.SymbolKey)}  {CrossRefText.Location(m.Location)}",
                });
            items.Add((d.Tag, node));
        }
        foreach (var c in model.UnusedComponents)
            items.Add((c.Tag.Trim(), new ComponentNode { Id = c.Id, Target = null, Text = Text.Format("taggingvms.019", c.Tag.Trim()) }));
        // repères non vides d'abord, par ordre alphabétique ; l'ordre du modèle (emplacement) départage les ex æquo
        foreach (var (_, node) in items.Select((x, i) => (x, i)).OrderBy(t => t.x.Tag.Length == 0).ThenBy(t => t.x.Tag, StringComparer.Ordinal).ThenBy(t => t.i)
                     .Select(t => t.x))
            Nodes.Add(node);
    }

    /// <summary>Double-clic : navigation vers le symbole (ancre pour un équipement) et sélection. Faux si le nœud n'a pas de symbole.</summary>
    public bool Navigate(ComponentNode node) => node.Target is { } id && _main.NavigateTo(id);
}

/// <summary>Anomalie de repérage ou de renvois croisés du panneau Résultats ; <see cref="Target"/> = symbole où naviguer.</summary>
public sealed record TagIssueRow(TagIssueKind Kind, string KindText, string Subject, string FolioText, string Detail, EntityId? Target)
{
    public static string KindLabel(TagIssueKind k) => k switch
    {
        TagIssueKind.DuplicateTag => Text.Get("taggingvms.018"),
        TagIssueKind.MultipleCoils => Text.Get("taggingvms.017"),
        TagIssueKind.OrphanContact => Text.Get("taggingvms.016"),
        TagIssueKind.MissingComponent => Text.Get("taggingvms.015"),
        TagIssueKind.ContactOverCapacity => Text.Get("taggingvms.014"),
        TagIssueKind.InvalidContactCapacity => Text.Get("taggingvms.013"),
        TagIssueKind.WireNumberConflict => Text.Get("issuerow.006"),
        TagIssueKind.WireNumberDuplicate => Text.Get("issuerow.005"),
        TagIssueKind.MissingFolio => Text.Get("taggingvms.012"),
        TagIssueKind.DuplicateFolioNumber => Text.Get("taggingvms.011"),
        _ => k.ToString(),
    };

    public static TagIssueRow From(TagIssue i, DeviceModel devices, ProjectDocument doc)
    {
        var dev = devices.Devices.FirstOrDefault(d => d.Id == i.Subject) ?? devices.DeviceOf(i.Subject);
        EntityId? target = doc.Get(i.Subject) is FolioEntity ? i.Subject : dev?.Anchor.Symbol.Id;
        var folio = target is { } t && doc.Get<FolioEntity>(t) is { } fe ? doc.Get<Folio>(fe.FolioId) : null;
        var subjectFolio = doc.Get<Folio>(i.Subject);
        string subject = subjectFolio != null ? Text.Format("taggingvms.010", subjectFolio.Number, subjectFolio.Name)
            : dev == null ? i.Subject.ToString() : dev.Tag.Length > 0 ? dev.Tag : dev.Anchor.Symbol.SymbolKey;
        return new TagIssueRow(i.Kind, KindLabel(i.Kind), subject, folio == null ? "—" : $"{folio.Number} - {folio.Name}", i.Detail, target);
    }
}

/// <summary>Brouillon de la fenêtre « Réglages de repérage » : schémas, aspects IEC 81346 du projet et du folio courant.</summary>
public sealed class TagSettingsDraft
{
    public static IReadOnlyList<string> TagSchemeLabels => new[] { Text.Get("taggingvms.009"), Text.Get("taggingvms.008"), Text.Get("taggingvms.007"), Text.Get("taggingvms.006"), Text.Get("taggingvms.005") };
    public static IReadOnlyList<string> WireSchemeLabels => new[] { Text.Get("taggingvms.004"), Text.Get("taggingvms.003"), Text.Get("taggingvms.002"), Text.Get("taggingvms.001") };
    private static readonly string[] TagKeys = { "sequential", "perFolio", "folioColumn", "iec81346", "ansi" };
    private static readonly string[] WireKeys = { "sequential", "folioColumn", "origin", "voltageType" };

    public TagScheme TagScheme { get; set; }
    public WireNumberScheme WireScheme { get; set; }
    /// <summary>Gabarit des repères saisi ; blanc = non défini (gabarit du schéma, décision P4 m3).</summary>
    public string TagTemplate { get; set; } = "";
    /// <summary>Gabarit des numéros de fil saisi ; blanc = non défini.</summary>
    public string WireTemplate { get; set; } = "";
    public string ProjectFunction { get; set; } = "";
    public string ProjectLocation { get; set; } = "";

    /// <summary>Indication : gabarit effectif des repères pour le schéma choisi.</summary>
    public string TagTemplateHint => new TagSettings { Scheme = TagScheme }.EffectiveTemplate;
    /// <summary>Indication : gabarit effectif des numéros de fil pour le schéma choisi.</summary>
    public string WireTemplateHint => new WireNumberSettings { Scheme = WireScheme }.EffectiveTemplate;
    /// <summary>Folio dont on règle les aspects (nul : aucun folio courant).</summary>
    public EntityId? FolioId { get; init; }
    public string FolioName { get; init; } = "";
    public string FolioFunction { get; set; } = "";
    public string FolioLocation { get; set; } = "";

    public static TagSettingsDraft Load(ProjectDocument doc, EntityId? folio)
    {
        var raw = doc.Info?.Settings ?? ValueMap.Empty;
        TagSettings ts;
        WireNumberSettings ws;
        try { ts = TagSettings.FromSettings(raw); ws = WireNumberSettings.FromSettings(raw); }
        catch (FormatException) { ts = new TagSettings(); ws = new WireNumberSettings(); }   // réglages illisibles : la fenêtre permet de les remplacer
        string Get(string k) => raw.TryGetValue(k, out var v) ? v : "";
        var f = folio is { } id ? doc.Get<Folio>(id) : null;
        return new TagSettingsDraft
        {
            TagScheme = ts.Scheme, WireScheme = ws.Scheme,
            TagTemplate = Get(TagSettings.TemplateKey), WireTemplate = Get(WireNumberSettings.TemplateKey),
            ProjectFunction = Get(TagSettings.FunctionKey), ProjectLocation = Get(TagSettings.LocationKey),
            FolioId = f?.Id, FolioName = f == null ? "" : $"{f.Number} - {f.Name}",
            FolioFunction = f == null ? "" : Get(FolioKey(f.Id, "function")), FolioLocation = f == null ? "" : Get(FolioKey(f.Id, "location")),
        };
    }

    private static string FolioKey(EntityId folio, string aspect) => $"{TagSettings.FolioPrefix}{folio}.{aspect}";

    /// <summary>Clés à écrire dans <see cref="ProjectInfo.Settings"/> (valeur vide = retire la clé).</summary>
    public IEnumerable<KeyValuePair<string, string?>> ToChanges()
    {
        yield return new(TagSettings.SchemeKey, TagKeys[(int)TagScheme]);
        yield return new(WireNumberSettings.SchemeKey, WireKeys[(int)WireScheme]);
        // champ vidé ou blanc : valeur vide = clé retirée (jamais de chaîne vide persistée)
        yield return new(TagSettings.TemplateKey, string.IsNullOrWhiteSpace(TagTemplate) ? null : TagTemplate);
        yield return new(WireNumberSettings.TemplateKey, string.IsNullOrWhiteSpace(WireTemplate) ? null : WireTemplate);
        yield return new(TagSettings.FunctionKey, ProjectFunction);
        yield return new(TagSettings.LocationKey, ProjectLocation);
        if (FolioId is { } f)
        {
            yield return new(FolioKey(f, "function"), FolioFunction);
            yield return new(FolioKey(f, "location"), FolioLocation);
        }
    }
}
