using System.Globalization;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>draw.wire.multi</c> : jeu de conducteurs (<see cref="MultiWireService.Presets"/>) et pas en mm (nul : formulaire).</summary>
public sealed record MultiWireArgs(string Preset, double Pitch = MultiWireService.DefaultPitch);

/// <summary>Paramètre de <c>edit.repeat.array</c> : nombre de copies et pas en mm (nul : formulaire).</summary>
public sealed record RepeatArgs(int Count, double StepX, double StepY);

/// <summary>Paramètre de <c>contact.from.coil</c> : genre de contact (<c>NormallyOpen</c>, <c>NormallyClosed</c>, <c>Changeover</c>, <c>Power</c>) ; nul : choix proposé.</summary>
public sealed record ContactArgs(string Kind);

/// <summary>Dessin rapide (P23) : accrochage séparé du matériel, fils multiples, répétition à pas constant, contact depuis une bobine, alignement.</summary>
public sealed partial class MainViewModel
{
    private ProjectMacroService? _projectMacros;
    private ProjectDocument? _projectMacrosFor;

    public AlignService Aligner { get; private set; } = null!;
    public ContactFromCoilService ContactSvc { get; private set; } = null!;

    /// <summary>Macros embarquées dans le projet courant.</summary>
    public ProjectMacroService ProjectMacros
    {
        get
        {
            if (_projectMacros == null || !ReferenceEquals(_projectMacrosFor, Doc)) { _projectMacros = new ProjectMacroService(Doc); _projectMacrosFor = Doc; }
            return _projectMacros;
        }
    }

    private void CreateDraftingServices()
    {
        Snapper.SymbolGridEnabled = UiPrefs.SnapSymbolsToGrid;
        Snapper.TextGridEnabled = UiPrefs.SnapTextToGrid;
        Snapper.FrameSnapEnabled = UiPrefs.SnapToFrame;
        Aligner = new AlignService(Doc, Index);
        ContactSvc = new ContactFromCoilService(Doc, Catalog);
        Doc.Changed += (_, e) =>
        {
            if (_macros != null && (e.Kind == ChangeKind.Load || e.Effective.Changes.Any(c => (c.After ?? c.Before) is ProjectMacro))) _macros.Refresh();
        };
    }

