using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Exchange.Neutral;

/// <summary>Issue d'un élément source : exactement une par élément.</summary>
public enum ItemOutcome { Imported, Converted, Missing, Unrecognized, Error }

public sealed record ConversionItem(ItemOutcome Outcome, string Kind, string SourceId, string Message);

/// <summary>Relation électrique de la source non reconstituée (comptée à part des éléments).</summary>
public sealed record LostRelation(string Kind, string SourceId, string Message);

/// <summary>Rapport de conversion : <see cref="SourceCount"/> = nombre d'éléments de <see cref="Items"/>.</summary>
public sealed record ConversionReport(string AdapterId, string Format, string Version, int SourceCount, ValueList<ConversionItem> Items, ValueList<LostRelation> Lost)
{
    public bool HasErrors => Items.Any(i => i.Outcome == ItemOutcome.Error);

    /// <summary>Quelque chose de la source n'est pas repris : la création exige une prise de connaissance.</summary>
    public bool HasLosses => Lost.Count > 0 || Items.Any(i => i.Outcome is ItemOutcome.Missing or ItemOutcome.Unrecognized);

    public int Count(ItemOutcome outcome) => Items.Count(i => i.Outcome == outcome);

    public static ConversionReport Of(string adapterId, string format, string version, IEnumerable<ConversionItem> items, IEnumerable<LostRelation>? lost = null)
    {
        var list = items.ToValueList();
        return new ConversionReport(adapterId, format, version, list.Count, list, (lost ?? Array.Empty<LostRelation>()).ToValueList());
    }

    /// <summary>Refus en bloc : une seule ligne d'erreur pour la source entière.</summary>
    public static ConversionReport Refused(string adapterId, string format, string version, string sourceId, string message) =>
        Of(adapterId, format, version, new[] { new ConversionItem(ItemOutcome.Error, "file", sourceId, message) });

    /// <summary>Même rapport, identité d'adaptateur posée et éléments ajoutés (nœuds non reconnus du lecteur…).</summary>
    public ConversionReport With(string adapterId, string format, string version, IEnumerable<ConversionItem> more)
    {
        var list = Items.Concat(more).ToValueList();
        return new ConversionReport(adapterId, format, version, list.Count, list, Lost);
    }
}

/// <summary>Plan pur : entités d'un NOUVEAU projet et rapport ; aucune écriture.</summary>
public sealed record ExchangePlan(ValueList<Entity> Entities, ConversionReport Report);
