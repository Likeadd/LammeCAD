using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Plugins;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de la liste des extensions.</summary>
public sealed class PluginRow
{
    public PluginRow(LoadedPlugin p, string? approvedHash)
    {
        Plugin = p;
        ApprovedHash = approvedHash;
    }

    public LoadedPlugin Plugin { get; }
    public string? ApprovedHash { get; }
    public string Id => Plugin.Id;
    public string Name => Plugin.Name;
    public string Version => Plugin.Version;
    public string Hash => Plugin.ContentSha256;
    public string ContentText => Text.Format("pluginvms.007", Plugin.DeclaredRules, Plugin.DeclaredExports);
    public string StateText => Plugin.State switch
    {
        PluginState.Approved => Text.Get("pluginvms.006"),
        PluginState.PendingApproval => Text.Get("pluginvms.005"),
        PluginState.Changed => Text.Get("pluginvms.004"),
        _ => Text.Get("pluginvms.003"),
    };
    public bool CanApprove => Plugin.State is PluginState.PendingApproval or PluginState.Changed;
}

/// <summary>Extensions déclaratives (F-21) : liste, diagnostics, approbation par empreinte. Aucun code d'extension n'est chargé.</summary>
public sealed class PluginsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private IReadOnlyList<LoadedPlugin> _plugins = Array.Empty<LoadedPlugin>();
    private bool _loaded;

    public PluginsViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<PluginRow> Rows { get; } = new();
    public ObservableCollection<string> Diagnostics { get; } = new();

    /// <summary>Accords dont le dossier a disparu (la fenêtre propose de les oublier).</summary>
    public ObservableCollection<string> OrphanApprovals { get; } = new();

    public void Reload()
    {
        var approved = _main.Settings.ApprovedPlugins;
        var (plugins, diags) = PluginLoader.Discover(_main.PluginsDirectory, approved);
        _plugins = plugins;
        _loaded = true;
        Rows.Clear();
        foreach (var p in plugins) Rows.Add(new PluginRow(p, approved.GetValueOrDefault(p.Id)));
        Diagnostics.Clear();
        foreach (var d in diags) Diagnostics.Add($"{(d.Severity == Severity.Error ? "Erreur" : d.Severity == Severity.Warning ? "Avertissement" : "Information")} — {d.Path} : {d.Message}");
        OrphanApprovals.Clear();
        foreach (var id in approved.Keys.Where(k => plugins.All(p => p.Id != k)).OrderBy(k => k, StringComparer.Ordinal)) OrphanApprovals.Add(id);
    }

    /// <summary>Règles des extensions approuvées (les extensions sont lues au premier besoin).</summary>
    public IReadOnlyList<IVerificationRule> ApprovedRules()
    {
        if (!_loaded) Reload();
        return _plugins.Where(p => p.State == PluginState.Approved).OrderBy(p => p.Id, StringComparer.Ordinal).SelectMany(p => p.Rules.ToRules(p.Id)).ToList();
    }

    /// <summary>Enregistre l'accord de l'utilisateur pour le contenu actuel (empreinte). Une extension invalide ne s'approuve pas.</summary>
    public void Approve(string id)
    {
        var p = _plugins.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException(Text.Format("pluginvms.002", id));
        if (p.State is PluginState.Invalid) throw new InvalidOperationException(Text.Get("pluginvms.001"));
        _main.Settings.ApprovedPlugins[id] = p.ContentSha256;
        _main.SaveSettingsNow();
        Reload();
    }

    /// <summary>Retire l'accord (ou oublie un accord orphelin).</summary>
    public void Revoke(string id)
    {
        if (_main.Settings.ApprovedPlugins.Remove(id)) _main.SaveSettingsNow();
        Reload();
    }
}
