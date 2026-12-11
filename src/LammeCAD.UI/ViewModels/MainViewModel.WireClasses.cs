using LammeCAD.Domain.Projects;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Wiring;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Classes de conducteurs (puissance, commande AC/DC, 0 V, neutre, PE, HT, signal) : classe courante de l'outil Fil (Alt+1…8, Alt+0 = automatique),
/// affectation aux fils sélectionnés et à tout leur potentiel (un potentiel n'a qu'une tension), contrôle des potentiels qui mélangent des classes.
/// </summary>
public sealed partial class MainViewModel
{
    private string _wireClass = "";

    /// <summary>Classe courante de l'outil Fil ; vide = automatique (classe du fil sur lequel on se raccorde).</summary>
    public string CurrentWireClass
    {
        get => _wireClass;
        private set
        {
            _wireClass = value;
            foreach (var f in Folios) f.Context.CurrentWireClass = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentWireClassText));
        }
    }

    /// <summary>Libellé de la classe courante (surimpression, barre d'état).</summary>
    public string CurrentWireClassText =>
        WireClasses.Find(WireClasses.Of(Doc?.Info), _wireClass) is { } c ? Text.Format("wclass.current", c.Name, c.Voltage) : Text.Get("wclass.auto");

    private void RegisterWireClassCommands()
    {
        const string W = "Fils/Câbles";
        Reg("wire.class.auto", "Fil : classe automatique", W, "F-04", "Alt+0", _ => UseWireClass(""), sep: true);
        int n = 1;
        foreach (var c in WireClasses.Defaults)
        {
            var id = c.Id;
            Reg("wire.class." + id, "Fil : " + c.Name, W, "F-04", n <= 9 ? "Alt+" + n : null, _ => UseWireClass(id));
            n++;
        }
        Reg("wire.class.check", "Contrôler les classes de fils", W, "F-04", null, _ => CheckWireClasses());
        Reg("wire.class.voltage", "Tension du potentiel…", W, "F-04", null, p => RunTagging(() => SetPotentialVoltage(p as string)));
    }

    /// <summary>
    /// Avec des fils sélectionnés : leur classe (et celle de tous les fils de leur potentiel) devient <paramref name="id"/>, en une étape d'annulation.
    /// Sans fil sélectionné : classe courante de l'outil Fil, qui est activé.
    /// </summary>
    private void UseWireClass(string id)
    {
        var selected = ActiveFolio?.Selection.Ids.Select(i => Doc.Get(i)).OfType<Wire>().ToList() ?? new List<Wire>();
        if (selected.Count == 0)
        {
            CurrentWireClass = id;
            Registry.Execute("draw.wire");
            return;
        }
        var targets = WiresOfPotentials(selected).Where(w => w.Class != id).ToList();
        if (targets.Count == 0) return;
        var classColor = WireClasses.Find(WireClasses.Of(Doc.Info), id)?.ConductorColor ?? "";
        using var tx = Doc.Begin(Text.Get("wclass.tx"));
        foreach (var w in targets) tx.Update(w with { Class = id, Color = w.Color.Length == 0 ? classColor : w.Color });
        tx.Commit();
        Log(Text.Format("wclass.applied", targets.Count));
    }

    /// <summary>Tension nommée (ex. « +24VDC ») des potentiels des fils sélectionnés ; ils doivent porter un nom (repère ou renvoi).</summary>
    private void SetPotentialVoltage(string? voltage)
    {
        var wires = ActiveFolio?.Selection.Ids.Select(i => Doc.Get(i)).OfType<Wire>().ToList() ?? new List<Wire>();
        if (wires.Count == 0) throw new InvalidOperationException(Text.Get("voltage.need.wire"));
        var names = wires.Select(w => Potentials?.Result?.OfWire(w.Id)).Where(p => p != null).SelectMany(p => p!.Names).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0) throw new InvalidOperationException(Text.Get("voltage.need.name"));
        voltage ??= Ui.PromptText(Text.Get("cmd.wire.class.voltage"), Text.Format("voltage.prompt", string.Join(" / ", names)), PotentialVoltages.Of(Doc.Info, names).FirstOrDefault() ?? "");
        if (voltage == null) return;
        if (PotentialVoltages.Error(voltage) is { Length: > 0 } error) throw new ArgumentException(error);
        Tagging.UpdateSettings(names.Select(n => new KeyValuePair<string, string?>(PotentialVoltages.Prefix + n, voltage)));
        Log(Text.Format("voltage.done", string.Join(" / ", names), voltage.Trim().Length == 0 ? "—" : voltage.Trim()));
    }

    /// <summary>Fils des potentiels des fils donnés (tous folios, renvois compris) ; à défaut de potentiels calculés, les fils donnés.</summary>
    private List<Wire> WiresOfPotentials(IReadOnlyList<Wire> wires)
    {
        var result = Potentials?.Result;
        var ids = new HashSet<EntityId>(wires.Select(w => w.Id));
        if (result != null)
            foreach (var w in wires)
                if (result.OfWire(w.Id) is { } p)
                    foreach (var m in p.Members) if (m.IsWire) ids.Add(m.Entity);
        return ids.Select(i => Doc.Get(i)).OfType<Wire>().OrderBy(w => w.Id.Value).ToList();
    }

    /// <summary>Potentiels dont les fils portent des classes différentes (ex. 24 V DC raccordé à du 230 V AC) : journal et refus silencieux impossible.</summary>
    internal IReadOnlyList<string> CheckWireClasses()
    {
        var result = Potentials?.Result;
        var issues = new List<string>();
        if (result != null)
            foreach (var p in result.Potentials)
            {
                var classes = p.Members.Where(m => m.IsWire).Select(m => Doc.Get(m.Entity)).OfType<Wire>()
                    .Select(w => w.Class).Where(c => c.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
                if (classes.Count > 1) issues.Add(Text.Format("wclass.mixed", p.Number ?? string.Join("/", p.Names), string.Join(", ", classes)));
            }
        if (issues.Count == 0) Log(Text.Get("wclass.ok"));
        else foreach (var i in issues.Take(50)) Log(i);
        return issues;
    }
}
