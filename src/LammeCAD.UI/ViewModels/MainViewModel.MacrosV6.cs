using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Macros;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>macro.smart.edit</c> : famille de variantes, filtres (séparés par « , »), points d'option (« nom@x,y:filtre ; … »).</summary>
public sealed record MacroSmartArgs(string Name, string Family = "", string Filters = "", string Options = "");

/// <summary>Paramètre de <c>macro.variant</c> : occurrence posée et variante choisie.</summary>
public sealed record MacroVariantArgs(EntityId Occurrence, string Variant);

/// <summary>Paramètre de <c>macro.option.fill</c> : occurrence, point d'option, sous-macro et valeurs de ses variables.</summary>
public sealed record MacroOptionArgs(EntityId Occurrence, string Option, string Macro, IReadOnlyDictionary<string, string>? Values = null);

/// <summary>Macros intelligentes (lot V6 4) : familles de variantes, filtres, points d'option.</summary>
public sealed partial class MainViewModel
{
    private void RegisterSmartMacroCommands()
    {
        const string I = "Insertion", M = "F-13";
        Reg("macro.smart.edit", "Variantes, filtres et points d'option de la macro…", I, M, null, p => RunTagging(() => EditSmartMacro(p as MacroSmartArgs)));
        Reg("macro.filter", "Filtrer les macros…", I, M, null, p => RunTagging(() => FilterMacros(p as string)));
        Reg("macro.variant", "Changer de variante…", I, M, null, p => RunTagging(() => ChangeVariant(p as MacroVariantArgs)), p => p is MacroVariantArgs || SelectedOccurrence() != null);
        Reg("macro.option.fill", "Poser une option de la macro…", I, M, null, p => RunTagging(() => FillOption(p as MacroOptionArgs)), p => p is MacroOptionArgs || SelectedOccurrence() != null);
    }

    /// <summary>Recapture d'une macro existante : famille, filtres et points d'option repris de la version remplacée (revue lots 2-4 M3).</summary>
    internal static Macro KeepSmart(Macro fresh, Macro? replaced) =>
        replaced == null ? fresh
            : fresh with { Header = fresh.Header with { Family = replaced.Header.Family, Filters = replaced.Header.Filters }, Options = replaced.Options };

