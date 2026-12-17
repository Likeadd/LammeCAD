using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>tag.aspects.settings</c> : ordre (localisation d'abord) ; préfixes acceptés seulement à leur valeur normalisée.</summary>
public sealed record AspectSettingsArgs(bool LocationFirst, string Function = "=", string Location = "+", string Product = "-");

/// <summary>Paramètre de <c>tag.aspect.pick</c> : aspect, valeur, symboles (nul = sélection).</summary>
public sealed record AspectPickArgs(AspectKind Kind, string Value, IReadOnlyList<EntityId>? Symbols = null);

/// <summary>Aspects IEC 81346 (lot V6 3) : ordre et préfixes configurables, sélecteur d'aspect en arbre, vue par aspect.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Dernier arbre calculé par <c>tag.aspect.view</c> (jamais stocké).</summary>
    public AspectNode? LastAspectTree { get; private set; }

    private void RegisterAspectCommands()
    {
        const string T = "Composants";
        Reg("tag.aspects.settings", "Ordre des aspects…", T, "F-05", null, p => RunTagging(() => AspectSettings(p as AspectSettingsArgs)));
        Reg("tag.aspect.pick", "Choisir une fonction ou une localisation…", T, "F-05", null, p => RunTagging(() => PickAspect(p as AspectPickArgs)),
            p => p is AspectPickArgs || HasSymbolSelection(p));
        Reg("tag.aspect.view", "Vue par aspect", T, "F-05", null, p => RunTagging(() => ViewAspects(p is AspectKind k ? k : null)));
    }

    private string AspectName(AspectKind k) => Text.Get(k == AspectKind.Function ? "v6.asp.function" : "v6.asp.location");

    private void AspectSettings(AspectSettingsArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var cur = Tagging.CurrentTagSettings;
            var orders = new[] { Text.Get("v6.asp.order.fl"), Text.Get("v6.asp.order.lf") };
            string order = orders[cur.LocationFirst ? 1 : 0];
            var fields = new List<FormField>
            {
                new(Text.Get("v6.asp.f.order"), () => order, v => order = v, orders),
            };
            string? Validate()
            {
                try { _ = TagSettings.FromSettings(Changes(new AspectSettingsArgs(order == orders[1])).Aggregate(Doc.Info?.Settings ?? ValueMap.Empty, (m, kv) => kv.Value == null ? m.Without(kv.Key) : m.With(kv.Key, kv.Value))); return null; }
                catch (FormatException ex) { return ex.Message; }
            }
            if (!Ui.EditForm(Text.Get("cmd.tag.aspects.settings"), fields, Validate)) return;
            args = new AspectSettingsArgs(order == orders[1]);
        }
        Tagging.UpdateSettings(Changes(args));
        Log(Text.Get("v6.asp.saved"));
    }

    /// <summary>Clés de réglage ; valeur par défaut = clé retirée.</summary>
    private static List<KeyValuePair<string, string?>> Changes(AspectSettingsArgs a)
    {
        static string? Or(string v, string def) => v.Trim() == def ? null : v.Trim();
        return new()
        {
            new(TagSettings.AspectOrderKey, a.LocationFirst ? "location,function" : null),
            new(TagSettings.FunctionSepKey, Or(a.Function, "=")),
            new(TagSettings.LocationSepKey, Or(a.Location, "+")),
            new(TagSettings.ProductSepKey, Or(a.Product, "-")),
        };
    }

    private void PickAspect(AspectPickArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var symbols = SelectedSymbols();
            if (symbols.Count == 0) throw new InvalidOperationException(Text.Get("v6.asp.noselection"));
            var kinds = new[] { AspectKind.Function, AspectKind.Location };
            if (ChooseIndex(Text.Get("cmd.tag.aspect.pick"), Text.Get("v6.asp.kind"), kinds.Select(AspectName).ToList()) is not { } ki) return;
            var kind = kinds[ki];
            var paths = AspectTree.Paths(Tagging.AspectTree(kind));
            var items = paths.Select(p => new string(' ', 2 * p.Depth) + p.Path).Append(Text.Get("v6.asp.other")).Append(Text.Get("v6.asp.clear")).ToList();
            if (ChooseIndex(AspectName(kind), Text.Get("v6.asp.value"), items) is not { } vi) return;
            string value;
            if (vi < paths.Count) value = paths[vi].Path;
            else if (vi == paths.Count)
            {
                var typed = Ui.PromptText(AspectName(kind), Text.Get("v6.asp.value"), "");
                if (typed == null) return;
                value = typed;
            }
            else value = "";
            args = new AspectPickArgs(kind, value, symbols.ToList());
        }
        var ids = args.Symbols ?? SelectedSymbols();
        if (ids.Count == 0) throw new InvalidOperationException(Text.Get("v6.asp.noselection"));
        int n = Tagging.SetAspects(ids.ToList(), args.Kind == AspectKind.Function ? TagEngine.FunctionAttribute : TagEngine.LocationAttribute, args.Value);
        Log(Text.Format("v6.asp.applied", AspectName(args.Kind), args.Value.Trim(), n));
    }

    private void ViewAspects(AspectKind? given)
    {
        var kind = given ?? AspectKind.Location;
        if (given == null)
        {
            var kinds = new[] { AspectKind.Function, AspectKind.Location };
            if (ChooseIndex(Text.Get("cmd.tag.aspect.view"), Text.Get("v6.asp.kind"), kinds.Select(AspectName).ToList()) is not { } ki) return;
            kind = kinds[ki];
        }
        var tree = Tagging.AspectTree(kind);
        LastAspectTree = tree;
        Log(Text.Format("v6.asp.view", AspectName(kind), tree.Total));
        foreach (var (node, depth) in tree.Walk())
        {
            var tags = node.Devices.Select(id => Doc.Get(id) is Component c ? c.Tag : Doc.Get(id) is SymbolInstance s ? s.Tag : "").Where(t => t.Length > 0).Take(20).ToList();
            var label = depth == 0 ? Text.Get("v6.asp.none") : node.Name;
            if (depth == 0 && node.Devices.Count == 0) continue;
            Log($"{new string(' ', 2 * depth)}{label} ({node.Total}){(tags.Count > 0 ? " : " + string.Join(", ", tags) : "")}");
        }
    }
}
