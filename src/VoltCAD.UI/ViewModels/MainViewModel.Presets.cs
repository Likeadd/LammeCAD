using VoltCAD.Application.Localization;
using VoltCAD.UI.Workspaces;

namespace VoltCAD.UI.ViewModels;

/// <summary>Dispositions de travail intégrées et affichage des panneaux (spec 18 § 9, L7-h). État de vue seulement, hors document.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Affiche ou masque un panneau (<c>ContentId</c>) ; posé par la fenêtre principale.</summary>
    public Action<string>? TogglePanel { get; set; }

    /// <summary>La disposition d'un préréglage vient d'être appliquée : la fenêtre montre ses vues.</summary>
    public event Action<LayoutPreset>? PresetApplied;

    partial void RegisterLayoutPresetCommands()
    {
        const string W = "Fenêtre";
        Reg("window.workspace.preset", "Disposition de travail…", W, "F-20", null, p => ApplyPreset(p as string), sep: true);
        void Panel(string id, string title, bool sep = false) => Reg("window.panel." + id, title, W, "F-17", null, _ => ToggleLayoutPanel(id), sep: sep);
        Panel("explorer", "Panneau Explorateur", sep: true);
        Panel("history", "Panneau Historique");
        Panel("layers", "Panneau Calques");
        Panel("results", "Panneau Diagnostic");
        Panel("properties", "Panneau Inspecteur");
        Panel("library", "Panneau Bibliothèque");
        Panel("preview", "Panneau Aperçu");
        Reg("window.space.toggle", "Espace de travail…", W, "F-20", null, p => ToggleSpace(p as string));
    }

    /// <summary>Ouvre (ou referme, au re-clic) l'espace de travail du rail ; sans paramètre, laisse choisir dans la liste. Habillage classique : passe d'abord à « Épuré ».</summary>
    private void ToggleSpace(string? id)
    {
        if (id == null)
        {
            var spaces = Chrome.Spaces;
            var titles = spaces.Select(s => Text.Get(s.TitleKey)).ToList();
            if (ChooseIndex(Text.Get("chrome.rail.name"), Text.Get("chrome.rail.name"), titles) is not { } i) return;
            id = spaces[i].Id;
        }
        if (!Chrome.IsEpure) ApplyPreset("epure");
        Chrome.Toggle(id);
    }

    /// <summary>
    /// Disposition au premier affichage de la fenêtre : premier lancement depuis P17 = « Épuré » (les dispositions enregistrées ne sont pas touchées),
    /// sinon la dernière disposition.
    /// </summary>
    public void StartLayout()
    {
        if (Chrome.IsFirstRun && ApplyLayout != null)
        {
            if (ApplyLayout(LayoutPresets.Xml("epure")) is { } error) Log(Text.Format("p14.ws.apply.fail", error));
            Chrome.SetMode(InterfaceMode.Epure);
            return;
        }
        // aucune dernière disposition (réglages neufs ou supprimés) : en épuré, la disposition du préréglage « Épuré », jamais les panneaux ancrés par défaut du XAML
        if (ApplyLayout != null && Chrome.IsEpure && !Workspaces.LoadLast().IsOk)
        {
            if (ApplyLayout(LayoutPresets.Xml("epure")) is { } error) Log(Text.Format("p14.ws.apply.fail", error));
            return;
        }
        RestoreLastLayout();
    }

    private void ToggleLayoutPanel(string id)
    {
        if (TogglePanel == null) { Ui.Warn(Text.Get("p14.ws.unavailable")); return; }
        TogglePanel(id);
    }

    /// <summary>Applique un préréglage (<paramref name="id"/> nul : choix dans la liste) : disposition, vues, puis sa commande existante.</summary>
    private void ApplyPreset(string? id)
    {
        if (ApplyLayout == null) { Ui.Warn(Text.Get("p14.ws.unavailable")); return; }
        if (id == null)
        {
            var titles = LayoutPresets.All.Select(p => Text.Get(p.TitleKey)).ToList();
            if (ChooseIndex(Text.Get("layouts.preset.pick"), Text.Get("layouts.preset.pick"), titles) is not { } i) return;
            id = LayoutPresets.All[i].Id;
        }
        if (LayoutPresets.Find(id) is not { } preset) { Log(Text.Format("layouts.preset.unknown", id)); return; }
        if (ApplyLayout(LayoutPresets.Xml(preset.Id)) is { } error) { Ui.Warn(Text.Format("p14.ws.apply.fail", error)); return; }
        Chrome.SetMode(preset.Interface);
        SetLastWorkspace(null);
        PresetApplied?.Invoke(preset);
        Log(Text.Format("layouts.preset.applied", Text.Get(preset.TitleKey)));
        if (preset.Command != null) Registry.Execute(preset.Command);
    }
}
