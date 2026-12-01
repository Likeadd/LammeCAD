using LammeCAD.Application.Localization;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Shell;
using Microsoft.Win32;
using LammeCAD.Application.Commands;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.UI.ViewModels;

/// <summary>Catalogue dont le contenu est remplacé quand la bibliothèque a fini de charger (en arrière-plan).</summary>
public sealed class SwitchableCatalog : ISymbolCatalog
{
    private ISymbolCatalog _inner = new InMemorySymbolCatalog();
    public void Set(ISymbolCatalog c) => _inner = c;
    /// <summary>Catalogue actuellement installé.</summary>
    public ISymbolCatalog Inner => _inner;
    public SymbolDefinition? Find(string key) => _inner.Find(key);
    public IEnumerable<SymbolDefinition> All => _inner.All;
}

/// <summary>Adapte une commande du registre en <see cref="ICommand"/> (menus, barre d'outils, boutons).</summary>
public sealed class RegistryCommand : ICommand
{
    private readonly CommandRegistry _registry;
    private readonly string _id;

    public RegistryCommand(CommandRegistry registry, string id) { _registry = registry; _id = id; }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _registry.CanExecute(_id, parameter);
    public void Execute(object? parameter) => _registry.Execute(_id, parameter);
}

/// <summary>Accès indexé aux commandes du registre depuis XAML : <c>{Binding Cmd[file.save]}</c>.</summary>
public sealed class CommandSet
{
    private readonly CommandRegistry _registry;
    private readonly Dictionary<string, ICommand> _cache = new();

    public CommandSet(CommandRegistry registry) { _registry = registry; }

    public ICommand this[string id] => _cache.TryGetValue(id, out var c) ? c : _cache[id] = new RegistryCommand(_registry, id);
}

/// <summary>Conversion d'un événement clavier en chaîne de raccourci du registre (« Ctrl+Shift+P »).</summary>
public static class Gestures
{
    public static string? From(KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.DeadCharProcessed or Key.ImeProcessed) return null;
        string name = k is >= Key.D0 and <= Key.D9 ? ((int)k - (int)Key.D0).ToString()
            : k is >= Key.NumPad0 and <= Key.NumPad9 ? "Num" + ((int)k - (int)Key.NumPad0)
            : k == Key.Return ? "Enter"                   // Key.Return ≡ Key.Enter : nom stable (« Alt+Enter », propriétés du composant)
            : k == Key.PageDown ? "PageDown"              // ToString() rend « Next » / « Prior » : noms du registre
            : k == Key.PageUp ? "PageUp"
            : k.ToString();
        var m = Keyboard.Modifiers;
        var parts = new List<string>();
        if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(name);
        return string.Join('+', parts);
    }
}

/// <summary>Intégration Windows : association de fichier (HKCU, version portable) et Jump List des projets récents.</summary>
public static class WindowsIntegration
{
    public const string Extension = ".vcad";
    private const string ProgId = "LammeCAD.Project";

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>Associe <c>.vcad</c> à l'exécutable courant sous HKCU\Software\Classes (aucun droit administrateur requis).</summary>
    public static void RegisterFileAssociation(string exePath)
    {
        using (var ext = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Extension))
            ext.SetValue("", ProgId);
        using (var id = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
        {
            id.SetValue("", "Projet LammeCAD");
            using var icon = id.CreateSubKey("DefaultIcon");
            icon.SetValue("", $"\"{exePath}\",0");
            using var cmd = id.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exePath}\" \"%1\"");
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }

    /// <summary>Met à jour la Jump List (catégorie personnalisée « Projets récents »).</summary>
    public static void UpdateJumpList(IEnumerable<string> recent)
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return;
        var jl = new JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
        foreach (var p in recent)
            jl.JumpItems.Add(new JumpTask
            {
                Title = Path.GetFileName(p), Description = p, Arguments = $"\"{p}\"", ApplicationPath = exe,
                IconResourcePath = exe, CustomCategory = Text.Get("mainwindowxaml.006"),
            });
        JumpList.SetJumpList(System.Windows.Application.Current, jl);
        jl.Apply();
    }
}
