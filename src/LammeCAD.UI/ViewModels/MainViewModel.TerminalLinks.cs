using LammeCAD.Application.Cables;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>terminal.designate</c> : symbole de borne (nul = sélection) et désignation « XALIM:1 » (nulle = saisie).</summary>
public sealed record DesignateArgs(EntityId? Symbol = null, string? Text = null);

/// <summary>Paramètre de <c>terminal.strip.rename</c> : bornier (nul = courant) et nouveau repère (nul = saisie).</summary>
public sealed record StripRenameArgs(EntityId? Strip = null, string? Tag = null);

/// <summary>
/// Paramètre de <c>cable.terminals.connect</c> : câble (repère existant, ou désignation « W2 4G1,5 » pour le créer), bornier, première et dernière borne,
/// extrémité (vrai : origine). Nul = formulaire.
/// </summary>
public sealed record CableRangeArgs(string Cable, string Strip, string From, string To, bool AtOrigin = false);

/// <summary>
/// Lien schéma ↔ bornier ↔ câble : désigner une borne du schéma par « bornier:numéro », renommer un bornier (le schéma suit), raccorder un câble sur une
/// plage de bornes. Chaque commande = une transaction ; toute incohérence est refusée avec un message, rien n'est écrit.
/// </summary>
public sealed partial class MainViewModel
{
    private void RegisterTerminalLinkCommands()
    {
        const string B = "Borniers/Connecteurs", W = "Fils/Câbles";
        Reg("terminal.designate", "Désigner la borne (ex. XALIM:1)…", B, "F-06", "Ctrl+Shift+B", p => RunTagging(() => Designate(p as DesignateArgs)),
            p => p is DesignateArgs || SelectedTerminalSymbol() != null);
        Reg("terminal.strip.rename", "Renommer le bornier…", B, "F-06", null, p => RunTagging(() => RenameStrip(p as StripRenameArgs)),
            p => p is StripRenameArgs || StripFor(p) != null || StripOfSelection() != null);
        Reg("cable.terminals.connect", "Raccorder un câble sur des bornes…", W, "F-06", null, p => RunTagging(() => ConnectCable(p as CableRangeArgs)),
            _ => TerminalSvc.Strips.Any());
    }

    /// <summary>Unique symbole de borne sélectionné (nul sinon).</summary>
    private EntityId? SelectedTerminalSymbol() =>
        ActiveFolio == null ? null : SelectedSymbols() is { Count: 1 } s && TerminalSvc.IsTerminalSymbol(s[0]) ? s[0] : null;

    /// <summary>Bornier du symbole de borne sélectionné.</summary>
    private EntityId? StripOfSelection() =>
        SelectedTerminalSymbol() is { } sym ? Doc.All<Terminal>().FirstOrDefault(t => t.Levels.Any(l => l.Symbol?.Symbol == sym))?.StripId : null;

    private void Designate(DesignateArgs? args)
    {
        var symbol = args?.Symbol ?? SelectedTerminalSymbol() ?? throw new InvalidOperationException(Text.Get("term.designate.select"));
        var text = args?.Text ?? Ui.PromptText(Text.Get("cmd.terminal.designate"), Text.Get("term.designate.prompt"), TerminalSvc.DesignationOf(symbol) ?? SuggestDesignation(symbol));
        if (text == null) return;
        var done = TerminalSvc.Designate(symbol, text);
        Log(Text.Format("term.designate.done", done));
    }

