using LammeCAD.Application.Localization;
using System.Windows;
using Microsoft.Win32;
using LammeCAD.Application.Commands;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Nature d'un export ouvert par la fenêtre d'export.</summary>
public enum ExportMode { Lists, Pdf, Dxf, Dwg }

/// <summary>
/// Tout ce que le modèle de vue demande à l'écran (boîtes de dialogue, sélecteurs de fichiers, intégration Windows).
/// Implémentation WPF en production, doublure dans les tests : aucun contrôle n'est créé par les ViewModels.
/// </summary>
public interface IUiServices
{
    void Info(string text);
    /// <summary>Fenêtre « À propos » : texte et bouton ouvrant les licences des composants tiers.</summary>
    void ShowAbout(string text, string licensesLabel, Action openLicenses);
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
    /// <summary>Ouvre un fichier avec l'application associée du système.</summary>
    void OpenDocument(string path);
    /// <summary>Fenêtre d'aide (non modale) ouverte sur une page installée ; faux = fenêtre non fournie.</summary>
    bool ShowHelp(string path) => false;
    /// <summary>Fenêtre des réglages de repérage : modifie le brouillon, vrai si validée.</summary>
    bool EditTagSettings(TagSettingsDraft draft);
    /// <summary>Grille d'attributs (composant et symbole) : modifie la grille, <paramref name="validate"/> rend une erreur (fenêtre maintenue) ou nul ; vrai si validée.</summary>
    bool EditAttributes(AttributeGridViewModel grid, Func<string?> validate);
    /// <summary>Assistant d'E/S d'automate : modifie l'assistant pas à pas, vrai si l'utilisateur demande l'application.</summary>
    bool RunPlcWizard(LammeCAD.Application.Plc.PlcIoWizard wizard);
    /// <summary>Configurateur d'automate (cartes par référence, mnémoniques) : vrai = appliquer.</summary>
    bool EditPlcConfiguration(LammeCAD.Application.Plc.PlcConfigurator configurator) => false;
    /// <summary>Choix guidé du matériel (catégories, critères, référence) : vrai = validé, <see cref="EquipmentPickerViewModel.Result"/> renseigné.</summary>
    bool PickEquipment(EquipmentPickerViewModel picker) => false;
    /// <summary>Choix d'un symbole par son dessin : clé choisie, nul = annulé, vide = fenêtre non fournie (saisie de la clé).</summary>
    string? PickSymbol(SymbolPickerViewModel picker) => "";
    /// <summary>Choix d'un dossier, ou nul.</summary>
    string? PickFolder(string title) => null;
    /// <summary>Propriétés du composant (nom, références) : vrai = appliquées, faux = annulé, nul = fenêtre non fournie (formulaire générique utilisé).</summary>
    bool? EditComponentProperties(ComponentPropertiesForm form) => null;
    /// <summary>Fenêtre « Tableaux et circuits » (non modale).</summary>
    void ShowPowerWindow(MainViewModel vm);
    /// <summary>Fenêtre d'implantation d'armoire : liste « À placer », liste d'implantation, anomalies et exports (non modale).</summary>
    void ShowLayoutWindow(MainViewModel vm);
    void ShowReportsWindow(MainViewModel vm);
    /// <summary>Fenêtre des révisions : liste, comparaison, restauration, renommage, suppression (non modale).</summary>
    void ShowRevisionWindow(MainViewModel vm);
    /// <summary>Fenêtre des extensions : état, diagnostics, approbation par empreinte (non modale).</summary>
    void ShowPluginWindow(MainViewModel vm);
    /// <summary>Fenêtre d'import de listes (aperçu, correspondance des colonnes, application) ; <paramref name="kind"/> : nature présélectionnée.</summary>
    void ShowImportWindow(MainViewModel vm, LammeCAD.Domain.Exchange.ExchangeKind? kind);
    /// <summary>Fenêtre d'import d'un dessin DXF (aperçu Skia, options, compteurs) sur le fichier choisi.</summary>
    void ShowDxfImportWindow(MainViewModel vm, string path);
    /// <summary>Fenêtre d'export (listes, PDF ou DXF) : formats, sélection de folios, dossier, remplacement.</summary>
    void ShowExportWindow(MainViewModel vm, ExportMode mode);
    /// <summary>Mise en page d'impression et formulaire du cartouche (<paramref name="titleBlock"/> : onglet cartouche).</summary>
    void ShowPageSetupWindow(MainViewModel vm, bool titleBlock);
    void ShowPrintPreviewWindow(MainViewModel vm);
    /// <summary>Boîte d'impression Windows puis impression vectorielle du travail.</summary>
    void PrintPages(MainViewModel vm, LammeCAD.Application.Printing.PrintPlan plan);
    void ShowExplorerWindow(MainViewModel vm);
    void ShowCatalogWindow(MainViewModel vm);
    void ShowGoToWindow(MainViewModel vm);
    /// <summary>Fenêtre « Apparence » (modale : aperçu en direct sur la fenêtre principale, Annuler restaure l'état d'avant).</summary>
    void ShowAppearanceWindow(MainViewModel vm);
    /// <summary>Formulaire générique : à la validation, les champs sont recopiés puis <paramref name="validate"/> rend un message d'erreur (la fenêtre reste ouverte) ou nul.</summary>
    bool EditForm(string title, IReadOnlyList<FormField> fields, Func<string?> validate);
    void UpdateJumpList(IEnumerable<string> recent);
    void RegisterFileAssociation(string exePath);
    /// <summary>
    /// Dialogue « Nouveau projet » (nom, client, emplacement, modèle, aperçu) : vrai = créer avec <paramref name="form"/> rempli, faux = annulé,
    /// nul = dialogue non fourni par cette implémentation (le formulaire générique des propriétés est alors utilisé).
    /// </summary>
    bool? AskNewProject(NewProjectForm form) => null;
    /// <summary>Dialogue « Nouveau folio » (type, nom, position) : vrai = créer avec <paramref name="form"/> rempli, faux = annulé, nul = dialogue non fourni.</summary>
    bool? AskNewFolio(NewFolioForm form) => null;
    /// <summary>Fenêtre de proposition de mise à jour : choix de l'utilisateur, nul = fenêtre non fournie (question générique).</summary>
    UpdateChoice? AskUpdate(UpdateOffer offer) => null;
    /// <summary>Assistant d'import (L7-g) ; sans effet tant qu'aucune implémentation ne le fournit.</summary>
    void ShowImportAssistant(MainViewModel vm) { }
    /// <summary>Recherche globale Ctrl+K (L7-c) ; sans effet tant qu'aucune implémentation ne la fournit.</summary>
    void ShowGlobalSearch(MainViewModel vm) { }
    /// <summary>Recherche rapide de symbole au curseur (touche S) ; faux (par défaut) = non fournie, la bibliothèque s'ouvre à la place.</summary>
    bool ShowSymbolSearch(MainViewModel vm) => false;
    /// <summary>Fenêtre « Paramètres » (non modale) ; sans effet tant qu'aucune implémentation ne la fournit.</summary>
    void ShowSettingsWindow(MainViewModel vm, string? section = null) { }
    /// <summary>Explorateur de folios (liste et actions de dossier), une seule fenêtre à la fois.</summary>
    void ShowFolioExplorer(MainViewModel vm) { }
    /// <summary>Explorateur de données du projet (tableaux repères, fils, bornes, câbles ; modification en masse), une seule fenêtre à la fois.</summary>
    void ShowDataExplorer(MainViewModel vm) { }
    /// <summary>Aide-mémoire imprimable des raccourcis ; sans effet par défaut.</summary>
    void ShowShortcutSheet(MainViewModel vm) { }

