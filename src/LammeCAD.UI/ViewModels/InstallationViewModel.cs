using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Automation;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Automation;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>Récepteur saisi ; <see cref="Current"/>, <see cref="Equipment"/> et <see cref="Section"/> suivent la saisie.</summary>
public sealed class ReceiverRow : ObservableObject
{
    private readonly InstallationViewModel _owner;
    private string _name, _power, _amps, _length;
    private MotorStart _start;
    private CircuitUse? _circuit;

    internal ReceiverRow(InstallationViewModel owner, string name, string power, MotorStart start = MotorStart.Direct, string amps = "", CircuitUse? circuit = null, string length = "")
    {
        _owner = owner; _name = name; _power = power; _start = start; _amps = amps; _length = length; _circuit = circuit;
        Update();
    }

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Power { get => _power; set { if (SetProperty(ref _power, value)) Update(); } }
    public string Amps { get => _amps; set { if (SetProperty(ref _amps, value)) Update(); } }
    /// <summary>Longueur du câble (m), facultative.</summary>
    public string Length { get => _length; set { if (SetProperty(ref _length, value)) Update(); } }
    public MotorStart Start { get => _start; set { if (SetProperty(ref _start, value)) { Update(); OnPropertyChanged(nameof(StartIndex)); } } }
    /// <summary>Usage du circuit ; nul pour un moteur.</summary>
    public CircuitUse? Circuit { get => _circuit; set { if (SetProperty(ref _circuit, value)) { Update(); OnPropertyChanged(nameof(StartIndex)); } } }

    /// <summary>Rang dans <see cref="InstallationViewModel.Starts"/> : les démarrages de moteur, puis les usages de circuit.</summary>
    public int StartIndex
    {
        get => _circuit is { } u ? Motors + (int)u : (int)_start;
        set
        {
            if (value >= Motors) { Circuit = (CircuitUse)(value - Motors); return; }
            _circuit = null;
            _start = (MotorStart)Math.Max(0, value);
            Update();
        }
    }

    private static readonly int Motors = Enum.GetValues<MotorStart>().Length;

    public string Current { get; private set; } = "";
    public string Equipment { get; private set; } = "";
    /// <summary>Section du câble et chute de tension.</summary>
    public string Section { get; private set; } = "";
    /// <summary>Remarques du dimensionnement (info-bulle), ou motif d'une saisie illisible.</summary>
    public string Notes { get; private set; } = "";

    internal string? Error => _name.Trim().Length == 0 ? Text.Get("auto.err.name") : MainViewModel.FeederError(_power, _amps, _owner.Voltage, _length);

    internal Receiver ToReceiver() => new(_name.Trim(), ReferenceProfiles.ParsePower(_power)!.Value, _start, MainViewModel.ParseNumber(_amps), _circuit, CableDrop.ParseLength(_length));

