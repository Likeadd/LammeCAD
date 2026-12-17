using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>terminal.renumber.from</c> : borne de départ (nul = sélection), premier numéro, premier étage (nul ou blanc = étages inchangés).</summary>
public sealed record RenumberFromArgs(EntityId? Terminal, string Number, string? Level = null);

/// <summary>Paramètre de <c>terminal.levels.naming</c> : bornier (nul = courant), premier étage, enchaînement.</summary>
public sealed record LevelNamingArgs(EntityId? Strip, string FirstLevel, LevelOrder Order);

/// <summary>Paramètre de <c>terminal.capacity</c> : bornes (nul = sélection), rangs de pont gauche et droite, fils par côté (0 = sans limite).</summary>
public sealed record TerminalCapacityArgs(IReadOnlyList<EntityId>? Terminals, int RanksLeft, int RanksRight, int MaxWiresPerSide);

/// <summary>Paramètre de <c>terminal.method.edit</c> : réglage à enregistrer, ou racine à supprimer (<see cref="Remove"/>).</summary>
public sealed record StripMethodArgs(StripRootDefaults? Defaults, string? Remove = null);

/// <summary>Paramètre de <c>terminal.genconfig</c> : configuration à enregistrer (et par défaut), ou nom à supprimer.</summary>
public sealed record StripGenConfigArgs(StripFolioConfig? Config, bool MakeDefault = false, string? Remove = null);

/// <summary>Paramètre de <c>terminal.place</c> : borne et niveau à poser, symbole de borne (nul = premier symbole de rôle borne du catalogue).</summary>
public sealed record TerminalPlaceArgs(EntityId Terminal, int Level = 1, string? SymbolKey = null);

