using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Projects;

/// <summary>
/// Réordonnancement des folios (spec 18 § 5) : déplacement à une position puis renumérotation continue à partir de 1, mêmes règles que
/// <c>folio.renumber</c> (seul <c>Number</c> change), en UNE transaction. Un refus n'écrit rien.
/// </summary>
public sealed class FolioOrderService(ProjectDocument doc, Func<bool>? isReadOnly = null)
{
    /// <summary>Place <paramref name="folio"/> à l'<paramref name="index"/> (base 0, dans l'ordre des numéros). Valeur = nombre de folios renumérotés.</summary>
    public Result<int, string> Move(EntityId folio, int index)
    {
        if (isReadOnly?.Invoke() == true) return Refuse("explorer.move.readonly");
        if (doc.InTransaction) return Refuse("explorer.move.transaction");
        var order = doc.Folios.ToList();
        int from = order.FindIndex(f => f.Id == folio);
        if (from < 0) return Refuse("explorer.move.unknown");
        if (index < 0 || index >= order.Count) return Refuse("explorer.move.index");
        if (index == from) return Result<int, string>.Ok(0);

        var moved = order[from];
        order.RemoveAt(from);
        order.Insert(index, moved);
        using var tx = doc.Begin(Text.Get("explorer.tx.move"));
        int renumbered = 0;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i].Number == i + 1) continue;
            tx.Update(order[i] with { Number = i + 1 });
            renumbered++;
        }
        tx.Commit();
        return Result<int, string>.Ok(renumbered);
    }

    private static Result<int, string> Refuse(string key) => Result<int, string>.Fail(Text.Get(key));
}
