using System.Windows;
using Microsoft.Win32;
using VoltCAD.Application.Commands;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>
/// Tout ce que le modèle de vue demande à l'écran (boîtes de dialogue, sélecteurs de fichiers, intégration Windows).
/// Implémentation WPF en production, doublure dans les tests : aucun contrôle n'est créé par les ViewModels.
/// </summary>
public interface IUiServices
{
    void Info(string text);
    void Warn(string text);
    void Error(string text);
    /// <summary>Vrai = oui, faux = non, nul = annuler.</summary>
    bool? AskYesNoCancel(string text);
    bool AskYesNo(string text, bool warning = false);
    string? PickOpenFile(string filter, string title);
    string? PickSaveFile(string filter, string title, string defaultExt, string fileName);
    string? PromptText(string title, string label, string initial = "");
    /// <summary>Palette de commandes : identifiant choisi, ou nul.</summary>
    string? ChooseCommand(CommandRegistry registry);
    void ShowShortcutsEditor(MainViewModel vm);
    /// <summary>Fenêtre des réglages de repérage : modifie le brouillon, vrai si validée.</summary>
    bool EditTagSettings(TagSettingsDraft draft);
    /// <summary>Assistant d'E/S d'automate : modifie l'assistant pas à pas, vrai si l'utilisateur demande l'application.</summary>
    bool RunPlcWizard(VoltCAD.Application.Plc.PlcIoWizard wizard);
    /// <summary>Fenêtre « Tableaux et circuits » (non modale).</summary>
    void ShowPowerWindow(MainViewModel vm);
    /// <summary>Fenêtre d'implantation d'armoire : liste « À placer », liste d'implantation, anomalies et exports (non modale).</summary>
    void ShowLayoutWindow(MainViewModel vm);
    void ShowReportsWindow(MainViewModel vm);
    /// <summary>Fenêtre des révisions : liste, comparaison, restauration, renommage, suppression (non modale).</summary>
    void ShowRevisionWindow(MainViewModel vm);
    /// <summary>Fenêtre des extensions : état, diagnostics, approbation par empreinte (non modale).</summary>
    void ShowPluginWindow(MainViewModel vm);
    void ShowExplorerWindow(MainViewModel vm);
    void ShowCatalogWindow(MainViewModel vm);
    void ShowGoToWindow(MainViewModel vm);
    /// <summary>Formulaire générique : à la validation, les champs sont recopiés puis <paramref name="validate"/> rend un message d'erreur (la fenêtre reste ouverte) ou nul.</summary>
    bool EditForm(string title, IReadOnlyList<FormField> fields, Func<string?> validate);
    void UpdateJumpList(IEnumerable<string> recent);
    void RegisterFileAssociation(string exePath);
}

/// <summary>Implémentation WPF.</summary>
public sealed class WpfUiServices : IUiServices
{
    public Window? Owner { get; set; }

    private void Box(string text, MessageBoxImage icon) => MessageBox.Show(Owner, text, "VoltCAD", MessageBoxButton.OK, icon);
    public void Info(string text) => Box(text, MessageBoxImage.Information);
    public void Warn(string text) => Box(text, MessageBoxImage.Warning);
    public void Error(string text) => Box(text, MessageBoxImage.Error);

    public bool? AskYesNoCancel(string text) => MessageBox.Show(Owner, text, "VoltCAD", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
    {
        MessageBoxResult.Yes => true,
        MessageBoxResult.No => false,
        _ => null,
    };

    public bool AskYesNo(string text, bool warning = false) =>
        MessageBox.Show(Owner, text, "VoltCAD", MessageBoxButton.YesNo, warning ? MessageBoxImage.Warning : MessageBoxImage.Question) == MessageBoxResult.Yes;

    public string? PickOpenFile(string filter, string title)
    {
        var dlg = new OpenFileDialog { Filter = filter, Title = title };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? PickSaveFile(string filter, string title, string defaultExt, string fileName)
    {
        var dlg = new SaveFileDialog { Filter = filter, Title = title, DefaultExt = defaultExt, FileName = fileName };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? PromptText(string title, string label, string initial = "") => PromptWindow.Ask(Owner, title, label, initial);

    public string? ChooseCommand(CommandRegistry registry)
    {
        var w = new PaletteWindow(registry) { Owner = Owner };
        return w.ShowDialog() == true ? w.Chosen : null;
    }

    public void ShowShortcutsEditor(MainViewModel vm) => new ShortcutsWindow(vm) { Owner = Owner }.ShowDialog();

    public bool EditTagSettings(TagSettingsDraft draft) => new TagSettingsWindow(draft) { Owner = Owner }.ShowDialog() == true;

    public bool RunPlcWizard(VoltCAD.Application.Plc.PlcIoWizard wizard) => new PlcWizardWindow(wizard) { Owner = Owner }.ShowDialog() == true;

    public void ShowPowerWindow(MainViewModel vm)
    {
        var w = new PowerWindow(vm) { Owner = Owner };
        w.Show();
    }

    public void ShowLayoutWindow(MainViewModel vm) => new LayoutWindow(vm) { Owner = Owner }.Show();
    public void ShowReportsWindow(MainViewModel vm) => new ReportsWindow(vm) { Owner = Owner }.Show();
    public void ShowRevisionWindow(MainViewModel vm) => new RevisionWindow(vm) { Owner = Owner }.Show();
    public void ShowPluginWindow(MainViewModel vm) => new PluginWindow(vm) { Owner = Owner }.Show();
    public void ShowExplorerWindow(MainViewModel vm) => new ExplorerWindow(vm) { Owner = Owner }.Show();
    public void ShowCatalogWindow(MainViewModel vm) => new CatalogWindow(vm) { Owner = Owner }.Show();
    public void ShowGoToWindow(MainViewModel vm) => new GoToWindow(vm) { Owner = Owner }.ShowDialog();

    public bool EditForm(string title, IReadOnlyList<FormField> fields, Func<string?> validate) => new FormWindow(title, fields, validate) { Owner = Owner }.ShowDialog() == true;

    public void UpdateJumpList(IEnumerable<string> recent) => WindowsIntegration.UpdateJumpList(recent);
    public void RegisterFileAssociation(string exePath) => WindowsIntegration.RegisterFileAssociation(exePath);
}