/// <summary>
/// Borniers, fonctions de l'ADR-0023 : emplacements de pont, cavaliers → ponts, étages, « renuméroter à partir d'ici », méthodes par racine,
/// configurations de génération nommées, pose des bornes depuis le bornier.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly string[] LevelOrderKeys = { "t6.order.per", "t6.order.across", "t6.order.bylevel" };

    private void RegisterTerminalV6Commands()
    {
        const string B = "Borniers/Connecteurs";
        Reg("terminal.jumper.convert", "Convertir les cavaliers en ponts mécaniques", B, "F-06", null, p => RunTagging(() => ConvertJumpers(p as StripLabelArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.renumber.from", "Renuméroter à partir d'ici…", B, "F-06", null, p => RunTagging(() => RenumberFrom(p as RenumberFromArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.levels.naming", "Numérotation des étages…", B, "F-06", null, p => RunTagging(() => LevelNaming(p as LevelNamingArgs)), p => StripFor(p is LevelNamingArgs ? null : p) != null || p is LevelNamingArgs);
        Reg("terminal.capacity", "Rangs de pont et fils par côté…", B, "F-06", null, p => RunTagging(() => Capacity(p as TerminalCapacityArgs)), _ => TerminalSvc.Strips.Any());
        Reg("terminal.method.edit", "Méthodes de bornier…", B, "F-06", null, p => RunTagging(() => EditStripMethod(p as StripMethodArgs)), sep: true);
        Reg("terminal.method.update", "Mettre à jour selon la méthode", B, "F-06", null, p => RunTagging(() => UpdateFromMethod(p)), p => StripFor(p) != null);
        Reg("terminal.genconfig", "Configurations de génération…", B, "F-06", null, p => RunTagging(() => EditGenConfig(p as StripGenConfigArgs)));
        Reg("terminal.place", "Poser une borne du bornier…", B, "F-06", null, p => RunTagging(() => PlaceTerminal(p as TerminalPlaceArgs)), _ => ActiveFolio != null && TerminalSvc.Strips.Any());
    }

    private static int ParseInt(string text, string key) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException(Text.Get(key));

    private void ConvertJumpers(StripLabelArgs? given)
    {
        var strip = given?.Strip ?? StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        var labels = given?.Label is { } one ? new[] { one } : null;
        var plan = TerminalSvc.PlanJumpersToBridges(strip, labels);
        int n = TerminalSvc.Apply(plan, "Convertir les cavaliers en ponts");
        Log(Text.Format("t6.convert.done", n));
        foreach (var note in plan.Notes) Log("  " + note);
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void RenumberFrom(RenumberFromArgs? given)
    {
        var args = given;
        if (args?.Terminal == null)
        {
            var start = SelectedTerminalLevels().Select(x => x.T).FirstOrDefault() ?? throw new InvalidOperationException(Text.Get("mvm-electrical.040"));
            string number = args?.Number ?? start.Number.Trim(), level = args?.Level ?? "";
            if (args == null)
            {
                var fields = new List<FormField>
                {
                    new(Text.Get("t6.f.number"), () => number, v => number = v),
                    new(Text.Get("t6.f.level"), () => level, v => level = v),
                };
                if (!Ui.EditForm(Text.Get("cmd.terminal.renumber.from"), fields, () => number.Trim().Length == 0 ? Text.Get("t6.f.number") : null)) return;
            }
            args = new RenumberFromArgs(start.Id, number, level);
        }
        var plan = TerminalSvc.PlanRenumberFrom(args.Terminal!.Value, args.Number, args.Level);
        int n = TerminalSvc.Apply(plan, "Renuméroter à partir d'ici");
        Log(Text.Format("t6.renumber.done", n, args.Number.Trim()));
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
    }

    private void LevelNaming(LevelNamingArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var id = StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
            var s = Doc.Get<TerminalStrip>(id)!;
            var orders = LevelOrderKeys.Select(Text.Get).ToList();
            string first = TerminalLevelNaming.FirstOf(s), order = orders[(int)s.LevelOrder];
            var fields = new List<FormField>
            {
                new(Text.Get("t6.f.firstlevel"), () => first, v => first = v),
                new(Text.Get("t6.f.order"), () => order, v => order = v, orders),
            };
            if (!Ui.EditForm(Text.Get("cmd.terminal.levels.naming"), fields, () => first.Trim().Length == 0 ? Text.Get("t6.f.firstlevel") : null)) return;
            args = new LevelNamingArgs(id, first, (LevelOrder)Math.Max(0, orders.IndexOf(order)));
        }
        var strip = args.Strip ?? StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        int n = TerminalSvc.SetLevelNaming(strip, args.FirstLevel, args.Order);
        Log(Text.Format("t6.levels.done", n));
    }

    private void Capacity(TerminalCapacityArgs? given)
    {
        var args = given;
        var ids = args?.Terminals?.ToList() ?? SelectedTerminalLevels().Select(x => x.T.Id).Distinct().ToList();
        if (ids.Count == 0) throw new InvalidOperationException(Text.Get("mvm-electrical.040"));
        if (args == null)
        {
            var t = Doc.Get<Terminal>(ids[0])!;
            string left = t.BridgeRanksLeft.ToString(CultureInfo.InvariantCulture), right = t.BridgeRanksRight.ToString(CultureInfo.InvariantCulture),
                wires = t.MaxWiresPerSide.ToString(CultureInfo.InvariantCulture);
            var ranks = Enumerable.Range(1, BridgeSlots.MaxRank).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
            var fields = new List<FormField>
            {
                new(Text.Get("t6.f.left"), () => left, v => left = v, ranks),
                new(Text.Get("t6.f.right"), () => right, v => right = v, ranks),
                new(Text.Get("t6.f.wires"), () => wires, v => wires = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.terminal.capacity"), fields, () => int.TryParse(wires.Trim(), out var w) && w is >= 0 and <= Terminal.MaxWiresLimit ? null : Text.Get("t6.f.wires"))) return;
            args = new TerminalCapacityArgs(ids, ParseInt(left, "t6.f.left"), ParseInt(right, "t6.f.right"), ParseInt(wires, "t6.f.wires"));
        }
        int n = TerminalSvc.SetCapacity(ids, args.RanksLeft, args.RanksRight, args.MaxWiresPerSide);
        Log(Text.Format("t6.capacity.done", n));
    }

    private void EditStripMethod(StripMethodArgs? given)
    {
        if (given?.Remove is { } root) { TerminalSvc.RemoveRootDefaults(root); Log(Text.Format("t6.method.removed", root)); return; }
        var d = given?.Defaults;
        if (d == null)
        {
            var existing = TerminalSvc.RootDefaults;
            var tagRoot = StripFor(null) is { } sid ? StripRootDefaults.RootOf(Doc.Get<TerminalStrip>(sid)!.Tag) : "";
            var cur = existing.FirstOrDefault(x => x.Root == tagRoot) ?? existing.FirstOrDefault() ?? new StripRootDefaults { Root = tagRoot.Length > 0 ? tagRoot : "X" };
            var orders = LevelOrderKeys.Select(Text.Get).ToList();
            var ranks = Enumerable.Range(1, BridgeSlots.MaxRank).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
            string r = cur.Root, first = cur.FirstNumber, levels = cur.Levels.ToString(CultureInfo.InvariantCulture), lfirst = cur.FirstLevel, order = orders[(int)cur.LevelOrder],
                left = cur.BridgeRanksLeft.ToString(CultureInfo.InvariantCulture), right = cur.BridgeRanksRight.ToString(CultureInfo.InvariantCulture),
                wires = cur.MaxWiresPerSide.ToString(CultureInfo.InvariantCulture), article = cur.Article;
            var fields = new List<FormField>
            {
                new(Text.Get("t6.f.root"), () => r, v => r = v),
                new(Text.Get("t6.f.number"), () => first, v => first = v),
                new(Text.Get("t6.f.levels"), () => levels, v => levels = v),
                new(Text.Get("t6.f.firstlevel"), () => lfirst, v => lfirst = v),
                new(Text.Get("t6.f.order"), () => order, v => order = v, orders),
                new(Text.Get("t6.f.left"), () => left, v => left = v, ranks),
                new(Text.Get("t6.f.right"), () => right, v => right = v, ranks),
                new(Text.Get("t6.f.wires"), () => wires, v => wires = v),
                new(Text.Get("t6.f.article"), () => article, v => article = v),
            };
            StripRootDefaults? built = null;
            string? Validate()
            {
                try
                {
                    built = new StripRootDefaults
                    {
                        Root = r.Trim().ToUpperInvariant(), FirstNumber = first.Trim(), Levels = ParseInt(levels, "t6.f.levels"), FirstLevel = lfirst.Trim(),
                        LevelOrder = (LevelOrder)Math.Max(0, orders.IndexOf(order)), BridgeRanksLeft = ParseInt(left, "t6.f.left"),
                        BridgeRanksRight = ParseInt(right, "t6.f.right"), MaxWiresPerSide = ParseInt(wires, "t6.f.wires"), Article = article.Trim(),
                    };
                    return built.Error();
                }
                catch (FormatException ex) { return ex.Message; }
            }
            if (!Ui.EditForm(Text.Get("cmd.terminal.method.edit"), fields, Validate) || built == null) return;
            d = built;
        }
        TerminalSvc.SaveRootDefaults(d);
        Log(Text.Format("t6.method.saved", d.Root));
    }

    private void UpdateFromMethod(object? p)
    {
        var strip = StripFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        if (p == null && !Ui.AskYesNo(Text.Format("t6.update.ask", Doc.Get<TerminalStrip>(strip)!.Tag))) return;
        int n = TerminalSvc.UpdateStripFromRoot(strip);
        Log(Text.Format("t6.update.done", n));
    }

    private void EditGenConfig(StripGenConfigArgs? given)
    {
        if (given?.Remove is { } gone) { TerminalSvc.RemoveFolioConfig(gone); Log(Text.Format("t6.gen.removed", gone)); return; }
        var c = given?.Config;
        bool makeDefault = given?.MakeDefault ?? false;
        if (c == null)
        {
            var cur = TerminalSvc.DefaultFolioConfig ?? TerminalSvc.FolioConfigs.FirstOrDefault() ?? new StripFolioConfig("A3", "", new GeneratedFolioOptions());
            var yesNo = new[] { Text.Get("t6.yes"), Text.Get("t6.no") };
            string name = cur.Name, desc = cur.Description, w = cur.Options.Width.ToString(CultureInfo.InvariantCulture),
                h = cur.Options.Height.ToString(CultureInfo.InvariantCulture), row = cur.Options.RowHeight.ToString(CultureInfo.InvariantCulture), def = yesNo[0];
            var fields = new List<FormField>
            {
                new(Text.Get("t6.f.name"), () => name, v => name = v),
                new(Text.Get("t6.f.desc"), () => desc, v => desc = v),
                new(Text.Get("t6.f.width"), () => w, v => w = v),
                new(Text.Get("t6.f.height"), () => h, v => h = v),
                new(Text.Get("t6.f.row"), () => row, v => row = v),
                new(Text.Get("t6.f.default"), () => def, v => def = v, yesNo),
            };
            StripFolioConfig? built = null;
            string? Validate()
            {
                if (StripFolioConfigs.NameError(name) is { } e) return e;
                try
                {
                    double D(string v) => double.Parse(v.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
                    built = StripFolioConfigs.Parse(name.Trim(), StripFolioConfigs.Format(new StripFolioConfig(name.Trim(), desc.Trim(), new GeneratedFolioOptions(D(w), D(h), D(row)))));
                    return null;
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException) { return ex.Message; }
            }
            if (!Ui.EditForm(Text.Get("cmd.terminal.genconfig"), fields, Validate) || built == null) return;
            c = built;
            makeDefault = def == yesNo[0];
        }
        TerminalSvc.SaveFolioConfig(c, makeDefault);
        Log(Text.Format("t6.gen.saved", c.Name));
    }

    /// <summary>Symboles de rôle borne du catalogue, triés par clé.</summary>
    private List<string> TerminalSymbolKeys() =>
        Catalog.All.Where(d => d.Role == SymbolRole.Terminal).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();

    private void PlaceTerminal(TerminalPlaceArgs? given)
    {
        var folio = ActiveFolio ?? throw new InvalidOperationException(Text.Get("t6.place.nofolio"));
        var args = given;
        var keys = TerminalSymbolKeys();
        if (keys.Count == 0) throw new InvalidOperationException(Text.Get("t6.place.nosymbol"));
        if (args == null)
        {
            var strip = StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
            var tag = Doc.Get<TerminalStrip>(strip)!;
            var free = TerminalSvc.UnplacedLevels(strip);
            if (free.Count == 0) throw new InvalidOperationException(Text.Format("t6.place.none", tag.Tag));
            var labels = free.Select(x => TerminalNumbering.Designation(tag, x.Terminal, x.Level)).ToList();
            string chosen = labels[0], key = keys[0];
            var fields = new List<FormField>
            {
                new(Text.Get("t6.f.terminal"), () => chosen, v => chosen = v, labels),
                new(Text.Get("t6.f.symbol"), () => key, v => key = v, keys),
            };
            if (!Ui.EditForm(Text.Get("cmd.terminal.place"), fields, () => labels.Contains(chosen) && keys.Contains(key) ? null : Text.Get("t6.f.terminal"))) return;
            var pick = free[labels.IndexOf(chosen)];
            args = new TerminalPlaceArgs(pick.Terminal.Id, pick.Level, key);
        }
        var symbolKey = args.SymbolKey ?? keys[0];
        if (!keys.Contains(symbolKey)) throw new InvalidOperationException(Text.Format("t6.place.notterminal", symbolKey));
        var (terminal, level) = (args.Terminal, args.Level);
        folio.SetTool(new InsertSymbolTool(folio.Context, symbolKey, onPlaced: id => TerminalSvc.LinkPlaced(id, terminal, level)));
        Log(Text.Get("t6.place.click"));
    }
}
