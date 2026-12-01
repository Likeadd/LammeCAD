using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.SingleLine;
using static LammeCAD.Domain.Tests.Power.PowerKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.SingleLine;

/// <summary>Propriétés de régénération (graine rejouable).</summary>
public class SingleLinePropertyTests
{
    [Property(MaxTest = 80)]
    public Property Regeneration_is_idempotent_order_independent_and_preserves_user_folios_and_content(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = Scenario(r);
        var boards = es.OfType<Board>().ToList();
        var board = boards[r.Next(boards.Count)];
        var o = new SingleLineOptions(Width: 200 + r.Next(3) * 110);
        var userFolios = Enumerable.Range(1, r.Next(0, 3)).Select(i => new Folio { Id = Id(r), Number = i }).ToList();
        es.AddRange(userFolios);
        var errs = new List<string>();

        var plan = SingleLineGenerator.Plan(es, board.Id, o);
        if (plan != SingleLineGenerator.Plan(es.OrderBy(_ => r.Next()).ToList(), board.Id, o)) errs.Add("dépend de l'ordre");
        var applied = plan.ApplyTo(es).ToList();
        if (!SingleLineGenerator.Plan(applied, board.Id, o).IsEmpty) errs.Add("non idempotent");

        // contenu utilisateur posé sur des folios générés au hasard, puis modification aléatoire des circuits
        var generated = applied.OfType<Folio>().Where(f => f.Kind == FolioKind.SingleLine).ToList();
        var user = new List<Entity>();
        foreach (var f in generated.Where(_ => r.Next(2) == 0))
            user.Add(new TextItem { Id = Id(r), FolioId = f.Id, Text = "note", Position = new Point2(r.Next(400), r.Next(290)) });
        foreach (var f in userFolios.Where(_ => r.Next(2) == 0))
            user.Add(new TextItem { Id = Id(r), FolioId = f.Id, Layer = SingleLineGenerator.LayerOf(board.Id), Text = "copie" });
        var edited = applied.Concat(user).Where(e => !(e is Circuit && r.Next(3) == 0) && !(e is Board b && b.Id == board.Id && r.Next(5) == 0)).ToList();
        var regen = SingleLineGenerator.Plan(edited, board.Id, o);
        var removed = regen.Removed.ToHashSet();
        if (user.Any(u => removed.Contains(u.Id))) errs.Add("contenu utilisateur retiré");
        if (userFolios.Any(f => removed.Contains(f.Id))) errs.Add("folio utilisateur retiré");
        var userFolioIds = userFolios.Select(f => f.Id).ToHashSet();
        if (regen.Updated.Concat(regen.Added).Any(e => userFolioIds.Contains(e.Id) || (e is FolioEntity fe && userFolioIds.Contains(fe.FolioId))))
            errs.Add("folio utilisateur modifié");
        var after = regen.ApplyTo(edited).ToList();
        var ids = after.Select(e => e.Id).ToHashSet();
        var folioIds = after.OfType<Folio>().Select(f => f.Id).ToHashSet();
        if (ids.Count != after.Count) errs.Add("doublon");
        if (after.OfType<FolioEntity>().Any(e => !folioIds.Contains(e.FolioId))) errs.Add("entité sans folio");
        if (!SingleLineGenerator.Plan(after, board.Id, o).IsEmpty) errs.Add("régénération non idempotente");
        return (errs.Count == 0).Label($"graine {graine.Item} : {string.Join(", ", errs)}");
    }
}