    private void RegisterDraftingCommands()
    {
        const string E = "Édition", V = "Affichage", I = "Insertion", M = "F-13", C = "Composants";
        Reg("view.snap.symbols.toggle", "Accrochage à la grille du matériel", V, "F-02", "Shift+F9", _ => ToggleSymbolSnap());
        Reg("view.snap.text.toggle", "Accrochage à la grille des textes", V, "F-02", "Ctrl+F9", _ => ToggleTextSnap());
        Reg("view.snap.quick", "Accrochage à la grille (touche rapide)", V, "F-02", "G", _ => QuickSnapPressed());
        Reg("view.grid.step.next", "Pas de grille suivant (1 / 2,5 / 5 / 10 mm)", V, "F-02", "Shift+G", _ => NextGridStep(), HasFolio);
        Reg("view.snap.frame.toggle", "Accrochage au milieu des colonnes du cadre", V, "F-02", null, _ => ToggleFrameSnap());
        Reg("draw.insert.onwire.toggle", "Pose sur fil : couper le fil sous le symbole", V, "F-04", null, _ => ToggleInsertOnWire());
        Reg("draw.wire.multi","Fils multiples (L1 L2 L3…)", I, "F-04", "Shift+W", p => StartMultiWire(p as MultiWireArgs), HasFolio, isTool: true);
        Reg("edit.repeat.array", "Répéter à pas constant…", E, "F-02", "Ctrl+Shift+D", p => RepeatArray(p as RepeatArgs), HasSelection);
        Reg("contact.from.coil", "Poser un contact de l'équipement…", C, "F-03", "Shift+C", p => ContactFromCoil(p as ContactArgs), HasOneSymbol, sep: true);
        Reg("edit.align.left", "Aligner à gauche", E, "F-02", "Alt+Shift+Left", _ => AlignSelection(AlignMode.Left), HasSelection, sep: true);
        Reg("edit.align.right", "Aligner à droite", E, "F-02", "Alt+Shift+Right", _ => AlignSelection(AlignMode.Right), HasSelection);
        Reg("edit.align.top", "Aligner en haut", E, "F-02", "Alt+Shift+Up", _ => AlignSelection(AlignMode.Top), HasSelection);
        Reg("edit.align.bottom", "Aligner en bas", E, "F-02", "Alt+Shift+Down", _ => AlignSelection(AlignMode.Bottom), HasSelection);
        Reg("edit.align.center.h", "Centrer horizontalement", E, "F-02", "Alt+Shift+H", _ => AlignSelection(AlignMode.CenterHorizontal), HasSelection);
        Reg("edit.align.center.v", "Centrer verticalement", E, "F-02", "Alt+Shift+V", _ => AlignSelection(AlignMode.CenterVertical), HasSelection);
        Reg("edit.distribute.h", "Répartir horizontalement", E, "F-02", "Alt+Shift+J", _ => DistributeSelection(DistributeAxis.Horizontal), HasSelection);
        Reg("edit.distribute.v", "Répartir verticalement", E, "F-02", "Alt+Shift+K", _ => DistributeSelection(DistributeAxis.Vertical), HasSelection);
        Reg("macro.create.project", "Créer une macro du projet depuis la sélection…", I, M, null, p => CreateMacro(p as MacroCreateArgs, toProject: true), HasSelection);
        Reg("macro.project.save", "Enregistrer la macro dans le projet", I, M, null, p => SaveMacroInProject(p as MacroFileArgs));
    }

    // ---------- accrochage ----------

    /// <summary>Durée au-delà de laquelle la touche rapide d'accrochage, relâchée, rétablit l'état d'avant (accrochage « maintenu »), en ms.</summary>
    public const int QuickSnapHoldMs = 400;

    private long? _quickSnapDownAt;
    private string? _quickNotice;

    /// <summary>Horloge en ms de la touche maintenue (remplaçable par les tests).</summary>
    internal Func<long> ClockMs { get; set; } = () => Environment.TickCount64;

    /// <summary>Message bref affiché dans la barre d'état après une bascule rapide (« Grille : activée, pas 5 mm »).</summary>
    public string? QuickNotice { get => _quickNotice; private set => SetProperty(ref _quickNotice, value); }

    private void Notify(string message) { QuickNotice = message; Log(message); }

    private string GridNotice() => Text.Format(Snapper.GridEnabled ? "snap.notice.on" : "snap.notice.off",
        (ActiveFolio != null && Doc.Get<Folio>(ActiveFolio.FolioId) is { } f ? f.GridSpacing : 5).ToString("0.##", Text.Current));

    /// <summary>Touche rapide enfoncée : bascule l'accrochage à la grille ; les répétitions clavier pendant l'appui sont ignorées.</summary>
    private void QuickSnapPressed()
    {
        if (_quickSnapDownAt != null) return;
        _quickSnapDownAt = ClockMs();
        ToggleSnap();
        Notify(GridNotice());
    }

    /// <summary>Touche rapide relâchée : appui long = accrochage le temps de l'appui seulement (l'état d'avant revient).</summary>
    public void QuickSnapReleased(string gesture)
    {
        if (_quickSnapDownAt is not { } down || Registry.CommandFor(gesture) != "view.snap.quick") return;
        _quickSnapDownAt = null;
        if (ClockMs() - down < QuickSnapHoldMs) return;
        ToggleSnap();
        Notify(GridNotice());
    }

