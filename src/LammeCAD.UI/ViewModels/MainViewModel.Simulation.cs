using LammeCAD.Application.Localization;
using LammeCAD.Application.Simulation;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Mode Simulation de la commande (Ctrl+F6) : les folios passent à l'outil <see cref="SimulateTool"/>, un clic actionne boutons,
/// interrupteurs et capteurs, le rendu colore les potentiels sous tension. Rien n'est écrit dans le document ni dans le fichier ;
/// toute modification du projet arrête la simulation.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Pas de l'horloge des temporisations, en secondes.</summary>
    public const double SimulationTick = 0.1;

    private SimulationSession? _simulation;
    private System.Windows.Threading.DispatcherTimer? _simTimer;
    private string _simLast = "";

    public SimulationSession? Simulation => _simulation;
    public bool IsSimulating => _simulation != null;

    private void RegisterSimulationCommands()
    {
        const string V = "Vérification";
        Reg("sim.toggle", "Simulation de la commande", V, "F-15", "Ctrl+F6", _ => Guard(ToggleSimulation), _ => HasFolio(null));
        Reg("sim.reset", "Remettre la simulation au repos", V, "F-15", null, _ => _simulation?.Reset(), _ => IsSimulating);
    }

    private void ToggleSimulation()
    {
        if (IsSimulating) { StopSimulation(); return; }
        Potentials.Recompute();
        _simulation = new SimulationSession(Doc.Entities, Catalog, Potentials.Result);
        _simulation.Changed += OnSimulationChanged;
        _simLast = "";
        foreach (var f in Folios) f.SetTool(new SimulateTool(f.Context, _simulation));
        if (System.Windows.Application.Current != null)
        {
            _simTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(SimulationTick) };
            _simTimer.Tick += (_, _) => { if (_simulation is { TimerPending: true } s) s.Advance(SimulationTick); };
            _simTimer.Start();
        }
        Notify(Text.Get("sim.on"));
        OnSimulationChanged();
        OnPropertyChanged(nameof(IsSimulating));
    }

    /// <summary>Quitte le mode Simulation : outils de sélection, surbrillance effacée (état de vue seul).</summary>
    internal void StopSimulation()
    {
        if (_simulation == null) return;
        _simulation.Changed -= OnSimulationChanged;
        _simulation = null;
        _simTimer?.Stop();
        _simTimer = null;
        Options.Simulation = null;
        foreach (var f in Folios)
        {
            if (f.Tool is SimulateTool) ReturnToSelect(f);
            f.RaiseRedraw();
        }
        Notify(Text.Get("sim.off"));
        OnPropertyChanged(nameof(IsSimulating));
    }

    /// <summary>Fait avancer l'horloge simulée (tests, et minuterie de l'interface).</summary>
    internal void AdvanceSimulation(double seconds) => _simulation?.Advance(seconds);

    private void OnSimulationChanged()
    {
        if (_simulation is not { } s) return;
        var st = s.State;
        var actuated = new HashSet<EntityId>();
        foreach (var e in Doc.Entities.OfType<SymbolInstance>())
            if (s.ManualDeviceOf(e.Id) is { } d && s.Manual.Contains(d)) actuated.Add(e.Id);
        foreach (var id in st.PoweredSymbols)
            if (Doc.Get<SymbolInstance>(id) is { } sym && Catalog.Find(sym.SymbolKey)?.Role == LammeCAD.Domain.Symbols.SymbolRole.Coil) actuated.Add(id);
        Options.Simulation = new SimulationHighlight(st.LiveWires, st.PoweredSymbols, actuated, st.Shorts.SelectMany(x => x.Wires).ToHashSet());
        var message = st.Shorts.Count > 0 ? Text.Format("sim.short", string.Join(" / ", st.Shorts.Select(x => string.Join("-", x.Names))))
            : st.Oscillating ? Text.Get("sim.oscillating")
            : Text.Format("sim.state", st.EnergizedDevices.Count == 0 ? "—" : string.Join(", ", st.EnergizedDevices.Order(StringComparer.Ordinal)));
        if (message != _simLast) { _simLast = message; Log(message); }
        foreach (var f in Folios) f.RaiseRedraw();
    }
}