    /// <summary>Écran d'accueil (nouveau projet, ouverture, projets récents).</summary>
    void ShowStartScreen(MainViewModel vm) { }
    /// <summary>Vrai : au lancement sans fichier, un projet enregistré sur disque est exigé (<see cref="PickRequiredStart"/>). Faux par défaut.</summary>
    bool RequiresProjectAtStart => false;
    /// <summary>Écran d'accueil obligatoire : commande choisie (et son paramètre), nulle si l'utilisateur le ferme (l'application se ferme alors).</summary>
    (string Id, object? Parameter)? PickRequiredStart(MainViewModel vm) => null;
    /// <summary>Dossier proposé d'abord par les sélecteurs de fichiers (nul : celui du système).</summary>
    void SetDefaultDirectory(string? directory) { }
}

/// <summary>Implémentation WPF.</summary>
public sealed class WpfUiServices : IUiServices
{
    public Window? Owner { get; set; }

    private string? _defaultDirectory;
    public void SetDefaultDirectory(string? directory) => _defaultDirectory = directory;

    // Boîtes traduites dans la langue de l'interface (MessageBox prend ses boutons dans la langue de Windows).
    public void ShowAbout(string text, string licensesLabel, Action openLicenses) => MessageWindow.Show(Owner, text, link: (licensesLabel, openLicenses));
    public void Info(string text) => MessageWindow.Show(Owner, text, MessageButtons.Ok, MessageKind.Info);
    public void Warn(string text) => MessageWindow.Show(Owner, text, MessageButtons.Ok, MessageKind.Warning);
    public void Error(string text) => MessageWindow.Show(Owner, text, MessageButtons.Ok, MessageKind.Error);

