using LammeCAD.Application.Automation;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>auto.motor.feeder</c> (macros, tests) : départ demandé, posé sans formulaire ni confirmation.</summary>
public sealed record MotorFeederArgs(string Name, MotorFeederRequest Request);

/// <summary>Paramètre de <c>auto.installation</c> (macros, tests) : installation dessinée sans ouvrir la fenêtre.</summary>
public sealed record InstallationArgs(InstallationRequest Request);

/// <summary>Automatismes guidés par la référence : départ-moteur assisté, schéma depuis une liste, propositions, contacts restants.</summary>
public sealed partial class MainViewModel
{
    private EquipmentSelector? _equipmentSelector;

    /// <summary>Matériel de départ-moteur du catalogue, lu à la première demande et gardé jusqu'à la prochaine modification de la base.</summary>
    internal EquipmentSelector EquipmentSelector => _equipmentSelector ??= new EquipmentSelector(ArticleCatalog?.All ?? Enumerable.Empty<Article>());

    /// <summary>Automatismes du projet ouvert (sans état : relit le projet).</summary>
    public AutomationService Automation => new(Doc, Catalog, () => ArticleCatalog, () => EquipmentSelector);

    internal InstallationPlanner Installation => new(Doc, NewGenerationService(), Automation);

    /// <summary>Ouvrent les fenêtres (remplacées dans les tests).</summary>
    public Action<MainViewModel>? ProposalsOpener { get; set; } = ProposalsWindow.ShowSingle;
    public Action<MainViewModel>? InstallationOpener { get; set; } = InstallationWindow.ShowSingle;

    private void RegisterAutomationCommands()
    {
        const string I = "Insertion", C = "Composants", V = "Vérification";
        bool Writable(object? _) => Doc is { IsReadOnly: false };
        Reg("auto.motor.feeder", "Départ-moteur assisté…", I, "F-13", null, p => Guard(() => AssistMotorFeeder(p as MotorFeederArgs)), p => HasFolio(p) && Writable(p), sep: true);
        Reg("auto.installation", "Schéma depuis la liste des récepteurs…", I, "F-13", null, p => Guard(() =>
        {
            if (p is InstallationArgs a) GenerateInstallation(a.Request);
            else InstallationOpener?.Invoke(this);
        }), Writable);
        Reg("auto.reference.sync", "Reporter les données des références", C, "F-09", null, _ => Guard(SyncReferences), p => Writable(p) && ArticleCatalog != null, sep: true);
        Reg("auto.device.complete", "Poser les contacts restants de l'appareil", C, "F-03", null, _ => Guard(CompleteDevice), p => HasOneSymbol(p) && Writable(p));
        Reg("auto.proposals", "Propositions sur le schéma…", V, "F-15", null, _ => ProposalsOpener?.Invoke(this), _ => Doc != null, sep: true);
    }

    private void SyncReferences() => Log(Text.Format("auto.log.synced", Automation.SyncReferences()));

    // ---------- départ-moteur ----------

    private static IReadOnlyList<string> StartLabels => Enum.GetValues<MotorStart>().Select(InstallationPlanner.StartLabel).ToList();