    /// <summary>Proposition de saisie : le bornier du dernier symbole désigné et le numéro suivant libre (« X1:4 »), sinon « X1:1 ».</summary>
    private string SuggestDesignation(EntityId symbol)
    {
        var strip = Doc.Get<SymbolInstance>(symbol)?.Tag.Trim() is { Length: > 0 } tag ? tag : TerminalSvc.Strips.LastOrDefault()?.Tag ?? "X1";
        var s = Doc.All<TerminalStrip>().FirstOrDefault(x => TerminalDesignation.SameStrip(x.Tag, strip));
        if (s == null) return $"{strip}:1";
        int next = TerminalNumbering.Ordered(Doc.Entities, s.Id).Select(t => int.TryParse(t.Number, out int n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{s.Tag}:{next}";
    }

    private void RenameStrip(StripRenameArgs? args)
    {
        var id = args?.Strip ?? StripFor(null) ?? StripOfSelection() ?? throw new InvalidOperationException(Text.Get("term.rename.select"));
        var strip = Doc.Get<TerminalStrip>(id)!;
        var tag = args?.Tag ?? Ui.PromptText(Text.Get("cmd.terminal.strip.rename"), Text.Format("term.rename.prompt", strip.Tag), strip.Tag);
        if (tag == null || tag.Trim() == strip.Tag) return;
        int n = TerminalSvc.RenameStrip(id, tag);
        Log(Text.Format("term.rename.done", strip.Tag, tag.Trim(), n));
    }

    private void ConnectCable(CableRangeArgs? args)
    {
        if (args == null && !AskCableRange(out args)) return;
        if (args == null) return;
        var strip = Doc.All<TerminalStrip>().FirstOrDefault(s => TerminalDesignation.SameStrip(s.Tag, args.Strip))
            ?? throw new InvalidOperationException(Text.Format("cable.range.nostrip", args.Strip));
        // le câble doit exister, ou être créé ici depuis sa désignation : tout ou rien (une seule étape d'annulation)
        using var tx = Doc.Begin(Text.Format("cable.range.tx", args.Cable, strip.Tag, args.From, args.To));
        var cable = Doc.All<Cable>().FirstOrDefault(c => string.Equals(c.Tag.Trim(), args.Cable.Trim(), StringComparison.OrdinalIgnoreCase));
        if (cable == null)
        {
            if (!CableSpec.TryParse(args.Cable, out var spec)) throw new ArgumentException(Text.Format("cable.range.nocable", args.Cable));
            cable = Doc.All<Cable>().FirstOrDefault(c => string.Equals(c.Tag.Trim(), spec.Tag, StringComparison.OrdinalIgnoreCase)) ?? CableSvc.Create(spec);
        }
        var res = CableSvc.AssignTerminalRange(cable.Id, strip.Id, args.From, args.To, args.AtOrigin);
        tx.Commit();
        Log(Text.Format("cable.range.done", cable.Tag, string.Join(", ", res.Pairs.Select(p => $"{p.Core}→{p.Terminal}")), res.Spare));
    }

    private bool AskCableRange(out CableRangeArgs? args)
    {
        args = null;
        string cable = CableSvc.Cables.LastOrDefault()?.Tag ?? "W1 4G1,5", strip = Doc.Get<TerminalStrip>(StripFor(null) ?? StripOfSelection() ?? default)?.Tag
            ?? TerminalSvc.Strips.FirstOrDefault()?.Tag ?? "", from = "1", to = "4", side = Text.Get("cable.range.side.to");
        var sides = new[] { Text.Get("cable.range.side.from"), Text.Get("cable.range.side.to") };
        var fields = new List<FormField>
        {
            new(Text.Get("cable.range.field.cable"), () => cable, v => cable = v),
            new(Text.Get("cable.range.field.strip"), () => strip, v => strip = v, TerminalSvc.Strips.Select(s => s.Tag).ToList()),
            new(Text.Get("cable.range.field.from"), () => from, v => from = v),
            new(Text.Get("cable.range.field.to"), () => to, v => to = v),
            new(Text.Get("cable.range.field.side"), () => side, v => side = v, sides),
        };
        if (!Ui.EditForm(Text.Get("cmd.cable.terminals.connect"), fields,
                () => cable.Trim().Length == 0 || strip.Trim().Length == 0 || from.Trim().Length == 0 || to.Trim().Length == 0 ? Text.Get("cable.range.required") : null))
            return false;
        args = new CableRangeArgs(cable.Trim(), strip.Trim(), from.Trim(), to.Trim(), side == sides[0]);
        return true;
    }
}