    internal void Update()
    {
        if (MainViewModel.FeederError(_power, _amps, _owner.Voltage, _length) is { } error) { Current = Section = ""; Equipment = Notes = error; }
        else if (_circuit is { } use)
        {
            var c = _owner.Main.EquipmentSelector.Circuits.Design(new CircuitRequest(use, ReferenceProfiles.ParsePower(_power)!.Value, MainViewModel.ParseNumber(_owner.Voltage)!.Value,
                _owner.PreferredManufacturer, MainViewModel.ParseNumber(_amps), CableDrop.ParseLength(_length)));
            Current = ReferenceProfiles.Format(c.Current) + " A";
            Section = AutomationTexts.Cable(c.Section, c.Drop);
            Equipment = c.Notes.Contains(CircuitNote.Overload) ? Text.Get("auto.circuit.note.overload") : AutomationTexts.Equipment(c);
            Notes = AutomationTexts.Describe(c);
        }
        else
        {
            var d = _owner.Main.EquipmentSelector.Design(new MotorFeederRequest(ReferenceProfiles.ParsePower(_power)!.Value, _start, MainViewModel.ParseNumber(_owner.Voltage)!.Value,
                Manufacturer: _owner.PreferredManufacturer, NameplateCurrent: MainViewModel.ParseNumber(_amps), Length: CableDrop.ParseLength(_length)));
            Current = d.Current is { } a ? ReferenceProfiles.Format(a) + " A" : "";
            Section = AutomationTexts.Cable(d.Section, d.Drop);
            Equipment = AutomationTexts.Equipment(d);
            Notes = AutomationTexts.Describe(d);
        }
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>Fenêtre « schéma depuis la liste des récepteurs » : saisie, dimensionnement immédiat, dessin.</summary>
public sealed class InstallationViewModel : ObservableObject
{
    private string _voltage = "400";
    private int _manufacturer;

    public InstallationViewModel(MainViewModel main)
    {
        Main = main;
        Manufacturers = main.EquipmentSelector.AllManufacturers.Prepend(Text.Get("auto.any")).ToList();
        Add();
    }

    public MainViewModel Main { get; }
    public ObservableCollection<ReceiverRow> Rows { get; } = new();
    public IReadOnlyList<string> Manufacturers { get; }
    public IReadOnlyList<string> Starts { get; } = Enum.GetValues<MotorStart>().Select(InstallationPlanner.StartLabel).Concat(Enum.GetValues<CircuitUse>().Select(InstallationPlanner.UseLabel)).ToList();
    public bool Supply { get; set; } = true;
    public bool EmergencyStop { get; set; } = true;
    public string Voltage { get => _voltage; set { if (SetProperty(ref _voltage, value)) UpdateAll(); } }
    public int ManufacturerIndex { get => _manufacturer; set { if (SetProperty(ref _manufacturer, Math.Max(0, value))) UpdateAll(); } }
    public string PreferredManufacturer => _manufacturer == 0 ? "" : Manufacturers[_manufacturer];
    /// <summary>Résultat de la dernière lecture de tableau.</summary>
    public string Status { get; private set; } = "";

    private void UpdateAll() { foreach (var r in Rows) r.Update(); }

    public void Add() => Rows.Add(new ReceiverRow(this, Text.Format("auto.default.receiver", Rows.Count + 1), "1,5"));

    public void Remove(ReceiverRow row) => Rows.Remove(row);

    /// <summary>Lit un tableau Excel ou CSV : nom, puissance, démarrage ou usage, courant, longueur du câble. La ligne d'en-tête n'est pas un récepteur.</summary>
    public void Import(string? path = null)
    {
        path ??= Main.Ui.PickOpenFile(Text.Get("x.filter.TableOpenFilter"), Text.Get("auto.inst.title"));
        if (string.IsNullOrEmpty(path)) return;
        var table = TabularReader.ReadTable(path);
        var (receivers, errors) = InstallationPlanner.ParseReceivers(string.Join('\n', table.Rows.Select(r => string.Join(';', r.Cells.Take(5).Select(c => c.Replace(';', ',').Replace('\n', ' '))))));
        foreach (var e in errors) Main.Log((e.Line > 0 ? table.Rows[e.Line - 1].Line + " : " : "") + e.Text);
        if (receivers.Count > 0) Rows.Clear();
        foreach (var r in receivers) Rows.Add(new ReceiverRow(this, r.Name, ReferenceProfiles.Format(r.Power), r.Start, r.NameplateCurrent is { } a ? ReferenceProfiles.Format(a) : "", r.Circuit, r.Length is { } l ? ReferenceProfiles.Format(l) : ""));
        Status = Text.Format("auto.inst.imported", receivers.Count, errors.Count(e => e.Line > 0));
        OnPropertyChanged(nameof(Status));
    }

    /// <summary>Dessine ; faux si la saisie est à corriger ou si le schéma n'a pas pu être dessiné.</summary>
    public bool Generate()
    {
        var error = Rows.Count == 0 ? Text.Get("auto.err.empty")
            : Rows.Count > InstallationPlanner.MaxReceivers ? Text.Format("auto.recv.toomany", Rows.Count, InstallationPlanner.MaxReceivers)
            : Rows.Select(r => r.Error).FirstOrDefault(e => e != null);
        if (error != null) { Main.Ui.Warn(error); return false; }
        return Main.GenerateInstallation(new InstallationRequest(Rows.Select(r => r.ToReceiver()).ToList(), MainViewModel.ParseNumber(_voltage)!.Value, PreferredManufacturer, Supply, EmergencyStop));
    }
}
