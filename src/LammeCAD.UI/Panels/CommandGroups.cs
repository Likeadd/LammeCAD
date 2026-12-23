using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Sous-catégorie d'un domaine : commandes principales (boutons de la barre) et autres commandes (menu « ▾ » du groupe).</summary>
internal sealed record CommandGroup(string Key, IReadOnlyList<string> Primary, IReadOnlyList<string> Others)
{
    public string Title => Text.Get("bar.group." + Key);
    public IEnumerable<string> All => Primary.Concat(Others);
}

/// <summary>
/// Regroupement des commandes de chaque domaine en sous-catégories (barre de module, menus).
/// Une commande principale est nommée ; les autres rejoignent le premier groupe dont un préfixe correspond, sinon le groupe « Autres ».
/// </summary>
internal static class CommandGroups
{
    private sealed record Spec(string Key, string[] Primary, string[] Prefixes);

    private static Spec G(string key, string[] primary, params string[] prefixes) => new(key, primary, prefixes);

    private static readonly Dictionary<string, Spec[]> Specs = new()
    {
        ["project"] = new[]
        {
            G("file", new[] { "file.new", "file.open", "file.save", "file.print", "file.export.pdf" }, "file.", "titleblock.", "cloud."),
            G("edit", new[] { "edit.undo", "edit.redo", "edit.delete", "edit.duplicate" }, "edit.", "draw.select"),
            G("folios", Array.Empty<string>(), "folio."),
            G("view", new[] { "view.zoom.fit", "view.grid.toggle", "view.theme.toggle" }, "view.", "layer.", "appearance.", "draw.insert"),
            G("revisions", Array.Empty<string>(), "project.revision"),
            G("variants", Array.Empty<string>(), "variant."),
            G("tools", Array.Empty<string>(), "tools.", "env.", "settings.", "project.repair", "macro.record", "macro.run"),
            G("window", Array.Empty<string>(), "window."),
            G("help", Array.Empty<string>(), "help."),
        },
        ["schematic"] = new[]
        {
            G("draw", new[] { "draw.select", "symbol.insert", "draw.wire", "draw.line", "draw.rect", "draw.text" }, "draw."),
            G("folios", new[] { "folio.add" }, "folio.", "titleblock.", "cover.", "endlist."),
            G("automation", new[] { "auto.motor.feeder", "auto.installation" }, "auto."),
            G("macros", new[] { "macro.insert", "macro.create" }, "macro.", "block.", "project.recipe."),
            G("symbols", new[] { "symbol.editor.new", "symbol.bases" }, "symbol."),
            G("power", new[] { "power.boards" }, "power.", "sld."),
        },
        ["components"] = new[]
        {
            G("tags", new[] { "tag.auto", "tag.auto.selection" }, "tag."),
            G("components", new[] { "component.edit.properties", "component.replace", "contact.from.coil" }, "component.", "symbol.", "contact.", "variant."),
            G("automation", new[] { "auto.device.complete" }, "auto."),
            G("catalog", new[] { "window.catalog", "catalog.check" }, "catalog.", "library.", "article."),
        },
        ["terminals"] = new[]
        {
            G("strips", new[] { "terminal.strip.new", "terminal.add", "terminal.number.auto", "terminal.bridge", "terminal.strip.generate" }, "terminal."),
            G("connectors", new[] { "connector.create" }, "connector."),
            G("lists", new[] { "report.connections" }, "report."),
        },
        ["wires"] = new[]
        {
            G("wires", new[] { "wire.number.auto", "wire.break", "wire.color.assign", "wire.trace" }, "wire.number", "wire.break", "wire.trace", "wire.color", "wire.length"),
            G("classes", new[] { "wire.class.check" }, "wire.class."),
            G("cables", new[] { "cable.new", "cable.wire.assign", "cable.list.report" }, "cable."),
        },
        ["plc"] = new[]
        {
            G("plcs", new[] { "plc.configure", "plc.configure.new", "plc.new" }, "plc.new", "plc.delete", "plc.configure", "plc.io.wizard"),
            G("cards", new[] { "plc.module.add" }, "plc.module", "plc.folios"),
            G("io", new[] { "plc.address.auto", "plc.assign-symbols", "plc.io.generate" }, "plc.io", "plc.address", "plc.assign", "plc.symbol", "plc.program"),
        },
        ["layout"] = new[]
        {
            G("cabinet", new[] { "layout.panel.place" }, "layout.panel", "layout.view", "layout.plate", "layout.door", "layout.sheet"),
            G("equipment", new[] { "layout.generate", "layout.component.place", "layout.rail.add", "layout.duct.add", "layout.accessory.add" },
                "layout.component", "layout.rail", "layout.duct", "layout.accessory", "layout.item", "layout.pebar", "layout.handle", "layout.auto", "layout.bom", "layout.zone", "layout.orphans", "layout.generate"),
            G("checks", new[] { "layout.dimension.auto", "layout.dimension.add", "layout.check" }, "layout.dimension", "layout.grid", "layout.check", "layout.thermal", "layout.routes"),
            G("exports", new[] { "layout.export" }, "layout.export", "layout.drilling"),
        },
        ["reports"] = new[]
        {
            G("reports", new[] { "report.run", "report.bom", "report.insert" }, "report.run", "report.bom", "report.definition", "report.custom", "report.export", "report.insert"),
            G("dossier", new[] { "report.endfolios.generate", "report.dossier.generate", "report.dossier.update" }, "report.endfolios", "report.dossier"),
        },
        ["verification"] = new[]
        {
            G("checks", new[] { "check.project", "check.conformity", "check.duplicate.tags", "check.live.toggle", "check.fix" }, "check.", "project.repair"),
            G("automation", new[] { "auto.proposals" }, "auto."),
            G("simulation", new[] { "sim.toggle" }, "sim."),
            G("plugins", Array.Empty<string>(), "env."),
        },
    };

    /// <summary>Groupes du domaine, dans l'ordre de la barre ; chaque commande de <paramref name="ids"/> y figure une seule fois, dans son ordre d'origine.</summary>
    public static IReadOnlyList<CommandGroup> For(string domain, IReadOnlyList<string> ids)
    {
        var specs = Specs.TryGetValue(domain, out var s) ? s : Array.Empty<Spec>();
        var present = ids.ToHashSet(StringComparer.Ordinal);
        var primaries = specs.Select(sp => sp.Primary.Where(present.Contains).ToList()).ToList();
        var taken = primaries.SelectMany(p => p).ToHashSet(StringComparer.Ordinal);
        var others = specs.Select(_ => new List<string>()).ToList();
        var rest = new List<string>();
        foreach (var id in ids)
        {
            if (taken.Contains(id)) continue;
            int i = Array.FindIndex(specs, sp => sp.Prefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal)));
            (i < 0 ? rest : others[i]).Add(id);
        }
        var groups = new List<CommandGroup>();
        for (int i = 0; i < specs.Length; i++)
            if (primaries[i].Count + others[i].Count > 0) groups.Add(new CommandGroup(specs[i].Key, primaries[i], others[i]));
        if (rest.Count > 0) groups.Add(new CommandGroup("other", Array.Empty<string>(), rest));
        return groups;
    }

    /// <summary>Libellé court d'une commande principale (clé <c>bar.&lt;id&gt;</c>, sinon titre sans points de suspension).</summary>
    public static string Label(MainViewModel vm, string id) =>
        Text.Has("bar." + id, Text.Current) ? Text.Get("bar." + id) : MenuBuilder.PlainName(vm.Registry.Title(id)).Replace("…", "").Trim();
}
