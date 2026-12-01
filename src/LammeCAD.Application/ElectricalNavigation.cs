using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application;

/// <summary>Résolution objet logique (bornier, borne, câble, âme, automate, carte, voie) → entité dessinée où naviguer.</summary>
public static class ElectricalNavigation
{
    /// <summary>Entité de folio représentant l'objet (symbole ou fil), ou nul s'il n'est pas dessiné. Une entité de folio est rendue telle quelle.</summary>
    public static EntityId? DrawingTarget(ProjectDocument doc, EntityId subject)
    {
        EntityId? Drawn(EntityId? id) => id is { } i && doc.Get(i) is FolioEntity ? i : null;
        EntityId? Link(SymbolLink? l) => Drawn(l?.Symbol);
        switch (doc.Get(subject))
        {
            case FolioEntity:
                return subject;
            case Terminal t:
                return t.Levels.Select(l => Link(l?.Symbol)).FirstOrDefault(x => x != null);
            case TerminalStrip s:
                return TerminalNumbering.Ordered(doc.Entities.ToList(), s.Id).Select(t => DrawingTarget(doc, t.Id)).FirstOrDefault(x => x != null);
            case CableCore k:
                return Drawn(k.Wire) ?? Link(k.From) ?? Link(k.To);
            case Cable c:
                return doc.All<CableCore>().Where(k => k.CableId == c.Id).OrderBy(k => k.Index).Select(k => DrawingTarget(doc, k.Id)).FirstOrDefault(x => x != null);
            case IoPoint p:
                return Link(p.Symbol);
            case IoModule m:
                return doc.All<IoPoint>().Where(p => p.ModuleId == m.Id).OrderBy(p => p.Type).ThenBy(p => p.Channel).Select(p => Link(p.Symbol)).FirstOrDefault(x => x != null);
            case PlcDevice d:
                return doc.All<IoModule>().Where(m => m.PlcId == d.Id).OrderBy(m => m.Rack).ThenBy(m => m.Slot).Select(m => DrawingTarget(doc, m.Id)).FirstOrDefault(x => x != null);
            default:
                return null;
        }
    }
}
