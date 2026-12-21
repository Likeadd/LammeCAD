using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Simulation;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Simulation;

/// <summary>
/// Séance de simulation de la commande : organes manuels actionnés, horloge des temporisations, état courant. Construite sur un
/// instantané (entités, bibliothèque, potentiels) : le document n'est ni lu ensuite ni modifié, rien n'est enregistré dans le fichier.
/// Boutons poussoirs : actionnés tant qu'on appuie (<see cref="Press"/> / <see cref="Release"/>) ; interrupteurs, sélecteurs, arrêts
/// d'urgence et capteurs : basculent à chaque clic (<see cref="Toggle"/>).
/// </summary>
public sealed class SimulationSession
{
    private readonly ControlSimulator _sim;
    private readonly HashSet<string> _manual = new(StringComparer.Ordinal);
    private readonly HashSet<string> _timed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _since = new(StringComparer.Ordinal);   // instant du dernier changement d'excitation d'un relais temporisé
    private readonly HashSet<string> _momentary;

    public SimulationSession(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials)
    {
        var list = entities.ToList();
        _sim = new ControlSimulator(list, catalog, potentials);
        var keys = list.OfType<SymbolInstance>().ToDictionary(s => s.Id, s => s.SymbolKey);
        _momentary = _sim.ManualDevices.Where(kv => kv.Value.Any(id => keys.TryGetValue(id, out var k) && IsMomentary(k)))
            .Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        State = Recompute();
    }

    /// <summary>Bouton à rappel d'après la clé de symbole (bouton poussoir, pédale…) ; l'arrêt d'urgence, verrouillé, n'en est pas un.</summary>
    public static bool IsMomentary(string symbolKey)
    {
        var k = symbolKey.ToLowerInvariant();
        if (k.Contains("estop") || k.Contains("emergency") || k.Contains("hold") || k.Contains("key")) return false;
        return k.Contains(".pb_") || k.Contains("push") || k.Contains("button") || k.Contains("pedal") || k.Contains("_return");
    }

    /// <summary>Temps simulé écoulé, en secondes.</summary>
    public double Time { get; private set; }

    public SimulationState State { get; private set; }

    /// <summary>Organes manuels actionnés (repères).</summary>
    public IReadOnlySet<string> Manual => _manual;

    public event Action? Changed;

    /// <summary>Repère de l'équipement manuel d'un symbole, nul si le symbole n'est pas un organe actionnable à la main.</summary>
    public string? ManualDeviceOf(EntityId symbol) =>
        _sim.DeviceOf.TryGetValue(symbol, out var d) && _sim.ManualDevices.ContainsKey(d) ? d : null;

    public bool IsMomentaryDevice(string device) => _momentary.Contains(device);

    /// <summary>Clic sur un organe : appui (bouton) ou bascule (interrupteur). Faux si le symbole n'est pas actionnable.</summary>
    public bool Press(EntityId symbol)
    {
        if (ManualDeviceOf(symbol) is not { } d) return false;
        if (_momentary.Contains(d)) _manual.Add(d);
        else if (!_manual.Remove(d)) _manual.Add(d);
        Update();
        return true;
    }

    /// <summary>Relâchement : un bouton poussoir revient au repos ; sans effet sur un interrupteur.</summary>
    public void Release(EntityId symbol)
    {
        if (ManualDeviceOf(symbol) is { } d && _momentary.Contains(d) && _manual.Remove(d)) Update();
    }

    public void Toggle(string device)
    {
        if (!_sim.ManualDevices.ContainsKey(device)) return;
        if (!_manual.Remove(device)) _manual.Add(device);
        Update();
    }

    /// <summary>Remise au repos de tous les organes et des temporisations.</summary>
    public void Reset()
    {
        _manual.Clear();
        _timed.Clear();
        _since.Clear();
        Time = 0;
        Update();
    }

    /// <summary>Fait avancer l'horloge : les temporisations échues basculent leurs contacts temporisés.</summary>
    public void Advance(double seconds)
    {
        if (seconds <= 0) return;
        Time += seconds;
        if (ApplyTimers()) Update(); else Changed?.Invoke();
    }

    /// <summary>Une temporisation est en cours (l'interface fait avancer l'horloge tant que c'est le cas).</summary>
    public bool TimerPending => _sim.CoilDevices.Any(kv => kv.Value.Mode != TimerMode.None && Pending(kv.Key, kv.Value.Mode, kv.Value.Delay));

    private bool Pending(string device, TimerMode mode, double delay)
    {
        bool on = State.EnergizedDevices.Contains(device);
        bool switched = _timed.Contains(device);
        return mode == TimerMode.OnDelay ? on && !switched : !on && switched;
    }

    private void Update()
    {
        for (int guard = 0; guard < 8; guard++)
        {
            State = Recompute();
            TrackExcitation();
            if (!ApplyTimers()) break;
        }
        Changed?.Invoke();
    }

    private SimulationState Recompute() => _sim.Solve(_manual, _timed, State?.EnergizedDevices);

    private void TrackExcitation()
    {
        foreach (var (device, t) in _sim.CoilDevices)
        {
            if (t.Mode == TimerMode.None) continue;
            bool on = State.EnergizedDevices.Contains(device);
            bool wasOn = _since.ContainsKey(device + "|on");
            if (on && !wasOn) { _since[device + "|on"] = Time; _since.Remove(device + "|off"); }
            if (!on && wasOn) { _since.Remove(device + "|on"); _since[device + "|off"] = Time; }
        }
    }

    /// <summary>Temporisation travail : contacts temporisés basculés après le délai d'excitation continue ; repos : basculés dès l'excitation, rendus après le délai.</summary>
    private bool ApplyTimers()
    {
        bool changed = false;
        foreach (var (device, t) in _sim.CoilDevices)
        {
            bool on = State.EnergizedDevices.Contains(device);
            bool want = t.Mode switch
            {
                TimerMode.OnDelay => on && _since.TryGetValue(device + "|on", out var s) && Time - s >= t.Delay - 1e-9,
                TimerMode.OffDelay => on || (_since.TryGetValue(device + "|off", out var o) && Time - o < t.Delay - 1e-9 && _timed.Contains(device)),
                _ => false,
            };
            if (t.Mode == TimerMode.None) continue;
            if (want && _timed.Add(device)) changed = true;
            if (!want && _timed.Remove(device)) changed = true;
        }
        return changed;
    }
}
