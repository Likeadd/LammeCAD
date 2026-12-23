using LammeCAD.Application.Localization;
using LammeCAD.Domain.Automation;

namespace LammeCAD.Application.Automation;

/// <summary>Textes des automatismes dans la langue de l'interface.</summary>
public static class AutomationTexts
{
    public static string Describe(Advice a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var args = new object[] { a.Device.Length > 0 ? a.Device : Text.Get("auto.advice.notag") }.Concat(a.Args).ToArray();
        return Text.Format("auto.advice." + a.Kind.ToString().ToLowerInvariant(), args);
    }

    /// <summary>Libellé du bouton de la proposition.</summary>
    public static string Action(Advice a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a switch
        {
            { Kind: AdviceKind.MotorReference, Reference: { } r } => Text.Format("auto.act.use", r),
            { Reference: { } r } => Text.Format("auto.act.replace", r),
            { Section: { } s } => Text.Format("auto.act.section", ReferenceProfiles.Format(s)),
            { Kind: AdviceKind.ReferenceData } => Text.Get("auto.act.sync"),
            { Kind: AdviceKind.PowerContacts or AdviceKind.NoContact } => Text.Get("auto.act.contacts"),
            { Kind: AdviceKind.MotorPower } => Text.Get("auto.act.properties"),
            _ => Text.Get("auto.act.choose"),
        };
    }

    public static string Note(FeederNote n) => Text.Get("auto.note." + n.ToString().ToLowerInvariant());

    /// <summary>Matériel choisi d'un départ, sur une ligne.</summary>
    public static string Equipment(MotorFeederDesign d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var refs = new[] { d.Breaker, d.Contactor, d.Drive }.OfType<ReferenceProfile>().Select(p => p.Article.Reference).ToList();
        return refs.Count == 0 ? Text.Get("auto.none") : string.Join(", ", refs);
    }

    /// <summary>Résumé d'un départ dimensionné : une donnée par ligne, puis les remarques.</summary>
    public static string Describe(MotorFeederDesign d)
    {
        ArgumentNullException.ThrowIfNull(d);
        static string Name(ReferenceProfile? p) => p == null ? Text.Get("auto.none")
            : (p.Article.Manufacturer + " " + p.Article.Reference).Trim() + (p.Article.Designation.Trim() is { Length: > 0 } x ? " (" + x + ")" : "");
        var lines = new List<string>();
        if (d.Current is { } a) lines.Add(Text.Format("auto.design.current", ReferenceProfiles.Format(a)));
        if (d.Current != null)
        {
            lines.Add(Text.Format("auto.design.breaker", Name(d.Breaker)));
            lines.Add(d.Request.Start == MotorStart.Drive ? Text.Format("auto.design.drive", Name(d.Drive)) : Text.Format("auto.design.contactor", Name(d.Contactor)));
        }
        if (d.Section is { } s) lines.Add(Text.Format("auto.design.section", ReferenceProfiles.Format(s)));
        lines.AddRange(d.Notes.Select(Note));
        lines.Add("");
        if (d.Request.NameplateCurrent == null) lines.Add(Text.Get("auto.current.source"));
        lines.Add(Text.Get("auto.validate"));
        return string.Join(Environment.NewLine, lines);
    }
}