    public bool? AskYesNoCancel(string text) => MessageWindow.Show(Owner, text, MessageButtons.YesNoCancel, MessageKind.Question);

    public bool AskYesNo(string text, bool warning = false) =>
        MessageWindow.Show(Owner, text, MessageButtons.YesNo, warning ? MessageKind.Warning : MessageKind.Question) == true;

    public string? PickOpenFile(string filter, string title)
    {
        var dlg = new OpenFileDialog { Filter = filter, Title = title };
        if (_defaultDirectory != null && Directory.Exists(_defaultDirectory)) dlg.InitialDirectory = _defaultDirectory;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? PickSaveFile(string filter, string title, string defaultExt, string fileName)
    {
        var dlg = new SaveFileDialog { Filter = filter, Title = title, DefaultExt = defaultExt, FileName = fileName };
        if (_defaultDirectory != null && Directory.Exists(_defaultDirectory)) dlg.InitialDirectory = _defaultDirectory;
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? PromptText(string title, string label, string initial = "") => PromptWindow.Ask(Owner, title, label, initial);

    public string? ChooseCommand(CommandRegistry registry)
    {
        var w = new PaletteWindow(registry) { Owner = Owner };
        return w.ShowDialog() == true ? w.Chosen : null;
    }

    public void ShowShortcutsEditor(MainViewModel vm) => new ShortcutsWindow(vm) { Owner = Owner }.ShowDialog();
    public void OpenDocument(string path) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    public bool ShowHelp(string path) { HelpWindow.ShowSingle(path, Owner, OpenDocument); return true; }

    public bool EditTagSettings(TagSettingsDraft draft) => new TagSettingsWindow(draft) { Owner = Owner }.ShowDialog() == true;

    public bool RunPlcWizard(LammeCAD.Application.Plc.PlcIoWizard wizard) => new PlcWizardWindow(wizard) { Owner = Owner }.ShowDialog() == true;
    public bool EditPlcConfiguration(LammeCAD.Application.Plc.PlcConfigurator configurator) => new PlcConfiguratorWindow(configurator) { Owner = Owner }.ShowDialog() == true;
    /// <summary>Ouverte depuis les propriétés du composant, la fenêtre est posée au-dessus d'elles.</summary>
    public string? PickSymbol(SymbolPickerViewModel picker) => new SymbolPickerWindow(picker) { Owner = Owner }.ShowDialog() == true ? picker.Selected?.Key : null;
    public string? PickFolder(string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dlg.ShowDialog(Owner) == true ? dlg.FolderName : null;
    }
    public bool PickEquipment(EquipmentPickerViewModel picker) =>
        new EquipmentPickerWindow(picker) { Owner = System.Windows.Application.Current?.Windows.OfType<ComponentPropertiesWindow>().FirstOrDefault(w => w.IsActive) ?? Owner }.ShowDialog() == true;
    public bool? EditComponentProperties(ComponentPropertiesForm form) => new ComponentPropertiesWindow(form) { Owner = Owner }.ShowDialog() == true;

    public void ShowPowerWindow(MainViewModel vm)
    {
        var w = new PowerWindow(vm) { Owner = Owner };
        w.Show();
    }

    public void ShowLayoutWindow(MainViewModel vm) => new LayoutWindow(vm) { Owner = Owner }.Show();
    public void ShowReportsWindow(MainViewModel vm) => new ReportsWindow(vm) { Owner = Owner }.Show();
    public void ShowRevisionWindow(MainViewModel vm) => new RevisionWindow(vm) { Owner = Owner }.Show();
    public void ShowPluginWindow(MainViewModel vm) => new PluginWindow(vm) { Owner = Owner }.Show();
    public void ShowImportWindow(MainViewModel vm, LammeCAD.Domain.Exchange.ExchangeKind? kind) => new ImportWindow(vm, kind) { Owner = Owner }.Show();
    public void ShowDxfImportWindow(MainViewModel vm, string path) => new DxfImportWindow(vm, path) { Owner = Owner }.Show();
    public void ShowExportWindow(MainViewModel vm, ExportMode mode) => new ExportWindow(vm, mode) { Owner = Owner }.ShowDialog();
    public void ShowPageSetupWindow(MainViewModel vm, bool titleBlock) => new PageSetupWindow(vm, titleBlock) { Owner = Owner }.ShowDialog();
    public void ShowPrintPreviewWindow(MainViewModel vm) => new PrintPreviewWindow(vm) { Owner = Owner }.Show();

    public void PrintPages(MainViewModel vm, LammeCAD.Application.Printing.PrintPlan plan)
    {
        var dlg = new System.Windows.Controls.PrintDialog { PageRangeSelection = System.Windows.Controls.PageRangeSelection.AllPages };
        if (dlg.ShowDialog() != true) return;
        dlg.PrintDocument(new Printing.FolioPaginator(plan.Pages, plan.Settings.Monochrome), Text.Get("uiservices.001") + (vm.Doc.Info?.Name ?? "projet"));
    }

    public void ShowExplorerWindow(MainViewModel vm) => new ExplorerWindow(vm) { Owner = Owner }.Show();
    public void ShowCatalogWindow(MainViewModel vm) => new CatalogWindow(vm) { Owner = Owner }.Show();
    public void ShowGoToWindow(MainViewModel vm) => new GoToWindow(vm) { Owner = Owner }.ShowDialog();
    public void ShowAppearanceWindow(MainViewModel vm) => new AppearanceWindow(new AppearanceViewModel(vm, AppearanceViewModel.InstalledFontNames())) { Owner = Owner }.ShowDialog();

    public bool EditForm(string title, IReadOnlyList<FormField> fields, Func<string?> validate) => new FormWindow(title, fields, validate) { Owner = Owner }.ShowDialog() == true;
    public bool? AskNewProject(NewProjectForm form) => new NewProjectWindow(form) { Owner = Owner }.ShowDialog() == true;
    public bool? AskNewFolio(NewFolioForm form) => new NewFolioWindow(form) { Owner = Owner }.ShowDialog() == true;
    public UpdateChoice? AskUpdate(UpdateOffer offer)
    {
        var window = new UpdateWindow(offer) { Owner = Owner };
        window.ShowDialog();
        return window.Choice;
    }

    public bool EditAttributes(AttributeGridViewModel grid, Func<string?> validate) => new AttributesWindow(grid, validate) { Owner = Owner }.ShowDialog() == true;

    public void UpdateJumpList(IEnumerable<string> recent) => WindowsIntegration.UpdateJumpList(recent);
    public void RegisterFileAssociation(string exePath) => WindowsIntegration.RegisterFileAssociation(exePath);
    public void ShowImportAssistant(MainViewModel vm) => UiFactories.ImportAssistant?.Invoke(vm, Owner);
    public void ShowGlobalSearch(MainViewModel vm) => UiFactories.GlobalSearch?.Invoke(vm, Owner);
    public bool ShowSymbolSearch(MainViewModel vm) => SymbolQuickPicker.Show(vm, Owner);
    public void ShowSettingsWindow(MainViewModel vm, string? section = null) => SettingsWindow.ShowSingle(vm, Owner, section);
    public void ShowFolioExplorer(MainViewModel vm) => FolioExplorerWindow.ShowSingle(vm, Owner);
    public void ShowDataExplorer(MainViewModel vm) => DataExplorerWindow.ShowSingle(vm, Owner);
    public void ShowStartScreen(MainViewModel vm) => StartWindow.Run(vm, Owner);
    public bool RequiresProjectAtStart => true;
    public (string Id, object? Parameter)? PickRequiredStart(MainViewModel vm) => StartWindow.Pick(vm, Owner);
    public void ShowShortcutSheet(MainViewModel vm) => new ShortcutSheetWindow(vm) { Owner = Owner }.ShowDialog();
}