    /// <summary>Pas de grille du folio actif suivant dans <see cref="Snapper.GridSteps"/> (une étape d'annulation, enregistré avec le folio).</summary>
    private void NextGridStep()
    {
        if (ActiveFolio == null || Doc.Get<Folio>(ActiveFolio.FolioId) is not { } f) return;
        using (var tx = Doc.Begin(Text.Get("cmd.view.grid.step.next")))
        {
            tx.Update(f with { GridSpacing = Snapper.NextGridStep(f.GridSpacing) });
            tx.Commit();
        }
        ActiveFolio.RaiseRedraw();
        Notify(GridNotice());
    }

    private void ToggleFrameSnap()
    {
        Snapper.FrameSnapEnabled = UiPrefs.SnapToFrame = !Snapper.FrameSnapEnabled;
        SaveUiPrefs();
        Notify(Text.Get(Snapper.FrameSnapEnabled ? "snap.frame.on" : "snap.frame.off"));
    }

    private void ToggleSymbolSnap()
    {
        Snapper.SymbolGridEnabled = UiPrefs.SnapSymbolsToGrid = !Snapper.SymbolGridEnabled;
        SaveUiPrefs();
        Log(Text.Get(Snapper.SymbolGridEnabled ? "p23.snap.symbols.on" : "p23.snap.symbols.off"));
    }

    private void ToggleTextSnap()
    {
        Snapper.TextGridEnabled = UiPrefs.SnapTextToGrid = !Snapper.TextGridEnabled;
        SaveUiPrefs();
        Log(Text.Get(Snapper.TextGridEnabled ? "p23.snap.text.on" : "p23.snap.text.off"));
    }

    /// <summary>Bascule (enregistrée) de la coupe d'un fil à la pose d'un symbole ; Alt à la pose reste possible dans tous les cas.</summary>
    private void ToggleInsertOnWire()
    {
        bool on = !UiPrefs.PrefBool(PrefKeys.InsertOnWire, true);
        StorePreference(PrefKeys.InsertOnWire, on);
        ApplyToolPrefs();
        Log(Text.Get(on ? "p24.onwire.on" : "p24.onwire.off"));
    }

    // ---------- fils multiples ----------

    private static bool TryNumber(string text, out double value) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private void StartMultiWire(MultiWireArgs? args)
    {
        var f = ActiveFolio!;
        var presets = MultiWireService.Presets;
        if (args == null)
        {
            string choice = presets[0].Name + " (" + presets[0].Summary + ")", pitch = MultiWireService.DefaultPitch.ToString(CultureInfo.CurrentCulture);
            var names = presets.Select(p => p.Name + " (" + p.Summary + ")").ToList();
            var fields = new List<FormField>
            {
                new(Text.Get("p23.mw.field.preset"), () => choice, v => choice = v, names),
                new(Text.Get("p23.mw.field.pitch"), () => pitch, v => pitch = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.draw.wire.multi"), fields, () => TryNumber(pitch, out var d) && d >= MultiWireService.MinPitch && d <= MultiWireService.MaxPitch
                    ? null : Text.Format("p23.mw.pitch", MultiWireService.MinPitch, MultiWireService.MaxPitch))) return;
            TryNumber(pitch, out var parsed);
            args = new MultiWireArgs(presets[Math.Max(0, names.IndexOf(choice))].Id, parsed);
        }
        if (MultiWireService.Find(args.Preset) is not { } preset) { Refuse(Text.Format("p23.mw.unknown", args.Preset)); return; }
        f.SetTool(new MultiWireTool(f.Context, preset, args.Pitch));
        Log(Text.Format("p23.mw.hint", preset.Summary, args.Pitch.ToString("0.##", CultureInfo.CurrentCulture)));
    }

    // ---------- répétition ----------