    private void AssistMotorFeeder(MotorFeederArgs? args)
    {
        if (args == null)
        {
            string name = Text.Get("auto.default.name"), power = "1,5", start = StartLabels[0], amps = "", length = "", volts = "400", any = Text.Get("auto.any"), man = any;
            var fields = new List<FormField>
            {
                new(Text.Get("auto.f.name"), () => name, v => name = v.Trim()),
                new(Text.Get("auto.f.power"), () => power, v => power = v),
                new(Text.Get("auto.f.start"), () => start, v => start = v, StartLabels),
                new(Text.Get("auto.f.current"), () => amps, v => amps = v),
                new(Text.Get("auto.f.length"), () => length, v => length = v),
                new(Text.Get("auto.f.voltage"), () => volts, v => volts = v),
                new(Text.Get("auto.f.manufacturer"), () => man, v => man = v, EquipmentSelector.Manufacturers.Prepend(any).ToList()),
            };
            if (!Ui.EditForm(Text.Get("cmd.auto.motor.feeder"), fields, () => FeederError(power, amps, volts, length))) return;
            args = new MotorFeederArgs(name, new MotorFeederRequest(ReferenceProfiles.ParsePower(power)!.Value, InstallationPlanner.ParseStart(start) ?? MotorStart.Direct,
                ParseNumber(volts)!.Value, Manufacturer: man == any ? "" : man, NameplateCurrent: ParseNumber(amps), Length: CableDrop.ParseLength(length)));
            var shown = EquipmentSelector.Design(args.Request);
            if (!Ui.AskYesNo(AutomationTexts.Describe(shown) + Environment.NewLine + Environment.NewLine + Text.Get("auto.feeder.confirm"))) return;
        }
        var design = EquipmentSelector.Design(args.Request);
        var macro = FindMacro(InstallationPlanner.MacroOf(args.Request.Start));
        if (!macro.IsOk) { Refuse(macro.Error!); return; }
        var f = ActiveFolio!;
        f.SetTool(CreateMacroTool(f, macro.Value!, InstallationPlanner.Values(design, args.Name), r => Automation.FinishFeeder(r.Pasted, design)));
        Log(Text.Format("p20.insert.hint", macro.Value!.Header.Name));
    }

    /// <summary>Nombre positif écrit avec une virgule ou un point, unité « A » ou « V » admise ; nul si vide ou illisible.</summary>
    internal static double? ParseNumber(string text) => BreakerSelector.ParseAmps(text.Trim().TrimEnd('V', 'v', 'A', 'a').Trim() + " A") is > 0 and var v ? v : null;

    internal static string? FeederError(string power, string amps, string volts, string length = "") =>
        ReferenceProfiles.ParsePower(power) == null ? Text.Get("auto.err.power")
        : amps.Trim().Length > 0 && ParseNumber(amps) == null ? Text.Get("auto.err.current")
        : length.Trim().Length > 0 && CableDrop.ParseLength(length) == null ? Text.Get("auto.err.length")
        : ParseNumber(volts) == null ? Text.Get("auto.err.voltage") : null;

    // ---------- installation ----------

    /// <summary>Dessine l'installation et affiche son premier départ ; faux (avec le motif) si rien n'a été dessiné.</summary>
    internal bool GenerateInstallation(InstallationRequest request)
    {
        var result = Installation.Generate(Installation.Plan(request), AutoNumberWires);
        if (!result.Applied)
        {
            Refuse(Text.Format("auto.err.failed", string.Join(" ", result.Rows.Where(r => r.Error != null).Select(r => r.Error))));
            return false;
        }
        Log(Text.Format("auto.log.generated", result.Folios.Count, request.Receivers.Count));
        if (result.Rows.FirstOrDefault(r => r.Line > 0 && r.Pasted.Count > 0) is { } first && Doc.Get<FolioEntity>(first.Pasted[0]) is { } e)
        {
            ActiveFolio = Folios.FirstOrDefault(x => x.FolioId == e.FolioId) ?? ActiveFolio;
            ActiveFolio?.ZoomExtents();
        }
        return true;
    }

    // ---------- contacts restants ----------

    /// <summary>Pose les uns après les autres les contacts que la référence offre et que le schéma n'a pas encore : puissance, NO, NC, inverseurs.</summary>
    private void CompleteDevice()
    {
        var symbol = SelectedSymbols()[0];
        if (ContactSvc.CoilOf(symbol) is not { } coil) { Refuse(Text.Get("p23.contact.nocoil")); return; }
        if (coil.Tag.Trim().Length == 0) { Refuse(Text.Get("p23.contact.notag")); return; }
        if (coil.Capacity == null) { Refuse(Text.Get("auto.complete.nocapacity")); return; }
        PlaceNextContact(coil.Coil, coil.Tag.Trim());
    }