    /// <summary>En-têtes de toutes les macros proposées (projet, bibliothèque, départ), sans doublon de nom.</summary>
    private IReadOnlyList<MacroHeader> AllMacroHeaders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ProjectMacros.List()
            .Concat(MacroEntries().Select(e => e.Entry.Header))
            .Concat(OffersStarterMacros ? StarterMacros.All.Select(m => m.Header) : Enumerable.Empty<MacroHeader>())
            .Where(h => seen.Add(h.Name)).ToList();
    }

    /// <summary>Occurrence de macro qui contient un objet sélectionné du folio actif (la plus récente si plusieurs).</summary>
    private MacroOccurrence? SelectedOccurrence()
    {
        if (ActiveFolio is not { Selection.Count: > 0 } f) return null;
        var ids = f.Selection.Ids.ToHashSet();
        return Doc.All<MacroOccurrence>().Where(o => o.Content.Any(ids.Contains)).OrderByDescending(o => o.Id.Value).FirstOrDefault();
    }

    private void EditSmartMacro(MacroSmartArgs? given)
    {
        if (Editable(given?.Name) is not { } chosen) return;
        var (name, macro, project) = chosen;
        var args = given ?? new MacroSmartArgs(name, macro.Header.Family, string.Join(", ", macro.Header.Filters), MacroRules.FormatOptions(macro.Options));
        string family = args.Family, filters = args.Filters, options = args.Options;
        Macro Build()
        {
            var list = filters.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToValueList();
            var m = macro with { Header = macro.Header with { Family = family.Trim(), Filters = list }, Options = MacroRules.ParseOptions(options) };
            if (MacroRules.ValidateHeader(m.Header) is { } bad) throw new FormatException(bad);
            return m;
        }
        string? Validate() { try { Build(); return null; } catch (FormatException ex) { return ex.Message; } }
        if (given == null)
        {
            var fields = new List<FormField>
            {
                new(Text.Get("v6.mac.f.family"), () => family, v => family = v),
                new(Text.Get("v6.mac.f.filters"), () => filters, v => filters = v),
                new(Text.Get("v6.mac.f.options"), () => options, v => options = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.macro.smart.edit"), fields, Validate)) return;
        }
        if (Validate() is { } error) { Refuse(error); return; }
        if (SaveEdited(name, Build(), project) is { } err) { Refuse(err); return; }
        Log(Text.Format("p20.edit.done", name));
        Macros.Refresh();
    }

    private void FilterMacros(string? given)
    {
        var value = given;
        if (value == null)
        {
            var all = AllMacroHeaders().SelectMany(h => h.Filters).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (all.Count == 0) { Log(Text.Get("v6.mac.nofilter")); return; }
            var items = all.Prepend(Text.Get("v6.mac.allmacros")).ToList();
            if (ChooseIndex(Text.Get("cmd.macro.filter"), Text.Get("v6.mac.f.filter"), items) is not { } i) return;
            value = i == 0 ? "" : all[i - 1];
        }
        Macros.Filter = value;
        Log(value.Trim().Length == 0 ? Text.Get("v6.mac.filter.off") : Text.Format("v6.mac.filter.on", value.Trim(), Macros.Items.Count));
    }

    private Macro? LoadMacro(string name)
    {
        var r = FindMacro(name);
        if (r.IsOk) return r.Value!;
        Refuse(r.Error!);
        return null;
    }

    private void ChangeVariant(MacroVariantArgs? given)
    {
        var args = given;
        if (args == null)
        {
            if (SelectedOccurrence() is not { } occ) { Refuse(Text.Get("v6.mac.noocc")); return; }
            if (LoadMacro(occ.Macro) is not { } cur) return;
            if (cur.Header.Family.Length == 0) { Refuse(Text.Format("v6.mac.nofamily", cur.Header.Name)); return; }
            var variants = AllMacroHeaders().Where(h => string.Equals(h.Family, cur.Header.Family, StringComparison.OrdinalIgnoreCase)
                                                        && !string.Equals(h.Name, cur.Header.Name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Name).ToList();
            if (variants.Count == 0) { Refuse(Text.Format("v6.mac.novariant", cur.Header.Family)); return; }
            if (ChooseIndex(Text.Get("cmd.macro.variant"), Text.Format("v6.mac.f.variant", cur.Header.Name), variants) is not { } i) return;
            args = new MacroVariantArgs(occ.Id, variants[i]);
        }
        if (Doc.Get<MacroOccurrence>(args.Occurrence) is not { } o) { Refuse(Text.Get("v6.mac.noocc")); return; }
        if (LoadMacro(o.Macro) is not { } current || LoadMacro(args.Variant) is not { } variant) return;
        var report = MacroOccurrences.ChangeVariant(o.Id, current, variant, AutoNumberWires);
        if (report.Error != null) { Refuse(report.Error); return; }
        Log(Text.Format("v6.mac.variant.done", current.Header.Name, variant.Header.Name));
        foreach (var w in report.Warnings) Log(w);
        LastOccurrenceReport = report;
    }

    private void FillOption(MacroOptionArgs? given)
    {
        var args = given;
        if (args == null)
        {
            if (SelectedOccurrence() is not { } occ) { Refuse(Text.Get("v6.mac.noocc")); return; }
            if (LoadMacro(occ.Macro) is not { } owner) return;
            if (owner.Options.Count == 0) { Refuse(Text.Format("v6.mac.nooptions", owner.Header.Name)); return; }
            var names = owner.Options.Select(o => o.Filter.Length > 0 ? $"{o.Name} ({o.Filter})" : o.Name).ToList();
            if (ChooseIndex(Text.Get("cmd.macro.option.fill"), Text.Get("v6.mac.f.option"), names) is not { } oi) return;
            var point = owner.Options[oi];
            var subs = AllMacroHeaders().Where(h => MacroRules.HasFilter(h, point.Filter) && !string.Equals(h.Name, owner.Header.Name, StringComparison.OrdinalIgnoreCase))
                .Select(h => h.Name).ToList();
            if (subs.Count == 0) { Refuse(Text.Format("v6.mac.nosub", point.Filter)); return; }
            if (ChooseIndex(Text.Get("cmd.macro.option.fill"), Text.Get("v6.mac.f.sub"), subs) is not { } si) return;
            if (LoadMacro(subs[si]) is not { } sub) return;
            IReadOnlyDictionary<string, string>? values = null;
            if (sub.Header.Variables.Count > 0)
            {
                var entered = sub.Header.Variables.ToDictionary(v => v.Name, v => v.Default, StringComparer.Ordinal);
                var fields = sub.Header.Variables.Select(v => new FormField(v.Label.Length > 0 ? v.Label : v.Name, () => entered[v.Name], x => entered[v.Name] = x)).ToList();
                if (!Ui.EditForm(Text.Format("p20.insert.values", sub.Header.Name), fields,
                        () => entered.Values.Select(MacroRules.ValidateValue).FirstOrDefault(e => e != null))) return;
                values = entered;
            }
            args = new MacroOptionArgs(occ.Id, point.Name, sub.Header.Name, values);
        }
        if (Doc.Get<MacroOccurrence>(args.Occurrence) is not { } o) { Refuse(Text.Get("v6.mac.noocc")); return; }
        if (LoadMacro(o.Macro) is not { } own || LoadMacro(args.Macro) is not { } m) return;
        var result = MacroOccurrences.FillOption(o.Id, own, args.Option, m, args.Values, AutoNumberWires);
        if (!result.Ok) { Refuse(result.Message); return; }
        Log(Text.Format("v6.mac.option.done", m.Header.Name, args.Option));
        foreach (var w in result.Warnings) Log(w);
    }
}