    private void RepeatArray(RepeatArgs? args)
    {
        var f = ActiveFolio!;
        var ids = f.Selection.Ids.ToList();
        if (args == null)
        {
            var box = ids.Select(Index.BoundsOf).Aggregate(Rect2.Empty, (u, b) => u.Union(b));
            double grid = Doc.Get<Folio>(f.FolioId)?.GridSpacing ?? 5;
            double defX = box.IsEmpty || grid <= 0 ? 0 : Math.Ceiling((box.Width + grid) / grid) * grid;
            string count = "3", sx = defX.ToString("0.##", CultureInfo.CurrentCulture), sy = "0";
            var fields = new List<FormField>
            {
                new(Text.Get("p23.repeat.field.count"), () => count, v => count = v),
                new(Text.Get("p23.repeat.field.stepx"), () => sx, v => sx = v),
                new(Text.Get("p23.repeat.field.stepy"), () => sy, v => sy = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.edit.repeat.array"), fields, () =>
                    int.TryParse(count.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= LammeCAD.Application.Clipboard.ClipboardService.MaxRepeat
                    && TryNumber(sx, out _) && TryNumber(sy, out _) ? null : Text.Format("p23.repeat.count", LammeCAD.Application.Clipboard.ClipboardService.MaxRepeat))) return;
            TryNumber(sx, out var dx); TryNumber(sy, out var dy);
            args = new RepeatArgs(int.Parse(count.Trim(), CultureInfo.InvariantCulture), dx, dy);
        }
        var res = ClipboardSvc.Repeat(f.FolioId, ids, args.Count, new Vector2(args.StepX, args.StepY));
        if (res.Ok) f.Selection.Set(res.Pasted);
        ReportPaste(res);
    }

    // ---------- contact depuis une bobine ----------

    private void ContactFromCoil(ContactArgs? args)
    {
        var f = ActiveFolio!;
        var symbol = SelectedSymbols()[0];
        var coil = ContactSvc.CoilOf(symbol);
        if (coil == null) { Refuse(Text.Get("p23.contact.nocoil")); return; }
        if (coil.Tag.Trim().Length == 0) { Refuse(Text.Get("p23.contact.notag")); return; }
        var choices = ContactSvc.Available(symbol);
        if (choices.Count == 0) { Refuse(Text.Format("p23.contact.none", coil.Tag)); return; }
        ContactChoice? chosen = args != null ? choices.FirstOrDefault(c => string.Equals(c.Kind.ToString(), args.Kind, StringComparison.OrdinalIgnoreCase)) : null;
        if (chosen == null && args != null) { Refuse(Text.Format("p23.contact.unavailable", args.Kind, coil.Tag)); return; }
        if (chosen == null)
        {
            var labels = choices.Select(c => c.Label).ToList();
            string pick = labels[0];
            if (!Ui.EditForm(Text.Format("p23.contact.title", coil.Tag), new List<FormField> { new(Text.Get("p23.contact.field"), () => pick, v => pick = v, labels) }, () => null)) return;
            chosen = choices[Math.Max(0, labels.IndexOf(pick))];
        }
        f.SetTool(new InsertSymbolTool(f.Context, chosen.SymbolKey, coil.Tag.Trim()));
        Log(Text.Format("p23.contact.hint", chosen.SymbolName, coil.Tag));
    }

    // ---------- alignement ----------

    private void AlignSelection(AlignMode mode)
    {
        var f = ActiveFolio!;
        Report(Aligner.Align(f.FolioId, f.Selection.Ids.ToList(), mode));
    }

    private void DistributeSelection(DistributeAxis axis)
    {
        var f = ActiveFolio!;
        Report(Aligner.Distribute(f.FolioId, f.Selection.Ids.ToList(), axis));
    }

    // ---------- macros du projet ----------

    private void SaveMacroInProject(MacroFileArgs? args)
    {
        var name = ChosenMacro(args?.Name);
        if (name == null) { Refuse(Text.Get("p20.select.none")); return; }
        if (ProjectMacros.Contains(name)) { Log(Text.Format("p23.macro.already", name)); return; }
        var r = FindMacro(name);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        if (ProjectMacros.Save(r.Value!, overwrite: false) is { } err) { Refuse(err); return; }
        Log(Text.Format("p23.macro.saved", name, r.Value!.Fragment.Items.Count));
        Macros.Refresh();
    }
}
