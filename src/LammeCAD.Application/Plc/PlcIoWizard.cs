using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Plc;

public enum WizardStep { Plc, Cards, Range, Format, Preview }

/// <summary>Carte(s) à ajouter : <see cref="Count"/> exemplaires du modèle.</summary>
public sealed record WizardCard(PlcModuleTemplate Template, int Count);

public sealed record WizardPreviewRow(string Module, IoType Type, int Channel, string Address);

/// <summary>
/// Assistant « E/S d'automate » : automate, cartes, plage d'adresses, format, aperçu, application (une transaction).
/// Sans interface : la fenêtre ne fait que lire et écrire ses propriétés. Un automate existant garde sa plage et son format.
/// </summary>
public sealed class PlcIoWizard
{
    public static readonly IReadOnlyList<(string Name, PlcAddressFormat Format)> FormatPresets = new[]
    {
        ("CEI 61131-3 (%IX0.0, %QX0.0, %IW0)", PlcAddressFormat.Iec61131),
        ("Simple (I0.0, Q0.0, IW0)", PlcAddressFormat.Simple),
        ("Allemand (E0.0, A0.0, EW0)", PlcAddressFormat.German),
        ("Position (station : rack : carte : voie)", PlcAddressFormat.Position),
    };

    private readonly PlcService _svc;
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private EntityId? _existing;

    public PlcIoWizard(PlcService service, ProjectDocument doc, ISymbolCatalog catalog)
    {
        _svc = service; _doc = doc; _catalog = catalog;
        Template = service.Library.Files.FirstOrDefault();
        int n = 1;
        while (doc.All<PlcDevice>().Any(p => p.Tag.Trim() == $"A{n}")) n++;
        PlcTag = $"A{n}";
    }

    public WizardStep Step { get; private set; }
    public IReadOnlyList<PlcTemplateFile> Families => _svc.Library.Files;
    public IEnumerable<PlcDevice> ExistingPlcs => _svc.Plcs;
    public PlcTemplateFile? Template { get; set; }
    public string PlcTag { get; set; }
    public List<WizardCard> Cards { get; } = new();
    public int InputStart { get; set; }
    public int OutputStart { get; set; }
    public PlcAddressFormat Format { get; set; } = PlcAddressFormat.Iec61131;

    /// <summary>Automate existant auquel ajouter des cartes (nul : nouvel automate). Reprend sa famille, sa plage et son format.</summary>
    public EntityId? ExistingPlc
    {
        get => _existing;
        set
        {
            _existing = value;
            if (value is { } id && _doc.Get<PlcDevice>(id) is { } p)
            {
                InputStart = p.InputStart; OutputStart = p.OutputStart; Format = p.Addressing;
                Template = _svc.Library.FindFamily(p.Family) ?? Template;
            }
        }
    }

    /// <summary>Raison pour laquelle l'étape courante n'est pas valide, ou nul.</summary>
    public string? Error => Validate(Step);

    private string? Validate(WizardStep step)
    {
        switch (step)
        {
            case WizardStep.Plc:
                if (Template == null) return "aucun modèle d'automate disponible";
                if (_existing is { } id) return _doc.Get<PlcDevice>(id) == null ? "automate introuvable" : null;
                if (string.IsNullOrWhiteSpace(PlcTag)) return "repère d'automate vide";
                return _doc.All<PlcDevice>().Any(p => p.Tag.Trim() == PlcTag.Trim()) ? $"l'automate « {PlcTag.Trim()} » existe déjà" : null;
            case WizardStep.Cards:
                if (Cards.Count == 0) return "ajoutez au moins une carte";
                return Cards.Any(c => c.Count is < 1 or > 64) ? "nombre de cartes hors [1, 64]" : null;
            case WizardStep.Range:
                return InputStart is < 0 or > 1_000_000 || OutputStart is < 0 or > 1_000_000 ? "adresse de début hors [0, 1 000 000]" : null;
            case WizardStep.Format:
                return Format.Error();
            default:
                return null;
        }
    }

    public bool Next()
    {
        if (Error != null || Step == WizardStep.Preview) return false;
        Step++;
        return true;
    }

    public bool Back()
    {
        if (Step == WizardStep.Plc) return false;
        Step--;
        return true;
    }

    public bool CanApply => Cards.Count > 0 && Enum.GetValues<WizardStep>().All(s => Validate(s) == null);

    /// <summary>Adresses obtenues si l'on appliquait l'assistant (rien n'est écrit).</summary>
    public IReadOnlyList<WizardPreviewRow> Preview()
    {
        if (Template == null) return Array.Empty<WizardPreviewRow>();
        var entities = _doc.Entities.ToList();
        PlcDevice plc;
        if (_existing is { } id && _doc.Get<PlcDevice>(id) is { } ex) plc = ex;
        else
        {
            plc = Template.CreateDevice(EntityId.New(), PlcTag.Trim()) with { InputStart = InputStart, OutputStart = OutputStart, Addressing = Format };
            entities.Add(plc);
        }
        int slot = entities.OfType<IoModule>().Where(m => m.PlcId == plc.Id && m.Rack == 0).Select(m => m.Slot + 1).DefaultIfEmpty(1).Max();
        var mine = new Dictionary<EntityId, string>();
        foreach (var card in Cards)
            for (int i = 0; i < card.Count; i++)
            {
                var (m, pts) = card.Template.Instantiate(plc.Id, 0, slot++);
                entities.Add(m);
                entities.AddRange(pts);
                mine[m.Id] = $"{m.Slot} - {card.Template.Name}";
            }
        var plan = PlcAddressing.Plan(entities, _catalog);
        return plan.ApplyTo(entities).OfType<IoPoint>().Where(p => mine.ContainsKey(p.ModuleId))
            .OrderBy(p => mine[p.ModuleId], StringComparer.Ordinal).ThenBy(p => p.Type).ThenBy(p => p.Channel)
            .Select(p => new WizardPreviewRow(mine[p.ModuleId], p.Type, p.Channel, p.Address)).ToList();
    }

    /// <summary>Crée l'automate (si nouveau), ses cartes et leurs adresses en UNE transaction ; retourne l'automate.</summary>
    public PlcDevice Apply()
    {
        if (!CanApply || Template == null) throw new InvalidOperationException(Enum.GetValues<WizardStep>().Select(Validate).FirstOrDefault(e => e != null) ?? "assistant incomplet");
        using var tx = _doc.Begin("Assistant d'E/S d'automate");
        var plc = _existing is { } id && _doc.Get<PlcDevice>(id) is { } ex
            ? ex
            : _svc.CreatePlc(PlcTag, Template, Format, InputStart, OutputStart);
        foreach (var card in Cards)
            for (int i = 0; i < card.Count; i++) _svc.AddModule(plc.Id, card.Template);
        _svc.AutoAddress();
        tx.Commit();
        return plc;
    }
}
