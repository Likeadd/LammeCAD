using System.Windows.Automation;
using System.Windows.Controls;
using VoltCAD.Application.Localization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>Construction logique des menus et de la barre d'outils à partir du registre de commandes (testable sans fenêtre) ; chaque élément porte un nom d'automatisation.</summary>
public static class MenuBuilder
{
    private static readonly string[] MenuNames = { "Fichier", "Édition", "Affichage", "Insertion", "Composants", "Borniers/Connecteurs", "Fils/Câbles", "Automates", "Implantation", "Rapports", "Catalogue d'articles", "Vérification", "Révisions", "Outils", "Fenêtre", "Aide" };

    public static readonly string[] ToolbarIds =
    {
        "file.new", "file.open", "file.save", "-", "edit.undo", "edit.redo", "-",
        "draw.select", "draw.wire", "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "-",
        "view.zoom.in", "view.zoom.out", "view.zoom.fit", "view.theme.toggle",
    };

    /// <summary>Libellé sans marque de mnémonique (« _Fichier » → « Fichier », « __ » → « _ »).</summary>
    public static string PlainName(string header)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < header.Length; i++)
        {
            if (header[i] == '_' && i + 1 < header.Length) { sb.Append(header[++i]); continue; }
            if (header[i] == '_') continue;
            sb.Append(header[i]);
        }
        return sb.ToString();
    }

    public static IReadOnlyList<MenuItem> BuildMenus(MainViewModel vm)
    {
        var reg = vm.Registry;
        var result = new List<MenuItem>();
        foreach (var name in MenuNames.Concat(reg.All.Select(d => d.Menu)).Distinct())
        {
            var title = reg.MenuTitle(name);
            var top = new MenuItem { Header = title };
            AutomationProperties.SetName(top, PlainName(title));
            foreach (var id in vm.MenuOrder.Where(i => reg.Find(i)?.Menu == name))
            {
                if (vm.SeparatorBefore(id) && top.Items.Count > 0) top.Items.Add(new Separator());
                top.Items.Add(MakeItem(vm, id));
                if (id == "file.open") top.Items.Add(MakeRecents(vm));
            }
            if (top.Items.Count > 0) result.Add(top);
        }
        return result;
    }

    public static IReadOnlyList<object> BuildToolbar(MainViewModel vm)
    {
        var reg = vm.Registry;
        var result = new List<object>();
        foreach (var id in ToolbarIds)
        {
            if (id == "-") { result.Add(new Separator()); continue; }
            if (reg.Find(id) == null) continue;
            var sc = reg.ShortcutOf(id);
            var title = reg.Title(id);
            var button = new Button
            {
                Content = title.Replace("…", ""), Command = vm.Cmd[id], Padding = new System.Windows.Thickness(6, 2, 6, 2),
                ToolTip = sc == null ? title : $"{title} ({sc})",
            };
            AutomationProperties.SetName(button, PlainName(title).Replace("…", ""));
            if (sc != null) AutomationProperties.SetAcceleratorKey(button, sc);
            result.Add(button);
        }
        return result;
    }

    private static MenuItem MakeItem(MainViewModel vm, string id)
    {
        var title = vm.Registry.Title(id);
        var sc = vm.Registry.ShortcutOf(id);
        var item = new MenuItem { Header = title, Command = vm.Cmd[id], InputGestureText = sc ?? "" };
        AutomationProperties.SetName(item, PlainName(title).Replace("…", ""));
        if (sc != null) AutomationProperties.SetAcceleratorKey(item, sc);
        return item;
    }

    private static MenuItem MakeRecents(MainViewModel vm)
    {
        var header = Text.Get("mainwindowxaml.006");
        var recents = new MenuItem { Header = header, IsEnabled = vm.RecentProjects.Count > 0 };
        AutomationProperties.SetName(recents, PlainName(header));
        foreach (var p in vm.RecentProjects)
        {
            var item = new MenuItem { Header = p.Replace("_", "__"), Command = vm.Cmd["file.open"], CommandParameter = p };
            AutomationProperties.SetName(item, p);
            recents.Items.Add(item);
        }
        return recents;
    }
}