    private void PlaceNextContact(EntityId coil, string tag)
    {
        var f = ActiveFolio!;
        // un symbole de puissance porte plusieurs pôles : proposé seulement si l'appareil en a assez de libres
        var left = ContactSvc.Available(coil).Where(c => c.Free is > 0 && (c.Kind != ContactKind.Power || PowerContactFor(c.Free.Value) != null)).ToList();
        if (left.Count == 0) { Log(Text.Format("auto.complete.done", tag)); return; }
        var next = left.OrderBy(c => c.Kind == ContactKind.Power ? 0 : 1).First();
        var key = next.Kind == ContactKind.Power ? PowerContactFor(next.Free!.Value)! : next.SymbolKey;
        f.SetTool(new InsertSymbolTool(f.Context, key, tag) { Done = () => PlaceNextContact(coil, tag) });
        Log(Text.Format("auto.complete.hint", tag, Catalog.Find(key)?.Name ?? next.SymbolName, left.Sum(c => c.Free!.Value)));
    }

    /// <summary>Plus grand contact de puissance IEC ne dépassant pas les pôles libres.</summary>
    private string? PowerContactFor(int free) =>
        Enumerable.Range(1, Math.Clamp(free, 0, 4)).Reverse().Select(n => $"iec.contact.power{n}p").FirstOrDefault(k => Catalog.Find(k) != null);

    // ---------- propositions ----------

    /// <summary>Exécute une proposition : correction directe, sinon outil ou formulaire qui permet de la faire. Vrai si le schéma peut avoir changé.</summary>
    internal void RunAdvice(Advice a)
    {
        if (a.IsAutomatic)
        {
            Log(Text.Format("auto.log.applied", Automation.Apply(new[] { a })));
            return;
        }
        if (!ShowAdvice(a)) return;
        switch (a.Kind)
        {
            case AdviceKind.VoltageDrop: break;   // aucune section ne convient : le câble est montré, le choix revient à l'utilisateur
            case AdviceKind.MotorPower: AskMotorPower(a.Subject); break;
            case AdviceKind.PowerContacts or AdviceKind.NoContact when ContactSvc.CoilOf(a.Subject) is { Capacity: null } c && c.Tag.Trim().Length > 0:
                if (a.SymbolKey != null) ActiveFolio!.SetTool(new InsertSymbolTool(ActiveFolio.Context, a.SymbolKey, c.Tag.Trim()));
                else ContactFromCoil(null);
                break;
            case AdviceKind.PowerContacts or AdviceKind.NoContact: CompleteDevice(); break;
            default: ChooseEquipment(null); break;
        }
    }

    private void AskMotorPower(EntityId motor)
    {
        string power = "", amps = "";
        var fields = new List<FormField>
        {
            new(Text.Get("auto.f.power"), () => power, v => power = v),
            new(Text.Get("auto.f.current"), () => amps, v => amps = v),
        };
        if (Ui.EditForm(Text.Format("auto.advice.motorpower", TagOf(Doc.Get<SymbolInstance>(motor)!)), fields, () => FeederError(power, amps, "400")))
            Automation.SetMotor(motor, ReferenceProfiles.ParsePower(power)!.Value, ParseNumber(amps));
    }

    /// <summary>Montre l'élément concerné sur son folio et le sélectionne ; un câble est montré par son premier fil dessiné, sinon par son appareil.</summary>
    internal bool ShowAdvice(Advice a)
    {
        if (Doc.Get(a.Subject) is not Cable cable) return NavigateTo(a.Subject);
        var wire = Doc.All<CableCore>().Where(c => c.CableId == cable.Id && c.Wire != null).OrderBy(c => c.Index).Select(c => c.Wire!.Value).FirstOrDefault(id => Doc.Contains(id));
        if (wire != default) return NavigateTo(wire);
        return Doc.All<SymbolInstance>().FirstOrDefault(s => s.ComponentId != null && s.ComponentId == cable.To) is { } s && NavigateTo(s.Id);
    }
}
